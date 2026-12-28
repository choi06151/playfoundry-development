using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Brings loose model, texture and audio files into the project and checks them. Packages of Art Studio go through Art Studio's own importer first
    /// (see Adapters); this then only verifies the result. Turning a visual into a game object is done by a prefab entry of a scene specification.
    /// </summary>
    public static class AssetIntegrator
    {
        public static object Run(JObject c)
        {
            string target = Util.Asset(c.Need("target"));
            if (c["source"] != null)
            {
                string source = (string)c["source"];
                if (!File.Exists(source)) throw new StudioException($"'{source}' does not exist");
                Util.Folder(Path.GetDirectoryName(target));
                File.Copy(source, target, true);
                AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport);
            }
            var importer = AssetImporter.GetAtPath(target) ?? throw new StudioException($"Unity has no importer for '{target}'");
            var o = c["settings"] as JObject ?? new JObject();
            if (importer is TextureImporter t) Texture(t, o);
            else if (importer is ModelImporter m)
            {
                m.useFileScale = true;
                m.globalScale = (float?)o["scale"] ?? 1;
                m.isReadable = false;
                if (o["rig"] != null) m.animationType = (ModelImporterAnimationType)Enum.Parse(typeof(ModelImporterAnimationType), (string)o["rig"], true);
                m.SaveAndReimport();
            }
            return Check(target, o);
        }

        private static void Texture(TextureImporter t, JObject o)
        {
            if ((string)o["type"] == "sprite")
            {
                t.textureType = TextureImporterType.Sprite;
                t.spritePixelsPerUnit = (float?)o["pixels_per_unit"] ?? 100;
                t.mipmapEnabled = false;
                if ((bool?)o["pixel_art"] == true) { t.filterMode = FilterMode.Point; t.textureCompression = TextureImporterCompression.Uncompressed; }
                var cell = Util.Floats(o["slice"]);
                t.spriteImportMode = cell == null ? SpriteImportMode.Single : SpriteImportMode.Multiple;
                t.SaveAndReimport();
                if (cell != null) Slice(t, (int)cell[0], (int)cell[1]);
                return;
            }
            if ((string)o["type"] == "normal") t.textureType = TextureImporterType.NormalMap;
            t.sRGBTexture = (bool?)o["srgb"] ?? t.textureType == TextureImporterType.Default;
            t.maxTextureSize = (int?)o["max_size"] ?? 2048;
            t.SaveAndReimport();
        }

        private static void Slice(TextureImporter t, int w, int h)
        {
            t.GetSourceTextureWidthAndHeight(out int tw, out int th);
            if (w <= 0 || h <= 0 || tw % w != 0 || th % h != 0) throw new StudioException($"a {tw}x{th} sheet cannot be cut into {w}x{h} cells");
            string name = Path.GetFileNameWithoutExtension(t.assetPath);
#pragma warning disable 618   // the replacement lives in com.unity.2d.sprite, which 3D projects do not have
            var list = new List<SpriteMetaData>();
            for (int y = th / h - 1; y >= 0; y--) for (int x = 0; x < tw / w; x++) list.Add(new SpriteMetaData { name = $"{name}_{list.Count}", rect = new Rect(x * w, y * h, w, h), alignment = 0, pivot = new Vector2(0.5f, 0.5f) });
            t.spritesheet = list.ToArray();
#pragma warning restore 618
            t.SaveAndReimport();
        }

        private static object Check(string path, JObject expected)
        {
            var problems = new List<string>();
            var info = new JObject { ["asset"] = path };
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
            {
                var rs = go.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) problems.Add("the model has no renderer");
                else
                {
                    var b = rs[0].bounds;
                    foreach (var r in rs) b.Encapsulate(r.bounds);
                    info["size"] = new JArray(b.size.x, b.size.y, b.size.z);
                    info["bottom"] = b.min.y;
                    float? want = (float?)expected["expected_height"];
                    if (want.HasValue && Mathf.Abs(Mathf.Max(b.size.x, b.size.y, b.size.z) - want.Value) > want.Value * 0.15f) problems.Add($"the largest side is {Mathf.Max(b.size.x, b.size.y, b.size.z):0.##} m, expected about {want.Value:0.##} m: wrong scale or units");
                    if (rs.Any(r => r.sharedMaterials.Any(m => m == null))) problems.Add("a renderer has no material");
                }
                info["triangles"] = go.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh).Concat(go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => s.sharedMesh)).Where(m => m != null).Sum(m => Enumerable.Range(0, m.subMeshCount).Sum(i => (long)m.GetIndexCount(i) / 3));
                info["bones"] = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Sum(s => s.bones.Length);
            }
            info["clips"] = new JArray(AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(a => !a.name.StartsWith("__preview")).Select(a => a.name));
            info["sprites"] = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().Count();
            info["problems"] = new JArray(problems);
            return info;
        }
    }
}
