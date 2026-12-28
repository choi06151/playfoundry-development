using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
#if AIGS_URP
using UnityEngine.Rendering.Universal;
#endif

namespace AIGameStudio.Tools
{
    /// <summary>Settings a new project needs once. Running it again changes nothing that is already right.</summary>
    public static class ProjectSetup
    {
        public static object Run(JObject c)
        {
            PlayerSettings.companyName = (string)c["company"] ?? "AIGameStudio";
            PlayerSettings.productName = (string)c["product"] ?? "Prototype";
            if (c["bundle_id"] != null)
                foreach (var t in new[] { UnityEditor.Build.NamedBuildTarget.Standalone, UnityEditor.Build.NamedBuildTarget.Android }) PlayerSettings.SetApplicationIdentifier(t, (string)c["bundle_id"]);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;                          // works on hosts that do not send Content-Encoding
            EditorSettings.serializationMode = SerializationMode.ForceText;
            bool restart = NewInputSystem();
            string pipeline = "built-in";
#if AIGS_URP
            pipeline = Urp((string)c["dimension"] == "2D");
#endif
            foreach (JValue l in (JArray)c["layers"] ?? new JArray()) AddLayer((string)l);
            AssetDatabase.SaveAssets();
            return new { render_pipeline = pipeline, restart_needed = restart };
        }

        private static bool NewInputSystem()
        {
            var o = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var p = o.FindProperty("activeInputHandler");
            if (p.intValue == 1) return false;
            p.intValue = 1;
            o.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        public static void AddLayer(string name)
        {
            var o = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = o.FindProperty("layers");
            int free = -1;
            for (int i = 6; i < 32; i++)
            {
                string v = layers.GetArrayElementAtIndex(i).stringValue;
                if (v == name) return;
                if (v == "" && free < 0) free = i;
            }
            if (free < 0) throw new StudioException("all 32 layers are used");
            layers.GetArrayElementAtIndex(free).stringValue = name;
            o.ApplyModifiedPropertiesWithoutUndo();
        }

#if AIGS_URP
        private static string Urp(bool is2D)
        {
            const string dir = "Assets/Settings/Rendering";
            string path = dir + "/URP.asset";
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null)
            {
                Util.Folder(dir);
                // Sprites need the 2D renderer only for 2D lights; the forward renderer draws them too and also supports meshes.
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, dir + "/Renderer.asset");
                ResourceReloader(renderer);
                asset = UniversalRenderPipelineAsset.Create(renderer);
                asset.shadowDistance = is2D ? 0 : 60;
                asset.msaaSampleCount = 4;
                AssetDatabase.CreateAsset(asset, path);
            }
            GraphicsSettings.defaultRenderPipeline = asset;
            int level = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i, false); QualitySettings.renderPipeline = asset; }
            QualitySettings.SetQualityLevel(level, false);
            return "urp";
        }
        private static void ResourceReloader(ScriptableObject renderer) => EditorUtility.SetDirty(renderer);
#endif
    }

    /// <summary>Flat colour materials for placeholders, shared by colour.</summary>
    public static class Materials
    {
        public static Material Get(Color color, bool unlit = false)
        {
            string dir = "Assets/Generated/Materials", path = $"{dir}/{(unlit ? "Unlit" : "Lit")}_{ColorUtility.ToHtmlStringRGBA(color)}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            bool srp = GraphicsSettings.defaultRenderPipeline != null;
            var shader = Shader.Find(srp ? (unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit") : (unlit ? "Unlit/Color" : "Standard"));
            if (shader == null) throw new StudioException("no shader for the current render pipeline; run setup_project first");
            Util.Folder(dir);
            m = new Material(shader) { color = color, enableInstancing = true };
            if (color.a < 1 && srp)
            {
                m.SetFloat("_Surface", 1);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>White square or circle sprite, 1 unit wide.</summary>
        public static Sprite Shape(string shape)
        {
            string path = $"Assets/Generated/Sprites/{shape}.png";
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (s != null) return s;
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - n / 2f, dy = y + 0.5f - n / 2f, a = 1;
                    if (shape == "circle") a = Mathf.Clamp01(n / 2f - Mathf.Sqrt(dx * dx + dy * dy));
                    else if (shape != "square") throw new StudioException($"unknown shape '{shape}'");
                    t.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            Util.Folder("Assets/Generated/Sprites");
            System.IO.File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var im = (TextureImporter)AssetImporter.GetAtPath(path);
            im.textureType = TextureImporterType.Sprite;
            im.spriteImportMode = SpriteImportMode.Single;
            im.spritePixelsPerUnit = n;
            im.mipmapEnabled = false;
            im.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
