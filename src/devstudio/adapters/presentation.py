"""Screens of UI Studio and sounds of Audio Studio on top of a game. Both studios prepare their own files with their own commands; the game speaks to them only through
Assets/Game/Data/signals.json (module `signals`). What a delivery expects and the game does not give is reported by name, never hidden."""
from __future__ import annotations

import hashlib
import json
import os
import shutil
import subprocess
import tarfile
import zipfile
from fnmatch import fnmatch
from pathlib import Path, PurePosixPath
from typing import Any

from .. import projects
from ..engines import unity
from ..util import OUTPUT, StudioError, check_id, read_json, write_json
from .studios import root_of

UI_PACKAGE, AUDIO_PACKAGE = "com.uistudio.core", "com.aigamestudio.audio"
SCREEN_CUES = ["ui.button.click", "ui.panel.open", "ui.tab", "ui.error", "ui.reward"]                # what the screens of UI Studio report; see UIStudioLink.cs
# A package does not have to know the exact cue. The first pattern with a sound wins; without one the cue stays silent and is reported.
SUBSTITUTES: dict[str, list[str]] = {
    "combat.enemy.hit": ["combat.sword.impact", "combat.*.impact", "combat.impact.*"], "combat.hit.critical": ["combat.finisher", "combat.impact.heavy", "combat.enemy.hit"], "combat.enemy.destroy": ["combat.finisher", "combat.*.destroy", "combat.impact.heavy"],
    "combat.laser.fire": ["combat.laser.*", "combat.*.fire"], "combat.blaster.fire": ["combat.blaster.*", "combat.laser.fire", "combat.*.fire", "combat.magic.*"], "combat.sword.swing": ["combat.*.swing", "movement.cloth"],
    "combat.magic.nova": ["combat.magic.*", "combat.laser.heavy", "combat.laser.plasma"], "combat.danger.cue": ["combat.*.charge"], "combat.boss.appear": ["combat.boss.phase", "combat.danger.cue", "combat.laser.charge"], "combat.boss.escape": ["combat.teleport", "ui.error"],
    "combat.player.hurt": ["combat.impact.*", "combat.enemy.hit"], "combat.heal": ["combat.shield.up"], "movement.jump": ["movement.cloth"], "movement.land": ["movement.cloth"], "movement.dodge": ["movement.dash"],
    "reward.stage.clear": ["reward.unlock"], "reward.victory": ["reward.stage.clear", "reward.unlock"], "reward.retry": ["ui.button.confirm"], "reward.jackpot": ["reward.unlock"], "reward.unlock": ["reward.stage.clear", "ui.notification"], "reward.prestige": ["reward.unlock"],
    "reward.part.equip": ["reward.upgrade.success"], "reward.upgrade.success": ["reward.unlock", "ui.button.confirm"], "reward.currency.gain": ["reward.*.gain"], "world.peg.hit": ["world.*.hit", "combat.enemy.hit"], "world.marble.drop": ["world.*.drop"],
    "ui.panel.open": ["ui.button.confirm", "ui.button.click"], "ui.tab": ["ui.button.click"], "ui.error": ["ui.button.cancel"], "ui.reward": ["reward.unlock", "reward.currency.gain"],
}


def _accepts(p: Path, what: str) -> dict[str, Any]:
    kit = projects.meta(p).get("kit")
    cfg = projects.kits().get(kit, {}).get("accepts", {}).get(what)
    if not cfg:
        raise StudioError("NOT_ACCEPTED", f"'{p.name}'은 {'UI' if what == 'ui' else '소리'}를 받을 수 없다. signals 모듈로 상태와 사건을 알리는 키트 프로젝트만 받는다", kits=[k for k, v in projects.kits().items() if what in v.get("accepts", {})])
    return cfg


def signals(p: Path) -> dict[str, Any]:
    f = p / "Assets" / "Game" / "Data" / "signals.json"
    if not f.exists():
        raise StudioError("NO_SIGNALS", f"{f.relative_to(p).as_posix()}이 없다. 이 프로젝트는 신호가 없는 옛 키트로 만들었다", "conflict")
    return read_json(f)


def _run(studio: str, args: list[str], what: str, timeout: float = 600) -> str:
    """The command line of another studio, with its own Python and its own sources: ours must not leak into it."""
    root = root_of(studio)
    cmd = [os.environ.get(f"DEVSTUDIO_{studio.upper()}_PYTHON") or str(root / ".venv" / ("Scripts/python.exe" if os.name == "nt" else "bin/python")), "-m", f"{studio}studio.cli", *args]     # the variable is for a copy of the studio without an environment
    env = {**os.environ, "PYTHONUTF8": "1", "PYTHONDONTWRITEBYTECODE": "1", "PYTHONPATH": str(root / "src"), {"ui": "UISTUDIO_HOME", "audio": "AUDIOSTUDIO_ROOT"}[studio]: str(root)}
    env.pop("VIRTUAL_ENV", None)
    try:
        r = subprocess.run(cmd, cwd=root, capture_output=True, timeout=timeout, env=env, stdin=subprocess.DEVNULL)
    except FileNotFoundError:
        raise StudioError("STUDIO_NOT_INSTALLED", f"{what}의 실행 환경이 없다: {cmd[0]}", "unavailable") from None
    except subprocess.TimeoutExpired:
        raise StudioError("STUDIO_TIMEOUT", f"{what}이 {timeout:.0f}초 안에 끝나지 않았다", "tool_failure") from None
    if r.returncode:
        raise StudioError("STUDIO_FAILED", f"{what}이 실패했다 (exit {r.returncode})", "tool_failure", output=(r.stdout + r.stderr).decode("utf-8", "replace")[-1500:])
    return r.stdout.decode("utf-8", "replace")


def _replace_folder(src: Path, dst: Path, *leave_out: str) -> None:
    shutil.rmtree(dst, ignore_errors=True)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns(*leave_out, *(f"{x}.meta" for x in leave_out)))


# --- UI Studio ------------------------------------------------------------------------------------------------------

def ui_projects() -> list[dict[str, Any]]:
    return [{"name": f.parent.name, "genre": (s := read_json(f)).get("genre"), "orientation": s.get("orientation"), "path": str(f)} for f in sorted((root_of("ui") / "output" / "projects").glob("*/ui_spec.json"))]


def ui_spec(ui: str) -> Path:
    """A project name of UI Studio, its ui_spec.json, or the build report that UI Studio registers for a Unity bundle."""
    if not any(c in ui for c in "/\\"):
        f = next((Path(x["path"]) for x in ui_projects() if x["name"] == ui.lower()), None)
        if f is None:
            raise StudioError("UI_NOT_FOUND", f"UI Studio 프로젝트 '{ui}'가 없다", "not_found", known=[x["name"] for x in ui_projects()])
        return f
    f = Path(ui)
    f = f / "ui_spec.json" if f.is_dir() else f
    d = read_json(f)
    if str(d.get("schema", "")).startswith("uistudio/ui_spec") or {"screens", "start_screen", "ui_style"} <= d.keys():
        return f
    if (f.parent / "ui_spec.json").exists():                                                    # the report lies next to the specification it was built from
        return f.parent / "ui_spec.json"
    if d.get("project_id") and (g := root_of("ui") / "output" / "projects" / check_id(str(d["project_id"])) / "ui_spec.json").exists():
        return g
    raise StudioError("UI_FORMAT", f"{f.name}에서 UI 명세(ui_spec.json)를 찾지 못했다")


def _ui_job(capability: str, spec: Path, folder: Path, data: dict[str, Any]) -> dict[str, Any]:
    name = capability.partition(".")[2]
    req = write_json(folder / f"{name}.request.json", {"capability_id": capability, "input": data, "artifacts": {"ui_spec": [{"file_path": str(spec)}]}, "output_dir": str(folder / name)})
    res = folder / f"{name}.result.json"
    res.unlink(missing_ok=True)
    _run("ui", ["job", "run", "--request", str(req), "--result", str(res)], f"UI Studio {name}")
    r = read_json(res)
    if r.get("status") != "succeeded":
        raise StudioError("STUDIO_FAILED", f"UI Studio {name}: {r.get('error', {}).get('message', r.get('status'))}", "tool_failure", error=r.get("error"))
    for a in r.get("artifacts", []):
        a["file_path"] = str(folder / name / a["file_path"])
    return r


def essentials(p: Path) -> int:
    """TextMesh Pro does not draw a letter without these settings and shaders. They ship with the editor; normally a person imports them from a menu."""
    if (p / "Assets" / "TextMesh Pro" / "Resources" / "TMP Settings.asset").exists():
        return 0
    pack = unity.editor_for(p).parent / "Data/Resources/PackageManager/BuiltInPackages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage"
    if not pack.exists():
        raise StudioError("TMP_MISSING", f"TextMesh Pro 기본 자료가 없다: {pack}", "unavailable")
    parts: dict[str, dict[str, bytes]] = {}
    with tarfile.open(pack) as t:
        for m in t.getmembers():
            if m.isfile() and (f := t.extractfile(m)):
                guid, name = m.name.lstrip("./").split("/")[-2:]
                parts.setdefault(guid, {})[name] = f.read()
    n = 0
    for x in parts.values():
        rel = x["pathname"].decode().splitlines()[0]
        if "asset" not in x or not rel.startswith("Assets/TextMesh Pro/") or ".." in rel:
            continue
        dst = p / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_bytes(x["asset"].replace(b"m_UseModernHangulLineBreakingRules: 0", b"m_UseModernHangulLineBreakingRules: 1") if rel.endswith("TMP Settings.asset") else x["asset"])      # Korean breaks at spaces, not inside words
        dst.with_name(dst.name + ".meta").write_bytes(x["asset.meta"])
        n += 1
    return n


def _look(data: Any, key: str) -> Any:
    for k in key.split("."):
        data = data.get(k) if isinstance(data, dict) else None
    return data


def compare_ui(game: dict[str, Any], contract: dict[str, Any], bundle: dict[str, Any]) -> list[str]:
    """What a player would notice: values that never appear, buttons without an answer, screens that never open, words without a translation."""
    own = {k for k in contract["ui_state"]} | set(game["reads"])
    state, lists = set(game["state"]), {x["key"]: set(x["fields"]) for x in game["lists"]}
    out = []
    where: dict[str, list[str]] = {}
    for k, v in contract["data"].items():
        if v["type"] != "list" and k not in state and k not in own and not k.startswith(("settings.", "ui.")):
            where.setdefault(", ".join(v["used_by"]), []).append(k)
    out += [f"화면 {s}: 게임이 주지 않는 값이라 비어 있다: {', '.join(sorted(ks))}" for s, ks in sorted(where.items())]
    for k, v in contract["lists"].items():
        if k not in lists:
            out.append(f"화면 {', '.join(v['used_by'])}: 비어 있는 목록: {k}")
        elif miss := sorted(set(v["fields"]) - lists[k]):
            out.append(f"화면 {', '.join(v['used_by'])}: 목록 {k}에 없는 항목: {', '.join(miss)}")
    out += [f"화면 {', '.join(v['used_by'])}: 게임이 답하지 않는 버튼: {k}" for k, v in contract["commands"].items() if k != "language" and k not in game["commands"]]
    kinds = {s["type"] for s in bundle["screens"]}
    out += [f"이 UI에 없는 화면을 게임이 연다: {k}" for k in game["screens"] if k not in kinds]
    out += [f"UI의 글자표에 없는 말: {t}" for t in game["texts"] if t[1:] not in bundle["strings"]]
    return out


def _uses(n: dict[str, Any]) -> tuple[set[str], set[str]]:
    """State keys and commands of an element and everything in it. Keys that begin with a dot belong to a row of a list."""
    keys = {str(v).split("|")[0] for v in [*n.get("bind", {}).values(), *n.get("args", []), n.get("list")] if v}
    commands = {n["action"][4:]} if str(n.get("action", "")).startswith("cmd:") else set()
    for c in n.get("children", []):
        k, a = _uses(c)
        keys, commands = keys | k, commands | a
    return {k for k in keys if not k.startswith(".")}, commands


def fit_hud(bundle: dict[str, Any], game: dict[str, Any], own: set[str], keys: dict[str, str]) -> list[str]:
    """A HUD must not lie: an element that only shows values this game does not have goes away, and a skill shows the key that the game really uses."""
    known, hidden = set(game["state"]) | {x["key"] for x in game["lists"]} | set(game["reads"]) | own, []

    def idle(n: dict[str, Any]) -> bool:
        used, commands = _uses(n)
        if not used:
            return n.get("id") == "minimap"                                                     # a fixed example picture
        answered = [c for c in commands if (x := c.partition(":"))[0] in game["commands"] and not any(k.startswith(x[2] + ".") for k in used if x[2])]
        return not used & known and not answered

    def clean(n: dict[str, Any], depth: int) -> None:
        if depth >= 2:                                                                          # the root, the safe area and its corners stay
            hidden.extend(c["id"] for c in n.get("children", []) if idle(c))
            n["children"] = [c for c in n.get("children", []) if not idle(c)] if "children" in n else []
        for c in n.get("children", []):
            if str(c.get("id")).startswith("skill_") and (key := keys.get(c["id"][6:])):
                for t in (t for k in c.get("children", []) if k.get("id") == "key" for t in k.get("children", [])):
                    t["text"] = key
            if not c.get("component"):                                                          # the parts of a component have to stay as in its prefab
                clean(c, depth + 1)
        if not n.get("children"):
            n.pop("children", None)
    for s in bundle["screens"]:
        if s["type"] == "hud":
            clean(s["tree"], 0)
            s["hash"] = hashlib.sha256(json.dumps(s["tree"], sort_keys=True).encode()).hexdigest()[:16]      # the builder of UI Studio skips screens that did not change
    return hidden


def integrate_ui(p: Path, ui: str) -> dict[str, Any]:
    """`ui` is a UI Studio project, a ui_spec.json or the unity_build.json of a bundle. The example values of UI Studio are not taken over."""
    projects.writable(p)
    cfg, game, spec = _accepts(p, "ui"), signals(p), ui_spec(ui)
    folder = OUTPUT / p.name / "ui"
    shutil.rmtree(folder, ignore_errors=True)
    projects.install(p, ["signals"])
    contract = read_json(next(a["file_path"] for a in _ui_job("ui.bind_ui_data", spec, folder, {})["artifacts"] if a["artifact_type"] == "ui-studio.data_contract"))
    backup, manifest = p / "Packages" / "manifest.json.uistudio-backup", p / "Packages" / "manifest.json"
    had_backup = backup.exists()
    home = str(_ui_job("ui.integrate_ui_screen", spec, folder, {"unity_project": str(p), "confirm": True})["output"]["folder"])
    if not had_backup:
        backup.unlink(missing_ok=True)
    # A copy instead of the link that UI Studio writes: the game has to open and build without the other studio.
    _replace_folder(root_of("ui") / "EngineIntegration" / "Unity" / UI_PACKAGE, p / "Packages" / UI_PACKAGE, "Demo", "Tests")
    man = read_json(manifest)
    man["dependencies"].pop(UI_PACKAGE, None)
    write_json(manifest, man)
    essentials(p)
    bundle = read_json(p / home / "bundle.json")
    keys = sorted(set(contract["ui_state"]) | {k for k in contract["data"] if k.startswith("settings.")})
    hidden = fit_hud(bundle, game, set(keys), cfg.get("keys", {}))
    write_json(p / home / "bundle.json", bundle)
    huds, shown = {x["id"] for x in bundle["screens"] if x["type"] == "hud"}, set().union(*(_uses(x["tree"])[0] for x in bundle["screens"] if x["type"] == "hud"), set())
    for part in ("data", "lists"):
        contract[part] = {k: v for k, v in contract[part].items() if k in shown or not set(v["used_by"]) <= huds}
    values = {k: v for k in keys if k not in ("settings.music", "settings.sfx") and (v := _look(bundle["data"], k)) is not None}      # the volume belongs to the sound package
    write_json(p / home / "own_state.json", values)
    cmd = {"command": "integrate_ui", "bundle": f"{home}/bundle.json", "scene": cfg["scene"], "screens": [{"id": s["id"], "type": s["type"]} for s in bundle["screens"]], "own_keys": keys}
    r = unity.commands(p, [cmd], "ui")
    done = r["results"][0]["output"]
    d = projects.meta(p)
    d["ui"] = {**cmd, "build": False, "project_id": bundle["project_id"]}
    write_json(p / projects.META, d)
    return {"ui": bundle["project_id"], "scene": done["scene"], "screens": done["screens"], "start": done["start"], "folder": home, "hidden": hidden, "scene_problems": done["problems"], "warnings": compare_ui(game, contract, bundle), "seconds": r["seconds"], "log": r["log"]}


# --- Audio Studio ---------------------------------------------------------------------------------------------------

def audio_builds() -> list[dict[str, Any]]:
    return [{"name": f.parent.name, "path": str(f.parent), "events": len(read_json(f)["events"])} for f in sorted((root_of("audio") / "Output").glob("*/audio_event_manifest.json"))]


def _unpack(z: Path, to: Path) -> None:
    with zipfile.ZipFile(z) as f:
        for i in f.infolist():
            name = PurePosixPath(i.filename.replace("\\", "/"))
            if name.is_absolute() or ".." in name.parts or ":" in i.filename:
                raise StudioError("UNSAFE_ARCHIVE", f"{z.name}에 폴더 밖을 가리키는 경로가 있다: {i.filename}")
        if sum(i.file_size for i in f.infolist()) > 4 * 2**30:
            raise StudioError("ARCHIVE_TOO_LARGE", f"{z.name}: 풀면 4GB가 넘는다")
        f.extractall(to)


def audio_build(audio: str, to: Path) -> Path:
    """A copy of the build: the export writes next to it, and other studios' folders are not ours to write in."""
    src = Path(audio)
    if not any(c in audio for c in "/\\"):
        hit = next((x for x in audio_builds() if x["name"] == audio.lower()), None)
        if hit is None:
            raise StudioError("AUDIO_NOT_FOUND", f"Audio Studio 빌드 '{audio}'가 없다", "not_found", known=[x["name"] for x in audio_builds()])
        src = Path(hit["path"])
    if not src.exists():
        raise StudioError("AUDIO_NOT_FOUND", f"{src}가 없다", "not_found")
    shutil.rmtree(to, ignore_errors=True)
    to.mkdir(parents=True)
    if src.is_file():
        if not zipfile.is_zipfile(src):
            raise StudioError("AUDIO_FORMAT", f"{src.name}은 Audio Studio 빌드(zip)가 아니다")
        _unpack(src, to)
        found = sorted(to.rglob("audio_event_manifest.json"), key=lambda f: len(f.parts))
        if not found:
            raise StudioError("AUDIO_FORMAT", f"{src.name}에 audio_event_manifest.json이 없다")
        return found[0].parent
    if not (src / "audio_event_manifest.json").exists():
        raise StudioError("AUDIO_FORMAT", f"{src}에 audio_event_manifest.json이 없다")
    for x in ("audio_event_manifest.json", "Engine", "Reports"):
        (shutil.copytree if (src / x).is_dir() else shutil.copyfile)(src / x, to / x)
    return to


def pair_sounds(cues: list[str], sounds: list[str]) -> tuple[dict[str, str], list[str]]:
    """Cue to sound, and the cues that stay silent. The same name always wins."""
    pairs, silent = {}, []
    for c in cues:
        hit = c if c in sounds else next((s for pattern in SUBSTITUTES.get(c, []) for s in sounds if fnmatch(s, pattern)), None)
        if hit:
            pairs[c] = hit
        else:
            silent.append(c)
    return pairs, silent


def integrate_audio(p: Path, audio: str) -> dict[str, Any]:
    """`audio` is an Audio Studio build: its name, its folder or the zip that Core registers."""
    projects.writable(p)
    cfg, game = _accepts(p, "audio"), signals(p)
    folder = OUTPUT / p.name / "audio"
    build = audio_build(audio, folder / "build")
    out = _run("audio", ["export", "--engine", "unity", "--build", str(build)], "Audio Studio export")
    package = build / "Unity" / "unity_audio_package.json"
    if not package.exists():
        raise StudioError("STUDIO_FAILED", "Audio Studio가 Unity 패키지를 만들지 않았다", "tool_failure", output=out[-1500:])
    name = check_id(read_json(package)["projectId"], "audio project id")
    projects.install(p, ["signals"])
    _replace_folder(build / "Unity" / AUDIO_PACKAGE, p / "Packages" / AUDIO_PACKAGE, "Tests")
    sounds = [e["event_id"] for e in read_json(build / "audio_event_manifest.json")["events"]]
    pairs, silent = pair_sounds([*game["cues"], *SCREEN_CUES], sounds)
    cmd = {"command": "integrate_audio", "audio_project": name, "scene": cfg["scene"], "pairs": {c: s for c, s in pairs.items() if c != s}}
    r = unity.commands(p, [{**cmd, "package": str(package)}], "audio")
    done = r["results"][0]["output"]
    shutil.rmtree(build, ignore_errors=True)                                                      # Unity has its own copy of the clips now
    d = projects.meta(p)
    d["audio"] = {**cmd, "import": False}
    write_json(p / projects.META, d)
    substitutes = {c: s for c, s in pairs.items() if c != s}
    return {"audio": name, "scene": done["scene"], "prefab": done["prefab"], "imported": done["import"], "sounds": len(sounds), "exact": len(pairs) - len(substitutes), "substitutes": substitutes, "unused": sorted(set(sounds) - set(pairs.values())),
            "scene_problems": done["problems"], "warnings": [f"맞는 소리가 없는 사건: {c}" for c in silent], "seconds": r["seconds"], "log": r["log"]}
