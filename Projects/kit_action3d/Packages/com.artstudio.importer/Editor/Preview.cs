using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ArtStudio.Importer
{
    /// <summary>Contact sheet of the prefabs in Unity: every model in its bind pose, then each clip of the first model at 40%. Needs a graphics device.</summary>
    internal static class Preview
    {
        public static void Render(Package p, Scene scene, string file, Report r)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) { p.Notes.Add("preview skipped: no graphics device"); return; }
            const int cell = 320, columns = 8;
            var clips = p.Clips.Count > 0 ? ModelBuilder.Clips(p.Models[0]) : new System.Collections.Generic.List<AnimationClip>();
            var shots = p.Models.Select(m => (model: m, clip: (AnimationClip)null)).Concat(clips.Select(c => (model: p.Models[0], clip: c))).ToList();
            int rows = (shots.Count + columns - 1) / columns;
            var sheet = new Texture2D(cell * Mathf.Min(columns, shots.Count), cell * rows, TextureFormat.RGB24, false);
            var target = new RenderTexture(cell, cell, 24);
            var holder = new GameObject("PreviewCamera"); var lamp = new GameObject("PreviewLight");
            SceneManager.MoveGameObjectToScene(holder, scene); SceneManager.MoveGameObjectToScene(lamp, scene);
            var light = lamp.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.1f; lamp.transform.rotation = Quaternion.Euler(40, 160, 0);
            var cam = holder.AddComponent<Camera>();
            cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.35f, 0.37f, 0.42f); cam.targetTexture = target; cam.fieldOfView = 30;
            for (int i = 0; i < shots.Count; i++)
            {
                var go = ModelVerifier.Spawn(p.PrefabPath(p.ModelName(shots[i].model)), scene);
                if (shots[i].clip == null) ModelBuilder.BindPose(go); else shots[i].clip.SampleAnimation(go, shots[i].clip.length * 0.4f);
                var b = ModelVerifier.Bounds(go);
                holder.transform.position = b.center + new Vector3(0.45f, 0.25f, 1).normalized * b.extents.magnitude * 4;     // in front: assets face +Z
                holder.transform.LookAt(b.center);
                cam.Render();
                RenderTexture.active = target;
                sheet.ReadPixels(new Rect(0, 0, cell, cell), cell * (i % columns), cell * (rows - 1 - i / columns));
                RenderTexture.active = null;
                Object.DestroyImmediate(go);
            }
            cam.targetTexture = null;
            Object.DestroyImmediate(target); Object.DestroyImmediate(holder); Object.DestroyImmediate(lamp);
            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
            File.WriteAllBytes(file, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            r.Data["preview"] = file;
            r.Data["preview_order"] = shots.Select(x => x.clip == null ? p.ModelName(x.model) : x.clip.name).ToList();
        }
    }
}
