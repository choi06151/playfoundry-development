"""From working project code to a shared module: candidate -> automatic checks -> own test run apart from the project -> decision -> framework.
Learning here means collecting verified code and knowledge. No model is trained."""
from __future__ import annotations

import re
import shutil
from pathlib import Path
from typing import Any

from . import framework
from .codebase import parse_cs
from .engines import unity
from .pipeline.guard import FORBIDDEN, _no_comments, asserts, test_names
from .review import review_source
from .util import FRAMEWORK, PROJECTS, WORKSPACE, StudioError, check_id, now, read_json, write_json

CANDIDATES = WORKSPACE / "candidates"
HOST = "candidate_host"


def _folder(cid: str) -> Path:
    f = CANDIDATES / check_id(cid, "candidate id")
    if not (f / "candidate.json").exists():
        raise StudioError("CANDIDATE_NOT_FOUND", f"후보 '{cid}'가 없다", "not_found", known=[x.parent.name for x in CANDIDATES.glob("*/candidate.json")])
    return f


def _asmdef(name: str, refs: list[str], engine: bool, test: bool = False) -> dict[str, Any]:
    d: dict[str, Any] = {"name": name, "rootNamespace": name.replace("AIGS.", "AIGameStudio."), "references": refs, "autoReferenced": not test, "noEngineReferences": not engine}
    return {**d, "includePlatforms": ["Editor"], "overrideReferences": True, "precompiledReferences": ["nunit.framework.dll"], "defineConstraints": ["UNITY_INCLUDE_TESTS"]} if test else d


def register(cid: str, title: str, description: str, sources: list[str], tests: list[str], dependencies: list[str] | None = None, origin: str = "", capabilities: list[str] | None = None, use_when: str = "", avoid_when: str = "", keywords: list[str] | None = None, category: str = "") -> dict[str, Any]:
    """Copy the files of a candidate into its own package outside the framework. Nothing is shared yet."""
    check_id(cid, "candidate id")
    if cid in framework.modules():
        raise StudioError("MODULE_EXISTS", f"'{cid}' 모듈이 이미 있다. 기존 모듈을 고치려면 Framework에서 바꾸고 회귀 시험을 돌린다", "conflict")
    deps = [d for d in framework.closure(dependencies or [])]
    if not sources or not tests:
        raise StudioError("CANDIDATE_INCOMPLETE", "소스와 시험 파일이 모두 필요하다")
    f = CANDIDATES / cid
    if f.exists():
        shutil.rmtree(f)
    pkg, name = f / "package", "".join(w.capitalize() for w in re.split(r"[-_]", cid))
    engine = any(re.search(r"\busing UnityEngine\b", Path(s).read_text(encoding="utf-8-sig")) for s in sources)
    for group, dst in ((sources, pkg / "Runtime" / ("Unity" if engine else "Core")), (tests, pkg / "Tests" / "Core")):
        dst.mkdir(parents=True, exist_ok=True)
        for s in group:
            shutil.copyfile(s, dst / Path(s).name)
    refs = [f"AIGS.{_asm(d)}" for d in deps]
    write_json(pkg / "Runtime" / ("Unity" if engine else "Core") / f"AIGS.{name}.asmdef", _asmdef(f"AIGS.{name}", refs, engine))
    write_json(pkg / "Tests" / "Core" / f"AIGS.{name}.Tests.asmdef", _asmdef(f"AIGS.{name}.Tests", [f"AIGS.{name}", *refs], True, True))
    write_json(pkg / "package.json", {"name": f"com.aigamestudio.{cid}", "displayName": f"AIGS {title}", "version": "0.1.0", "unity": "6000.0", "description": description, "dependencies": {f"com.aigamestudio.{d}": framework.get(d)["version"] for d in deps}, "license": "UNLICENSED"})
    write_json(f / "candidate.json", {"candidate_id": cid, "title": title, "status": "registered", "origin": origin, "dependencies": deps, "assembly": f"AIGS.{name}", "engine_free": not engine, "registry": {"category": category, "capabilities": capabilities or [], "keywords": keywords or [], "use_when": use_when, "avoid_when": avoid_when, "samples": []}, "registered": now()})
    return {**read_json(f / "candidate.json"), "checks": checks(cid)}


def _asm(mid: str) -> str:
    for a in (FRAMEWORK / f"com.aigamestudio.{mid}" / "Runtime").rglob("*.asmdef"):
        if not (n := read_json(a)["name"]).endswith(".Unity"):
            return n.removeprefix("AIGS.")
    raise StudioError("MODULE_NOT_FOUND", mid, "not_found")


def checks(cid: str) -> list[dict[str, Any]]:
    """What can be judged by reading: project ties, forbidden calls, documentation, licence notes, tests."""
    f = _folder(cid)
    src = {x.relative_to(f / "package").as_posix(): x.read_text(encoding="utf-8-sig") for x in sorted((f / "package").rglob("*.cs"))}
    run, tst = {k: v for k, v in src.items() if k.startswith("Runtime")}, {k: v for k, v in src.items() if k.startswith("Tests")}
    out = []

    def add(name: str, bad: list[str], note: str = "") -> None:
        out.append({"check": name, "ok": not bad, "detail": bad[:10] or note})
    add("프로젝트 의존 없음", [k for k, v in src.items() if re.search(r"\b(namespace|using)\s+Game\b", v)])
    add("공용 네임스페이스", [k for k, v in run.items() if not re.search(r"\bnamespace\s+AIGameStudio\.", v)])
    add("허용하지 않는 호출", [f"{k}: {why}" for k, v in src.items() for rx, why in FORBIDDEN if re.search(rx, _no_comments(v))])
    add("정적 규칙", [f"{k}:{x['line']} {x['message']}" for k, v in run.items() for x in review_source(v.encode(), k) if x["level"] == "error"])
    public = [(k, s) for k, v in run.items() for s in parse_cs(v.encode())["symbols"] if s["kind"] in ("class", "struct", "interface") and s.get("public") and not s["owner"]]
    add("공개 형식 설명", [f"{k}: {s['name']}" for k, s in public if "///" not in "\n".join(run[k].splitlines()[max(0, s["line"] - 6):s["line"]])])
    add("다른 저작물 표시", [k for k, v in src.items() if re.search(r"(?i)copyright|licensed under|GPL|stackoverflow\.com|github\.com/", v)], "표시된 외부 코드가 없다. 자동으로는 출처를 증명할 수 없어 결정하는 쪽이 확인한다")
    n = sum(len(test_names(v)) for v in tst.values())
    add("시험", [] if n and sum(asserts(v) for v in tst.values()) >= n else [f"시험 {n}개, 검사가 모자란다"], f"시험 {n}개")
    return out


def validate(cid: str) -> dict[str, Any]:
    """Compile and test the candidate in an empty project with nothing but its dependencies: the proof that it does not need its first game."""
    f = _folder(cid)
    c, rows = read_json(f / "candidate.json"), checks(cid)
    if bad := [r for r in rows if not r["ok"]]:
        raise StudioError("CANDIDATE_REFUSED", f"{bad[0]['check']}: {bad[0]['detail'][0]}", checks=rows)
    from . import projects
    host = PROJECTS / HOST
    if not (host / projects.META).exists():
        projects.create(HOST, "Candidate Host", [], setup=False)
    name = f"com.aigamestudio.{cid}"
    man = {"dependencies": {**{k: v for k, v in projects.BASE_PACKAGES.items() if "render-pipelines" not in k}, name: f"file:{(f / 'package').as_posix()}", **{f"com.aigamestudio.{d}": f"file:{(FRAMEWORK / f'com.aigamestudio.{d}').as_posix()}" for d in c["dependencies"]}}, "testables": [name]}
    for d in c["dependencies"]:
        man["dependencies"].update(framework.get(d)["unity_dependencies"])
    write_json(host / "Packages" / "manifest.json", man)
    (host / "Packages" / "packages-lock.json").unlink(missing_ok=True)
    r = unity.run_tests(host, "EditMode")
    version = unity.project_version(host)
    c.update(status="validated" if r["ok"] else "failed", validation={"digest": framework.source_digest(f / "package"), "engine_version": version, "total": r["total"], "passed": r["passed"], "report": r["report"], "at": now(), "engine": "real Unity EditMode, separate project"})
    write_json(f / "candidate.json", c)
    return {**c, "checks": rows, "failed": [{"name": x["name"], "message": x["message"]} for x in r["cases"] if x["result"] != "Passed"]}


def promote(cid: str, decided_by: str) -> dict[str, Any]:
    """Move a validated candidate into the framework. Records who decided; the CLI is the only way to call it, agents have no tool for it."""
    f = _folder(cid)
    c = read_json(f / "candidate.json")
    if c["status"] != "validated" or c["validation"]["digest"] != framework.source_digest(f / "package"):
        raise StudioError("NOT_VALIDATED", "검증한 뒤 바뀌었거나 아직 검증하지 않은 후보다", "conflict")
    if not decided_by.strip():
        raise StudioError("DECISION_NEEDED", "누가 결정했는지 적어야 한다")
    dst = FRAMEWORK / f"com.aigamestudio.{cid}"
    shutil.copytree(f / "package", dst)
    reg = read_json(framework.REGISTRY)
    reg["modules"][cid] = c["registry"]
    write_json(framework.REGISTRY, reg)
    framework.mark_verified([cid], c["validation"]["engine_version"], {"unity_edit_mode": {k: c["validation"][k] for k in ("total", "passed", "at")}}, "Partially Verified")
    c.update(status="promoted", decided_by=decided_by, promoted=now())
    write_json(f / "candidate.json", c)
    return {"module_id": cid, "package": dst.name, "status": "Partially Verified", "note": "단독 시험을 통과했다. 게임에서 쓰인 기록은 아직 없다", "decided_by": decided_by}


def listing() -> list[dict[str, Any]]:
    return [read_json(f) for f in sorted(CANDIDATES.glob("*/candidate.json"))]


