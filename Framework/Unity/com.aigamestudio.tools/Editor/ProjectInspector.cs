using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>Facts that only the engine knows for sure. File-level analysis is done outside, without starting Unity.</summary>
    public static class ProjectInspector
    {
        public static object Run(JObject c)
        {
            string[] Find(string filter) => AssetDatabase.FindAssets(filter, new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x => x).ToArray();
            var problems = new List<string>();
            foreach (var p in Find("t:Prefab"))
            {
                var g = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                foreach (var t in g.GetComponentsInChildren<Transform>(true)) if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) problems.Add($"{p}: missing script on {t.name}");
            }
            return new
            {
                product = PlayerSettings.productName, version = PlayerSettings.bundleVersion, target = EditorUserBuildSettings.activeBuildTarget.ToString(),
                render_pipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline ? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline.GetType().Name : "built-in",
                scenes_in_build = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                scenes = Find("t:Scene"), prefabs = Find("t:Prefab"), scriptable_objects = Find("t:ScriptableObject"),
                assemblies = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Where(a => a.sourceFiles.Any(f => f.StartsWith("Assets/") || f.Contains("com.aigamestudio")))
                    .Select(a => new { name = a.name, files = a.sourceFiles.Length, references = a.assemblyReferences.Select(r => r.name).Where(r => !r.StartsWith("Unity")).ToArray() }).ToArray(),
                platforms = new[] { (BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64), (BuildTargetGroup.WebGL, BuildTarget.WebGL), (BuildTargetGroup.Android, BuildTarget.Android), (BuildTargetGroup.iOS, BuildTarget.iOS) }
                    .ToDictionary(p => p.Item2.ToString(), p => BuildPipeline.IsBuildTargetSupported(p.Item1, p.Item2)),
                problems,
            };
        }

        public static object Scene(JObject c)
        {
            var scene = EditorSceneManager.OpenScene(Util.Asset(c.Need("scene")));
            object Node(Transform t, int depth) => new
            {
                name = t.name, active = t.gameObject.activeSelf, position = new[] { t.position.x, t.position.y, t.position.z },
                components = t.GetComponents<Component>().Where(x => !(x is Transform)).Select(x => x == null ? "<missing>" : x.GetType().Name).ToArray(),
                children = depth <= 0 ? null : t.Cast<Transform>().Take(200).Select(x => Node(x, depth - 1)).ToArray(),
            };
            int max = (int?)c["depth"] ?? 3;
            return new { scene = scene.path, roots = scene.GetRootGameObjects().Select(r => Node(r.transform, max)).ToArray(), problems = SceneAssembler.Validate(scene) };
        }
    }
}
