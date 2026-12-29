"""Unity or Unreal for a finished design. Fixed rules read the specification, so equal input gives an equal answer, and every point has a reason a person can check.

Who decides: the person (--engine) > the design (target_engine) > the rules. A close call is never settled quietly: it asks."""
from __future__ import annotations

import re
from typing import Any, Literal

from ..util import StudioError, config

Engine = Literal["auto", "unity", "unreal"]
NAMES = {"unity": "Unity", "unreal": "Unreal"}

NOT = r"^(?:\s*(?:스타일|화풍|느낌|그래픽))?\S{0,3}?\s*(?:지\s*않|않|아닌|아니|보다는|대신|제외|없)"
REALISTIC = re.compile(r"실사|사실적|사실주의|극사실|포토리얼|시네마틱|영화\s*같|AAA|트리플\s*에이|photo-?\s?real|(?<!un)realis(?:tic|m)|cinematic|next-?gen|lumen|nanite", re.I)
STYLIZED = re.compile(r"로우\s*폴리|저폴리|카툰|스타일라이즈|styli[sz]ed|셀\s*셰이딩|미니멀|네온|손그림|복셀|단순한 도형|low-?\s?poly|cartoon|cel-?\s?shad|minimal|neon|hand-?drawn|voxel|flat", re.I)
# Looks that World Studio draws on generated 3D maps, in Unity only.
MAP_LOOK = re.compile(r"카툰|셀\s*셰이딩|스타일라이즈|cartoon|cel-?\s?shad|styli[sz]ed", re.I)
PIXEL = re.compile(r"픽셀|도트|pixel|8-?bit|16-?bit", re.I)
LIGHT_GENRE = re.compile(r"incremental|idle|clicker|puzzle|casual|hyper|card|match|visual[ _-]?novel|방치|퍼즐|캐주얼|클리커|카드", re.I)
HEAVY_GENRE = re.compile(r"souls|action[ _-]?rpg|arpg|shooter|fps|tps|horror|survival|open[ _-]?world|third[ _-]?person|first[ _-]?person|소울|슈터|호러|공포|생존|오픈\s*월드", re.I)
WEB = re.compile(r"web|html|browser|웹|브라우저", re.I)
MOBILE = re.compile(r"android|ios|iphone|ipad|mobile|모바일", re.I)
MODEL_3D = {"dungeon", "boss_arena", "combat_arena"}
SMALL_TEAM_WEEKS = 12


def wanted(rx: re.Pattern[str], text: str) -> str | None:
    """The first match that the text does not reject ("실사가 아닌", "not realistic")."""
    for m in rx.finditer(text):
        after, before = text[m.end():m.end() + 12], text[max(0, m.start() - 12):m.start()]
        if re.search(NOT, after) or re.search(r"\b(?:not|non|no|avoid|without|instead of)[\s-]+(?:\w+\s+)?$", before, re.I):
            continue
        return m.group(0)
    return None


def named(value: str | None) -> str | None:
    """The engine that the design names. Both or none is no decision."""
    v = (value or "").lower()
    hit = [e for e, rx in (("unity", r"unity|유니티"), ("unreal", r"unreal|언리얼|\bue\s?[45]")) if re.search(rx, v)]
    return hit[0] if len(hit) == 1 else None


def availability() -> dict[str, dict[str, Any]]:
    from ..engines import unity, unreal
    v = config().get("unity", {}).get("version")
    return {"unity": {"ok": v in unity.editors(), "reason": "" if v in unity.editors() else f"Unity {v}가 설치되어 있지 않다"}, "unreal": unreal.ready()}


def recommend(s: dict[str, Any]) -> dict[str, Any]:
    """Scores from the design only. What is installed here is reported next to it and does not change the scores."""
    rows: list[dict[str, Any]] = []
    blockers: dict[str, list[str]] = {"unity": [], "unreal": []}

    def add(engine: str, points: int, why: str, source: str) -> None:
        rows.append({"engine": engine, "points": points, "reason": why, "source": source})
    prod, genre = s.get("production") or {}, " ".join(s.get("genre") or [])
    levels, assets, platforms = prod.get("levels") or [], prod.get("assets") or [], s.get("target_platforms") or []
    art = " / ".join(str(x) for x in (prod.get("art_style"), prod.get("art_rationale"), (s.get("vision") or {}).get("pitch"), *((s.get("constraints") or {}).get("must_have") or [])) if x)

    web, mobile = [p for p in platforms if WEB.search(p)], [p for p in platforms if MOBILE.search(p)]
    if web:
        blockers["unreal"].append(f"{', '.join(web)}: Unreal 5는 웹 빌드를 지원하지 않는다")
        add("unity", 5, "웹에서 실행해야 한다", "target_platforms")
    if mobile:
        add("unity", 3, f"모바일({', '.join(mobile)})은 용량과 발열 여유가 큰 Unity가 유리하다", "target_platforms")

    flat = sum(x.get("dimension") == "2D" for x in levels) + sum(x.get("pipeline") == "2D" for x in assets)
    deep = sum(x.get("dimension") == "3D" for x in levels) + sum(x.get("pipeline") == "3D" for x in assets)
    pixel = any(x.get("pixel_size") for x in assets) or bool(wanted(PIXEL, art))
    if pixel or flat > deep:
        add("unity", 5, "픽셀아트 게임이다" if pixel else f"2D 레벨과 에셋이 더 많다({flat}개, 3D {deep}개)", "production")
    is_3d = not pixel and (deep > flat or bool(re.search(r"\b3d\b", f"{genre} {art}", re.I)))

    if hit := wanted(LIGHT_GENRE, genre):
        add("unity", 3, f"가벼운 장르다({hit})", "genre")
    elif is_3d and (hit := wanted(HEAVY_GENRE, genre)):
        add("unreal", 2, f"3D 액션 계열 장르다({hit})", "genre")
    if (s.get("simulations") or {}).get("growth"):
        add("unity", 2, "성장 수치를 그대로 읽는 키트가 Unity에 있다", "simulations.growth")

    if hit := wanted(REALISTIC, art):
        if not pixel:
            add("unreal", 5, f"사실적인 고품질 화면을 원한다({hit}). Lumen과 Nanite를 바로 쓴다", "production.art_style")
    if hit := wanted(STYLIZED, art):
        add("unity", 2, f"단순화한 화풍이다({hit})", "production.art_style")
    if is_3d and (hit := wanted(MAP_LOOK, art)):
        add("unity", 3, f"이 모습의 3D 맵은 Unity로만 나온다({hit})", "production.art_style")
    if is_3d:
        cams = {x.get("camera") for x in levels if x.get("dimension") == "3D"}
        if near := cams & {"third_person", "first_person"}:
            add("unreal", 3, f"가까운 3D 시점이라 재질과 조명이 크게 보인다({', '.join(sorted(near))})", "production.levels")
        types = {x.get("map_type") for x in levels if x.get("dimension") == "3D"}
        if hits := types & MODEL_3D:
            add("unreal", 1, f"Unreal로 가져올 수 있는 3D 맵이다({', '.join(sorted(hits))})", "production.levels")
        if hits := types & {"voxel_world", "cube_world", "natural_terrain"}:
            add("unity", 2, f"이 맵 형식은 Unity로만 가져올 수 있다({', '.join(sorted(hits))})", "production.levels")

    team, weeks = s.get("team_size") or 1, s.get("development_weeks")
    if weeks and team * weeks <= SMALL_TEAM_WEEKS:
        add("unity", 2, f"작은 규모다({team}명 × {weeks:g}주). 에이전트 구현을 쓸 수 있는 Unity가 빠르다", "development_weeks")
    elif team >= 5:
        add("unreal", 1, f"고품질 콘텐츠를 만들 인원이 있다({team}명)", "team_size")

    scores = {e: sum(r["points"] for r in rows if r["engine"] == e) for e in NAMES}
    best = "unreal" if scores["unreal"] > scores["unity"] else "unity"
    margin = abs(scores["unity"] - scores["unreal"])
    if blockers[best]:
        best = "unity" if best == "unreal" else "unreal"
        confidence = "high"
    else:
        confidence = "high" if margin >= 4 else "medium" if margin >= 2 else "low"
    return {"engine": best, "confidence": confidence, "scores": scores, "reasons": sorted(rows, key=lambda r: -r["points"]), "blockers": blockers, "trade_offs": TRADE_OFFS[best]}


TRADE_OFFS = {
    "unity": ["고품질 조명과 고밀도 모델은 직접 최적화해야 한다"],
    "unreal": ["에이전트의 기능 구현은 아직 Unity만 된다. Unreal은 키트, 맵, 시험, 빌드까지다", "UI와 소리 통합은 Unity만 된다", "웹 빌드가 없고 빌드 용량과 시간이 크다"],
}


def decide(s: dict[str, Any], engine: str = "auto", strict: bool = False) -> dict[str, Any]:
    """The engine to use, who chose it, and what speaks against it. `strict`: a close call raises instead of leaning on a guess."""
    r = recommend(s)
    if engine != "auto":
        chosen, by = engine, "user"
    elif e := named(s.get("target_engine")):
        chosen, by = e, "design"
    else:
        chosen, by = r["engine"], "rules"
    here = availability()
    out = {"engine": chosen, "decided_by": by, "needs_decision": by == "rules" and r["confidence"] == "low", "recommendation": r, "available": here, "warnings": [], "trade_offs": TRADE_OFFS[chosen]}
    if chosen != r["engine"] and r["confidence"] != "low":
        out["warnings"].append(f"{'사용자' if by == 'user' else '기획'}가 {NAMES[chosen]}를 정했지만 규칙은 {NAMES[r['engine']]}를 권한다({r['scores'][r['engine']]}점 대 {r['scores'][chosen]}점)")
    out["warnings"] += r["blockers"][chosen]
    if not here[chosen]["ok"]:
        out["warnings"].append(here[chosen]["reason"])
    if strict and out["needs_decision"]:
        raise StudioError("ENGINE_DECISION_NEEDED", f"Unity {r['scores']['unity']}점, Unreal {r['scores']['unreal']}점으로 차이가 작다. --engine unity 또는 --engine unreal로 정한다", recommendation=r)
    return out
