"""devstudio: structured JSON on stdout, messages on stderr. Exit codes: 0 ok, 1 tool failure or a check that did not pass, 2 bad input, 3 not found, 4 unavailable, 5 conflict, 6 budget."""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any, Literal, get_args, get_origin

from .util import EXIT, StudioError, redact

# command -> operation. The rest of the options come from the operation itself.
COMMANDS: dict[str, dict[str, str]] = {
    "engine": {"list": "get_engine_status", "health": "get_engine_status", "logs": "get_engine_logs", "run": "run_game", "stop": "stop_game"},
    "project": {"list": "get_project_status", "status": "get_project_status", "create": "create_game_project", "analyze": "analyze_game_project", "structure": "get_project_structure", "dependencies": "get_project_dependencies", "find": "search_code", "impact": "analyze_change_impact", "clean": "clean_project"},
    "framework": {"search": "search_framework_modules", "show": "get_framework_module", "check": "check_module_compatibility", "install": "install_framework_module", "verify": "verify_framework", "register": "register_module_candidate", "validate": "validate_module_candidate", "candidates": "list_module_candidates"},
    "starterkit": {"list": "list_starter_kits", "create": "create_from_starter_kit"},
    "design": {"import": "analyze_game_spec", "technical": "generate_technical_design"},
    "plan": {"generate": "create_implementation_plan"},
    "feature": {"implement": "implement_feature", "system": "implement_game_system", "integrate": "integrate_feature"},
    "prototype": {"build": "build_prototype"},
    "scene": {"assemble": "assemble_scene", "structure": "get_scene_structure"},
    "asset": {"integrate": "integrate_asset", "import": "import_asset"},
    "level": {"integrate": "integrate_level"},
    "ui": {"integrate": "integrate_ui"},
    "audio": {"integrate": "integrate_audio"},
    "test": {"run": "run_tests", "results": "get_test_results"},
    "knowledge": {"search": "search_development_knowledge", "show": "get_development_pattern", "troubleshoot": "search_troubleshooting"},
    "integration": {"check": "check_integrations"},
}
SINGLE = {"doctor": "doctor", "compile": "compile_project", "errors": "analyze_compile_errors", "review": "run_code_review", "profile": "analyze_performance", "optimize": "generate_optimization_report", "build": "build_game"}
ALIAS = {"path": "project", "module": "modules", "type": "kit"}


def _add_fields(p: argparse.ArgumentParser, name: str) -> None:
    from .ops import OPS
    o = OPS[name]
    for f, info in o.model.model_fields.items():
        t, flags = info.annotation, [f"--{f.replace('_', '-')}"]
        flags += [f"--{a}" for a, b in ALIAS.items() if b == f]
        inner = [x for x in get_args(t) if x is not type(None)] if get_origin(t) not in (list, dict, Literal) and get_args(t) else [t]
        t = inner[0]
        kw: dict[str, Any] = {"dest": f, "default": argparse.SUPPRESS, "required": info.is_required()}
        if t is bool:
            kw |= {"action": argparse.BooleanOptionalAction}
        elif get_origin(t) is list:
            kw |= {"nargs": "*"}
        elif get_origin(t) is dict:
            kw |= {"type": json.loads, "metavar": "JSON"}
        elif get_origin(t) is Literal:
            kw |= {"choices": get_args(t)}
        elif t in (int, float):
            kw |= {"type": t}
        p.add_argument(*flags, **kw)
    if o.long:
        p.add_argument("--background", action="store_true", help="작업 번호만 돌려주고 뒤에서 실행한다")
    p.set_defaults(op=name)


def parser() -> argparse.ArgumentParser:
    from .ops import OPS
    root = argparse.ArgumentParser(prog="devstudio", description="AI Game Development Studio")
    sub = root.add_subparsers(dest="command", required=True)
    for name, target in SINGLE.items():
        _add_fields(sub.add_parser(name, help=OPS[target].title, description=OPS[target].description), target)
    for group, actions in COMMANDS.items():
        g = sub.add_parser(group, help=", ".join(actions)).add_subparsers(dest="action", required=True)
        for a, target in actions.items():
            q = g.add_parser(a, help=OPS[target].title, description=OPS[target].description)
            if group == "project" and a == "create":
                q.add_argument("--engine", choices=["unity", "unreal"], default="unity")
            _add_fields(q, target)
    k = sub.choices["framework"]._subparsers._group_actions[0].add_parser("promote", help="검증한 후보를 Framework에 넣는다")  # type: ignore[union-attr]
    k.add_argument("--candidate", required=True)
    k.add_argument("--decided-by", required=True)
    k.set_defaults(special="promote")
    j = sub.add_parser("job", help="list, status, resume, cancel").add_subparsers(dest="action", required=True)
    j.add_parser("list").set_defaults(special="job")
    for a in ("status", "resume", "cancel", "exec"):
        q = j.add_parser(a)
        q.add_argument("id")
        if a == "resume":
            q.add_argument("--background", action="store_true")
            q.add_argument("--max-calls", type=int)
            q.add_argument("--max-usd", type=float)
        q.set_defaults(special="job")
    core = sub.add_parser("core", help="Studio Core 연결: manifest, job").add_subparsers(dest="action", required=True)
    core.add_parser("manifest").set_defaults(special="core")
    q = core.add_parser("job")
    q.add_argument("--request", required=True)
    q.add_argument("--output", required=True)
    q.set_defaults(special="core")
    sub.add_parser("mcp", help="MCP 서버(stdio)").set_defaults(special="mcp")
    s = sub.add_parser("serve", help="REST와 대시보드")
    s.add_argument("--port", type=int, default=8750)
    s.set_defaults(special="serve")
    return root


def _special(a: argparse.Namespace) -> Any:
    from . import jobs
    from .ops import OPS, store
    if a.special == "promote":
        from .learning import promote
        return promote(a.candidate, a.decided_by)
    if a.special == "mcp":
        from .interfaces.mcp_server import main
        return main()
    if a.special == "serve":
        from .interfaces.api import main as serve
        return serve(a.port)
    if a.special == "core":
        from .interfaces import corejob
        return corejob.write_manifest() if a.action == "manifest" else corejob.run_job(Path(a.request), Path(a.output))
    if a.action == "list":
        return OPS["get_development_job_status"].call({})
    if a.action == "status":
        return OPS["get_development_job_status"].call({"job": a.id})
    if a.action == "cancel":
        return jobs.cancel(a.id)
    if a.action == "resume":
        jid = jobs.resume(a.id)
        if limits := {k: v for k, v in (("max_calls", a.max_calls), ("max_usd", a.max_usd)) if v is not None}:
            store().db.execute("UPDATE jobs SET input=? WHERE id=?", (json.dumps({**store().job(jid)["input"], **limits}, ensure_ascii=False), jid))
        if a.background:
            return jobs.background(jid)
        return jobs.execute(jid)
    return jobs.execute(a.id)


def main(argv: list[str] | None = None) -> int:
    for s in (sys.stdout, sys.stderr):
        if hasattr(s, "reconfigure"):
            s.reconfigure(encoding="utf-8", errors="replace")
    a = parser().parse_args(argv)
    try:
        if hasattr(a, "special"):
            out = _special(a)
        else:
            from . import jobs
            from .ops import OPS
            o = OPS[a.op]
            data = {k: getattr(a, k) for k in o.model.model_fields if hasattr(a, k)}
            if a.command == "project" and a.action == "create" and a.engine == "unreal":
                raise StudioError("ENGINE_UNSUPPORTED", "Unreal 프로젝트 생성은 구현하지 않았다. 지원하는 엔진은 Unity다", "unavailable")
            if o.long:
                jid = jobs.start(a.op, data)
                out = jobs.background(jid) if a.background else jobs.execute(jid)
            else:
                out = o.call(data)
    except StudioError as e:
        print(redact(json.dumps({"ok": False, "error": e.as_dict()}, ensure_ascii=False, indent=2, default=str)))
        return EXIT.get(e.category, 1)
    except KeyboardInterrupt:
        print(json.dumps({"ok": False, "error": {"code": "CANCELLED", "message": "사용자가 멈췄다"}}, ensure_ascii=False))
        return 130
    if out is None:
        return 0
    one_line = getattr(a, "special", "") == "core"                  # Core reads the last line as JSON
    print(json.dumps(out, ensure_ascii=False, indent=None if one_line else 2, default=str))
    return 1 if isinstance(out, dict) and out.get("ok") is False and not one_line else 0


def entrypoint() -> None:
    raise SystemExit(main())


if __name__ == "__main__":
    entrypoint()
