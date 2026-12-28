"""Connections to the sibling studios. Everything is read from their folders or done with their own tools; nothing is written there. A missing studio is reported as missing."""
from __future__ import annotations

import os
import shutil
import subprocess
import sys
import time
from pathlib import Path
from typing import Any

from .. import projects
from ..engines import unity, unreal
from ..util import LOGS, OUTPUT, ROOT, StudioError, config, read_json, write_json


def root_of(name: str) -> Path:
    p = os.environ.get(f"DEVSTUDIO_{name.upper()}_ROOT") or config().get("studios", {}).get(name)          # the variable is for a copy of this studio in another place
    if not p or not (r := (ROOT / p).resolve()).is_dir():
        raise StudioError("STUDIO_MISSING", f"{name} Studio를 찾지 못했다", "unavailable")
    return r


def check() -> dict[str, Any]:
    from . import presentation
    out: dict[str, Any] = {}
    for name in ("core", "design", "art", "world", "ui", "audio", "qa", "marketing"):
        try:
            r = root_of(name)
        except StudioError as e:
            out[name] = {"state": "missing", "reason": e.message}
            continue
        m = read_json(r / "STUDIO_MANIFEST.json") if (r / "STUDIO_MANIFEST.json").exists() else {}
        out[name] = {"state": "found", "path": str(r), "manifest": bool(m), "capabilities": len(m.get("capabilities", []))}
    if out["design"]["state"] == "found":
        out["design"]["spec_schema"] = (root_of("design") / "Schemas" / "game_design.schema.json").exists()
    if out["art"]["state"] == "found":
        out["art"].update(unity_importer=art_importer().exists(), packages=[a["name"] for a in art_packages()])
    if out["world"]["state"] == "found":
        out["world"]["maps"] = [m["name"] for m in world_maps()]
        out["world"]["scenes"] = [m["name"] for m in world_scenes()]
    if out["ui"]["state"] == "found":
        out["ui"]["projects"] = [x["name"] for x in presentation.ui_projects()]
    if out["audio"]["state"] == "found":
        out["audio"]["builds"] = [x["name"] for x in presentation.audio_builds()]
    return out


# --- Art Studio -----------------------------------------------------------------------------------------------------

def art_importer() -> Path:
    return root_of("art") / "Adapters" / "Unity" / "com.artstudio.importer"


def art_packages() -> list[dict[str, Any]]:
    out = []
    for f in sorted((root_of("art") / "Output").glob("Assets*/*/Metadata/import.json")):
        d = read_json(f)
        out.append({"name": d["asset"], "type": d.get("asset_type"), "schema": d.get("schema"), "path": str(f.parent.parent)})
    return out


def integrate_art(p: Path, artifact: str) -> dict[str, Any]:
    """`artifact` is the name of an Art Studio package or a package folder. Art Studio's own importer does the import."""
    projects.need_engine(projects.writable(p), "unity")
    folder = Path(artifact) if any(c in artifact for c in "/\\") else next((Path(a["path"]) for a in art_packages() if a["name"].lower() == artifact.lower()), None)
    if folder is None or not (folder / "Metadata" / "import.json").exists():
        raise StudioError("ASSET_NOT_FOUND", f"Art Studio 패키지 '{artifact}'가 없다", "not_found", known=[a["name"] for a in art_packages()])
    meta = read_json(folder / "Metadata" / "import.json")
    if not str(meta.get("schema", "")).startswith("artstudio/import@1"):
        raise StudioError("ASSET_SCHEMA", f"지원하지 않는 형식이다: {meta.get('schema')}")
    dst = p / "Packages" / "com.artstudio.importer"
    if not dst.exists():
        shutil.copytree(art_importer(), dst)                 # a copy, because Unity writes .meta files next to package sources
    name = meta["asset"]
    report = OUTPUT / p.name / "art" / f"{name}.json"
    report.parent.mkdir(parents=True, exist_ok=True)
    report.unlink(missing_ok=True)
    r = unity.batch(p, ["-executeMethod", "ArtStudio.Importer.ArtStudioImporter.ImportFromCommandLine", "-artstudioPackage", str(folder), "-artstudioReport", str(report), "-artstudioPreview", str(report.with_suffix(".png"))], f"art-{name}")
    if not report.exists():
        errors = unity.compile_errors(r)
        raise StudioError("ASSET_IMPORT_FAILED", f"가져오기 결과가 없다 (exit {r.exit_code})", "tool_failure", errors=errors[:20], log=r.log_file, tail=r.log[-1200:])
    result = read_json(report)
    prefabs = [f.relative_to(p).as_posix() for f in sorted((p / "Assets" / "ArtStudio" / name).rglob("*.prefab"))]
    ok = r.exit_code == 0 and result.get("ok", result.get("success", True)) is not False
    d = projects.meta(p)
    d["assets"] = sorted({*d.get("assets", []), name}) if ok else d.get("assets", [])
    write_json(p / projects.META, d)
    return {"ok": ok, "asset": name, "type": meta.get("asset_type"), "prefabs": prefabs, "folder": f"Assets/ArtStudio/{name}", "report": result, "seconds": r.seconds, "log": r.log_file}


# --- World Studio ---------------------------------------------------------------------------------------------------

def world_maps() -> list[dict[str, Any]]:
    out = []
    for f in sorted((root_of("world") / "Output").glob("*/Source/map_data.json")):
        with open(f, encoding="utf-8-sig") as fh:
            head = fh.read(4000)
        import re
        kind = re.search(r'"map_type"\s*:\s*"([^"]+)"', head)
        out.append({"name": f.parent.parent.name, "map_type": kind.group(1) if kind else None, "path": str(f)})
    return out


def integrate_level(p: Path, level: str, scene: str | None = None, bind: dict[str, str] | None = None, disable: list[str] | None = None, quality: str = "graybox", detail: int = 1) -> dict[str, Any]:
    """`detail` 1 is the full scan scene, 2 a faster draft. `level` is the name of a World Studio output or a map file. The kit says which scene, start object and placeholder level belong to it."""
    projects.writable(p)
    if quality == "scan":
        if scene or bind or disable:
            raise StudioError("ENGINE_UNSUPPORTED", "스캔 배경은 새 레벨을 만든다. scene, bind, disable은 Unity에서만 쓴다", "unavailable")
        return _scan_level(p, level, projects.meta(p), detail)
    f = Path(level) if any(c in level for c in "/\\") else next((Path(m["path"]) for m in world_maps() if m["name"].lower() == level.lower()), None)
    if f is None or not f.exists():
        raise StudioError("LEVEL_NOT_FOUND", f"맵 '{level}'이 없다", "not_found", known=[m["name"] for m in world_maps()])
    d = projects.meta(p)
    if projects.engine_of(p) == "unreal":
        return _unreal_level(p, f, d, scene, quality)
    if quality != "graybox":
        raise StudioError("ENGINE_UNSUPPORTED", "고품질 배경은 Unreal 프로젝트에만 넣을 수 있다", "unavailable")
    cfg = dict(projects.kits().get(d.get("kit"), {}).get("accepts", {}).get("world_map") or {})
    if scene:
        cfg["scene"] = scene
    if "scene" not in cfg:
        raise StudioError("NO_SCENE", f"'{d.get('kit')}' 키트는 맵을 받지 않는다. 맵을 받는 키트: {', '.join(k for k, v in projects.kits().items() if 'world_map' in v.get('accepts', {}))}. 다른 씬에 넣으려면 scene을 지정한다")
    head = read_json(f)
    if head.get("format") != "worldstudio.map" or str(head.get("format_version", "")).split(".")[0] != "1":                # World Studio also registers drafts and reports as level_specification
        raise StudioError("LEVEL_FORMAT", f"{f.name}은 완성된 맵이 아니다(format={head.get('format') or head.get('schema')}). World Studio가 만든 map_data.json을 준다")
    cfg.update({k: v for k, v in (("bind", bind), ("disable", disable)) if v is not None})
    copy = p / "Specs" / "Levels" / f"{f.parent.parent.name if f.name == 'map_data.json' else f.stem}.map.json"
    copy.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(f, copy)                                 # the project keeps its own copy, so it can be rebuilt without World Studio
    cmd = {"map_file": str(copy), **cfg}
    out = unity.commands(p, [{"command": "integrate_level", **cmd}], "level")
    d["levels"] = [x for x in d.get("levels", []) if x["scene"] != cfg["scene"]] + [{**cmd, "map_file": copy.relative_to(p).as_posix()}]
    write_json(p / projects.META, d)
    return {**out["results"][0]["output"], "seconds": out["seconds"], "map": str(f)}


def blender() -> Path:
    if named := config().get("blender", {}).get("path"):
        found = [Path(named)]
    else:
        base = Path(os.environ.get("PROGRAMFILES", "C:/Program Files")) / "Blender Foundation"
        found = [Path(x)] if (x := shutil.which("blender")) else sorted(base.glob("Blender */blender.exe"), key=lambda x: [int(n) if n.isdigit() else 0 for n in x.parent.name.split()[-1].split(".")], reverse=True)
    if not found or not found[0].is_file():
        raise StudioError("BLENDER_MISSING", "Blender를 찾지 못했다. Config/studio.toml의 [blender] path에 blender.exe 경로를 적는다", "unavailable")
    return found[0]


def _blender(script: Path, args: list[str], out: Path, timeout: float) -> tuple[dict[str, Any], str]:
    """Runs a builder of World Studio that leaves result.json and scene.json in `out`."""
    exe = blender()
    out.mkdir(parents=True, exist_ok=True)
    for old in ("result.json", "scene.json"):
        (out / old).unlink(missing_ok=True)                  # an answer of an earlier run must not pass for this one
    log = LOGS / "blender" / f"{out.name}-{time.strftime('%Y%m%d-%H%M%S')}.log"
    log.parent.mkdir(parents=True, exist_ok=True)
    with open(log, "wb") as fh:
        try:
            code = subprocess.run([str(exe), "-b", "--factory-startup", "--python-exit-code", "1", "-P", str(script), "--", *args], stdin=subprocess.DEVNULL, stdout=fh, stderr=subprocess.STDOUT, timeout=timeout).returncode
        except subprocess.TimeoutExpired:
            raise StudioError("BLENDER_TIMEOUT", f"{timeout:.0f}초 안에 끝나지 않았다", "tool_failure", log=str(log)) from None
    text = log.read_text(encoding="utf-8", errors="replace")
    if why := next((x[7:] for x in text.splitlines() if x.startswith("MISFIT ")), None):
        raise StudioError("LEVEL_UNSUITABLE", f"이 맵에는 고품질 배경을 만들 수 없다: {why}. quality를 graybox로 하면 박스 형태로 들어간다", "unavailable", log=str(log))
    if code or not (out / "result.json").exists() or not (out / "scene.json").exists():
        raise StudioError("BLENDER_FAILED", f"고품질 배경을 만들지 못했다 (exit {code})", "tool_failure", log=str(log), tail=text[-800:])
    return read_json(out / "result.json"), str(log)


def highpoly_scene(f: Path, out: Path, timeout: float = 900) -> dict[str, Any]:
    """World Studio's Blender builder makes the high-quality hall of a map in `out`. A map that does not fit, or a hall that blocks the way, is an error."""
    script = root_of("world") / "Adapters" / "Blender" / "highpoly_cathedral.py"
    if not script.exists():
        raise StudioError("STUDIO_MISSING", "World Studio에 고품질 배경 도구가 없다", "unavailable")
    r, log = _blender(script, [str(f.resolve()), str(out), "1", "1", "unreal"], out, timeout)
    if r["blocked_by_walls"] or not all(r["route"]["reachable"].values()):
        raise StudioError("LEVEL_BLOCKED", "만든 배경이 길을 막는다", "tool_failure", blocked=r["blocked"], route=r["route"], log=log)
    return {**r, "scene": str(out / "scene.json"), "log": log}


def world_scenes() -> list[dict[str, Any]]:
    """Layouts of World Studio that are built from scanned materials."""
    return [{"name": f.stem, "theme": read_json(f).get("theme"), "path": str(f)} for f in sorted((root_of("world") / "Templates" / "Scenes").glob("*.json"))]


def scans_folder() -> Path:
    """Scanned materials are large and the same for every project, so there is one folder of them."""
    return Path(os.environ.get("DEVSTUDIO_SCANS") or OUTPUT / "scans").resolve()


def _scan_level(p: Path, level: str, d: dict[str, Any], detail: int = 1) -> dict[str, Any]:
    """Layout -> scans (downloaded once) -> Blender -> a new or refilled Unreal level that becomes the start map."""
    if projects.engine_of(p) != "unreal":
        raise StudioError("ENGINE_UNSUPPORTED", "스캔 배경은 Unreal 프로젝트에만 넣을 수 있다", "unavailable")
    world = root_of("world") / "Adapters"
    fetch, build, dress = world / "Assets" / "scans.py", world / "Blender" / "scan_scene.py", world / "Unreal" / "import_scene.py"
    if missing := [x.name for x in (fetch, build, dress) if not x.exists()]:
        raise StudioError("STUDIO_MISSING", f"World Studio에 스캔 배경 도구가 없다: {', '.join(missing)}", "unavailable")
    known = world_scenes()
    f = Path(level) if any(c in level for c in "/\\") else next((Path(m["path"]) for m in known if m["name"].lower() == level.lower()), None)
    if f is None or not f.exists():
        raise StudioError("LEVEL_NOT_FOUND", f"배경 배치 '{level}'이 없다", "not_found", known=[m["name"] for m in known])
    blender()                                                # before a large download
    scans = scans_folder()
    q = subprocess.run([sys.executable, "-X", "utf8", str(fetch), str(f.resolve()), str(scans)], stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=3600)
    if q.returncode:
        why = next((x[7:] for x in q.stderr.splitlines() if x.startswith("MISFIT ")), None)
        raise StudioError("LEVEL_UNSUITABLE", f"배치 파일이 잘못됐다: {why}") if why else StudioError("SCANS_FAILED", "스캔 재질을 내려받지 못했다", "tool_failure", tail=q.stderr[-800:])
    head = read_json(f)
    name = "_".join(x[:1].upper() + x[1:] for x in head["name"].split("_"))
    copy = p / "Specs" / "Levels" / f"{head['name']}.layout.json"
    copy.parent.mkdir(parents=True, exist_ok=True)
    if f.resolve() != copy.resolve():
        shutil.copyfile(f, copy)
    out = OUTPUT / p.name / "level" / head["name"]
    made, blend_log = _blender(build, [str(f.resolve()), str(scans), str(out), str(detail)], out, 1800)
    folder = projects.kits("unreal").get(d.get("kit"), {}).get("accepts", {}).get("world_map", {}).get("folder", "/Game/Maps/World")
    r = unreal.run_python(unreal.project_file(p), dress, 3000, {"WORLDSTUDIO_SCENE": str(out / "scene.json"), "WORLDSTUDIO_LEVEL": f"{folder}/{name}"}, "WORLDSTUDIO_RESULT")
    if not r.get("success"):
        raise StudioError("LEVEL_IMPORT_FAILED", f"스캔 배경을 Unreal 레벨로 만들지 못했다: {r.get('message') or '놓인 수가 다르다'}. 시작 맵은 바꾸지 않았다", "tool_failure", result={k: v for k, v in r.items() if k != "trace"}, log=r["log"])
    credits = OUTPUT / p.name / "CREDITS.md"
    shutil.copyfile(scans / "CREDITS.md", credits)
    unreal.set_default_map(p, r["level"])
    d.update(map=r["level"], levels=[x for x in d.get("levels", []) if x.get("level") != r["level"]] + [{"map_file": copy.relative_to(p).as_posix(), "level": r["level"], "quality": "scan"}])
    write_json(p / projects.META, d)
    kinds = [m.get("kind") for m in head.get("markers", [])]
    warnings = ["배경만 고품질이다. 플레이어와 적은 키트의 임시 도형이다", "길이 막히지 않는지는 검사하지 않는다. 직접 걸어서 확인한다", f"스캔 출처를 게임과 함께 둔다: {credits}"]
    if not {"enemy", "boss"} & set(kinds):
        warnings.append("배치에 적 표시가 없어 키트의 웨이브가 나온다")
    return {"quality": "scan", "level": r["level"], "scene": {k: r[k] for k in ("meshes", "imported", "nanite_meshes", "instances", "lights", "triangles_shown")}, "enemies": kinds.count("enemy"), "bosses": kinds.count("boss"), "credits": str(credits), "warnings": warnings,
            "seconds": r["seconds"], "blender_seconds": made["seconds"], "log": r["log"], "blender_log": blend_log, "map": str(f)}


def _unreal_level(p: Path, f: Path, d: dict[str, Any], scene: str | None, quality: str = "graybox") -> dict[str, Any]:
    """World Studio's own importer builds the level; it never overwrites one, so every call makes a new level."""
    if scene:
        raise StudioError("ENGINE_UNSUPPORTED", "Unreal에서는 맵마다 새 레벨을 만든다. scene은 Unity에서만 쓴다", "unavailable")
    head = read_json(f)
    if head.get("format") != "worldstudio.map" or str(head.get("format_version", "")).split(".")[0] != "1":
        raise StudioError("LEVEL_FORMAT", f"{f.name}은 완성된 맵이 아니다(format={head.get('format') or head.get('schema')}). World Studio가 만든 map_data.json을 준다")
    script = root_of("world") / "Adapters" / "Unreal" / "import_map.py"
    if not script.exists():
        raise StudioError("STUDIO_MISSING", "World Studio에 Unreal 가져오기 도구가 없다", "unavailable")
    dress = root_of("world") / "Adapters" / "Unreal" / "import_highpoly.py"
    if quality == "high" and not dress.exists():
        raise StudioError("STUDIO_MISSING", "World Studio에 고품질 배경을 Unreal로 가져오는 도구가 없다", "unavailable")
    folder = projects.kits("unreal").get(d.get("kit"), {}).get("accepts", {}).get("world_map", {}).get("folder", "/Game/Maps/World")
    copy = p / "Specs" / "Levels" / f"{f.parent.parent.name if f.name == 'map_data.json' else f.stem}.map.json"
    copy.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(f, copy)
    high = highpoly_scene(f, OUTPUT / p.name / "level" / copy.name.removesuffix(".map.json")) if quality == "high" else None          # first, because it can refuse the map
    r = unreal.run_python(unreal.project_file(p), script, 1200, {"WORLDSTUDIO_MAP": str(copy), "WORLDSTUDIO_FOLDER": folder}, "WORLDSTUDIO_RESULT")
    if not r.get("success"):
        raise StudioError("LEVEL_IMPORT_FAILED", f"맵을 Unreal 레벨로 만들지 못했다: {r.get('message') or '저장된 결과가 맵과 다르다'}", "tool_failure", result={k: v for k, v in r.items() if k != "trace"}, log=r["log"])
    if high:
        h = unreal.run_python(unreal.project_file(p), dress, 3000, {"WORLDSTUDIO_SCENE": high["scene"], "WORLDSTUDIO_LEVEL": r["level"]}, "WORLDSTUDIO_RESULT")
        if not h.get("success"):
            raise StudioError("LEVEL_IMPORT_FAILED", f"고품질 배경을 레벨에 넣지 못했다: {h.get('message') or '놓인 수가 다르다'}. 박스 레벨 {r['level']}은 남아 있고 시작 맵은 바꾸지 않았다", "tool_failure", result={k: v for k, v in h.items() if k not in ("trace", "views")}, log=h["log"])
    unreal.set_default_map(p, r["level"])
    kinds = [x.get("kind") for x in head.get("placements", [])]
    d.update(map=r["level"], levels=[*d.get("levels", []), {"map_file": copy.relative_to(p).as_posix(), "level": r["level"], "quality": quality}])
    write_json(p / projects.META, d)
    warnings = [*r.get("warnings", []), "배경만 고품질이다. 플레이어와 적은 키트의 임시 도형이다" if high else "박스 형태의 임시 형상이다. 고품질 모델과 재질은 들어 있지 않다"]
    if not {"enemy", "boss"} & set(kinds):
        warnings.append("맵에 적 표시가 없어 키트의 웨이브가 나온다")
    more = {"highpoly": {**{k: h[k] for k in ("meshes", "nanite_meshes", "instances", "lights", "triangles_shown", "seconds", "log")}, "route": high["route"], "scene": high["scene"], "blender_seconds": high["seconds"], "blender_log": high["log"]}} if high else {}
    return {"quality": quality, **more, "level": r["level"], "actors": r["actors_found"], "enemies": kinds.count("enemy"), "bosses": kinds.count("boss"), "warnings": warnings, "seconds": r["seconds"], "log": r["log"], "map": str(f)}


# --- Core -----------------------------------------------------------------------------------------------------------

def core_schemas() -> Path:
    return root_of("core") / "src" / "gamestudio" / "schemas"



