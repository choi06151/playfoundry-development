using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    /// <summary>Wall clock behind an interface, so that offline rewards can be tested without waiting.</summary>
    public interface IClock { DateTime UtcNow { get; } }

    public sealed class SystemClock : IClock { public DateTime UtcNow => DateTime.UtcNow; }

    public sealed class ManualClock : IClock
    {
        public ManualClock(DateTime start) { UtcNow = start; }
        public DateTime UtcNow { get; private set; }
        public void Advance(TimeSpan by) => UtcNow += by;
        public void Set(DateTime t) => UtcNow = t;
    }

    /// <summary>Counts down with the delta time it is given, so pause and slow motion work without extra code.</summary>
    public struct Cooldown
    {
        public float Duration;
        public float Remaining { get; private set; }
        public Cooldown(float duration) { Duration = duration; Remaining = 0; }
        public bool Ready => Remaining <= 0;
        /// <summary>0 = just used, 1 = ready.</summary>
        public float Progress => Duration <= 0 ? 1 : 1 - Math.Max(0, Remaining) / Duration;
        public void Tick(float dt) { if (Remaining > 0) Remaining = Math.Max(0, Remaining - dt); }
        public bool TryUse()
        {
            if (!Ready) return false;
            Remaining = Duration;
            return true;
        }
        public void Reset() => Remaining = 0;
    }

    /// <summary>Delayed and repeating callbacks on game time. Tick it from one place.</summary>
    public sealed class Scheduler
    {
        private sealed class Entry : IDisposable
        {
            public double Due;
            public double Every;
            public Action Run;
            public bool Cancelled;
            public void Dispose() => Cancelled = true;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        public double Now { get; private set; }
        public int Pending { get { int n = 0; foreach (var e in _entries) if (!e.Cancelled) n++; return n; } }

        public IDisposable After(double seconds, Action run) => Add(seconds, 0, run);
        public IDisposable Every(double seconds, Action run)
        {
            if (!(seconds > 0)) throw new ArgumentOutOfRangeException(nameof(seconds));
            return Add(seconds, seconds, run);
        }

        private Entry Add(double delay, double every, Action run)
        {
            var e = new Entry { Due = Now + Math.Max(0, delay), Every = every, Run = run ?? throw new ArgumentNullException(nameof(run)) };
            _entries.Add(e);
            return e;
        }

        /// <summary>Runs everything that became due, in due order. Repeating entries run once per elapsed period.</summary>
        public void Tick(double dt)
        {
            double end = Now + dt;
            while (true)
            {
                Entry next = null;
                foreach (var e in _entries)
                    if (!e.Cancelled && e.Due <= end && (next == null || e.Due < next.Due)) next = e;
                if (next == null) break;
                Now = Math.Max(Now, next.Due);
                if (next.Every > 0) next.Due += next.Every; else next.Cancelled = true;
                next.Run();
            }
            Now = end;
            _entries.RemoveAll(e => e.Cancelled);
        }
    }
}
