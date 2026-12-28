using System;
using System.Collections.Generic;

namespace AIGameStudio.Net
{
    /// <summary>
    /// Past states with their times. Used twice: a client shows other players a little in the past, between two received states, and the server looks up
    /// where a target was when the shooter saw it (lag compensation).
    /// </summary>
    public sealed class SnapshotBuffer<T>
    {
        private readonly List<(double time, T value)> _s = new List<(double, T)>();
        private readonly Func<T, T, float, T> _lerp;
        private readonly double _keep;

        public int Count => _s.Count;
        public double Newest => _s.Count == 0 ? double.NegativeInfinity : _s[_s.Count - 1].time;

        public SnapshotBuffer(Func<T, T, float, T> lerp, double keepSeconds = 1) { _lerp = lerp; _keep = keepSeconds; }

        /// <summary>Order of arrival does not matter. A second state for the same time is ignored.</summary>
        public void Add(double time, T value)
        {
            int i = _s.Count;
            while (i > 0 && _s[i - 1].time > time) i--;
            if (i > 0 && _s[i - 1].time == time) return;
            _s.Insert(i, (time, value));
            int old = 0;
            while (old < _s.Count - 2 && _s[old + 1].time < Newest - _keep) old++;
            if (old > 0) _s.RemoveRange(0, old);
        }

        /// <summary>The state at that time; outside the known range the nearest one. Movement is never guessed ahead, because a wrong guess looks worse than a short stop.</summary>
        public bool TryAt(double time, out T value)
        {
            value = default;
            if (_s.Count == 0) return false;
            if (time <= _s[0].time) { value = _s[0].value; return true; }
            for (int i = _s.Count - 1; i >= 0; i--)
            {
                if (_s[i].time > time) continue;
                value = i == _s.Count - 1 ? _s[i].value : _lerp(_s[i].value, _s[i + 1].value, (float)((time - _s[i].time) / (_s[i + 1].time - _s[i].time)));
                return true;
            }
            return false;
        }

        public void Clear() => _s.Clear();

        /// <summary>The moment the server may look back to. A client's claim is limited, or a player could shoot at positions of long ago.</summary>
        public static double RewindTime(double serverNow, double claimedTime, double maxRewind) => Math.Min(serverNow, Math.Max(serverNow - maxRewind, claimedTime));
    }
}
