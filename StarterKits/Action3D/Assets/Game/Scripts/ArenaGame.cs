using System.Collections.Generic;
using AIGameStudio.AI;
using AIGameStudio.Combat;
using AIGameStudio.Foundation;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using AIGameStudio.Tools;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace Game
{
    public sealed class ArenaData
    {
        public WaveDef Waves = new WaveDef();
        public Dictionary<string, EnemyStats> Enemies = new Dictionary<string, EnemyStats>();
        public SkillDef Skill = new SkillDef();
    }

    public enum ArenaState { Fighting, Won, Lost }

    /// <summary>Runs the waves and the win, lose and restart rules. Spawn points come from an integrated World Studio level when there is one.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class ArenaGame : MonoBehaviour
    {
        [SerializeField] private TextAsset data;
        [SerializeField] private PlayerActor player;
        [SerializeField] private GameObject enemyPrefab;
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private TimeControl time;
        [SerializeField] private float spawnRadius = 10;
        [SerializeField] private int seed = 11;

        private readonly AttackTurns _turns = new AttackTurns();
        private readonly DifficultyDirector _difficulty = new DifficultyDirector();
        private readonly List<Vector3> _spawns = new List<Vector3>();
        private GameObjectPool _pool;
        private ArenaData _data;
        private Rng _rng;
        private Vector3 _start;
        private double _healthAtWave;
        private float _sinceEnd;
        private Text _text;

        /// <summary>A new fight began after the last one was over.</summary>
        public event System.Action Restarted;
        public ArenaState State { get; private set; }
        /// <summary>Real seconds since the fight was won or lost.</summary>
        public float SinceEnd => _sinceEnd;
        public int WaveCount => _data.Waves.Waves;
        public SkillDef Skill => _data.Skill;
        public WaveDirector Waves { get; private set; }
        public PlayerActor Player => player;
        public GameObjectPool Pool => _pool;
        public AttackTurns Turns => _turns;
        public int SpawnPoints => _spawns.Count;

        private void Awake()
        {
            _data = JsonConvert.DeserializeObject<ArenaData>(data.text);
            foreach (var e in _data.Waves.Enemies) if (!_data.Enemies.ContainsKey(e.Id)) throw new System.InvalidOperationException($"arena.json: enemy '{e.Id}' has no stats");
            player.Setup(_data.Skill);
            _pool = new GameObjectPool(enemyPrefab, null, 8);
        }

        private void Start()
        {
            var level = FindFirstObjectByType<LevelRoot>();
            if (level != null) foreach (var m in level.Markers("enemy")) _spawns.Add(m.transform.position);
            _start = player.transform.position;
            player.Damageable.Health.Died += OnLost;
            input.Pressed += OnPressed;
            if (!GameSignals.HasScreens) BuildText();
            Begin();
        }

        private void BuildText()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _text = new GameObject("Text", typeof(Text)).GetComponent<Text>();
            _text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _text.fontSize = 28; _text.alignment = TextAnchor.UpperCenter; _text.color = Color.white;
            _text.rectTransform.SetParent(canvas.transform, false);
            _text.rectTransform.anchorMin = Vector2.zero; _text.rectTransform.anchorMax = Vector2.one; _text.rectTransform.sizeDelta = new Vector2(0, -40);
        }

        private void OnDestroy()
        {
            player.Damageable.Health.Died -= OnLost;
            input.Pressed -= OnPressed;
            _pool.Dispose();
            EnemyActor.Alive.Clear();
        }

        private void Begin()
        {
            State = ArenaState.Fighting;
            _rng = new Rng((ulong)seed);
            Waves = new WaveDirector(_data.Waves, _rng.Fork("waves"));
            Waves.Spawn += Spawn;
            Waves.WaveStarted += _ => _healthAtWave = player.Damageable.Health.Fraction;
            Waves.WaveCleared += _ =>
            {
                Waves.Difficulty = _difficulty.WaveEnded(System.Math.Max(0, _healthAtWave - player.Damageable.Health.Fraction));
                player.Damageable.Health.Heal(player.Damageable.Health.Max * 0.25);
                GameSignals.Cue("reward.stage.clear");
                GameSignals.Cue("combat.heal", player.transform.position);
            };
            Waves.AllCleared += () => { State = ArenaState.Won; _sinceEnd = 0; GameSignals.Cue("reward.victory"); };
        }

        private void Spawn(string id)
        {
            Vector3 p;
            if (_spawns.Count > 0) p = _rng.Pick(_spawns);
            else { float a = _rng.Range(0, Mathf.PI * 2); p = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * spawnRadius; }
            if (UnityEngine.AI.NavMesh.SamplePosition(p, out var hit, 3, UnityEngine.AI.NavMesh.AllAreas)) p = hit.position;      // an agent created off the NavMesh cannot move
            _pool.Take(p, Quaternion.LookRotation(player.transform.position - p + Vector3.forward * 0.001f)).GetComponent<EnemyActor>().Setup(_data.Enemies[id], player, _turns, EnemyDied);
        }

        private void EnemyDied(EnemyActor e) { _pool.Return(e.gameObject); Waves.Died(); }
        private void OnLost() { State = ArenaState.Lost; _sinceEnd = 0; time.Slow(0.3f, 0.6f); GameSignals.Cue("combat.player.death", player.transform.position); GameSignals.Cue("reward.defeat"); }

        private void OnPressed(string action)
        {
            if (GameSignals.HasScreens) return;                              // screens bring pause and restart as commands; the same key must not do both
            if (action == PlayerInputSource.Pause) time.Paused = !time.Paused;
            else if (State != ArenaState.Fighting && _sinceEnd > 0.8f && action == PlayerInputSource.Jump) Restart();
        }

        public void Restart()
        {
            foreach (var e in EnemyActor.Alive.ToArray()) _pool.Return(e.gameObject);
            player.Respawn(_start);
            Begin();
            GameSignals.Cue("reward.retry");
            Restarted?.Invoke();
        }

        private void Update()
        {
            _sinceEnd += Time.unscaledDeltaTime;
            if (State == ArenaState.Fighting) Waves.Tick(Time.deltaTime);
            if (_text == null) return;
            var h = player.Damageable.Health;
            _text.text = time.Paused ? "Paused" : State == ArenaState.Won ? "ARENA CLEARED - Jump to play again" : State == ArenaState.Lost ? "DEFEATED - Jump to retry"
                : $"HP {h.Current:0}/{h.Max:0}   Wave {Waves.Wave}   Enemies {Waves.Alive}   Nova {(player.Skills.CooldownLeft(_data.Skill.SkillId) > 0 ? player.Skills.CooldownLeft(_data.Skill.SkillId).ToString("0.0") : "ready")}";
        }
    }
}
