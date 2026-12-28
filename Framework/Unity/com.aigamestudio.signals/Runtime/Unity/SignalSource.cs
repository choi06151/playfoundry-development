using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>Base of the one component per game that speaks to <see cref="GameSignals"/>. It registers commands for its lifetime and sends state a few times per second.</summary>
    public abstract class SignalSource : MonoBehaviour
    {
        [SerializeField, Min(0.02f)] private float interval = 0.1f;
        private readonly List<(string name, Func<string, string, bool> handler)> _mine = new List<(string, Func<string, string, bool>)>();
        private float _wait;

        protected void Command(string name, Func<string, string, bool> handler) { GameSignals.Handle(name, handler); _mine.Add((name, handler)); }
        /// <summary>Write the state. Equal values cost nothing further.</summary>
        protected abstract void Push();
        /// <summary>Send at the next frame instead of waiting, after something the player did.</summary>
        protected void PushSoon() => _wait = 0;

        protected virtual void Update()
        {
            if ((_wait -= Time.unscaledDeltaTime) > 0) return;
            _wait = interval;
            Push();
        }

        protected virtual void OnDestroy()
        {
            foreach (var (name, handler) in _mine) GameSignals.Unhandle(name, handler);
            _mine.Clear();
        }

        protected static Dictionary<string, object> Row(string id, params (string key, object value)[] fields)
        {
            var r = new Dictionary<string, object> { ["id"] = id };
            foreach (var (k, v) in fields) r[k] = v;
            return r;
        }

        // Names that UI Studio uses for the same things in every genre.
        protected static void Vitals(double health, double max)
        {
            GameSignals.Set("player.hp", Math.Ceiling(health));
            GameSignals.Set("player.hp_max", max);
            GameSignals.Set("player.hp01", max > 0 ? health / max : 0);
        }

        /// <param name="slot">q, w, e or r</param>
        /// <param name="left">Seconds until it can be used again, of <paramref name="total"/>.</param>
        protected static void Skill(string slot, string icon, double left, double total)
        {
            GameSignals.Set($"skills.{slot}.icon", icon);
            GameSignals.Set($"skills.{slot}.remaining", Math.Max(0, left));
            GameSignals.Set($"skills.{slot}.cooldown", total > 0 ? Math.Max(0, Math.Min(1, left / total)) : 0);
        }

        protected static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";
        protected static Dictionary<string, object> Stat(string name, string value) => Row(name, ("name", name), ("value", value), ("delta", ""));

        /// <summary>Leaves the game where a program can end itself. A browser tab and the editor cannot.</summary>
        protected static bool Quit(string argument, string item)
        {
            if (Application.isEditor || Application.platform == RuntimePlatform.WebGLPlayer) return false;
            Application.Quit();
            return true;
        }
    }
}
