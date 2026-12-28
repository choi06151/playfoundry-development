using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ArtStudio.Importer
{
    /// <summary>Entry points. The importer reads only Metadata/import.json and the sprites.json files it names.</summary>
    public static class ArtStudioImporter
    {
        const string SourceFile = "Library/ArtStudio/{0}.source.txt";

        /// <summary>Unity -batchmode -projectPath P -executeMethod ArtStudio.Importer.ArtStudioImporter.ImportFromCommandLine
        /// -artstudioPackage DIR -artstudioReport FILE [-artstudioPreview PNG]. Do not pass -quit.</summary>
        public static void ImportFromCommandLine()
        {
            var report = new Report();
            string reportFile = null;
            try
            {
                var args = Environment.GetCommandLineArgs();
                Func<string, string> arg = name => { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; };
                reportFile = arg("-artstudioReport");
                var package = arg("-artstudioPackage") ?? throw new ImportError("missing -artstudioPackage <folder>");
                Import(package, report, arg("-artstudioPreview"));
            }
            catch (Exception e) { report.Fail(e); }
            try { if (reportFile != null) report.Save(reportFile); }
            catch (Exception e) { Debug.LogException(e); report.Fail(e); }
            Debug.Log("[ArtStudio] " + (report.Ok ? "OK" : "FAILED") + "\n" + report.Summary());
            EditorApplication.Exit(report.Ok ? 0 : 1);
        }

        [MenuItem("Art Studio/Import Package...", false, 1)]
        static void ImportMenu()
        {
            var folder = EditorUtility.OpenFolderPanel("Choose an asset package (the folder that holds Metadata/import.json)", "", "");
            if (!string.IsNullOrEmpty(folder)) Interactive(new[] { (folder, (string)null) });
        }

        /// <summary>Reimports the selected assets under Assets/ArtStudio, or all of them. Uses the original package folder while it still exists.</summary>
        [MenuItem("Art Studio/Reimport", false, 2)]
        static void ReimportMenu()
        {
            const string home = "Assets/ArtStudio/";
            var names = Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(p => p.StartsWith(home)).Select(p => p.Substring(home.Length).Split('/')[0]).Distinct().ToList();
            if (names.Count == 0 && Directory.Exists(home)) names = Directory.GetDirectories(home).Select(Path.GetFileName).ToList();
            Interactive(names.Where(n => File.Exists($"{home}{n}/Metadata/import.json")).Select(n =>
            {
                var saved = string.Format(SourceFile, n);
                var source = File.Exists(saved) ? File.ReadAllText(saved) : null;
                return source != null && File.Exists(Path.Combine(source, "Metadata/import.json")) ? (source, null) : ((string)null, home + n);
            }));
        }

        static void Interactive(IEnumerable<(string source, string root)> jobs)
        {
            foreach (var (source, root) in jobs.ToList())
            {
                var report = new Report();
                try
                {
                    EditorUtility.DisplayProgressBar("Art Studio", $"Importing {source ?? root}", 0.5f);
                    Import(source, report, null, root);
                }
                catch (Exception e) { report.Fail(e); }
                finally { EditorUtility.ClearProgressBar(); }
                if (report.Ok) Debug.Log("[ArtStudio] imported\n" + report.Summary());
                else Debug.LogError("[ArtStudio] import has problems\n" + report.Summary());
            }
        }

        static void Import(string source, Report report, string preview, string root = null)
        {
            var package = Package.Load(source, root);
            report.Data["asset"] = package.Asset;
            report.Data["project_folder"] = package.Root;
            report.Data["notes"] = package.Notes;
            if (source != null)
            {
                Directory.CreateDirectory("Library/ArtStudio");
                File.WriteAllText(string.Format(SourceFile, package.Asset), Path.GetFullPath(source));
            }
            if (package.Models.Count > 0) ModelBuilder.Build(package);
            foreach (var set in package.Sprites) SpriteBuilder.Build(package, set);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (package.Models.Count > 0) ModelVerifier.Run(package, report, preview);
            foreach (var set in package.Sprites) SpriteVerifier.Run(package, set, report);
            if (!report.HasChecks) throw new ImportError("import.json has neither a model nor sprites");
        }
    }

    internal sealed class Report
    {
        readonly List<object> checks = new List<object>();
        readonly List<string> lines = new List<string>();
        public readonly Dictionary<string, object> Data = new Dictionary<string, object>();
        public bool Ok { get; private set; } = true;
        public bool HasChecks => checks.Count > 0;

        public void Check(string name, bool ok, string detail)
        {
            Ok &= ok;
            checks.Add(new Dictionary<string, object> { ["name"] = name, ["ok"] = ok, ["detail"] = detail });
            lines.Add($"{(ok ? "ok  " : "FAIL")} {name}: {detail}");
        }

        public void Fail(Exception e)
        {
            Ok = false;
            Data["error"] = e is ImportError ? e.Message : e.ToString();
            lines.Add("FAIL " + Data["error"]);
        }

        public string Summary() => string.Join("\n", lines);

        public void Save(string file)
        {
            var all = new Dictionary<string, object> { ["ok"] = Ok, ["unity_version"] = Application.unityVersion, ["graphics"] = SystemInfo.graphicsDeviceType.ToString(),
                ["render_pipeline"] = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is var rp && rp != null ? rp.GetType().Name : "Built-in" };
            foreach (var p in Data) all[p.Key] = p.Value;
            all["checks"] = checks;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
            File.WriteAllText(file, Json.Write(all));
        }
    }
}
