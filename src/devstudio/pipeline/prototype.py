"""Game specification -> playable, tested, built game. Every finished step is stored, so a stopped run continues where it ended and does not pay for agents twice."""
from __future__ import annotations

from pathlib import Path
from typing import Any, Callable

from .. import projects
from ..adapters import presentation, studios
from ..agents.runtime import Budget, Team
from ..engines import unity, unreal
from ..store import Store
from ..util import OUTPUT, StudioError, digest, write_json
from . import plan as planning
from . import spec as sp
from . import engine_choice, unreal_game
from .implement import implement_feature


def plan_only(spec_path: Path, release: str | None = None, engine: str = "auto") -> dict[str, Any]:
    s = sp.load(spec_path)
    a = sp.analyze(s, engine)
    tdd = planning.technical_design(s, a)
    if a["engine"]["engine"] == "unreal":
        return {"analysis": a, "design": tdd, "plan": unreal_game.implementation_plan(s, tdd, a, release)}
    return {"analysis": a, "design": tdd, "plan": planning.implementation_plan(s, tdd, a, release)}


def save_documents(pid: str, d: dict[str, Any]) -> dict[str, str]:
    folder = OUTPUT / pid / "design"
    write_json(folder / "analysis.json", d["analysis"])
    write_json(folder / "technical_design.json", d["design"])
    write_json(folder / "implementation_plan.json", d["plan"])
    (folder / "technical_design.md").write_text(planning.render_design(d["design"]), encoding="utf-8", newline="\n")
    return {"folder": str(folder), "technical_design": str(folder / "technical_design.md"), "plan": str(folder / "implementation_plan.json")}


def growth_file(p: Path, kit: dict[str, Any], s: dict[str, Any]) -> dict[str, Any]:
    """The numbers of the design replace the numbers of the kit, unchanged."""
    target, growth = p / kit["accepts"]["simulations.growth"], s["simulations"]["growth"]
    missing = [k for k in ("stages",) if not growth.get(k)]
    if missing:
        raise StudioError("DESIGN_INCOMPLETE", f"growth에 {', '.join(missing)}가 없다. 키트가 필요로 한다. Design Studio에 요청한다")
    write_json(target, growth)
    return {"file": target.relative_to(p).as_posix(), "digest": digest(growth), "upgrades": len(growth["upgrades"])}


def build_prototype(store: Store, job_id: str, spec: str, project: str, systems: list[str] | None = None, assets: list[str] | None = None, level: str | None = None, platforms: list[str] | None = None, max_calls: int | None = None, max_usd: float | None = None, provider: Any = None, ui: str | None = None, audio: str | None = None, engine: str = "auto", level_quality: str = "graybox") -> dict[str, Any]:
    s = sp.load(Path(spec))
    engine_choice.decide(s, engine, strict=True)
    d = plan_only(Path(spec), engine=engine)
    kit_id, engine = d["design"]["kit"], d["design"]["target_engine"]
    kit = projects.kits(engine)[kit_id]
    if not d["analysis"]["feasible"]:
        raise StudioError("NOT_FEASIBLE", "기획에 이 Studio가 풀 수 없는 요구가 있다. 질문에 답한 뒤 다시 실행한다", questions=d["analysis"]["questions"], risks=d["analysis"]["risks"])
    known = [y["id"] for y in s["systems"]]
    if bad := [x for x in systems or [] if x not in known]:
        raise StudioError("SYSTEM_NOT_FOUND", f"명세에 없는 시스템: {', '.join(bad)}", "not_found", known=known)
    if engine == "unreal":
        unreal_game.check_request(known, systems, assets, ui, audio, platforms)
    if level_quality != "graybox" and (engine != "unreal" or not level):
        raise StudioError("ENGINE_UNSUPPORTED", "고품질 배경은 Unreal 프로젝트에서 level과 함께 쓴다", "unavailable")
    log: dict[str, Any] = {}

    def step(name: str, key: Any, fn: Callable[[], Any]) -> Any:
        dg = digest(key)
        if (hit := store.step(job_id, name, dg)) is not None:
            log[name] = {**hit, "resumed": True} if isinstance(hit, dict) else hit
            return hit
        store.update_job(job_id, progress=name)
        out = fn()
        store.save_step(job_id, name, dg, out)
        log[name] = out
        return out
    spec_dg = digest(s)
    log["documents"] = save_documents(project, d)
    if engine == "unreal":
        return unreal_game.build(store, job_id, s, spec_dg, project, kit_id, d, level, step, log, level_quality)

    def make() -> dict[str, Any]:
        if (projects.PROJECTS / project / projects.META).exists():
            p = projects.path_of(project)
            if projects.meta(p).get("spec_digest") != spec_dg:
                raise StudioError("PROJECT_EXISTS", f"'{project}'은 다른 기획으로 만든 프로젝트다", "conflict")
        else:
            projects.create_from_kit(kit_id, project, s["title"], assemble=False)
            p = projects.path_of(project)
            write_json(p / projects.META, {**projects.meta(p), "spec_digest": spec_dg, "design_project_id": s["project_id"], "job_id": job_id})
        extra = [m for m in d["analysis"]["modules"] if m not in projects.meta(p)["modules"]]
        out = {"project": project, "kit": kit_id, "extra_modules": projects.install(p, extra)["installed"] if extra else []}
        if s.get("simulations", {}).get("growth") and "simulations.growth" in kit.get("accepts", {}):
            out["growth"] = growth_file(p, kit, s)
        out["setup"] = projects.setup_project(p, kit.get("layers"), projects.scene_specs(p))
        return out
    step("project", [spec_dg, kit_id], make)
    p = projects.path_of(project)

    def base() -> dict[str, Any]:
        r = unity.run_tests(p, "PlayMode")
        if not r["ok"]:
            raise StudioError("BASE_TESTS_FAILED", "기획 수치를 넣은 키트가 기본 시험을 통과하지 못했다", "tool_failure", failed=[{"name": c["name"], "message": c["message"]} for c in r["cases"] if c["result"] != "Passed"], report=r["report"])
        return {"total": r["total"], "passed": r["passed"], "seconds": r["seconds"]}
    step("base tests", [spec_dg], base)
    team = Team(store, provider, Budget.from_config(max_calls=max_calls, max_usd=max_usd), job_id)
    done = []
    for sid in [t["feature_id"] for t in d["plan"]["tasks"] if t["kind"] == "feature" and t["feature_id"] in (systems or known)]:
        f = sp.feature_of(s, sid)
        done.append(step(f"feature {sid}", [f.model_dump(), done and [x["feature_id"] for x in done]], lambda f=f: implement_feature(p, f, store, team, job_id)))
    for a in assets or []:
        step(f"asset {a}", a, lambda a=a: studios.integrate_art(p, a))
    if level:
        step("level", level, lambda: studios.integrate_level(p, level))
    if ui:
        step("ui", ui, lambda: presentation.integrate_ui(p, ui))
    if audio:
        step("audio", audio, lambda: presentation.integrate_audio(p, audio))
    delivered = [assets, level, ui, audio]

    def final() -> dict[str, Any]:
        r = unity.run_tests(p, "PlayMode")
        store.record(project, "test", r["ok"], {k: r[k] for k in ("total", "passed", "failed", "mode", "report", "seconds")})
        if not r["ok"]:
            raise StudioError("FINAL_TESTS_FAILED", f"통합 후 시험 {r['failed']}개가 실패했다", "tool_failure", failed=[{"name": c["name"], "message": c["message"]} for c in r["cases"] if c["result"] != "Passed"])
        return {"total": r["total"], "passed": r["passed"], "seconds": r["seconds"], "report": r["report"]}
    step("final tests", [[x["feature_id"] for x in done], *delivered], final)
    builds = {}
    wanted = platforms or [x["platform"] for x in d["analysis"]["platforms"] if x["buildable_here"]][:1] or ["windows"]
    for pf in wanted:
        builds[pf] = step(f"build {pf}", [pf, [x["feature_id"] for x in done], *delivered], lambda pf=pf: build_and_play(p, pf, store))
    notes = [{"system": sid, "note": "이번 실행에서 구현하지 않았다. 키트가 일부를 이미 제공할 수 있다"} for sid in known if sid not in [x["feature_id"] for x in done]]
    return {"project": project, "path": str(p), "kit": kit_id, "steps": log, "features": [{k: x[k] for k in ("feature_id", "status", "tests", "change_requests")} for x in done], "builds": builds, "not_implemented": notes, "warnings": [w for x in ("ui", "audio") for w in log.get(x, {}).get("warnings", [])],
            "questions": d["analysis"]["questions"], "change_requests": d["analysis"]["change_requests"] + [c for x in done for c in x["change_requests"]], "agent_usage": {"calls": team.budget.calls, "usd_list_price": round(team.budget.usd, 3)}, "ok": all(b["play"]["ok"] for b in builds.values() if "play" in b)}


def build_and_play(p: Path, platform: str, store: Store, development: bool = False) -> dict[str, Any]:
    out = OUTPUT / p.name / platform
    if projects.engine_of(p) == "unreal":
        if platform != "windows":
            raise StudioError("PLATFORM_BLOCKED", f"이 Studio의 Unreal 빌드는 Windows만 지원한다: {platform}", "unavailable")
        r = unreal.package(p, out, development)
    else:
        r = unity.build(p, platform, out, development)
    r["play"] = play(p.name, platform)
    store.record(p.name, "build", r["play"].get("ok", True), r)
    return r


def play(pid: str, platform: str, seconds: float = 8) -> dict[str, Any]:
    """Run the finished build. Android has no device here, so only the package is checked."""
    folder = OUTPUT / pid / platform
    if platform == "webgl":
        from ..engines.web import play_web
        return play_web(folder, max(seconds, 12), OUTPUT / pid / "web.png")
    if platform == "windows" and unreal.is_build(folder):
        return unreal.play(folder, seconds, OUTPUT / pid / "play.png")
    if platform == "windows":
        exe = next((f for f in sorted(folder.glob("*.exe")) if not f.name.startswith("UnityCrashHandler")), None)
        if exe is None:
            raise StudioError("BUILD_NOT_FOUND", f"{folder}에 실행 파일이 없다", "not_found")
        return unity.play_build(exe, seconds, OUTPUT / pid / "play.png")
    import zipfile
    apk = next(iter(sorted(folder.glob("*.apk"))), None)
    if apk is None:
        raise StudioError("BUILD_NOT_FOUND", f"{folder}에 APK가 없다", "not_found")
    with zipfile.ZipFile(apk) as z:
        names = set(z.namelist())
    return {"ok": {"AndroidManifest.xml", "classes.dex"} <= names, "bytes": apk.stat().st_size, "note": "패키지 구조만 확인했다. 기기에서 실행하지 않았다", "file": str(apk)}


