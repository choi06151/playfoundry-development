"""The loop from one sentence to a scene, with SCRIPTED agents and stand-ins for Blender and Unreal. It proves order, limits and recovery, not that the scenes look good."""
import copy
import json
import struct
import zlib
from pathlib import Path

import pytest

from devstudio import projects
from devstudio.adapters import studios
from devstudio.agents.runtime import Budget, ClaudeCli, Scripted, Team
from devstudio.pipeline import look, scene
from devstudio.util import KITS, StudioError, write_json

HOME = studios.root_of("world") / "Templates" / "SceneFormat"
pytestmark = pytest.mark.skipif(not (HOME / "Scenes" / "every_part.json").exists(), reason="World Studio is not installed")


def files(**theme):
    layout = json.loads((HOME / "Scenes" / "every_part.json").read_text(encoding="utf-8"))
    t = json.loads((HOME / "Themes" / "every_part.json").read_text(encoding="utf-8"))
    layout.update(name="old_abbey", theme="abbey")
    plan = {k: "x" for k in ("subject", "light", "depth", "middle_scale", "story")}
    return {"plan": plan, "layout": layout, "theme": {**t, "name": "abbey", **theme}, "idea": "an abbey", "unmet": ["a bell"]}


def critique(n, **over):
    return {**{k: n for k in scene.POINTS}, "good": ["light"], "problems": [{"view": "player", "severity": "major", "what": f"flat at {n}", "fix": "more depth"}], **over}


@pytest.fixture
def stage(tmp_path, monkeypatch, store):
    """run(artist answers, critic answers): each list gives one answer per call, the last one repeats."""
    monkeypatch.setattr(projects, "PROJECTS", tmp_path / "Projects")
    monkeypatch.setattr(scene, "OUTPUT", tmp_path / "out")
    t = files()["theme"]
    names = {"textures": {m: "" for m in t["materials"].values()}, "atlases": {}, "models": {m: "" for g in t["models"].values() for m in g}}
    names["atlases"] = names["textures"]
    monkeypatch.setattr(scene, "catalogue", lambda: names)
    monkeypatch.setattr(scene, "_copied", lambda layout, example: layout["seed"] == 99)          # the scripted artist does hand in the example
    advice = []
    monkeypatch.setattr(scene, "_advice", lambda checker, x: advice)
    monkeypatch.setattr(scene.studios, "blender", lambda: Path("blender"))
    monkeypatch.setattr(scene.unreal, "editor", lambda: Path("editor"))
    seen = {"built": [], "prompts": [], "images": [], "created": [], "advice": advice}

    def create(pid, title=None):
        seen["created"].append(pid)
        p = tmp_path / "Projects" / pid
        p.mkdir(parents=True)
        (p / "x.uproject").write_text("{}")
        write_json(p / "devstudio.json", {"project_id": pid, "engine": "unreal", "kit": scene.unreal.KIT})
    monkeypatch.setattr(scene.unreal, "create", create)
    monkeypatch.setattr(scene.unreal, "setup_project", lambda p: {})
    fail = []

    def build(p, level, quality, detail):
        if fail:
            raise fail.pop(0)
        x = json.loads(Path(level).read_text(encoding="utf-8"))
        assert quality == "scan" and (Path(level).parents[1] / "Themes" / f"{x['theme']}.json").exists()
        seen["built"].append((x["seed"], detail))
        write_json(tmp_path / "out" / p.name / "level" / x["name"] / "scene.json", {"views": x["views"]})
        return {"level": "/Game/Old_Abbey", "scene": {}, "warnings": [], "credits": "c"}
    monkeypatch.setattr(scene.studios, "integrate_level", build)

    def pictures(p, level, views, folder):
        folder.mkdir(parents=True, exist_ok=True)
        out = {}
        for n in ("player", *views):
            (folder / f"{n}.png").write_bytes(f"{folder}{n}{len(seen['built'])}".encode())
            out[n] = str(folder / f"{n}.png")
        return {"pictures": out, "fps": 60, "errors": [], "log": "l"}
    monkeypatch.setattr(scene.unreal, "pictures", pictures)

    def run(artist, critic, rounds=3, target=8.0, errors=(), jid=None, **budget):
        fail[:] = errors
        left = {"SceneFiles": list(artist), "Critique": list(critic)}

        def answer(system, prompt, schema):
            q = left[schema["title"]]
            seen["prompts"].append((schema["title"], prompt))
            return copy.deepcopy(q.pop(0) if len(q) > 1 else q[0])

        class Eyes(Scripted):
            def ask(self, *a, images=()):
                seen["images"].append(len(images))
                return super().ask(*a)
        seen["jid"] = jid or store.start_job("make_scene", "abbey", {})
        team = Team(store, Eyes(answer), Budget(**{"max_calls": 20, "max_usd": 1, "max_seconds": 600, **budget}), seen["jid"])
        return scene.make_scene(store, seen["jid"], "abbey", "an abbey after rain", team, rounds, target, build=False)
    return run, seen


def seeded(n):
    x = files()
    x["layout"]["seed"] = n
    return x


def test_good_enough_ends_the_loop(stage):
    run, seen = stage
    r = run([seeded(1), seeded(2), seeded(3)], [critique(5), critique(9)])
    assert r["ok"] and r["reached"] and r["score"] == 9 and r["stopped_by"] == "target" and r["best_round"] == 2 and r["unmet"] == ["a bell"] and any("unmet" in w for w in r["warnings"])
    assert seen["built"] == [(1, 2), (2, 2), (2, 1)] and seen["created"] == ["abbey"]          # drafts, then the best one in full detail
    assert seen["images"][0] == 0 and seen["images"][1] > 3 and "flat at 5" in seen["prompts"][2][1] and "an abbey after rain" in seen["prompts"][1][1]


def test_a_worse_round_does_not_win(stage):
    run, seen = stage
    r = run([seeded(1), seeded(2), seeded(3)], [critique(7), critique(4), critique(6)])
    assert not r["reached"] and r["score"] == 7 and r["best_round"] == 1 and r["stopped_by"] == "rounds" and seen["built"][-1] == (1, 1)
    last = seen["prompts"][4][1]
    assert "worse_attempt" in last and "flat at 4" in last and '"seed": 1,' in last and '"seed": 2,' not in last


def test_one_hole_is_not_hidden_by_good_light():
    assert scene.score(scene.Critique(**critique(9, flaws=2))) == 4 and scene.score(scene.Critique(**critique(7))) == 7


def test_a_blocker_keeps_the_score_down():
    c = critique(9, problems=[{"view": "hero", "severity": "blocker", "what": "a hole in the ground", "fix": "close it"}])
    assert scene.score(scene.Critique(**c)) == 6


def test_advice_is_given_once_and_before_the_first_build(stage):
    run, seen = stage
    seen["advice"].append("the wall is bare")
    r = run([seeded(1), seeded(2), seeded(3)], [critique(5), critique(9)])
    assert seen["built"] == [(2, 2), (3, 2), (3, 1)] and "advice, not a mistake" in seen["prompts"][1][1]          # what comes back is built, followed or not
    assert "<studio_notes>" in seen["prompts"][3][1] and "the wall is bare" in seen["prompts"][3][1] and r["studio_notes"] == ["the wall is bare"]


def test_the_place_of_the_example_is_refused(stage):
    run, seen = stage
    assert run([seeded(99), seeded(2)], [critique(9)])["ok"] and "parts of the format example" in seen["prompts"][1][1] and seen["built"][0] == (2, 2)


def test_what_counts_as_a_copy():
    a = files()["layout"]
    b = copy.deepcopy(a)
    for p in b["parts"]:
        p["height" if "height" in p else "z"] = 1.234
    assert scene._copied(a, files()["layout"]) and not scene._copied(b, files()["layout"])


def test_world_studio_gives_advice():
    x = files()
    x["theme"]["look"]["wall"].pop("Stain")
    found = scene._advice(scene._checker(), scene.SceneFiles(**x))
    assert any("Stain" in x for x in found)


def png(colours, w=64, h=64):
    """A picture with one colour per quarter; every row uses another filter of the format."""
    raw, up = b"", bytes(w * 3)
    for y in range(h):
        row = b"".join(bytes(colours[(y >= h // 2) * 2 + (x >= w // 2)]) for x in range(w))
        kind, out = y % 5, bytearray(row)
        for i in range(w * 3):
            a, u, c = row[i - 3] if i > 2 else 0, up[i], up[i - 3] if i > 2 else 0
            near = min((a, u, c), key=lambda v: abs(a + u - c - v))
            out[i] = (row[i] - (0, a, u, (a + u) // 2, near)[kind]) & 255
        raw, up = raw + bytes([kind]) + bytes(out), row
    part = lambda k, d: struct.pack(">I", len(d)) + k + d + struct.pack(">I", zlib.crc32(k + d))
    return b"\x89PNG\r\n\x1a\n" + part(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + part(b"IDAT", zlib.compress(raw)) + part(b"IEND", b"")


def test_the_picture_is_measured(tmp_path):
    good, grey = [(5, 6, 8), (30, 34, 40), (40, 44, 50), (250, 190, 120)], [(110, 115, 120), (120, 125, 130), (130, 135, 140), (140, 145, 150)]
    for n, c in {"good": good, "grey": grey, "hero": grey, "hero_later": grey}.items():
        (tmp_path / f"{n}.png").write_bytes(png(c))
    (tmp_path / "torn.png").write_bytes(png(good)[:90])
    cells = look.cells(tmp_path / "good.png")
    assert len(cells) == 16 and cells[0] == pytest.approx([v / 255 for v in good[0]]) and cells[-1] == pytest.approx([v / 255 for v in good[3]])
    r = look.judge({n: str(tmp_path / f"{n}.png") for n in ("good", "torn")}, "good")
    assert list(r["numbers"]) == ["good"] and r["notes"] == []                                  # a picture that cannot be read is left out, not guessed
    said = " ".join(look.judge({n: str(tmp_path / f"{n}.png") for n in ("hero", "hero_later")}, "hero")["notes"])
    assert all(x in said for x in ("nothing is dark", "flat light", "nothing pulls the eye", "almost nothing moved"))


def test_a_failed_build_goes_back_to_the_artist(stage):
    run, seen = stage
    r = run([seeded(1), seeded(2)], [critique(9)], errors=[StudioError("BLENDER_FAILED", "wall too thin", "tool_failure", tail="line 5")])
    assert r["best_round"] == 2 and r["history"][0]["error"] == "wall too thin" and "line 5" in seen["prompts"][1][1]


def test_an_engine_problem_is_not_the_artists_fault(stage):
    run, seen = stage
    with pytest.raises(StudioError) as e:
        run([seeded(1)], [critique(9)], errors=[StudioError("SCANS_FAILED", "no network", "tool_failure")])
    assert e.value.code == "SCANS_FAILED" and len(seen["prompts"]) == 1


def test_no_round_builds(stage):
    run, _ = stage
    with pytest.raises(StudioError) as e:
        run([seeded(1), seeded(2)], [critique(9)], rounds=2, errors=[StudioError("BLENDER_FAILED", "x", "tool_failure") for _ in range(2)])
    assert e.value.code == "SCENE_FAILED"


def test_the_budget_ends_the_loop_but_keeps_the_scene(stage):
    run, seen = stage
    r = run([seeded(1), seeded(2)], [critique(5)], max_calls=3)
    assert r["stopped_by"] == "BUDGET_EXHAUSTED" and r["score"] == 5 and seen["built"][-1] == (1, 1)


def test_a_resumed_job_pays_and_builds_nothing_twice(stage):
    run, seen = stage
    run([seeded(1), seeded(2)], [critique(5), critique(9)])
    n = len(seen["prompts"]), len(seen["built"])
    assert run([seeded(8)], [critique(1)], jid=seen["jid"])["score"] == 9 and (len(seen["prompts"]), len(seen["built"])) == n


@pytest.mark.parametrize(("change", "why"), [
    (lambda x: x["theme"]["materials"].update({next(iter(x["theme"]["materials"])): "made_up_scan"}), "made_up_scan"),
    (lambda x: x["layout"].update(theme="other"), "must be the name"),
    (lambda x: x["theme"].update(name="../evil"), "only have letters"),
    (lambda x: x["layout"].update(name="../../evil"), ""),
    (lambda x: x["layout"].update(parts="none"), ""),
    (lambda x: x["layout"].update(views={"a": x["layout"]["views"]["hero"]}), "3 to 8 views"),
])
def test_wrong_files_are_refused_before_a_build(stage, change, why):
    run, seen = stage
    bad = seeded(1)
    change(bad)
    r = run([bad, seeded(2)], [critique(9)])
    assert r["ok"] and seen["built"] == [(2, 2), (2, 1)] and "refused by a check" in seen["prompts"][1][1] and why in seen["prompts"][1][1]


def test_a_level_is_found_in_the_project(tmp_path):
    f = tmp_path / "Specs" / "Scenes" / "salt_mine.json"
    write_json(f, {})
    assert studios.scene_layouts(tmp_path) == {"salt_mine": f} and studios.scene_layouts(tmp_path / "none") == {}


def test_pictures_travel_in_the_message(tmp_path, monkeypatch):
    got = {}

    def run(args, input, **k):
        got.update(args=args, message=json.loads(input))
        lines = [{"type": "system"}, {"type": "result", "structured_output": {"n": 1}, "total_cost_usd": 0.1, "usage": {}}]
        return type("P", (), {"stdout": "\n".join(map(json.dumps, lines)).encode(), "stderr": b"", "returncode": 0})
    monkeypatch.setattr("devstudio.agents.runtime.subprocess.run", run)
    (tmp_path / "a.png").write_bytes(b"abc")
    c = ClaudeCli("opus")
    c.exe = "claude"
    assert c.ask("s", "look", {}, 5, 1, images=[tmp_path / "a.png"]).data == {"n": 1}
    content = got["message"]["message"]["content"]
    assert [b["type"] for b in content] == ["image", "text"] and content[0]["source"]["data"] == "YWJj" and "stream-json" in got["args"] and got["args"][got["args"].index("--tools") + 1] == ""


def test_the_camera_list(tmp_path, monkeypatch):
    u, cmds = scene.unreal, []
    monkeypatch.setattr(u, "editor", lambda: Path("UnrealEditor.exe"))
    monkeypatch.setattr(u, "project_file", lambda p: Path("x.uproject"))
    monkeypatch.setattr(u, "LOGS", tmp_path / "logs")
    monkeypatch.setattr(u.time, "sleep", lambda s: None)

    class Game:
        pid = 1

        def __init__(self, cmd, **k):
            cmds.append(cmd)
            for i in range(4):
                (tmp_path / "p" / f"shot_v{i}.png").write_bytes(b"x")
            (tmp_path / "p" / "shot.png").write_bytes(b"x")
            (tmp_path / "p" / "shot.json").write_text('{"fps": 50.5}')

        def poll(self):
            return 0
    monkeypatch.setattr(u.subprocess, "Popen", Game)
    v = {"at": [1, 2, 3], "to": [4, 5, 6], "fov": 70}
    r = u.pictures(tmp_path, "/Game/L", {"hero": v, "side": v}, tmp_path / "p")
    assert list(r["pictures"]) == ["player", "side", "hero", "hero_later"] and r["fps"] == 50.5 and "v0,100,200,300,400,500,600,70;v1," in cmds[0]
    with pytest.raises(StudioError):
        u.pictures(tmp_path, "/Game/L", {"hero": v, "side": v, "back": v}, tmp_path / "p")
