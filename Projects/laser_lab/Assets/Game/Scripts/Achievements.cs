using System;
using System.Collections.Generic;
using System.Linq;

namespace Game
{
    public enum AchievementMetric { Kills, Stage, Upgrades }

    public enum AchievementStatus { InProgress, Claimable, Claimed }

    /// <summary>One entry of the "achievements" list in the parts data.</summary>
    public sealed class AchievementDef
    {
        public string Id, Name = "";
        public AchievementMetric Metric;
        public int Target;
        public double Reward;
    }

    /// <summary>The saved part. It survives prestige. Saves from before achievements start with these defaults.</summary>
    public sealed class AchievementState
    {
        public long Kills, Upgrades;
        public int BestStage;
        public List<string> Completed = new List<string>();
        public List<string> Claimed = new List<string>();
    }

    /// <summary>Counters, completion and claims. Only the session changes it.</summary>
    public sealed class Achievements
    {
        private readonly List<AchievementDef> _defs;

        internal AchievementState State { get; private set; } = new AchievementState();
        public IReadOnlyList<AchievementDef> All => _defs;

        public Achievements(IEnumerable<AchievementDef> defs)
        {
            _defs = defs?.ToList() ?? new List<AchievementDef>();
            if (_defs.Any(d => string.IsNullOrEmpty(d.Id) || d.Target <= 0 || d.Reward < 0) || _defs.Select(d => d.Id).Distinct().Count() != _defs.Count)
                throw new ArgumentException("every entry in 'achievements' needs a unique id, a target above 0 and a reward of 0 or more");
        }

        public AchievementStatus Status(string id) =>
            State.Claimed.Contains(id) ? AchievementStatus.Claimed :
            State.Completed.Contains(id) ? AchievementStatus.Claimable : AchievementStatus.InProgress;

        /// <summary>Counted value toward the target, never above it. A completed achievement stays at its target.</summary>
        public long Progress(AchievementDef def) => State.Completed.Contains(def.Id) ? def.Target : Math.Min(def.Target, Value(def.Metric));

        internal void Load(AchievementState saved) => State = saved ?? new AchievementState();

        internal void AddKill()
        {
            State.Kills++;
            Check();
        }

        internal void AddUpgrades(int count)
        {
            if (count <= 0) return;
            State.Upgrades += count;
            Check();
        }

        internal void ReachStage(int stage)
        {
            State.BestStage = Math.Max(State.BestStage, stage);
            Check();
        }

        /// <summary>True only the first time for a completed achievement.</summary>
        internal bool TryClaim(string id, out double reward)
        {
            reward = 0;
            var def = _defs.FirstOrDefault(d => d.Id == id);
            if (def == null || Status(id) != AchievementStatus.Claimable) return false;
            State.Claimed.Add(id);
            reward = def.Reward;
            return true;
        }

        private long Value(AchievementMetric metric) =>
            metric == AchievementMetric.Kills ? State.Kills :
            metric == AchievementMetric.Stage ? State.BestStage : State.Upgrades;

        private void Check()
        {
            foreach (var d in _defs)
                if (Value(d.Metric) >= d.Target && !State.Completed.Contains(d.Id)) State.Completed.Add(d.Id);
        }
    }
}
