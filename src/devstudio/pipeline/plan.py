"""Technical design and implementation plan. Both are data first; the Markdown is rendered from it."""
from __future__ import annotations

from typing import Any

from .. import framework, projects
from ..util import StudioError, config, now
from . import spec as sp


def _decision(topic: str, choice: str, reason: str, alternatives: list[str], cost: str = "") -> dict[str, Any]:
    return {"topic": topic, "choice": choice, "reason": reason, "alternatives": alternatives, "cost": cost}


def technical_design(s: dict[str, Any], a: dict[str, Any] | None = None, kit_id: str | None = None) -> dict[str, Any]:
    a = a or sp.analyze(s)
    if a["engine"]["engine"] == "unreal":
        from .unreal_game import technical_design as unreal_design
        return unreal_design(s, a)
    kit = projects.kits()[kit_id or a["kit"]["kit_id"]]
    mods = framework.closure(sorted({*a["modules"], *kit["modules"], "tools"}))
    kinds = {r["kind"] for r in a["systems"]}
    platforms = [p["platform"] for p in a["platforms"]] or ["windows"]
    web, mobile = "webgl" in platforms, bool({"android", "ios"} & set(platforms))
    saves, dim = "persistence" in mods, kit["dimension"]
    r = a["engine"]["recommendation"]
    decisions = [
        _decision("엔진", "Unity", {"user": "사용자가 정했다", "design": "기획이 정했다", "rules": "기획을 규칙으로 평가했다"}[a["engine"]["decided_by"]] + "".join(f"; {x['reason']}" for x in r["reasons"] if x["engine"] == "unity"), [f"Unreal ({r['scores']['unreal']}점, Unity {r['scores']['unity']}점)"], "; ".join(a["engine"]["trade_offs"])),
        _decision("시작점", f"Starter Kit '{kit['kit_id']}'", "; ".join(a["kit"]["reasons"]) or "사용자가 지정했다", [f"{x['kit_id']} ({x['score']}점)" for x in a["kit"]["alternatives"]] + ["빈 프로젝트에서 시작"], "키트의 구조를 따라야 한다"),
        _decision("규칙과 엔진 분리", "게임 규칙은 순수 C#, MonoBehaviour는 입력과 표현만 맡는다", "규칙을 엔진 없이 빠르게 시험할 수 있다", ["MonoBehaviour에 규칙까지 작성: 작은 시제품은 더 빠르지만 자동 시험이 느려진다"]),
        _decision("데이터", "JSON TextAsset", "Design Studio 수치를 변환 없이 읽고 사람이 고칠 수 있다", ["ScriptableObject: 에디터 편집은 편하지만 기획 원본과 이중 관리가 된다"]),
        _decision("객체 연결", "Inspector 참조와 ServiceHost 등록", "숨은 전역 의존이 없다", ["DI 컨테이너: 이 규모에서는 배울 것만 늘어난다", "싱글턴: 시험마다 상태가 남는다"]),
    ]
    if saves:
        decisions.append(_decision("저장", "SaveStore: 임시 파일에 쓰고 교체, 체크섬, 백업, 버전 이전" + ("; WebGL은 IndexedDB 동기화" if web else ""), "저장 중 종료해도 직전 저장으로 돌아간다", ["PlayerPrefs: 큰 저장과 손상 복구에 맞지 않는다"]))
    if {"enemy", "combat"} & kinds or "combat" in kit["modules"]:
        decisions.append(_decision("반복 생성", "GameObjectPool", "적과 투사체가 계속 생긴다", ["Instantiate/Destroy: 수가 적으면 충분하다"]))
    budget = {"target_fps": 60, "frame_ms": 16.6, "gc_alloc_per_frame_bytes": 1024, "basis": "목표값. profile 명령의 실측과 비교한다"}
    if web or mobile:
        budget.update(draw_calls=150, download_mb=40 if web else None, memory_mb=512 if mobile else 1024)
    risks = [*a["risks"], *({"risk": f"{r['name']}: {r['note']}", "level": "medium", "mitigation": "작은 기능으로 나눠 구현하고 인수 조건을 자동 테스트로 만든다"} for r in a["systems"] if r["coverage"] == "new_code")]
    risks += [{"risk": f"{p['platform']} 빌드 불가", "level": "medium", "mitigation": p["reason"]} for p in a["platforms"] if not p["buildable_here"]]
    return {
        "schema_version": "1.0.0", "project_id": s["project_id"], "title": s["title"], "created": now(), "kit": kit["kit_id"], "modules": mods,
        "target_engine": "unity", "engine_choice": a["engine"], "engine_version": config()["unity"]["version"], "target_platforms": a["platforms"],
        "architecture": {"style": "컴포넌트 + 순수 C# 규칙", "layers": ["Framework Core (엔진 없음)", "Framework Unity", "Game Scripts", "Scene Spec"], "assemblies": ["Game", "Game.PlayTests", *(f"AIGS.{_asm(m)}" for m in mods if m != "tools")]},
        "runtime_modules": [{"module": m, "status": framework.get(m)["verification_status"], "version": framework.get(m)["version"]} for m in mods], "editor_module": "com.aigamestudio.tools (씬 조립, 통합, 빌드)",
        "data_model": {"source": sorted(kit.get("data", {}).values()), "from_design": [f"simulations.{k}" for k in s.get("simulations", {})]},
        "scene_structure": {"scenes": [f.name.removesuffix(".scene.json") for f in sorted((projects.KITS / _folder(kit) / "Specs").glob("*.scene.json"))], "method": "Specs/*.scene.json을 에디터 도구가 조립한다. 다시 실행해도 결과가 같다"},
        "game_state": "키트의 상태 기계를 확장한다", "input": "Input System. PlayerInputSource가 키보드, 게임패드, 가상 입력을 하나로 묶는다" if "gameplay" in mods else "uGUI와 Input System UI 모듈",
        "asset_loading": "직접 참조. 콘텐츠 용량이 커지면 Addressables를 검토한다", "save": "SaveStore" if saves else "저장 없음",
        "ui_integration": {"screens": a["screens"], "note": _delivery(kit, "ui")}, "audio_integration": {"requests": a["sounds"], "note": _delivery(kit, "audio")},
        "network": "없음", "performance_budget": budget, "testing": ["규칙: EditMode 또는 dotnet", "인수 조건: PlayMode", "빌드: 실행해서 예외 확인"],
        "build": {p["platform"]: "가능" if p["buildable_here"] else p["reason"] for p in a["platforms"]}, "external_dependencies": sorted({k for m in mods for k in framework.get(m)["unity_dependencies"]} | set(kit.get("unity_packages", {}))),
        "dimension": dim, "decisions": decisions, "risks": risks, "questions": a["questions"], "change_requests": a["change_requests"],
    }


def _delivery(kit: dict[str, Any], what: str) -> str:
    from ..adapters.studios import root_of
    title, own, op = {"ui": ("UI Studio", "키트의 HUD를 쓴다", "integrate_ui"), "audio": ("Audio Studio", "소리 없이 사건만 알린다", "integrate_audio")}[what]
    try:
        root_of(what)
    except StudioError:
        return f"{own}. {title} 폴더를 찾지 못했다"
    return f"{title}의 결과물을 {op}로 붙인다. 붙이기 전에는 {own}" if what in kit.get("accepts", {}) else f"{own}. 이 키트는 {title}의 결과물을 받지 않는다"


def _asm(mid: str) -> str:
    from ..learning import _asm as name
    return name(mid)


def _folder(kit: dict[str, Any]) -> str:
    from pathlib import Path
    return Path(kit["path"]).name


SCRIPTS, DATA, TESTS, SPECS = "Assets/Game/Scripts/", "Assets/Game/Data/", "Assets/Game/Tests/PlayMode/", "Specs/"


def implementation_plan(s: dict[str, Any], tdd: dict[str, Any], a: dict[str, Any] | None = None, release: str | None = None) -> dict[str, Any]:
    """Tasks as a DAG. Tasks that write the same place are never in the same wave."""
    a = a or sp.analyze(s)
    pid, tasks = s["project_id"], []

    def add(tid: str, title: str, agent: str, deps: list[str], writes: list[str], *, feature: str | None = None, requirements: list[str] | None = None, acceptance: list[Any] | None = None, tests: list[str] | None = None, effort: float = 0.5, risk: str = "low", kind: str = "studio", outputs: list[str] | None = None) -> None:
        tasks.append({"task_id": tid, "feature_id": feature, "project_id": pid, "description": title, "kind": kind, "requirements": requirements or [], "dependencies": deps, "assigned_agent": agent, "target_files": [], "allowed_write_paths": writes, "expected_outputs": outputs or [],
                      "acceptance_criteria": acceptance or [], "required_tests": tests or [], "estimated_effort_hours": effort, "risk": risk, "status": "pending"})
    add("project", f"'{tdd['kit']}' 키트로 프로젝트를 만들고 모듈을 설치한다", "studio", [], ["*"], kind="setup", outputs=["Assets/", "Packages/manifest.json"])
    if "growth" in s.get("simulations", {}) and "simulations.growth" in projects.kits()[tdd["kit"]].get("accepts", {}):
        add("data-growth", "기획의 성장 수치를 데이터 파일로 옮긴다", "studio", ["project"], [projects.kits()[tdd["kit"]]["accepts"]["simulations.growth"]], kind="data", tests=["키트 PlayMode 전체"])
    base = ["data-growth"] if tasks[-1]["task_id"] == "data-growth" else ["project"]
    prio = {sid: f for f in reversed(s["plan"]["features"]) for sid in f.get("systems", [])}
    order = _topological({y["id"]: [d for d in y.get("depends_on", []) if any(z["id"] == d for z in s["systems"])] for y in s["systems"]})
    rank = {"prototype": 0, "mvp": 1, "full": 2, "post_launch": 3}
    chosen, skipped = [], []
    for sid in order:
        f = prio.get(sid)
        (skipped if release and f and rank[f["release"]] > rank[release] else chosen).append(sid)
    rows = {r["system_id"]: r for r in a["systems"]}
    for sid in chosen:
        y, r, f = next(y for y in s["systems"] if y["id"] == sid), rows[sid], prio.get(sid)
        add(f"system-{sid}", f"{y['name']}: 키트가 이미 하는 것을 확인하고 모자란 규칙만 구현한다", r["role"], [*base, *(f"system-{d}" for d in y.get("depends_on", []) if d in chosen)], [SCRIPTS, DATA, SPECS], feature=sid, requirements=y["rules"], acceptance=y["acceptance"],
            tests=[f"인수 조건 {c['id']}" for c in y["acceptance"]], effort=(f or {}).get("hours_likely", 4), risk="medium" if r["coverage"] == "new_code" or r["vague_rules"] else "low", kind="feature", outputs=[SCRIPTS, TESTS])
    last = [f"system-{x}" for x in chosen] or base
    for x in s.get("production", {}).get("assets", []):
        if x.get("phase") == "prototype" or not release:
            add(f"asset-{x['id']}", f"{x['name']} 에셋을 연결한다. 없으면 도형을 쓰고 요청으로 남긴다", "studio", base, [f"Assets/ArtStudio/{x['name']}/"], kind="asset", requirements=[x["description"]])
    for x in s.get("production", {}).get("levels", []):
        add(f"level-{x['id']}", f"{x['name']} 맵을 통합한다. 맵이 없으면 키트의 레벨을 쓴다", "studio", base, ["Assets/Game/Scenes/"], kind="level")
    add("assemble", "씬 명세로 씬을 조립한다", "studio", [t["task_id"] for t in tasks if t["kind"] in ("feature", "asset", "level")] or last, ["Assets/Game/Scenes/"], kind="scene")
    add("test", "PlayMode 전체를 실행한다", "test-engineer", ["assemble"], [TESTS], kind="test")
    add("review", "작성자와 다른 에이전트가 코드를 검토한다", "code-review", ["test"], [], kind="review")
    for p in tdd["target_platforms"]:
        if p["buildable_here"]:
            add(f"build-{p['platform']}", f"{p['platform']} 빌드", "build-engineer", ["test"], [f"Output/{pid}/{p['platform']}/"], kind="build")
    waves = schedule(tasks)
    return {"schema_version": "1.0.0", "project_id": pid, "release": release or "all", "tasks": tasks, "waves": waves, "skipped_systems": skipped, "parallel_note": "같은 폴더에 쓰는 기능 작업은 순서대로 한다. Unity는 프로젝트마다 한 번에 하나만 열린다"}


def _topological(deps: dict[str, list[str]]) -> list[str]:
    out: list[str] = []
    left = dict(deps)
    while left:
        ready = [k for k, v in left.items() if all(d in out for d in v)]
        if not ready:
            raise StudioError("DEPENDENCY_CYCLE", f"시스템 의존이 순환한다: {', '.join(left)}", details_ids=list(left))
        out += ready
        for k in ready:
            del left[k]
    return out


def _overlap(a: list[str], b: list[str]) -> bool:
    return any(x == "*" or y == "*" or x.startswith(y) or y.startswith(x) for x in a for y in b)


def schedule(tasks: list[dict[str, Any]]) -> list[list[str]]:
    """Waves of tasks that may run at the same time: dependencies done, and no two write the same place."""
    _topological({t["task_id"]: t["dependencies"] for t in tasks})
    done: set[str] = set()
    waves, left = [], list(tasks)
    while left:
        wave: list[dict[str, Any]] = []
        for t in left:
            if all(d in done for d in t["dependencies"]) and not any(_overlap(t["allowed_write_paths"], w["allowed_write_paths"]) for w in wave):
                wave.append(t)
        waves.append([t["task_id"] for t in wave])
        done |= set(waves[-1])
        left = [t for t in left if t["task_id"] not in done]
    return waves


def render_design(d: dict[str, Any]) -> str:
    row = lambda xs: "| " + " | ".join(str(x).replace("|", "\\|").replace("\n", " ") for x in xs) + " |"  # noqa: E731
    out = [f"# {d['title']}: 기술 설계", f"엔진 {d['target_engine'].capitalize()} {d['engine_version']}, 시작점 `{d['kit']}`, 모듈 {', '.join(d['modules']) or '없음'}", "## 결정"]
    out += [f"### {x['topic']}\n\n{x['choice']}\n\n이유: {x['reason']}\n\n대안: {'; '.join(x['alternatives']) or '없음'}" + (f"\n\n대가: {x['cost']}" if x["cost"] else "") for x in d["decisions"]]
    out += ["## 구조", "\n".join(f"- {k}: {v if isinstance(v, str) else ', '.join(map(str, v))}" for k, v in d["architecture"].items()), "## 모듈 검증 상태", "\n".join([row(["모듈", "버전", "상태"]), "|---|---|---|", *(row([m["module"], m["version"], m["status"]]) for m in d["runtime_modules"])]),
            "## 데이터, 씬, 입력, 저장", f"- 데이터: {', '.join(d['data_model']['source'])}\n- 기획 수치: {', '.join(d['data_model']['from_design']) or '없음'}\n- 씬: {', '.join(d['scene_structure']['scenes'])}. {d['scene_structure']['method']}\n- 입력: {d['input']}\n- 에셋: {d['asset_loading']}\n- 저장: {d['save']}\n- 네트워크: {d['network']}",
            "## UI와 소리", f"- 화면: {', '.join(d['ui_integration']['screens']) or '없음'}. {d['ui_integration']['note']}\n- 소리 요청 {d['audio_integration']['requests']}개. {d['audio_integration']['note']}",
            "## 성능 목표", "\n".join(f"- {k}: {v}" for k, v in d["performance_budget"].items() if v is not None), "## 시험", "\n".join(f"- {t}" for t in d["testing"]), "## 빌드", "\n".join(f"- {k}: {v}" for k, v in d["build"].items()) or "- 지정한 플랫폼이 없다",
            "## 위험", "\n".join([row(["위험", "정도", "대응"]), "|---|---|---|", *(row([r["risk"], r["level"], r["mitigation"]]) for r in d["risks"])]) if d["risks"] else "없음",
            "## 확인이 필요한 것", "\n".join(f"- {q['system'] or '전체'}: {q['about']} ({q['why']})" for q in d["questions"]) or "없음", "## 기획 변경 요청", "\n".join(f"- `{c['target']}`: {c['request']} ({c['reason']})" for c in d["change_requests"]) or "없음"]
    return "\n\n".join(out) + "\n"
