"""The workflow around agents, with SCRIPTED answers and a FAKE engine. It proves limits and recovery, not that agents write good code; the real run is recorded in Docs/STATUS.md."""
import json

import pytest

from devstudio.agents.runtime import Budget, Scripted, Team, load_roles
from devstudio.pipeline import implement
from devstudio.pipeline.implement import implement_feature
from devstudio.pipeline.spec import FeatureSpec
from devstudio.util import StudioError
from pydantic import BaseModel

S, T = "Assets/Game/Scripts/", "Assets/Game/Tests/PlayMode/"
FEATURE = FeatureSpec(id="boost", title="Boost", rules=["damage doubles"], acceptance=[{"id": "a1", "then": "damage is 2"}])
GOOD = "namespace Game { public sealed class Boost { public int Damage => 2; } }"
TEST = "using NUnit.Framework;\nnamespace Game.Tests { public sealed class Feature_Boost_Tests { [Test] public void A1() { Assert.AreEqual(2, new Boost().Damage); } } }"


class Answer(BaseModel):
    n: int


def engine(monkeypatch, *results):
    """Each entry is what one engine run says; the last one repeats."""
    left = list(results)

    def run(p, mode, filter_=None):
        r = left.pop(0) if len(left) > 1 else left[0]
        cases = [{"name": "T.A1", "result": "Passed" if r else "Failed", "message": "" if r else "expected 2", "stack": "", "output": "", "seconds": 0}]
        return {"ok": bool(r), "total": 1, "passed": int(bool(r)), "failed": int(not r), "cases": cases, "seconds": 0, "report": "fake", "mode": mode}
    monkeypatch.setattr(implement.unity, "run_tests", run)
    monkeypatch.setattr(implement.projects, "assemble_scenes", lambda *a, **k: [])


def crew(store, over=None, **budget):
    asked = []

    def fn(system, prompt, schema):
        t = schema["title"]
        asked.append(t)
        if over and t in over:
            return over[t](prompt)
        return {"Implementation": {"coverage": [{"rule": "1", "status": "implemented", "where": "Boost"}], "files": [{"path": S + "Boost.cs", "content": GOOD}]}, "TestFile": {"path": T + "Feature_Boost_Tests.cs", "content": TEST, "covers": ["a1"]},
                "Repair": {"cause": "typo", "files": [{"path": S + "Boost.cs", "content": GOOD + "\n"}]}, "CodeReview": {"verdict": "approve", "summary": "ok"}}[t]
    jid = store.start_job("test", "game", {})
    return Team(store, Scripted(fn), Budget(**{"max_calls": 20, "max_usd": 1, "max_seconds": 600, **budget}), jid), asked, jid


def test_roles_have_no_tools_that_write():
    r = load_roles()
    assert {"technical-director", "gameplay-programmer", "test-engineer", "code-review"} <= set(r)


def test_success_records_who_did_what(game, store, monkeypatch):
    engine(monkeypatch, True)
    team, asked, jid = crew(store)
    out = implement_feature(game, FEATURE, store, team, jid)
    assert out["status"] == "done" and out["provider"] == "scripted" and asked == ["Implementation", "TestFile", "CodeReview"]
    assert out["changed_files"] == {S + "Boost.cs": "added", T + "Feature_Boost_Tests.cs": "added"}
    assert {c["role"] for c in store.calls(jid)} == {"gameplay-programmer", "test-engineer", "code-review"}


def test_repair_then_green(game, store, monkeypatch):
    engine(monkeypatch, False, True)
    team, asked, jid = crew(store)
    assert implement_feature(game, FEATURE, store, team, jid)["status"] == "done" and asked.count("Repair") == 1


def test_endless_failure_stops_and_restores(game, store, monkeypatch):
    engine(monkeypatch, False)
    before = {f: f.read_bytes() for f in game.rglob("*.cs")}
    n = iter(range(100))
    team, asked, jid = crew(store, {"Repair": lambda p: {"cause": "?", "files": [{"path": S + "Boost.cs", "content": GOOD + f"\n// {next(n)}"}]}})
    with pytest.raises(StudioError) as e:
        implement_feature(game, FEATURE, store, team, jid)
    assert e.value.code in ("REPAIR_STUCK", "REPAIR_LIMIT") and asked.count("Repair") <= 3
    assert {f: f.read_bytes() for f in game.rglob("*.cs")} == before


def test_repair_cannot_touch_tests(game, store, monkeypatch):
    engine(monkeypatch, False)
    team, _, jid = crew(store, {"Repair": lambda p: {"cause": "x", "files": [{"path": T + "Feature_Boost_Tests.cs", "content": "// gone"}]}})
    with pytest.raises(StudioError) as e:
        implement_feature(game, FEATURE, store, team, jid)
    assert e.value.code == "CODE_REFUSED"


def test_dangerous_code_never_reaches_the_project(game, store, monkeypatch):
    engine(monkeypatch, True)
    team, _, jid = crew(store, {"Implementation": lambda p: {"coverage": [{"rule": "1", "status": "implemented", "where": "x"}], "files": [{"path": S + "Boost.cs", "content": "class X { void F() { System.Diagnostics.Process.Start(\"cmd\"); } }"}]}})
    with pytest.raises(StudioError):
        implement_feature(game, FEATURE, store, team, jid)
    assert not (game / S / "Boost.cs").exists()


def test_uncovered_acceptance_is_refused(game, store, monkeypatch):
    engine(monkeypatch, True)
    team, _, jid = crew(store, {"TestFile": lambda p: {"path": T + "Feature_Boost_Tests.cs", "content": TEST, "covers": []}})
    with pytest.raises(StudioError) as e:
        implement_feature(game, FEATURE, store, team, jid)
    assert e.value.code == "TESTS_REFUSED"


def test_changed_rules_need_a_person(game, store, monkeypatch):
    engine(monkeypatch, True)
    team, _, jid = crew(store, {"CodeReview": lambda p: {"verdict": "changes_needed", "summary": "x", "rules_changed": ["damage triples"]}})
    assert implement_feature(game, FEATURE, store, team, jid)["status"] == "needs_review"


def test_budget_stops_and_resume_does_not_pay_twice(game, store, monkeypatch):
    engine(monkeypatch, True)
    team, asked, jid = crew(store, max_calls=2)
    with pytest.raises(StudioError) as e:
        implement_feature(game, FEATURE, store, team, jid)
    assert e.value.code == "BUDGET_EXHAUSTED" and not (game / S / "Boost.cs").exists()
    team2 = Team(store, team.provider, Budget(max_calls=2, max_usd=1, max_seconds=600), jid)
    out = implement_feature(game, FEATURE, store, team2, jid)
    assert out["status"] == "done" and team2.budget.calls == 1 and asked == ["Implementation", "TestFile", "CodeReview"]


def test_bad_answers_are_retried_with_the_reason(store):
    seen = []

    def fn(system, prompt, schema):
        seen.append(prompt)
        return {"n": 3} if len(seen) > 1 else {"m": 1}
    team = Team(store, Scripted(fn), Budget(), None)
    assert team.call("code-review", "count", Answer).n == 3 and "refused" in seen[1]
    with pytest.raises(StudioError) as e:
        Team(store, Scripted(lambda *a: {}), Budget(), None).call("code-review", "count", Answer)
    assert e.value.code == "AGENT_BAD_OUTPUT"


def test_agents_see_only_proven_knowledge():
    from devstudio.knowledge import all_entries, brief
    text = brief(["unity", "testing", "movement", "webgl"], 100)
    assert not any(x["title"] in text for x in all_entries() if x["verification_status"] == "candidate")
    json.dumps(text)
