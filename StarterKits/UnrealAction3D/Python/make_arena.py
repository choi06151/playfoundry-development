"""Runs inside the editor without a window: builds the arena map. Repeating it gives the same map."""
import json
import os

import unreal

out = {"ok": False}
try:
    levels = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    path = "/Game/Maps/Arena"
    if unreal.EditorAssetLibrary.does_asset_exist(path):
        levels.load_level(path)
        for a in actors.get_all_level_actors():
            if "aigs" in [str(t) for t in a.tags]:
                actors.destroy_actor(a)
    else:
        levels.new_level(path)
    cube = unreal.load_asset("/Engine/BasicShapes/Cube")

    def add(cls, name, at, rot=(0, 0, 0)):
        a = actors.spawn_actor_from_class(cls, unreal.Vector(*at), unreal.Rotator(*rot))
        a.set_actor_label(name)
        a.tags = ["aigs"]
        return a

    def box(name, at, size):
        a = add(unreal.StaticMeshActor, name, at)
        a.static_mesh_component.set_static_mesh(cube)
        a.set_actor_scale3d(unreal.Vector(*[s / 100 for s in size]))
    box("Floor", (0, 0, -50), (4000, 4000, 100))
    for i, (x, y, w, d) in enumerate(((2000, 0, 100, 4000), (-2000, 0, 100, 4000), (0, 2000, 4000, 100), (0, -2000, 4000, 100))):
        box(f"Wall{i}", (x, y, 150), (w, d, 400))
    add(unreal.PlayerStart, "PlayerStart", (0, 0, 110))
    sun = add(unreal.DirectionalLight, "Sun", (0, 0, 1000), (0, -50, 30))
    sun.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    sky = add(unreal.SkyLight, "Sky", (0, 0, 1000))
    sky.light_component.set_mobility(unreal.ComponentMobility.MOVABLE)
    out = {"ok": levels.save_current_level(), "map": path, "actors": sorted(a.get_actor_label() for a in actors.get_all_level_actors() if "aigs" in [str(t) for t in a.tags])}
except Exception as e:  # noqa: BLE001  the caller reads the reason from the file
    out["error"] = f"{type(e).__name__}: {e}"
with open(os.environ["AIGS_RESULT"], "w", encoding="utf-8") as f:
    json.dump(out, f)
