"""Drives the real Unity editor in batch mode and reads back what happened. Nothing here reports success without a result file or log from Unity."""
from __future__ import annotations

import json
import os
import re
import subprocess
import time
import uuid
import xml.etree.ElementTree as ET
from contextlib import contextmanager
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Any, Iterator

from ..util import LOGS, ROOT, WORKSPACE, StudioError, config, ascii_path, need_disk, read_json, write_json

HUB = Path(os.environ.get("UNITY_HUB_EDITORS", r"C:\Program Files\Unity\Hub\Editor"))
_CS = re.compile(r"^(?P<file>.*?\.cs)\((?P<line>\d+),(?P<col>\d+)\): (?P<level>error|warning) (?P<code>[A-Z]+\d+): (?P<msg>.*?)\s*$", re.M)
MODULES = {"windows": "windowsstandalonesupport", "webgl": "WebGLSupport", "android": "AndroidPlayer", "ios": "iOSSupport"}


def editors() -> dict[str, dict[str, Any]]:
    out = {}
    if HUB.exists():
        for d in sorted(HUB.iterdir()):
            exe = d / "Editor" / "Unity.exe"
            if exe.exists():
                eng = d / "Editor" / "Data" / "PlaybackEngines"
                out[d.name] = {"path": str(exe), "platforms": [k for k, v in MODULES.items() if (eng / v).exists()]}
    return out


def project_version(project: Path) -> str:
    f = project / "ProjectSettings" / "ProjectVersion.txt"
    m = re.search(r"m_EditorVersion:\s*(\S+)", f.read_text(encoding="utf-8")) if f.exists() else None
    if not m:
        raise StudioError("NOT_A_UNITY_PROJECT", f"{project}는 Unity 프로젝트가 아니다")
    return m.group(1)


def editor_for(project: Path) -> Path:
    v, found = project_version(project), editors()
    if v not in found:
        raise StudioError("ENGINE_MISSING", f"Unity {v}가 설치되어 있지 않다", "unavailable", installed=list(found))
    return Path(found[v]["path"])


@dataclass
class Diagnostic:
    file: str
    line: int
    column: int
    level: str
    code: str
    message: str
    category: str = ""


# Which specialist looks at it, and what kind of fix is likely. Derived from the compiler code, not from guessing at the text.
_KINDS = [
    ("syntax", r"CS1(00[0-9]|01[0-9]|02[0-9]|03[0-9]|5\d\d)|CS8(0\d\d|1\d\d|4\d\d)"), ("missing_reference", r"CS(0246|0234|0103|0012|0400)"),
    ("api_compatibility", r"CS(0117|1061|0619|0618|1501|7036|0122|0115)"), ("type", r"CS(0029|0266|1503|0019|0165|0161|0535|0534|0050|0051)"), ("assembly", r"CS(0006|0009|0433|0436|1704|0101)"),
]


def categorize(code: str) -> str:
    return next((k for k, rx in _KINDS if re.fullmatch(rx, code)), "other")


def parse_log(text: str) -> list[Diagnostic]:
    seen, out = set(), []
    for m in _CS.finditer(text):
        key = (m["file"], m["line"], m["col"], m["code"])
        if key not in seen:
            seen.add(key)
            out.append(Diagnostic(m["file"].replace("\\", "/"), int(m["line"]), int(m["col"]), m["level"], m["code"], m["msg"], categorize(m["code"])))
    return out


def log_problems(text: str) -> list[dict[str, str]]:
    """Failures that are not C# errors."""
    out = []
    for cat, rx in (("package", r"An error occurred while resolving packages:[\s\S]{0,1200}?(?=\n\n|\Z)"), ("assembly", r"^Assembly with name .* already exists.*$"), ("assembly", r"^.*asmdef.*(?:error|not found|cyclic).*$"),
                    ("license", r"^.*(?:No valid Unity Editor license found).*$"), ("editor", r"^(?:Aborting batchmode due to.*|Multiple Unity instances cannot open the same project.*|Fatal Error!.*)$"),
                    ("shader", r"^Shader error in .*$")):
        for m in re.finditer(rx, text, re.M):
            item = {"category": cat, "message": m.group(0).strip()[:1500]}
            if item not in out:
                out.append(item)
    return out


@contextmanager
def project_lock(project: Path) -> Iterator[None]:
    """One writer per project, across processes. Unity has its own lock, but it fails late and with an unclear message."""
    f = WORKSPACE / "locks" / f"{re.sub(r'[^A-Za-z0-9_-]', '_', project.name)}.lock"
    f.parent.mkdir(parents=True, exist_ok=True)
    fh = open(f, "a+")
    try:
        if os.name == "nt":
            import msvcrt
            fh.seek(0)
            msvcrt.locking(fh.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(fh, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError:
        fh.close()
        raise StudioError("PROJECT_BUSY", f"다른 작업이 '{project.name}'을 쓰고 있다", "conflict") from None
    try:
        yield
    finally:
        if os.name == "nt":
            fh.seek(0)
            msvcrt.locking(fh.fileno(), msvcrt.LK_UNLCK, 1)
        fh.close()


def editor_open(project: Path) -> bool:
    f = project / "Temp" / "UnityLockfile"
    if not f.exists():
        return False
    try:
        with open(f, "r+b"):
            return False
    except OSError:
        return True


@dataclass
class Run:
    exit_code: int
    seconds: float
    log_file: str
    log: str

    @property
    def diagnostics(self) -> list[Diagnostic]:
        return parse_log(self.log)


def batch(project: Path, args: list[str], label: str, timeout: float | None = None, graphics: bool = True, target: str | None = None) -> Run:
    """Start Unity once. The log always goes to a file, also when Unity crashes or is stopped."""
    exe = editor_for(project)
    if editor_open(project):
        raise StudioError("EDITOR_OPEN", f"'{project.name}'이 Unity 에디터에 열려 있다. 에디터를 닫고 다시 실행한다", "conflict")
    need_disk(config().get("unity", {}).get("min_free_disk_mb", 2500))
    log = LOGS / "unity" / f"{project.name}-{label}-{time.strftime('%Y%m%d-%H%M%S')}-{uuid.uuid4().hex[:4]}.log"
    log.parent.mkdir(parents=True, exist_ok=True)
    cmd = [str(exe), "-batchmode", "-projectPath", str(project), "-logFile", str(log), *(["-buildTarget", target] if target else []), *([] if graphics else ["-nographics"]), *args]
    t0 = time.monotonic()
    with project_lock(project):
        p = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        try:
            code = p.wait(timeout or config().get("unity", {}).get("batch_timeout_seconds", 1800))
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True)
            raise StudioError("UNITY_TIMEOUT", f"Unity가 {timeout:.0f}초 안에 끝나지 않았다", "tool_failure", log=str(log)) from None
        except BaseException:
            subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True)
            raise
    text = log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""
    return Run(code, round(time.monotonic() - t0, 1), str(log), text)


def compile_errors(run: Run) -> list[dict]:
    return [asdict(d) for d in run.diagnostics if d.level == "error"]


def commands(project: Path, cmds: list[dict[str, Any]], label: str = "commands", timeout: float | None = None, target: str | None = None) -> dict[str, Any]:
    """Run com.aigamestudio.tools commands in one editor start."""
    d = WORKSPACE / "requests"
    rid = uuid.uuid4().hex[:8]
    req, res = write_json(d / f"{rid}.json", {"commands": cmds}), d / f"{rid}.result.json"
    r = batch(project, ["-executeMethod", "AIGameStudio.Tools.StudioCli.Run", "-aigsRequest", str(req), "-aigsResult", str(res)], label, timeout, target=target)
    req.unlink(missing_ok=True)
    if not res.exists():
        errors = compile_errors(r)
        raise StudioError("COMPILE_FAILED" if errors else "UNITY_FAILED", f"컴파일 오류 {len(errors)}개" if errors else f"Unity가 결과를 남기지 않고 끝났다 (exit {r.exit_code})", "tool_failure",
                          errors=errors[:40], problems=log_problems(r.log), log=r.log_file, tail=r.log[-1500:] if not errors else "")
    out = read_json(res)
    res.unlink(missing_ok=True)
    out.update(seconds=r.seconds, log=r.log_file)
    if not out["ok"]:
        bad = out["results"][-1]
        raise StudioError("EDITOR_COMMAND_FAILED", f"{bad['command']}: {bad['error']['message']}", "tool_failure", detail=bad["error"].get("detail"), log=r.log_file, results=out["results"])
    return out


def compile_project(project: Path) -> dict[str, Any]:
    r = batch(project, ["-quit"], "compile", graphics=False)
    errors = compile_errors(r)
    warnings = [asdict(d) for d in r.diagnostics if d.level == "warning" and "/com.unity." not in d.file and "PackageCache" not in d.file]
    problems = log_problems(r.log)
    return {"ok": r.exit_code == 0 and not errors, "errors": errors, "warnings": warnings[:50], "problems": problems, "seconds": r.seconds, "exit_code": r.exit_code, "log": r.log_file}


def parse_results(xml: Path) -> dict[str, Any]:
    root = ET.parse(xml).getroot()
    cases = []
    for c in root.iter("test-case"):
        f = c.find("failure")
        cases.append({"name": c.get("fullname"), "result": c.get("result"), "seconds": float(c.get("duration") or 0),
                      "message": (f.findtext("message") or "").strip()[:1500] if f is not None else "", "stack": (f.findtext("stack-trace") or "").strip()[:1500] if f is not None else "",
                      "output": (c.findtext("output") or "").strip()[:2000]})
    n = lambda k: sum(c["result"] == k for c in cases)  # noqa: E731
    return {"total": len(cases), "passed": n("Passed"), "failed": n("Failed"), "skipped": n("Skipped") + n("Inconclusive"), "cases": cases}


def run_tests(project: Path, mode: str = "EditMode", filter_: str | None = None) -> dict[str, Any]:
    if mode not in ("EditMode", "PlayMode"):
        raise StudioError("BAD_TEST_MODE", "mode는 EditMode 또는 PlayMode다")
    xml = LOGS / "tests" / f"{project.name}-{mode}-{time.strftime('%Y%m%d-%H%M%S')}.xml"
    xml.parent.mkdir(parents=True, exist_ok=True)
    args = ["-runTests", "-testPlatform", mode, "-testResults", str(xml)] + (["-testFilter", filter_] if filter_ else [])
    r = batch(project, args, f"test-{mode}", config().get("unity", {}).get("test_timeout_seconds", 1200))
    if not xml.exists():
        errors = compile_errors(r)
        raise StudioError("COMPILE_FAILED" if errors else "TESTS_DID_NOT_RUN", f"컴파일 오류 {len(errors)}개" if errors else "테스트 결과 파일이 없다", "tool_failure", errors=errors[:40], problems=log_problems(r.log), log=r.log_file, tail=r.log[-1500:])
    out = parse_results(xml)
    out.update(ok=out["failed"] == 0 and out["passed"] > 0, mode=mode, seconds=r.seconds, log=r.log_file, report=str(xml))
    if out["total"] == 0:
        out["note"] = "실행된 테스트가 없다. 통과로 보지 않는다"
    return out


TARGETS = {"windows": "Win64", "webgl": "WebGL", "android": "Android"}


def build(project: Path, platform: str, output: Path, development: bool = False, version: str | None = None) -> dict[str, Any]:
    if platform == "ios":
        raise StudioError("PLATFORM_BLOCKED", "iOS 빌드는 macOS와 Xcode, 서명 인증서가 필요해 이 컴퓨터에서 할 수 없다", "unavailable")
    if platform not in TARGETS:
        raise StudioError("BAD_PLATFORM", f"'{platform}'은 지원하지 않는다", known=[*TARGETS, "ios"])
    info = editors()[project_version(project)] if project_version(project) in editors() else {"platforms": []}
    if platform not in info["platforms"]:
        raise StudioError("BUILD_MODULE_MISSING", f"Unity에 {platform} 빌드 모듈이 없다", "unavailable")
    where, to = project, output
    if platform == "android":                                  # the Android tools refuse paths with non-ASCII characters
        output.mkdir(parents=True, exist_ok=True)
        # One link to the whole studio, so that the relative framework references of the project stay valid.
        link = ascii_path(ROOT, "unity", "studio")
        where, to = (link / x.resolve().relative_to(ROOT.resolve()) if x.resolve().is_relative_to(ROOT.resolve()) else ascii_path(x, "unity") for x in (project, output))
    cmd = {"command": "build", "platform": platform, "output": str(to), "development": development, **({"version": version} if version else {})}
    out = commands(where, [cmd], f"build-{platform}", timeout=3600, target=TARGETS[platform])
    result = out["results"][-1]["output"]
    if platform == "android":                                  # report the real file, not the link; the engine's size includes debug data
        made = output / Path(result["output"]).name
        result.update(output=made.as_posix(), bytes=made.stat().st_size if made.is_file() else result.get("bytes"))
    result.update(log=out["log"], wall_seconds=out["seconds"], files=sum(1 for f in output.rglob("*") if f.is_file()))
    return result


def cli_status() -> dict[str, Any]:
    """Editors that the official Unity CLI (Pipeline package) can reach right now."""
    import shutil
    exe = shutil.which("unity")
    if not exe:
        return {"cli": None, "instances": []}
    try:
        r = subprocess.run([exe, "--non-interactive", "--no-banner", "status", "--json"], capture_output=True, timeout=30)
        d = json.loads(r.stdout.decode("utf-8", "replace") or "{}")
        return {"cli": exe, "instances": d.get("data", {}).get("instances", [])}
    except (subprocess.TimeoutExpired, ValueError, OSError) as e:
        return {"cli": exe, "instances": [], "error": str(e)}


def play_build(exe: Path, seconds: float = 8, screenshot: Path | None = None) -> dict[str, Any]:
    """Start a Windows build, let it run, and read its log. Proves that the player starts and does not throw; it says nothing about fun."""
    log = LOGS / "player" / f"{exe.stem}-{time.strftime('%Y%m%d-%H%M%S')}.log"
    log.parent.mkdir(parents=True, exist_ok=True)
    args = [str(exe), "-logFile", str(log), "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "540"]
    if screenshot:
        args += ["-aigsScreenshot", str(screenshot)]
    if screenshot:
        screenshot.unlink(missing_ok=True)
    p = subprocess.Popen(args)
    # The start-up time depends on how busy the computer is, so a wanted screenshot may extend the run.
    t0, code = time.monotonic(), None
    while (left := time.monotonic() - t0) < seconds or (screenshot and not screenshot.exists() and left < max(seconds, 60)):
        code = p.poll()
        if code is not None:
            break
        time.sleep(0.25)
    if code is None:
        time.sleep(0.5)
        p.terminate()
        p.wait(15)
    text = log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""
    bad = [line for line in text.splitlines() if re.search(r"Exception|^Crash|missing!", line)]
    ok = code is None and not bad and "Initialize engine version" in text
    return {"ok": ok, "ended_early": code is not None, "exit_code": code, "errors": bad[:20], "log": str(log), "screenshot": str(screenshot) if screenshot and screenshot.exists() else None}
