using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Feedback;
using AIGameStudio.Foundation;
using AIGameStudio.Gameplay;
using AIGameStudio.Goals;
using AIGameStudio.Inventory;
using AIGameStudio.Persistence;
using AIGameStudio.Runs;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Connects the run (rules, no graphics) with the arena: spawns what a room contains, reports when it is cleared, applies perks and relics.</summary>
    public sealed class RogueGame : MonoBehaviour
    {
        public const string Slot = "run";
        public static Func<SaveStore<SaveData>> SaveFactory = () => UnitySaves.Create<SaveData>(1);
        public static Func<ulong> NewSeed = () => (ulong)DateTime.UtcNow.Ticks;

        [SerializeField] private TextAsset runData;
        [SerializeField] private Damageable player;
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private TimeControl time;
        [SerializeField] private CameraRig rig;
        [SerializeField] private ScreenFlash flash;
        [SerializeField] private GameObject enemyPrefab, bulletPrefab;
        [SerializeField] private float arena = 8;

        private readonly List<Enemy> _enemies = new List<Enemy>();
        private readonly List<GameObject> _bullets = new List<GameObject>();
        private SaveStore<SaveData> _saves;
        private SaveData _save;
        private GameObjectPool _bulletPool;
        private Rigidbody2D _body;
        private float _shot;
        private bool _loading;
        private RunPhase _before;

        public RunData Data { get; private set; }
        public RunDirector Run { get; private set; }
        public StatSheet Stats { get; private set; }
        public SkillRunner Skills { get; private set; }
        public Bag Relics { get; private set; }
        public GoalTracker Goals { get; private set; }
        public IReadOnlyList<Enemy> Enemies => _enemies;
        public Damageable Player => player;
        public bool HasSkill => Run.Build.Grants.Contains("nova");

        private void Start()
        {
            Data = RunData.Read(runData.text);
            _body = player.GetComponent<Rigidbody2D>();
            _bulletPool = new GameObjectPool(bulletPrefab, transform, 16);
            _saves = SaveFactory();
            var loaded = _saves.Load(Slot);
            _save = loaded.HasData ? loaded.Data : new SaveData();
            Goals = new GoalTracker(new[]
            {
                new GoalDef { Id = "first_blood", Name = "Defeat 10 enemies", Metric = "kills", Target = 10 },
                new GoalDef { Id = "champion", Name = "Beat the boss", Metric = "wins", Target = 1 },
            });
            Goals.Load(_save.Goals);
            input.Pressed += OnPressed;
            player.Health.HitTaken += OnHurt;
            player.Health.Died += OnDied;
            Open(_save.Run);
        }

        /// <summary>Starts a run, or continues the saved one.</summary>
        private void Open(RunState saved)
        {
            _loading = true;
            ClearArena();
            var p = Data.Player;
            Stats = new StatSheet().Base("damage", p.Damage).Base("rate", p.Rate).Base("speed", p.Speed).Base("health", p.Health).Base("shots", p.Shots).Base("pierce", p.Pierce);
            if (saved == null) { _save.Relics.Clear(); _save.Health = 0; }
            Run = saved != null ? new RunDirector(Data.Run, Stats, saved) : new RunDirector(Data.Run, Stats, NewSeed());
            Relics = new Bag(new ItemCatalog(Data.Relics), 16);
            foreach (var id in _save.Relics) if (Data.Relics.Any(r => r.Id == id)) ApplyRelic(id);
            Skills = new SkillRunner(Data.Skills);
            Skills.Activated += Nova;
            Run.Changed += OnPhase;
            player.Health.SetMax(Stats["health"], false);
            player.Health.Revive(saved != null && _save.Health > 0 ? Math.Min(1, _save.Health / Stats["health"]) : 1);
            player.transform.position = Vector3.zero;
            _body.position = Vector2.zero;
            _loading = false;
            if (Run.Phase == RunPhase.InRoom) Begin(); else Save();
        }

        public void Choose(int index)
        {
            if (Run.Phase == RunPhase.ChooseRoom) Run.Enter(index);
            else if (Run.Phase == RunPhase.ChoosePerk) { Run.Take(index); GameSignals.Cue("reward.unlock"); }
        }

        /// <summary>The skill a perk brought. False when there is none, or not yet again.</summary>
        public bool UseSkill() => Run.Phase == RunPhase.InRoom && HasSkill && Skills.TryUse("nova");

        public void Restart() { Open(null); GameSignals.Cue("reward.retry"); }
        public void Reroll() { if (Run.Phase == RunPhase.ChoosePerk && Run.Reroll()) Save(); }

        private void OnPhase(RunPhase phase)
        {
            if (_loading) return;
            player.Health.SetMax(Stats["health"]);
            if (phase == RunPhase.Won) { Goals.Add("wins"); GameSignals.Cue("reward.victory"); }
            else if (phase == RunPhase.Lost) GameSignals.Cue("reward.defeat");
            else if (phase != RunPhase.InRoom && _before == RunPhase.InRoom) GameSignals.Cue("reward.stage.clear");
            _before = phase;
            Save();
            if (phase == RunPhase.InRoom) Begin();
        }

        private void Begin()
        {
            Save();
            if (Run.Room == "treasure") { Treasure(); Run.Cleared(); return; }
            var rng = Run.Stream("enemies");
            double scale = Math.Pow(Data.FloorHealthGrowth, Run.Floor - 1);
            foreach (var group in Data.Rooms[Run.Room])
                for (int i = 0; i < group.Value; i++)
                {
                    // At the edge of the arena, so nothing appears on top of the player.
                    float a = rng.Range(0f, Mathf.PI * 2);
                    var at = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (arena - 1.5f);
                    var e = Instantiate(enemyPrefab, at, Quaternion.identity, transform).GetComponent<Enemy>();
                    e.Setup(group.Key, Data.Enemies[group.Key], scale, player);
                    e.Died += OnEnemyDied;
                    _enemies.Add(e);
                }
        }

        private void Treasure()
        {
            var open = Data.Relics.Where(r => !_save.Relics.Contains(r.Id)).ToList();
            if (open.Count == 0) { player.Health.Heal(player.Health.Max * 0.5); return; }
            var relic = Run.Stream("relic").Pick(open);
            _save.Relics.Add(relic.Id);
            ApplyRelic(relic.Id);
            player.Health.SetMax(Stats["health"]);
            flash.Flash(new Color(1, 0.85f, 0.3f));
            GameSignals.Cue("reward.unlock");
        }

        private void ApplyRelic(string id)
        {
            Relics.Add(id);
            Stats.Set("relic:" + id, Data.Relics.First(r => r.Id == id).Modifiers);
        }

        private void OnEnemyDied(Enemy e)
        {
            _enemies.Remove(e);
            Goals.Add("kills");
            if (_enemies.Count == 0 && Run.Phase == RunPhase.InRoom && !player.Health.Dead) { ReturnBullets(); Run.Cleared(); }
        }

        private void OnHurt(Hit hit, HitResult result) { if (!result.Landed) return; flash.Flash(new Color(1, 0.2f, 0.2f)); rig.Shake(0.35f); GameSignals.Cue("combat.player.hurt", player.transform.position); }

        private void OnDied()
        {
            ClearArena();
            GameSignals.Cue("combat.player.death", player.transform.position);
            if (Run.Phase == RunPhase.InRoom) Run.Failed();
        }

        private void OnPressed(string action)
        {
            if (GameSignals.ScreenCoversGame) return;
            if (action == PlayerInputSource.Skill) UseSkill();
            if (GameSignals.HasScreens) return;                              // screens bring pause and restart as commands; the same key must not do both
            if (action == PlayerInputSource.Pause) time.Paused = !time.Paused;
            else if (action == PlayerInputSource.Jump && (Run.Phase == RunPhase.Won || Run.Phase == RunPhase.Lost)) Restart();
        }

        private void Nova(SkillDef s)
        {
            flash.Flash(new Color(0.5f, 0.8f, 1));
            rig.Shake(0.6f);
            GameSignals.Cue("combat.magic.nova", player.transform.position);
            foreach (var e in _enemies.ToList())
                if (((Vector2)(e.transform.position - player.transform.position)).magnitude <= s.Radius)
                    e.Damageable.Take(new Hit { Damage = Stats["damage"] * s.DamageMultiplier }, player.Team);
        }

        private void FixedUpdate()
        {
            if (Run == null) return;
            bool fighting = Run.Phase == RunPhase.InRoom && !player.Health.Dead;
            _body.linearVelocity = fighting ? input.Move * (float)Stats["speed"] : Vector2.zero;
            if (!fighting) return;
            _shot -= Time.fixedDeltaTime;
            if (_shot > 0 || _enemies.Count == 0) return;
            _shot = 1f / (float)Stats["rate"];
            var from = player.transform.position;
            var target = _enemies.OrderBy(e => (e.transform.position - from).sqrMagnitude).First();
            var aim = ((Vector2)(target.transform.position - from)).normalized;
            GameSignals.Cue("combat.blaster.fire", from);
            int n = (int)Math.Round(Stats["shots"]);
            for (int i = 0; i < n; i++)
            {
                var dir = Quaternion.Euler(0, 0, (i - (n - 1) * 0.5f) * 12) * aim;
                var b = _bulletPool.Take(from, Quaternion.identity);
                _bullets.Add(b);
                b.GetComponent<Projectile>().Launch(dir * 14, new Hit { Damage = Stats["damage"] }, player.Team, 1.2f, Return, (int)Math.Round(Stats["pierce"]));
            }
        }

        private void Update()
        {
            if (Skills != null) Skills.Tick(Time.deltaTime);
        }

        private void Return(Projectile p) { if (_bullets.Remove(p.gameObject)) _bulletPool.Return(p.gameObject); }
        private void ReturnBullets() { foreach (var b in _bullets.ToList()) Return(b.GetComponent<Projectile>()); }

        private void ClearArena()
        {
            foreach (var e in _enemies) if (e != null) { e.gameObject.SetActive(false); Destroy(e.gameObject); }
            _enemies.Clear();
            ReturnBullets();
        }

        /// <summary>A finished run is not kept; achievements are.</summary>
        public void Save()
        {
            if (Run == null) return;
            bool over = Run.Phase == RunPhase.Won || Run.Phase == RunPhase.Lost;
            _save.Run = over ? null : Run.Save();
            _save.Health = over ? 0 : player.Health.Current;
            _save.Goals = Goals.Save();
            _saves.Save(Slot, _save);
        }

        private void OnApplicationPause(bool paused) { if (paused) Save(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Save(); }

        private void OnDestroy()
        {
            Save();
            if (input != null) input.Pressed -= OnPressed;
            if (player != null) { player.Health.HitTaken -= OnHurt; player.Health.Died -= OnDied; }
            _bulletPool?.Dispose();
        }
    }
}
