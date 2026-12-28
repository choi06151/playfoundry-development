using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    public enum ModOp
    {
        /// <summary>Added to the base value.</summary>
        Add,
        /// <summary>Percentages that sum up first: two +10% give +20%.</summary>
        Percent,
        /// <summary>Factors that multiply: two x1.1 give x1.21.</summary>
        Multiply,
    }

    [Serializable]
    public struct StatModifier
    {
        public string Stat;
        public ModOp Op;
        public double Value;
        public StatModifier(string stat, ModOp op, double value) { Stat = stat; Op = op; Value = value; }
    }

    /// <summary>value = (base + sum of Add) * (1 + sum of Percent) * product of Multiply. Modifiers are grouped by source, so taking off a sword removes exactly its bonuses.</summary>
    public sealed class StatSheet
    {
        private readonly Dictionary<string, double> _base = new Dictionary<string, double>();
        private readonly Dictionary<object, List<StatModifier>> _bySource = new Dictionary<object, List<StatModifier>>();
        private readonly Dictionary<string, double> _cache = new Dictionary<string, double>();

        public event Action Changed;

        public StatSheet Base(string stat, double value) { _base[stat] = value; Invalidate(); return this; }

        public double this[string stat]
        {
            get
            {
                if (_cache.TryGetValue(stat, out double v)) return v;
                _base.TryGetValue(stat, out double add);
                double pct = 0, mul = 1;
                foreach (var list in _bySource.Values)
                    foreach (var m in list)
                    {
                        if (m.Stat != stat) continue;
                        if (m.Op == ModOp.Add) add += m.Value; else if (m.Op == ModOp.Percent) pct += m.Value; else mul *= m.Value;
                    }
                return _cache[stat] = add * (1 + pct) * mul;
            }
        }

        /// <summary>Replaces everything this source gave before.</summary>
        public void Set(object source, IEnumerable<StatModifier> modifiers)
        {
            _bySource[source] = new List<StatModifier>(modifiers);
            Invalidate();
        }

        public bool Remove(object source)
        {
            if (!_bySource.Remove(source)) return false;
            Invalidate();
            return true;
        }

        private void Invalidate() { _cache.Clear(); Changed?.Invoke(); }
    }
}
