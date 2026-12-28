"""CLI, REST, MCP and Core speak about the same operations."""
import asyncio
import json
import os
import subprocess
import sys
import zipfile
from dataclasses import replace

import pytest
from fastapi.testclient import TestClient

from devstudio import cli, jobs, ops
from devstudio.engines import unreal
from devstudio.interfaces import api, corejob, mcp_server
from devstudio.util import ROOT, StudioError, read_json, write_json

web = TestClient(api.app, base_url="http://127.0.0.1:8750")
CORE = ROOT.parent / "코어 파이프라인" / "src"
SPEC_TOOLS = """create_game_project analyze_game_project get_project_structure get_project_dependencies get_project_status search_framework_modules get_framework_module check_module_compatibility install_framework_module list_starter_kits create_from_starter_kit
analyze_game_spec generate_technical_design create_implementation_plan implement_feature implement_game_system build_prototype integrate_feature get_development_job_status get_engine_status get_scene_structure create_scene assemble_scene import_asset integrate_asset integrate_level run_game stop_game get_engine_logs
compile_project analyze_compile_errors run_code_review run_tests get_test_results analyze_performance generate_optimization_report build_game get_build_status get_build_artifact validate_build search_development_knowledge search_verified_code search_troubleshooting get_development_pattern register_module_candidate""".split()


def run(capsys, *a):
    code = cli.main(list(a))
    return code, json.loads(capsys.readouterr().out)


def test_cli_answers_and_exit_codes(capsys, store, spec_path, monkeypatch):
    assert run(capsys, "framework", "search", "--query", "전투")[1]["modules"][0]["module_id"] == "combat"
    assert run(capsys, "plan", "generate", "--spec", str(spec_path))[0] == 0
    assert run(capsys, "knowledge", "search", "--query", "async cancellation")[1]["entries"]
    code, d = run(capsys, "project", "analyze", "--path", "no_such_project")
    assert code == 3 and d["error"]["code"] == "PROJECT_NOT_FOUND"
    monkeypatch.setattr(unreal, "root", lambda: None)
    code, d = run(capsys, "project", "create", "--project", "x_no_engine", "--engine", "unreal")
    assert code == 4 and d["error"]["code"] == "ENGINE_MISSING", "without Unreal nothing may be made"
    assert not (ops.projects.PROJECTS / "x_no_engine").exists()
    assert run(capsys, "build", "--project", "../../etc")[0] in (2, 3)


def test_every_cli_command_has_an_operation():
    assert {t for g in cli.COMMANDS.values() for t in g.values()} | set(cli.SINGLE.values()) <= set(ops.OPS)
    cli.parser()


def test_mcp_over_stdio():
    from mcp import ClientSession, StdioServerParameters
    from mcp.client.stdio import stdio_client

    async def go():
        async with stdio_client(StdioServerParameters(command=sys.executable, args=["-m", "devstudio.cli", "mcp"], cwd=str(ROOT))) as (r, w), ClientSession(r, w) as s:
            await s.initialize()
            tools = {t.name: t for t in (await s.list_tools()).tools}
            ok = await s.call_tool("search_framework_modules", {"query": "save"})
            bad = await s.call_tool("search_framework_modules", {"nonsense": 1})
            return tools, ok, bad
    tools, ok, bad = asyncio.run(go())
    assert set(SPEC_TOOLS) <= set(tools)
    assert tools["get_project_status"].annotations.readOnlyHint and not tools["build_game"].annotations.readOnlyHint
    assert json.loads(ok.content[0].text)["modules"][0]["module_id"] == "persistence" and not ok.isError and bad.isError


def test_mcp_cannot_promote_modules():
    assert not any("promote" in t.name for t in mcp_server.tools())


def test_rest(store):
    assert web.get("/api/health").json() == {"status": "ok"}
    assert web.post("/api/ops/list_starter_kits", json={}).json()["kits"]
    assert web.post("/api/ops/nothing", json={}).status_code == 404
    assert web.post("/api/ops/run_tests", json={"mode": "x"}).status_code == 422
    assert web.get("/api/picture/kit_action2d/..%5C..%5Cx.png").status_code in (404, 422)
    assert web.get("/").status_code == 200


def test_rest_refuses_other_sites():
    assert web.get("/api/health", headers={"origin": "https://evil.example"}).status_code == 403
    assert web.get("/api/health", headers={"host": "evil.example"}).status_code == 403
    assert web.post("/api/ops/list_starter_kits", content="{}", headers={"content-type": "text/plain"}).status_code == 415


# --- jobs -----------------------------------------------------------------------------------------------------------

def test_job_in_the_background_survives_and_reports(store):
    env = {**os.environ, "PYTHONIOENCODING": "utf-8"}
    jid = store.start_job("analyze_game_project", "none", {"project": "no_such_project"})
    store.db.execute("UPDATE jobs SET pid=999999 WHERE id=?", (jid,))
    assert store.job(jid)["status"] == "interrupted", "a dead process is noticed"
    assert jobs.resume(jid) == jid
    with pytest.raises(StudioError):
        jobs.execute(jid)
    j = store.job(jid)
    assert j["status"] == "failed" and j["error"]["code"] == "PROJECT_NOT_FOUND"
    assert env


def test_cancel_kills_the_process(store):
    p = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(60)"])
    jid = store.start_job("run_tests", "x", {})
    store.db.execute("UPDATE jobs SET pid=? WHERE id=?", (p.pid, jid))
    assert jobs.cancel(jid)["status"] == "cancelled"
    assert p.wait(10) != 0
    with pytest.raises(StudioError):
        jobs.cancel(jid)


# --- Core -----------------------------------------------------------------------------------------------------------

def test_manifest_file_is_current():
    assert corejob.current(), "run: devstudio core manifest"


def core_models():
    if not CORE.is_dir():
        pytest.skip("Studio Core is not on this computer")
    sys.path.append(str(CORE))
    sys.dont_write_bytecode = True
    from gamestudio.core.domain import contracts
    return contracts


@pytest.mark.real_studio
def test_manifest_fits_the_contract_of_core():
    m = core_models().StudioManifest.model_validate(read_json(ROOT / "STUDIO_MANIFEST.json"))
    caps = {c.id: c for c in m.capabilities}
    assert caps["development.build_prototype"].approval_policy == "always"
    assert caps["development.implement_unreal_feature"].implementation_status == "pending"
    assert "allow_external" not in json.dumps(caps["development.install_framework_module"].input_schema)


def test_a_finished_build_becomes_an_artifact(tmp_path):
    """The build result names its folder 'output' (engines/unity.py)."""
    game = tmp_path / "webgl"
    game.mkdir()
    (game / "index.html").write_text("<html></html>", encoding="utf-8")
    rows = corejob._artifacts("build_game", "marbles", {"platform": "webgl", "output": str(game), "play": {"ok": True}}, tmp_path / "out", {})
    assert [(r["artifact_type"], r["qa_status"]) for r in rows] == [("build", "passed")]
    assert zipfile.ZipFile(tmp_path / "out" / rows[0]["file_path"]).namelist() == ["index.html"]


@pytest.mark.parametrize(("said", "expected"), [(3, []), (["no sound"], ["no sound"])])
def test_a_build_job_with_warnings_reaches_core(tmp_path, store, monkeypatch, said, expected):
    """Unity's build counts its warnings, other work lists them. The count broke every build job at its last step."""
    game = tmp_path / "windows"
    game.mkdir()
    (game / "game.exe").write_bytes(b"x")
    done = {"platform": "windows", "output": str(game), "warnings": said, "play": {"ok": True}}
    monkeypatch.setitem(ops.OPS, "build_game", replace(ops.OPS["build_game"], fn=lambda **_: done))
    res = corejob.run_job(write_json(tmp_path / "r.json", {"capability_id": "development.build_game", "input": {"project": "x"}}), tmp_path / "out")
    assert (res["status"], res["warnings"], [a["artifact_type"] for a in res["artifacts"]]) == ("succeeded", expected, ["build"])


@pytest.mark.real_studio
def test_core_job_through_the_real_command(tmp_path, spec_path):
    c = core_models()
    req = {"job_id": "j1", "project_id": "p", "capability_id": "development.analyze_game_spec", "input": {}, "artifacts": {"spec": [{"artifact_id": "a1", "file_path": str(spec_path)}]}}
    r = subprocess.run([sys.executable, "-m", "devstudio.cli", "core", "job", "--request", str(write_json(tmp_path / "r.json", req)), "--output", str(tmp_path / "out")], capture_output=True, cwd=ROOT)
    res = c.JobResult.model_validate_json(r.stdout.decode().splitlines()[-1])
    assert r.returncode == 0 and res.status == "succeeded" and res.output["kit"]["kit_id"] == "incremental"


@pytest.mark.real_studio
@pytest.mark.parametrize(("cap", "data", "code"), [("development.nothing", {}, "CAPABILITY_UNSUPPORTED"), ("development.install_framework_module", {"project": "x", "modules": ["ai"], "allow_external": True}, "LOCAL_DECISION"), ("development.run_tests", {"project": "no_such_project"}, "PROJECT_NOT_FOUND"), ("development.run_tests", {}, "BAD_INPUT")])
def test_core_errors_keep_the_contract(tmp_path, store, cap, data, code):
    res = core_models().JobResult.model_validate(corejob.run_job(write_json(tmp_path / "r.json", {"capability_id": cap, "input": data}), tmp_path / "out"))
    assert res.status == "failed" and res.error.code == code
