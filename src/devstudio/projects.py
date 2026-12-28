"""Game projects made by this studio. Projects of the user elsewhere on the disk can be analysed but are never written to without --allow-external."""
from __future__ import annotations

import os
import shutil
from pathlib import Path
from typing import Any

from . import framework
from .engines import unity, unreal
from .util import FRAMEWORK, KITS, PROJECTS, StudioError, check_id, config, need_disk, now, read_json, write_json

META = "devstudio.json"
BASE_PACKAGES = {
    "com.unity.inputsystem": "1.20.0", "com.unity.render-pipelines.universal": "17.3.0", "com.unity.test-framework": "1.6.0", "com.unity.ugui": "2.0.0", "com.unity.nuget.newtonsoft-json": "3.2.2",
    **{f"com.unity.modules.{m}": "1.0.0" for m in ("animation", "audio", "imageconversion", "imgui", "jsonserialize", "particlesystem", "physics", "physics2d", "screencapture", "ui", "uielements", "unitywebrequest", "ai")},
}


def path_of(pid: str, must_exist: bool = True) -> Path:
    """A project id, or the path of a project folder."""
    p = Path(pid) if any(c in pid for c in "/\\") or Path(pid).is_absolute() else PROJECTS / check_id(pid, "project id")
    if must_exist and engine_of(p) is None:
        raise StudioError("PROJECT_NOT_FOUND", f"Unity나 Unreal 프로젝트가 없다: {p}", "not_found")
    return p.resolve()


def engine_of(p: Path) -> str | None:
    """From the files of the engine, so it also works for projects that this studio did not make."""
    return "unity" if (p / "ProjectSettings" / "ProjectVersion.txt").exists() else "unreal" if unreal.is_project(p) else None


def need_engine(p: Path, engine: str) -> Path:
    if (e := engine_of(p)) != engine:
        raise StudioError("ENGINE_UNSUPPORTED", f"'{p.name}'은 {(e or '?').capitalize()} 프로젝트다. 이 작업은 {engine.capitalize()} 프로젝트에서만 된다", "unavailable", project_engine=e)
    return p


def writable(p: Path, allow_external: bool = False) -> Path:
    if PROJECTS.resolve() not in p.parents and not allow_external:
        raise StudioError("EXTERNAL_PROJECT", f"{p}는 이 Studio가 만든 프로젝트가 아니다. 기존 프로젝트를 바꾸려면 사용자가 --allow-external로 명시해야 한다", "conflict")
    return p


def meta(p: Path) -> dict[str, Any]:
    return read_json(p / META) if (p / META).exists() else {}


def _manifest(p: Path) -> dict[str, Any]:
    f = p / "Packages" / "manifest.json"
    return read_json(f) if f.exists() else {"dependencies": {}}


def install(p: Path, ids: list[str], embed: bool = False, allow_external: bool = False) -> dict[str, Any]:
    """Add framework modules with everything they need. `embed` copies the source, for projects that must work without this studio."""
    need_engine(writable(p, allow_external), "unity")
    version = unity.project_version(p)
    order = framework.closure(ids)
    for i in order:
        if not (c := framework.compatibility(i, version))["compatible"]:
            raise StudioError("MODULE_INCOMPATIBLE", f"{i}: {c['reason']} (프로젝트는 {version})")
    man = _manifest(p)
    deps, added = man["dependencies"], []
    for i in order:
        m = framework.modules()[i]
        for k, v in m["unity_dependencies"].items():
            deps.setdefault(k, v)
        src, name = FRAMEWORK / m["package"], m["package"]
        if embed:
            dst = p / "Packages" / name
            if dst.exists():
                continue
            shutil.copytree(src, dst)
            deps.pop(name, None)
        else:
            if name in deps or (p / "Packages" / name).exists():
                continue
            deps[name] = "file:" + Path(os.path.relpath(src, p / "Packages")).as_posix()
        added.append(i)
    man["dependencies"] = dict(sorted(deps.items()))
    write_json(p / "Packages" / "manifest.json", man)
    d = meta(p)
    d["modules"] = sorted({*d.get("modules", []), *order})
    write_json(p / META, d)
    return {"project": p.name, "installed": added, "modules": d["modules"], "embedded": embed}


def create(pid: str, title: str | None = None, modules: list[str] | None = None, dimension: str = "3D", kit: str | None = None, embed: bool = False, unity_version: str | None = None, setup: bool = True) -> dict[str, Any]:
    p = path_of(pid, must_exist=False)
    if p.exists() and any(p.iterdir()):
        raise StudioError("PROJECT_EXISTS", f"'{pid}'가 이미 있다", "conflict")
    need_disk(config().get("unity", {}).get("min_free_disk_mb", 2500))
    version = unity_version or config()["unity"]["version"]
    if version not in unity.editors():
        raise StudioError("ENGINE_MISSING", f"Unity {version}가 설치되어 있지 않다", "unavailable", installed=list(unity.editors()))
    (p / "Assets").mkdir(parents=True)
    (p / "ProjectSettings").mkdir()
    (p / "ProjectSettings" / "ProjectVersion.txt").write_text(f"m_EditorVersion: {version}\n", encoding="utf-8")
    write_json(p / "Packages" / "manifest.json", {"dependencies": dict(sorted(BASE_PACKAGES.items()))})
    write_json(p / META, {"project_id": p.name, "title": title or p.name, "engine": "unity", "engine_version": version, "dimension": dimension, "kit": kit, "modules": [], "created": now()})
    install(p, ["tools", *(modules or [])], embed)
    out: dict[str, Any] = {"project": p.name, "path": str(p), "engine_version": version, "modules": meta(p)["modules"]}
    if setup:
        out["setup"] = setup_project(p)
    return out


def setup_project(p: Path, layers: list[str] | None = None, scenes: list[Path] | None = None) -> dict[str, Any]:
    """Project settings and scenes in one editor start, because starting the editor takes longer than the work."""
    m = meta(p)
    slug = "".join(c for c in p.name if c.isalnum())
    r = unity.commands(p, [{"command": "setup_project", "product": m.get("title", p.name), "company": "AIGameStudio", "bundle_id": f"com.aigamestudio.p{slug}", "dimension": m.get("dimension", "3D"), "layers": layers or []},
                           *({"command": "assemble_scene", "spec_file": str(f)} for f in scenes or []), *deliveries(p)], "setup")
    return {**r["results"][0]["output"], "scenes": [x["output"] for x in r["results"][1:] if x["command"] == "assemble_scene"], "seconds": r["seconds"]}


def sync_kit(p: Path) -> dict[str, Any]:
    """Copy the current kit files over a project that was made from it and rebuild its scenes. For kit development; it overwrites changes made in the project."""
    k = kits()[meta(writable(p))["kit"]]
    shutil.copytree(Path(k["path"]) / "Assets", p / "Assets", dirs_exist_ok=True)
    shutil.copytree(Path(k["path"]) / "Specs", p / "Specs", dirs_exist_ok=True)
    install(p, k["modules"])
    return setup_project(p, k.get("layers"), scene_specs(p))


def scene_specs(p: Path) -> list[Path]:
    return sorted((p / "Specs").glob("*.scene.json"))


def kits(engine: str | None = "unity") -> dict[str, dict[str, Any]]:
    """The kits of one engine; None: all."""
    return {k["kit_id"]: {**k, "engine": k.get("engine", "unity"), "path": str(f.parent)} for f in sorted(KITS.glob("*/kit.json")) if engine in (None, (k := read_json(f)).get("engine", "unity"))}


def create_from_kit(kit_id: str, pid: str, title: str | None = None, embed: bool = False, assemble: bool = True) -> dict[str, Any]:
    all_ = kits(None)
    if kit_id not in all_:
        raise StudioError("KIT_NOT_FOUND", f"Starter Kit '{kit_id}'가 없다", "not_found", known=list(all_))
    k = all_[kit_id]
    if k["engine"] == "unreal":                               # its plugins are always copied into the project
        p = unreal.create(pid, kit_id, title or k["name"])
        m = meta(p)
        return {"project": p.name, "path": str(p), "engine": "unreal", "engine_version": m["engine_version"], "modules": [], "plugins": m["plugins"], **({"setup": unreal.setup_project(p)} if assemble else {})}
    out = create(pid, title or k["name"], k["modules"], k["dimension"], kit_id, embed, setup=False)
    p = path_of(pid)
    man = _manifest(p)
    man["dependencies"].update(k.get("unity_packages", {}))
    write_json(p / "Packages" / "manifest.json", man)
    shutil.copytree(Path(k["path"]) / "Assets", p / "Assets", dirs_exist_ok=True)
    if (Path(k["path"]) / "Specs").exists():
        shutil.copytree(Path(k["path"]) / "Specs", p / "Specs")
    if assemble:
        out["setup"] = setup_project(p, k.get("layers"), scene_specs(p))
    return out


def deliveries(p: Path) -> list[dict[str, Any]]:
    """Maps, screens and sounds of other studios on top of the assembled scenes. Every rebuild repeats them, or the scene would lose them."""
    m = meta(p)
    return [*({"command": "integrate_level", **x, "map_file": str(p / x["map_file"])} for x in m.get("levels", [])), *({k: v for k, v in m[x].items() if k != "project_id"} for x in ("ui", "audio") if x in m)]


def assemble_scenes(p: Path, spec_files: list[Path] | None = None) -> list[dict[str, Any]]:
    files = spec_files or scene_specs(p)
    if not files:
        return []
    r = unity.commands(p, [*({"command": "assemble_scene", "spec_file": str(f)} for f in files), *deliveries(p)], "assemble")
    return [x["output"] for x in r["results"]]


def listing() -> list[dict[str, Any]]:
    out = []
    for f in sorted(PROJECTS.glob(f"*/{META}")):
        out.append({**read_json(f), "path": str(f.parent)})
    return out


def clean(p: Path) -> dict[str, Any]:
    """Delete only what Unity regenerates, and only in projects of this studio."""
    writable(p)
    if engine_of(p) == "unreal":
        return unreal.clean(p)
    if unity.editor_open(p):
        raise StudioError("EDITOR_OPEN", f"'{p.name}'이 Unity 에디터에 열려 있다", "conflict")
    before = shutil.disk_usage(p).free
    removed = []
    with unity.project_lock(p):
        for n in ("Library", "Temp", "obj", "Logs"):
            if (p / n).is_dir() and not (p / n).is_symlink():
                shutil.rmtree(p / n, ignore_errors=True)
                removed.append(n)
    return {"project": p.name, "removed": removed, "freed_mb": max(0, (shutil.disk_usage(p).free - before) // 2**20)}
