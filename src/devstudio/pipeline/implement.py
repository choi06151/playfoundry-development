"""One feature from specification to reviewed, tested code. Author, tester and reviewer are separate agent processes. The project is restored when the feature cannot be finished."""
from __future__ import annotations

import json
from pathlib import Path
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, Field

from .. import projects
from ..agents.runtime import Team
from ..codebase import Codebase
from ..engines import unity
from ..review import review
from ..store import Store
from ..util import WORKSPACE, StudioError, config, digest
from . import guard
from .spec import FeatureSpec, role_for

SCRIPTS, DATA, TESTS, SPECS = "Assets/Game/Scripts/", "Assets/Game/Data/", "Assets/Game/Tests/PlayMode/", "Specs/"


class M(BaseModel):
    model_config = ConfigDict(extra="forbid")


class FileOut(M):
    path: str
    content: str


class EditOut(M):
    path: str
    old: str = Field(description="Exact text that occurs once in the current file")
    new: str


class RuleCoverage(M):
    rule: str = Field(description="number or first words of the rule")
    status: Literal["already_done", "implemented", "not_possible"]
    where: str = Field(description="file and member")


class Implementation(M):
    coverage: list[RuleCoverage] = Field(min_length=1)
    files: list[FileOut] = Field(default_factory=list, description="new files, or whole files when most lines change")
    edits: list[EditOut] = Field(default_factory=list, description="small changes to existing files")
    assumptions: list[str] = Field(default_factory=list, description="technical defaults that you chose")
    change_requests: list[str] = Field(default_factory=list, description="only when a game rule is contradictory or impossible; never change the rule yourself")
    notes_for_tester: str = Field("", description="public members and scene objects that a test can use")


class TestFile(M):
    path: str
    content: str
    covers: list[str] = Field(description="acceptance ids")
    untestable: list[str] = Field(default_factory=list, description="acceptance id: reason, when only a person can judge it")


class Repair(M):
    cause: str
    test_is_wrong: bool = Field(False, description="true when the code follows the specification and the test does not")
    argument: str = ""
    files: list[FileOut] = Field(default_factory=list)
    edits: list[EditOut] = Field(default_factory=list)


class Finding(M):
    severity: Literal["blocker", "major", "minor"]
    file: str
    line: int = 0
    problem: str
    failure: str = Field(description="what a player or developer would see go wrong, concretely")
    suggestion: str


class CodeReview(M):
    findings: list[Finding] = Field(default_factory=list)
    rules_changed: list[str] = Field(default_factory=list, description="game rules that the code implements differently from the specification")
    verdict: Literal["approve", "changes_needed"]
    summary: str


def _feature_text(f: FeatureSpec) -> str:
    out = [f"<feature id=\"{f.id}\" kind=\"{f.kind}\">", f"title: {f.title}", f.description, "rules:"] + [f"{i}. {r}" for i, r in enumerate(f.rules, 1)]
    for name, xs in (("edge cases", f.edge_cases), ("data and balance", f.data), ("ui", f.ui)):
        if xs:
            out += [f"{name}:"] + [f"- {x}" for x in xs]
    return "\n".join(out + ["acceptance criteria:"] + [f"- [{a.id}] given {a.given}; when {a.when}; then {a.then}" for a in f.acceptance] + ["</feature>"])


def _files(p: Path, *folders: str, limit: int = 70_000) -> str:
    out, size = [], 0
    for folder in folders:
        for f in sorted((p / folder).rglob("*")):
            if f.suffix not in (".cs", ".json", ".asmdef") or not f.is_file():
                continue
            t, rel = f.read_text(encoding="utf-8-sig"), f.relative_to(p).as_posix()
            size += len(t)
            out.append(f"==== {rel}\n{t if size < limit else '(left out: the task is already long)'}")
    return "\n".join(out)


def _project_text(p: Path) -> str:
    cb = Codebase(p)
    return f"<framework_api>\n{cb.api()}\n</framework_api>\n<project_files>\n{_files(p, SCRIPTS, DATA, SPECS)}\n==== assembly\n{(p / SCRIPTS / 'Game.asmdef').read_text(encoding='utf-8')}\n</project_files>"


class Run:
    """Keeps what happened, for the result, the log and a later resume."""

    def __init__(self, p: Path, feature: FeatureSpec, team: Team, store: Store, job_id: str):
        self.p, self.f, self.team, self.store, self.job = p, feature, team, store, job_id
        self.log: list[dict[str, Any]] = []
        self.max_repairs = config().get("budget", {}).get("max_repairs", 3)

    def note(self, step: str, **k: Any) -> None:
        self.log.append({"step": step, **k})
        self.store.update_job(self.job, progress=f"{self.f.id}: {step}")

    # --- agents that write ------------------------------------------------------------------------------------------
    def write(self, role: str, task: str, model: type[BaseModel], key: str, allowed: list[str], protect: tuple[str, ...] = ()) -> Any:
        """Ask, then check and write. A refusal goes back to the same agent once, with the reasons."""
        prompt = task
        for n in range(2):
            out = self.team.call(role, prompt, model, key=f"{self.f.id}:{key}:{n}")
            written, problems = guard.apply(self.p, out.files, out.edits, allowed, protect=protect)
            if not problems:
                self.note(key, agent=role, written=written)
                return out
            self.note(f"{key} refused", agent=role, problems=problems[:10])
            prompt = f"{task}\n\n---\nNothing was written, because the studio refused your answer. Send the complete answer again.\n" + "\n".join(f"- {x}" for x in problems[:20]) + f"\nYour answer: {out.model_dump_json()[:60000]}"
        raise StudioError("CODE_REFUSED", f"{role}의 코드가 안전 검사를 두 번 통과하지 못했다: {problems[0]}", "tool_failure", problems=problems)

    def implement(self) -> Implementation:
        task = (f"{_project_text(self.p)}\n{_feature_text(self.f)}\n\nImplement this feature in the project above. First decide for every rule whether the project already does it; change only what is missing. "
                f"You may write {SCRIPTS}, {DATA} and {SPECS} only. Reuse framework types instead of writing your own version. A new component that must exist in the scene needs an entry in the scene file under {SPECS}; the studio rebuilds the scene from it.")
        return self.write(role_for(self.f.kind), task, Implementation, "implement", [SCRIPTS, DATA, SPECS])

    def write_tests(self, impl: Implementation) -> TestFile:
        name = "".join(w.capitalize() for w in self.f.id.replace("-", "_").split("_"))
        path = f"{TESTS}Feature_{name}_Tests.cs"
        task = (f"{_project_text(self.p)}\n<existing_tests>\n{_files(self.p, TESTS)}\n</existing_tests>\n{_feature_text(self.f)}\n<notes_from_author>\n{impl.notes_for_tester}\n</notes_from_author>\n\n"
                f"Write one PlayMode test file at {path} that checks the acceptance criteria, at least one test per criterion. Expected values come from the specification and the data files, not from what the code happens to return. "
                "Play the real scene the way the existing tests do, including their set-up and clean-up. Every wait needs a limit.")
        prompt = task
        for n in range(2):
            out = self.team.call("test-engineer", prompt, TestFile, key=f"{self.f.id}:tests:{n}")
            missing = {a.id for a in self.f.acceptance} - set(out.covers) - {u.split(":")[0].strip() for u in out.untestable}
            problems = [f"acceptance {m} is neither covered nor explained" for m in sorted(missing)]
            if out.path != path:
                problems.append(f"the path must be {path}")
            if not problems:
                _, problems = guard.apply(self.p, [FileOut(path=out.path, content=out.content)], [], [TESTS], (".cs",))
            if not problems and guard.asserts(out.content) < len(set(out.covers)):
                problems = ["fewer assertions than covered criteria"]
            if not problems:
                self.note("tests", agent="test-engineer", file=path, covers=out.covers, untestable=out.untestable)
                return out
            prompt = f"{task}\n\n---\nRefused:\n" + "\n".join(f"- {x}" for x in problems[:20]) + f"\nYour answer: {out.model_dump_json()[:60000]}"
        raise StudioError("TESTS_REFUSED", f"테스트가 검사를 통과하지 못했다: {problems[0]}", "tool_failure", problems=problems)

    # --- engine -----------------------------------------------------------------------------------------------------
    def check(self, specs_changed: bool) -> dict[str, Any]:
        """Real engine run: build the scene when its spec changed, compile, play all tests."""
        try:
            if specs_changed:
                projects.assemble_scenes(self.p)
            r = unity.run_tests(self.p, "PlayMode")
            bad = [c for c in r["cases"] if c["result"] != "Passed"]
            out = {"ok": r["ok"], "kind": "tests", "total": r["total"], "passed": r["passed"], "failed": [{k: c[k] for k in ("name", "message", "stack", "output")} for c in bad], "seconds": r["seconds"], "report": r["report"]}
        except StudioError as e:
            if e.code not in ("COMPILE_FAILED", "EDITOR_COMMAND_FAILED", "TESTS_DID_NOT_RUN"):
                raise
            out = {"ok": False, "kind": "compile" if e.code == "COMPILE_FAILED" else "scene" if e.code == "EDITOR_COMMAND_FAILED" else "run", "message": e.message, "errors": e.details.get("errors", []), "problems": e.details.get("problems", []), "tail": (e.details.get("tail") or "")[-800:]}
        self.note("engine check", **{k: v for k, v in out.items() if k in ("ok", "kind", "total", "passed", "message", "seconds")}, problems=[x.get("name") or f"{x.get('file')}:{x.get('line')} {x.get('code')} {x.get('message')}" for x in out.get("failed", out.get("errors", []))][:10])
        return out

    def repair(self, result: dict[str, Any], impl_role: str, test_path: str) -> dict[str, Any]:
        """Fix until green. Stops at the limit, or when the same failure survives a second, fresh look by another specialist."""
        seen: dict[str, int] = {}
        for n in range(self.max_repairs):
            sig = digest([result["kind"], sorted(f"{e['file']}{e['code']}{e['message']}" for e in result.get("errors", [])), sorted(c["name"] for c in result.get("failed", [])), result.get("message", "") if result["kind"] == "scene" else ""])
            seen[sig] = seen.get(sig, 0) + 1
            if seen[sig] > 2:
                raise StudioError("REPAIR_STUCK", "같은 오류가 접근을 바꾼 뒤에도 남았다", "tool_failure", result=result)
            in_tests = [e for e in result.get("errors", []) if e["file"].startswith(TESTS)]
            only_tests = bool(in_tests) and len(in_tests) == len(result["errors"])
            role = "test-engineer" if only_tests else "technical-director" if seen[sig] == 2 else impl_role
            why = "This failure came back after a repair. Question the approach, not only the line." if seen[sig] == 2 else ""
            task = (f"{_project_text(self.p)}\n<tests>\n{_files(self.p, TESTS)}\n</tests>\n{_feature_text(self.f)}\n<failure>\n{json.dumps(result, ensure_ascii=False)[:20000]}\n</failure>\n\nFind the cause and fix it with the smallest change. {why} "
                    + ("Only compile errors in the test file are yours: fix them without removing tests or assertions." if only_tests else f"You cannot change files under {TESTS}. If the code follows the specification and the test does not, set test_is_wrong and explain with the rule."))
            before = (self.p / test_path).read_text(encoding="utf-8")
            fix: Repair = self.write(role, task, Repair, f"repair{n + 1}", [TESTS] if only_tests else [SCRIPTS, DATA, SPECS])
            if only_tests and (w := guard.weakened(before, (self.p / test_path).read_text(encoding="utf-8"))):
                (self.p / test_path).write_text(before, encoding="utf-8", newline="\n")
                raise StudioError("TEST_WEAKENED", f"수정이 테스트를 약하게 만들었다: {w[0]}", "tool_failure", reasons=w)
            if fix.test_is_wrong:
                self.dispute(fix, result, test_path, n)
            result = self.check(any(x.path.startswith(SPECS) for x in [*fix.files, *fix.edits]) or result["kind"] == "scene")
            if result["ok"]:
                return result
        raise StudioError("REPAIR_LIMIT", f"{self.max_repairs}번 고쳐도 통과하지 못했다", "budget", result=result)

    def dispute(self, fix: Repair, result: dict[str, Any], test_path: str, n: int) -> None:
        """The author says the test is wrong. The tester decides, and may correct an expectation but not drop a check."""
        before = (self.p / test_path).read_text(encoding="utf-8")
        task = (f"{_project_text(self.p)}\n<your_test path=\"{test_path}\">\n{before}\n</your_test>\n{_feature_text(self.f)}\n<failure>\n{json.dumps(result, ensure_ascii=False)[:12000]}\n</failure>\n<author_claim>\n{fix.cause}\n{fix.argument}\n</author_claim>\n\n"
                "Judge the claim against the specification only. If it is right, correct the test without removing tests or assertions. If it is wrong, return no files and explain in `cause`.")
        self.write("test-engineer", task, Repair, f"dispute{n + 1}", [test_path])
        if w := guard.weakened(before, (self.p / test_path).read_text(encoding="utf-8")):
            (self.p / test_path).write_text(before, encoding="utf-8", newline="\n")
            self.note("test change refused", reasons=w)

    def code_review(self, changed: list[str]) -> CodeReview:
        static = [x for x in review(Codebase(self.p), only=changed)["findings"]]
        code = "\n".join(f"==== {c}\n{(self.p / c).read_text(encoding='utf-8')}" for c in changed if (self.p / c).exists() and c.endswith((".cs", ".json")))
        task = (f"{_feature_text(self.f)}\n<changed_files>\n{code}\n</changed_files>\n<other_files>\n{_files(self.p, SCRIPTS, limit=40000)}\n</other_files>\n<static_rules>\n{json.dumps(static, ensure_ascii=False)[:8000]}\n</static_rules>\n\nReview the changed files. All tests pass, so look for what tests miss.")
        out = self.team.call("code-review", task, CodeReview, key=f"{self.f.id}:review:{digest(code)}")
        self.note("review", agent="code-review", verdict=out.verdict, findings=[f"{x.severity} {x.file}:{x.line} {x.problem}" for x in out.findings], static=len(static))
        return out


def implement_feature(p: Path, feature: FeatureSpec, store: Store, team: Team, job_id: str) -> dict[str, Any]:
    projects.writable(p)
    if not (p / SCRIPTS).is_dir():
        raise StudioError("NO_GAME_CODE", "Assets/Game/Scripts가 없다. 키트로 만든 프로젝트에서 실행한다")
    run = Run(p, feature, team, store, job_id)
    snap = guard.Snapshot(p, WORKSPACE / "snapshots" / job_id / feature.id)
    try:
        impl = run.implement()
        changes = snap.changes()
        test = run.write_tests(impl)
        result = run.check(any(c.startswith(SPECS) for c in changes))
        role = role_for(feature.kind)
        if not result["ok"]:
            result = run.repair(result, role, test.path)
        changed = [c for c, how in snap.changes().items() if how != "deleted"]
        rev = run.code_review(changed)
        fixed_after_review = False
        blocking = [x for x in rev.findings if x.severity in ("blocker", "major")]
        if blocking or rev.rules_changed:
            task = (f"{_project_text(p)}\n{_feature_text(feature)}\n<review>\n{rev.model_dump_json()}\n</review>\n\nAn independent reviewer found this in your feature. Fix every finding that is real with the smallest change. For a finding that is not real, say why in `cause`.")
            fix = run.write(role, task, Repair, "after review", [SCRIPTS, DATA, SPECS])
            if fix.files or fix.edits:
                fixed_after_review = True
                result = run.check(any(x.path.startswith(SPECS) for x in [*fix.files, *fix.edits]))
                if not result["ok"]:
                    result = run.repair(result, role, test.path)
                rev = run.code_review([c for c, how in snap.changes().items() if how != "deleted"])
        open_ = [x.model_dump() for x in rev.findings if x.severity == "blocker"]
        changes = snap.changes()
        out = {"feature_id": feature.id, "status": "needs_review" if open_ or rev.rules_changed else "done", "coverage": [c.model_dump() for c in impl.coverage], "assumptions": impl.assumptions, "change_requests": impl.change_requests, "changed_files": changes,
               "tests": {"file": test.path, "covers": test.covers, "untestable": test.untestable, "total": result["total"], "passed": result["passed"], "engine": "real Unity PlayMode"}, "review": rev.model_dump(), "fixed_after_review": fixed_after_review, "log": run.log,
               "provider": team.provider.name}
        store.record(p.name, "feature", out["status"] == "done", out)
        return out
    except (StudioError, KeyboardInterrupt) as e:
        # The answers of the agents are stored, so a resumed job replays them on the restored project without paying again.
        failed, changes = WORKSPACE / "failed" / job_id / feature.id, snap.changes()
        for c, how in changes.items():
            if how != "deleted":
                (failed / c).parent.mkdir(parents=True, exist_ok=True)
                (failed / c).write_bytes((p / c).read_bytes())
        snap.restore()
        run.note("restored", kept_copy=str(failed), files=len(changes))
        if any(c.startswith(SPECS) for c in changes):
            projects.assemble_scenes(p)
        if isinstance(e, StudioError):
            e.details.update(log=run.log, kept_copy=str(failed))
            store.record(p.name, "feature", False, {"feature_id": feature.id, "status": "failed", "error": e.as_dict()})
        raise
