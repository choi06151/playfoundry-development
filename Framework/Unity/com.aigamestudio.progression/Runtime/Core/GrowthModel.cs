using System;
using System.Collections.Generic;

namespace AIGameStudio.Progression
{
    // Data classes with the field names of Design Studio's "growth" simulation input, so its JSON loads without a mapping step.
    // Serialization is left to the caller (Newtonsoft with snake_case naming, see GrowthJson in the Unity assembly).

    public sealed class UnlockDef
    {
        public int? Stage; public double? Earned; public string Upgrade; public double? Seconds;
    }
    public sealed class EffectDef { public string Stat; public string Op = "add"; public double Value; }
    public sealed class UpgradeDef
    {
        public string Id, Name = "";
        public double CostBase, CostGrowth = 1.15;
        public int? MaxLevel;
        public List<EffectDef> Effects = new List<EffectDef>();
        public UnlockDef Unlock = new UnlockDef();
        public List<string> Tags = new List<string>();
    }
    public sealed class StagesDef
    {
        public double HpBase, HpGrowth = 1.2, RewardBase = 1, RewardGrowth = 1.15;
        public int Enemies = 10, BossEvery = 10;
        public double BossHpMult = 8, BossRewardMult = 10;
        public double? BossTimeLimitS = 30;
        public double KillOverheadS = 0.2;
        public int? MaxStage;
    }
    public sealed class OfflineDef { public double Rate = 0.5, CapHours = 8; }
    public sealed class PrestigeDef { public double Divisor, Exponent = 0.5, BonusPerPoint = 0.02; public string BonusStat = "power"; }
    public sealed class GrowthDef
    {
        public string Name = "growth";
        public Dictionary<string, double> Stats = new Dictionary<string, double>();
        public List<UpgradeDef> Upgrades = new List<UpgradeDef>();
        public StagesDef Stages;
        public OfflineDef Offline = new OfflineDef();
        public PrestigeDef Prestige;
        public Dictionary<string, UnlockDef> Unlocks = new Dictionary<string, UnlockDef>();
    }

    /// <summary>Same formulas as Design Studio's simulator (sim/progression.py). A parity test compares both on the same input; change them together.</summary>
    public static class GrowthMath
    {
        public static readonly IReadOnlyDictionary<string, double> BaseStats = new Dictionary<string, double>
        {
            ["attack"] = 0, ["attack_speed"] = 1, ["crit_chance"] = 0, ["crit_mult"] = 2, ["power"] = 1, ["click_damage"] = 0,
            ["income"] = 0, ["income_per_click"] = 0, ["income_mult"] = 1, ["enemy_reward_mult"] = 1,
        };

        public static BigNum UpgradeCost(UpgradeDef u, int level) => (BigNum)u.CostBase * BigNum.Pow(u.CostGrowth, level);

        /// <summary>Price of <paramref name="count"/> levels at once (geometric series).</summary>
        public static BigNum UpgradeCost(UpgradeDef u, int level, int count)
        {
            if (count <= 0) return BigNum.Zero;
            var first = UpgradeCost(u, level);
            if (Math.Abs(u.CostGrowth - 1) < 1e-12) return first * count;
            return first * ((BigNum.Pow(u.CostGrowth, count) - BigNum.One) / (u.CostGrowth - 1));
        }

        public static bool IsBoss(StagesDef s, int stage) => s.BossEvery > 0 && stage % s.BossEvery == 0;
        public static BigNum EnemyHp(StagesDef s, int stage) => (BigNum)s.HpBase * BigNum.Pow(s.HpGrowth, stage - 1) * (IsBoss(s, stage) ? s.BossHpMult : 1);
        public static BigNum EnemyReward(StagesDef s, int stage) => (BigNum)s.RewardBase * BigNum.Pow(s.RewardGrowth, stage - 1) * (IsBoss(s, stage) ? s.BossRewardMult : 1);

        /// <summary>floor((lifetime / divisor) ^ exponent)</summary>
        public static BigNum PrestigePoints(PrestigeDef p, BigNum lifetime) =>
            lifetime.Sign <= 0 ? BigNum.Zero : BigNum.Floor(BigNum.Pow(lifetime / p.Divisor, p.Exponent) + 1e-9);

        /// <summary>
        /// Income for time away. Negative time (clock moved back) pays nothing. The clock of the device can be moved forward by the player;
        /// only a server can prevent that, so the cap is the real limit of the damage.
        /// </summary>
        public static BigNum Offline(OfflineDef o, BigNum incomePerSecond, double secondsAway) =>
            secondsAway <= 0 ? BigNum.Zero : incomePerSecond * (o.Rate * Math.Min(secondsAway, o.CapHours * 3600));
    }

    /// <summary>Mutable progress. Plain data, so it can be saved as it is.</summary>
    public sealed class GrowthState
    {
        public string Money = "0", Earned = "0", PrestigePoints = "0";
        public Dictionary<string, int> Levels = new Dictionary<string, int>();
        public int Stage = 1, Kills;
        public double Seconds;
        public string LastSeenUtc;
    }

    /// <summary>Rules of an incremental game: stats, purchases, stages, idle income. No engine types and no time source of its own.</summary>
    public sealed class GrowthGame
    {
        private readonly Dictionary<string, UpgradeDef> _byId = new Dictionary<string, UpgradeDef>();
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>();
        private Dictionary<string, BigNum> _stats;

        public GrowthDef Def { get; }
        public BigNum Money { get; private set; }
        public BigNum Earned { get; private set; }
        public BigNum PrestigePoints { get; private set; }
        public int Stage { get; private set; } = 1;
        public int Kills { get; private set; }
        public double Seconds { get; private set; }

        public event Action MoneyChanged;
        /// <summary>Upgrade id and new level.</summary>
        public event Action<string, int> Purchased;
        public event Action<int> StageChanged;

        public GrowthGame(GrowthDef def)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            foreach (var u in def.Upgrades)
            {
                foreach (var e in u.Effects)
                {
                    if (!GrowthMath.BaseStats.ContainsKey(e.Stat)) throw new ArgumentException($"upgrade '{u.Id}': unknown stat '{e.Stat}'");
                    if (e.Op != "add" && e.Op != "mult") throw new ArgumentException($"upgrade '{u.Id}': unknown op '{e.Op}'");
                }
                if (!(u.CostBase > 0) || !(u.CostGrowth >= 1)) throw new ArgumentException($"upgrade '{u.Id}': cost_base must be > 0 and cost_growth >= 1");
                _byId.Add(u.Id, u);
                _levels[u.Id] = 0;
            }
        }

        public int Level(string id) => _levels[id];

        public BigNum Stat(string name)
        {
            if (_stats == null) _stats = Compute();
            return _stats[name];
        }

        private Dictionary<string, BigNum> Compute()
        {
            var s = new Dictionary<string, BigNum>();
            foreach (var b in GrowthMath.BaseStats) s[b.Key] = Def.Stats.TryGetValue(b.Key, out double v) ? v : b.Value;
            if (Def.Prestige != null) s[Def.Prestige.BonusStat] *= BigNum.One + PrestigePoints * Def.Prestige.BonusPerPoint;
            var mult = new Dictionary<string, BigNum>();
            foreach (var u in Def.Upgrades)
            {
                int n = _levels[u.Id];
                if (n == 0) continue;
                foreach (var e in u.Effects)
                {
                    if (e.Op == "add") s[e.Stat] += (BigNum)e.Value * n;
                    else mult[e.Stat] = (mult.TryGetValue(e.Stat, out var m) ? m : BigNum.One) * BigNum.Pow(e.Value, n);
                }
            }
            foreach (var m in mult) s[m.Key] *= m.Value;
            s["crit_chance"] = BigNum.Max(0, BigNum.Min(1, s["crit_chance"]));
            return s;
        }

        /// <summary>Expected damage per second. Real hits roll crits; their average equals this.</summary>
        public BigNum Dps(double clicksPerSecond = 0) =>
            Stat("power") * (Stat("attack") * Stat("attack_speed") * (BigNum.One + Stat("crit_chance") * (Stat("crit_mult") - 1)) + Stat("click_damage") * clicksPerSecond);

        public BigNum PassiveIncome => Stat("income") * Stat("income_mult");
        public BigNum ClickIncome => Stat("income_per_click") * Stat("income_mult");
        public BigNum KillReward => Def.Stages == null ? BigNum.Zero : GrowthMath.EnemyReward(Def.Stages, Stage) * Stat("enemy_reward_mult") * Stat("income_mult");

        /// <summary>Idle income per second including kills, the rate that offline time pays. Matches the simulator's rates().</summary>
        public BigNum IdleRate(double clicksPerSecond = 0)
        {
            var income = Stat("income") + Stat("income_per_click") * clicksPerSecond;
            var g = Def.Stages;
            var d = Dps(clicksPerSecond);
            if (g != null && d.Sign > 0)
            {
                int stage = Stage;
                bool wall = GrowthMath.IsBoss(g, stage) && g.BossTimeLimitS.HasValue && GrowthMath.EnemyHp(g, stage) / d > g.BossTimeLimitS.Value;
                if (wall || (g.MaxStage.HasValue && stage > g.MaxStage.Value)) stage = Math.Max(1, stage - 1);
                income += GrowthMath.EnemyReward(g, stage) * Stat("enemy_reward_mult") / (GrowthMath.EnemyHp(g, stage) / d + g.KillOverheadS);
            }
            return income * Stat("income_mult");
        }

        public bool IsOpen(UnlockDef u) => u == null ||
            ((!u.Stage.HasValue || Stage >= u.Stage) && (!u.Earned.HasValue || Earned >= u.Earned.Value) &&
             (string.IsNullOrEmpty(u.Upgrade) || Level(u.Upgrade) > 0) && (!u.Seconds.HasValue || Seconds >= u.Seconds));

        public BigNum Cost(string id, int count = 1) => GrowthMath.UpgradeCost(_byId[id], _levels[id], count);

        public bool CanBuy(string id, int count = 1)
        {
            var u = _byId[id];
            return count > 0 && (!u.MaxLevel.HasValue || _levels[id] + count <= u.MaxLevel) && IsOpen(u.Unlock) && Money >= Cost(id, count);
        }

        /// <summary>Largest number of levels the player can pay for now (0 when closed).</summary>
        public int MaxAffordable(string id)
        {
            if (!CanBuy(id)) return 0;
            int lo = 1, hi = 2;
            while (hi < 1 << 20 && CanBuy(id, hi)) { lo = hi; hi *= 2; }
            while (hi - lo > 1) { int mid = lo + (hi - lo) / 2; if (CanBuy(id, mid)) lo = mid; else hi = mid; }
            return lo;
        }

        public bool TryBuy(string id, int count = 1)
        {
            if (!CanBuy(id, count)) return false;
            Money = BigNum.Max(0, Money - Cost(id, count));
            _levels[id] += count;
            _stats = null;
            Purchased?.Invoke(id, _levels[id]);
            MoneyChanged?.Invoke();
            return true;
        }

        public void Gain(BigNum amount)
        {
            if (amount.Sign <= 0) return;
            Money += amount;
            Earned += amount;
            MoneyChanged?.Invoke();
        }

        public void Tick(double dt)
        {
            if (dt <= 0) return;
            Seconds += dt;
            Gain(PassiveIncome * dt);
        }

        public void Click() => Gain(ClickIncome);

        /// <summary>Pays the reward and moves to the next stage after enough kills.</summary>
        public void EnemyKilled()
        {
            Gain(KillReward);
            Kills++;
            int need = GrowthMath.IsBoss(Def.Stages, Stage) ? 1 : Def.Stages.Enemies;
            if (Kills < need || (Def.Stages.MaxStage.HasValue && Stage >= Def.Stages.MaxStage)) return;
            SetStage(Stage + 1);
        }

        /// <summary>The boss was not beaten in time: back to the stage before it.</summary>
        public void BossFailed() => SetStage(Math.Max(1, Stage - 1));

        private void SetStage(int stage) { Stage = stage; Kills = 0; StageChanged?.Invoke(stage); }

        public BigNum PrestigeGain => Def.Prestige == null ? BigNum.Zero : GrowthMath.PrestigePoints(Def.Prestige, Earned);

        public bool TryPrestige()
        {
            var gain = PrestigeGain;
            if (gain.Sign <= 0) return false;
            PrestigePoints += gain;
            Money = Earned = BigNum.Zero;
            foreach (var u in Def.Upgrades) _levels[u.Id] = 0;
            _stats = null;
            SetStage(1);
            MoneyChanged?.Invoke();
            return true;
        }

        public GrowthState Save(DateTime utcNow) => new GrowthState
        {
            Money = Money.ToString(), Earned = Earned.ToString(), PrestigePoints = PrestigePoints.ToString(), Levels = new Dictionary<string, int>(_levels),
            Stage = Stage, Kills = Kills, Seconds = Seconds, LastSeenUtc = utcNow.ToString("O"),
        };

        /// <summary>Restores progress and returns the offline reward, already paid. Unknown upgrades in the save are ignored; missing ones start at 0.</summary>
        public BigNum Load(GrowthState s, DateTime utcNow)
        {
            Money = BigNum.Max(0, BigNum.Parse(s.Money));
            Earned = BigNum.Max(0, BigNum.Parse(s.Earned));
            PrestigePoints = BigNum.Max(0, BigNum.Parse(s.PrestigePoints));
            foreach (var u in Def.Upgrades)
            {
                int n = s.Levels != null && s.Levels.TryGetValue(u.Id, out int v) ? Math.Max(0, v) : 0;
                _levels[u.Id] = u.MaxLevel.HasValue ? Math.Min(n, u.MaxLevel.Value) : n;
            }
            Stage = Math.Max(1, s.Stage);
            Kills = Math.Max(0, s.Kills);
            Seconds = Math.Max(0, s.Seconds);
            _stats = null;
            var reward = BigNum.Zero;
            double away = SecondsAway(s, utcNow);
            if (away > 0) reward = GrowthMath.Offline(Def.Offline, IdleRate(), away);
            Gain(reward);
            return reward;
        }

        /// <summary>Time since the save was written, 0 when it is unknown or the clock went back.</summary>
        public static double SecondsAway(GrowthState s, DateTime utcNow) =>
            DateTime.TryParse(s.LastSeenUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var last) ? Math.Max(0, (utcNow - last).TotalSeconds) : 0;
    }

    /// <summary>Experience to level: next = base * growth ^ (level - 1).</summary>
    public sealed class LevelTrack
    {
        private readonly double _base, _growth;
        public LevelTrack(double xpBase, double growth) { _base = xpBase; _growth = growth; }
        public int Level { get; private set; } = 1;
        public double Xp { get; private set; }
        public double Needed => _base * Math.Pow(_growth, Level - 1);
        public event Action<int> LeveledUp;
        public void Add(double xp)
        {
            Xp += Math.Max(0, xp);
            while (Xp >= Needed) { Xp -= Needed; Level++; LeveledUp?.Invoke(Level); }
        }
    }
}
