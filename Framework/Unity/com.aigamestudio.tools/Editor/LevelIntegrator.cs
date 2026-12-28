using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Puts a World Studio map (worldstudio.map 1.x JSON) into an existing game scene as collidable graybox plus markers. It does not design or decorate levels:
    /// World Studio's own com.worldstudio.unity package builds a separate, fully dressed scene from the same file. Integrating the same map again replaces the old one.
    /// </summary>
    public static class LevelIntegrator
    {
        private static readonly Dictionary<string, string> Colors = new Dictionary<string, string>
        {
            ["floor"] = "#5B6470", ["wall"] = "#3A4048", ["pillar"] = "#77808C", ["platform"] = "#6D7F5E", ["stair"] = "#8A7A5C", ["door"] = "#A0693A", ["cover"] = "#7A6A8A", ["ceiling"] = "#30343A",
        };

        public static object Run(JObject c)
        {
            string file = c.Need("map_file"), text = File.ReadAllText(file);
            var map = JObject.Parse(text);
            if ((string)map["format"] != "worldstudio.map" || !((string)map["format_version"] ?? "").StartsWith("1.")) throw new StudioException($"'{file}' is not a worldstudio.map 1.x file");
            var warnings = new List<string>();
            string scenePath = Util.Asset(c.Need("scene"));
            var scene = EditorSceneManager.OpenScene(scenePath);
            foreach (var old in Object.FindObjectsByType<LevelRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);

            string name = (string)map["level_name"] ?? "Level";
            var root = new GameObject("Level_" + name).AddComponent<LevelRoot>();
            root.LevelName = name;
            root.MapType = (string)map["map_type"];
            using (var sha = SHA256.Create()) root.ContentHash = System.BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text)), 0, 8).Replace("-", "").ToLowerInvariant();

            var grid = map["grid"] as JObject;
            bool is2D = grid != null && ((string)grid["plane"] == "xy" || root.MapType == "tilemap_dungeon" || root.MapType == "tilemap_wfc" || root.MapType == "platformer_2d");
            bool xy = is2D && (string)grid["plane"] == "xy";
            // The same conversion as World Studio's own Unity adapter: 2D maps live in the XY plane, a top-down grid maps Z to Y.
            Vector3 P(JToken t) { var v = Util.V3(t, Vector3.zero); return !is2D ? v : xy ? new Vector3(v.x, v.y, 0) : new Vector3(v.x, v.z, 0); }
            root.Spawn = P(map["spawn"]);
            root.Goal = P(map["goal"]);

            int solids = is2D ? Walls2D(grid, xy, root.transform) : Boxes(map["graybox"] as JArray, root.transform, warnings);
            if (solids == 0) warnings.Add("the map has no graybox or grid geometry; terrain, voxel and cube maps need World Studio's own Unity builder");

            var markers = new GameObject("Markers").transform;
            markers.SetParent(root.transform);
            var counts = new SortedDictionary<string, int>();
            void Mark(string kind, string type, string id, Vector3 pos, float yaw, string room, string reference)
            {
                var m = new GameObject($"{kind}:{id}").AddComponent<LevelMarker>();
                m.transform.SetParent(markers);
                m.transform.SetPositionAndRotation(pos, is2D ? Quaternion.identity : Quaternion.Euler(0, yaw, 0));
                m.Kind = kind; m.Type = type; m.Room = room; m.Reference = reference;
                counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
            }
            foreach (JObject p in map["placements"] as JArray ?? new JArray())
                Mark((string)p["kind"], (string)p["type"], (string)p["id"], P(p["position"]), (float?)p["yaw"] ?? 0, (string)p["room"], (string)p["ref"]);
            if (!counts.ContainsKey("player_spawn")) Mark("player_spawn", "", "spawn", root.Spawn, 0, null, null);
            if (!counts.ContainsKey("goal") && map["goal"] != null) Mark("goal", "", "goal", root.Goal, 0, null, null);

            // Optional: move assembled objects onto the first marker of a kind, e.g. {"player_spawn": "player"}.
            foreach (var b in (c["bind"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
            {
                var marker = root.Markers(b.Name).FirstOrDefault();
                var target = Object.FindObjectsByType<AssembledObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(a => a.Id == (string)b.Value);
                if (marker == null || target == null) { warnings.Add($"bind {b.Name} -> {b.Value}: {(marker == null ? "no such marker" : "no such object")}"); continue; }
                target.transform.position = marker.transform.position + Util.V3(c["bind_offset"], Vector3.zero);
            }
            // The placeholder level of a starter kit has to go, or both would stand in the same place.
            foreach (var id in (c["disable"] as JArray)?.Select(x => (string)x) ?? Enumerable.Empty<string>())
            {
                var o = Object.FindObjectsByType<AssembledObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(a => a.Id == id);
                if (o == null) warnings.Add($"disable: no object '{id}'"); else o.gameObject.SetActive(false);
            }
#if AIGS_NAVIGATION
            if (!is2D && ((bool?)c["bake_navmesh"] ?? false))
            {
                var surface = root.gameObject.AddComponent<Unity.AI.Navigation.NavMeshSurface>();
                surface.collectObjects = Unity.AI.Navigation.CollectObjects.Children;
                surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
                surface.BuildNavMesh();
                Util.Folder("Assets/Generated/NavMesh");
                string nav = $"Assets/Generated/NavMesh/{Path.GetFileNameWithoutExtension(scenePath)}_{name}.asset";
                AssetDatabase.DeleteAsset(nav);
                AssetDatabase.CreateAsset(surface.navMeshData, nav);
            }
#endif
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return new { level = name, map_type = root.MapType, is_2d = is2D, solids, markers = counts, content_hash = root.ContentHash, warnings, scene = scenePath };
        }

        private static int Boxes(JArray boxes, Transform root, List<string> warnings)
        {
            if (boxes == null) return 0;
            int n = 0;
            var groups = new Dictionary<string, Transform>();
            foreach (JObject b in boxes)
            {
                string kind = (string)b["kind"] ?? "wall";
                if (kind == "ceiling") continue;
                if (!groups.TryGetValue(kind, out var g)) { g = groups[kind] = new GameObject(kind).transform; g.SetParent(root); }
                var o = GameObject.CreatePrimitive(PrimitiveType.Cube);
                o.name = kind;
                o.transform.SetParent(g);
                o.transform.SetPositionAndRotation(Util.V3(b["center"], Vector3.zero), Quaternion.Euler(0, (float?)b["yaw"] ?? 0, 0));
                o.transform.localScale = Util.V3(b["size"], Vector3.one);
                if (!Colors.ContainsKey(kind)) warnings.Add($"unknown graybox kind '{kind}'");
                o.GetComponent<Renderer>().sharedMaterial = Materials.Get(Util.Color(Colors.TryGetValue(kind, out var col) ? col : "#888888", Color.gray));
                GameObjectUtility.SetStaticEditorFlags(o, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic);
                n++;
            }
            return n;
        }

        /// <summary>Merges wall cells into horizontal runs, so a map of thousands of cells becomes a few hundred colliders.</summary>
        private static int Walls2D(JObject grid, bool xy, Transform root)
        {
            int w = (int)grid["width"], h = (int)grid["height"], n = 0;
            float s = (float?)grid["cell_size"] ?? 1;
            var o3 = Util.V3(grid["origin"], Vector3.zero);
            var origin = xy ? new Vector2(o3.x, o3.y) : new Vector2(o3.x, o3.z);
            var cells = grid["cells"].Select(x => (int)x).ToArray();
            var sprite = Materials.Shape("square");
            foreach (var (kind, color, solid) in new[] { (2, "#3A4048", true), (8, "#77808C", true), (1, "#5B6470", false), (4, "#B5483A", false), (6, "#6D7F5E", true) })
            {
                if (!solid && xy) continue;
                var g = new GameObject(kind == 2 ? "wall" : kind == 8 ? "pillar" : kind == 1 ? "floor" : kind == 4 ? "hazard" : "one_way").transform;
                g.SetParent(root);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (cells[y * w + x] != kind) continue;
                        int e = x;
                        while (e + 1 < w && cells[y * w + e + 1] == kind) e++;
                        var o = new GameObject("run");
                        o.transform.SetParent(g);
                        o.transform.position = new Vector3(origin.x + (x + e + 1) * 0.5f * s, origin.y + (y + 0.5f) * s, 0);
                        o.transform.localScale = new Vector3((e - x + 1) * s, s, 1);
                        var r = o.AddComponent<SpriteRenderer>();
                        r.sprite = sprite; r.color = Util.Color(color, Color.gray); r.sortingOrder = solid ? -5 : -10;
                        if (solid || kind == 4) { var col = o.AddComponent<BoxCollider2D>(); col.isTrigger = kind == 4; if (kind == 6) { col.usedByEffector = true; o.AddComponent<PlatformEffector2D>(); } }
                        n++;
                        x = e;
                    }
            }
            return n;
        }
    }
}
