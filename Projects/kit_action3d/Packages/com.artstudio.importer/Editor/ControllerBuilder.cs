using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ArtStudio.Importer
{
    /// <summary>
    /// One state per clip. Idle, Walk and Run are driven by the float Speed. Other looping clips get a bool, one-shot clips get a trigger
    /// and return to Idle. Death can start from any state and never returns.
    /// </summary>
    internal static class ControllerBuilder
    {
        public sealed class State { public string Name; public bool Loop; public float Speed; public Motion Motion; public Action<AnimatorController, AnimatorState> Fill; }

        static readonly string[] Locomotion = { "Idle", "Walk", "Run" };
        public static bool IsFinal(string name) => name == "Death" || name == "Die";

        /// <summary>Speed above which Walk and Run start. Without speeds in the manifest: Walk = 1, Run = 2.</summary>
        public static (float walk, float run) Thresholds(float walk, float run)
        {
            if (walk <= 0) walk = 1;
            if (run <= walk) run = walk * 2;
            return (walk * 0.25f, (walk + run) / 2);
        }

        public static AnimatorController Build(string path, List<State> clips, float blend, params string[] extraFloats)
        {
            Package.Folder(path);
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (ac == null) ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            // Rebuild in place so references to the controller survive a reimport.
            foreach (var old in AssetDatabase.LoadAllAssetsAtPath(path)) if (old != ac && old != null) UnityEngine.Object.DestroyImmediate(old, true);
            ac.parameters = new AnimatorControllerParameter[0];
            ac.layers = new AnimatorControllerLayer[0];
            ac.AddLayer("Base Layer");
            var sm = ac.layers[0].stateMachine;
            foreach (var f in extraFloats) ac.AddParameter(f, AnimatorControllerParameterType.Float);

            var states = new Dictionary<string, AnimatorState>();
            for (int i = 0; i < clips.Count; i++)
            {
                var s = sm.AddState(clips[i].Name, new Vector3(300 + 260 * (i / 6), 60 * (i % 6)));
                s.motion = clips[i].Motion;
                clips[i].Fill?.Invoke(ac, s);
                states[clips[i].Name] = s;
            }
            var home = states.TryGetValue("Idle", out var idle) ? idle : states[(clips.FirstOrDefault(c => c.Loop) ?? clips[0]).Name];
            sm.defaultState = home;

            Func<string, float> speed = n => clips.FirstOrDefault(c => c.Name == n)?.Speed ?? 0;
            var (walkAt, runAt) = Thresholds(speed("Walk"), speed("Run"));
            var moving = Locomotion.Where(states.ContainsKey).ToList();
            if (moving.Count > 1)
            {
                ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
                for (int i = 0; i + 1 < moving.Count; i++)
                {
                    float at = moving[i + 1] == "Run" && moving[i] == "Walk" ? runAt : walkAt;
                    Link(states[moving[i]], states[moving[i + 1]], blend).AddCondition(AnimatorConditionMode.Greater, at, "Speed");
                    Link(states[moving[i + 1]], states[moving[i]], blend).AddCondition(AnimatorConditionMode.Less, at * 0.9f, "Speed");
                }
            }
            var ground = moving.Count > 0 ? moving.Select(n => states[n]).ToList() : new List<AnimatorState> { home };
            var actions = clips.Where(c => !ground.Contains(states[c.Name])).ToList();
            foreach (var c in actions)
            {
                var s = states[c.Name];
                if (IsFinal(c.Name))
                {
                    ac.AddParameter(c.Name, AnimatorControllerParameterType.Trigger);
                    var t = sm.AddAnyStateTransition(s);
                    t.duration = blend; t.hasFixedDuration = true; t.canTransitionToSelf = false;
                    t.AddCondition(AnimatorConditionMode.If, 0, c.Name);
                    continue;
                }
                ac.AddParameter(c.Name, c.Loop ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Trigger);
                var from = c.Name == "Hit" ? ground.Concat(actions.Where(a => a != c && !IsFinal(a.Name)).Select(a => states[a.Name])) : ground;    // a hit interrupts actions
                foreach (var g in from) Link(g, s, blend * 0.5f).AddCondition(AnimatorConditionMode.If, 0, c.Name);
                var back = Link(s, home, blend);
                if (c.Loop) { back.AddCondition(AnimatorConditionMode.IfNot, 0, c.Name); continue; }
                back.hasExitTime = true;
                back.exitTime = blend > 0 ? 0.9f : 1;
            }
            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssetIfDirty(ac);
            return ac;
        }

        static AnimatorStateTransition Link(AnimatorState from, AnimatorState to, float blend)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = blend;
            return t;
        }
    }
}
