using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Entry point of Development Studio: Unity -batchmode -executeMethod AIGameStudio.Tools.StudioCli.Run -aigsRequest in.json -aigsResult out.json
    /// The request is {"commands": [{"command": "assemble_scene", ...}, ...]}; commands run in order and stop at the first failure.
    /// </summary>
    public static class StudioCli
    {
        private static readonly Dictionary<string, Func<JObject, object>> Commands = new Dictionary<string, Func<JObject, object>>
        {
            ["setup_project"] = ProjectSetup.Run,
            ["assemble_scene"] = SceneAssembler.Run,
            ["import_asset"] = AssetIntegrator.Run,
            ["integrate_level"] = LevelIntegrator.Run,
            ["integrate_ui"] = UiIntegrator.Run,
            ["integrate_audio"] = AudioIntegrator.Run,
            ["inspect_project"] = ProjectInspector.Run,
            ["scene_structure"] = ProjectInspector.Scene,
            ["screenshot"] = Screenshots.Run,
            ["build"] = BuildRunner.Run,
        };

        public static IEnumerable<string> Names => Commands.Keys;

        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            string request = Arg(args, "-aigsRequest"), result = Arg(args, "-aigsResult");
            var response = Execute(JObject.Parse(File.ReadAllText(request)));
            File.WriteAllText(result, response.ToString(Formatting.Indented));
            if (Application.isBatchMode) EditorApplication.Exit((bool)response["ok"] ? 0 : 3);
        }

        public static JObject Execute(JObject request)
        {
            var results = new JArray();
            bool ok = true;
            foreach (JObject c in (JArray)request["commands"])
            {
                string name = (string)c["command"];
                var entry = new JObject { ["command"] = name };
                results.Add(entry);
                try
                {
                    if (!Commands.TryGetValue(name ?? "", out var run)) throw new StudioException($"unknown command '{name}'; known: {string.Join(", ", Commands.Keys)}");
                    entry["output"] = JToken.FromObject(run(c) ?? new object());
                    entry["ok"] = true;
                }
                catch (Exception e)
                {
                    ok = false;
                    entry["ok"] = false;
                    entry["error"] = new JObject { ["message"] = e.Message, ["expected"] = e is StudioException, ["detail"] = e is StudioException ? null : e.ToString() };
                    break;
                }
            }
            AssetDatabase.SaveAssets();
            return new JObject { ["ok"] = ok, ["unity_version"] = Application.unityVersion, ["results"] = results };
        }

        private static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : throw new StudioException($"missing argument {name}");
        }
    }

    /// <summary>A problem in the request that the caller can fix.</summary>
    public sealed class StudioException : Exception { public StudioException(string message) : base(message) { } }

    internal static class Util
    {
        public static string Need(this JObject o, string key) => (string)o[key] ?? throw new StudioException($"'{key}' is required");
        public static float[] Floats(JToken t) => t is JArray a ? a.Select(x => (float)x).ToArray() : null;
        public static Vector3 V3(JToken t, Vector3 fallback)
        {
            if (t == null || t.Type == JTokenType.Null) return fallback;
            if (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) return Vector3.one * (float)t;
            if (t is JObject o) return new Vector3((float?)o["x"] ?? 0, (float?)o["y"] ?? 0, (float?)o["z"] ?? 0);
            var f = Floats(t);
            return f != null && f.Length >= 2 ? new Vector3(f[0], f[1], f.Length > 2 ? f[2] : 0) : throw new StudioException($"'{t}' is not a vector");
        }
        public static Color Color(JToken t, Color fallback)
        {
            if (t == null) return fallback;
            if (t.Type == JTokenType.String) return ColorUtility.TryParseHtmlString((string)t, out var c) ? c : throw new StudioException($"'{t}' is not a colour");
            var f = Floats(t);
            return new Color(f[0], f[1], f[2], f.Length > 3 ? f[3] : 1);
        }
        public static void Folder(string path)
        {
            path = path.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            Folder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        /// <summary>Project-relative path below Assets, or an error. Requests may come from other programs.</summary>
        public static string Asset(string path)
        {
            string p = path.Replace('\\', '/');
            if (!(p == "Assets" || p.StartsWith("Assets/")) || p.Split('/').Contains("..")) throw new StudioException($"'{path}' must be inside Assets");
            return p;
        }
        private static Dictionary<string, Type> _types;
        public static Type Component(string name)
        {
            if (_types == null)
            {
                _types = new Dictionary<string, Type>();
                foreach (var t in TypeCache.GetTypesDerivedFrom<Component>())
                {
                    if (t.IsAbstract) continue;
                    _types[t.FullName] = t;
                    if (!_types.TryGetValue(t.Name, out var old) || Rank(t) < Rank(old)) _types[t.Name] = t;
                }
            }
            return _types.TryGetValue(name, out var r) ? r : throw new StudioException($"component '{name}' does not exist (is its module installed, and does the project compile?)");
        }
        // Project code wins over the framework, and both win over Unity, when a short name is ambiguous.
        private static int Rank(Type t)
        {
            string a = t.Assembly.GetName().Name;
            return a.StartsWith("Unity") ? 2 : a.StartsWith("AIGS.") ? 1 : 0;
        }
    }
}
