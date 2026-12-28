using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;
using AIGameStudio.Goals;

namespace AIGameStudio.Runs
{
    /// <summary>A pattern for generated quests, for example "Defeat {n} enemies".</summary>
    [Serializable]
    public sealed class QuestTemplate
    {
        public string Id, Text = "{n}", Metric;
        public double Min = 1, Max = 5, GrowthPerLevel = 1, Weight = 1;
        public string Reward = "coins";
        public double RewardPerUnit = 1;
    }

    /// <summary>Makes quests as ordinary goals, so counting, claiming and saving are those of the goals module. Use a new GoalTracker for each set: its counters start at zero.</summary>
    public static class QuestGenerator
    {
        /// <param name="level">1 = the first set. Targets grow by growth_per_level for each level after it.</param>
        public static List<GoalDef> Generate(IReadOnlyList<QuestTemplate> templates, int level, int count, Rng rng, string set)
        {
            var t = new WeightedTable<QuestTemplate>();
            foreach (var q in templates)
            {
                if (!(q.Min > 0) || q.Max < q.Min) throw new ArgumentException($"{q.Id}: needs 0 < min <= max");
                t.Add(q, q.Weight);
            }
            var result = new List<GoalDef>();
            foreach (var q in t.RollDistinct(rng, Math.Min(count, templates.Count)))
            {
                double n = Math.Max(1, Math.Round((q.Min + (q.Max - q.Min) * rng.NextDouble()) * Math.Pow(q.GrowthPerLevel, level - 1)));
                result.Add(new GoalDef
                {
                    Id = $"{set}/{q.Id}", Name = q.Text.Replace("{n}", n.ToString("0", System.Globalization.CultureInfo.InvariantCulture)), Metric = q.Metric, Target = n,
                    Rewards = { [q.Reward] = Math.Round(n * q.RewardPerUnit) },
                });
            }
            return result;
        }
    }
}
