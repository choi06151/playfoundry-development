using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Builds or updates scenes and prefabs from data. Every object has an id; assembling the same specification again changes nothing, objects that left
    /// the specification are removed, and objects a person added by hand are kept. See Docs/Guides/SceneSpec.md for the format.
    /// </summary>
    public static class SceneAssembler
    {
        public static object Run(JObject c)
        {
            var spec = c["spec"] as JObject ?? JObject.Parse(File.ReadAllText(c.Need("spec_file")));
            return Assemble(spec);
        }

        public static object Assemble(JObject spec)
        {
            string name = spec.Need("scene_name");
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new StudioException($"'{name}' is not a file name");
            string path = Util.Asset((string)spec["path"] ?? $"Assets/Scenes/{name}.unity");
            foreach (string layer in ((JArray)spec["layers"] ?? new JArray()).Select(x => (string)x)) ProjectSetup.AddLayer(layer);

            var prefabs = new List<string>();
            foreach (JObject p in (JArray)spec["prefabs"] ?? new JArray()) prefabs.Add(BuildPrefab(p));

            bool exists = File.Exists(path);
            if (!exists) Util.Folder(Path.GetDirectoryName(path));
            var scene = Open(path, exists);
            var run = new Assembly1(scene);
            foreach (JObject o in (JArray)spec["objects"] ?? new JArray()) run.Object(o, null);
            run.RemoveOrphans();
            run.Fields();
            if (spec["ambient"] != null)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = Util.Color(spec["ambient"], Color.gray);
            }
            // Integrated maps are generated on top of the assembled scene and are applied again after it; a stale one would stand inside the placeholder level.
            foreach (var old in UnityEngine.Object.FindObjectsByType<LevelRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(old.gameObject);
#if AIGS_NAVIGATION
            if ((bool?)spec["bake_navmesh"] == true)
            {
                var surface = UnityEngine.Object.FindFirstObjectByType<Unity.AI.Navigation.NavMeshSurface>() ?? throw new StudioException("bake_navmesh needs an object with a NavMeshSurface");
                surface.BuildNavMesh();
                string dir = $"Assets/Generated/NavMesh";
                Util.Folder(dir);
                AssetDatabase.DeleteAsset($"{dir}/{name}.asset");
                AssetDatabase.CreateAsset(surface.navMeshData, $"{dir}/{name}.asset");
            }
#endif
            var problems = Validate(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, path)) throw new StudioException($"could not save {path}");
            if ((bool?)spec["in_build"] ?? true) AddToBuild(path);
            return new { scene = path, created = run.Created, updated = run.Updated, removed = run.Removed, objects = run.Count, prefabs, problems };
        }

        /// <summary>Keeps a scene that is already open, because reopening it would throw away edits that a person has not saved yet.</summary>
        private static Scene Open(string path, bool exists)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path == path && s.isLoaded) { SceneManager.SetActiveScene(s); return s; }
                if (s.isDirty && s.path != "") throw new StudioException($"the open scene '{s.path}' has unsaved changes; save or discard them first");
            }
            return exists ? EditorSceneManager.OpenScene(path, OpenSceneMode.Single) : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static string BuildPrefab(JObject p)
        {
            string path = Util.Asset(p.Need("path"));
            if (!path.EndsWith(".prefab")) throw new StudioException($"'{path}' must end with .prefab");
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var run = new Assembly1(preview);
                // Loading the existing prefab keeps its file ids, so references from scenes stay valid.
                GameObject root = null;
                bool exists = File.Exists(path);
                if (exists) { root = PrefabUtility.LoadPrefabContents(path); run = new Assembly1(root.scene); }
                var o = (JObject)p.DeepClone();
                o["id"] = o["id"] ?? Path.GetFileNameWithoutExtension(path);
                root = run.Object(o, null);
                run.RemoveOrphans();
                run.Fields();
                Util.Folder(Path.GetDirectoryName(path));
                PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
                if (exists) PrefabUtility.UnloadPrefabContents(root); else UnityEngine.Object.DestroyImmediate(root);
                if (!ok) throw new StudioException($"could not save {path}");
                return path;
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
        }

        private static void AddToBuild(string path)
        {
            var list = EditorBuildSettings.scenes.ToList();
            if (list.Any(s => s.path == path)) return;
            list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        /// <summary>Missing scripts, empty references to objects that must exist, no camera.</summary>
        public static List<string> Validate(Scene scene)
        {
            var e = new List<string>();
            bool camera = false;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) e.Add($"{t.name}: missing script");
                    if (PrefabUtility.IsPrefabAssetMissing(t.gameObject)) e.Add($"{t.name}: missing prefab");
                    camera |= t.GetComponent<Camera>() != null;
                    foreach (var r in t.GetComponents<Renderer>()) if (r.sharedMaterials.Any(m => m == null) && !(r is ParticleSystemRenderer)) e.Add($"{t.name}: renderer without material");
                    foreach (var b in t.GetComponents<MonoBehaviour>())
                    {
                        if (b == null) continue;
                        var p = new SerializedObject(b).GetIterator();
                        while (p.NextVisible(true))
                            if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue == null && p.objectReferenceInstanceIDValue != 0) e.Add($"{t.name}.{b.GetType().Name}.{p.propertyPath}: broken reference");
                    }
                }
            if (!camera) e.Add("the scene has no camera");
            return e;
        }

        private sealed class Assembly1
        {
            private readonly Scene _scene;
            private readonly Dictionary<string, AssembledObject> _known = new Dictionary<string, AssembledObject>();
            private readonly HashSet<string> _seen = new HashSet<string>();
            private readonly List<(GameObject go, Component c, string type, JObject fields)> _fields = new List<(GameObject, Component, string, JObject)>();
            public int Created, Updated, Removed;
            public int Count => _seen.Count;

            public Assembly1(Scene scene)
            {
                _scene = scene;
                foreach (var r in scene.GetRootGameObjects())
                    foreach (var a in r.GetComponentsInChildren<AssembledObject>(true))
                        if (!string.IsNullOrEmpty(a.Id) && !(PrefabUtility.IsPartOfPrefabInstance(a) && !PrefabUtility.IsAddedComponentOverride(a) && PrefabUtility.GetOutermostPrefabInstanceRoot(a) != a.gameObject)) _known[a.Id] = a;
            }

            public GameObject Object(JObject o, Transform parent)
            {
                string id = o.Need("id");
                if (!_seen.Add(id)) throw new StudioException($"the id '{id}' is used twice");
                string source = (string)o["prefab"];
                _known.TryGetValue(id, out var mark);
                var go = mark != null ? mark.gameObject : null;
                if (go != null && !SameSource(go, source, (string)o["primitive"])) { Remove(mark); go = null; }
                if (go == null)
                {
                    go = Make(id, source, (string)o["primitive"]);
                    if (parent == null) SceneManager.MoveGameObjectToScene(go, _scene);
                    mark = go.GetComponent<AssembledObject>();
                    if (mark == null) mark = go.AddComponent<AssembledObject>();
                    mark.Id = id;
                    _known[id] = mark;
                    Created++;
                }
                else Updated++;
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);      // left behind when a script was renamed; prefabs with one cannot be saved
                go.name = (string)o["name"] ?? id;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = Util.V3(o["position"], Vector3.zero);
                go.transform.localEulerAngles = Util.V3(o["rotation"], Vector3.zero);
                if (o["scale"] != null || source == null) go.transform.localScale = Util.V3(o["scale"], Vector3.one);
                go.SetActive((bool?)o["active"] ?? true);          // also undoes a level integration that switched the placeholder level off
                if (o["tag"] != null) go.tag = (string)o["tag"];
                if (o["static"] != null) go.isStatic = (bool)o["static"];
                if (o["layer"] != null)
                {
                    int layer = LayerMask.NameToLayer((string)o["layer"]);
                    if (layer < 0) throw new StudioException($"{id}: layer '{o["layer"]}' does not exist; list it under 'layers'");
                    go.layer = layer;
                }
                if ((bool?)o["collider"] == false) foreach (var old in go.GetComponents<Collider>()) UnityEngine.Object.DestroyImmediate(old);
                foreach (var p in (o["components"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                {
                    var type = Util.Component(p.Name);
                    var comp = go.GetComponent(type);
                    if (comp == null) comp = go.AddComponent(type);
                    if (comp == null) throw new StudioException($"{id}: '{p.Name}' cannot be added (it conflicts with another component)");
                    // Unity finds a script by its file name. In memory such a component works, but the saved scene loses it.
                    if (comp is MonoBehaviour b && MonoScript.FromMonoBehaviour(b) is var script && (script == null || script.GetClass() != type))
                        throw new StudioException($"{id}: '{p.Name}' must be in a file named {type.Name}.cs, otherwise the saved scene has a missing script");
                    _fields.Add((go, comp, p.Name, p.Value as JObject ?? new JObject()));
                }
                Look(go, o);
                foreach (JObject child in (JArray)o["children"] ?? new JArray()) Object(child, go.transform);
                return go;
            }

            private static bool SameSource(GameObject go, string prefab, string primitive)
            {
                var src = PrefabUtility.GetCorrespondingObjectFromSource(go);
                if (prefab != null) return src != null && AssetDatabase.GetAssetPath(src) == prefab;
                if (src != null && PrefabUtility.IsOutermostPrefabInstanceRoot(go)) return false;
                var mf = go.GetComponent<MeshFilter>();
                return primitive == null || mf != null && mf.sharedMesh != null && mf.sharedMesh.name == primitive;
            }

            private static GameObject Make(string id, string prefab, string primitive)
            {
                if (prefab != null)
                {
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(Util.Asset(prefab)) ?? throw new StudioException($"{id}: prefab '{prefab}' does not exist");
                    return (GameObject)PrefabUtility.InstantiatePrefab(a);
                }
                if (primitive == null) return new GameObject(id);
                return Enum.TryParse<PrimitiveType>(primitive, out var t) ? GameObject.CreatePrimitive(t) : throw new StudioException($"{id}: unknown primitive '{primitive}'");
            }

            private static void Look(GameObject go, JObject o)
            {
                if (o["sprite"] != null)
                {
                    var s = go.GetComponent<SpriteRenderer>() ?? null;
                    if (s == null) s = go.AddComponent<SpriteRenderer>();
                    string v = (string)o["sprite"];
                    s.sprite = v.StartsWith("Assets/") ? AssetDatabase.LoadAssetAtPath<Sprite>(v) ?? throw new StudioException($"sprite '{v}' does not exist") : Materials.Shape(v);
                    s.color = Util.Color(o["color"], Color.white);
                    s.sortingOrder = (int?)o["order"] ?? 0;
                }
                else if ((o["color"] != null || o["material"] != null) && go.TryGetComponent<Renderer>(out var r))
                    r.sharedMaterial = o["material"] != null ? AssetDatabase.LoadAssetAtPath<Material>((string)o["material"]) ?? throw new StudioException($"material '{o["material"]}' does not exist")
                        : Materials.Get(Util.Color(o["color"], Color.white), (bool?)o["unlit"] ?? false);
            }

            public void RemoveOrphans()
            {
                foreach (var a in _known.Values.ToList())
                    if (a != null && !_seen.Contains(a.Id)) Remove(a);
            }

            private void Remove(AssembledObject a)
            {
                // Children made by hand survive the removal of their generated parent.
                foreach (Transform t in a.transform.Cast<Transform>().ToList())
                    if (t.GetComponent<AssembledObject>() == null && !PrefabUtility.IsPartOfPrefabInstance(t)  && PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == null && a.GetComponent<MeshFilter>() == null) t.SetParent(a.transform.parent, true);
                _known.Remove(a.Id);
                UnityEngine.Object.DestroyImmediate(a.gameObject);
                Removed++;
            }

            /// <summary>Second pass, because a field may refer to an object that is created later.</summary>
            public void Fields()
            {
                foreach (var f in _fields)
                {
                    var so = new SerializedObject(f.c);
                    foreach (var p in f.fields.Properties())
                    {
                        var sp = Find(so, p.Name);
                        // A struct such as Light.m_Shadows is set through the public property of the same name when the value is a plain one.
                        if (sp != null && sp.propertyType == SerializedPropertyType.Generic && !sp.isArray && p.Value is JValue) sp = null;
                        if (sp == null) { so.ApplyModifiedPropertiesWithoutUndo(); if (SetProperty(f.c, p)) { so.Update(); continue; } throw new StudioException($"{f.go.name}: {f.type} has no field '{p.Name}'"); }
                        Set(sp, p.Value, $"{f.go.name}.{f.type}.{p.Name}");
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            private static SerializedProperty Find(SerializedObject so, string name) =>
                so.FindProperty(name) ?? so.FindProperty("m_" + char.ToUpperInvariant(name[0]) + name.Substring(1));

            /// <summary>Built-in components often have a property whose serialized name differs, for example Camera.orthographicSize.</summary>
            private bool SetProperty(Component c, JProperty p)
            {
                var pi = c.GetType().GetProperty(p.Name);
                if (pi == null || !pi.CanWrite) return false;
                object v;
                if (pi.PropertyType == typeof(Color)) v = Util.Color(p.Value, Color.white);
                else if (pi.PropertyType == typeof(Vector3)) v = Util.V3(p.Value, Vector3.zero);
                else if (pi.PropertyType == typeof(Vector2)) v = (Vector2)Util.V3(p.Value, Vector3.zero);
                else if (pi.PropertyType == typeof(LayerMask)) v = (LayerMask)Mask(p.Value);
                else if (typeof(UnityEngine.Object).IsAssignableFrom(pi.PropertyType)) v = Ref((string)p.Value, pi.PropertyType, p.Name);
                else if (pi.PropertyType.IsEnum) v = Enum.TryParse(pi.PropertyType, (string)p.Value, true, out var e) ? e : throw new StudioException($"{c.name}.{p.Name}: '{p.Value}' is not one of {string.Join(", ", Enum.GetNames(pi.PropertyType))}");
                else v = p.Value.ToObject(pi.PropertyType);
                pi.SetValue(c, v);
                EditorUtility.SetDirty(c);
                return true;
            }

            private static int Mask(JToken v)
            {
                if (v.Type == JTokenType.Integer) return (int)v;
                int m = 0;
                foreach (var n in v is JArray a ? a.Select(x => (string)x) : new[] { (string)v })
                {
                    int l = LayerMask.NameToLayer(n);
                    if (l < 0) throw new StudioException($"layer '{n}' does not exist");
                    m |= 1 << l;
                }
                return m;
            }

            private void Set(SerializedProperty p, JToken v, string where)
            {
                switch (p.propertyType)
                {
                    case SerializedPropertyType.Integer: p.longValue = (long)v; break;
                    case SerializedPropertyType.Boolean: p.boolValue = (bool)v; break;
                    case SerializedPropertyType.Float: p.doubleValue = (double)v; break;
                    case SerializedPropertyType.String: p.stringValue = (string)v; break;
                    case SerializedPropertyType.Color: p.colorValue = Util.Color(v, Color.white); break;
                    case SerializedPropertyType.Vector2: p.vector2Value = Util.V3(v, Vector3.zero); break;
                    case SerializedPropertyType.Vector3: p.vector3Value = Util.V3(v, Vector3.zero); break;
                    case SerializedPropertyType.LayerMask: p.intValue = Mask(v); break;
                    case SerializedPropertyType.Enum:
                        if (v.Type == JTokenType.Integer) { p.intValue = (int)v; break; }
                        int i = Array.FindIndex(p.enumNames, n => string.Equals(n.Replace(" ", ""), ((string)v).Replace(" ", ""), StringComparison.OrdinalIgnoreCase));   // built-in enums have names such as "Solid Color"
                        if (i < 0) throw new StudioException($"{where}: '{v}' is not one of {string.Join(", ", p.enumNames)}");
                        p.enumValueIndex = i;
                        break;
                    case SerializedPropertyType.ObjectReference:
                        p.objectReferenceValue = v.Type == JTokenType.Null ? null : Ref((string)v, null, where);
                        if (v.Type != JTokenType.Null && p.objectReferenceValue == null) throw new StudioException($"{where}: '{v}' has the wrong type for this field ({p.type})");
                        break;
                    default:
                        if (p.isArray && v is JArray a)
                        {
                            p.arraySize = a.Count;
                            for (int k = 0; k < a.Count; k++) Set(p.GetArrayElementAtIndex(k), a[k], $"{where}[{k}]");
                        }
                        else if (v is JObject o)
                            foreach (var q in o.Properties()) Set(p.FindPropertyRelative(q.Name) ?? throw new StudioException($"{where}: no field '{q.Name}'"), q.Value, where + "." + q.Name);
                        else throw new StudioException($"{where}: fields of type {p.propertyType} are not supported");
                        break;
                }
            }

            /// <summary>"@id" or "@id:Component" for scene objects, otherwise an asset path. The Component suffix is found by field type when it is left out.</summary>
            private UnityEngine.Object Ref(string v, Type want, string where)
            {
                if (!v.StartsWith("@"))
                {
                    var asset = AssetDatabase.LoadAssetAtPath(Util.Asset(v), want ?? typeof(UnityEngine.Object)) ?? throw new StudioException($"{where}: asset '{v}' does not exist");
                    return asset is Texture2D ? AssetDatabase.LoadAssetAtPath<Sprite>(v) ?? asset : asset;
                }
                var parts = v.Substring(1).Split(':');
                if (!_known.TryGetValue(parts[0], out var a)) throw new StudioException($"{where}: no object with id '{parts[0]}'");
                if (parts.Length == 1) return want != null && typeof(Component).IsAssignableFrom(want) ? a.GetComponent(want) : (UnityEngine.Object)a.gameObject;
                return a.GetComponent(Util.Component(parts[1])) ?? throw new StudioException($"{where}: '{parts[0]}' has no {parts[1]}");
            }
        }
    }
}
