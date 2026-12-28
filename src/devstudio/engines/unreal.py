"""Unreal is an extension: compile the C++ kit, build its level with editor Python and run its automation tests, all without a window. Game generation from a design is implemented for Unity only."""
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

from ..util import FRAMEWORK, KITS, LOGS, PROJECTS, WORKSPACE, StudioError, check_id, config, ascii_path, need_disk, read_json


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
            "note": f"{v['MajorVersion']}.{v['MinorVersion']} 설치됨. C++ 키트의 컴파일, 레벨 생성, 자동 시험을 실행한다. 기획에서 게임을 만드는 과정은 Unity만 지원한다. C++ 컴파일러: {', '.join(t['msvc']) or '없음'}"}


def run_python(project: Path, script: Path, timeout: float = 600) -> dict[str, Any]:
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
    p = subprocess.Popen(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, env={**os.environ, "AIGS_RESULT": str(result)})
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


def create(pid: str, kit: str = "UnrealAction3D") -> Path:
    """Copy the kit and its plugin into a new project. Existing projects are left alone."""
    p = PROJECTS / check_id(pid, "project id")
    if p.exists():
        raise StudioError("PROJECT_EXISTS", f"'{pid}'가 이미 있다", "conflict")
    k = read_json(KITS / kit / "kit.json")
    shutil.copytree(KITS / kit, p, ignore=shutil.ignore_patterns("kit.json"))
    for name in k["plugins"]:
        shutil.copytree(FRAMEWORK.parent / "Unreal" / name, p / "Plugins" / name)
    return p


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


def compile_project(p: Path, timeout: float = 1800) -> dict[str, Any]:
    r, f, log = _need(), project_file(p), _log(p, "compile")
    code, sec = _run([str(r / "Engine/Build/BatchFiles/Build.bat"), f"{f.stem}Editor", "Win64", "Development", f"-Project={f}", "-WaitMutex", "-NoHotReload"], log, timeout)
    text = log.read_text(encoding="utf-8", errors="replace")
    errors = [x.strip()[:400] for x in text.splitlines() if re.search(r"\berror\b[ :]", x, re.I) and "0 error" not in x]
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
