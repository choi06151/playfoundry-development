using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace ArtStudio.Importer
{
    internal static class SpriteVerifier
    {
        public static void Run(Package p, SpriteSet s, Report r)
        {
            string tag = p.Sprites.Count == 1 ? "" : " " + s.Name;
            var sprites = SpriteBuilder.Sprites(s);
            Slices(s, sprites, r, tag);
            Textures(s, r, tag);
            Clips(p, s, r, tag);
            Atlas(p, s, sprites.Count, r, tag);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var clips = s.Meta["sheets"].Items.Select(h => (h["clip"].Str(), h["loop"].Bool(), SpriteBuilder.Length(s, h["clip"].Str(), SpriteBuilder.Directions(s)[0]))).ToList();
                ControllerVerifier.Play(SpriteBuilder.ControllerPath(p, s), p.PrefabPath(SpriteBuilder.BaseName(p, s)), clips,
                    ControllerBuilder.Thresholds(ControllerVerifier.Speed(p, "Walk"), ControllerVerifier.Speed(p, "Run")), scene, r, "sprite_controller" + tag);
                Turning(p, s, scene, r, tag);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        static void Slices(SpriteSet s, Dictionary<string, Sprite> sprites, Report r, string tag)
        {
            var frames = s.Meta["frames"].Items.ToList();
            float ppu = s.Meta["pixels_per_unit"].Num();
            var pivot = new Vector2(s.Meta["pivot_px"][0].Num(), s.Meta["pivot_px"][1].Num());
            var problems = new List<string>();
            // Sprite.texture can be the packed atlas, so take the sheet height from the sheet itself.
            var heights = s.Meta["sheets"].Items.ToDictionary(h => h["clip"].Str(), h => AssetDatabase.LoadAssetAtPath<Texture2D>($"{s.Folder}/{h["image"].Str()}").height);
            foreach (var f in frames)
            {
                var name = f["name"].Str(); var rect = f["rect"];
                if (!sprites.TryGetValue(name, out var sp)) { problems.Add($"{name} is missing"); continue; }
                var want = new Rect(rect[0].Int(), heights[f["clip"].Str()] - rect[1].Int() - rect[3].Int(), rect[2].Int(), rect[3].Int());
                if (sp.rect != want) problems.Add($"{name} rect {sp.rect}, expected {want}");
                if (Vector2.Distance(sp.pivot, pivot) > 0.01f) problems.Add($"{name} pivot {sp.pivot}, expected {pivot}");
                if (!Mathf.Approximately(sp.pixelsPerUnit, ppu)) problems.Add($"{name} has {sp.pixelsPerUnit} pixels per unit");
            }
            if (sprites.Count != frames.Count) problems.Add($"{sprites.Count} sprites, expected {frames.Count}");
            r.Check("sprites" + tag, problems.Count == 0, problems.Count == 0 ? $"{sprites.Count} sprites, pivot {pivot} px, {ppu} pixels per unit" : Join(problems));
        }

        static void Textures(SpriteSet s, Report r, string tag)
        {
            var problems = new List<string>();
            foreach (var sheet in s.Meta["sheets"].Items)
            {
                var path = $"{s.Folder}/{sheet["image"].Str()}";
                var ti = (TextureImporter)AssetImporter.GetAtPath(path);
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                ti.GetSourceTextureWidthAndHeight(out var w, out var h);
                if (tex.filterMode != FilterMode.Point) problems.Add($"{sheet["image"].Str()} filter {tex.filterMode}");
                if (tex.mipmapCount != 1) problems.Add($"{sheet["image"].Str()} has mipmaps");
                if (tex.format != TextureFormat.RGBA32) problems.Add($"{sheet["image"].Str()} format {tex.format}");
                if (tex.width != w || tex.height != h) problems.Add($"{sheet["image"].Str()} was resized to {tex.width}x{tex.height}");
            }
            r.Check("sprite_textures" + tag, problems.Count == 0, problems.Count == 0 ? $"{s.Meta["sheets"].Items.Count()} sheets: Point, RGBA32, no mipmaps, original size" : Join(problems));
        }

        static void Clips(Package p, SpriteSet s, Report r, string tag)
        {
            var problems = new List<string>(); int count = 0;
            foreach (var sheet in s.Meta["sheets"].Items)
                foreach (var dir in SpriteBuilder.Directions(s))
                {
                    var name = sheet["clip"].Str();
                    var frames = SpriteBuilder.Frames(s, name, dir).Select(f => f["name"].Str()).ToList();
                    if (frames.Count == 0) continue;
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(SpriteBuilder.ClipPath(p, s, name, dir));
                    if (clip == null) { problems.Add($"{name}_{dir} is missing"); continue; }
                    count++;
                    var keys = AnimationUtility.GetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite"));
                    var shown = keys == null ? new List<string>() : keys.Select(k => k.value ? k.value.name : "none").ToList();
                    if (!shown.Take(frames.Count).SequenceEqual(frames)) problems.Add($"{name}_{dir} shows the wrong frames");
                    float want = SpriteBuilder.Length(s, name, dir);
                    if (Mathf.Abs(clip.length - want) > 0.005f) problems.Add($"{name}_{dir} lasts {clip.length:0.000}s, expected {want:0.000}s");
                    if (clip.isLooping != sheet["loop"].Bool()) problems.Add($"{name}_{dir} loop={clip.isLooping}");
                    if (AnimationUtility.GetAnimationEvents(clip).Length != sheet["events"].Items.Count()) problems.Add($"{name}_{dir} lost events");
                }
            r.Check("sprite_clips" + tag, problems.Count == 0 && count > 0, problems.Count == 0 ? $"{count} clips" : Join(problems));
        }

        static void Atlas(Package p, SpriteSet s, int want, Report r, string tag)
        {
            var path = SpriteBuilder.AtlasPath(p, s);
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            if (atlas != null && EditorSettings.spritePackerMode == SpritePackerMode.Disabled)
            {
                int sheets = atlas.GetPackables().Length;
                r.Check("atlas" + tag, sheets == s.Meta["sheets"].Items.Count(), $"{path} lists {sheets} sheets; not packed because Project Settings > Editor > Sprite Packer is disabled");
                return;
            }
            if (atlas != null) SpriteAtlasUtility.PackAtlases(new[] { atlas }, EditorUserBuildSettings.activeBuildTarget, false);
            int got = atlas ? atlas.spriteCount : 0;
            r.Check("atlas" + tag, got == want, atlas ? $"{path} packs {got} of {want} sprites (packer mode {EditorSettings.spritePackerMode})" : $"{path} is missing");
        }

        /// <summary>Every direction must show its own sprite when MoveX and MoveY point that way.</summary>
        static void Turning(Package p, SpriteSet s, UnityEngine.SceneManagement.Scene scene, Report r, string tag)
        {
            var dirs = SpriteBuilder.Directions(s).Where(d => SpriteBuilder.Direction(d) != null).ToList();
            if (dirs.Count < 2) return;
            var go = ModelVerifier.Spawn(p.PrefabPath(SpriteBuilder.BaseName(p, s)), scene);
            var animator = go.GetComponent<Animator>(); var renderer = go.GetComponent<SpriteRenderer>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var problems = new List<string>();
            foreach (var d in dirs)
            {
                var v = SpriteBuilder.Direction(d).Value;
                animator.Rebind();
                animator.SetFloat("MoveX", v.x); animator.SetFloat("MoveY", v.y);
                animator.Update(0); animator.Update(0.01f);
                var frame = s.Meta["frames"].Items.FirstOrDefault(f => f["name"].Str() == (renderer.sprite ? renderer.sprite.name : null));
                if (frame == null || frame["direction"].Str() != d) problems.Add($"facing {d} shows {(renderer.sprite ? renderer.sprite.name : "nothing")}");
            }
            Object.DestroyImmediate(go);
            r.Check("sprite_directions" + tag, problems.Count == 0, problems.Count == 0 ? $"MoveX/MoveY shows the right sprite for {string.Join(", ", dirs)}" : Join(problems));
        }

        static string Join(List<string> problems) => string.Join("; ", problems.Take(5)) + (problems.Count > 5 ? $"; and {problems.Count - 5} more" : "");
    }
}
