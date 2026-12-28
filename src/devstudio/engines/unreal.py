"""Everything that starts Unreal: create from a C++ kit, compile, build levels with editor Python, automation tests, packaging, and playing the package. Nothing here opens an editor window. Agents do not write Unreal C++ yet."""
from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
import time
import uuid
from pathlib import Path
from typing import Any

from ..util import FRAMEWORK, KITS, LOGS, PROJECTS, WORKSPACE, StudioError, ascii_path, check_id, config, need_disk, now, read_json, write_json

KIT = "unreal_action3d"
BUILD_DISK_MB = 10000                 # cooked data, shaders and the archive


def root() -> Path | None:
    p = Path(config().get("unreal", {}).get("root", ""))
    return p if (p / "Engine" / "Binaries" / "Win64" / "UnrealEditor-Cmd.exe").exists() else None


def toolchain() -> dict[str, Any]:
    """The C++ compiler that Unreal would need for C++ projects."""
    found = sorted(Path(r"C:\Program Files\Microsoft Visual Studio").glob("*/*/VC/Tools/MSVC/*/bin/Hostx64/x64/cl.exe"))
    return {"msvc": [re.search(r"MSVC\\([^\\]+)", str(f)).group(1) for f in found], "windows_sdk": Path(r"C:\Program Files (x86)\Windows Kits\10\Include").exists()}  # type: ignore[union-attr]


def status() -> dict[str, Any]:
    r = root()
    if r is None:
        return {"installed": False, "note": "Unreal이 설정한 경로에 없다"}
    v = json.loads((r / "Engine" / "Build" / "Build.version").read_text(encoding="utf-8"))
    t = toolchain()
    return {"installed": True, "version": f"{v['MajorVersion']}.{v['MinorVersion']}.{v['PatchVersion']}", "path": str(r), "toolchain": t, "official_mcp_plugin": (r / "Engine" / "Plugins" / "Experimental" / "ToolsetRegistry").exists(),
            "note": f"{v['MajorVersion']}.{v['MinorVersion']} 설치됨. 키트로 생성, 컴파일, 맵 통합, 자동 시험, Windows 빌드와 실행을 지원한다. 에이전트의 기능 구현은 Unity만 지원한다. C++ 컴파일러: {', '.join(t['msvc']) or '없음'}"}


def ready() -> dict[str, Any]:
    """Can a C++ project be made on this computer?"""
    if root() is None:
        return {"ok": False, "reason": "Unreal이 설정한 경로에 없다"}
    t = toolchain()
    if not t["msvc"] or not t["windows_sdk"]:
        return {"ok": False, "reason": "Unreal C++에 필요한 Visual Studio C++ 도구나 Windows SDK가 없다"}
    return {"ok": True, "reason": ""}


def run_python(project: Path, script: Path, timeout: float = 600, env: dict[str, str] | None = None, result_var: str = "AIGS_RESULT") -> dict[str, Any]:
    """The script writes its answer as JSON to the file that the variable `result_var` names."""
    r = root()
    if r is None:
        raise StudioError("ENGINE_MISSING", "Unreal이 없다", "unavailable")
    need_disk(2500)
    result = WORKSPACE / "requests" / f"ue-{uuid.uuid4().hex[:8]}.json"
    result.parent.mkdir(parents=True, exist_ok=True)
    # Forward slashes: Unreal reads a backslash followed by u in a script argument as the start of a unicode escape.
    log = LOGS / "unreal" / f"{project.stem}-{time.strftime('%Y%m%d-%H%M%S')}.log"
    log.parent.mkdir(parents=True, exist_ok=True)
    cmd = [str(r / "Engine/Binaries/Win64/UnrealEditor-Cmd.exe"), str(project), "-run=pythonscript", f"-script={script.as_posix()}", "-unattended", "-nosplash", "-nullrhi", "-nop4", f"-abslog={log}"]
    t0 = time.monotonic()
    p = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, env={**os.environ, **(env or {}), result_var: str(result)})
    try:
        code = p.wait(timeout)
    except subprocess.TimeoutExpired:
        subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True)
        raise StudioError("UNREAL_TIMEOUT", f"{timeout:.0f}초 안에 끝나지 않았다", "tool_failure", log=str(log)) from None
    text = log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""
    if not result.exists():
        raise StudioError("UNREAL_FAILED", f"스크립트가 결과를 남기지 않았다 (exit {code})", "tool_failure", log=str(log), errors=[x for x in text.splitlines() if "Error:" in x][:15])
    out = json.loads(result.read_text(encoding="utf-8"))
    result.unlink()
    return {**out, "seconds": round(time.monotonic() - t0, 1), "log": str(log)}


def _need() -> Path:
    if (r := root()) is None:
        raise StudioError("ENGINE_MISSING", "Unreal이 없다", "unavailable")
    need_disk(2500)
    return r


def is_project(p: Path) -> bool:
    return any(p.glob("*.uproject"))


def kit_of(kit_id: str) -> dict[str, Any]:
    from ..projects import kits
    if kit_id not in (all_ := kits("unreal")):
        raise StudioError("KIT_NOT_FOUND", f"Unreal Starter Kit '{kit_id}'가 없다", "not_found", known=list(all_))
    return all_[kit_id]


def create(pid: str, kit: str = KIT, title: str | None = None) -> Path:
    """Copy the kit and its plugin into a new project. Existing projects are left alone. Nothing is compiled yet."""
    p = PROJECTS / check_id(pid, "project id")
    if p.exists():
        raise StudioError("PROJECT_EXISTS", f"'{pid}'가 이미 있다", "conflict")
    k, version = kit_of(kit), json.loads((_need() / "Engine/Build/Build.version").read_text(encoding="utf-8"))
    shutil.copytree(k["path"], p, ignore=shutil.ignore_patterns("kit.json", "Binaries", "Intermediate", "Saved", "DerivedDataCache"))
    for name in k["plugins"]:
        shutil.copytree(FRAMEWORK.parent / "Unreal" / name, p / "Plugins" / name)
    title = " ".join((title or pid).split())
    (p / "Config" / "DefaultGame.ini").write_text(f"[/Script/EngineSettings.GeneralProjectSettings]\nProjectName={title}\nProjectDisplayedTitle=NSLOCTEXT(\"\", \"Title\", {json.dumps(title, ensure_ascii=False)})\n", encoding="utf-8")
    write_json(p / "devstudio.json", {"project_id": pid, "title": title, "engine": "unreal", "engine_version": f"{version['MajorVersion']}.{version['MinorVersion']}.{version['PatchVersion']}", "dimension": k["dimension"], "kit": k["kit_id"], "modules": [], "plugins": k["plugins"], "map": k["map"], "created": now()})
    return p


def setup_project(p: Path) -> dict[str, Any]:
    """Compile the C++ and build the map of the kit. The editor cannot load the project before it is compiled."""
    c = compile_project(p)
    if not c["ok"]:
        raise StudioError("COMPILE_FAILED", f"C++ 컴파일 오류 {len(c['errors'])}개", "tool_failure", errors=c["errors"], log=c["log"])
    k = kit_of(read_json(p / "devstudio.json")["kit"])
    m = run_python(project_file(p), ascii_path(p, "ue") / k["setup_script"])
    if not m.get("ok"):
        raise StudioError("UNREAL_FAILED", f"기본 맵을 만들지 못했다: {m.get('error')}", "tool_failure", log=m["log"])
    return {"compile_seconds": c["seconds"], "map": m["map"], "actors": len(m["actors"]), "seconds": round(c["seconds"] + m["seconds"], 1)}


def set_default_map(p: Path, level: str) -> None:
    f = p / "Config" / "DefaultEngine.ini"
    t, n = re.subn(r"(?m)^(GameDefaultMap|EditorStartupMap)=.*$", rf"\1={level}", f.read_text(encoding="utf-8"))
    if n < 2:
        raise StudioError("BAD_PROJECT", f"{f.name}에 기본 맵 설정이 없다")
    f.write_text(t, encoding="utf-8")


def default_map(p: Path) -> str:
    m = re.search(r"(?m)^GameDefaultMap=(\S+)", (p / "Config" / "DefaultEngine.ini").read_text(encoding="utf-8"))
    if not m:
        raise StudioError("BAD_PROJECT", "DefaultEngine.ini에 GameDefaultMap이 없다")
    return m.group(1).split(".")[0]


def project_file(p: Path) -> Path:
    if not (f := next(iter(sorted(ascii_path(p, "ue").glob("*.uproject"))), None)):
        raise StudioError("PROJECT_NOT_FOUND", f"Unreal 프로젝트가 없다: {p}", "not_found")
    return f


def _run(cmd: list[str], log: Path, timeout: float) -> tuple[int, float]:
    log.parent.mkdir(parents=True, exist_ok=True)
    t0 = time.monotonic()
    with open(log, "wb") as f:
        p = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=f, stderr=subprocess.STDOUT)
        try:
            return p.wait(timeout), round(time.monotonic() - t0, 1)
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True)
            raise StudioError("UNREAL_TIMEOUT", f"{timeout:.0f}초 안에 끝나지 않았다", "tool_failure", log=str(log)) from None


def _log(p: Path, name: str) -> Path:
    return LOGS / "unreal" / f"{p.name}-{name}-{time.strftime('%Y%m%d-%H%M%S')}.log"


def read_log(log: Path) -> str:
    """The build tool writes UTF-8 and the compiler the code page of Windows, in one file."""
    def line(b: bytes) -> str:
        try:
            return b.decode("utf-8")
        except UnicodeDecodeError:
            return b.decode("mbcs" if os.name == "nt" else "cp949", errors="replace")
    return "\n".join(line(b) for b in log.read_bytes().splitlines()) if log.exists() else ""


ERROR = re.compile(r"^\s*(?:(?P<file>[A-Za-z]:[^()]*?|[^()\s][^()]*?)\((?P<line>\d+)(?:,\d+)?\)\s*:\s*|[^\s:()]+\.(?:obj|lib|exe|dll)\s*:\s*)?(?:fatal )?error\s*(?P<code>[A-Z]+\d+)?\s*:\s*(?P<message>.+)$", re.I)


def parse_errors(text: str, p: Path) -> list[dict[str, Any]]:
    """The same fields as the Unity errors, so that `errors` explains both. Repeats of the same line are dropped."""
    out: list[dict[str, Any]] = []
    bases = [str(x).replace("\\", "/").rstrip("/").lower() + "/" for x in {p, p.resolve(), ascii_path(p, "ue")}]
    for x in text.splitlines():
        if not (m := ERROR.match(x)):
            continue
        file, code = (m["file"] or "").replace("\\", "/"), (m["code"] or "").upper()
        for b in bases:
            if file.lower().startswith(b):
                file = file[len(b):]
        kind = "link" if code.startswith("LNK") else "reflection" if not code and file.endswith(".h") else "syntax_or_type" if code.startswith("C") else "build"
        row = {"level": "error", "file": file, "line": int(m["line"] or 0), "code": code, "message": m["message"].strip()[:400], "category": kind}
        if row not in out:
            out.append(row)
    return out


def compile_project(p: Path, timeout: float = 1800) -> dict[str, Any]:
    r, f, log = _need(), project_file(p), _log(p, "compile")
    code, sec = _run([str(r / "Engine/Build/BatchFiles/Build.bat"), f"{f.stem}Editor", "Win64", "Development", f"-Project={f}", "-WaitMutex", "-NoHotReload"], log, timeout)
    errors = parse_errors(read_log(log), p)
    return {"ok": code == 0, "exit_code": code, "errors": errors[:30], "seconds": sec, "log": str(log)}


def run_tests(p: Path, prefix: str = "AIGS.", timeout: float = 900) -> dict[str, Any]:
    r, f, log = _need(), project_file(p), _log(p, "test")
    report = LOGS / "tests" / log.stem
    code, sec = _run([str(r / "Engine/Binaries/Win64/UnrealEditor-Cmd.exe"), str(f), f"-ExecCmds=Automation RunTests {prefix};Quit", "-testexit=Automation Test Queue Empty", f"-ReportExportPath={report}", "-unattended", "-nullrhi", "-nosplash", "-nosound", "-nop4", "-stdout"], log, timeout)
    if not (report / "index.json").exists():
        raise StudioError("TESTS_DID_NOT_RUN", f"시험 결과 파일이 없다 (exit {code})", "tool_failure", log=str(log), tail=log.read_text(encoding="utf-8", errors="replace")[-1500:])
    cases = [{"name": t["fullTestPath"], "result": "Passed" if t["state"] == "Success" else "Failed", "seconds": t.get("duration", 0), "message": "; ".join(e["event"]["message"] for e in t.get("entries", []) if e["event"]["type"] == "Error")[:1500]} for t in read_json(report / "index.json")["tests"]]
    n = sum(c["result"] == "Passed" for c in cases)
    return {"ok": bool(cases) and n == len(cases), "total": len(cases), "passed": n, "failed": len(cases) - n, "cases": cases, "seconds": sec, "log": str(log), "report": str(report / "index.json"), "mode": "Unreal Automation"}


def package(p: Path, output: Path, development: bool = False, timeout: float = 5400) -> dict[str, Any]:
    """Compile the game, cook its default map and write a Windows folder that runs without the engine."""
    r, f, log = _need(), project_file(p), _log(p, "build-windows")
    need_disk(BUILD_DISK_MB)
    level = default_map(p)
    shutil.rmtree(output, ignore_errors=True)
    output.mkdir(parents=True)
    to = ascii_path(output, "ue-output", f"{p.name}-{output.name}")
    kind = "Development" if development else "Shipping"
    code, sec = _run([str(r / "Engine/Build/BatchFiles/RunUAT.bat"), "BuildCookRun", f"-project={f}", "-noP4", "-platform=Win64", f"-clientconfig={kind}", "-build", "-cook", f"-map={level}", "-stage", "-pak", "-iostore", "-package", "-archive", f"-archivedirectory={to}", "-prereqs", "-unattended", "-utf8output", "-nocompileeditor"], log, timeout)
    text = read_log(log)
    if code != 0:
        lines = [x.strip()[:400] for x in text.splitlines() if re.search(r"\bError:|AutomationTool exiting|ERROR:", x)]
        raise StudioError("BUILD_FAILED", f"Unreal 빌드가 실패했다 (exit {code})", "tool_failure", errors=(parse_errors(text, p) or lines)[:20], log=str(log), tail=text[-1200:])
    exe = game_exe(output)
    files = [x for x in output.rglob("*") if x.is_file()]
    warnings = re.findall(r"Success - \d+ error\(s\), (\d+) warning\(s\)", text)
    return {"ok": True, "platform": "windows", "engine": "unreal", "configuration": kind, "output": output.as_posix(), "executable": exe.relative_to(output).as_posix(), "map": level, "bytes": sum(x.stat().st_size for x in files), "files": len(files), "cook_warnings": int(warnings[-1]) if warnings else None, "wall_seconds": sec, "log": str(log)}


def game_exe(folder: Path) -> Path:
    """The game itself. The small program next to the folder only starts this one."""
    found = sorted(folder.glob("*/*/Binaries/Win64/*.exe"))
    if not found:
        raise StudioError("BUILD_NOT_FOUND", f"{folder}에 Unreal 실행 파일이 없다", "not_found")
    return found[0]


def is_build(folder: Path) -> bool:
    return any(folder.glob("*/*/Binaries/Win64/*.exe"))


def play(folder: Path, seconds: float = 8, screenshot: Path | None = None) -> dict[str, Any]:
    """Start the package, let it take a picture and measure itself, then close it. The first start may compile shaders."""
    exe, shot = game_exe(folder), screenshot or WORKSPACE / "requests" / f"play-{uuid.uuid4().hex[:8]}.png"
    report, log = shot.with_suffix(".json"), LOGS / "player" / f"{folder.parent.name}-unreal-{time.strftime('%Y%m%d-%H%M%S')}.log"
    for x in (shot.parent, log.parent):
        x.mkdir(parents=True, exist_ok=True)
    for x in (shot, report):
        x.unlink(missing_ok=True)
    # One string, because Unreal wants the quotes around the value and not around the whole argument.
    cmd = f'"{exe}" -windowed -ResX=1280 -ResY=720 -nosplash -unattended -AIGSShot="{shot.as_posix()}" -AIGSShotAt={max(4.0, seconds - 1)} -abslog="{log.as_posix()}"'
    p, t0, code = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL), time.monotonic(), None
    try:
        while (gone := time.monotonic() - t0) < seconds or (not shot.exists() and gone < max(seconds, 120)):
            if (code := p.poll()) is not None:
                break
            time.sleep(0.25)
        if code is None:
            time.sleep(1)
            code = p.poll()
    finally:
        if p.poll() is None:
            subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True)
            p.wait(15)
    text = read_log(log)                                       # a Shipping build writes no log
    bad = [x for x in text.splitlines() if re.search(r"Fatal error|Ensure condition failed|Assertion failed|LogWindows: Error|: Error: ", x)]
    seen = read_json(report) if report.exists() else {}
    ok = code is None and not bad and shot.exists() and bool(seen.get("player"))
    out = {"ok": ok, "ended_early": code is not None, "exit_code": code, "errors": bad[:20], "log": str(log) if text else None, "screenshot": str(shot) if screenshot and shot.exists() else None, "measured": seen}
    report.unlink(missing_ok=True)
    if screenshot is None:
        shot.unlink(missing_ok=True)
    return out


def editor() -> Path:
    """The editor program, when this computer can also compile a project."""
    if not (r := ready())["ok"]:
        raise StudioError("ENGINE_MISSING", r["reason"], "unavailable")
    return _need() / "Engine" / "Binaries" / "Win64" / "UnrealEditor.exe"


def pictures(p: Path, level: str, views: dict[str, dict[str, Any]], folder: Path, wait: float = 9, timeout: float = 600) -> dict[str, Any]:
    """Run the level uncooked in a window and photograph it: from the player, from every view, and from the first view twice, some seconds apart.
    `views` are in metres on the axes of Unreal, as in scene.json."""
    exe, first = editor(), next(iter(views))
    order = [first, *list(views)[1:], first, first]            # the first one is thrown away: shaders still compile
    names = ["warmup", *list(views)[1:], first, f"{first}_later"]
    cams = ";".join(",".join([f"v{i}", *(f"{c * 100:.0f}" for c in (*views[v]["at"], *views[v]["to"])), str(views[v]["fov"])]) for i, v in enumerate(order))
    folder.mkdir(parents=True, exist_ok=True)
    for x in folder.glob("shot*"):
        x.unlink()                                             # a picture of an earlier run must not pass for this one
    shot, log = folder / "shot.png", _log(p, "pictures")
    log.parent.mkdir(parents=True, exist_ok=True)
    cmd = f'"{exe}" "{project_file(p)}" {level} -game -windowed -ResX=1280 -ResY=720 -nosplash -unattended -nosound -AIGSShot="{shot.as_posix()}" -AIGSShotAt={wait:g} -AIGSViews="{cams}" -abslog="{log.as_posix()}"'
    q, t0 = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL), time.monotonic()
    try:
        while not shot.exists() and q.poll() is None and time.monotonic() - t0 < timeout:
            time.sleep(0.4)
        time.sleep(1.5)                                        # the last file is still being written
    finally:
        if q.poll() is None:
            subprocess.run(["taskkill", "/PID", str(q.pid), "/T", "/F"], capture_output=True)
            q.wait(15)
    lines = [x for x in read_log(log).splitlines() if "Error:" in x or "Failed to compile" in x]
    errors = list(dict.fromkeys(re.sub(r"^(\[[^\]]*\])+", "", x)[:300] for x in lines))[:10]
    taken = {"player": shot, **{n: folder / f"shot_v{i}.png" for i, n in enumerate(names) if i}}
    if missing := [n for n, f in taken.items() if not f.exists()]:
        raise StudioError("PICTURES_FAILED", f"게임 화면을 찍지 못했다: {', '.join(missing)}", "tool_failure", log=str(log), errors=errors)
    report = shot.with_suffix(".json")
    return {"pictures": {n: str(f) for n, f in taken.items()}, "fps": read_json(report).get("fps") if report.exists() else None, "errors": errors, "log": str(log)}


def clean(p: Path) -> dict[str, Any]:
    """Delete only what Unreal makes again from the sources. Saved stays: it holds settings and backups."""
    if b"UnrealEditor" in subprocess.run(["tasklist", "/FO", "CSV", "/NH"], capture_output=True).stdout:
        raise StudioError("EDITOR_OPEN", "Unreal 에디터가 열려 있다. 닫은 뒤 다시 실행한다", "conflict")
    before, removed = shutil.disk_usage(p).free, []
    for d in (p, *(x for x in (p / "Plugins").glob("*") if x.is_dir())):
        for n in ("Binaries", "Intermediate", "DerivedDataCache"):
            if (d / n).is_dir() and not (d / n).is_symlink():
                shutil.rmtree(d / n, ignore_errors=True)
                removed.append((d / n).relative_to(p).as_posix())
    return {"project": p.name, "removed": removed, "freed_mb": max(0, (shutil.disk_usage(p).free - before) // 2**20), "next": "compile"}
