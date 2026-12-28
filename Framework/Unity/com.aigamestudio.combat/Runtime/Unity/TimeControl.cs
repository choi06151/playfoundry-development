using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Combat
{
    /// <summary>
    /// The only writer of Time.timeScale in a scene: hit stop, slow motion and pause all ask here, and the slowest request wins.
    /// Physics keeps its step count per real second by scaling fixedDeltaTime.
    /// </summary>
    public sealed class TimeControl : MonoBehaviour
    {
        private readonly List<(float scale, float until)> _requests = new List<(float, float)>();
        private float _fixed;
        private bool _paused;
        public bool Paused { get => _paused; set { _paused = value; Apply(); } }

        private void Awake() => _fixed = Time.fixedDeltaTime;
        public void Slow(float scale, float realSeconds) { _requests.Add((Mathf.Clamp01(scale), Time.unscaledTime + realSeconds)); Apply(); }
        public void HitStop(float realSeconds) => Slow(0.02f, realSeconds);
        private void Update() { if (_requests.RemoveAll(r => Time.unscaledTime >= r.until) > 0) Apply(); }

        private void Apply()
        {
            float s = 1;
            foreach (var r in _requests) s = Mathf.Min(s, r.scale);
            Time.timeScale = _paused ? 0 : s;
            Time.fixedDeltaTime = _paused ? _fixed : Mathf.Max(0.002f, _fixed * s);
        }
        private void OnDestroy() { Time.timeScale = 1; if (_fixed > 0) Time.fixedDeltaTime = _fixed; }
    }
}
