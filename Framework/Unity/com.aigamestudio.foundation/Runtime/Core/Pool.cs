using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    /// <summary>Reuses plain objects. Returning the same object twice throws, because that bug otherwise shows up far from its cause.</summary>
    public sealed class Pool<T> where T : class
    {
        private readonly Stack<T> _free = new Stack<T>();
        private readonly HashSet<T> _used = new HashSet<T>();
        private readonly Func<T> _create;
        private readonly Action<T> _onGet, _onRelease, _onDrop;
        private readonly int _maxFree;

        public Pool(Func<T> create, Action<T> onGet = null, Action<T> onRelease = null, Action<T> onDrop = null, int maxFree = 1024)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
            _onGet = onGet; _onRelease = onRelease; _onDrop = onDrop; _maxFree = maxFree;
        }

        public int InUse => _used.Count;
        public int Free => _free.Count;
        public int Created { get; private set; }

        public void Prewarm(int count)
        {
            while (_free.Count < count) { var o = Make(); _onRelease?.Invoke(o); _free.Push(o); }
        }

        public T Get()
        {
            var o = _free.Count > 0 ? _free.Pop() : Make();
            _used.Add(o);
            _onGet?.Invoke(o);
            return o;
        }

        public void Release(T o)
        {
            if (!_used.Remove(o)) throw new InvalidOperationException("the object is not in use: it was released twice or belongs to another pool");
            _onRelease?.Invoke(o);
            if (_free.Count < _maxFree) _free.Push(o); else _onDrop?.Invoke(o);
        }

        public void ReleaseAll()
        {
            foreach (var o in new List<T>(_used)) Release(o);
        }

        private T Make() { Created++; return _create(); }
    }
}
