using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    /// <summary>
    /// Finite state machine keyed by an enum or string. Transitions are checked in the order they were added, "any state" ones first.
    /// For two or three states a plain switch is simpler; use this when states need enter/exit work or designers read the transition list.
    /// </summary>
    public sealed class StateMachine<TKey>
    {
        private sealed class State
        {
            public Action Enter, Exit;
            public Action<float> Tick;
            public readonly List<(TKey to, Func<bool> when)> Transitions = new List<(TKey, Func<bool>)>();
        }

        private readonly Dictionary<TKey, State> _states = new Dictionary<TKey, State>();
        private readonly List<(TKey to, Func<bool> when)> _any = new List<(TKey, Func<bool>)>();
        private State _current;
        private bool _switching;

        public TKey Current { get; private set; }
        public TKey Previous { get; private set; }
        public float TimeInState { get; private set; }
        public bool Started => _current != null;
        /// <summary>(from, to)</summary>
        public event Action<TKey, TKey> Changed;

        public StateMachine<TKey> Add(TKey key, Action enter = null, Action<float> tick = null, Action exit = null)
        {
            _states.Add(key, new State { Enter = enter, Tick = tick, Exit = exit });
            return this;
        }

        public StateMachine<TKey> When(TKey from, TKey to, Func<bool> condition)
        {
            Find(to);
            Find(from).Transitions.Add((to, condition));
            return this;
        }

        public StateMachine<TKey> WhenAny(TKey to, Func<bool> condition)
        {
            Find(to);
            _any.Add((to, condition));
            return this;
        }

        public void Start(TKey key)
        {
            _current = Find(key);
            Current = Previous = key;
            TimeInState = 0;
            _current.Enter?.Invoke();
        }

        /// <summary>At most one transition per tick, so two states that point at each other cannot loop inside a frame.</summary>
        public void Tick(float dt)
        {
            if (_current == null) throw new InvalidOperationException("call Start first");
            TimeInState += dt;
            foreach (var t in _any)
                if (!EqualityComparer<TKey>.Default.Equals(t.to, Current) && t.when()) { Go(t.to); return; }
            foreach (var t in _current.Transitions)
                if (t.when()) { Go(t.to); return; }
            _current.Tick?.Invoke(dt);
        }

        public void Go(TKey key)
        {
            if (_current == null) throw new InvalidOperationException("call Start first");
            if (_switching) throw new InvalidOperationException($"state '{key}' was requested from inside an Enter or Exit callback");
            var next = Find(key);
            _switching = true;
            try
            {
                _current.Exit?.Invoke();
                Previous = Current;
                Current = key;
                _current = next;
                TimeInState = 0;
                next.Enter?.Invoke();
            }
            finally { _switching = false; }
            Changed?.Invoke(Previous, Current);
        }

        private State Find(TKey key) => _states.TryGetValue(key, out var s) ? s : throw new KeyNotFoundException($"unknown state '{key}'");
    }
}
