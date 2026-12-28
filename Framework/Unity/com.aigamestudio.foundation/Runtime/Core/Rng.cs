using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    /// <summary>
    /// Deterministic random numbers (PCG32). Equal seed and stream give equal results on every platform, unlike UnityEngine.Random,
    /// whose state is global. The state can be saved, so a loaded run continues with the same rolls.
    /// </summary>
    public sealed class Rng
    {
        private ulong _state;
        private readonly ulong _inc;

        public Rng(ulong seed, ulong stream = 1)
        {
            _inc = (stream << 1) | 1UL;
            _state = 0;
            NextUInt();
            _state += seed;
            NextUInt();
        }

        private Rng(ulong state, ulong inc, bool _) { _state = state; _inc = inc; }

        public (ulong state, ulong inc) Save() => (_state, _inc);
        public static Rng Restore((ulong state, ulong inc) s) => new Rng(s.state, s.inc, true);

        /// <summary>An independent generator, so that for example loot rolls do not shift when a new enemy type rolls once more.</summary>
        public Rng Fork(string name)
        {
            ulong h = 14695981039346656037UL;
            foreach (char c in name) h = (h ^ c) * 1099511628211UL;
            return new Rng(_state ^ h, h);
        }

        public uint NextUInt()
        {
            ulong old = _state;
            _state = unchecked(old * 6364136223846793005UL + _inc);
            uint x = (uint)(((old >> 18) ^ old) >> 27);
            int r = (int)(old >> 59);
            return (x >> r) | (x << (-r & 31));
        }

        /// <summary>0 (inclusive) to 1 (exclusive).</summary>
        public double NextDouble() => NextUInt() * (1.0 / 4294967296.0);
        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);
        public float Range(float min, float max) => min + (max - min) * NextFloat();
        public bool Chance(double p) => NextDouble() < p;

        /// <summary>min (inclusive) to max (exclusive), without modulo bias.</summary>
        public int Range(int min, int max)
        {
            if (max <= min) throw new ArgumentOutOfRangeException(nameof(max), "max must be greater than min");
            uint span = (uint)(max - min), limit = uint.MaxValue - uint.MaxValue % span, v;
            do v = NextUInt(); while (v >= limit);
            return (int)(min + v % span);
        }

        public T Pick<T>(IReadOnlyList<T> items) => items[Range(0, items.Count)];

        public void Shuffle<T>(IList<T> items)
        {
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = Range(0, i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }
    }

    /// <summary>Weighted choice. Entries with weight 0 are never chosen.</summary>
    public sealed class WeightedTable<T>
    {
        private readonly List<(T item, double weight)> _items = new List<(T, double)>();
        public double Total { get; private set; }
        public int Count => _items.Count;

        public WeightedTable<T> Add(T item, double weight)
        {
            if (!(weight >= 0) || double.IsInfinity(weight)) throw new ArgumentOutOfRangeException(nameof(weight));
            _items.Add((item, weight));
            Total += weight;
            return this;
        }

        public double Probability(T item)
        {
            double w = 0;
            foreach (var e in _items) if (EqualityComparer<T>.Default.Equals(e.item, item)) w += e.weight;
            return Total > 0 ? w / Total : 0;
        }

        public T Roll(Rng rng)
        {
            if (Total <= 0) throw new InvalidOperationException("the table has no entry with a positive weight");
            double r = rng.NextDouble() * Total;
            T last = default;
            foreach (var e in _items)
            {
                if (e.weight <= 0) continue;
                last = e.item;
                if ((r -= e.weight) < 0) return e.item;
            }
            return last;
        }

        /// <summary>Up to <paramref name="count"/> different entries, for "choose one of three" screens.</summary>
        public List<T> RollDistinct(Rng rng, int count)
        {
            var rest = new List<(T item, double weight)>(_items);
            var result = new List<T>();
            while (result.Count < count)
            {
                double total = 0;
                foreach (var e in rest) total += e.weight;
                if (total <= 0) break;
                double r = rng.NextDouble() * total;
                int pick = -1;
                for (int i = 0; i < rest.Count; i++)
                {
                    if (rest[i].weight <= 0) continue;
                    pick = i;
                    if ((r -= rest[i].weight) < 0) break;
                }
                result.Add(rest[pick].item);
                rest.RemoveAt(pick);
            }
            return result;
        }
    }
}
