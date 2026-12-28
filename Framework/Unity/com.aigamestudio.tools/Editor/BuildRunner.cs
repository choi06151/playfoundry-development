using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AIGameStudio.Tools
{
    public static class BuildRunner
    {
        public static object Run(JObject c)
        {
            string platform = c.Need("platform").ToLowerInvariant(), output = c.Need("output");
            var (target, group, file) = platform switch
            {
                "windows" => (BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, $"{Safe(PlayerSettings.productName)}.exe"),
                "webgl" => (BuildTarget.WebGL, BuildTargetGroup.WebGL, ""),
                "android" => (BuildTarget.Android, BuildTargetGroup.Android, $"{Safe(PlayerSettings.productName)}.apk"),
                _ => throw new StudioException($"platform '{platform}' is not supported here; use windows, webgl or android"),
            };
            if (!BuildPipeline.IsBuildTargetSupported(group, target)) throw new StudioException($"the build module for {platform} is not installed");
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
            if (scenes.Length == 0) throw new StudioException("no scene is enabled in the build settings");
            if (c["version"] != null) PlayerSettings.bundleVersion = (string)c["version"];
            if (c["build_number"] != null) PlayerSettings.Android.bundleVersionCode = (int)c["build_number"];
            bool dev = (bool?)c["development"] ?? false;
            if (platform == "windows" && c["scripting_backend"] != null)
                PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, (string)c["scripting_backend"] == "il2cpp" ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
            Directory.CreateDirectory(output);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, target = target, targetGroup = group, locationPathName = Path.Combine(output, file),
                options = dev ? BuildOptions.Development : BuildOptions.None,
            });
            var s = report.summary;
            var messages = report.steps.SelectMany(x => x.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception).Select(m => m.content).Distinct().Take(30).ToArray();
            if (s.result != BuildResult.Succeeded) throw new StudioException($"build {s.result}: {string.Join("\n", messages)}");
            return new { platform, output = s.outputPath, bytes = (long)s.totalSize, seconds = Math.Round(s.totalTime.TotalSeconds, 1), errors = s.totalErrors, warnings = s.totalWarnings, development = dev, scenes, version = PlayerSettings.bundleVersion };
        }

        private static string Safe(string n) { foreach (char x in Path.GetInvalidFileNameChars()) n = n.Replace(x, '_'); return n; }
    }

    /// <summary>Renders a scene without Play Mode, for a quick look at the layout.</summary>
    public static class Screenshots
    {
        public static object Run(JObject c)
        {
            string output = c.Need("output");
            if (c["scene"] != null) UnityEditor.SceneManagement.EditorSceneManager.OpenScene(Util.Asset((string)c["scene"]));
            var cam = UnityEngine.Object.FindFirstObjectByType<Camera>() ?? throw new StudioException("the scene has no camera");
            int w = (int?)c["width"] ?? 1280, h = (int?)c["height"] ?? 720;
            var rt = new RenderTexture(w, h, 24);
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            bool async = ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;            // otherwise a fresh shader is drawn with a placeholder
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    foreach (var m in r.sharedMaterials) if (m != null) for (int p = 0; p < m.passCount; p++) ShaderUtil.CompilePass(m, p, true);
                cam.targetTexture = rt;
                cam.Render(); cam.Render();
                RenderTexture.active = rt;
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllBytes(output, t.EncodeToPNG());
            }
            finally { ShaderUtil.allowAsyncCompilation = async; cam.targetTexture = null; RenderTexture.active = null; UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(t); }
            return new { output, width = w, height = h };
        }
    }
}
