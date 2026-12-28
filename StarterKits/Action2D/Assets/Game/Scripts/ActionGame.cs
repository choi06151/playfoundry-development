using System.Collections.Generic;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using UnityEngine;
using UnityEngine.UI;

namespace Game
{
    public enum FightState { Fighting, Won, Lost }

    /// <summary>Win, lose, restart, pause and a placeholder HUD. Restarting resets the objects instead of reloading the scene, so it takes no time.</summary>
    public sealed class ActionGame : MonoBehaviour
    {
        [SerializeField] private PlayerActor player;
        [SerializeField] private BossActor boss;
        [SerializeField] private List<WalkerEnemy> enemies = new List<WalkerEnemy>();
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private TimeControl time;
        [SerializeField] private float loseDelay = 0.8f;

        private Vector2 _start;
        private RectTransform _playerBar, _bossBar;
        private Text _message;
        private float _sinceEnd;

        /// <summary>A new fight began after the last one was over.</summary>
        public event System.Action Restarted;
        public FightState State { get; private set; }
        /// <summary>Real seconds since the fight was won or lost.</summary>
        public float SinceEnd => _sinceEnd;
        public int Dodges { get; private set; }
        public PlayerActor Player => player;
        public BossActor Boss => boss;
        public IReadOnlyList<WalkerEnemy> Enemies => enemies;

        private void Start()
        {
            _start = player.transform.position;
            player.Damageable.Health.Died += OnLost;
            player.PerfectDodge += OnDodge;
            boss.Defeated += OnWon;
            input.Pressed += OnPressed;
            if (!GameSignals.HasScreens) BuildHud();
        }

        private void OnDestroy()
        {
            player.Damageable.Health.Died -= OnLost;
            player.PerfectDodge -= OnDodge;
            boss.Defeated -= OnWon;
            input.Pressed -= OnPressed;
        }

        private void OnDodge() { Dodges++; GameSignals.Cue("movement.dodge", player.transform.position); }
        private void OnLost() { State = FightState.Lost; _sinceEnd = 0; time.Slow(0.3f, 0.6f); GameSignals.Cue("combat.player.death", player.transform.position); GameSignals.Cue("reward.defeat"); }
        private void OnWon() { State = FightState.Won; _sinceEnd = 0; time.Slow(0.25f, 1); GameSignals.Cue("reward.victory"); }

        private void OnPressed(string action)
        {
            if (GameSignals.HasScreens) return;                              // screens bring pause and restart as commands; the same key must not do both
            if (action == PlayerInputSource.Pause) time.Paused = !time.Paused;
            else if (State != FightState.Fighting && _sinceEnd > loseDelay && (action == PlayerInputSource.Jump || action == PlayerInputSource.Attack)) Restart();
        }

        public void Restart()
        {
            State = FightState.Fighting;
            Dodges = 0;
            player.Respawn(_start);
            boss.ResetBoss();
            foreach (var e in enemies) e.Respawn();
            GameSignals.Cue("reward.retry");
            Restarted?.Invoke();
        }

        private void Update()
        {
            _sinceEnd += Time.unscaledDeltaTime;
            if (_message == null) return;
            _playerBar.anchorMax = new Vector2((float)player.Damageable.Health.Fraction, 1);
            _bossBar.anchorMax = new Vector2((float)boss.Damageable.Health.Fraction, 1);
            _message.text = time.Paused ? "Paused" : State == FightState.Won ? "VICTORY\nJump to fight again" : State == FightState.Lost ? "DEFEATED\nJump to retry" : "";
        }

        private void BuildHud()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
            canvas.transform.SetParent(transform);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var s = canvas.GetComponent<CanvasScaler>();
            s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            s.referenceResolution = new Vector2(1280, 720);
            _playerBar = Bar(canvas.transform, new Vector2(0.02f, 0.93f), new Vector2(0.3f, 0.96f), new Color(0.35f, 0.85f, 0.5f));
            _bossBar = Bar(canvas.transform, new Vector2(0.25f, 0.05f), new Vector2(0.75f, 0.08f), new Color(0.9f, 0.3f, 0.35f));
            _message = new GameObject("Message", typeof(Text)).GetComponent<Text>();
            _message.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _message.fontSize = 48; _message.alignment = TextAnchor.MiddleCenter; _message.color = Color.white;
            _message.rectTransform.SetParent(canvas.transform, false);
            _message.rectTransform.anchorMin = Vector2.zero; _message.rectTransform.anchorMax = Vector2.one;
            _message.rectTransform.offsetMin = _message.rectTransform.offsetMax = Vector2.zero;
        }

        private static RectTransform Bar(Transform parent, Vector2 min, Vector2 max, Color color)
        {
            RectTransform Make(Transform p, Color c)
            {
                var i = new GameObject("Bar", typeof(Image)).GetComponent<Image>();
                i.color = c;
                i.rectTransform.SetParent(p, false);
                i.rectTransform.offsetMin = i.rectTransform.offsetMax = Vector2.zero;
                return i.rectTransform;
            }
            var back = Make(parent, new Color(0, 0, 0, 0.6f));
            back.anchorMin = min; back.anchorMax = max;
            var fill = Make(back, color);
            fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one;
            return fill;
        }
    }
}
