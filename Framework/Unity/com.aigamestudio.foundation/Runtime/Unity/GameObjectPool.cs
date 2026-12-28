using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Foundation
{
    /// <summary>Told when a pooled object is taken or returned; reset timers, trails and velocities here.</summary>
    public interface IPooled { void OnTaken(); void OnReturned(); }

    /// <summary>Pool of prefab instances. Dispose it (or its parent) with the scene that owns it.</summary>
    public sealed class GameObjectPool : IDisposable
    {
        private readonly Pool<GameObject> _pool;
        private readonly Dictionary<GameObject, IPooled[]> _hooks = new Dictionary<GameObject, IPooled[]>();
        private readonly Transform _parent;
        private GameObject _nursery;

        public int InUse => _pool.InUse;
        public int Created => _pool.Created;

        public GameObjectPool(GameObject prefab, Transform parent, int prewarm = 0)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            _parent = parent;
            _pool = new Pool<GameObject>(() =>
            {
                // Created below an inactive object, so Awake and OnEnable run at the first Take, at the right place. A NavMeshAgent woken at the origin would fail.
                if (_nursery == null) { _nursery = new GameObject("PoolNursery"); _nursery.SetActive(false); }
                var g = UnityEngine.Object.Instantiate(prefab, _nursery.transform);
                g.name = prefab.name;
                g.SetActive(false);
                g.transform.SetParent(_parent, false);
                _hooks[g] = g.GetComponentsInChildren<IPooled>(true);
                return g;
            }, onRelease: g => { if (g != null) g.SetActive(false); }, onDrop: g => { _hooks.Remove(g); if (g != null) UnityEngine.Object.Destroy(g); });
            _pool.Prewarm(prewarm);
        }

        public GameObject Take(Vector3 position, Quaternion rotation)
        {
            var g = _pool.Get();
            g.transform.SetPositionAndRotation(position, rotation);         // before activation, so that trails and physics start in the right place
            g.SetActive(true);
            foreach (var h in _hooks[g]) h.OnTaken();
            return g;
        }

        public void Return(GameObject g)
        {
            foreach (var h in _hooks[g]) h.OnReturned();
            _pool.Release(g);
        }

        public void Dispose()
        {
            foreach (var g in _hooks.Keys) if (g != null) UnityEngine.Object.Destroy(g);
            _hooks.Clear();
            if (_nursery != null) UnityEngine.Object.Destroy(_nursery);
        }
    }
}
