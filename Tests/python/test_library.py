"""Framework registry, knowledge, learning and code index."""
import json

import pytest

from devstudio import framework, knowledge, learning
from devstudio.codebase import Codebase
from devstudio.engines import unity
from devstudio.review import review
from devstudio.util import StudioError

CS = "namespace AIGameStudio.Thing\n{\n    /// <summary>Counts.</summary>\n    public sealed class Counter { public int N { get; private set; } public void Add() => N++; }\n}\n"
TS = "using NUnit.Framework;\nusing AIGameStudio.Thing;\npublic sealed class CounterTests { [Test] public void Adds() { var c = new Counter(); c.Add(); Assert.AreEqual(1, c.N); } }\n"


def test_modules_are_complete_and_acyclic():
    m = framework.modules()
    assert {"foundation", "combat", "progression", "gameplay", "inventory", "persistence", "ai", "tools"} <= set(m)
    for x in m.values():
        assert x["description"] and x["category"] and x["use_when"], x["module_id"]
        assert framework.closure([x["module_id"]])[-1] == x["module_id"]


def test_status_follows_the_source(monkeypatch, tmp_path):
    monkeypatch.setattr(framework, "RESULTS", tmp_path / "v.json")
    framework.mark_verified(["ai"], "6000.3.22f1", {}, "Partially Verified")
    assert framework.get("ai")["verification_status"] == "Partially Verified"
    monkeypatch.setattr(framework, "source_digest", lambda f: "changed")
    assert framework.get("ai")["verification_status"] == "Needs Recheck"


def test_old_editor_is_incompatible():
    assert not framework.compatibility("ai", "2022.3.10f1")["compatible"]


def test_knowledge_rules(monkeypatch, tmp_path):
    assert len({x["knowledge_id"] for x in knowledge.all_entries()}) == len(knowledge.all_entries())
    for x in knowledge.all_entries():
        knowledge.Entry.model_validate(x)
    monkeypatch.setattr(knowledge, "FOLDER", tmp_path)
    e = {"knowledge_id": "x-y-z", "title": "t", "category": "engine", "description": "d", "source": "agent", "verification_status": "verified_by_run", "test_results": "I am sure"}
    with pytest.raises(StudioError) as x:
        knowledge.add(e, by_agent=True)
    assert x.value.code == "UNVERIFIED_KNOWLEDGE", "an agent cannot call its own text proven"
    knowledge.add({**e, "verification_status": "candidate"}, by_agent=True)
    assert knowledge.get("x-y-z")["verification_status"] == "candidate"


def test_candidate_checks(monkeypatch, tmp_path):
    monkeypatch.setattr(learning, "CANDIDATES", tmp_path / "c")
    (tmp_path / "Counter.cs").write_text(CS)
    (tmp_path / "CounterTests.cs").write_text(TS)
    r = learning.register("thing", "Thing", "Counts", [str(tmp_path / "Counter.cs")], [str(tmp_path / "CounterTests.cs")])
    assert all(c["ok"] for c in r["checks"]) and r["engine_free"]
    with pytest.raises(StudioError) as e:
        learning.promote("thing", "me")
    assert e.value.code == "NOT_VALIDATED"
    (tmp_path / "Counter.cs").write_text(CS.replace("AIGameStudio.Thing", "Game"))
    bad = learning.register("thing", "Thing", "Counts", [str(tmp_path / "Counter.cs")], [str(tmp_path / "CounterTests.cs")])
    assert [c["check"] for c in bad["checks"] if not c["ok"]][:2] == ["프로젝트 의존 없음", "공용 네임스페이스"]


def test_code_index_and_impact(game):
    cb = Codebase(game)
    assert cb.find("IncrementalSession")
    imp = cb.impact(["Assets/Game/Scripts/IncrementalSession.cs"])
    assert "IncrementalHud.cs" in json.dumps(imp)
    assert not [f for f in review(cb)["findings"] if f["level"] == "error"]


def test_compile_log_parsing():
    log = "Assets\\Game\\Scripts\\A.cs(12,5): error CS0246: The type or namespace name 'Foo' could not be found\nAssets/B.cs(1,1): warning CS0168: unused"
    d = unity.parse_log(log)
    assert [(x.level, x.code, x.line) for x in d] == [("error", "CS0246", 12), ("warning", "CS0168", 1)]


def test_zero_tests_is_not_a_pass(tmp_path, monkeypatch, game):
    from types import SimpleNamespace as N

    def fake(p, args, name, timeout=0):
        open(args[args.index("-testResults") + 1], "w").write("<test-run/>")
        return N(log="", log_file="", seconds=0, exit_code=0)
    monkeypatch.setattr(unity, "batch", fake)
    monkeypatch.setattr(unity, "LOGS", tmp_path)
    assert unity.run_tests(game, "EditMode")["ok"] is False


def test_ios_is_reported_as_blocked(game, tmp_path):
    with pytest.raises(StudioError) as e:
        unity.build(game, "ios", tmp_path)
    assert e.value.code == "PLATFORM_BLOCKED"
