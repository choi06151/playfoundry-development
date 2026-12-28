using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>
    /// The border between a game and its presentation. The game writes state, names what happened and answers commands; whoever is installed (screens of
    /// UI Studio, sounds of Audio Studio, a test) listens. The game never knows who does, so it also runs with nobody listening.
    /// Names follow the other studios: state "wallet.gold", cue "combat.enemy.destroy", command "purchase_upgrade", screen "result".
    /// </summary>
    public static class GameSignals
    {
        private static readonly Dictionary<string, object> State = new Dictionary<string, object>();
        private static readonly Dictionary<string, Func<string, string, bool>> Commands = new Dictionary<string, Func<string, string, bool>>();
        private static readonly HashSet<string> Seen = new HashSet<string>(), Screens = new HashSet<string>();

        /// <summary>Key and new value: double, bool, string or a list of rows. Not raised when nothing changed.</summary>
        public static event Action<string, object> Changed;
        /// <summary>Something happened. The position is null for sounds without a place.</summary>
        public static event Action<string, Vector3?> Cued;
        /// <summary>The game wants a kind of screen on top ("result"), or null to close everything above the game.</summary>
        public static event Action<string> ScreenWanted;

        /// <summary>Screens from outside are installed. Placeholder HUDs of a game stay away then.</summary>
        public static bool HasScreens { get; set; }
        /// <summary>Kind of the screen on top, written by the screens.</summary>
        public static string Screen { get; set; } = "";
        /// <summary>A menu covers the game. Real-time games pause then.</summary>
        public static bool ScreenCoversGame { get; set; }

        public static IEnumerable<KeyValuePair<string, object>> All => State;
        /// <summary>Every cue since the start, for tests and for finding sounds that are never asked for.</summary>
        public static IReadOnlyCollection<string> CuesSeen => Seen;
        /// <summary>State that the screens keep for themselves, such as an open tab. The game may read it.</summary>
        public static ISet<string> ScreenKeys => Screens;
        public static IReadOnlyCollection<string> CommandNames => Commands.Keys;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Start() { Reset(); Changed = null; Cued = null; ScreenWanted = null; HasScreens = false; }

        /// <summary>Forgets state and seen cues. Listeners and commands stay, because their owners remove them.</summary>
        public static void Reset() { State.Clear(); Seen.Clear(); Screens.Clear(); Screen = ""; ScreenCoversGame = false; }

        // --- state ---------------------------------------------------------------------------------------------------

        public static void Set(string key, double value) => Write(key, double.IsNaN(value) ? 0 : Math.Max(-1e300, Math.Min(1e300, value)));      // number formats never end on infinity
        public static void Set(string key, bool value) => Write(key, value);
        public static void Set(string key, string value) => Write(key, value ?? "");
        /// <summary>Rows of a list. Every row should have an "id"; a command that starts in a row brings it back.</summary>
        public static void Set(string key, List<Dictionary<string, object>> rows)
        {
            foreach (var r in rows)
                foreach (var k in new List<string>(r.Keys))
                    if (r[k] is int i) r[k] = (double)i; else if (r[k] is float f) r[k] = (double)f; else if (r[k] is long l) r[k] = (double)l;
            if (State.TryGetValue(key, out var old) && old is List<Dictionary<string, object>> o && Same(o, rows)) return;
            State[key] = rows;
            Changed?.Invoke(key, rows);
        }

        private static void Write(string key, object value)
        {
            if (State.TryGetValue(key, out var old) && Equals(old, value)) return;
            State[key] = value;
            Changed?.Invoke(key, value);
        }

        private static bool Same(List<Dictionary<string, object>> a, List<Dictionary<string, object>> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Count != b[i].Count) return false;
                foreach (var p in a[i]) if (!b[i].TryGetValue(p.Key, out var v) || !Equals(p.Value, v)) return false;
            }
            return true;
        }

        public static bool Has(string key) => State.ContainsKey(key);
        public static object Get(string key) => State.TryGetValue(key, out var v) ? v : null;
        public static double Number(string key, double fallback = 0) => Get(key) is double d ? d : fallback;
        public static string Text(string key, string fallback = "") => Get(key) as string ?? fallback;
        public static bool Flag(string key) => Get(key) is bool b && b;
        public static List<Dictionary<string, object>> Rows(string key) => Get(key) as List<Dictionary<string, object>>;

        // --- cues and screens ----------------------------------------------------------------------------------------

        /// <summary>Call it for every event, also many times per second. What plays, and how often, is decided by the sound data.</summary>
        public static void Cue(string name, Vector3? at = null) { Seen.Add(name); Cued?.Invoke(name, at); }

        public static void Open(string kind) => ScreenWanted?.Invoke(kind);
        public static void CloseScreens() => ScreenWanted?.Invoke(null);

        // --- commands ------------------------------------------------------------------------------------------------

        /// <summary>The handler gets the argument and the id of the row, and says whether it worked. Remove it when the owner goes away.</summary>
        public static void Handle(string command, Func<string, string, bool> handler) => Commands[command] = handler;
        /// <summary>Removes the handler only if it is still this one, because a reloaded scene may have registered its own already.</summary>
        public static void Unhandle(string command, Func<string, string, bool> handler) { if (Commands.TryGetValue(command, out var h) && h == handler) Commands.Remove(command); }

        /// <summary>False when the game refused, or when it does not know the command.</summary>
        public static bool Send(string command, string argument = "", string item = "")
        {
            if (Commands.TryGetValue(command, out var h)) return h(argument, item);
            Debug.LogWarning($"[Signals] the game has no command '{command}'");
            return false;
        }
    }
}
