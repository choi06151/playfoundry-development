"""Receiving screens and sounds without Unity: formats, comparison, files and what is repeated after a rebuild. The Unity side is tested in the kits' play tests."""
import json
import re
import zipfile
from pathlib import Path

import pytest

from devstudio import ops, projects
from devstudio.adapters import presentation as pr
from devstudio.adapters import studios
from devstudio.interfaces import corejob
from devstudio.util import FRAMEWORK, KITS, StudioError, read_json, write_json

RECEIVING = [k for k, v in projects.kits().items() if "ui" in v["accepts"]]
CONTRACT = {
    "data": {"wallet.gold": {"type": "number", "used_by": ["hud"]}, "wallet.gem": {"type": "number", "used_by": ["hud", "shop"]}, "upgrade.tab": {"type": "text", "used_by": ["hud"]}, "settings.shake": {"type": "bool", "used_by": ["settings"]}, "upgrades": {"type": "list", "used_by": ["hud"]}},
    "lists": {"upgrades": {"fields": {"name": {}, "cost": {}, "sparkle": {}}, "used_by": ["hud"]}, "products": {"fields": {"name": {}}, "used_by": ["shop"]}},
    "commands": {"purchase_upgrade": {"used_by": ["hud"]}, "buy_product": {"used_by": ["shop"]}, "language": {"used_by": ["settings"]}}, "ui_state": {"upgrade.tab": ["laser"], "settings.music": []},
}
BUNDLE = {"project_id": "demo", "screens": [{"id": "main", "type": "hud", "tree": {"id": "root", "args": ["wallet.gold", "player.level"]}}, {"id": "shop", "type": "shop"}], "strings": {"stat.damage": ["피해", "Damage"], "stat.rate": ["속도", "Rate"]}, "data": {"upgrade": {"tab": "laser"}, "wallet": {"gold": 1284500}, "settings": {"music": 0.7, "shake": True}}}


@pytest.fixture
def other(tmp_path, monkeypatch):
    """Small stand-ins for both studios."""
    ui, audio = tmp_path / "ui", tmp_path / "audio"
    write_json(ui / "output/projects/demo/ui_spec.json", {"screens": [], "start_screen": "main", "ui_style": "x", "genre": "idle"})
    pack = ui / "EngineIntegration/Unity/com.uistudio.core"
    for f in ("package.json", "Runtime/UIRoot.cs", "Runtime/UIRoot.cs.meta", "Demo/Game.cs", "Demo.meta", "Tests/T.cs"):
        (pack / f).parent.mkdir(parents=True, exist_ok=True)
        (pack / f).write_text("x", encoding="utf-8")
    write_json(audio / "Output/demo/audio_event_manifest.json", {"events": [{"event_id": "combat.laser.fire"}, {"event_id": "reward.unlock"}]})
    write_json(audio / "Output/demo/Reports/license_manifest.json", {})
    (audio / "Output/demo/Engine").mkdir()
    monkeypatch.setenv("DEVSTUDIO_UI_ROOT", str(ui))
    monkeypatch.setenv("DEVSTUDIO_AUDIO_ROOT", str(audio))
    monkeypatch.setattr(pr, "OUTPUT", tmp_path / "Output")
    return tmp_path


@pytest.mark.parametrize("kit", RECEIVING)
def test_kit_says_what_it_sends(kit):
    k = projects.kits()[kit]
    root = Path(k["path"])
    m = read_json(root / "Assets/Game/Data/signals.json")
    code = "\n".join(f.read_text(encoding="utf-8") for f in (root / "Assets/Game/Scripts").glob("*.cs"))
    called = set(re.findall(r'"((?:combat|movement|reward|world)\.[a-z.]+)"', code)) - set(m["state"])
    assert called == set(m["cues"])                                                             # that they really happen is a play test
    assert set(re.findall(r'\bCommand\("(\w+)"', code)) == set(m["commands"])
    assert "signals" in k["modules"] and k["accepts"]["audio"]["scene"] == k["accepts"]["ui"]["scene"]
    scenes = [read_json(f) for f in (root / "Specs").glob("*.scene.json")]
    assert any(s["path"] == k["accepts"]["ui"]["scene"] and any(o["id"] == "signals" for o in s["objects"]) for s in scenes)
    assert all(c in pr.SUBSTITUTES or c in ("combat.boss.attack", "combat.boss.phase", "combat.player.death", "reward.defeat", "movement.dash") for c in m["cues"])


def test_screen_cues_are_those_of_the_link():
    code = (FRAMEWORK / "com.aigamestudio.signals/Runtime/UIStudio/UIStudioLink.cs").read_text(encoding="utf-8")
    assert set(re.findall(r'= "(ui\.[a-z.]+)"', code)) == set(pr.SCREEN_CUES)


def test_ui_spec_is_found_from_every_delivery(other, tmp_path):
    spec = tmp_path / "ui/output/projects/demo/ui_spec.json"
    beside = write_json(spec.parent / "unity_build.json", {"project_id": "demo", "ok": True})
    copied = write_json(tmp_path / "store/unity_build.json", {"project_id": "demo"})             # Core may keep a copy without its neighbours
    assert {pr.ui_spec(x) for x in ("demo", str(spec), str(spec.parent), str(beside), str(copied))} == {spec}
    with pytest.raises(StudioError, match="없다") as e:
        pr.ui_spec("nothing")
    assert e.value.details["known"] == ["demo"]
    with pytest.raises(StudioError) as e:
        pr.ui_spec(str(write_json(tmp_path / "store/other.json", {"a": 1})))
    assert e.value.code == "UI_FORMAT"


def test_gaps_between_ui_and_game_are_named():
    game = {"state": ["wallet.gold"], "reads": ["upgrade.amount"], "lists": [{"key": "upgrades", "fields": ["name", "cost"]}], "commands": ["purchase_upgrade"], "screens": ["hud", "result"], "texts": ["@stat.damage", "@stat.luck"]}
    out = "\n".join(pr.compare_ui(game, CONTRACT, BUNDLE))
    for word in ("wallet.gem", "sparkle", "products", "buy_product", "연다: result", "@stat.luck"):
        assert word in out
    for word in ("wallet.gold", "upgrade.tab", "settings", "language", "purchase_upgrade", "@stat.damage"):
        assert word not in out


def test_hud_shows_only_what_the_game_has_and_its_real_keys():
    def slot(k):
        return {"id": f"skill_{k}", "component": "skill_slot", "action": f"cmd:use_skill:skills.{k}", "children": [{"id": "cd", "bind": {"value": f"skills.{k}.cooldown"}}, {"id": "key", "children": [{"id": "value", "text": k.upper()}]}]}
    corner = [{"id": "hp", "component": "bar", "children": [{"id": "v", "args": ["player.hp"]}, {"id": "shield", "bind": {"value": "player.shield"}}]}, {"id": "potion", "children": [{"id": "n", "args": ["player.potions"]}]}, {"id": "minimap", "children": [{"id": "image"}]},
              {"id": "menu", "action": "modal:pause"}, {"id": "clock", "bind": {"text": "run.time|time"}}, {"id": "buffs", "list": "player.buffs", "item": {}}, {"id": "skills", "children": [slot("q"), slot("r")]}]
    bundle = {"screens": [{"type": "hud", "hash": "old", "tree": {"id": "root", "children": [{"id": "safe", "children": [{"id": "top_left", "children": corner}]}]}}, {"type": "shop", "hash": "old", "tree": {"id": "root", "bind": {"text": "shop.name"}}}]}
    game = {"state": ["player.hp", "run.time", "skills.q.cooldown"], "lists": [], "reads": [], "commands": ["use_skill"]}
    assert pr.fit_hud(bundle, game, set(), {"q": "LMB"}) == ["potion", "minimap", "buffs", "skill_r"]
    left = bundle["screens"][0]["tree"]["children"][0]["children"][0]["children"]
    assert [x["id"] for x in left] == ["hp", "menu", "clock", "skills"] and len(left[0]["children"]) == 2, "parts of a component stay"
    assert left[3]["children"][0]["children"][1]["children"][0]["text"] == "LMB"
    assert bundle["screens"][0]["hash"] != "old" and bundle["screens"][1]["hash"] == "old"


def test_install_ui_copies_the_package_and_keeps_examples_out(game, other, monkeypatch):
    calls, sent = [], []

    def job(capability, spec, folder, data):
        calls.append((capability, data))
        if capability.endswith("bind_ui_data"):
            return {"artifacts": [{"artifact_type": "ui-studio.data_contract", "file_path": str(write_json(folder / "c.json", CONTRACT))}]}
        m = read_json(game / "Packages/manifest.json")
        write_json(game / "Packages/manifest.json.uistudio-backup", m)
        m["dependencies"]["com.uistudio.core"] = "file:somewhere"
        write_json(game / "Packages/manifest.json", m)
        write_json(game / "Assets/UIStudio/Projects/demo/bundle.json", BUNDLE)
        return {"output": {"folder": "Assets/UIStudio/Projects/demo"}}
    monkeypatch.setattr(pr, "_ui_job", job)
    monkeypatch.setattr(pr, "essentials", lambda p: 0)
    monkeypatch.setattr(pr.unity, "commands", lambda p, cmds, label: sent.extend(cmds) or {"results": [{"output": {"scene": cmds[0]["scene"], "screens": ["main"], "start": "main", "problems": []}}], "seconds": 1, "log": ""})
    r = pr.integrate_ui(game, "demo")
    assert calls[1] == ("ui.integrate_ui_screen", {"unity_project": str(game), "confirm": True})
    deps = read_json(game / "Packages/manifest.json")["dependencies"]
    assert "com.uistudio.core" not in deps and "com.aigamestudio.signals" in deps
    assert not (game / "Packages/manifest.json.uistudio-backup").exists()
    assert {f.relative_to(game / "Packages/com.uistudio.core").as_posix() for f in (game / "Packages/com.uistudio.core").rglob("*") if f.is_file()} == {"package.json", "Runtime/UIRoot.cs", "Runtime/UIRoot.cs.meta"}
    own = read_json(game / "Assets/UIStudio/Projects/demo/own_state.json")
    assert own == {"upgrade.tab": "laser", "settings.shake": True}                               # no invented money, no volume
    assert "settings.music" in sent[0]["own_keys"] and any("wallet.gem" in w for w in r["warnings"])
    again = [c for c in projects.deliveries(game) if c["command"] == "integrate_ui"]
    assert len(again) == 1 and again[0]["build"] is False and "project_id" not in again[0]


def test_sounds_are_matched_by_name_then_by_kind():
    pairs, silent = pr.pair_sounds(["combat.laser.fire", "reward.stage.clear", "movement.dash", "combat.sword.swing"], ["combat.laser.fire", "reward.unlock", "combat.axe.swing"])
    assert pairs == {"combat.laser.fire": "combat.laser.fire", "reward.stage.clear": "reward.unlock", "combat.sword.swing": "combat.axe.swing"} and silent == ["movement.dash"]


def test_audio_build_from_name_folder_and_zip(other, tmp_path):
    src = tmp_path / "audio/Output/demo"
    z = tmp_path / "demo.zip"
    with zipfile.ZipFile(z, "w") as f:
        for x in src.rglob("*"):
            if x.is_file():
                f.write(x, x.relative_to(src).as_posix())
    before = sorted(src.rglob("*"))
    for x in ("demo", str(src), str(z)):
        assert (pr.audio_build(x, tmp_path / "to") / "audio_event_manifest.json").exists()
    assert sorted(src.rglob("*")) == before


@pytest.mark.parametrize("name", ["../evil.txt", "/evil.txt", "a/../../evil.txt", "C:/evil.txt", "..\\evil.txt"])
def test_archive_cannot_leave_its_folder(tmp_path, name):
    z = tmp_path / "in" / "bad.zip"
    z.parent.mkdir()
    with zipfile.ZipFile(z, "w") as f:
        f.writestr(zipfile.ZipInfo(name), "x")
    with pytest.raises(StudioError) as e:
        pr.audio_build(str(z), tmp_path / "to")
    assert e.value.code == "UNSAFE_ARCHIVE" and not list(tmp_path.rglob("evil.txt"))


def test_install_audio_records_pairs_for_the_next_rebuild(game, other, monkeypatch):
    def run(studio, args, what, timeout=600):
        build = Path(args[-1])
        write_json(build / "Unity/unity_audio_package.json", {"projectId": "demo"})
        write_json(build / "Unity/com.aigamestudio.audio/package.json", {})
        return ""
    monkeypatch.setattr(pr, "_run", run)
    monkeypatch.setattr(pr.unity, "commands", lambda p, cmds, label: {"results": [{"output": {"scene": cmds[0]["scene"], "prefab": "x", "import": {}, "problems": []}}], "seconds": 1, "log": ""})
    r = pr.integrate_audio(game, "demo")
    assert r["substitutes"]["reward.stage.clear"] == "reward.unlock" and "combat.laser.fire" not in r["substitutes"]
    assert any("reward.currency.gain" in w for w in r["warnings"])
    c = projects.deliveries(game)[-1]
    assert c["command"] == "integrate_audio" and c["import"] is False and "package" not in c and c["pairs"]["reward.stage.clear"] == "reward.unlock"
    assert (game / "Packages/com.aigamestudio.audio/package.json").exists()


def test_projects_without_signals_are_refused(game, other):
    write_json(game / "devstudio.json", {**read_json(game / "devstudio.json"), "kit": None})
    with pytest.raises(StudioError) as e:
        pr.integrate_ui(game, "demo")
    assert e.value.code == "NOT_ACCEPTED" and set(e.value.details["kits"]) == set(RECEIVING)


def test_level_says_who_takes_maps_and_refuses_drafts(game, tmp_path):
    draft = write_json(tmp_path / "level.json", {"schema": "level_spec", "rooms": []})
    with pytest.raises(StudioError, match="action3d") as e:
        studios.integrate_level(game, str(draft))
    assert e.value.code == "NO_SCENE"
    write_json(game / "devstudio.json", {**read_json(game / "devstudio.json"), "kit": "action3d"})
    with pytest.raises(StudioError) as e:
        studios.integrate_level(game, str(draft))
    assert e.value.code == "LEVEL_FORMAT"


def test_core_can_hand_over_every_delivery():
    caps = {c["id"]: c for c in corejob.manifest()["capabilities"]}
    roles = {c: {a["role"]: a["artifact_types"] for a in caps[f"development.{c}"]["input_artifacts"]} for c in ("integrate_ui", "integrate_audio", "integrate_level", "build_prototype")}
    assert roles["integrate_ui"] == {"ui": ["ui-studio.ui_spec", "ui-studio.unity_bundle"]} and roles["integrate_audio"] == {"audio": ["audio-studio.build"]}
    assert {"map_data", "level_specification"} <= set(roles["integrate_level"]["level"]) and {"spec", "level", "ui", "audio"} == set(roles["build_prototype"])
    assert "ui" not in caps["development.integrate_ui"]["input_schema"].get("required", [])
    assert set(ops.OPS["build_prototype"].model.model_fields) >= {"ui", "audio", "level"} and json.dumps(caps)


def test_another_studio_runs_with_its_own_sources(other, monkeypatch):
    seen = {}
    monkeypatch.setattr(pr.subprocess, "run", lambda cmd, **k: seen.update(k, cmd=cmd) or pr.subprocess.CompletedProcess(cmd, 0, b"", b""))
    monkeypatch.setenv("PYTHONPATH", "ours")
    monkeypatch.setenv("DEVSTUDIO_UI_PYTHON", "their-python")
    pr._run("ui", ["job"], "x")
    assert seen["cmd"] == ["their-python", "-m", "uistudio.cli", "job"] and seen["env"]["PYTHONPATH"] == str(other / "ui" / "src") and seen["env"]["UISTUDIO_HOME"] == str(other / "ui")
    pr._run("audio", ["export"], "x")
    assert str(other / "audio" / ".venv") in seen["cmd"][0] and seen["env"]["AUDIOSTUDIO_ROOT"] == str(other / "audio")
