using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;

namespace AIGameStudio.Runs
{
    /// <summary>A choice during a run: stat changes, and optionally the id of something the game grants (a skill, an item).</summary>
    [Serializable]
    public sealed class PerkDef
    {
        public string Id, Name = "", Text = "", Rarity = "common";
        public double Weight = 1;
        public int MaxStacks = 1;
        public string Grants = "";
        public List<string> Tags = new List<string>(), Requires = new List<string>(), Excludes = new List<string>();
        public List<StatModifier> Modifiers = new List<StatModifier>();
    }

    /// <summary>The perks owned in this run. Every stack counts, and excluding works in both directions.</summary>
    public sealed class PerkBuild
    {
        private readonly Dictionary<string, PerkDef> _defs = new Dictionary<string, PerkDef>();
        private readonly Dictionary<string, int> _stacks = new Dictionary<string, int>();
        private readonly StatSheet _stats;

        public event Action<PerkDef, int> Added;
        public IReadOnlyDictionary<string, int> Stacks => _stacks;
        public IEnumerable<PerkDef> All => _defs.Values;
        public PerkDef this[string id] => _defs.TryGetValue(id, out var d) ? d : throw new KeyNotFoundException($"unknown perk '{id}'");

        public PerkBuild(IEnumerable<PerkDef> defs, StatSheet stats)
        {
            _stats = stats;
            foreach (var d in defs)
            {
                if (string.IsNullOrEmpty(d.Id)) throw new ArgumentException("a perk has no id");
                if (_defs.ContainsKey(d.Id)) throw new ArgumentException($"perk '{d.Id}' exists twice");
                if (d.MaxStacks < 1) throw new ArgumentException($"{d.Id}: max_stacks must be at least 1");
                _defs.Add(d.Id, d);
            }
            foreach (var d in _defs.Values)
                foreach (var other in d.Requires.Concat(d.Excludes))
                    if (!_defs.ContainsKey(other)) throw new ArgumentException($"{d.Id}: refers to unknown perk '{other}'");
        }

        public int Count(string id) => _stacks.TryGetValue(id, out int n) ? n : 0;
        public int TagCount(string tag) => _stacks.Sum(s => _defs[s.Key].Tags.Contains(tag) ? s.Value : 0);
        public IEnumerable<string> Grants => _stacks.Keys.Select(k => _defs[k].Grants).Where(g => g.Length > 0);

        public bool CanTake(PerkDef d) =>
            Count(d.Id) < d.MaxStacks && d.Requires.All(r => Count(r) > 0) && d.Excludes.All(x => Count(x) == 0) && _stacks.Keys.All(o => !_defs[o].Excludes.Contains(d.Id));

        public void Take(string id)
        {
            var d = this[id];
            if (!CanTake(d)) throw new InvalidOperationException($"perk '{id}' cannot be taken now");
            Set(d, Count(id) + 1);
            Added?.Invoke(d, Count(id));
        }

        /// <summary>For loading: perks that no longer exist are dropped and returned, stacks are cut to the current maximum.</summary>
        public List<string> Load(IReadOnlyDictionary<string, int> stacks)
        {
            foreach (var k in _stacks.Keys) _stats.Remove("perk:" + k);
            _stacks.Clear();
            var gone = new List<string>();
            foreach (var s in stacks)
                if (_defs.TryGetValue(s.Key, out var d) && s.Value > 0) Set(d, Math.Min(s.Value, d.MaxStacks)); else gone.Add(s.Key);
            return gone;
        }

        private void Set(PerkDef d, int n)
        {
            _stacks[d.Id] = n;
            _stats.Set("perk:" + d.Id, Enumerable.Repeat(d.Modifiers, n).SelectMany(m => m));
        }
    }

    [Serializable]
    public sealed class DraftDef
    {
        public int Choices = 3, Rerolls = 1, Banishes = 1;
        /// <summary>Weight bonus per owned perk with the same tag, so that a build can form. 0 = pure chance.</summary>
        public double TagAffinity = 0.25;
        /// <summary>After this many offers without one, an offer contains a perk of <see cref="PityRarity"/>. 0 = off.</summary>
        public int PityAfter = 4;
        public string PityRarity = "rare";
    }

    /// <summary>Offers different perks that can really be taken. The result depends only on its inputs.</summary>
    public static class PerkDraft
    {
        public static List<PerkDef> Offer(DraftDef def, PerkBuild build, ISet<string> banished, bool pity, Rng rng)
        {
            var open = build.All.Where(p => p.Weight > 0 && !banished.Contains(p.Id) && build.CanTake(p)).ToList();
            var result = new List<PerkDef>();
            if (pity) Roll(open.Where(p => p.Rarity == def.PityRarity));
            while (result.Count < def.Choices && Roll(open)) { }
            rng.Shuffle(result);                                            // otherwise a pity perk would always be the first card
            return result;

            bool Roll(IEnumerable<PerkDef> from)
            {
                var t = new WeightedTable<PerkDef>();
                foreach (var p in from) if (!result.Contains(p)) t.Add(p, p.Weight * (1 + def.TagAffinity * p.Tags.Sum(build.TagCount)));
                if (t.Total <= 0) return false;
                result.Add(t.Roll(rng));
                return true;
            }
        }
    }
}
