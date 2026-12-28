using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Profiling;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// `Game.exe -aigsPerf out.json [-aigsPerfSeconds 10] [-aigsPerfWarmup 3]` measures the running game and quits. Without the argument it does nothing.
    /// Garbage and draw call counters exist only in development builds; a counter that is missing is left out of the file instead of written as zero.
    /// </summary>
    public sealed class PerformanceProbe : MonoBehaviour
    {
        private string _file;
        private float _seconds, _warmup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string file = Arg("-aigsPerf");
            if (file == null) return;
            var p = new GameObject("PerformanceProbe").AddComponent<PerformanceProbe>();
            DontDestroyOnLoad(p.gameObject);
            p._file = file;
            p._seconds = Number("-aigsPerfSeconds", 10);
            p._warmup = Number("-aigsPerfWarmup", 3);
        }

        private static string Arg(string name) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        private static float Number(string name, float fallback) => float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        private IEnumerator Start()
        {
            QualitySettings.vSyncCount = 0;                     // measure the work, not the wait for the monitor
            Application.targetFrameRate = -1;
            yield return new WaitForSecondsRealtime(_warmup);
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            var counters = new Dictionary<string, ProfilerRecorder>
            {
                ["gc_bytes_per_frame"] = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame"),
                ["draw_calls"] = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count"),
                ["set_pass_calls"] = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count"),
                ["triangles"] = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count"),
                ["memory_mb"] = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory"),
            };
            var sums = counters.Keys.ToDictionary(k => k, k => 0.0);
            var frames = new List<double>(20000);
            var gpu = new List<double>(20000);
            var timing = new FrameTiming[1];
            double firstMemory = 0;
            float end = Time.realtimeSinceStartup + _seconds;
            while (Time.realtimeSinceStartup < end)
            {
                yield return null;
                frames.Add(Time.unscaledDeltaTime * 1000.0);
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) gpu.Add(timing[0].gpuFrameTime);
                foreach (var c in counters) if (c.Value.Valid) sums[c.Key] += c.Value.LastValue;
                if (firstMemory == 0 && counters["memory_mb"].Valid) firstMemory = counters["memory_mb"].LastValue;
            }
            var o = new StringBuilder("{");
            void Add(string k, double v) => o.Append(o.Length > 1 ? ", " : "").Append('"').Append(k).Append("\": ").Append(v.ToString("0.###", CultureInfo.InvariantCulture));
            void Text(string k, string v) => o.Append(o.Length > 1 ? ", " : "").Append('"').Append(k).Append("\": \"").Append(v.Replace("\\", "\\\\").Replace("\"", "'")).Append('"');
            Text("scene", scene);
            Add("frames", frames.Count);
            Add("frame_ms_avg", frames.Average());
            Add("frame_ms_p95", Percentile(frames, 0.95));
            Add("frame_ms_p99", Percentile(frames, 0.99));
            Add("frame_ms_max", frames.Max());
            if (gpu.Count > 0) Add("gpu_ms_avg", gpu.Average());
            const double mb = 1024.0 * 1024.0;
            foreach (var c in counters)
                if (c.Value.Valid) Add(c.Key, sums[c.Key] / frames.Count / (c.Key == "memory_mb" ? mb : 1));
            if (counters["memory_mb"].Valid) Add("memory_growth_mb", (counters["memory_mb"].LastValue - firstMemory) / mb);
            Text("gpu", SystemInfo.graphicsDeviceName);
            Text("cpu", SystemInfo.processorType);
            Text("resolution", Screen.width + "x" + Screen.height);
            o.Append(", \"development\": ").Append(Debug.isDebugBuild ? "true" : "false").Append('}');
            foreach (var c in counters.Values) c.Dispose();
            File.WriteAllText(_file, o.ToString());
            Application.Quit();
        }

        private static double Percentile(List<double> values, double p) { var s = values.OrderBy(v => v).ToList(); return s[Math.Min(s.Count - 1, (int)(s.Count * p))]; }
    }
}
