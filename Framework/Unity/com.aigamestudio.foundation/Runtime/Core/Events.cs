using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    /// <summary>
    /// One typed event owned by the system that raises it. There is no global bus on purpose: with a bus nobody can tell who listens to what.
    /// Subscribe returns a handle; dispose it (or add it to a <see cref="Subscriptions"/>) in OnDisable. Listeners may unsubscribe while the event is raised.
    /// </summary>
    public sealed class EventChannel<T>
    {
        private readonly List<Action<T>> _listeners = new List<Action<T>>();
        private int _raising;
        private bool _dirty;

        public int ListenerCount { get; private set; }

        public IDisposable Subscribe(Action<T> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            _listeners.Add(listener);
            ListenerCount++;
            return new Handle(this, listener);
        }

        public void Raise(T value)
        {
            _raising++;
            try
            {
                int n = _listeners.Count;                       // listeners added during the raise wait for the next one
                for (int i = 0; i < n; i++) _listeners[i]?.Invoke(value);
            }
            finally
            {
                if (--_raising == 0 && _dirty) { _listeners.RemoveAll(l => l == null); _dirty = false; }
            }
        }

        private void Remove(Action<T> listener)
        {
            int i = _listeners.IndexOf(listener);
            if (i < 0) return;
            ListenerCount--;
            if (_raising > 0) { _listeners[i] = null; _dirty = true; }
            else _listeners.RemoveAt(i);
        }

        private sealed class Handle : IDisposable
        {
            private EventChannel<T> _owner;
            private readonly Action<T> _listener;
            public Handle(EventChannel<T> owner, Action<T> listener) { _owner = owner; _listener = listener; }
            public void Dispose() { _owner?.Remove(_listener); _owner = null; }
        }
    }

    /// <summary>Collects handles so that one Dispose releases all of them.</summary>
    public sealed class Subscriptions : IDisposable
    {
        private readonly List<IDisposable> _items = new List<IDisposable>();
        public void Add(IDisposable d) => _items.Add(d);
        public void Dispose()
        {
            for (int i = _items.Count - 1; i >= 0; i--) _items[i].Dispose();
            _items.Clear();
        }
    }
}
