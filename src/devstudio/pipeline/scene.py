"""One sentence -> a scene: an artist writes layout and theme, the studio builds it and takes pictures, a critic scores them, the artist improves.

The studio decides, not the agents: names and limits are checked before a build, the score is computed here, the best version is kept, and rounds and money are limited.
What makes scenes good travels as craft (guide, parts, advice, measured pictures), never as a finished place: every brief gets a place of its own."""
from __future__ import annotations

import importlib.util
import json
import re
import subprocess
import sys
from pathlib import Path
from typing import Any, Literal

from pydantic import BaseModel, Field

from .. import projects
from ..adapters import studios
from ..agents.runtime import Team
from ..engines import unreal
from ..store import Store
from ..util import OUTPUT, StudioError, digest, read_json, write_json
from . import look

POINTS = ("brief", "composition", "light", "materials", "detail", "life", "flaws", "impact")
DRAFT, FINAL = 2, 1
BROKEN = {"LEVEL_UNSUITABLE", "BLENDER_FAILED", "BLENDER_TIMEOUT", "LEVEL_IMPORT_FAILED"}          # what another layout can repair


class Plan(BaseModel):
    """Decided before the parts are placed; the critic never sees it."""
    subject: str = Field(description="the one thing the main view is about, and why the eye goes there")
    light: str = Field(description="what is dark, what is bright, which light is the warm one, and why this weather and hour")
    depth: str = Field(description="what stands near, in the middle and far away in the main view")
    middle_scale: str = Field(description="what fills the sizes between the large walls or rocks and the small stones, 0.5 to 3 m")
    story: str = Field(description="what happened here, and which things show it")
    kept_advice: list[str] = Field(default=[], description="advice of the studio that was not followed, each with the reason")


class SceneFiles(BaseModel):
    plan: Plan
    layout: dict[str, Any]
    theme: dict[str, Any]
    idea: str = Field(description="the picture in two sentences")
    unmet: list[str] = Field(default=[], description="shapes the brief asks for and no part can make: each with size, place and weight in the picture, so that a generator can be written")


class Problem(BaseModel):
    view: str
    severity: Literal["blocker", "major", "minor"]
    what: str
    fix: str


class Critique(BaseModel):
    brief: float = Field(ge=0, le=10)
    composition: float = Field(ge=0, le=10)
    light: float = Field(ge=0, le=10)
    materials: float = Field(ge=0, le=10)
    detail: float = Field(ge=0, le=10)
    life: float = Field(ge=0, le=10)
    flaws: float = Field(ge=0, le=10)
    impact: float = Field(ge=0, le=10)
    good: list[str] = []
    problems: list[Problem] = []


def score(c: Critique) -> float:
    """The mean, but never more than two above the weakest point, nor above 6 with a blocker: a scene is not saved by its light when it has holes."""
    v = [getattr(c, k) for k in POINTS]
    return round(min(sum(v) / len(v), min(v) + 2, 6 if any(p.severity == "blocker" for p in c.problems) else 10), 1)


def _checker() -> Any:
    f = studios.root_of("world") / "Adapters" / "Assets" / "scene_check.py"
    if not f.exists():
        raise StudioError("STUDIO_MISSING", "World Studio에 배치 검사 도구가 없다", "unavailable")
    spec = importlib.util.spec_from_file_location("world_scene_check", f)
    m = importlib.util.module_from_spec(spec)                # type: ignore[arg-type]
    spec.loader.exec_module(m)                               # type: ignore[union-attr]
    return m


def catalogue() -> dict[str, dict[str, str]]:
    q = subprocess.run([sys.executable, "-X", "utf8", str(studios.root_of("world") / "Adapters" / "Assets" / "scans.py"), "--catalogue"], stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=300)
    if q.returncode:
        raise StudioError("SCANS_FAILED", "쓸 수 있는 스캔 목록을 받지 못했다. 인터넷 연결을 확인한다", "tool_failure", tail=q.stderr[-500:])
    return json.loads(q.stdout)


def _advice(checker: Any, x: SceneFiles) -> list[str]:
    """What World Studio expects to look weak in a sound layout. A studio that is older has no advice."""
    try:
        return checker.advice(x.layout, x.theme) if hasattr(checker, "advice") else []
    except (AttributeError, KeyError, TypeError, ValueError, IndexError, ZeroDivisionError):
        return []


def _copied(layout: dict[str, Any], example: dict[str, Any]) -> bool:
    """Whether a third of what stands in a layout stands in the example at the same place."""
    fixed = lambda d: {json.dumps(p, sort_keys=True) for p in d.get("parts", []) if p.get("part") not in ("air", "mist", "grass", "pebbles")}
    mine = fixed(layout)
    return len(mine & fixed(example)) > len(mine) / 3


def _refuse(checker: Any, names: dict[str, dict[str, str]], example: dict[str, Any], advise: bool = False) -> Any:
    """Mistakes are always refused. Advice is given once, before the first slow build; what comes back then is built."""
    waiting = [advise]

    def check(x: SceneFiles) -> list[str]:
        try:
            bad = checker.problems(x.layout, x.theme)
            if x.theme.get("name") != x.layout.get("theme"):
                bad.append("layout.theme must be the name of the theme")
            if not re.fullmatch(r"[A-Za-z0-9_]{1,40}", str(x.theme.get("name", ""))):
                bad.append("theme.name may only have letters, digits and _")
            bad += [f"no scan '{m}' in the catalogue (materials)" for m in x.theme.get("materials", {}).values() if m not in names["textures"] and m not in names["atlases"]]
            bad += [f"no scan '{m}' in the catalogue (models)" for g in x.theme.get("models", {}).values() for m in g if m not in names["models"]]
            if not 3 <= len(x.layout.get("views", {})) <= 8:
                bad.append("give 3 to 8 views")
            if _copied(x.layout, example):
                bad.append("these are the parts of the format example. It is no place: design one for the brief")
        except (AttributeError, KeyError, TypeError, ValueError, IndexError) as e:
            return [f"a value has the wrong form: {type(e).__name__} {e}"]
        if not bad and waiting[0]:
            waiting[0] = False
            bad = [f"(advice, not a mistake: change it, or keep it and give the reason in plan.kept_advice) {a}" for a in _advice(checker, x)]
        return bad
    return check


def _write(p: Path, x: SceneFiles) -> Path:
    write_json(p / "Specs" / "Themes" / f"{x.theme['name']}.json", x.theme)
    f = p / "Specs" / "Scenes" / f"{x.layout['name']}.json"
    write_json(f, x.layout)
    return f


def make_scene(store: Store, job_id: str, project: str, brief: str, team: Team, rounds: int = 3, target: float = 8.0, build: bool = True) -> dict[str, Any]:
    if not brief.strip():
        raise StudioError("BAD_INPUT", "brief에 어떤 장소인지 한 문장을 준다")
    if not 1 <= rounds <= 10:
        raise StudioError("BAD_INPUT", "rounds는 1에서 10까지다")
    checker = _checker()                                     # everything that can be missing is looked for before an agent is paid
    studios.blender()
    unreal.editor()
    names = catalogue()
    if not (projects.PROJECTS / project / projects.META).exists():
        store.update_job(job_id, progress="project")
        unreal.create(project, title=project)
        unreal.setup_project(projects.path_of(project))
    p = projects.writable(projects.path_of(project))
    projects.need_engine(p, "unreal")
    world, out = studios.root_of("world"), OUTPUT / project / "scene" / job_id
    guide = (world / "Docs" / "Guides" / "SCENES.md").read_text(encoding="utf-8")
    home = world / "Templates" / "SceneFormat"
    example = (home / "Scenes" / "every_part.json").read_text(encoding="utf-8")
    base = (f"<brief>\n{brief}\n</brief>\n<guide>\n{guide}\n</guide>\n<format_example_layout>\n{example}\n</format_example_layout>\n<format_example_theme>\n{(home / 'Themes' / 'every_part.json').read_text(encoding='utf-8')}\n</format_example_theme>\n"
            f"<catalogue>\n{json.dumps(names, ensure_ascii=False, separators=(',', ':'))}\n</catalogue>\n")
    history, best = [], None
    task, stopped = base + "\nWrite the layout and the theme for the brief. First the plan, then the parts. The format example shows how each part is written and is no place at all. The quality comes from the guide: its rules, light table and camera values.", "rounds"

    def produce(x: SceneFiles, name: str, detail: int) -> dict[str, Any]:
        """Build and photograph. A resumed job uses the pictures that are still there."""
        dg = digest([x.layout, x.theme, detail])
        if (hit := store.step(job_id, name, dg)) and all(Path(f).exists() for f in hit["pictures"].values()):
            return hit
        store.update_job(job_id, progress=f"{name}: build")
        made = studios.integrate_level(p, str(_write(p, x)), quality="scan", detail=detail)
        store.update_job(job_id, progress=f"{name}: pictures")
        r = unreal.pictures(p, made["level"], read_json(OUTPUT / p.name / "level" / x.layout["name"] / "scene.json")["views"], out / name.replace(" ", "_"))
        hit = {"level": made["level"], "scene": made["scene"], "warnings": made["warnings"], "credits": made["credits"], **r}
        store.save_step(job_id, name, dg, hit)
        return hit

    for n in range(1, rounds + 1):
        try:
            store.update_job(job_id, progress=f"round {n}: artist")
            x = team.call("scene-artist", task, SceneFiles, key=f"scene:{n}", check=_refuse(checker, names, json.loads(example), advise=n == 1), attempts=4 if n == 1 else 3)
        except StudioError as e:
            if best is None or e.category != "budget" and e.code != "AGENT_BAD_OUTPUT":
                raise
            stopped = e.code
            break
        files = f"<your_files>\n{json.dumps({'layout': x.layout, 'theme': x.theme}, ensure_ascii=False)}\n</your_files>\n"
        try:
            made = produce(x, f"round {n}", DRAFT)
        except StudioError as e:
            if e.code not in BROKEN:
                raise
            history.append({"round": n, "score": None, "error": e.message})
            why = json.dumps({"error": e.message, "tail": str(e.details.get("tail", ""))[-600:]}, ensure_ascii=False)
            task = f"{base}{files}<build_error>\n{why}\n</build_error>\n\nThe build of your files failed. Return both files with the cause repaired."
            continue
        try:
            store.update_job(job_id, progress=f"round {n}: critic")
            measured = look.judge(made["pictures"], next(iter(x.layout["views"])))
            facts = json.dumps({"pictures_in_this_order": list(made["pictures"]), "frames_per_second": made["fps"], "errors": made["errors"], "measured": measured}, ensure_ascii=False)
            c = team.call("art-critic", f"<brief>\n{brief}\n</brief>\n<facts>\n{facts}\n</facts>\n\nScore the pictures.", Critique, key=f"critic:{n}", images=[Path(f) for f in made["pictures"].values()])
        except StudioError as e:
            if e.category != "budget":
                raise
            stopped = e.code
            best = best or {"score": None, "round": n, "files": x, "critique": None, "made": made, "notes": []}
            break
        s = score(c)
        history.append({"round": n, "score": s, "points": {k: getattr(c, k) for k in POINTS}, "problems": [f"{q.severity} {q.view}: {q.what}" for q in c.problems], "measured": measured["notes"], "fps": made["fps"], "pictures": made["pictures"]})
        better = best is None or s > best["score"]
        lost = "" if better else f"<worse_attempt score=\"{s}\">\n{c.model_dump_json()}\n</worse_attempt>\n"
        if better:
            best = {"score": s, "round": n, "files": x, "critique": c, "made": made, "notes": [*measured["notes"], *_advice(checker, x)]}
        if s >= target:
            stopped = "target"
            break
        b = best["files"]
        task = (f"{base}<your_files score=\"{best['score']}\">\n{json.dumps({'layout': b.layout, 'theme': b.theme}, ensure_ascii=False)}\n</your_files>\n<critique>\n{best['critique'].model_dump_json()}\n</critique>\n<studio_notes>\n{json.dumps(best['notes'], ensure_ascii=False)}\n</studio_notes>\n{lost}\n"
                "An art director judged pictures of your scene. Improve these files: the most harmful problems first, keep what is good. The studio notes were measured in the pictures or found in the files." + ("" if better else " Your last attempt made the scene worse than these files; do not repeat what it did."))
    if best is None:
        raise StudioError("SCENE_FAILED", f"{rounds}번 모두 배경을 만들지 못했다", "tool_failure", history=history)
    x = best["files"]
    final = produce(x, "final", FINAL)                         # the best version, at full detail; the level may hold a later and worse one
    result = {"project": project, "brief": brief, "idea": x.idea, "plan": x.plan.model_dump(), "level": final["level"], "score": best["score"], "target": target, "reached": best["score"] is not None and best["score"] >= target, "best_round": best["round"], "stopped_by": stopped, "history": history,
              "open_problems": [q.model_dump() for q in best["critique"].problems] if best["critique"] else [], "studio_notes": best["notes"], "unmet": x.unmet, "layout": str(p / "Specs" / "Scenes" / f"{x.layout['name']}.json"), "pictures": final["pictures"], "fps": final["fps"], "errors": final["errors"], "credits": final["credits"],
              "agent_usage": {"calls": team.budget.calls, "usd_list_price": round(team.budget.usd, 3)}, "warnings": [*final["warnings"], "점수는 AI의 판단이며 고른 초안의 화면을 채점한 값이다. 완성 화면은 사람이 직접 본다"]}
    if x.unmet:
        result["warnings"].append("부품이 없어 만들지 못한 모양이 있다(unmet). 중요하면 World Studio에 생성 코드를 더하고 다시 만든다: Docs/Guides/SCENES.md")
    if build:
        from .prototype import build_and_play
        store.update_job(job_id, progress="build")
        result["build"] = build_and_play(p, "windows", store)
    result["ok"] = not final["errors"] and (not build or bool(result["build"]["play"]["ok"]))
    write_json(out / "result.json", result)
    store.record(project, "scene", result["ok"], {k: result[k] for k in ("brief", "score", "best_round", "level", "unmet")})
    return result
