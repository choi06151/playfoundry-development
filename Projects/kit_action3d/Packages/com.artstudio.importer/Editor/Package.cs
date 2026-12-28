using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace ArtStudio.Importer
{
    internal sealed class ClipInfo
    {
        public string Name, Take;
        public int Frames;
        public float Fps, Speed;
        public bool Loop, RootMotion;
        public List<KeyValuePair<float, string>> Events = new List<KeyValuePair<float, string>>();   // seconds, name
        public float Length => Frames / Math.Max(Fps, 0.001f);
    }

    internal sealed class SpriteSet
    {
        public string Name, Folder;     // Folder is a project path
        public Json Meta;
    }

    /// <summary>import.json plus where its files live inside the project.</summary>
    internal sealed class Package
    {
        public const string Receiver = "OnArtStudioEvent";
        public string Asset, Root;
        public Json Manifest;
        public List<string> Models = new List<string>();
        public List<ClipInfo> Clips = new List<ClipInfo>();
        public List<SpriteSet> Sprites = new List<SpriteSet>();
        public List<string> Notes = new List<string>();

        public bool Humanoid => Manifest["model"]["humanoid"].Bool();
        public string Texture(string slot) => Manifest["textures"][slot].Str() is string p ? $"{Root}/{Clean(p)}" : null;
        public string PrefabPath(string name) => $"{Root}/Prefabs/{name}.prefab";
        public string ControllerPath => $"{Root}/Animations/{Asset}.controller";
        public string MaterialPath => $"{Root}/Materials/{Asset}.mat";
        public string ModelName(string modelPath) => Models.Count == 1 ? Asset : Path.GetFileNameWithoutExtension(modelPath);

        /// <summary>Copies every file named by import.json into the project. With source == null the files already copied are used.</summary>
        public static Package Load(string source, string root)
        {
            var from = source ?? Path.GetFullPath(root);
            var manifestFile = Path.Combine(from, "Metadata", "import.json");
            if (!File.Exists(manifestFile)) throw new ImportError($"no Metadata/import.json in {from}");
            var m = Json.Parse(File.ReadAllText(manifestFile));
            if (m["schema"].Str() != "artstudio/import@1") throw new ImportError($"unsupported schema '{m["schema"].Str()}', expected artstudio/import@1");
            var asset = m["asset"].Str("");
            if (asset.Length == 0 || asset.Any(c => !(char.IsLetterOrDigit(c) || c == '_' || c == '-')))
                throw new ImportError($"asset name '{asset}' may only hold letters, digits, _ and -");
            var p = new Package { Asset = asset, Root = root ?? $"Assets/ArtStudio/{asset}", Manifest = m };
            Action<string> copy = rel => { if (source != null) Copy(source, p.Root, rel); };
            copy("Metadata/import.json");
            foreach (var f in m["model"]["files"].Items.Select(x => Clean(x.Str())))
            {
                if (!f.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;       // GLB copies of the same models are for other tools
                copy(f); p.Models.Add($"{p.Root}/{f}");
            }
            if (m["model"].Exists && p.Models.Count == 0) throw new ImportError("model.files has no .fbx file");
            foreach (var t in m["textures"].Pairs) copy(Clean(t.Value.Str()));
            foreach (var c in m["clips"].Items)
                p.Clips.Add(new ClipInfo
                {
                    Name = c["name"].Str(), Take = c["take"].Str(), Frames = c["frames"].Int(), Fps = c["fps"].Num(30), Loop = c["loop"].Bool(),
                    RootMotion = c["root_motion"].Bool(), Speed = c["speed"].Num(),
                    Events = c["events"].Items.Select(e => new KeyValuePair<float, string>(e["time"].Num(), e["name"].Str())).ToList()
                });
            foreach (var s in m["sprites"].Items)
            {
                var meta = Clean(s["metadata"].Str());
                var folder = Path.GetDirectoryName(meta).Replace('\\', '/');
                copy(meta);
                var set = new SpriteSet { Name = s["set"].Str(), Folder = $"{p.Root}/{folder}".TrimEnd('/'), Meta = Json.Parse(File.ReadAllText(Path.Combine(from, meta))) };
                if (set.Meta["schema"].Str() != "artstudio/sprites@1") throw new ImportError($"{meta}: unsupported schema '{set.Meta["schema"].Str()}'");
                foreach (var sheet in set.Meta["sheets"].Items) copy(Clean($"{folder}/{sheet["image"].Str()}"));
                p.Sprites.Add(set);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return p;
        }

        /// <summary>Normalises a package path and rejects anything that leaves the package folder.</summary>
        public static string Clean(string rel)
        {
            var parts = (rel ?? "").Replace('\\', '/').Split('/').Where(x => x != "" && x != ".").ToArray();
            if (parts.Length == 0 || parts.Contains("..") || Path.IsPathRooted(rel)) throw new ImportError($"path '{rel}' is not inside the package");
            return string.Join("/", parts);
        }

        static void Copy(string source, string root, string rel)
        {
            string src = Path.Combine(source, rel), dst = Path.GetFullPath($"{root}/{rel}");
            if (!File.Exists(src)) throw new ImportError($"file named in the manifest is missing: {rel}");
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            var bytes = File.ReadAllBytes(src);
            if (!File.Exists(dst) || !bytes.SequenceEqual(File.ReadAllBytes(dst))) File.WriteAllBytes(dst, bytes);   // unchanged files are not reimported
        }

        public static void Folder(string assetPath) => Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(assetPath)));
    }

    internal sealed class ImportError : Exception { public ImportError(string message) : base(message) { } }
}
