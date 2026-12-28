using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArtStudio.Importer
{
    /// <summary>FBX and texture import settings, material, LODGroup, controller and prefab.</summary>
    internal static class ModelBuilder
    {
        static readonly Regex Lod = new Regex(@"_LOD(\d+)$", RegexOptions.IgnoreCase);

        public static void Build(Package p)
        {
            foreach (var t in p.Manifest["textures"].Pairs) ImportTexture(p.Texture(t.Key), t.Key == "basecolor" || t.Key == "emission", p.Manifest["texture_point_filter"].Bool());
            var material = p.Texture("basecolor") != null ? BuildMaterial(p) : null;
            foreach (var model in p.Models) ImportModel(p, model, material);
            RuntimeAnimatorController controller = null;
            if (p.Clips.Count > 0)
            {
                var clips = Clips(p.Models[0]);
                controller = ControllerBuilder.Build(p.ControllerPath, p.Clips.Select(c => new ControllerBuilder.State
                {
                    Name = c.Name, Loop = c.Loop, Speed = c.Speed, Motion = clips.FirstOrDefault(x => x.name == c.Name)
                }).ToList(), 0.12f);
            }
            foreach (var model in p.Models) BuildPrefab(p, model, controller);
        }

        public static List<AnimationClip> Clips(string model) =>
            AssetDatabase.LoadAllAssetsAtPath(model).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();

        static void ImportTexture(string path, bool srgb, bool point)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter ?? throw new ImportError($"{path} is not a texture Unity can read");
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = !point;
            ti.filterMode = point ? FilterMode.Point : FilterMode.Trilinear;
            ti.textureCompression = point ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            ti.npotScale = point ? TextureImporterNPOTScale.None : TextureImporterNPOTScale.ToNearest;
            ti.SaveAndReimport();
        }

        // ---------------------------------------------------------------- material

        public static bool IsUrp => GraphicsSettings.currentRenderPipeline != null && GraphicsSettings.currentRenderPipeline.GetType().Name.Contains("Universal");

        static Material BuildMaterial(Package p)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline != null && !IsUrp) throw new ImportError($"render pipeline {pipeline.GetType().Name} is not supported; use URP or the built-in pipeline");
            var shader = Shader.Find(IsUrp ? "Universal Render Pipeline/Lit" : "Standard") ?? throw new ImportError("the Lit shader was not found");
            var m = AssetDatabase.LoadAssetAtPath<Material>(p.MaterialPath);
            if (m == null)
            {
                m = new Material(shader);
                Package.Folder(p.MaterialPath);
                AssetDatabase.CreateAsset(m, p.MaterialPath);
            }
            m.shader = shader;
            Func<string, Texture2D> tex = slot => p.Texture(slot) is string path ? AssetDatabase.LoadAssetAtPath<Texture2D>(path) : null;
            m.SetTexture(IsUrp ? "_BaseMap" : "_MainTex", tex("basecolor"));
            m.SetColor(IsUrp ? "_BaseColor" : "_Color", Color.white);
            var ms = tex("metallic_smoothness");
            m.SetTexture("_MetallicGlossMap", ms);
            m.SetFloat("_Metallic", ms ? 1 : 0);
            m.SetFloat(IsUrp ? "_Smoothness" : ms ? "_GlossMapScale" : "_Glossiness", ms ? 1 : 0.2f);
            Keyword(m, IsUrp ? "_METALLICSPECGLOSSMAP" : "_METALLICGLOSSMAP", ms);
            // The ORM texture is glTF packed (roughness in G). Unity reads occlusion from G, so it is imported as data but not bound.
            var emission = tex("emission");
            m.SetTexture("_EmissionMap", emission);
            m.SetColor("_EmissionColor", emission ? Color.white * p.Manifest["emission_strength"].Num(1) : Color.black);
            m.globalIlluminationFlags = emission ? MaterialGlobalIlluminationFlags.RealtimeEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            Keyword(m, "_EMISSION", emission);
            EditorUtility.SetDirty(m);
            AssetDatabase.SaveAssetIfDirty(m);
            return m;
        }

        static void Keyword(Material m, string name, bool on) { if (on) m.EnableKeyword(name); else m.DisableKeyword(name); }

        // ---------------------------------------------------------------- FBX

        static void ImportModel(Package p, string path, Material material)
        {
            var mi = AssetImporter.GetAtPath(path) as ModelImporter ?? throw new ImportError($"{path} is not a model Unity can read");
            var rigged = p.Manifest["model"]["root_bone"].Exists || p.Humanoid || p.Clips.Count > 0;
            mi.globalScale = 1; mi.useFileScale = true; mi.useFileUnits = true;
            mi.bakeAxisConversion = false;                 // the files are already Y up and face +Z; baking would turn them to -Z
            mi.preserveHierarchy = true;                   // a single root node must not be merged into the prefab root
            mi.importCameras = mi.importLights = mi.importVisibility = false;
            mi.optimizeBones = false;                      // keep unweighted bones so every bind pose is available
            mi.optimizeGameObjects = false;
            mi.importAnimation = p.Clips.Count > 0;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.animationCompression = ModelImporterAnimationCompression.Optimal;
            mi.animationRotationError = mi.animationPositionError = mi.animationScaleError = 0.1f;
            mi.animationType = rigged ? ModelImporterAnimationType.Generic : ModelImporterAnimationType.None;
            mi.avatarSetup = rigged ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.NoAvatar;
            foreach (var id in mi.GetExternalObjectMap().Keys.ToList()) mi.RemoveRemap(id);
            mi.SaveAndReimport();

            if (material != null)
                foreach (var source in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>())
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source.name), material);
            if (p.Humanoid)
            {
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.humanDescription = Describe(p, path);
            }
            else if (rigged)
            {
                var so = new SerializedObject(mi);             // the "Root node" of a Generic rig has no public property
                so.FindProperty("m_HumanDescription.m_RootMotionBoneName").stringValue = p.Manifest["model"]["root_bone"].Str("");
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            if (p.Clips.Count > 0)
            {
                var clips = p.Clips.Select(c => Clip(p, mi, c)).ToArray();
                if (p.Humanoid) KeepExtraBones(path, clips);
                mi.clipAnimations = clips;
            }
            mi.SaveAndReimport();
        }

        /// <summary>Humanoid clips drop every bone that is not a human bone (cloak, weapon) unless a mask lists it.</summary>
        static void KeepExtraBones(string path, ModelImporterClipAnimation[] clips)
        {
            var mask = new AvatarMask();
            mask.AddTransformPath(AssetDatabase.LoadAssetAtPath<GameObject>(path).transform, true);
            for (int i = 0; i < mask.transformCount; i++) mask.SetTransformActive(i, true);
            foreach (var clip in clips)
            {
                clip.maskType = ClipAnimationMaskType.CreateFromThisModel;
                clip.ConfigureClipFromMask(mask);
            }
            UnityEngine.Object.DestroyImmediate(mask);
        }

        static HumanDescription Describe(Package p, string path)
        {
            var valid = HumanTrait.BoneName.ToDictionary(n => n.Replace(" ", ""), n => n);      // "Left Thumb Proximal" is accepted without spaces too
            var human = new List<HumanBone>();
            foreach (var pair in p.Manifest["model"]["human_bones"].Pairs)
            {
                if (!valid.TryGetValue(pair.Key.Replace(" ", ""), out var name)) throw new ImportError($"human_bones: '{pair.Key}' is not a Unity human bone");
                human.Add(new HumanBone { humanName = name, boneName = pair.Value.Str(), limit = new HumanLimit { useDefaultValues = true } });
            }
            var go = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try
            {
                go.name = Path.GetFileNameWithoutExtension(path);
                BindPose(go);                                   // the file stores whatever pose was active on export, the avatar needs the T-pose
                var all = go.GetComponentsInChildren<Transform>(true);
                var missing = human.Where(h => all.All(t => t.name != h.boneName)).Select(h => h.boneName).ToList();
                if (missing.Count > 0) throw new ImportError($"human_bones: not in the skeleton: {string.Join(", ", missing)}");
                return new HumanDescription
                {
                    human = human.ToArray(),
                    skeleton = all.Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                    upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f, armStretch = 0.05f, legStretch = 0.05f,
                    feetSpacing = 0, hasTranslationDoF = false
                };
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        /// <summary>Moves the bones to the skin's bind pose. Returns the largest move in metres.</summary>
        public static float BindPose(GameObject go)
        {
            var pose = new Dictionary<Transform, Matrix4x4>();
            foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                for (int i = 0; i < r.bones.Length; i++)
                    if (r.bones[i] != null) pose[r.bones[i]] = r.transform.localToWorldMatrix * r.sharedMesh.bindposes[i].inverse;
            float moved = 0;
            foreach (var t in go.GetComponentsInChildren<Transform>(true))              // parents come first
                if (pose.TryGetValue(t, out var m))
                {
                    moved = Mathf.Max(moved, Vector3.Distance(t.position, m.GetColumn(3)));
                    t.SetPositionAndRotation(m.GetColumn(3), m.rotation);
                }
            return moved;
        }

        static ModelImporterClipAnimation Clip(Package p, ModelImporter mi, ClipInfo c)
        {
            var takes = mi.importedTakeInfos;
            var hit = takes.Where(t => t.name == c.Take).Concat(takes.Where(t => t.name.EndsWith("|" + c.Take))).Concat(takes.Where(t => t.name.EndsWith("|" + c.Name))).ToArray();
            if (hit.Length == 0) throw new ImportError($"take '{c.Take}' is not in the FBX; it has: {string.Join(", ", takes.Select(t => t.name))}");
            float first = Mathf.Round(hit[0].bakeStartTime * hit[0].sampleRate), last = Mathf.Round(hit[0].bakeStopTime * hit[0].sampleRate);
            return new ModelImporterClipAnimation
            {
                takeName = hit[0].name, name = c.Name, firstFrame = first, lastFrame = last,
                loopTime = c.Loop, loopPose = c.Loop, wrapMode = WrapMode.Default,
                // In-place clips keep body movement inside the pose, so the root never drifts. Root-motion clips move the root on the ground only.
                lockRootRotation = true, lockRootHeightY = true, lockRootPositionXZ = !c.RootMotion,
                keepOriginalOrientation = true, keepOriginalPositionY = true, keepOriginalPositionXZ = true, heightFromFeet = false,
                events = c.Events.Select(e => new AnimationEvent            // importer event times are 0..1 of the clip
                {
                    time = Mathf.Clamp01(e.Key / c.Length), functionName = Package.Receiver, stringParameter = e.Value,
                    messageOptions = SendMessageOptions.DontRequireReceiver
                }).ToArray()
            };
        }

        // ---------------------------------------------------------------- prefab

        static void BuildPrefab(Package p, string model, RuntimeAnimatorController controller)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(model));
            try
            {
                go.name = p.ModelName(model);
                var animator = go.GetComponent<Animator>();
                if (controller != null)
                {
                    if (animator == null) animator = go.AddComponent<Animator>();
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = p.Clips.Any(c => c.RootMotion);
                }
                AddLods(go);
                var path = p.PrefabPath(go.name);
                Package.Folder(path);
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        /// <summary>LOD number of a renderer; meshes without a suffix are LOD0.</summary>
        public static int Level(Renderer r) => Lod.Match(r.name) is Match m && m.Success ? int.Parse(m.Groups[1].Value) : 0;

        static void AddLods(GameObject go)
        {
            var parts = go.GetComponentsInChildren<Renderer>(true).GroupBy(r => Lod.Replace(r.name, "")).ToList();
            int levels = parts.Count == 0 ? 0 : parts.Max(g => g.Max(Level)) + 1;
            if (levels < 2) return;
            var group = go.GetComponent<LODGroup>();
            if (group == null) group = go.AddComponent<LODGroup>();
            var lods = new LOD[levels];
            for (int i = 0; i < levels; i++)
            {
                // A part without its own LOD i keeps showing its nearest more detailed one.
                var renderers = parts.Select(g => g.Where(r => Level(r) <= i).OrderByDescending(Level).FirstOrDefault()).Where(r => r != null).ToArray();
                lods[i] = new LOD(i == levels - 1 ? 0.01f : 0.5f * Mathf.Pow(0.4f, i), renderers);
            }
            group.SetLODs(lods);
            group.RecalculateBounds();
        }
    }
}
