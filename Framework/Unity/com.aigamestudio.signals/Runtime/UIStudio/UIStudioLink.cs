using System;
using System.Collections.Generic;
using UIStudio;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>Shows the game's signals on the screens of UI Studio and brings button presses back as commands. Added by integrate_ui.</summary>
    [RequireComponent(typeof(UIRoot), typeof(UIScreens)), DefaultExecutionOrder(-90)]
    public sealed class UIStudioLink : MonoBehaviour, ISignalDelivery
    {
        [Serializable] public struct ScreenKind { public string id, kind; public bool playing; }

        [SerializeField] private List<ScreenKind> kinds = new List<ScreenKind>();
        [SerializeField, Tooltip("State that belongs to the screens (open tab, sliders). The game may read it.")] private List<string> ownKeys = new List<string>();

        private static readonly Dictionary<string, string> Cues = new Dictionary<string, string>
        { ["button"] = "ui.button.click", ["popup"] = "ui.panel.open", ["navigate"] = "ui.tab", ["error"] = "ui.error", ["reward"] = "ui.reward" };

        private readonly List<(string key, Action action)> _listening = new List<(string, Action)>();
        private readonly HashSet<string> _refused = new HashSet<string>();
        private UIRoot _ui;
        private UIScreens _screens;
        private bool _waiting;
        private string _wanted;

        public UIRoot Root => _ui;
        public UIScreens Screens => _screens;
        /// <summary>Screens the game asked for that this UI does not have.</summary>
        public IReadOnlyCollection<string> MissingScreens => _refused;

        public void Configure(IEnumerable<ScreenKind> screens, IEnumerable<string> own) { kinds = new List<ScreenKind>(screens); ownKeys = new List<string>(own); }

        private void Awake()
        {
            _ui = GetComponent<UIRoot>();
            _screens = GetComponent<UIScreens>();
            GameSignals.HasScreens = true;
        }

        private void OnEnable()
        {
            _ui.Command += OnCommand;
            _screens.Changed += OnScreen;
            UIRoot.Sound += OnSound;
            GameSignals.Changed += Show;
            GameSignals.ScreenWanted += Want;
            foreach (var s in new List<KeyValuePair<string, object>>(GameSignals.All)) Show(s.Key, s.Value);
            foreach (var key in ownKeys)
            {
                string k = key;
                void Tell() => FromScreen(k);
                _ui.Data.Listen(k, Tell);
                _listening.Add((k, Tell));
                FromScreen(k);
            }
        }

        private void Start()
        {
            foreach (var k in new[] { "settings.music", "settings.sfx" }) if (!GameSignals.Has(k)) GameSignals.Set(k, 1);      // no sound package that knows better
        }

        private void OnDisable()
        {
            _ui.Command -= OnCommand;
            _screens.Changed -= OnScreen;
            UIRoot.Sound -= OnSound;
            GameSignals.Changed -= Show;
            GameSignals.ScreenWanted -= Want;
            foreach (var (k, a) in _listening) _ui.Data.Unlisten(k, a);
            _listening.Clear();
        }

        private void OnDestroy() { GameSignals.HasScreens = false; GameSignals.Screen = ""; GameSignals.ScreenCoversGame = false; }

        private void Show(string key, object value)
        {
            if (value is List<Dictionary<string, object>> rows)
            {
                var copy = new List<object>(rows.Count);
                foreach (var r in rows) copy.Add(new Dictionary<string, object>(r));
                value = copy;
            }
            _ui.Data.Set(key, value);
        }

        private void FromScreen(string key)
        {
            GameSignals.ScreenKeys.Add(key);
            switch (_ui.Data.Get(key))
            {
                case double d: GameSignals.Set(key, d); break;
                case bool b: GameSignals.Set(key, b); break;
                case string s: GameSignals.Set(key, s); break;
            }
        }

        public IEnumerable<string> Problems()
        {
            if (_screens.Depth == 0) yield return "UI: no screen is open";
            foreach (var kind in _refused) yield return $"UI: the game opens '{kind}', but there is no such screen";
            foreach (var p in GameSignals.All)
                if (!(p.Value is List<Dictionary<string, object>> rows) ? !Equals(_ui.Data.Get(p.Key), p.Value) : _ui.Data.List(p.Key)?.Count != rows.Count)
                    yield return $"UI: '{p.Key}' is {_ui.Data.Get(p.Key) ?? "empty"}, the game says {p.Value}";
            foreach (var t in GetComponentsInChildren<TMPro.TMP_Text>())
                if (t.text.Contains("⟦") || t.text.StartsWith("@")) yield return $"UI: '{t.name}' shows the untranslated text {t.text}";
        }

        private void OnCommand(UICommand c) => c.Complete(GameSignals.Send(c.name, c.argument, c.item?.Text("id") ?? ""));
        private static void OnSound(string name) => GameSignals.Cue(Cues.TryGetValue(name, out var cue) ? cue : "ui." + name);

        private void OnScreen(string id)
        {
            var k = kinds.Find(x => x.id == id);
            GameSignals.Screen = k.kind ?? "";
            GameSignals.ScreenCoversGame = !string.IsNullOrEmpty(id) && !k.playing;
        }

        // A screen cannot change during a transition, and the first one has to be there before another can lie on top. So the last wish waits for its turn.
        private void Want(string kind) { _wanted = kind; _waiting = true; }

        private void Update()
        {
            if (!_waiting || _screens.InputBlocked || _screens.Depth == 0) return;
            _waiting = false;
            if (_wanted == null) { if (_screens.Depth > 1) _screens.CloseAll(); return; }
            var k = kinds.Find(x => x.kind == _wanted);
            if (string.IsNullOrEmpty(k.id)) { if (_refused.Add(_wanted)) Debug.LogWarning($"[Signals] this UI has no screen of the kind '{_wanted}'"); return; }
            _screens.Push(k.id);
        }
    }
}
