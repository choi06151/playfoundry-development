"""Engine choice and the Unreal path without starting an engine: `play` and `run` are replaced where they would. The real engine run is marked `unreal`."""
import json
import shutil
from pathlib import Path

import pytest

from devstudio import cli, ops, projects
from devstudio.adapters import studios
from devstudio.engines import unreal
from devstudio.pipeline import engine_choice as ec
from devstudio.pipeline import plan, spec
from devstudio.pipeline import prototype as pt
from devstudio.util import KITS, StudioError, read_json, write_json


def design(**k):
    d = {"genre": ["action"], "target_platforms": ["Windows"], "target_engine": None, "team_size": 2, "development_weeks": 20, "production": {"art_style": "", "levels": [], "assets": []}}
    return {**d, **k}


LEVEL = {"dimension": "3D", "camera": "third_person", "map_type": "boss_arena"}
SOULS = design(genre=["soulslike", "action"], production={"art_style": "사실적인 고딕 성당, AAA급 조명", "levels": [LEVEL], "assets": [{"pipeline": "3D"}]})
PIXEL = design(genre=["action"], production={"art_style": "16-bit 픽셀아트", "levels": [{"dimension": "2D", "camera": "side_view", "map_type": "platformer_2d"}], "assets": [{"pipeline": "2D", "pixel_size": [32, 32]}]})


@pytest.fixture
def both_installed(monkeypatch):
    monkeypatch.setattr(ec, "availability", lambda: {e: {"ok": True, "reason": ""} for e in ec.NAMES})


@pytest.fixture
def s(spec_path):
    return read_json(spec_path)


@pytest.fixture
def souls(s):
    """The sample design turned into a realistic 3D boss game, valid against the schema."""
    s.update(genre=["soulslike", "action"], target_platforms=["Windows"], target_engine=None, team_size=3, development_weeks=30)
    s["production"]["art_style"] = "사실적인 고딕 성당"
    for x in s["production"]["assets"]:
        x["pipeline"] = "3D"
    s["simulations"].pop("growth", None)
    return s


@pytest.fixture
def ue(tmp_path, monkeypatch):
    """The files of an Unreal project without a compile."""
    monkeypatch.setattr(projects, "PROJECTS", tmp_path / "Projects")
    p = tmp_path / "Projects" / "ue"
    shutil.copytree(KITS / "UnrealAction3D", p)
    write_json(p / "devstudio.json", {"project_id": "ue", "title": "UE", "engine": "unreal", "kit": unreal.KIT, "modules": []})
    return p


@pytest.mark.parametrize(("d", "engine", "confidence"), [
    (SOULS, "unreal", "high"),
    (PIXEL, "unity", "high"),
    ({**SOULS, "target_platforms": ["Windows", "Web"]}, "unity", "high"),
    (design(genre=["puzzle"], target_platforms=["Android", "iOS"]), "unity", "high"),
    (design(), "unity", "low"),
])
def test_the_design_decides(both_installed, d, engine, confidence):
    r = ec.recommend(d)
    assert (r["engine"], r["confidence"]) == (engine, confidence), r
    assert ec.recommend(json.loads(json.dumps(d))) == r


@pytest.mark.parametrize("art", ["실사가 아닌 단순한 화풍", "사실적이지 않은 색", "not realistic, bold shapes", "non-photorealistic", "without cinematic effects", "실사 스타일은 아니다", "unrealistic proportions"])
def test_rejected_styles_do_not_count(art):
    assert not [r for r in ec.recommend(design(production={"art_style": art, "levels": [LEVEL]}))["reasons"] if "Lumen" in r["reason"]], art


@pytest.mark.parametrize("art", ["사실적인 화면, 로딩 화면 없이 이어진다", "AAA급 조명", "photorealistic ruins"])
def test_wanted_styles_count(art):
    assert [r for r in ec.recommend(design(production={"art_style": art, "levels": [LEVEL]}))["reasons"] if "Lumen" in r["reason"]], art


def test_person_then_design_then_rules(both_installed):
    assert ec.decide(SOULS)["decided_by"] == "rules"
    d = ec.decide({**SOULS, "target_engine": "Unity"})
    assert (d["engine"], d["decided_by"]) == ("unity", "design") and "Unreal를 권한다" in d["warnings"][0], "the design wins, but the difference is said"
    assert ec.decide({**SOULS, "target_engine": "Unity"}, "unreal")["decided_by"] == "user"
    assert ec.decide({**SOULS, "target_engine": "Unity or Unreal"})["decided_by"] == "rules", "naming both is no decision"
    assert ec.named("UE5") == ec.named("언리얼 엔진 5") == "unreal" and ec.named("Unity 6") == "unity" and ec.named(None) is None


def test_a_close_call_asks(both_installed):
    assert ec.decide(design())["needs_decision"]
    with pytest.raises(StudioError) as e:
        ec.decide(design(), strict=True)
    assert e.value.code == "ENGINE_DECISION_NEEDED"
    assert ec.decide(design(), "unreal", strict=True)["engine"] == "unreal"


def test_analysis_and_plan_for_unreal(both_installed, souls, tmp_path):
    a = spec.analyze(souls, "unreal")
    assert a["kit"]["kit_id"] == unreal.KIT and a["feasible"], a["risks"]
    assert [p["platform"] for p in a["platforms"] if p["buildable_here"]] == ["windows"]
    f = write_json(tmp_path / "game_spec.json", souls)
    d = pt.plan_only(f, engine="unreal")
    assert d["design"]["target_engine"] == "unreal" and "엔진 Unreal" in plan.render_design(d["design"])
    t = {x["task_id"]: x for x in d["plan"]["tasks"]}
    features = [x for x in t.values() if x["kind"] == "feature"]
    assert len(features) == len(souls["systems"]) and all(x["status"] == "blocked" for x in features), "unwritten work is never shown as runnable"
    assert {x for w in d["plan"]["waves"] for x in w} == set(t)


def test_web_on_unreal_is_said_and_windows_is_left(both_installed, souls):
    souls["target_platforms"] = ["Windows", "Web"]
    a = spec.analyze(souls, "unreal")
    assert {p["platform"]: p["buildable_here"] for p in a["platforms"]} == {"windows": True, "webgl": False} and a["feasible"]
    souls["target_platforms"] = ["Web"]
    assert not spec.analyze(souls, "unreal")["feasible"]


@pytest.mark.parametrize(("args", "code"), [
    ({"systems": None}, "AGENTS_NEED_UNITY"), ({"systems": ["milestones"]}, "AGENTS_NEED_UNITY"), ({"systems": [], "ui": "x"}, "ENGINE_UNSUPPORTED"), ({"systems": [], "platforms": ["webgl"]}, "PLATFORM_BLOCKED"),
])
def test_unreal_says_no_before_it_makes_anything(both_installed, souls, tmp_path, store, monkeypatch, args, code):
    monkeypatch.setattr(projects, "PROJECTS", tmp_path / "Projects")
    f = write_json(tmp_path / "game_spec.json", souls)
    with pytest.raises(StudioError) as e:
        pt.build_prototype(store, "j", str(f), "ue_no", engine="unreal", **args)
    assert e.value.code == code and not (tmp_path / "Projects").exists()


def test_design_to_unreal_game_in_order(both_installed, souls, tmp_path, store, monkeypatch):
    """Mock: the order, the records and the honest result. No engine runs."""
    did = []
    monkeypatch.setattr(projects, "PROJECTS", tmp_path / "Projects")
    monkeypatch.setattr(unreal, "PROJECTS", tmp_path / "Projects")
    monkeypatch.setattr(pt, "OUTPUT", tmp_path / "Output")
    monkeypatch.setattr(unreal, "setup_project", lambda p: did.append("setup") or {"map": "/Game/Maps/Arena"})
    monkeypatch.setattr(unreal, "run_tests", lambda p: did.append("tests") or {"ok": True, "total": 6, "passed": 6, "failed": 0, "cases": [], "mode": "m", "report": "r", "seconds": 1})
    monkeypatch.setattr(unreal, "package", lambda p, out, dev: did.append("package") or {"ok": True, "output": str(out)})
    monkeypatch.setattr(pt, "play", lambda pid, pf, seconds=8: did.append("play") or {"ok": True})
    monkeypatch.setattr(studios, "integrate_level", lambda p, level, *a, **k: did.append(f"level {level}") or {"warnings": ["graybox"]})
    f = write_json(tmp_path / "game_spec.json", souls)
    jid = store.start_job("build_prototype", "ue_game", {})
    if unreal.root() is None:
        pytest.skip("Unreal is not installed")
    out = pt.build_prototype(store, jid, str(f), "ue_game", systems=[], level="Cathedral")
    assert did == ["setup", "level Cathedral", "tests", "package", "play"]
    assert out["ok"] and out["engine"] == "unreal" and out["features"] == [] and len(out["not_implemented"]) == len(souls["systems"]) and "graybox" in out["warnings"]
    m = projects.meta(tmp_path / "Projects" / "ue_game")
    assert m["engine"] == "unreal" and m["spec_digest"]
    did.clear()
    pt.build_prototype(store, jid, str(f), "ue_game", systems=[], level="Cathedral")
    assert did == [], "a resumed job repeats nothing"


def test_operations_know_the_engine_of_a_project(ue, game, store):
    assert projects.engine_of(ue) == "unreal"
    for name, args in (("get_project_structure", {}), ("integrate_ui", {"ui": "x"}), ("assemble_scene", {}), ("analyze_performance", {}), ("install_framework_module", {"modules": ["combat"]})):
        with pytest.raises(StudioError) as e:
            ops.OPS[name].call({"project": str(ue), **args})
        assert e.value.code in ("ENGINE_UNSUPPORTED",), name
    assert ops.OPS["get_project_status"].call({"project": str(ue)})["engine"] == "unreal"
    with pytest.raises(StudioError) as e:
        ops.OPS["build_game"].call({"project": str(ue), "platform": "webgl"})
    assert e.value.code == "PLATFORM_BLOCKED"


def test_compile_goes_to_the_right_engine(ue, store, monkeypatch):
    monkeypatch.setattr(unreal, "compile_project", lambda p: {"ok": False, "errors": unreal.parse_errors(f"{p}\\Source\\AIGSAction\\ActionCharacters.cpp(12): error C2065: 'x': undeclared", p)})
    assert not ops.OPS["compile_project"].call({"project": str(ue)})["ok"]
    r = ops.OPS["analyze_compile_errors"].call({"project": str(ue)})
    e = r["groups"]["syntax_or_type"][0]
    assert (e["file"], e["line"], e["code"]) == ("Source/AIGSAction/ActionCharacters.cpp", 12, "C2065") and e["code_around"]


def test_compiler_output_is_read(ue, tmp_path):
    text = f"[1/2] Compile\n{ue}\\a.h(3): Error: Unrecognized type\n{ue}\\b.cpp(7,9): fatal error C1083: no file\nx.obj : error LNK2019: unresolved\nTotal 0 error(s)\n{ue}\\b.cpp(7,9): fatal error C1083: no file"
    assert [(e["file"], e["line"], e["code"], e["category"]) for e in unreal.parse_errors(text, ue)][:2] == [("a.h", 3, "", "reflection"), ("b.cpp", 7, "C1083", "syntax_or_type")]
    assert any(e["code"] == "LNK2019" and e["category"] == "link" for e in unreal.parse_errors(text, ue)) and len(unreal.parse_errors(text, ue)) == 3
    f = tmp_path / "x.log"
    f.write_bytes("한글 utf\n".encode() + "오류".encode("cp949"))
    assert unreal.read_log(f).startswith("한글 utf")


def test_a_level_becomes_the_start_map(ue, tmp_path, monkeypatch):
    seen = {}

    def run(project, script, timeout, env, var):
        seen.update(env, var=var, script=script)
        return {"success": True, "level": "/Game/Maps/World/Hall", "actors_found": 3, "warnings": [], "seconds": 1, "log": "l"}
    monkeypatch.setattr(unreal, "run_python", run)
    monkeypatch.setattr(unreal, "project_file", lambda p: p / "x.uproject")
    f = write_json(tmp_path / "hall.json", {"format": "worldstudio.map", "format_version": "1.0", "placements": [{"kind": "boss"}, {"kind": "enemy"}, {"kind": "enemy"}]})
    try:
        studios.root_of("world")
    except StudioError:
        pytest.skip("World Studio is not here")
    r = studios.integrate_level(ue, str(f))
    assert (r["bosses"], r["enemies"]) == (1, 2) and seen["var"] == "WORLDSTUDIO_RESULT" and seen["script"].exists()
    assert unreal.default_map(ue) == "/Game/Maps/World/Hall" and projects.meta(ue)["map"] == "/Game/Maps/World/Hall"
    assert "EditorStartupMap=/Game/Maps/World/Hall" in (ue / "Config" / "DefaultEngine.ini").read_text(encoding="utf-8")
    with pytest.raises(StudioError):
        studios.integrate_level(ue, str(write_json(tmp_path / "draft.json", {"format": "draft"})))


HALL = {"format": "worldstudio.map", "format_version": "1.0", "placements": [{"kind": "boss"}]}


def high_run(monkeypatch, tmp_path, blender_does, dressed=True):
    """Stand-ins for Blender and Unreal that write down the order of the calls."""
    did = []
    world = tmp_path / "world"
    for x in ("Blender/highpoly_cathedral.py", "Unreal/import_map.py", "Unreal/import_highpoly.py"):
        (world / "Adapters" / x).parent.mkdir(parents=True, exist_ok=True)
        (world / "Adapters" / x).write_text("")
    monkeypatch.setenv("DEVSTUDIO_WORLD_ROOT", str(world))
    monkeypatch.setattr(studios, "OUTPUT", tmp_path / "out")
    monkeypatch.setattr(studios, "LOGS", tmp_path / "logs")
    monkeypatch.setattr(studios, "blender", lambda: tmp_path / "blender.exe")
    monkeypatch.setattr(unreal, "project_file", lambda p: p / "x.uproject")

    def blend(cmd, stdout, **k):
        did.append("blender")
        code = blender_does(Path(cmd[-4]), stdout)
        return type("R", (), {"returncode": code})

    def run(project, script, timeout, env, var):
        did.append(script.stem)
        if script.stem == "import_map":
            return {"success": True, "level": "/Game/Maps/World/Hall", "actors_found": 1, "warnings": [], "seconds": 1, "log": "l"}
        assert Path(env["WORLDSTUDIO_SCENE"]).exists() and env["WORLDSTUDIO_LEVEL"] == "/Game/Maps/World/Hall"
        return {"success": dressed, "meshes": 1, "nanite_meshes": 1, "instances": 2, "lights": 1, "triangles_shown": 3, "seconds": 1, "log": "l"}
    monkeypatch.setattr(studios.subprocess, "run", blend)
    monkeypatch.setattr(unreal, "run_python", run)
    return did


def hall(out, reachable=True, blocked=0):
    write_json(out / "scene.json", {})
    write_json(out / "result.json", {"blocked_by_walls": blocked, "blocked": [], "route": {"reachable": {"boss": reachable}}, "seconds": 1})
    return 0


def test_a_high_quality_level(ue, tmp_path, monkeypatch):
    did = high_run(monkeypatch, tmp_path, lambda out, log: hall(out))
    f = str(write_json(tmp_path / "hall.json", HALL))
    r = studios.integrate_level(ue, f, quality="high")
    assert did == ["blender", "import_map", "import_highpoly"] and r["highpoly"]["instances"] == 2
    assert unreal.default_map(ue) == r["level"] and projects.meta(ue)["levels"][-1]["quality"] == "high"
    assert any("임시 도형" in w for w in r["warnings"])                 # the characters are still placeholders, and that is said
    did.clear()
    assert "highpoly" not in studios.integrate_level(ue, f) and did == ["import_map"]


def misfit(out, log):
    log.write(b"MISFIT the hall is too small\n")
    return 1


@pytest.mark.parametrize(("blender_does", "code"), [
    (misfit, "LEVEL_UNSUITABLE"),
    (lambda out, log: 1, "BLENDER_FAILED"),
    (lambda out, log: 0, "BLENDER_FAILED"),                                  # exit 0 without files is not a success
    (lambda out, log: hall(out, reachable=False), "LEVEL_BLOCKED"),
    (lambda out, log: hall(out, blocked=2), "LEVEL_BLOCKED"),
])
def test_a_bad_hall_never_reaches_the_project(ue, tmp_path, monkeypatch, blender_does, code):
    did, before = high_run(monkeypatch, tmp_path, blender_does), unreal.default_map(ue)
    hall(tmp_path / "out" / "ue" / "level" / "hall")                      # left over from an earlier run
    with pytest.raises(StudioError) as e:
        studios.integrate_level(ue, str(write_json(tmp_path / "hall.json", HALL)), quality="high")
    assert e.value.code == code and did == ["blender"] and unreal.default_map(ue) == before


def test_a_failed_dressing_keeps_the_start_map(ue, tmp_path, monkeypatch):
    high_run(monkeypatch, tmp_path, lambda out, log: hall(out), dressed=False)
    before = unreal.default_map(ue)
    with pytest.raises(StudioError) as e:
        studios.integrate_level(ue, str(write_json(tmp_path / "hall.json", HALL)), quality="high")
    assert e.value.code == "LEVEL_IMPORT_FAILED" and unreal.default_map(ue) == before


def test_high_quality_is_for_unreal(game, tmp_path):
    with pytest.raises(StudioError) as e:
        studios.integrate_level(game, str(write_json(tmp_path / "hall.json", HALL)), quality="high")
    assert e.value.code == "ENGINE_UNSUPPORTED"


@pytest.mark.parametrize("art,counts", [("스타일라이즈드 판타지", True), ("밝은 카툰", True), ("stylised, chunky shapes", True), ("카툰이 아닌 진지한 화풍", False), ("not cartoon, muted", False)])
def test_stylized_maps_need_unity(art, counts):
    r = ec.recommend(design(production={"art_style": art, "levels": [LEVEL]}))
    assert bool([x for x in r["reasons"] if "Unity로만 나온다" in x["reason"]]) is counts, r
    flat = ec.recommend(design(production={"art_style": art, "levels": [{"dimension": "2D"}]}))
    assert not [x for x in flat["reasons"] if "Unity로만 나온다" in x["reason"]]


def test_cli_recommends(capsys, store, spec_path):
    assert cli.main(["engine", "recommend", "--spec", str(spec_path)]) == 0
    d = json.loads(capsys.readouterr().out)
    assert d["engine"] == "unity" and d["decided_by"] == "design" and d["recommendation"]["scores"]["unity"] > d["recommendation"]["scores"]["unreal"]


def test_kits_of_both_engines(store):
    k = {x["kit_id"]: x["engine"] for x in ops.OPS["list_starter_kits"].call({})["kits"]}
    assert k[unreal.KIT] == "unreal" and k["action3d"] == "unity" and unreal.KIT not in projects.kits()


def scan_run(monkeypatch, tmp_path, project, fetched=0, message="", built=True):
    """Stand-ins for the download, Blender and Unreal."""
    did, world = [], tmp_path / "world"
    for x in ("Assets/scans.py", "Blender/scan_scene.py", "Unreal/import_scene.py"):
        (world / "Adapters" / x).parent.mkdir(parents=True, exist_ok=True)
        (world / "Adapters" / x).write_text("")
    write_json(project / "Specs" / "Scenes" / "old_mill.json", {"format": "worldstudio.layout", "name": "old_mill", "theme": "mill", "markers": [{"kind": "enemy"}]})
    monkeypatch.setenv("DEVSTUDIO_WORLD_ROOT", str(world))
    monkeypatch.setenv("DEVSTUDIO_SCANS", str(tmp_path / "scans"))
    monkeypatch.setattr(studios, "OUTPUT", tmp_path / "out")
    monkeypatch.setattr(studios, "LOGS", tmp_path / "logs")
    monkeypatch.setattr(studios, "blender", lambda: tmp_path / "blender.exe")
    monkeypatch.setattr(unreal, "project_file", lambda p: p / "x.uproject")

    def start(cmd, **k):
        tool = next(Path(x).stem for x in cmd if x.endswith(".py"))
        did.append(tool)
        if tool == "scans":
            (tmp_path / "scans").mkdir(exist_ok=True)
            (tmp_path / "scans" / "CREDITS.md").write_text("credits")
            return type("R", (), {"returncode": fetched, "stderr": message})
        for x in ("scene.json", "result.json"):
            write_json(Path(cmd[-2]) / x, {"seconds": 1})
        return type("R", (), {"returncode": 0})

    def run(project, script, timeout, env, var):
        did.append(script.stem)
        return {"success": built, "level": env["WORLDSTUDIO_LEVEL"], "meshes": 1, "imported": 1, "nanite_meshes": 1, "instances": 2, "lights": 0, "triangles_shown": 3, "seconds": 1, "log": "l"}
    monkeypatch.setattr(studios.subprocess, "run", start)
    monkeypatch.setattr(unreal, "run_python", run)
    return did


def test_a_scanned_scene(ue, tmp_path, monkeypatch):
    did = scan_run(monkeypatch, tmp_path, ue)
    for _ in range(2):                                                       # again: the same level is filled again, not listed twice
        r = studios.integrate_level(ue, "Old_Mill", quality="scan")
    assert did == ["scans", "scan_scene", "import_scene"] * 2 and r["level"] == "/Game/Maps/World/Old_Mill" and r["enemies"] == 1
    assert unreal.default_map(ue) == r["level"] and [x["quality"] for x in projects.meta(ue)["levels"] if x["level"] == r["level"]] == ["scan"]
    assert Path(r["credits"]).read_text() == "credits" and any("임시 도형" in w for w in r["warnings"])


@pytest.mark.parametrize(("run", "level", "code", "tools"), [
    ({}, "nowhere", "LEVEL_NOT_FOUND", []),
    ({"fetched": 1, "message": "MISFIT parts[0]: unknown part"}, "old_mill", "LEVEL_UNSUITABLE", ["scans"]),
    ({"fetched": 1, "message": "no network"}, "old_mill", "SCANS_FAILED", ["scans"]),
    ({"built": False}, "old_mill", "LEVEL_IMPORT_FAILED", ["scans", "scan_scene", "import_scene"]),
])
def test_a_scanned_scene_that_fails_leaves_the_start_map(ue, tmp_path, monkeypatch, run, level, code, tools):
    did, before = scan_run(monkeypatch, tmp_path, ue, **run), unreal.default_map(ue)
    with pytest.raises(StudioError) as e:
        studios.integrate_level(ue, level, quality="scan")
    assert e.value.code == code and did == tools and unreal.default_map(ue) == before
