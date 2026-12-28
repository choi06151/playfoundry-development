"""Every operation of the studio in one list. CLI, REST, MCP and the Core manifest are made from it, so they cannot disagree about names, inputs or side effects."""
from __future__ import annotations

import inspect
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, ValidationError, create_model

from . import framework, knowledge, learning, projects
from .adapters import presentation, studios
from .engines import unity, unreal
from .store import Store
from .util import KNOWLEDGE, OUTPUT, StudioError, config

Effect = Literal["read", "write", "engine", "agents"]          # engine: starts Unity or a game; agents: also uses the signed-in Claude account


@dataclass(frozen=True)
class Op:
    name: str
    title: str
    effect: Effect
    group: str
    fn: Callable[..., Any]
    model: type[BaseModel]
    long: bool
    description: str
    produces: tuple[str, ...] = ()

    def call(self, data: dict[str, Any], job_id: str | None = None) -> Any:
        try:
            args = self.model.model_validate(data)
        except ValidationError as e:
            raise StudioError("BAD_INPUT", "; ".join(f"{'.'.join(map(str, x['loc'])) or 'input'}: {x['msg']}" for x in e.errors()[:8])) from None
        kw = {k: getattr(args, k) for k in type(args).model_fields}
        return self.fn(**kw, **({"job_id": job_id} if "job_id" in inspect.signature(self.fn).parameters else {}))


OPS: dict[str, Op] = {}
_store: Store | None = None


def store() -> Store:
    global _store
    if _store is None:
        _store = Store()
    return _store


def op(title: str, effect: Effect, group: str, long: bool = False, produces: tuple[str, ...] = ()) -> Callable[[Callable[..., Any]], Callable[..., Any]]:
    def deco(fn: Callable[..., Any]) -> Callable[..., Any]:
        hints = inspect.get_annotations(fn, eval_str=True)
        fields = {n: (hints[n], ... if p.default is inspect.Parameter.empty else p.default) for n, p in inspect.signature(fn).parameters.items() if n != "job_id"}
        model = create_model(fn.__name__, __config__=ConfigDict(extra="forbid"), **fields)  # type: ignore[call-overload]
        OPS[fn.__name__] = Op(fn.__name__, title, effect, group, fn, model, long, " ".join((fn.__doc__ or "").split()), produces)
        return fn
    return deco


def _p(project: str, write: bool = False, allow_external: bool = False, engine: str | None = "unity") -> Path:
    """The project folder. Operations that work with both engines pass engine=None and look at engine_of."""
    p = projects.path_of(project)
    if engine:
        projects.need_engine(p, engine)
    return projects.writable(p, allow_external) if write else p


# --- project --------------------------------------------------------------------------------------------------------

@op("프로젝트 생성", "engine", "project", long=True)
def create_game_project(project: str, title: str | None = None, modules: list[str] = ["foundation"], dimension: Literal["2D", "3D"] = "3D", embed: bool = False, engine: Literal["unity", "unreal"] = "unity") -> Any:  # noqa: B006
    """Create a project. Unity: with the chosen framework modules, render pipeline and input settings. Unreal: the C++ action kit, compiled, with its map; framework modules are C# and do not apply."""
    if engine == "unreal":
        if dimension == "2D" or set(modules) - {"foundation"}:
            raise StudioError("ENGINE_UNSUPPORTED", "Unreal 프로젝트는 3D C++ 키트로 만든다. 2D와 Framework 모듈은 Unity만 지원한다", "unavailable")
        return projects.create_from_kit(unreal.KIT, project, title)
    return projects.create(project, title, modules, dimension, embed=embed)


@op("프로젝트 분석", "read", "project")
def analyze_game_project(project: str) -> Any:
    """Read any Unity project without starting Unity: packages, assemblies, types, scenes, duplicate GUIDs, git state."""
    from .codebase import Codebase
    return Codebase(_p(project)).summary()


@op("프로젝트 구조", "read", "project")
def get_project_structure(project: str) -> Any:
    """Assemblies, components, scenes and asset links."""
    from .codebase import Codebase
    cb = Codebase(_p(project))
    s = cb.summary()
    return {**{k: s[k] for k in ("assemblies", "components", "scriptable_objects", "scenes", "files_by_type")}, "asset_links": {k: sorted(v) for k, v in cb.asset_links.items() if k.startswith("Assets/") and v}}


@op("프로젝트 의존성", "read", "project")
def get_project_dependencies(project: str) -> Any:
    """Unity packages, framework modules and assembly references."""
    from .codebase import Codebase
    cb = Codebase(_p(project))
    return {"packages": cb.summary()["packages"], "modules": projects.meta(cb.project).get("modules", []), "assemblies": {k: v["references"] for k, v in cb.assemblies.items()}, "cycles": cb.assembly_cycles()}


@op("프로젝트 상태", "read", "project")
def get_project_status(project: str | None = None) -> Any:
    """Last test, build, review and profile of one project, or a list of all projects of this studio."""
    def last(pid: str) -> dict[str, Any]:
        return {k: ({"ok": bool(r[0]["ok"]), "at": r[0]["created"], **{x: r[0]["data"].get(x) for x in ("total", "passed", "platform", "bytes") if x in r[0]["data"]}} if (r := store().records(pid, k, 1)) else None) for k in ("test", "build", "review", "profile", "feature")}
    if project is None:
        return {"projects": [{**{k: m.get(k) for k in ("project_id", "title", "engine", "kit", "engine_version", "modules")}, **last(m["project_id"])} for m in projects.listing()]}
    p = _p(project, engine=None)
    return {**projects.meta(p), "engine": projects.engine_of(p), **last(p.name), "jobs": [{k: j[k] for k in ("id", "kind", "status", "progress", "created")} for j in store().jobs(p.name, 10)]}


@op("코드 검색", "read", "project")
def search_code(project: str, name: str, kind: str | None = None, references: bool = False) -> Any:
    """Find symbols by name, or everything that refers to a type, including scenes and prefabs."""
    from .codebase import Codebase
    cb = Codebase(_p(project))
    return cb.references(name) if references else {"symbols": cb.find(name, kind)}


@op("변경 영향 분석", "read", "project")
def analyze_change_impact(project: str, files: list[str]) -> Any:
    """Code, scenes, prefabs and tests that a change of these files can break."""
    from .codebase import Codebase
    return Codebase(_p(project)).impact(files)


@op("캐시 정리", "write", "project")
def clean_project(project: str) -> Any:
    """Delete the folders that the engine regenerates, in a project of this studio."""
    return projects.clean(_p(project, True, engine=None))


# --- framework ------------------------------------------------------------------------------------------------------

@op("모듈 검색", "read", "framework")
def search_framework_modules(query: str = "") -> Any:
    """Find framework modules by capability. Always look here before writing new code."""
    keys = ("module_id", "name", "description", "version", "verification_status", "capabilities")
    return {"modules": framework.search(query) if query else [{k: m[k] for k in keys} for m in framework.modules().values()]}


@op("모듈 정보", "read", "framework")
def get_framework_module(module: str) -> Any:
    """Everything about one module with its test results."""
    return framework.get(module)


@op("모듈 호환성", "read", "framework")
def check_module_compatibility(module: str, engine_version: str | None = None) -> Any:
    """Does the module support this Unity version, and was it tested with it?"""
    return framework.compatibility(module, engine_version or config()["unity"]["version"])


@op("모듈 설치", "write", "framework")
def install_framework_module(project: str, modules: list[str], embed: bool = False, allow_external: bool = False) -> Any:
    """Add modules and what they need to a project. Projects that this studio did not make need allow_external from the user."""
    return projects.install(_p(project, True, allow_external), modules, embed, allow_external)


@op("Starter Kit 목록", "read", "framework")
def list_starter_kits() -> Any:
    """Playable starting points of both engines with their features and modules."""
    return {"kits": list(projects.kits(None).values())}


@op("Starter Kit로 생성", "engine", "framework", long=True)
def create_from_starter_kit(kit: str, project: str, title: str | None = None, embed: bool = False) -> Any:
    """Create a playable project from a kit."""
    return projects.create_from_kit(kit, project, title, embed)


@op("Framework 검증", "engine", "framework", long=True)
def verify_framework() -> Any:
    """Run the module tests with dotnet and in the Unity editor and record the result per module."""
    from .verify import verify
    r = verify()
    store().record("framework", "test", r["ok"], r)
    return r


@op("모듈 후보 등록", "write", "framework")
def register_module_candidate(candidate: str, title: str, description: str, sources: list[str], tests: list[str], dependencies: list[str] = [], origin: str = "", capabilities: list[str] = [], use_when: str = "", avoid_when: str = "", keywords: list[str] = [], category: str = "") -> Any:  # noqa: B006
    """Copy finished code out of its game as a candidate for the framework and check it. It is not shared until it is validated and promoted."""
    return learning.register(candidate, title, description, sources, tests, dependencies, origin, capabilities, use_when, avoid_when, keywords, category)


@op("모듈 후보 검증", "engine", "framework", long=True)
def validate_module_candidate(candidate: str) -> Any:
    """Compile and test a candidate in an empty project with only its dependencies."""
    return learning.validate(candidate)


@op("모듈 후보 목록", "read", "framework")
def list_module_candidates() -> Any:
    """Candidates and their state."""
    return {"candidates": learning.listing()}


# --- development ----------------------------------------------------------------------------------------------------

@op("기획 분석", "read", "development")
def analyze_game_spec(spec: str, engine: Literal["auto", "unity", "unreal"] = "auto") -> Any:
    """Check a Design Studio game_spec.json, choose the engine and list requirements, module coverage, open questions and feasibility."""
    from .pipeline import spec as sp
    return sp.analyze(sp.load(Path(spec)), engine)


@op("엔진 추천", "read", "development")
def recommend_engine(spec: str) -> Any:
    """Unity or Unreal for a finished design: points with reasons, what blocks an engine, what it costs, and whether a person has to decide."""
    from .pipeline import engine_choice, spec as sp
    return engine_choice.decide(sp.load(Path(spec)))


@op("기술 설계 생성", "write", "development", produces=("document", "data"))
def generate_technical_design(spec: str, project: str, engine: Literal["auto", "unity", "unreal"] = "auto") -> Any:
    """Write the technical design and plan of a specification to Output/<project>/design."""
    from .pipeline import prototype as pt
    d = pt.plan_only(Path(spec), engine=engine)
    return {"design": d["design"], "files": pt.save_documents(projects.check_id(project, "project id"), d)}


@op("구현 계획 생성", "read", "development")
def create_implementation_plan(spec: str, release: Literal["prototype", "mvp", "full", "post_launch"] | None = None, engine: Literal["auto", "unity", "unreal"] = "auto") -> Any:
    """Tasks with dependencies, agents, write limits, acceptance criteria, and which of them may run at the same time."""
    from .pipeline import prototype as pt
    return pt.plan_only(Path(spec), release, engine)["plan"]


def _implement(project: str, feature: Any, job_id: str | None, max_calls: int | None, max_usd: float | None) -> Any:
    from .agents.runtime import Budget, Team
    from .pipeline.implement import implement_feature as run
    s = store()
    jid = job_id or s.start_job("implement_feature", project, {})
    team = Team(s, None, Budget.from_config(max_calls=max_calls, max_usd=max_usd), jid)
    return {**run(_p(project, True), feature, s, team, jid), "agent_usage": {"calls": team.budget.calls, "usd_list_price": round(team.budget.usd, 3)}}


@op("기능 구현", "agents", "development", long=True, produces=("source_code",))
def implement_feature(project: str, feature: str, max_calls: int | None = None, max_usd: float | None = None, job_id: str | None = None) -> Any:
    """Implement a feature file: author agent, separate tester, real Unity tests, repair with a limit, separate reviewer. The project is restored when it fails."""
    from .pipeline import spec as sp
    return _implement(project, sp.feature_file(Path(feature)), job_id, max_calls, max_usd)


@op("시스템 구현", "agents", "development", long=True, produces=("source_code",))
def implement_game_system(project: str, spec: str, system: str, max_calls: int | None = None, max_usd: float | None = None, job_id: str | None = None) -> Any:
    """Implement one system of a game specification in an existing project."""
    from .pipeline import spec as sp
    return _implement(project, sp.feature_of(sp.load(Path(spec)), system), job_id, max_calls, max_usd)


@op("시제품 제작", "agents", "development", long=True, produces=("prototype", "source_code", "build"))
def build_prototype(spec: str, project: str, systems: list[str] | None = None, assets: list[str] | None = None, level: str | None = None, level_quality: Literal["graybox", "high", "scan"] = "graybox", ui: str | None = None, audio: str | None = None, platforms: list[str] | None = None, max_calls: int | None = None, max_usd: float | None = None, engine: Literal["auto", "unity", "unreal"] = "auto", job_id: str | None = None) -> Any:
    """From a game specification to a tested, built game. `engine` auto follows the design, then the rules of recommend_engine. `systems` limits what agents implement; an empty list uses only the kit, and Unreal supports only that."""
    from .pipeline import prototype as pt
    s = store()
    return pt.build_prototype(s, job_id or s.start_job("build_prototype", project, {}), spec, project, systems, assets, level, platforms, max_calls, max_usd, ui=ui, audio=audio, engine=engine, level_quality=level_quality)


@op("한 문장으로 배경 만들기", "agents", "development", long=True, produces=("prototype", "build"))
def make_scene(project: str, brief: str, rounds: int = 3, target: float = 8.0, build: bool = True, max_calls: int | None = None, max_usd: float | None = None, job_id: str | None = None) -> Any:
    """From one sentence to an Unreal scene of CC0 scans: an artist writes layout and theme, the studio builds and photographs it, a separate critic scores the pictures, and the artist improves it until `target` (0-10) or `rounds`. The best version is built in full detail, and as a Windows game unless `build` is false. Makes the project when it does not exist. Needs Unreal, Blender and the signed-in Claude account; takes hours. Suits places that the parts of World Studio can make, today mostly stone and ruins."""
    from .agents.runtime import Budget, Team
    from .pipeline.scene import make_scene as run
    s = store()
    jid = job_id or s.start_job("make_scene", project, {})
    budget = Budget.from_config(max_calls=max_calls, max_usd=max_usd, max_seconds=config().get("budget", {}).get("scene_max_seconds", 14400))
    return run(s, jid, project, brief, Team(s, None, budget, jid), rounds, target, build)


@op("기능 통합 확인", "engine", "development", long=True)
def integrate_feature(project: str) -> Any:
    """After changes: rebuild the scenes from their specs, run all play tests and the static review. Says whether the project is whole."""
    from .codebase import Codebase
    from .review import review
    p = _p(project, True)
    scenes = projects.assemble_scenes(p)
    t, r = run_tests(project), review(Codebase(p))
    return {"ok": t["ok"] and r["ok"], "scene_problems": [x for s in scenes for x in s.get("problems", [])], "tests": {k: t[k] for k in ("total", "passed", "failed")}, "review": r["counts"]}


@op("작업 상태", "read", "development")
def get_development_job_status(job: str | None = None) -> Any:
    """One job with its result and agent calls, or the latest jobs."""
    if job is None:
        return {"jobs": [{k: j[k] for k in ("id", "kind", "project", "status", "progress", "created", "updated")} for j in store().jobs()]}
    return {**store().job(job), "agent_calls": store().calls(job)}


# --- engine ---------------------------------------------------------------------------------------------------------

@op("엔진 상태", "read", "engine")
def get_engine_status() -> Any:
    """Installed editors and platforms, editors that are open and reachable, and the Unreal state."""
    return {"unity": {"editors": unity.editors(), "default": config()["unity"]["version"], "connected": unity.cli_status()}, "unreal": unreal.status()}


@op("씬 구조", "engine", "engine")
def get_scene_structure(project: str, scene: str, depth: int = 3) -> Any:
    """Objects and components of a scene, read by the Unity editor."""
    return unity.commands(_p(project), [{"command": "scene_structure", "scene": scene, "depth": depth}], "structure")["results"][0]["output"]


@op("씬 명세 저장", "write", "engine")
def create_scene(project: str, spec: dict[str, Any]) -> Any:
    """Store a scene specification in the project. assemble_scene builds it."""
    from .util import write_json
    name = spec.get("scene_name")
    if not isinstance(name, str) or not name.replace("_", "").replace("-", "").isalnum():
        raise StudioError("BAD_SCENE_NAME", "scene_name에는 글자, 숫자, '-', '_'만 쓴다")
    f = _p(project, True) / "Specs" / f"{name.lower()}.scene.json"
    return {"file": str(write_json(f, spec)), "next": "assemble_scene"}


@op("씬 조립", "engine", "engine")
def assemble_scene(project: str, spec: str | None = None) -> Any:
    """Build scenes from their specifications. Repeating it gives the same scene; objects made by hand are kept."""
    return {"scenes": projects.assemble_scenes(_p(project, True), [Path(spec).resolve()] if spec else None)}


@op("파일 가져오기", "engine", "engine")
def import_asset(project: str, source: str, target: str, settings: dict[str, Any] = {}) -> Any:  # noqa: B006
    """Import one model, texture or sound file and check the result."""
    p = _p(project, True)
    return unity.commands(p, [{"command": "import_asset", "source": str(Path(source).resolve()), "target": target, "settings": settings}], "import")["results"][0]["output"]


@op("Art Studio 에셋 통합", "engine", "engine", produces=("unity_prefab",))
def integrate_asset(project: str, artifact: str) -> Any:
    """Import an Art Studio package with Art Studio's own Unity importer."""
    return studios.integrate_art(_p(project, True), artifact)


@op("World Studio 맵 통합", "engine", "engine", produces=("unity_scene",))
def integrate_level(project: str, level: str, scene: str | None = None, quality: Literal["graybox", "high", "scan"] = "graybox") -> Any:
    """Put a World Studio map into the game. Unity: into the scene as collision, markers and NavMesh. Unreal: as a new level that becomes the start map; enemies appear at its markers. `quality` high (Unreal, cathedral boss arena, needs Blender) replaces the boxes by a detailed hall. `quality` scan (Unreal, needs Blender, downloads CC0 scans once) builds a scene layout of World Studio, for example chapel_shrine, with wind, water, mist and weather."""
    return studios.integrate_level(_p(project, True, engine=None), level, scene, quality=quality)


@op("UI Studio 화면 통합", "engine", "engine", long=True, produces=("unity_scene",))
def integrate_ui(project: str, ui: str) -> Any:
    """Replace the placeholder HUD of a kit project with the screens of UI Studio, connected to the values and commands of the game. Lists what the screens expect and the game does not have."""
    return presentation.integrate_ui(_p(project, True), ui)


@op("Audio Studio 소리 통합", "engine", "engine", long=True, produces=("unity_scene",))
def integrate_audio(project: str, audio: str) -> Any:
    """Put the sounds and music of an Audio Studio build into a kit project and connect them to the events of the game. Lists events without a sound."""
    return presentation.integrate_audio(_p(project, True), audio)


@op("게임 실행", "engine", "engine")
def run_game(project: str, platform: Literal["windows", "webgl", "android"] = "windows", seconds: float = 8, stay_open: bool = False) -> Any:
    """Start the finished build, look for errors and take a picture. stay_open leaves a Windows game open for a person to play."""
    from .pipeline import prototype as pt
    pid = projects.path_of(project).name
    if not stay_open:
        return pt.play(pid, platform, seconds)
    import subprocess
    folder = OUTPUT / pid / "windows"
    exe = unreal.game_exe(folder) if unreal.is_build(folder) else next((f for f in sorted(folder.glob("*.exe")) if not f.name.startswith("UnityCrashHandler")), None)
    if platform != "windows" or exe is None:
        raise StudioError("BUILD_NOT_FOUND", "열어 둘 Windows 빌드가 없다", "not_found")
    q = subprocess.Popen([str(exe)])
    store().record(pid, "running", True, {"pid": q.pid, "exe": exe.name})
    return {"ok": True, "pid": q.pid, "next": "stop_game"}


@op("게임 종료", "write", "engine")
def stop_game(project: str) -> Any:
    """Close the game that run_game left open."""
    import subprocess
    r = store().records(projects.path_of(project).name, "running", 1)
    if not r:
        return {"stopped": False, "reason": "열어 둔 게임이 없다"}
    d = r[0]["data"]
    # the process id may belong to another program by now, so the name must match as well
    out = subprocess.run(["taskkill", "/FI", f"PID eq {d['pid']}", "/FI", f"IMAGENAME eq {d['exe']}", "/F"], capture_output=True).stdout
    return {"stopped": str(d["pid"]).encode() in out}


@op("엔진 로그", "read", "engine")
def get_engine_logs(project: str, limit: int = 5) -> Any:
    """The newest engine logs of a project with the problems found in them."""
    from .util import LOGS, redact
    rows = []
    p = projects.path_of(project)
    if projects.engine_of(p) == "unreal":
        for f in sorted((LOGS / "unreal").glob(f"{p.name}-*.log"), key=lambda f: -f.stat().st_mtime)[:limit]:
            t = unreal.read_log(f)
            rows.append({"log": str(f), "errors": unreal.parse_errors(t, p)[:20], "problems": [x.strip()[:300] for x in t.splitlines() if ": Error: " in x or "Fatal error" in x][:20], "tail": redact(t[-600:])})
        return {"logs": rows}
    for f in sorted((LOGS / "unity").glob(f"{projects.path_of(project).name}-*.log"), key=lambda f: -f.stat().st_mtime)[:limit]:
        t = f.read_text(encoding="utf-8", errors="replace")
        rows.append({"log": str(f), "errors": [d.__dict__ for d in unity.parse_log(t) if d.level == "error"][:20], "problems": unity.log_problems(t), "tail": redact(t[-600:])})
    return {"logs": rows}


# --- quality --------------------------------------------------------------------------------------------------------

@op("컴파일", "engine", "quality")
def compile_project(project: str) -> Any:
    """Compile in the real editor. No errors here does not mean that the game works."""
    p = _p(project, engine=None)
    r = unreal.compile_project(p) if projects.engine_of(p) == "unreal" else unity.compile_project(p)
    store().record(p.name, "compile", r["ok"], r)
    return r


@op("컴파일 오류 분석", "read", "quality")
def analyze_compile_errors(project: str, log: str | None = None) -> Any:
    """Errors of the last compile, grouped by kind, with the code around them."""
    from .util import LOGS, inside
    p = _p(project, engine=None)
    if log:
        text = unreal.read_log(inside(log, LOGS))
        errors = unreal.parse_errors(text, p) if projects.engine_of(p) == "unreal" else [d.__dict__ for d in unity.parse_log(text) if d.level == "error"]
    else:
        r = store().records(p.name, "compile", 1)
        if not r:
            raise StudioError("NO_COMPILE", "컴파일 기록이 없다. 먼저 compile을 실행한다", "not_found")
        errors = r[0]["data"]["errors"]
    groups: dict[str, list[Any]] = {}
    for e in errors:
        f = p / e["file"]
        lines = f.read_text(encoding="utf-8-sig", errors="replace").splitlines() if f.is_file() else []
        groups.setdefault(e["category"], []).append({**e, "code_around": lines[max(0, e["line"] - 3):e["line"] + 2]})
    return {"total": len(errors), "groups": groups, "first": errors[0] if errors else None, "hint": "한 오류가 다른 오류를 만든다. 첫 오류부터 고친다" if len(errors) > 1 else ""}


@op("정적 코드 리뷰", "read", "quality")
def run_code_review(project: str, files: list[str] | None = None) -> Any:
    """Rule based review. Findings say whether reading proves them or only a measurement can."""
    from .codebase import Codebase
    from .review import review
    p = _p(project)
    r = review(Codebase(p), files)
    store().record(p.name, "review", r["ok"], r)
    return r


@op("테스트 실행", "engine", "quality", long=True)
def run_tests(project: str, mode: Literal["EditMode", "PlayMode"] = "PlayMode", filter: str | None = None) -> Any:
    """Run the tests in the real editor. Zero tests is not a pass. Unreal has one kind of test: `mode` is ignored and `filter` is the start of the test names."""
    p = _p(project, engine=None)
    if projects.engine_of(p) == "unreal":
        r = unreal.run_tests(p, filter or "AIGS.")
        store().record(p.name, "test", r["ok"], r)
        return r
    r = unity.run_tests(p, mode, filter)
    store().record(p.name, "test", r["ok"], r)
    if r["ok"] and mode == "PlayMode" and not filter and projects.PROJECTS in p.parents and (kit := projects.meta(p).get("kit")):
        from .verify import kit_passed
        r["modules_proven_in_a_game"] = kit_passed(kit, r["total"], p)
    return r


@op("테스트 결과", "read", "quality")
def get_test_results(project: str, limit: int = 5) -> Any:
    """Recorded test runs, newest first."""
    return {"runs": store().records(project if project == "framework" else projects.path_of(project).name, "test", limit)}


@op("성능 측정", "engine", "quality", long=True)
def analyze_performance(project: str, seconds: float = 10, build: bool = True) -> Any:
    """Build a development player and measure frame time, garbage, draw calls and memory in it."""
    from .pipeline import profile
    p = _p(project)
    r = profile.capture(p, seconds, build=build)
    store().record(p.name, "profile", r["report"]["ok"], r)
    return r


@op("최적화 보고서", "read", "quality")
def generate_optimization_report(project: str) -> Any:
    """Compare the last two measurements and list what is over the budget, with static hints for where to look."""
    from .codebase import Codebase
    from .pipeline import profile
    from .review import review
    p = _p(project)
    runs = store().records(p.name, "profile", 2)
    if not runs:
        raise StudioError("NO_MEASUREMENT", "성능 측정 기록이 없다. 먼저 profile을 실행한다", "not_found")
    hints = [f for f in review(Codebase(p))["findings"] if f["basis"] == "measure"]
    return {"latest": runs[0]["data"], "comparison": profile.compare(Path(runs[1]["data"]["file"]), Path(runs[0]["data"]["file"])) if len(runs) > 1 else None, "places_to_look": hints, "note": "정적 힌트는 후보일 뿐이다. 측정값이 목표 안이면 고칠 필요가 없다"}


# --- build ----------------------------------------------------------------------------------------------------------

@op("빌드", "engine", "build", long=True, produces=("build",))
def build_game(project: str, platform: Literal["windows", "webgl", "android", "ios"] = "windows", development: bool = False) -> Any:
    """Build and then start the result once. Nothing is uploaded to a store. Unreal builds for Windows only."""
    from .pipeline import prototype as pt
    return pt.build_and_play(_p(project, True, engine=None), platform, store(), development)


@op("빌드 기록", "read", "build")
def get_build_status(project: str) -> Any:
    """Recorded builds, newest first."""
    return {"builds": store().records(projects.path_of(project).name, "build", 10)}


@op("빌드 결과물", "read", "build")
def get_build_artifact(project: str, platform: str = "windows") -> Any:
    """Where the build is and how big it is."""
    f = OUTPUT / projects.path_of(project).name / Path(platform).name
    files = [x for x in f.rglob("*") if x.is_file()] if f.is_dir() else []
    if not files:
        raise StudioError("BUILD_NOT_FOUND", f"{platform} 빌드가 없다", "not_found")
    return {"folder": str(f), "files": len(files), "bytes": sum(x.stat().st_size for x in files)}


@op("빌드 확인", "engine", "build")
def validate_build(project: str, platform: Literal["windows", "webgl", "android"] = "windows") -> Any:
    """Start an existing build and look for errors."""
    from .pipeline import prototype as pt
    return pt.play(projects.path_of(project).name, platform)


# --- knowledge ------------------------------------------------------------------------------------------------------

@op("개발 지식 검색", "read", "knowledge")
def search_development_knowledge(query: str, engine: str | None = None, limit: int = 10) -> Any:
    """Knowledge with source and verification status."""
    return {"entries": knowledge.search(query, None, engine, limit)}


@op("검증된 코드 검색", "read", "knowledge")
def search_verified_code(query: str) -> Any:
    """Framework modules whose current source passed its tests."""
    ok = {"Fully Verified", "Partially Verified"}
    return {"modules": [m for m in framework.search(query) if m["verification_status"] in ok]}


@op("문제 해결 검색", "read", "knowledge")
def search_troubleshooting(query: str) -> Any:
    """Known failures, their causes and fixes."""
    return {"entries": knowledge.search(query, "troubleshooting") or knowledge.search(query)}


@op("개발 패턴", "read", "knowledge")
def get_development_pattern(knowledge_id: str) -> Any:
    """One knowledge entry in full."""
    return knowledge.get(knowledge_id)


@op("지식 추가", "write", "knowledge")
def add_knowledge(entry: dict[str, Any]) -> Any:
    """Add an unproven entry (status candidate). Agents never see candidates."""
    return knowledge.add(entry, by_agent=True)


@op("연동 확인", "read", "integration")
def check_integrations() -> Any:
    """Which other studios are here and what can be read from them."""
    return studios.check()


@op("진단", "read", "integration")
def doctor() -> Any:
    """What works on this computer."""
    import shutil
    from .engines import web
    rows = []

    def add(name: str, ok: bool, detail: str, need: bool = True) -> None:
        rows.append({"check": name, "ok": ok, "needed": need, "detail": detail})
    e = unity.editors()
    v = config()["unity"]["version"]
    add("Unity", v in e, f"{v}: {', '.join(e[v]['platforms'])}" if v in e else f"{v} 없음. 설치됨: {', '.join(e) or '없음'}")
    free = shutil.disk_usage(projects.PROJECTS.parent).free // 2**20
    add("디스크", free >= config()["unity"]["min_free_disk_mb"], f"{free} MB 남음")
    add("claude CLI", bool(shutil.which("claude")), "에이전트 실행에 쓴다", False)
    add("dotnet", bool(shutil.which("dotnet")), "엔진 없는 빠른 시험에 쓴다", False)
    add("브라우저", bool(web.browser()), "WebGL 확인에 쓴다", False)
    u = unreal.status()
    add("Unreal", u["installed"], u["note"], False)
    add("지식", bool(list((KNOWLEDGE / "entries").glob("*.json"))), f"{len(knowledge.all_entries())}개")
    add("Framework", bool(framework.modules()), ", ".join(f"{k}({m['verification_status']})" for k, m in framework.modules().items()))
    return {"ok": all(r["ok"] for r in rows if r["needed"]), "checks": rows}


