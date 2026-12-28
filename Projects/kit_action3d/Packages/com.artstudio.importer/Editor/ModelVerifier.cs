using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace ArtStudio.Importer
{
    /// <summary>Checks what is really in the AssetDatabase after the import.</summary>
    internal static class ModelVerifier
    {
        public static void Run(Package p, Report r, string preview)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();     // never touches the user's open scenes
            try
            {
                var heights = new List<float>();
                foreach (var model in p.Models)
                {
                    var tag = p.Models.Count == 1 ? "" : $" {Path.GetFileNameWithoutExtension(model)}";
                    Avatar(p, model, r, tag);
                    var go = Spawn(p.PrefabPath(p.ModelName(model)), scene);
                    r.Check("prefab" + tag, go != null, go != null ? $"{p.PrefabPath(p.ModelName(model))} instantiates" : "prefab is missing");
                    if (go == null) continue;
                    ModelBuilder.BindPose(go);
                    heights.Add(Bounds(go).size.y);
                    Facing(p, go, r, tag);
                    Lods(p, go, r, tag);
                    Materials(p, go, r, tag);
                    UnityEngine.Object.DestroyImmediate(go);
                }
                Height(p, heights, r);
                if (p.Clips.Count > 0)
                {
                    Clips(p, r);
                    Motion(p, scene, r);
                    ControllerVerifier.Model(p, scene, r);
                }
                if (preview != null) Preview.Render(p, scene, preview, r);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        public static GameObject Spawn(string prefab, Scene scene)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
            return asset == null ? null : (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
        }

        static void Avatar(Package p, string model, Report r, string tag)
        {
            var avatar = AssetDatabase.LoadAllAssetsAtPath(model).OfType<Avatar>().FirstOrDefault();
            var rootBone = p.Manifest["model"]["root_bone"].Str();
            if (!p.Humanoid && rootBone == null && p.Clips.Count == 0) return;
            bool ok = avatar != null && avatar.isValid && avatar.isHuman == p.Humanoid;
            var detail = avatar == null ? "no avatar" : $"isValid={avatar.isValid}, isHuman={avatar.isHuman}, expected humanoid={p.Humanoid}";
            if (ok && p.Humanoid) detail += $", {avatar.humanDescription.human.Length} human bones mapped";
            r.Check("avatar" + tag, ok, detail);
        }

        /// <summary>World bounds of the LOD0 vertices in the current pose.</summary>
        public static Bounds Bounds(GameObject go)
        {
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            foreach (var rend in go.GetComponentsInChildren<Renderer>().Where(x => ModelBuilder.Level(x) == 0))
            {
                Mesh mesh; Mesh baked = null; var m = rend.transform.localToWorldMatrix;
                if (rend is SkinnedMeshRenderer skin) { mesh = baked = new Mesh(); skin.BakeMesh(baked, true); }
                else mesh = rend.GetComponent<MeshFilter>().sharedMesh;
                foreach (var v in mesh.vertices) { var w = m.MultiplyPoint3x4(v); min = Vector3.Min(min, w); max = Vector3.Max(max, w); }
                if (baked != null) UnityEngine.Object.DestroyImmediate(baked);
            }
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        static void Height(Package p, List<float> heights, Report r)
        {
            float want = p.Manifest["model"]["height"].Num();
            if (want <= 0 || heights.Count == 0) return;
            float got = heights.Max();
            r.Check("height", Mathf.Abs(got - want) <= 0.03f * want, $"{got:0.000} m in Unity, {want:0.000} m in the manifest");
        }

        static void Facing(Package p, GameObject go, Report r, string tag)
        {
            Func<string, Transform> bone = human => p.Manifest["model"]["human_bones"][human].Str() is string n ? go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n) : null;
            Transform foot = bone("LeftFoot"), toes = bone("LeftToes"), left = bone("LeftUpperLeg"), right = bone("RightUpperLeg"), head = bone("Head");
            if (!left || !right || !head || !foot)
            {
                const string note = "the front is not measurable without a humanoid skeleton; look at the preview";
                if (!p.Notes.Contains(note)) p.Notes.Add(note);
                return;
            }
            var up = (head.position - (left.position + right.position) / 2).normalized;
            var forward = Vector3.Cross(right.position - left.position, up).normalized;      // Unity is left-handed: right x up = forward
            float toe = toes ? Vector3.Dot((toes.position - foot.position).normalized, Vector3.forward) : 1;
            r.Check("facing" + tag, up.y > 0.95f && forward.z > 0.95f && toe > 0, $"up {up:0.00}, forward {forward:0.00}, toes point {(toe > 0 ? "+Z" : "-Z")}");
        }

        static void Lods(Package p, GameObject go, Report r, string tag)
        {
            int want = p.Manifest["model"]["lod_count"].Int() + 1;           // lod_count is the number of LODs after LOD0
            var group = go.GetComponent<LODGroup>();
            var lods = group ? group.GetLODs() : new LOD[0];
            if (want < 2) { r.Check("lod_group" + tag, group == null, group ? $"unexpected LODGroup with {lods.Length} levels" : "single LOD, no LODGroup needed"); return; }
            var tris = lods.Select(l => l.renderers.Where(x => x).Sum(x => (x is SkinnedMeshRenderer s ? s.sharedMesh : x.GetComponent<MeshFilter>().sharedMesh).triangles.Length / 3)).ToList();
            bool shrinking = tris.Count > 0 && tris.All(t => t > 0) && tris.Zip(tris.Skip(1), (a, b) => b < a).All(x => x);
            r.Check("lod_group" + tag, lods.Length == want && shrinking, $"{lods.Length} levels (manifest: LOD0 + {want - 1}), triangles {string.Join(" > ", tris)}");
        }

        static void Materials(Package p, GameObject go, Report r, string tag)
        {
            var used = go.GetComponentsInChildren<Renderer>(true).SelectMany(x => x.sharedMaterials).Distinct().ToList();
            var problems = new List<string>();
            if (used.Count == 0 || used.Any(m => m == null)) problems.Add("a material slot is empty");
            foreach (var m in used.Where(m => m != null && (m.shader == null || m.shader.name == "Hidden/InternalErrorShader"))) problems.Add($"{m.name} has a broken shader");
            var detail = string.Join(", ", used.Where(m => m).Select(m => $"{m.name} ({m.shader.name})"));
            if (p.Texture("basecolor") != null)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(p.MaterialPath);
                if (used.Any(m => m != mat)) problems.Add("not every renderer uses the generated material");
                foreach (var (slot, property) in new[] { ("basecolor", ModelBuilder.IsUrp ? "_BaseMap" : "_MainTex"), ("metallic_smoothness", "_MetallicGlossMap"), ("emission", "_EmissionMap") })
                {
                    if (p.Texture(slot) == null) continue;
                    var tex = mat ? mat.GetTexture(property) : null;
                    if (tex == null || AssetDatabase.GetAssetPath(tex) != p.Texture(slot)) problems.Add($"{slot} is not bound to {property}");
                    else detail += $"; {property}={tex.name} {tex.width}x{tex.height}";
                }
                foreach (var slot in new[] { "metallic_smoothness", "orm" })
                    if (p.Texture(slot) is string path && ((TextureImporter)AssetImporter.GetAtPath(path)).sRGBTexture) problems.Add($"{slot} is imported as sRGB");
                if (p.Texture("emission") != null && mat && !mat.IsKeywordEnabled("_EMISSION")) problems.Add("emission keyword is off");
            }
            r.Check("materials" + tag, problems.Count == 0, problems.Count == 0 ? detail : string.Join("; ", problems));
        }

        // ---------------------------------------------------------------- clips

        static void Clips(Package p, Report r)
        {
            var clips = ModelBuilder.Clips(p.Models[0]).ToDictionary(c => c.name);
            var problems = new List<string>();
            var info = new List<object>();
            var names = p.Clips.Select(c => c.Name).ToList();
            if (clips.Count != names.Count) problems.Add($"{clips.Count} clips, expected {names.Count}");
            foreach (var want in p.Clips)
            {
                if (!clips.TryGetValue(want.Name, out var clip)) { problems.Add($"{want.Name} is missing"); continue; }
                var s = AnimationUtility.GetAnimationClipSettings(clip);
                var events = AnimationUtility.GetAnimationEvents(clip);
                if (Mathf.Abs(clip.length - want.Length) > 1.01f / want.Fps) problems.Add($"{want.Name} lasts {clip.length:0.000}s, expected {want.Length:0.000}s");
                if (s.loopTime != want.Loop) problems.Add($"{want.Name} loop={s.loopTime}, expected {want.Loop}");
                if (s.loopBlendPositionXZ == want.RootMotion) problems.Add($"{want.Name} root motion setting is wrong");
                if (p.Humanoid != clip.isHumanMotion) problems.Add($"{want.Name} isHumanMotion={clip.isHumanMotion}");
                foreach (var e in want.Events)
                {
                    if (e.Key < 0 || e.Key > want.Length + 0.001f) problems.Add($"{want.Name} event {e.Value} at {e.Key:0.00}s is outside the clip");
                    else if (!events.Any(x => x.stringParameter == e.Value && Mathf.Abs(x.time - e.Key) < 0.02f)) problems.Add($"{want.Name} event {e.Value} is missing");
                }
                info.Add(new Dictionary<string, object> { ["name"] = clip.name, ["length"] = clip.length, ["loop"] = s.loopTime, ["root_motion"] = !s.loopBlendPositionXZ,
                    ["events"] = events.Select(e => $"{e.stringParameter}@{e.time:0.00}").ToList() });
            }
            r.Data["clips"] = info;
            r.Check("clips", problems.Count == 0, problems.Count == 0 ? string.Join(", ", p.Clips.Select(c => $"{c.Name} {clips[c.Name].length:0.00}s{(c.Loop ? " loop" : "")}")) : string.Join("; ", problems));
        }

        /// <summary>Samples every clip on the prefab: bones must move, and an in-place clip must not move the root.</summary>
        static void Motion(Package p, Scene scene, Report r)
        {
            var clips = ModelBuilder.Clips(p.Models[0]);
            var human = new HashSet<string>(p.Manifest["model"]["human_bones"].Pairs.Select(x => x.Value.Str()));
            var problems = new List<string>(); var detail = new List<string>(); var extra = new HashSet<string>();
            foreach (var want in p.Clips)
            {
                var clip = clips.FirstOrDefault(c => c.name == want.Name);
                var go = Spawn(p.PrefabPath(p.ModelName(p.Models[0])), scene);
                if (clip == null || go == null) { problems.Add($"{want.Name} cannot be sampled"); continue; }
                var bones = go.GetComponentsInChildren<Transform>(true).Where(t => t != go.transform).ToArray();
                clip.SampleAnimation(go, 0);
                var start = bones.Select(b => b.position).ToArray(); var turn = bones.Select(b => b.localRotation).ToArray();
                float move = 0;
                for (int k = 1; k <= 4; k++)
                {
                    clip.SampleAnimation(go, clip.length * k / 5);
                    for (int i = 0; i < bones.Length; i++)
                    {
                        move = Mathf.Max(move, Vector3.Distance(bones[i].position, start[i]));
                        if (!human.Contains(bones[i].name) && Quaternion.Angle(bones[i].localRotation, turn[i]) > 1) extra.Add(bones[i].name);
                    }
                }
                if (move < 0.001f) problems.Add($"{want.Name} does not move any bone");
                if (!want.RootMotion && go.transform.position.magnitude > 0.01f) problems.Add($"{want.Name} is in place but moved the root by {go.transform.position.magnitude:0.00} m");
                float speed = 0;
                if (want.RootMotion)
                {
                    // Play it for real: AnimationClip.averageSpeed is scaled by the avatar and not in metres for humanoid clips.
                    var animator = go.GetComponent<Animator>();
                    go.transform.position = Vector3.zero;
                    animator.applyRootMotion = true;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    AnimationPlayableUtilities.PlayClip(animator, clip, out var graph);
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    graph.Evaluate(0);
                    const int steps = 60;
                    for (int i = 0; i < steps; i++) graph.Evaluate(clip.length / steps);
                    graph.Destroy();
                    speed = go.transform.position.z / clip.length;
                    if (want.Speed > 0 && Mathf.Abs(speed - want.Speed) > 0.1f * want.Speed) problems.Add($"{want.Name} moves the root forward at {speed:0.00} m/s, expected {want.Speed:0.00} m/s");
                }
                detail.Add($"{want.Name} {move:0.00}m" + (want.RootMotion ? $" (root {speed:0.00} m/s)" : ""));
                UnityEngine.Object.DestroyImmediate(go);
            }
            if (p.Humanoid) r.Data["animated_extra_bones"] = extra.OrderBy(x => x).ToList();
            r.Check("clip_motion", problems.Count == 0, problems.Count == 0 ? "largest bone travel: " + string.Join(", ", detail) : string.Join("; ", problems));
        }
    }
}
