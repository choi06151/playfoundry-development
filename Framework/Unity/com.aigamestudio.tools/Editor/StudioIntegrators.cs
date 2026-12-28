using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
#if AIGS_UISTUDIO
using UnityEngine.EventSystems;
#endif
#if AIGS_SIGNALS
using AIGameStudio.Signals;
#endif

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Puts the screens of UI Studio into a game scene. UI Studio's own builder makes the prefabs; this moves its canvas next to the game and connects it to
    /// GameSignals. The example values of UI Studio stay out, so a number on the screen is always one of the game. Doing it again replaces the old canvas.
    /// </summary>
    public static class UiIntegrator
    {
        public static object Run(JObject c)
        {
#if AIGS_SIGNALS && AIGS_UISTUDIO
            string bundle = Util.Asset(c.Need("bundle")), home = Path.GetDirectoryName(bundle).Replace('\\', '/'), source = home + "/Main.unity", scenePath = Util.Asset(c.Need("scene"));
            if (!File.Exists(bundle)) throw new StudioException($"'{bundle}' does not exist");
            if (!File.Exists(scenePath)) throw new StudioException($"the scene '{scenePath}' does not exist");
            object built = null;
            if (((bool?)c["build"] ?? true) || !File.Exists(source)) built = JToken.Parse(UIStudio.Json.Write(UIStudio.Editing.UIStudioBuilder.Build(File.ReadAllText(bundle))));

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            foreach (var old in Object.FindObjectsByType<UIStudioLink>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            var from = EditorSceneManager.OpenScene(source, OpenSceneMode.Additive);
            var root = from.GetRootGameObjects().Select(g => g.GetComponent<UIStudio.UIRoot>()).FirstOrDefault(r => r != null) ?? throw new StudioException($"'{source}' has no UIRoot");
            SceneManager.MoveGameObjectToScene(root.gameObject, scene);
            EditorSceneManager.CloseScene(from, true);                         // never saved: the scene of UI Studio stays as it was built

            root.name = "UI Studio";
            string own = home + "/own_state.json";
            root.sampleData = File.Exists(own) ? AssetDatabase.LoadAssetAtPath<TextAsset>(own) : null;
            var link = root.gameObject.AddComponent<UIStudioLink>();
            var kinds = (c["screens"] as JArray ?? new JArray()).Select(s => new UIStudioLink.ScreenKind { id = (string)s["id"], kind = (string)s["type"], playing = (string)s["type"] == "hud" }).ToArray();
            link.Configure(kinds, (c["own_keys"] as JArray ?? new JArray()).Select(k => (string)k));
            // The placeholder HUD of a kit makes its own EventSystem only while it is used, so the scene has to have one now.
            if (Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include) == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule)).transform.SetParent(root.transform, false);
            var problems = SceneAssembler.Validate(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new StudioException($"could not save {scenePath}");
            return new { scene = scenePath, canvas = root.name, screens = kinds.Select(k => k.id).ToArray(), start = root.GetComponent<UIStudio.UIScreens>().start, builder = built, problems };
#else
            throw new StudioException("integrate_ui needs the packages com.uistudio.core and com.aigamestudio.signals in this project");
#endif
        }
    }

    /// <summary>Imports a package of Audio Studio with its own importer, puts its service into the game scene and connects it to GameSignals. Doing it again replaces the old service.</summary>
    public static class AudioIntegrator
    {
        public static object Run(JObject c)
        {
#if AIGS_SIGNALS && AIGS_AUDIOSTUDIO
            string project = c.Need("audio_project"), scenePath = Util.Asset(c.Need("scene")), prefabPath = Util.Asset($"Assets/AIGSAudio/{project}/{project}_Audio.prefab");
            if (!File.Exists(scenePath)) throw new StudioException($"the scene '{scenePath}' does not exist");
            object imported = null;
            if (c["package"] != null && (((bool?)c["import"] ?? true) || !File.Exists(prefabPath)))
            {
                var r = AIGameStudio.Audio.Editor.AudioPackageImporter.Import((string)c["package"]);
                if (!r.ok) throw new StudioException("Audio Studio's importer found problems: " + string.Join("; ", r.problems));
                imported = new { r.clips, r.events, r.groups, r.buses, r.library };
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) ?? throw new StudioException($"'{prefabPath}' does not exist; import the package first");

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            foreach (var old in Object.FindObjectsByType<AudioStudioLink>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            go.name = "Audio Studio";
            var pairs = ((c["pairs"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>()).Select(p => new AudioStudioLink.Pair { cue = p.Name, sound = (string)p.Value }).ToArray();
            go.AddComponent<AudioStudioLink>().Configure(pairs);
            var problems = SceneAssembler.Validate(scene);
            if (Object.FindFirstObjectByType<AudioListener>(FindObjectsInactive.Include) == null) problems.Add("the scene has no AudioListener, so nothing can be heard");
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new StudioException($"could not save {scenePath}");
            return new { scene = scenePath, prefab = prefabPath, pairs = pairs.Length, import = imported, problems };
#else
            throw new StudioException("integrate_audio needs the packages com.aigamestudio.audio and com.aigamestudio.signals in this project");
#endif
        }
    }
}
