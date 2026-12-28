"""Framework module registry. Package facts come from package.json, descriptions and requirements from Framework/registry.json,
and the verification status from recorded test runs, never from hand-written claims."""
from __future__ import annotations

import re
from pathlib import Path
from typing import Any

from .util import FRAMEWORK, ROOT, StudioError, digest, read_json, write_json

REGISTRY = ROOT / "Framework" / "registry.json"
RESULTS = ROOT / "Framework" / "verification.json"


def source_digest(folder: Path) -> str:
    files = sorted(f for f in folder.rglob("*") if f.is_file() and f.suffix in (".cs", ".asmdef", ".json", ".jslib", ".shader"))
    return digest([(f.relative_to(folder).as_posix(), digest(f.read_bytes().replace(b"\r\n", b"\n"))) for f in files])


def modules() -> dict[str, dict[str, Any]]:
    extra = read_json(REGISTRY)["modules"] if REGISTRY.exists() else {}
    verified = read_json(RESULTS) if RESULTS.exists() else {}
    out = {}
    for pkg in sorted(FRAMEWORK.glob("*/package.json")):
        p, mid = read_json(pkg), pkg.parent.name.removeprefix("com.aigamestudio.")
        e, v = extra.get(mid, {}), verified.get(mid)
        status = "Implemented but Untested"
        if v:
            status = v["status"] if v["digest"] == source_digest(pkg.parent) else "Needs Recheck"
        out[mid] = {
            "module_id": mid, "name": p["displayName"], "package": p["name"], "description": p["description"], "engine": "unity", "supported_engine_versions": f">={p['unity']}", "tested_engine_versions": (v or {}).get("engine_versions", []),
            "version": p["version"], "category": e.get("category", ""), "capabilities": e.get("capabilities", []), "keywords": e.get("keywords", []), "use_when": e.get("use_when", ""), "avoid_when": e.get("avoid_when", ""),
            "dependencies": [d.removeprefix("com.aigamestudio.") for d in p["dependencies"] if d.startswith("com.aigamestudio.")],
            "optional_dependencies": e.get("optional_dependencies", []), "unity_dependencies": {k: x for k, x in p["dependencies"].items() if not k.startswith("com.aigamestudio.")},
            "installation_method": "Unity Package Manager (local file reference or embedded copy)", "configuration_schema": e.get("configuration_schema"), "sample_project": e.get("samples", []),
            "test_results": v, "performance_results": e.get("performance", []), "license": "project-internal", "verification_status": status, "path": pkg.parent.relative_to(ROOT).as_posix(),
        }
    return out


def get(mid: str) -> dict[str, Any]:
    m = modules()
    if mid not in m:
        raise StudioError("MODULE_NOT_FOUND", f"모듈 '{mid}'가 없다", "not_found", known=list(m))
    return m[mid]


def search(query: str) -> list[dict[str, Any]]:
    words = [w for w in re.split(r"[\s,/_-]+", query.lower()) if w]
    hits = []
    for m in modules().values():
        fields = ((m["module_id"], 5), (" ".join(m["capabilities"]), 3), (" ".join(m["keywords"]), 3), (m["name"] + " " + m["description"], 2), (m["use_when"], 1))
        score = sum(weight for w in words for text, weight in fields if w in text.lower())
        if score:
            hits.append({**{k: m[k] for k in ("module_id", "name", "description", "version", "verification_status", "capabilities")}, "score": score})
    return sorted(hits, key=lambda h: -h["score"])


def closure(ids: list[str]) -> list[str]:
    """The modules and everything they need, dependencies first."""
    all_, out = modules(), []

    def add(i: str, path: tuple[str, ...] = ()) -> None:
        if i in path:
            raise StudioError("DEPENDENCY_CYCLE", " -> ".join((*path, i)))
        if i not in all_:
            raise StudioError("MODULE_NOT_FOUND", f"모듈 '{i}'가 없다", "not_found", known=list(all_))
        for d in all_[i]["dependencies"]:
            add(d, (*path, i))
        if i not in out:
            out.append(i)
    for i in ids:
        add(i)
    return out


def _v(s: str) -> tuple[int, ...]:
    return tuple(int(x) for x in re.findall(r"\d+", s)[:2])


def compatibility(mid: str, engine_version: str) -> dict[str, Any]:
    m = get(mid)
    ok = _v(engine_version) >= _v(m["supported_engine_versions"])
    tested = engine_version in m["tested_engine_versions"]
    return {"module_id": mid, "engine_version": engine_version, "compatible": ok, "tested": tested,
            "reason": f"Unity {m['supported_engine_versions']} 필요" + ("" if tested or not ok else ". 이 버전에서 테스트한 기록은 없다")}


def mark_verified(ids: list[str], engine_version: str, summary: dict[str, Any], status: str) -> None:
    data = read_json(RESULTS) if RESULTS.exists() else {}
    from .util import now
    for i in ids:
        dg = source_digest(FRAMEWORK / f"com.aigamestudio.{i}")
        old = data.get(i, {})
        versions = sorted({engine_version, *(old.get("engine_versions", []) if old.get("digest") == dg else [])})
        data[i] = {"status": status, "digest": dg, "engine_versions": versions, "tests": summary, "checked_at": now()}
    write_json(RESULTS, data)
