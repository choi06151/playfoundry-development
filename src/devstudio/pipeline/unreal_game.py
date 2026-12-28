"""Design -> Unreal game, as far as it is real: project from the C++ kit, World Studio level, automation tests, Windows package, first start.

Agents do not write Unreal C++ yet, so the systems of the design are planned and listed as not implemented. They are never reported as done."""
from __future__ import annotations

from collections.abc import Callable
from pathlib import Path
from typing import Any

from .. import projects
from ..adapters import studios
from ..engines import unreal
from ..store import Store
from ..util import StudioError, now, write_json
from . import plan as planning

SOURCE, MAPS = "Source/", "Content/Maps/"
NO_AGENT = "에이전트가 Unreal C++을 구현하는 과정이 아직 없다"


def technical_design(s: dict[str, Any], a: dict[str, Any]) -> dict[str, Any]:
    """The same fields as the Unity design, so every reader works with both."""
    kit, choice, decision = projects.kits("unreal")[a["kit"]["kit_id"]], a["engine"], planning._decision
    r = choice["recommendation"]
    why = [x["reason"] for x in r["reasons"] if x["engine"] == "unreal"]
    by = {"user": "사용자가 정했다", "design": "기획이 정했다", "rules": "기획을 규칙으로 평가했다"}[choice["decided_by"]]
    decisions = [
        decision("엔진", "Unreal", f"{by}. {'; '.join(why)}".rstrip(". ") + ".", [f"Unity ({r['scores']['unity']}점, Unreal {r['scores']['unreal']}점)"], "; ".join(choice["trade_offs"])),
        decision("시작점", f"Starter Kit '{kit['kit_id']}'", "; ".join(a["kit"]["reasons"]), ["빈 프로젝트에서 시작"], "캐릭터는 임시 도형이다"),
        decision("구현 언어", "C++ (입력과 규칙 포함)", "명령줄로 컴파일하고 시험할 수 있다", ["Blueprint: 에디터에서 손으로 고치기 쉽지만 자동 시험과 비교가 어렵다"]),
        decision("화면", "Lumen, Nanite, Virtual Shadow Maps", "조명을 굽지 않고 고밀도 모델을 쓴다", ["구운 조명: 낮은 사양에 유리하지만 맵을 바꿀 때마다 다시 굽는다"], "DirectX 12, SM6 그래픽카드가 필요하다"),
    ]
    risks = [*a["risks"], *({"risk": f"{x['name']}: 구현되지 않은 기획 시스템", "level": "medium", "mitigation": NO_AGENT + ". 사람이 구현하거나 Unity를 고른다"} for x in a["systems"])]
    risks += [{"risk": f"{p['platform']} 빌드 불가", "level": "medium", "mitigation": p["reason"]} for p in a["platforms"] if not p["buildable_here"]]
    status = unreal.status()
    return {
        "schema_version": "1.0.0", "project_id": s["project_id"], "title": s["title"], "created": now(), "kit": kit["kit_id"], "modules": [], "target_engine": "unreal", "engine_choice": choice, "engine_version": status.get("version", "not installed"), "target_platforms": a["platforms"],
        "architecture": {"style": "Actor + 재사용 컴포넌트(C++)", "layers": ["Plugins/AIGSFoundation", f"Source/{kit['module']}", "Content/Maps"], "assemblies": [kit["module"], *kit["plugins"]]},
        "runtime_modules": [], "editor_module": "editor Python (맵 생성, World Studio 가져오기)",
        "data_model": {"source": ["C++ UPROPERTY 기본값"], "from_design": []}, "scene_structure": {"scenes": [kit["map"]], "method": "World Studio 맵은 새 레벨이 되고 시작 맵으로 지정된다"},
        "game_state": "ActionGameMode", "input": "Enhanced Input. 액션은 코드에서 만든다", "asset_loading": "직접 참조", "save": "저장 없음",
        "ui_integration": {"screens": a["screens"], "note": "UI Studio 통합은 Unity만 된다"}, "audio_integration": {"requests": a["sounds"], "note": "Audio Studio 통합은 Unity만 된다"},
        "network": "없음", "performance_budget": {"target_fps": 60, "frame_ms": 16.6, "basis": "목표값. 빌드를 실행할 때 평균 FPS를 잰다"}, "testing": ["Unreal Automation (AIGS.*)", "빌드: 실행해서 화면과 플레이어 확인"],
        "build": {p["platform"]: "가능" if p["buildable_here"] else p["reason"] for p in a["platforms"]}, "external_dependencies": [], "dimension": kit["dimension"], "decisions": decisions, "risks": risks, "questions": a["questions"], "change_requests": a["change_requests"],
    }


def implementation_plan(s: dict[str, Any], tdd: dict[str, Any], a: dict[str, Any], release: str | None = None) -> dict[str, Any]:
    tasks: list[dict[str, Any]] = []

    def add(tid: str, title: str, agent: str, deps: list[str], writes: list[str], kind: str, status: str = "pending", **more: Any) -> None:
        tasks.append({"task_id": tid, "feature_id": None, "project_id": s["project_id"], "description": title, "kind": kind, "requirements": [], "dependencies": deps, "assigned_agent": agent, "target_files": [], "allowed_write_paths": writes, "expected_outputs": writes,
                      "acceptance_criteria": [], "required_tests": [], "estimated_effort_hours": 0.5, "risk": "low", "status": status, **more})
    add("project", f"'{tdd['kit']}' 키트로 프로젝트를 만들고 컴파일한다", "studio", [], ["*"], "setup", required_tests=["AIGS.*"])
    add("level", "World Studio 맵을 레벨로 만든다", "studio", ["project"], [MAPS], "level")
    rank = {"prototype": 0, "mvp": 1, "full": 2, "post_launch": 3}
    prio = {sid: f for f in reversed(s["plan"]["features"]) for sid in f.get("systems", [])}
    order = planning._topological({y["id"]: [d for d in y.get("depends_on", []) if any(z["id"] == d for z in s["systems"])] for y in s["systems"]})
    skipped = [x for x in order if release and x in prio and rank[prio[x]["release"]] > rank[release]]
    chosen, rows = [x for x in order if x not in skipped], {r["system_id"]: r for r in a["systems"]}
    for sid in chosen:
        y = next(y for y in s["systems"] if y["id"] == sid)
        add(f"system-{sid}", f"{y['name']}: 기획 규칙을 C++로 구현한다", "person", ["project", *(f"system-{d}" for d in y.get("depends_on", []) if d in chosen)], [SOURCE], "feature", "blocked", feature_id=sid, requirements=y["rules"], acceptance_criteria=y["acceptance"],
            required_tests=[f"인수 조건 {c['id']}" for c in y["acceptance"]], estimated_effort_hours=prio.get(sid, {}).get("hours_likely", 4), risk="medium" if rows[sid]["coverage"] == "new_code" else "low", blocked_by=NO_AGENT)
    add("tests", "Automation 시험을 모두 돌린다", "studio", ["level"], [], "test", required_tests=["AIGS.*"])
    add("build", "Windows로 빌드하고 실행해 확인한다", "studio", ["tests"], [], "build")
    return {"schema_version": "1.0.0", "project_id": s["project_id"], "release": release or "all", "tasks": tasks, "waves": planning.schedule(tasks), "skipped_systems": skipped, "parallel_note": f"막힌 작업(blocked): {NO_AGENT}. 나머지는 이 Studio가 실행한다"}


def check_request(known: list[str], systems: list[str] | None, assets: list[str] | None, ui: str | None, audio: str | None, platforms: list[str] | None) -> None:
    """Say no before anything is made, instead of leaving out what was asked for."""
    if systems is None or systems:
        raise StudioError("AGENTS_NEED_UNITY", f"{NO_AGENT}. 기획 시스템 없이 키트, 맵, 시험, 빌드까지 만들려면 빈 --systems를 준다. 시스템까지 자동으로 구현하려면 --engine unity를 쓴다", "unavailable", systems=systems or known)
    if bad := [n for n, v in (("assets", assets), ("ui", ui), ("audio", audio)) if v]:
        raise StudioError("ENGINE_UNSUPPORTED", f"Unreal 프로젝트에는 아직 넣을 수 없다: {', '.join(bad)}", "unavailable")
    if bad := [p for p in platforms or [] if p != "windows"]:
        raise StudioError("PLATFORM_BLOCKED", f"이 Studio의 Unreal 빌드는 Windows만 지원한다: {', '.join(bad)}", "unavailable")


def build(store: Store, job_id: str, s: dict[str, Any], spec_dg: str, project: str, kit_id: str, d: dict[str, Any], level: str | None, step: Callable[[str, Any, Callable[[], Any]], Any], log: dict[str, Any], quality: str = "graybox") -> dict[str, Any]:
    from .prototype import build_and_play

    def make() -> dict[str, Any]:
        folder = projects.PROJECTS / project
        if (folder / projects.META).exists():
            if projects.meta(folder).get("spec_digest") != spec_dg or projects.engine_of(folder) != "unreal":
                raise StudioError("PROJECT_EXISTS", f"'{project}'은 다른 기획이나 다른 엔진으로 만든 프로젝트다", "conflict")
        else:
            unreal.create(project, kit_id, s["title"])
            write_json(folder / projects.META, {**projects.meta(folder), "spec_digest": spec_dg, "design_project_id": s["project_id"], "job_id": job_id})
        return {"project": project, "kit": kit_id, "engine": "unreal", "setup": unreal.setup_project(folder)}
    step("project", [spec_dg, kit_id, "unreal"], make)
    p: Path = projects.path_of(project)
    level_key = [level, quality] if quality != "graybox" else level
    if level:
        step("level", level_key, lambda: studios.integrate_level(p, level, quality=quality))

    def test() -> dict[str, Any]:
        r = unreal.run_tests(p)
        store.record(project, "test", r["ok"], {k: r[k] for k in ("total", "passed", "failed", "mode", "report", "seconds")})
        if not r["ok"]:
            raise StudioError("FINAL_TESTS_FAILED", f"시험 {r['failed']}개가 실패했다", "tool_failure", failed=[c for c in r["cases"] if c["result"] != "Passed"])
        return {k: r[k] for k in ("total", "passed", "seconds", "report")}
    step("final tests", [spec_dg, level_key], test)
    made = step("build windows", ["windows", spec_dg, level_key], lambda: build_and_play(p, "windows", store))
    return {"project": project, "path": str(p), "engine": "unreal", "kit": kit_id, "steps": log, "features": [], "builds": {"windows": made}, "not_implemented": [{"system": y["id"], "note": NO_AGENT} for y in s["systems"]], "warnings": [*d["analysis"]["engine"]["warnings"], *log.get("level", {}).get("warnings", [])],
            "questions": d["analysis"]["questions"], "change_requests": d["analysis"]["change_requests"], "agent_usage": {"calls": 0, "usd_list_price": 0.0}, "ok": made["play"]["ok"]}
