using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.U2D;

namespace ArtStudio.Importer
{
    /// <summary>Slices the sheets of one sprites.json and builds clips, a directional controller, a prefab and an atlas.</summary>
    internal static class SpriteBuilder
    {
        static readonly Dictionary<string, Vector2> Compass = new Dictionary<string, Vector2>
        {
            ["S"] = new Vector2(0, -1), ["SW"] = new Vector2(-1, -1).normalized, ["W"] = new Vector2(-1, 0), ["NW"] = new Vector2(-1, 1).normalized,
            ["N"] = new Vector2(0, 1), ["NE"] = new Vector2(1, 1).normalized, ["E"] = new Vector2(1, 0), ["SE"] = new Vector2(1, -1).normalized
        };

        public static Vector2? Direction(string name) => Compass.TryGetValue(name, out var v) ? v : (Vector2?)null;
        public static string BaseName(Package p, SpriteSet s) => $"{p.Asset}_{s.Name}";
        public static string ClipPath(Package p, SpriteSet s, string clip, string dir) => $"{s.Folder}/Animations/{BaseName(p, s)}_{clip}_{dir}.anim";
        public static string ControllerPath(Package p, SpriteSet s) => $"{s.Folder}/Animations/{BaseName(p, s)}.controller";
        public static bool AtlasV2 => EditorSettings.spritePackerMode != SpritePackerMode.BuildTimeOnlyAtlas && EditorSettings.spritePackerMode != SpritePackerMode.AlwaysOnAtlas;
        public static string AtlasPath(Package p, SpriteSet s) => $"{s.Folder}/{BaseName(p, s)}.{(AtlasV2 ? "spriteatlasv2" : "spriteatlas")}";
        public static IEnumerable<Json> Frames(SpriteSet s, string clip, string dir) =>
            s.Meta["frames"].Items.Where(f => f["clip"].Str() == clip && f["direction"].Str() == dir).OrderBy(f => f["index"].Int());
        public static List<string> Directions(SpriteSet s) => s.Meta["directions"].Items.Select(d => d.Str()).ToList();
        public static Dictionary<string, Sprite> Sprites(SpriteSet s) =>
            s.Meta["sheets"].Items.SelectMany(h => AssetDatabase.LoadAllAssetsAtPath($"{s.Folder}/{h["image"].Str()}")).OfType<Sprite>().ToDictionary(x => x.name);

        public static void Build(Package p, SpriteSet s)
        {
            foreach (var sheet in s.Meta["sheets"].Items) Slice(s, sheet);
            var sprites = Sprites(s);
            var dirs = Directions(s);
            var states = new List<ControllerBuilder.State>();
            foreach (var sheet in s.Meta["sheets"].Items)
            {
                var name = sheet["clip"].Str();
                var clips = dirs.Where(d => Frames(s, name, d).Any()).ToDictionary(d => d, d => BuildClip(p, s, sheet, d, sprites));
                if (clips.Count == 0) throw new ImportError($"sprite clip {name} has no frames");
                var state = new ControllerBuilder.State { Name = name, Loop = sheet["loop"].Bool(), Speed = p.Clips.FirstOrDefault(c => c.Name == name)?.Speed ?? 0, Motion = clips.Values.First() };
                var known = clips.Where(c => Direction(c.Key) != null).ToList();
                if (known.Count > 1) state.Fill = (ac, st) => st.motion = Tree(ac, name, known);
                states.Add(state);
            }
            var turning = dirs.Count(d => Direction(d) != null) > 1;
            var controller = ControllerBuilder.Build(ControllerPath(p, s), states, 0, turning ? new[] { "MoveX", "MoveY" } : new string[0]);
            if (turning)
            {
                var start = Direction(dirs.Contains("S") ? "S" : dirs.First(d => Direction(d) != null)).Value;
                var ps = controller.parameters;                 // a zero vector has no direction, so start by facing the camera
                foreach (var q in ps) q.defaultFloat = q.name == "MoveX" ? start.x : q.name == "MoveY" ? start.y : 0;
                controller.parameters = ps;
                AssetDatabase.SaveAssetIfDirty(controller);
            }
            BuildPrefab(p, s, sprites, controller);
            BuildAtlas(p, s);
        }

        static BlendTree Tree(AnimatorController ac, string name, List<KeyValuePair<string, AnimationClip>> clips)
        {
            var at = clips.Select(c => Direction(c.Key).Value).ToList();
            bool flat = clips.Count < 4, horizontal = at.Select(v => v.x).Distinct().Count() == clips.Count;
            var tree = new BlendTree { name = name, hideFlags = HideFlags.HideInHierarchy, useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ac);
            tree.blendType = flat ? BlendTreeType.Simple1D : BlendTreeType.SimpleDirectional2D;
            tree.blendParameter = flat && !horizontal ? "MoveY" : "MoveX";
            tree.blendParameterY = "MoveY";
            var children = clips.Select((c, i) => new ChildMotion { motion = c.Value, position = at[i], threshold = horizontal ? at[i].x : at[i].y, timeScale = 1, directBlendParameter = "MoveX" });
            tree.children = (flat ? children.OrderBy(c => c.threshold) : children).ToArray();
            return tree;
        }

        // ---------------------------------------------------------------- slicing

        static void Slice(SpriteSet s, Json sheet)
        {
            var path = $"{s.Folder}/{sheet["image"].Str()}";
            var ti = AssetImporter.GetAtPath(path) as TextureImporter ?? throw new ImportError($"{path} is not a texture Unity can read");
            var settings = new TextureImporterSettings();
            ti.ReadTextureSettings(settings);
            settings.textureType = TextureImporterType.Sprite;
            settings.spriteMode = (int)SpriteImportMode.Multiple;
            settings.spritePixelsPerUnit = s.Meta["pixels_per_unit"].Num(16);
            settings.spriteMeshType = SpriteMeshType.FullRect;      // tight meshes can clip single pixels
            settings.spriteGenerateFallbackPhysicsShape = false;
            settings.filterMode = FilterMode.Point;
            settings.mipmapEnabled = false;
            settings.wrapMode = TextureWrapMode.Clamp;
            settings.npotScale = TextureImporterNPOTScale.None;
            settings.sRGBTexture = true;
            settings.alphaIsTransparency = true;
            ti.SetTextureSettings(settings);
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.maxTextureSize = 16384;                              // a sheet that is shrunk on import is no longer pixel art

            var factory = new SpriteDataProviderFactories();
            factory.Init();
            var provider = factory.GetSpriteEditorDataProviderFromObject(ti);
            provider.InitSpriteEditorDataProvider();
            provider.GetDataProvider<ITextureDataProvider>().GetTextureActualWidthAndHeight(out _, out var height);
            var old = provider.GetSpriteRects().GroupBy(r => r.name).ToDictionary(g => g.Key, g => g.First().spriteID);     // keep ids so references survive
            var pivot = new Vector2(s.Meta["pivot"][0].Num(), s.Meta["pivot"][1].Num());
            var rects = s.Meta["frames"].Items.Where(f => f["clip"].Str() == sheet["clip"].Str()).Select(f =>
            {
                var r = f["rect"];
                var name = f["name"].Str();
                return new SpriteRect
                {
                    name = name, spriteID = old.TryGetValue(name, out var id) ? id : GUID.Generate(), alignment = SpriteAlignment.Custom, pivot = pivot,
                    rect = new Rect(r[0].Int(), height - r[1].Int() - r[3].Int(), r[2].Int(), r[3].Int())          // top-left to bottom-left origin
                };
            }).ToArray();
            provider.SetSpriteRects(rects);
            provider.GetDataProvider<ISpriteNameFileIdDataProvider>().SetNameFileIdPairs(rects.Select(r => new SpriteNameFileIdPair(r.name, r.spriteID)).ToList());
            provider.Apply();
            ti.SaveAndReimport();
        }

        // ---------------------------------------------------------------- clips, prefab, atlas

        public static float Length(SpriteSet s, string clip, string dir) => Frames(s, clip, dir).Sum(f => f["duration_ms"].Num()) / 1000f;

        static AnimationClip BuildClip(Package p, SpriteSet s, Json sheet, string dir, Dictionary<string, Sprite> sprites)
        {
            var name = sheet["clip"].Str();
            var path = ClipPath(p, s, name, dir);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool fresh = clip == null;
            if (fresh) clip = new AnimationClip();
            clip.ClearCurves();
            clip.frameRate = Mathf.Max(1, sheet["fps"].Num(12));
            var keys = new List<ObjectReferenceKeyframe>();
            var starts = new List<float>();
            float time = 0;
            foreach (var f in Frames(s, name, dir))
            {
                if (!sprites.TryGetValue(f["name"].Str(), out var sprite)) throw new ImportError($"sprite {f["name"].Str()} was not created from its sheet");
                keys.Add(new ObjectReferenceKeyframe { time = time, value = sprite });
                starts.Add(time);
                time += f["duration_ms"].Num() / 1000f;
            }
            // Unity shows the last key for one sample. A closing key makes longer last frames keep their duration.
            float close = time - 1 / clip.frameRate;
            if (close > starts[starts.Count - 1] + 0.0005f) keys.Add(new ObjectReferenceKeyframe { time = close, value = keys[keys.Count - 1].value });
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite"), keys.ToArray());
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = sheet["loop"].Bool();
            settings.startTime = 0;
            settings.stopTime = time;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AnimationUtility.SetAnimationEvents(clip, sheet["events"].Items.Where(e => e["frame"].Int() < starts.Count).Select(e => new AnimationEvent
            {
                time = starts[e["frame"].Int()], functionName = Package.Receiver, stringParameter = e["name"].Str(), messageOptions = SendMessageOptions.DontRequireReceiver
            }).ToArray());
            if (fresh) { Package.Folder(path); AssetDatabase.CreateAsset(clip, path); }
            else EditorUtility.SetDirty(clip);
            return clip;
        }

        static void BuildPrefab(Package p, SpriteSet s, Dictionary<string, Sprite> sprites, RuntimeAnimatorController controller)
        {
            var go = new GameObject(BaseName(p, s));
            try
            {
                go.AddComponent<SpriteRenderer>().sprite = sprites[s.Meta["frames"][0]["name"].Str()];
                go.AddComponent<Animator>().runtimeAnimatorController = controller;
                var path = p.PrefabPath(go.name);
                Package.Folder(path);
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static void BuildAtlas(Package p, SpriteSet s)
        {
            var path = AtlasPath(p, s);
            var sheets = s.Meta["sheets"].Items.Select(h => AssetDatabase.LoadAssetAtPath<Texture2D>($"{s.Folder}/{h["image"].Str()}")).Cast<UnityEngine.Object>().ToArray();
            var packing = new SpriteAtlasPackingSettings { enableRotation = false, enableTightPacking = false, padding = 2, blockOffset = 1 };
            var texture = new SpriteAtlasTextureSettings { filterMode = FilterMode.Point, generateMipMaps = false, readable = false, sRGB = true };
            var platform = new TextureImporterPlatformSettings { name = "DefaultTexturePlatform", maxTextureSize = 4096, textureCompression = TextureImporterCompression.Uncompressed, format = TextureImporterFormat.Automatic };
            if (AtlasV2)
            {
                var asset = new SpriteAtlasAsset();
                asset.Add(sheets);
                SpriteAtlasAsset.Save(asset, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
                importer.packingSettings = packing;
                importer.textureSettings = texture;
                importer.SetPlatformSettings(platform);
                importer.SaveAndReimport();
                return;
            }
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            if (atlas == null) { atlas = new SpriteAtlas(); AssetDatabase.CreateAsset(atlas, path); }
            atlas.Remove(atlas.GetPackables());
            atlas.Add(sheets);
            atlas.SetPackingSettings(packing);
            atlas.SetTextureSettings(texture);
            atlas.SetPlatformSettings(platform);
            EditorUtility.SetDirty(atlas);
            AssetDatabase.SaveAssetIfDirty(atlas);
        }
    }
}
