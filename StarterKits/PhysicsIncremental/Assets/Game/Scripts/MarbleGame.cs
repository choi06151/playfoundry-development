using System;
using AIGameStudio.Feedback;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Progression;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    public sealed class SaveData { public GrowthState Growth; }

    /// <summary>Drops marbles and pays for what they touch. The numbers are those of the progression module; the physics only decides how often.</summary>
    public sealed class MarbleGame : MonoBehaviour
    {
        public const string Slot = "marbles";
        public static Func<SaveStore<SaveData>> SaveFactory = () => UnitySaves.Create<SaveData>(1);
        public static IClock Clock = new SystemClock();

        [SerializeField] private TextAsset growthData;
        [SerializeField] private GameObject marblePrefab;
        [SerializeField] private Transform spawn;
        [SerializeField] private ScreenFlash flash;
        [SerializeField, Min(1)] private int maxMarbles = 80;
        [SerializeField] private float spread = 3.5f;

        private GameObjectPool _pool;
        private SaveStore<SaveData> _saves;
        private AutoSave _auto;
        private Rng _rng;
        private float _due, _window;
        private BigNum _earnedBefore;
        private readonly System.Collections.Generic.HashSet<Marble> _live = new System.Collections.Generic.HashSet<Marble>();

        public GrowthGame Growth { get; private set; }
        public BigNum OfflineReward { get; private set; }
        /// <summary>Time since the last save when the game was opened, 0 for a new game.</summary>
        public double SecondsAway { get; private set; }
        /// <summary>Measured over the last seconds, because the physics decides how often something pays.</summary>
        public double IncomePerSecond { get; private set; }
        public int Live => _live.Count;
        public int Created => _pool.Created;
        public int MaxMarbles => maxMarbles;

        private void Awake()
        {
            Growth = new GrowthGame(GrowthJson.Read(growthData.text));
            _pool = new GameObjectPool(marblePrefab, transform, 16);
            _rng = new Rng((ulong)Environment.TickCount);
            _saves = SaveFactory();
            var loaded = _saves.Load(Slot);
            if (loaded.HasData) { SecondsAway = GrowthGame.SecondsAway(loaded.Data.Growth, Clock.UtcNow); OfflineReward = Growth.Load(loaded.Data.Growth, Clock.UtcNow); }
            _earnedBefore = Growth.Earned;
            _auto = new AutoSave(Save, 5);
            Growth.Purchased += (_, __) => _auto.MarkDirty();
        }

        /// <param name="x">Where to drop, -1 (left) to 1 (right).</param>
        public Marble Drop(float x = 0)
        {
            if (_live.Count >= maxMarbles) return null;
            var at = spawn.position + new Vector3(Mathf.Clamp(x, -1, 1) * spread, 0, 0);
            var m = _pool.Take(at, Quaternion.identity).GetComponent<Marble>();
            m.HitPeg += OnPeg;
            m.Finished += OnFinished;
            _live.Add(m);
            GameSignals.Cue("world.marble.drop", at);
            m.Launch(_rng.Chance(Growth.Stat("crit_chance").ToDouble()), _rng.Range(-0.4f, 0.4f));
            return m;
        }

        public Marble DropAt(float worldX) => Drop((worldX - spawn.position.x) / spread);

        private BigNum Value(Marble m) => Growth.ClickIncome * (m.Golden ? Growth.Stat("crit_mult") : BigNum.One);

        private void OnPeg(Marble m, Peg p) { Growth.Gain(Value(m)); GameSignals.Cue("world.peg.hit", p.transform.position); _auto.MarkDirty(); }

        private void OnFinished(Marble m, Bin bin)
        {
            if (!_live.Remove(m)) return;
            m.HitPeg -= OnPeg;
            m.Finished -= OnFinished;
            if (bin != null)
            {
                Growth.Gain(Value(m) * bin.Multiplier);
                GameSignals.Cue(m.Golden ? "reward.jackpot" : "reward.currency.gain", bin.transform.position);
                if (m.Golden) flash.Flash(new Color(1, 0.8f, 0.2f));
                _auto.MarkDirty();
            }
            _pool.Return(m.gameObject);
        }

        private void Update()
        {
            Growth.Tick(Time.deltaTime);
            _auto.Tick(Time.deltaTime);
            if ((_window += Time.deltaTime) >= 2) { IncomePerSecond = (Growth.Earned - _earnedBefore).ToDouble() / _window; _earnedBefore = Growth.Earned; _window = 0; }
            _due += Time.deltaTime * (float)Growth.Stat("attack_speed").ToDouble();
            while (_due >= 1) { _due -= 1; Drop(_rng.Range(-1f, 1f)); }
        }

        public void Save() => _saves.Save(Slot, new SaveData { Growth = Growth.Save(Clock.UtcNow) });

        private void OnApplicationPause(bool paused) { if (paused) Save(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Save(); }      // a browser tab gets no quit event
        private void OnDestroy() { Save(); _pool.Dispose(); }
    }
}
