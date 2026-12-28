using System;
using System.Collections.Generic;

namespace AIGameStudio.AI
{
    /// <summary>
    /// Picks the action with the highest score. Useful when many conditions compete (retreat, heal, flank); for "chase then attack" a StateMachine is
    /// easier to read and cheaper. The running action gets a bonus so that two close scores do not flip every decision.
    /// </summary>
    public sealed class UtilitySelector<T>
    {
        private readonly List<(T action, Func<float> score)> _options = new List<(T, Func<float>)>();
        private readonly float _inertia;
        private bool _has;
        public T Current { get; private set; }
        public UtilitySelector(float inertia = 0.1f) { _inertia = inertia; }
        public UtilitySelector<T> Add(T action, Func<float> score) { _options.Add((action, score)); return this; }

        public T Decide()
        {
            float best = float.NegativeInfinity;
            T choice = Current;
            bool found = false;
            foreach (var o in _options)
            {
                float s = o.score();
                if (float.IsNaN(s) || s <= 0) continue;                         // 0 = not possible
                if (_has && EqualityComparer<T>.Default.Equals(o.action, Current)) s += _inertia;
                if (s > best) { best = s; choice = o.action; found = true; }
            }
            if (found) { Current = choice; _has = true; }
            return Current;
        }

        public static float Linear(float value, float zeroAt, float oneAt) => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));
    }

    /// <summary>Spreads expensive decisions over frames: each agent thinks every N seconds, not all in the same frame.</summary>
    public sealed class ThinkScheduler
    {
        private readonly List<(Action think, float every)> _agents = new List<(Action, float)>();
        private readonly List<float> _left = new List<float>();
        public int MaxPerTick = 20;
        private int _cursor;
        public int Count => _agents.Count;

        public void Add(Action think, float every)
        {
            _agents.Add((think, every));
            _left.Add(every * ((_agents.Count * 0.618034f) % 1f));                // golden ratio offsets keep the load even
        }
        public void Remove(Action think)
        {
            int i = _agents.FindIndex(a => a.think == think);
            if (i >= 0) { _agents.RemoveAt(i); _left.RemoveAt(i); }
        }
        public int Tick(float dt)
        {
            for (int i = 0; i < _left.Count; i++) _left[i] -= dt;
            int ran = 0, n = _agents.Count;
            for (int k = 0; k < n && ran < MaxPerTick && _agents.Count > 0; k++)
            {
                int i = _cursor++ % _agents.Count;
                if (_left[i] > 0) continue;
                _left[i] = _agents[i].every;
                ran++;
                _agents[i].think();
            }
            return ran;
        }
    }
}
