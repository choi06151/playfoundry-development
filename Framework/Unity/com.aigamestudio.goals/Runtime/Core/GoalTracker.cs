using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGameStudio.Goals
{
    /// <summary>One achievement, quest or milestone. Metrics are names that the game chooses, so new goals need data only.</summary>
    public sealed class GoalDef
    {
        public string Id, Name = "";
        public string Metric;
        public double Target = 1;
        /// <summary>Goals that must be complete before this one opens. Progress made earlier still counts.</summary>
        public List<string> Requires = new List<string>();
        /// <summary>Currency or item id to amount. The game pays it; the tracker only says when.</summary>
        public Dictionary<string, double> Rewards = new Dictionary<string, double>();
    }

    /// <summary>Order of a goal's life. It never moves backwards.</summary>
    public enum GoalStatus { Locked, InProgress, Claimable, Claimed }

    /// <summary>The saved part. Unknown ids from an older version of the game are kept and ignored.</summary>
    public sealed class GoalState
    {
        public Dictionary<string, double> Values = new Dictionary<string, double>();
        public List<string> Completed = new List<string>();
        public List<string> Claimed = new List<string>();
    }

    /// <summary>Counts metrics, completes goals once and hands out each reward once.</summary>
    public sealed class GoalTracker
    {
        private readonly List<GoalDef> _defs;
        private readonly Dictionary<string, GoalDef> _byId = new Dictionary<string, GoalDef>();
        private readonly Dictionary<string, double> _values = new Dictionary<string, double>();
        private readonly HashSet<string> _completed = new HashSet<string>(), _claimed = new HashSet<string>();

        public IReadOnlyList<GoalDef> All => _defs;
        /// <summary>Fires once per goal, after its state changed.</summary>
        public event Action<GoalDef> Completed;

        public GoalTracker(IEnumerable<GoalDef> defs)
        {
            _defs = defs?.ToList() ?? throw new ArgumentNullException(nameof(defs));
            foreach (var d in _defs)
            {
                if (string.IsNullOrEmpty(d.Id) || string.IsNullOrEmpty(d.Metric)) throw new ArgumentException("every goal needs an id and a metric");
                if (!(d.Target > 0) || double.IsInfinity(d.Target)) throw new ArgumentException($"goal '{d.Id}': the target must be above 0");
                if (d.Rewards.Any(r => !(r.Value >= 0) || double.IsInfinity(r.Value))) throw new ArgumentException($"goal '{d.Id}': a reward cannot be negative");
                if (_byId.ContainsKey(d.Id)) throw new ArgumentException($"goal '{d.Id}' exists twice");
                _byId.Add(d.Id, d);
            }
            foreach (var d in _defs)
                foreach (string r in d.Requires)
                    if (!_byId.ContainsKey(r)) throw new ArgumentException($"goal '{d.Id}' requires the unknown goal '{r}'");
            foreach (var d in _defs) NoCycle(d, new List<string>());
        }

        /// <summary>Adds to a counter such as kills or purchases.</summary>
        public void Add(string metric, double amount = 1)
        {
            if (!(amount > 0) || double.IsInfinity(amount)) return;
            _values[metric] = Value(metric) + amount;
            Check();
        }

        /// <summary>Raises a best value such as the highest stage. Lower values change nothing.</summary>
        public void Reach(string metric, double value)
        {
            if (!(value > Value(metric)) || double.IsInfinity(value)) return;
            _values[metric] = value;
            Check();
        }

        public double Value(string metric) => _values.TryGetValue(metric, out double v) ? v : 0;

        public GoalStatus Status(string id)
        {
            var d = Get(id);
            return _claimed.Contains(id) ? GoalStatus.Claimed : _completed.Contains(id) ? GoalStatus.Claimable : d.Requires.All(_completed.Contains) ? GoalStatus.InProgress : GoalStatus.Locked;
        }

        /// <summary>0 to the target. A completed goal stays full even when its target is changed later.</summary>
        public double Progress(string id)
        {
            var d = Get(id);
            return _completed.Contains(id) ? d.Target : Math.Min(d.Target, Value(d.Metric));
        }

        /// <summary>True only the first time. Pay def.Rewards and save right after it.</summary>
        public bool TryClaim(string id, out GoalDef def)
        {
            def = Get(id);
            return _completed.Contains(id) && _claimed.Add(id);
        }

        public GoalState Save() => new GoalState { Values = new Dictionary<string, double>(_values), Completed = _completed.ToList(), Claimed = _claimed.ToList() };

        /// <summary>Restores a save. Null, for a save from before the goals existed, starts at zero. Goals that the saved values already fulfil complete now.</summary>
        public void Load(GoalState s)
        {
            _values.Clear(); _completed.Clear(); _claimed.Clear();
            if (s != null)
            {
                foreach (var v in s.Values ?? new Dictionary<string, double>()) if (v.Value > 0 && !double.IsInfinity(v.Value)) _values[v.Key] = v.Value;
                _completed.UnionWith(s.Completed ?? new List<string>());
                _claimed.UnionWith(s.Claimed ?? new List<string>());
                _completed.UnionWith(_claimed);
            }
            Check();
        }

        private GoalDef Get(string id) => _byId.TryGetValue(id, out var d) ? d : throw new ArgumentException($"unknown goal '{id}'");

        private void Check()
        {
            for (bool again = true; again;)                                  // one goal can open the next
            {
                again = false;
                foreach (var d in _defs)
                {
                    if (_completed.Contains(d.Id) || Value(d.Metric) < d.Target || !d.Requires.All(_completed.Contains)) continue;
                    _completed.Add(d.Id);
                    again = true;
                    Completed?.Invoke(d);
                }
            }
        }

        private void NoCycle(GoalDef d, List<string> path)
        {
            if (path.Contains(d.Id)) throw new ArgumentException("goals require each other: " + string.Join(" -> ", path) + " -> " + d.Id);
            path.Add(d.Id);
            foreach (string r in d.Requires) NoCycle(_byId[r], path);
            path.RemoveAt(path.Count - 1);
        }
    }
}
