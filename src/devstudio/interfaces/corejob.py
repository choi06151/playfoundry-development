"""Studio Core side: STUDIO_MANIFEST.json, published schemas, and one Core job request -> one Core JobResult. Only the envelope is Core's; the content keeps our formats."""
from __future__ import annotations

import contextlib
import json
import shutil
import sys
import zipfile
from pathlib import Path
from typing import Any

from .. import ops
from ..util import ROOT, StudioError, digest, read_json, redact, write_json

STUDIO_ID, VERSION = "development-studio", "0.1.0"
NOT_FOR_CORE = {"get_development_job_status", "stop_game", "check_integrations", "doctor"}            # Core has its own jobs; a job must not leave a window open
CATEGORY = {"invalid_input": "validation", "not_found": "not_found", "unavailable": "unavailable", "conflict": "conflict", "budget": "budget", "tool_failure": "tool_failure"}
ROLES: dict[str, list[str]] = {                                                                            # input field that may also arrive as an artifact of an earlier job; no type: any
    "spec": ["design-studio.game_design"], "level": ["map_data", "level_specification", "tilemap"], "ui": ["ui-studio.ui_spec", "ui-studio.unity_bundle"], "audio": ["audio-studio.build"], "artifact": [], "feature": [],
}
LOCAL_ONLY = {"allow_external", "stay_open"}                                                               # decisions of a person at this computer
PENDING = {"implement_unreal_feature": ("Unreal 기능 구현", "에이전트가 Unreal C++을 쓰는 과정이 없다. 키트, 맵, 시험, 빌드는 build_prototype과 다른 작업이 지원한다"), "create_multiplayer_game": ("멀티플레이", "네트워크 모듈이 없다"), "publish_to_store": ("스토어 배포", "외부 배포는 이 Studio가 하지 않는다")}
BOTH_ENGINES = {"create_game_project", "get_project_status", "clean_project", "list_starter_kits", "create_from_starter_kit", "analyze_game_spec", "recommend_engine", "generate_technical_design", "create_implementation_plan", "build_prototype",
                "get_engine_status", "integrate_level", "run_game", "get_engine_logs", "compile_project", "analyze_compile_errors", "run_tests", "get_test_results", "build_game", "get_build_status", "get_build_artifact", "validate_build"}
TIMEOUT = {"read": 120, "write": 300, "engine": 3600, "agents": 7200}


def schemas() -> dict[str, dict[str, Any]]:
    from ..knowledge import Entry
    from ..pipeline.spec import FeatureSpec
    out = {"feature_spec": FeatureSpec.model_json_schema(), "knowledge_entry": Entry.model_json_schema()}
    return {n: {"$schema": "https://json-schema.org/draft/2020-12/schema", "$id": f"{STUDIO_ID}/{n}", "x-version": "1.0.0", **s} for n, s in out.items()}


def _input_schema(o: ops.Op) -> dict[str, Any]:
    s = o.model.model_json_schema()
    s["properties"] = {k: v for k, v in s.get("properties", {}).items() if k not in LOCAL_ONLY}
    if "required" in s:                                     # these may come as an artifact instead
        s["required"] = [r for r in s["required"] if r not in ROLES]
    return s


def _capability(o: ops.Op) -> dict[str, Any]:
    agents, read = o.effect == "agents", o.effect == "read"
    fields = o.model.model_fields
    cap: dict[str, Any] = {
        "id": f"development.{o.name}", "name": o.title, "description": o.description or o.title, "version": VERSION, "input_schema": _input_schema(o), "output_schema": {"type": "object"}, "produces": list(o.produces),
        "input_artifacts": [{"role": r, "artifact_types": t, "required": False, "description": f"input.{r} 대신 앞 작업의 결과물을 쓴다"} for r, t in ROLES.items() if r in fields],
        "execution_mode": "sync" if read else "async", "implementation_status": "implemented", "side_effects": "read_only" if read else "external_or_destructive" if agents else "workspace_write",
        "approval_policy": "always" if agents else "never" if read else "conditional", "timeout_seconds": TIMEOUT[o.effect], "retry": {"safety": "safe" if read else "unsafe", "max_attempts": 1},
        "tags": ["development", "개발", o.group], "engines": ["unity", "unreal"] if o.name in BOTH_ENGINES else ["unity"],
        "execution": {"command": ["{exe.python}", "-m", "devstudio.cli", "core", "job", "--request", "{input_file}", "--output", "{output_dir}"], "result": "stdout_last_line", "shape": "job_result", "ok_exit_codes": [0]},
    }
    if agents:                                              # design text and code go to Claude with the signed-in account
        cap["estimated_cost"] = {"api_cost_usd": 3.0, "execution_seconds": 1800, "measurement": "estimated"}
    if "project" in fields and o.effect in ("engine", "agents"):
        cap["required_resources"] = [{"name": "unity_project", "key_from_input": "project"}]
    return cap


def manifest() -> dict[str, Any]:
    caps = [_capability(o) for o in ops.OPS.values() if o.name not in NOT_FOR_CORE]
    caps += [{"id": f"development.{k}", "name": n, "description": n, "version": VERSION, "input_schema": {"type": "object"}, "implementation_status": "pending", "status_reason": why, "tags": ["development"]} for k, (n, why) in PENDING.items()]
    return {
        "manifest_version": "1.0.0", "studio_id": STUDIO_ID, "name": "AI Game Development Studio", "version": VERSION, "description": "게임 기획 명세를 실행되고 시험된 Unity 또는 Unreal 게임으로 만들고, 검증된 코드를 다음 게임에 다시 쓴다.",
        "development_status": "development", "protocols": ["cli", "mcp", "rest"], "supported_schema_versions": {"game_spec": "^1", "job_request": "^1", "job_result": "^1", "studio_manifest": "^1"},
        "launch": {"adapter": "cli", "executables": {"python": "{studio_root}/.venv/Scripts/python.exe"}, "mcp": {"command": "uv", "args": ["run", "devstudio", "mcp"]}, "rest": {"command": "uv run devstudio serve", "base_url": "http://127.0.0.1:8750"}},
        "capabilities": caps, "health_check": {"type": "command", "command": ["{exe.python}", "-m", "devstudio.cli", "doctor"], "paths": ["Config/studio.toml", "Framework/registry.json"], "timeout_seconds": 90},
        "dependencies": [{"name": "Unity Editor", "version": "6000.3.22f1", "required": True}, {"name": "Claude Code CLI (agent work)", "required": False}, {"name": ".NET SDK (fast module tests)", "required": False}],
        "required_permissions": ["read_only", "workspace_write", "external_or_destructive"], "env_passthrough": ["CLAUDE_CONFIG_DIR", "DEVSTUDIO_ROOT", *(f"DEVSTUDIO_{x}_ROOT" for x in ("CORE", "DESIGN", "ART", "WORLD", "UI", "AUDIO")), "DEVSTUDIO_UI_PYTHON", "DEVSTUDIO_AUDIO_PYTHON"], "environments": ["windows"], "schemas": [f"Schemas/{n}.schema.json" for n in schemas()],
    }


def write_manifest() -> dict[str, Any]:
    for n, s in schemas().items():
        f = ROOT / "Schemas" / f"{n}.schema.json"
        if f.exists() and (old := read_json(f))["x-version"] == s["x-version"] and digest(old) != digest(s):
            raise StudioError("SCHEMA_VERSION_EXISTS", f"{n}: 내용이 바뀌었는데 버전이 그대로다. 버전을 올린다", "conflict")
        write_json(f, s)
    m = manifest()
    write_json(ROOT / "STUDIO_MANIFEST.json", m)
    return {"ok": True, "manifest": "STUDIO_MANIFEST.json", "capabilities": len(m["capabilities"]), "schemas": len(schemas())}


def current() -> bool:
    f = ROOT / "STUDIO_MANIFEST.json"
    return f.exists() and digest(read_json(f)) == digest(manifest())


def _artifacts(name: str, project: str | None, out: dict[str, Any], folder: Path, inputs: dict[str, list[str]]) -> list[dict[str, Any]]:
    """Copies, because a later build or edit here must not change what Core registered."""
    rows: list[dict[str, Any]] = []

    def add(title: str, kind: str, f: Path, qa: str = "not_run", **meta: Any) -> None:
        rows.append({"name": title, "artifact_type": kind, "file_path": f.relative_to(folder).as_posix(), "qa_status": qa, "metadata": meta, "provenance": {"studio": STUDIO_ID, "version": VERSION, "operation": name, "inputs": inputs}})

    def copy(src: Path) -> Path:
        dst = folder / src.name
        folder.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dst)
        return dst

    def pack(title: str, kind: str, src: Path, qa: str, skip: tuple[str, ...] = (), **meta: Any) -> None:
        folder.mkdir(parents=True, exist_ok=True)
        z = folder / f"{title}.zip"
        with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as zf:
            for f in sorted(src.rglob("*")):
                r = f.relative_to(src)
                if f.is_file() and r.parts[0] not in skip and not any("DoNotShip" in x or "ButDontShip" in x for x in r.parts):
                    zf.write(f, r.as_posix())
        add(title, kind, z, qa, **meta)
    pid = str(out.get("project") or project or "")
    if docs := out.get("files") if isinstance(out.get("files"), dict) else None:
        add(f"{pid or 'game'}-technical-design", "document", copy(Path(docs["technical_design"])))
        add(f"{pid or 'game'}-implementation-plan", "data", copy(Path(docs["plan"])))
    builds = out.get("builds") or ({out["platform"]: out} if name == "build_game" else {})
    for platform, b in builds.items():
        play = b.get("play", {})
        pack(f"{b.get('project', pid) or 'game'}-{platform}", "build", Path(b["output"]), "passed" if play.get("ok") else "failed", platform=platform, started=play.get("ok"))
    if name == "build_prototype":
        pack(f"{pid}-source", "source_code", Path(out["path"]), "passed" if out.get("ok") else "warning", ("Library", "Temp", "obj", "Logs", "UserSettings", "Binaries", "Intermediate", "Saved", "DerivedDataCache"), kit=out.get("kit"))
    return rows


def run_job(request: Path, output: Path) -> dict[str, Any]:
    """Always returns a JobResult. Everything else that is printed goes to stderr, because Core reads the last line of stdout."""
    name, before = "", 0
    try:
        req = read_json(request)
        name = str(req.get("capability_id", "")).removeprefix("development.")
        if name not in ops.OPS or name in NOT_FOR_CORE:
            raise StudioError("CAPABILITY_UNSUPPORTED", f"'{req.get('capability_id')}'는 이 Studio가 실행하지 않는다")
        o, data = ops.OPS[name], dict(req.get("input") or {})
        if bad := LOCAL_ONLY & data.keys():
            raise StudioError("LOCAL_DECISION", f"{', '.join(sorted(bad))}는 이 컴퓨터의 사용자만 정할 수 있다")
        refs = {r: x for r, x in (req.get("artifacts") or {}).items() if x}
        for role, items in refs.items():
            if role in ROLES and role in o.model.model_fields:
                data.setdefault(role, items[0].get("file_path"))
        before = max((c["id"] for c in ops.store().calls()), default=0)
        with contextlib.redirect_stdout(sys.stderr):
            jid = ops.store().start_job(name, data.get("project"), data) if o.long else None
            try:
                out = o.call(data, jid)
            except BaseException as e:
                if jid:
                    ops.store().update_job(jid, "failed", error=e.as_dict() if isinstance(e, StudioError) else {"code": "INTERNAL", "message": f"{type(e).__name__}: {e}"})
                raise
            if jid:
                ops.store().update_job(jid, "succeeded", output=out)
        out = json.loads(json.dumps(out if isinstance(out, dict) else {"result": out}, ensure_ascii=False, default=str))
        failed = out.get("ok") is False
        review = any(f.get("status") == "needs_review" for f in out.get("features", [])) or out.get("status") == "needs_review"
        said = out.get("warnings")                          # texts; a build gives the number of compiler warnings instead
        arts = _artifacts(name, data.get("project"), out, output, {r: [i.get("artifact_id") for i in x] for r, x in refs.items()})
        res: dict[str, Any] = {"status": "failed" if failed else "needs_review" if review else "succeeded", "output": out, "artifacts": arts, "warnings": [f"기획 변경 요청: {c.get('request') if isinstance(c, dict) else c}" for c in out.get("change_requests", [])] + [str(w) for w in (said if isinstance(said, list) else [])]}
        if failed:                                          # the tool ran and the answer is no: tests failed, the build does not start
            res["error"] = {"code": "CHECK_FAILED", "message": f"{o.title}: 확인을 통과하지 못했다", "category": "validation", "retryable": False, "source": STUDIO_ID, "details": {}}
    except StudioError as e:
        res = {"status": "failed", "error": {**e.as_dict(), "category": CATEGORY.get(e.category, "tool_failure"), "source": STUDIO_ID, "details": json.loads(redact(json.dumps(e.details, ensure_ascii=False, default=str)[:20000])) if len(json.dumps(e.details, default=str)) < 20000 else {"note": "자세한 내용은 devstudio job status에 있다"}}}
    except Exception as e:  # noqa: BLE001  Core needs an answer in its own form, whatever happened
        res = {"status": "failed", "error": {"code": "INTERNAL", "message": redact(f"{type(e).__name__}: {e}"), "category": "internal", "source": STUDIO_ID}}
    calls = [c for c in ops.store().calls() if c["id"] > before] if name in ops.OPS and ops.OPS[name].effect == "agents" else []
    if calls:
        res["usage"] = [{"metric": "tokens", "amount": sum((c["input_tokens"] or 0) + (c["output_tokens"] or 0) for c in calls), "measurement": "measured", "provider": "claude_cli"}, {"metric": "agent_invocations", "amount": len(calls), "measurement": "measured", "provider": "claude_cli"},
                        {"metric": "api_cost_usd", "amount": round(sum(c["cost_usd"] or 0 for c in calls), 4), "measurement": "estimated", "provider": "claude_cli"}]
    res["provenance"] = {"studio": STUDIO_ID, "version": VERSION, "operation": name}
    return res
