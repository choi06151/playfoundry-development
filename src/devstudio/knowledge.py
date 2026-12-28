"""Development knowledge: small entries with their evidence. `verified_by_run` needs a run of this studio as proof; agents can only add candidates."""
from __future__ import annotations

import re
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, Field, model_validator

from .util import KNOWLEDGE, StudioError, now, read_json, write_json

Status = Literal["verified_by_run", "official_docs", "community", "candidate"]


class Entry(BaseModel):
    model_config = ConfigDict(extra="forbid")
    knowledge_id: str = Field(pattern=r"^[a-z0-9][a-z0-9-]{2,63}$")
    title: str
    category: Literal["engine", "architecture", "pattern", "troubleshooting", "performance", "build", "testing", "tooling", "verified_code", "computer_science"]
    engine: str = "unity"
    engine_version: str = ""
    package_version: str = ""
    topics: list[str] = Field(default_factory=list, description="agents ask for these")
    description: str
    applicable_conditions: str = ""
    implementation_example: str = ""
    advantages: list[str] = Field(default_factory=list)
    disadvantages: list[str] = Field(default_factory=list)
    known_failure_cases: list[str] = Field(default_factory=list)
    source: str
    verification_status: Status
    test_results: str = ""
    related_skills: list[str] = Field(default_factory=list)
    related_modules: list[str] = Field(default_factory=list)
    added: str = ""

    @model_validator(mode="after")
    def _proof(self) -> "Entry":
        if self.verification_status == "verified_by_run" and not self.test_results:
            raise ValueError("verified_by_run에는 실행 결과(test_results)가 필요하다")
        if self.verification_status == "official_docs" and not self.source.startswith("https://"):
            raise ValueError("official_docs에는 문서 주소가 필요하다")
        return self


FOLDER = KNOWLEDGE / "entries"


def all_entries() -> list[dict[str, Any]]:
    return [x for f in sorted(FOLDER.glob("*.json")) for x in read_json(f)]


def get(kid: str) -> dict[str, Any]:
    for e in all_entries():
        if e["knowledge_id"] == kid:
            return e
    raise StudioError("KNOWLEDGE_NOT_FOUND", f"'{kid}' 지식이 없다", "not_found")


def search(query: str, category: str | None = None, engine: str | None = None, limit: int = 10) -> list[dict[str, Any]]:
    words = [w for w in re.split(r"[\s,/_-]+", query.lower()) if len(w) > 1]
    hits = []
    for e in all_entries():
        if (category and e["category"] != category) or (engine and e["engine"] not in (engine, "any")):
            continue
        fields = ((" ".join([e["knowledge_id"], e["title"]]), 4), (" ".join(e["topics"]), 3), (e["description"], 2), (" ".join([e["applicable_conditions"], *e["known_failure_cases"], e["implementation_example"]]), 1))
        found = [max((w_ for t, w_ in fields if w in t.lower()), default=0) for w in words]
        if any(found):
            hits.append((sum(found) * (sum(map(bool, found)) / len(words)), e))
    return [{**e, "score": round(s, 2)} for s, e in sorted(hits, key=lambda h: (-h[0], h[1]["knowledge_id"]))[:limit]]


def brief(topics: tuple[str, ...] | list[str], limit: int = 12) -> str:
    """What an agent of this role should know. Candidates are left out: unproven advice must not spread through agents."""
    rows = [e for e in all_entries() if set(topics) & set(e["topics"]) and e["verification_status"] in ("verified_by_run", "official_docs")]
    return "\n".join(f"- {e['title']}: {e['description']}" for e in rows[:limit])


def add(entry: dict[str, Any], by_agent: bool = False) -> dict[str, Any]:
    from pydantic import ValidationError
    try:
        e = Entry.model_validate({**entry, "added": now()})
    except ValidationError as x:
        raise StudioError("BAD_KNOWLEDGE", "; ".join(f"{'.'.join(map(str, y['loc']))}: {y['msg']}" for y in x.errors()[:5])) from None
    if by_agent and e.verification_status != "candidate":
        raise StudioError("UNVERIFIED_KNOWLEDGE", "에이전트가 만든 지식은 candidate로만 넣을 수 있다. 실행으로 확인한 뒤 사람이 올린다")
    if any(x["knowledge_id"] == e.knowledge_id for x in all_entries()):
        raise StudioError("KNOWLEDGE_EXISTS", f"'{e.knowledge_id}'가 이미 있다", "conflict")
    f = FOLDER / "added.json"
    write_json(f, [*(read_json(f) if f.exists() else []), e.model_dump()])
    return e.model_dump()
