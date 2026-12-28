using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;
using UnityEngine;

namespace AIGameStudio.Feedback
{
    /// <summary>
    /// Plays effect prefabs by event name ("hit", "coin"), pooled. Gameplay only names what happened; which effect that is stays data, so art can be
    /// replaced without touching code. An unknown name is ignored, because a missing effect must not stop the game.
    /// </summary>
    public sealed class VfxBoard : MonoBehaviour
    {
        [Serializable] public sealed class Entry { public string name; public GameObject prefab; public float seconds = 1; public int prewarm; }

        [SerializeField] private List<Entry> entries = new List<Entry>();
        private readonly Dictionary<string, (GameObjectPool pool, float seconds)> _pools = new Dictionary<string, (GameObjectPool, float)>();
        private readonly List<(GameObject go, GameObjectPool pool, float until)> _live = new List<(GameObject, GameObjectPool, float)>();

        public int Active => _live.Count;

        private void Awake() { foreach (var e in entries) Register(e.name, e.prefab, e.seconds, e.prewarm); }

        public void Register(string eventName, GameObject prefab, float seconds = 1, int prewarm = 0)
        {
            if (_pools.ContainsKey(eventName)) throw new ArgumentException($"effect '{eventName}' exists twice");
            _pools.Add(eventName, (new GameObjectPool(prefab, transform, prewarm), seconds));
        }

        public bool Play(string eventName, Vector3 position, Quaternion? rotation = null)
        {
            if (!_pools.TryGetValue(eventName, out var p)) return false;
            var go = p.pool.Take(position, rotation ?? Quaternion.identity);
            foreach (var s in go.GetComponentsInChildren<ParticleSystem>()) { s.Clear(); s.Play(); }
            _live.Add((go, p.pool, Time.time + p.seconds));
            return true;
        }

        private void Update()
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                if (Time.time < _live[i].until) continue;
                _live[i].pool.Return(_live[i].go);
                _live.RemoveAt(i);
            }
        }

        private void OnDestroy() { foreach (var p in _pools.Values) p.pool.Dispose(); }
    }
}
