using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.AI
{
    [Serializable] public sealed class EnemyEntry { public string Id; public double Threat = 1, Weight = 1; public int FromWave = 1; public int MaxPerWave = 999; }

    [Serializable]
    public sealed class WaveDef
    {
        /// <summary>threat budget of wave n = budget_base * budget_growth ^ (n - 1)</summary>
        public double BudgetBase = 5, BudgetGrowth = 1.2;
        public float SpawnInterval = 0.5f, RestSeconds = 3;
        public int MaxAlive = 50;
        /// <summary>0 = endless.</summary>
        public int Waves;
        public List<EnemyEntry> Enemies = new List<EnemyEntry>();
    }

    /// <summary>Builds waves from a threat budget and feeds them out. Same seed, same waves. The owner reports kills.</summary>
    public sealed class WaveDirector
    {
        private readonly WaveDef _def;
        private readonly Rng _rng;
        private readonly Queue<string> _queue = new Queue<string>();
        private float _wait;
        private bool _resting = true;

        public int Wave { get; private set; }
        public int Alive { get; private set; }
        public bool Finished { get; private set; }
        /// <summary>1 = as designed. Raise or lower the budget of the next waves, e.g. from <see cref="DifficultyDirector"/>.</summary>
        public double Difficulty = 1;

        public event Action<string> Spawn;
        public event Action<int> WaveStarted, WaveCleared;
        public event Action AllCleared;

        public WaveDirector(WaveDef def, Rng rng)
        {
            if (!def.Enemies.Exists(e => e.FromWave <= 1 && e.Weight > 0)) throw new ArgumentException("no enemy can appear in wave 1");
            foreach (var e in def.Enemies) if (!(e.Threat > 0)) throw new ArgumentException($"{e.Id}: threat must be positive");
            _def = def; _rng = rng;
        }

        public List<string> Compose(int wave, Rng rng)
        {
            double budget = _def.BudgetBase * Math.Pow(_def.BudgetGrowth, wave - 1) * Difficulty;
            var list = new List<string>();
            var used = new Dictionary<string, int>();
            while (list.Count < 5000)
            {
                var t = new WeightedTable<EnemyEntry>();
                foreach (var e in _def.Enemies)
                {
                    used.TryGetValue(e.Id, out int n);
                    if (e.FromWave <= wave && e.Threat <= budget + 1e-9 && n < e.MaxPerWave) t.Add(e, e.Weight);
                }
                if (t.Total <= 0) break;
                var pick = t.Roll(rng);
                list.Add(pick.Id);
                used[pick.Id] = used.TryGetValue(pick.Id, out int c) ? c + 1 : 1;
                budget -= pick.Threat;
            }
            if (list.Count == 0) list.Add(_def.Enemies.Find(e => e.FromWave <= wave && e.Weight > 0).Id);       // a wave is never empty
            return list;
        }

        public void Tick(float dt)
        {
            if (Finished) return;
            _wait -= dt;
            if (_resting)
            {
                if (_wait > 0) return;
                _resting = false;
                Wave++;
                foreach (var id in Compose(Wave, _rng.Fork("wave" + Wave))) _queue.Enqueue(id);
                _wait = 0;
                WaveStarted?.Invoke(Wave);
            }
            while (_queue.Count > 0 && _wait <= 0 && Alive < _def.MaxAlive)
            {
                _wait += _def.SpawnInterval;
                Alive++;
                Spawn?.Invoke(_queue.Dequeue());
            }
            if (_queue.Count > 0 && Alive >= _def.MaxAlive) _wait = Math.Max(_wait, 0);
            if (_queue.Count > 0 || Alive > 0) return;
            WaveCleared?.Invoke(Wave);
            if (_def.Waves > 0 && Wave >= _def.Waves) { Finished = true; AllCleared?.Invoke(); return; }
            _resting = true;
            _wait = _def.RestSeconds;
        }

        public void Died()
        {
            if (Alive <= 0) throw new InvalidOperationException("more deaths than spawns were reported");
            Alive--;
        }
    }

    /// <summary>Moves difficulty slowly toward the player: hurt often = easier, untouched = harder. Bounded, so it cannot run away.</summary>
    public sealed class DifficultyDirector
    {
        public double Value { get; private set; } = 1;
        public double Min = 0.7, Max = 1.5, Step = 0.08;
        /// <param name="healthLost">Fraction of maximum health lost in the last wave.</param>
        public double WaveEnded(double healthLost, double targetLoss = 0.3)
        {
            double d = Math.Max(-1, Math.Min(1, (targetLoss - healthLost) / targetLoss));
            return Value = Math.Max(Min, Math.Min(Max, Value + d * Step));
        }
    }
}
