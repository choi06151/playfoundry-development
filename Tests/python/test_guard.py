"""What agent-written files must not be able to do."""
from types import SimpleNamespace as N

import pytest

from devstudio import projects
from devstudio.pipeline import guard
from devstudio.util import StudioError, inside, redact

S = "Assets/Game/Scripts/"


@pytest.mark.parametrize("path", ["../evil.cs", "Assets/Game/Scripts/../../../x.cs", "C:/Windows/x.cs", "/etc/x.cs", "Assets/Editor/X.cs", "Assets/Game/Scripts/x.dll", "Assets\\Game\\Scripts\\..\\..\\x.cs", "Assets/Game/ScriptsEvil/a b.cs"])
def test_paths_outside_the_task_are_refused(path):
    assert guard.check_path(path, [S], (".cs", ".json"))


def test_allowed_path():
    assert guard.check_path(S + "A.cs", [S], (".cs",)) is None


@pytest.mark.parametrize("code", ["System.Diagnostics.Process.Start(\"cmd\");", "[DllImport(\"kernel32\")] static extern void X();", "new UnityWebRequest(\"http://x\");", "System.IO.File.Delete(\"x\");", "Application.OpenURL(\"http://x\");", "UnityEditor.AssetDatabase.Refresh();", "Environment.GetEnvironmentVariable(\"KEY\");"])
def test_dangerous_calls_are_refused(code):
    assert guard.check_code(S + "A.cs", f"class A {{ void F() {{ {code} }} }}")


def test_nothing_is_written_when_one_file_is_bad(game):
    ok, bad = N(path=S + "Good.cs", content="namespace Game { public sealed class Good { } }"), N(path="../bad.cs", content="")
    written, problems = guard.apply(game, [ok, bad], [], [S])
    assert not written and problems and not (game / ok.path).exists()


def test_edit_needs_exactly_one_match(game):
    f = S + "IncrementalView.cs"
    _, p = guard.apply(game, [], [N(path=f, old="private", new="public")], [S])
    assert "번 나온다" in p[0]
    w, p = guard.apply(game, [], [N(path=f, old="public sealed class IncrementalView", new="public sealed class  IncrementalView")], [S])
    assert w == [f] and not p


def test_weakened_tests_are_found():
    a = "[Test] public void A() { Assert.AreEqual(1, x); Assert.IsTrue(y); }\n[Test] public void B() { Assert.IsTrue(z); }"
    assert not guard.weakened(a, a.replace("1, x", "2, x"))
    assert guard.weakened(a, a.replace("Assert.IsTrue(y);", ""))
    assert guard.weakened(a, a.split("\n")[0])
    assert guard.weakened(a, a.replace("[Test] public void B", "[Test][Ignore(\"x\")] public void B"))
    assert guard.weakened(a, a.replace("Assert.IsTrue(y);", "// Assert.IsTrue(y);"))


def test_snapshot_restores_everything(game, tmp_path):
    f = game / S / "IncrementalView.cs"
    before = f.read_bytes()
    s = guard.Snapshot(game, tmp_path / "snap")
    f.write_text("broken")
    (game / S / "New.cs").write_text("x")
    (game / S / "IncrementalHud.cs").unlink()
    assert set(s.changes().values()) == {"modified", "added", "deleted"}
    s.restore()
    assert f.read_bytes() == before and not (game / S / "New.cs").exists() and not s.changes()


def test_projects_of_the_user_are_read_only(tmp_path, game):
    other = tmp_path / "MyGame"
    (other / "ProjectSettings").mkdir(parents=True)
    with pytest.raises(StudioError) as e:
        projects.writable(other)
    assert e.value.code == "EXTERNAL_PROJECT"
    with pytest.raises(StudioError):
        projects.install(other, ["combat"])
    with pytest.raises(StudioError):
        projects.clean(other)


def test_inside_and_redact(tmp_path):
    with pytest.raises(StudioError):
        inside(tmp_path / "a" / ".." / ".." / "x", tmp_path)
    t = redact('api_key="abcdef123456" sk-ant-REDACTED token: hunter2hunter2 plain text')
    assert "abcdef123456" not in t and "sk-abc" not in t and "hunter2" not in t and "plain text" in t
