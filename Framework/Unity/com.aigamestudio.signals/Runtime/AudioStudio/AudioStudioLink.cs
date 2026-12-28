using System;
using System.Collections.Generic;
using AIGameStudio.Audio;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>Plays the sounds of an Audio Studio package for the cues of the game. Added by integrate_audio, which also chooses the pairs.</summary>
    [RequireComponent(typeof(AudioServiceBehaviour)), DefaultExecutionOrder(-400)]
    public sealed class AudioStudioLink : MonoBehaviour, ISignalDelivery
    {
        [Serializable] public struct Pair { public string cue, sound; }

        [SerializeField] private List<Pair> pairs = new List<Pair>();

        private readonly Dictionary<string, string> _sound = new Dictionary<string, string>();
        private readonly HashSet<string> _parameters = new HashSet<string> { "combat_intensity" };
        private readonly HashSet<string> _silent = new HashSet<string>();
        private readonly Dictionary<string, int> _played = new Dictionary<string, int>();
        private AudioServiceBehaviour _host;
        private int _asked;
        private Transform _ear;

        /// <summary>How often each sound really started. The rules of an event may drop requests.</summary>
        public IReadOnlyDictionary<string, int> Played => _played;
        /// <summary>Cues that happened and have no sound in this package.</summary>
        public IReadOnlyCollection<string> Silent => _silent;
        public AudioService Audio => _host.Audio;

        public void Configure(IEnumerable<Pair> list) => pairs = new List<Pair>(list);

        private void Awake()
        {
            _host = GetComponent<AudioServiceBehaviour>();
            if (_host.Audio == null) { enabled = false; return; }              // the service has already said what is wrong
            foreach (var e in Audio.Library.events)
            {
                _sound[e.id] = e.id;                                           // a cue with the name of a sound needs no pair
                if (!string.IsNullOrEmpty(e.tierParameter)) _parameters.Add(e.tierParameter);
            }
            foreach (var p in pairs) if (_sound.ContainsKey(p.sound)) _sound[p.cue] = p.sound; else Debug.LogError($"[Signals] '{p.cue}': the package has no sound '{p.sound}'", this);
        }

        private void OnEnable()
        {
            if (_host.Audio == null) return;
            GameSignals.Cued += Play;
            GameSignals.Changed += Follow;
            GameSignals.Set("settings.music", Audio.GetVolume("Music"));
            GameSignals.Set("settings.sfx", Audio.GetVolume("SFX"));
        }

        private void Start()
        {
            // The service chooses the music itself only when the package maps combat_intensity to sections.
            if (_host.Audio != null && Audio.Library.music.follow.Length == 0) Section(Audio.Library.music.start);
        }

        private void Section(string name)
        {
            if (Audio.Library.music.follow.Length > 0) return;
            foreach (var s in Audio.Library.music.sections) if (s.name == name) { Audio.Music.SetSection(name); return; }
        }

        private void OnDisable() { GameSignals.Cued -= Play; GameSignals.Changed -= Follow; }

        private void Play(string cue, Vector3? at)
        {
            if (cue == "combat.boss.phase") Section("boss");
            else if (cue == "reward.victory") Section("victory");
            else if (cue == "reward.retry") Section(Audio.Library.music.start);
            if (!_sound.TryGetValue(cue, out var id)) { _silent.Add(cue); return; }
            _asked++;
            if (at == null && _ear == null && FindFirstObjectByType<AudioListener>() is AudioListener l) _ear = l.transform;
            if (Audio.Play(id, at ?? (_ear != null ? _ear.position : Vector3.zero)).Started) _played[id] = _played.TryGetValue(id, out int n) ? n + 1 : 1;
        }

        public IEnumerable<string> Problems()
        {
            if (_host.Audio == null) { yield return "Audio: the service did not start"; yield break; }
            if (FindFirstObjectByType<AudioListener>() == null) yield return "Audio: the scene has no AudioListener";
            if (_asked > 0 && _played.Count == 0) yield return $"Audio: {_asked} sounds were asked for and none started";
            if (Audio.Library.music.sections.Length > 0 && string.IsNullOrEmpty(Audio.Music.Current)) yield return "Audio: the package has music and none plays";
        }

        private void Follow(string key, object value)
        {
            if (!(value is double d)) return;
            if (key == "settings.music") Volume("Music", d);
            else if (key == "settings.sfx") Volume("SFX", d);
            else if (_parameters.Contains(key)) Audio.SetParameter(key, (float)d);
        }

        private void Volume(string bus, double value) { if (Mathf.Abs(Audio.GetVolume(bus) - (float)value) > 0.001f) _host.SetPlayerVolume(bus, (float)value); }
    }
}
