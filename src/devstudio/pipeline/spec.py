"""Reads a Design Studio game specification and works out what it needs from us. It never fills gaps in the game rules: open points become questions or change requests."""
from __future__ import annotations

import re
from pathlib import Path
from typing import Any

import jsonschema
from pydantic import BaseModel, ConfigDict, Field

from .. import framework, projects
from ..util import ROOT, StudioError, config, read_json


class Acceptance(BaseModel):
    model_config = ConfigDict(extra="ignore")
    id: str
    given: str = ""
    when: str = ""
    then: str


class FeatureSpec(BaseModel):
    """One piece of work: from a file of the user, or cut out of a game specification."""
    model_config = ConfigDict(extra="ignore")
    id: str = Field(pattern=r"^[a-z0-9][a-z0-9_-]{0,63}$")
    title: str
    kind: str = "other"
    description: str = ""
    rules: list[str] = Field(min_length=1)
    edge_cases: list[str] = []
    data: list[str] = []
    ui: list[str] = []
    acceptance: list[Acceptance] = Field(min_length=1)
    priority: str = "must"


def feature_file(path: Path) -> FeatureSpec:
    from pydantic import ValidationError
    try:
        return FeatureSpec.model_validate(read_json(path))
    except ValidationError as e:
        raise StudioError("BAD_FEATURE_SPEC", "; ".join(f"{'.'.join(map(str, x['loc']))}: {x['msg']}" for x in e.errors()[:10])) from None


# Which specialist and which framework modules answer for a kind of system in the design.
KIND_MODULES = {
    "player": ["gameplay"], "movement": ["gameplay"], "combat": ["combat"], "skill": ["combat"], "equipment": ["inventory"], "inventory": ["inventory"], "modular_parts": ["inventory"], "enemy": ["ai", "combat"], "boss": ["combat"],
    "progression": ["progression"], "economy": ["progression"], "upgrade": ["progression"], "crafting": ["inventory"], "loot": ["inventory"], "prestige": ["progression"], "offline_reward": ["progression"], "save_data": ["persistence"], "quest": ["goals"], "achievement": ["goals"],
}
KIND_ROLE = {
    "player": "gameplay-programmer", "movement": "gameplay-programmer", "tutorial": "gameplay-programmer", "world": "gameplay-programmer", "combat": "combat-programmer", "skill": "combat-programmer", "boss": "combat-programmer",
    "enemy": "ai-programmer", "other": "gameplay-programmer",
}                                                                              # everything else is a game system
NO_MODULE = {"tutorial": "튜토리얼", "world": "월드 규칙", "content_unlock": "콘텐츠 해금", "other": "분류되지 않은 시스템"}
VAGUE = re.compile(r"적절|적당|재미있|다양한|자연스|충분|빠르게|느리게|많이|조금|약간|TBD|미정|추후|\b(some|appropriate|various|fun|nice|etc)\b", re.I)


def role_for(kind: str) -> str:
    return KIND_ROLE.get(kind, "systems-programmer")


def load(path: Path) -> dict[str, Any]:
    """A game_spec.json, or a folder that contains one."""
    if path.is_dir():
        found = [p for n in ("game_spec.json", "Data/game_spec.json") if (p := path / n).exists()] or sorted(path.rglob("game_spec.json"))
        if not found:
            raise StudioError("SPEC_NOT_FOUND", f"{path}에 game_spec.json이 없다", "not_found")
        path = found[0]
    s = read_json(path)
    if not isinstance(s, dict):
        raise StudioError("BAD_SPEC", "기획 명세는 JSON 객체여야 한다")
    if errors := validate(s)["errors"]:
        raise StudioError("BAD_SPEC", f"기획 명세가 Design Studio 규격과 다르다: {errors[0]}", errors=errors)
    return s


def design_schema() -> dict[str, Any] | None:
    f = (ROOT / config().get("studios", {}).get("design", "") / "Schemas" / "game_design.schema.json")
    return read_json(f) if f.exists() else None


def validate(s: dict[str, Any]) -> dict[str, Any]:
    """Against the schema that Design Studio itself publishes. Without it only the parts we read are checked, and the result says so."""
    schema, basis = design_schema(), "design-studio schema"
    if schema is None:
        basis = "minimal check (Design Studio schema not found)"
        schema = {"type": "object", "required": ["schema_version", "project_id", "title", "genre", "systems", "plan"], "properties": {"systems": {"type": "array", "minItems": 1, "items": {"type": "object", "required": ["id", "name", "kind", "rules", "acceptance"]}}}}
    errors = [f"{'/'.join(map(str, e.absolute_path)) or '(root)'}: {e.message[:300]}" for e in sorted(jsonschema.Draft202012Validator(schema).iter_errors(s), key=lambda e: list(map(str, e.absolute_path)))]
    if str(s.get("schema_version", "")).split(".")[0] != "1":
        errors.insert(0, f"schema_version {s.get('schema_version')}: 이 Studio는 1.x를 읽는다")
    return {"ok": not errors, "errors": errors[:30], "basis": basis}


def choose_kit(s: dict[str, Any]) -> dict[str, Any]:
    """The kit that covers most of the design. The score is explained, and a weak match says so."""
    kinds = {x["kind"] for x in s["systems"]}
    genre = " ".join(s.get("genre", [])).lower().replace("-", "_").replace(" ", "_")
    dims = {l.get("dimension") for l in s.get("production", {}).get("levels", [])}
    rows = []
    for k in projects.kits().values():
        why, score = [], 0.0
        if hit := [g for g in k["genre"] if g in genre]:
            score += 5 + len(hit)
            why.append(f"장르 일치: {', '.join(hit)}")
        have = set(framework.closure(k["modules"]))
        need = {m for x in kinds for m in KIND_MODULES.get(x, [])}
        if need:
            score += 4 * len(need & have) / len(need)
            why.append(f"필요한 모듈 {len(need)}개 중 {len(need & have)}개 포함")
        if s.get("simulations", {}).get("growth") and "simulations.growth" in k.get("accepts", {}):
            score += 3
            why.append("성장 수치를 그대로 읽는다")
        if dims and k["dimension"] in dims:
            score += 1
            why.append(f"{k['dimension']} 레벨")
        rows.append({"kit_id": k["kit_id"], "score": round(score, 2), "reasons": why})
    rows.sort(key=lambda r: -r["score"])
    best = rows[0]
    return {"kit_id": best["kit_id"], "confidence": "high" if best["score"] >= 8 else "medium" if best["score"] >= 5 else "low", "reasons": best["reasons"], "alternatives": rows[1:]}


def analyze(s: dict[str, Any]) -> dict[str, Any]:
    """Requirements, module coverage, open questions and feasibility. No agent is used, so equal input gives equal output."""
    from ..engines import unity
    mods, rows, questions, changes, risks = framework.modules(), [], [], [], []
    for y in s["systems"]:
        need = [m for m in KIND_MODULES.get(y["kind"], []) if m in mods]
        vague = [r for r in y["rules"] if VAGUE.search(r) and not re.search(r"\d", r)]
        rows.append({"system_id": y["id"], "name": y["name"], "kind": y["kind"], "modules": need, "role": role_for(y["kind"]), "rules": len(y["rules"]), "acceptance": len(y["acceptance"]), "vague_rules": vague,
                     "coverage": "framework" if need else "new_code", "note": "" if need else f"{NO_MODULE.get(y['kind'], y['kind'])}: 공용 모듈이 없어 새로 만든다"})
        questions += [{"system": y["id"], "about": r, "why": "수치나 조건이 없어 구현이 여러 가지로 갈린다"} for r in vague]
    installed = {p for e in unity.editors().values() for p in e["platforms"]}
    names = {"windows": r"win|pc|steam|desktop", "webgl": r"web|html|browser", "android": r"android|mobile|모바일", "ios": r"ios|iphone|ipad|mobile|모바일"}
    platforms = []
    for t in s.get("target_platforms", []):
        for p, rx in names.items():
            if re.search(rx, t, re.I):
                ok = p in installed and p != "ios"
                row = {"platform": p, "requested_as": t, "buildable_here": ok, "reason": "" if ok else "macOS와 Xcode, 서명이 필요하다" if p == "ios" else "Unity 빌드 모듈이 없다"}
                if row not in platforms:
                    platforms.append(row)
    engine = (s.get("target_engine") or "unity").lower()
    if "unity" not in engine:
        risks.append({"risk": f"기획은 {s['target_engine']}을 지정했다", "level": "high", "mitigation": "자동 구현은 Unity만 지원한다. Unity로 만들지 여부를 사용자가 정한다"})
        questions.append({"system": None, "about": f"target_engine={s['target_engine']}", "why": "이 Studio의 자동 구현은 Unity 기준이다"})
    if s.get("constraints", {}).get("multiplayer"):
        risks.append({"risk": "멀티플레이 요구", "level": "high", "mitigation": "네트워크 모듈이 없다. 1인용으로 먼저 검증한다"})
    if "growth" not in s.get("simulations", {}) and any(y["kind"] in ("progression", "economy", "upgrade") for y in s["systems"]):
        changes.append({"target": "simulations.growth", "request": "성장 시스템이 있지만 수치 원본이 없다. Design Studio에서 growth 시뮬레이션 입력을 만들어 달라", "reason": "수치를 개발 쪽에서 정하면 밸런스 원본이 둘이 된다"})
    ids = {y["id"] for y in s["systems"]}
    for y in s["systems"]:
        for d in y.get("depends_on", []):
            if d not in ids:
                changes.append({"target": f"systems.{y['id']}.depends_on", "request": f"'{d}' 시스템이 명세에 없다", "reason": "의존 순서를 정할 수 없다"})
    code = [f for f in s["plan"]["features"] if f["work"] in ("code", "ui", "level", "animation")]
    hours = {k: round(sum(f[f"hours_{k}"] for f in code), 1) for k in ("low", "likely", "high")}
    if len(rows) > 10:
        risks.append({"risk": f"시스템이 {len(rows)}개다", "level": "medium", "mitigation": "prototype 단계 기능부터 만든다"})
    return {"project_id": s["project_id"], "title": s["title"], "genre": s["genre"], "schema": validate(s), "systems": rows, "modules": framework.closure(sorted({m for r in rows for m in r["modules"]})), "kit": choose_kit(s),
            "platforms": platforms, "assets": [{k: a.get(k) for k in ("id", "name", "kind", "pipeline", "priority", "phase")} for a in s.get("production", {}).get("assets", [])],
            "levels": [{k: l.get(k) for k in ("id", "name", "map_type", "dimension", "camera")} for l in s.get("production", {}).get("levels", [])], "screens": [x["id"] for x in s.get("production", {}).get("screens", [])],
            "sounds": len(s.get("production", {}).get("sounds", [])), "estimated_code_hours_by_design": hours, "complexity": "high" if len(rows) > 9 or any(r["level"] == "high" for r in risks) else "medium" if len(rows) > 4 else "low",
            "feasible": not any(r["level"] == "high" for r in risks), "questions": questions, "change_requests": changes, "risks": risks}


def feature_of(s: dict[str, Any], system_id: str) -> FeatureSpec:
    y = next((y for y in s["systems"] if y["id"] == system_id), None)
    if y is None:
        raise StudioError("SYSTEM_NOT_FOUND", f"명세에 '{system_id}' 시스템이 없다", "not_found", known=[y["id"] for y in s["systems"]])
    data = [*y.get("data", []), *(f"{b['name']} = {b.get('value')} ({b.get('path') or 'no path'}) {b.get('note', '')}".strip() for b in y.get("balance", []))]
    return FeatureSpec(id=y["id"], title=y["name"], kind=y["kind"], description=y["purpose"], rules=y["rules"], edge_cases=y.get("edge_cases", []), data=data, ui=y.get("ui", []), acceptance=y["acceptance"])
