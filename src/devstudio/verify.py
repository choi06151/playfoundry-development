"""Runs the framework's own tests and records per module what really passed."""
from __future__ import annotations

import re
import subprocess
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from typing import Any

from . import framework, projects
from .engines import unity
from .util import ROOT, StudioError, config, now

HOST = "framework_host"


def dotnet() -> dict[str, Any]:
    try:
        r = subprocess.run(["dotnet", "test", str(ROOT / "Tests" / "dotnet"), "--nologo", "-v", "q"], capture_output=True, timeout=300)
    except FileNotFoundError:
        return {"ok": False, "available": False}
    text = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    n = [int(x) for x in re.findall(r"(\d+)", (re.search(r"(?:Failed|실패|Passed|통과)!?.*?\d+.*?\d+.*?\d+.*?\d+", text) or [""])[0])][:4]
    return {"ok": r.returncode == 0, "available": True, "failed_passed_skipped_total": n, "tail": text[-600:] if r.returncode else ""}


def host() -> Any:
    ids = [m for m in framework.modules()]
    p = projects.PROJECTS / HOST
    if not (p / projects.META).exists():
        projects.create(HOST, "Framework Host", ids, setup=False)
    p = projects.path_of(HOST)
    projects.install(p, ids)
    man = projects._manifest(p)
    man["testables"] = sorted(framework.modules()[m]["package"] for m in ids)
    man["dependencies"]["com.unity.ai.navigation"] = "2.0.14"
    projects.write_json(p / "Packages" / "manifest.json", man)
    return p


def verify() -> dict[str, Any]:
    p = host()
    with ThreadPoolExecutor(2) as pool:                      # different folders and tools, so they do not disturb each other
        fast, real = pool.submit(dotnet), pool.submit(unity.run_tests, p, "EditMode")
        core, r = fast.result(), real.result()
    runtime = {m for m in framework.modules() if (framework.FRAMEWORK / f"com.aigamestudio.{m}" / "Tests" / "Runtime").is_dir()}
    if runtime:                                              # what needs a running game, for example a real network connection
        play = unity.run_tests(p, "PlayMode")
        r = {**r, "cases": r["cases"] + play["cases"], "total": r["total"] + play["total"], "passed": r["passed"] + play["passed"], "ok": r["ok"] and play["ok"], "seconds": r["seconds"] + play["seconds"], "play_report": play["report"]}
    version = config()["unity"]["version"]
    by: dict[str, list[dict[str, Any]]] = {}
    for c in r["cases"]:
        m = re.match(r"AIGameStudio\.(\w+)\.", c["name"])
        by.setdefault(m.group(1).lower() if m else "?", []).append(c)
    if not r["total"]:
        raise StudioError("NO_TESTS", "모듈 시험이 실행되지 않았다", "tool_failure")
    out = {}
    for mid in framework.modules():
        cs = by.get(mid, [])
        passed = sum(c["result"] == "Passed" for c in cs)
        ok = bool(cs) and passed == len(cs)
        live = [c for c in cs if ".PlayTests." in c["name"]]
        if mid in runtime and not live:
            ok = False                                       # its runtime tests did not run
        if ok:
            tests = {"unity_edit_mode": {"total": len(cs) - len(live), "passed": len(cs) - len(live), "at": now()}}
            if live:
                tests["unity_play_mode"] = {"total": len(live), "passed": len(live), "at": now()}
            framework.mark_verified([mid], version, tests, "Partially Verified")
        out[mid] = {"total": len(cs), "passed": passed, "ok": ok}
    return {"ok": r["ok"] and core["ok"], "total": r["total"], "passed": r["passed"], "dotnet": core, "modules": out, "engine_version": version, "seconds": r["seconds"], "report": r["report"], "failed": [c["name"] for c in r["cases"] if c["result"] == "Failed"]}


def kit_passed(kit_id: str, total: int, project: Path) -> list[str]:
    """A kit passed its play tests with the current module sources: modules that also passed their own tests become Fully Verified."""
    deps = projects._manifest(project)["dependencies"]
    data = framework.read_json(framework.RESULTS) if framework.RESULTS.exists() else {}
    done = []
    for m in framework.closure(projects.kits()[kit_id]["modules"]):
        v = data.get(m)
        if not str(deps.get(f"com.aigamestudio.{m}", "")).startswith("file:"):
            continue                                         # an embedded copy may differ from the framework
        if v and v["digest"] == framework.source_digest(framework.FRAMEWORK / f"com.aigamestudio.{m}") and v["tests"].get("unity_edit_mode"):
            v["tests"].setdefault("play_mode_in_kits", {})[kit_id] = {"tests": total, "at": now()}
            v["status"] = "Fully Verified"
            done.append(m)
    framework.write_json(framework.RESULTS, data)
    return done
