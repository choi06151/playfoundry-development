using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ArtStudio.Importer
{
    /// <summary>Plays the generated controllers with Animator.Update and checks which state they reach.</summary>
    internal static class ControllerVerifier
    {
        public static void Model(Package p, Scene scene, Report r) =>
            Play(p.ControllerPath, p.PrefabPath(p.ModelName(p.Models[0])), p.Clips.Select(c => (c.Name, c.Loop, c.Length)).ToList(),
                ControllerBuilder.Thresholds(Speed(p, "Walk"), Speed(p, "Run")), scene, r, "controller");

        public static float Speed(Package p, string clip) => p.Clips.FirstOrDefault(c => c.Name == clip)?.Speed ?? 0;

        public static void Play(string path, string prefab, List<(string name, bool loop, float length)> clips, (float walk, float run) at, Scene scene, Report r, string check)
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (ac == null) { r.Check(check, false, $"{path} is missing"); return; }
            var states = ac.layers[0].stateMachine.states.Select(s => s.state).ToList();
            var problems = clips.Where(c => states.All(s => s.name != c.name)).Select(c => $"no state {c.name}").ToList();
            problems.AddRange(states.Where(s => s.motion == null).Select(s => $"state {s.name} has no motion"));
            var go = ModelVerifier.Spawn(prefab, scene);
            var animator = go.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            string home = ac.layers[0].stateMachine.defaultState.name;
            var seen = new List<string>();
            void Step(float seconds) { for (float t = 0; t < seconds; t += 1 / 30f) animator.Update(1 / 30f); }
            void Expect(string state, string when)
            {
                bool ok = animator.GetCurrentAnimatorStateInfo(0).IsName(state) && !animator.IsInTransition(0);
                if (ok) seen.Add(state); else problems.Add($"{when}: expected {state}");
            }
            void Reset() { animator.Rebind(); animator.Update(0); }
            Reset();
            Expect(home, "start");
            bool Has(string n) => clips.Any(c => c.name == n);
            if (Has("Idle") && Has("Walk"))
            {
                animator.SetFloat("Speed", (at.walk + at.run) / 2); Step(0.5f); Expect("Walk", "walking speed");
                if (Has("Run")) { animator.SetFloat("Speed", at.run * 1.5f); Step(0.5f); Expect("Run", "running speed"); }
                animator.SetFloat("Speed", 0); Step(1); Expect("Idle", "speed 0");
            }
            foreach (var c in clips.Where(c => c.name != home && c.name != "Walk" && c.name != "Run"))
            {
                Reset();
                if (c.loop) animator.SetBool(c.name, true); else animator.SetTrigger(c.name);
                Step(c.length * 0.5f); Expect(c.name, $"{c.name} set");
                if (c.loop) animator.SetBool(c.name, false);
                Step(c.length + 1);
                Expect(ControllerBuilder.IsFinal(c.name) ? c.name : home, $"after {c.name}");
            }
            Object.DestroyImmediate(go);
            r.Check(check, problems.Count == 0, problems.Count == 0 ? $"{states.Count} states, played {string.Join(" > ", seen)}" : string.Join("; ", problems));
        }
    }
}
