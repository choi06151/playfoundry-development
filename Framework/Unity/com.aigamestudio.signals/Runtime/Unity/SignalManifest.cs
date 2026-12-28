using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>
    /// What a game says it sends and understands (Assets/Game/Data/signals.json). The studio compares it with a delivered UI and sound package before it
    /// installs them, so the file has to be true: a play test of the game records a session and compares it with <see cref="SignalRecorder"/>.
    /// </summary>
    [Serializable]
    public sealed class SignalManifest
    {
        [Serializable] public sealed class ListDef { public string key; public string[] fields = Array.Empty<string>(); }

        /// <summary>state: values the game writes. reads: values it takes from screens. texts: "@" tokens a UI has to know.</summary>
        public string[] state = Array.Empty<string>(), reads = Array.Empty<string>(), commands = Array.Empty<string>(), screens = Array.Empty<string>(), cues = Array.Empty<string>(), texts = Array.Empty<string>();
        public ListDef[] lists = Array.Empty<ListDef>();

        public static SignalManifest Read(string json) => JsonUtility.FromJson<SignalManifest>(json);
    }

    /// <summary>Remembers which signals passed, for comparing a game with its manifest.</summary>
    public sealed class SignalRecorder : IDisposable
    {
        private readonly HashSet<string> _state = new HashSet<string>(), _cues = new HashSet<string>(), _screens = new HashSet<string>(), _texts = new HashSet<string>(), _commands = new HashSet<string>();
        private readonly Dictionary<string, HashSet<string>> _lists = new Dictionary<string, HashSet<string>>();

        public IReadOnlyCollection<string> Cues => _cues;
        public IReadOnlyCollection<string> Screens => _screens;

        public SignalRecorder()
        {
            foreach (var p in GameSignals.All.ToList()) OnState(p.Key, p.Value);
            GameSignals.Changed += OnState;
            GameSignals.Cued += OnCue;
            GameSignals.ScreenWanted += OnScreen;
        }

        public void Dispose() { GameSignals.Changed -= OnState; GameSignals.Cued -= OnCue; GameSignals.ScreenWanted -= OnScreen; }

        private void OnCue(string name, Vector3? at) => _cues.Add(name);
        private void OnScreen(string kind) { if (kind != null) _screens.Add(kind); }
        private void Text(object v) { if (v is string s && s.StartsWith("@")) _texts.Add(s); }

        /// <summary>Written by installed screens and sounds: the open tab, the volume, the name of the language.</summary>
        private static bool Foreign(string key) => key.StartsWith("settings.") || GameSignals.ScreenKeys.Contains(key);

        private void OnState(string key, object value)
        {
            if (!Foreign(key)) Text(value);
            foreach (var c in GameSignals.CommandNames) _commands.Add(c);
            if (!(value is List<Dictionary<string, object>> rows)) { _state.Add(key); return; }
            if (!_lists.TryGetValue(key, out var fields)) _lists[key] = fields = new HashSet<string>();
            foreach (var r in rows) foreach (var f in r) { fields.Add(f.Key); Text(f.Value); }
        }

        /// <summary>Both directions: declared but never happened, and happened but not declared. Signals of installed screens and sounds are not the game's.</summary>
        public List<string> Differences(SignalManifest m)
        {
            var found = new List<string>();
            void Compare(string what, IEnumerable<string> declared, IEnumerable<string> seen)
            {
                var d = new HashSet<string>(declared); var s = new HashSet<string>(seen);
                found.AddRange(d.Except(s).Select(x => $"{what} '{x}' is declared but did not happen"));
                found.AddRange(s.Except(d).Select(x => $"{what} '{x}' happened but is not declared"));
            }
            Compare("state", m.state, _state.Where(k => !Foreign(k) && !m.reads.Contains(k)));
            Compare("cue", m.cues, _cues.Where(c => !c.StartsWith("ui.")));
            Compare("screen", m.screens, _screens);
            Compare("command", m.commands, _commands);
            Compare("text", m.texts, _texts);
            Compare("list", m.lists.Select(l => l.key), _lists.Keys);
            foreach (var l in m.lists) if (_lists.TryGetValue(l.key, out var fields)) Compare($"field of {l.key}", l.fields, fields);
            return found;
        }
    }
}
