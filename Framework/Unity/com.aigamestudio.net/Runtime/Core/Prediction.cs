using System;
using System.Collections.Generic;

namespace AIGameStudio.Net
{
    /// <summary>
    /// The client moves at once and keeps its inputs. When the server answers for an older tick, the state is set to the server's and the later
    /// inputs are applied again. <c>step</c> must be the same function on both sides and must depend only on its arguments.
    /// </summary>
    public sealed class Predictor<TState, TInput>
    {
        private readonly Func<TState, TInput, TState> _step;
        private readonly Func<TState, TState, bool> _close;
        private readonly Queue<(uint tick, TInput input, TState after)> _open = new Queue<(uint, TInput, TState)>();
        private readonly int _max;

        public TState State { get; private set; }
        public uint Tick { get; private set; }
        public int Unconfirmed => _open.Count;
        public int Corrections { get; private set; }

        public Predictor(TState start, Func<TState, TInput, TState> step, Func<TState, TState, bool> closeEnough, int maxUnconfirmed = 256)
        {
            State = start; _step = step; _close = closeEnough; _max = maxUnconfirmed;
        }

        /// <summary>Applies an input and returns its number, which goes to the server together with the input.</summary>
        public uint Apply(TInput input)
        {
            State = _step(State, input);
            Tick++;
            if (_open.Count >= _max) _open.Dequeue();                       // the server has been silent for long; memory stays bounded
            _open.Enqueue((Tick, input, State));
            return Tick;
        }

        /// <summary>The server's state after input <paramref name="tick"/>. Returns true when the prediction was wrong.</summary>
        public bool Confirm(uint tick, TState server)
        {
            bool found = false;
            TState predicted = default;
            while (_open.Count > 0 && _open.Peek().tick <= tick)
            {
                var o = _open.Dequeue();
                if (o.tick == tick) { found = true; predicted = o.after; }
            }
            if (!found && tick < Tick) return false;                        // an old answer that arrived late
            if (found && _close(predicted, server)) return false;
            var s = server;
            int n = _open.Count;
            for (int i = 0; i < n; i++)
            {
                var o = _open.Dequeue();
                s = _step(s, o.input);
                _open.Enqueue((o.tick, o.input, s));
            }
            State = s;
            Corrections++;
            return true;
        }

        /// <summary>For teleports and respawns: forget the past.</summary>
        public void Reset(TState state) { State = state; _open.Clear(); }
    }

    /// <summary>
    /// The server's side of one player's inputs. Every number is applied once and in order, and a client cannot get more steps than real time allows,
    /// so sending faster does not make a player faster.
    /// </summary>
    public sealed class InputQueue<TInput>
    {
        private readonly SortedDictionary<uint, TInput> _waiting = new SortedDictionary<uint, TInput>();
        private readonly double _perSecond, _burst;
        private double _credit;

        public uint LastApplied { get; private set; }
        public int Waiting => _waiting.Count;
        public int Refused { get; private set; }

        public InputQueue(double ticksPerSecond, double burstSeconds = 0.25) { _perSecond = ticksPerSecond; _burst = ticksPerSecond * burstSeconds; _credit = _burst; }

        public void Receive(uint tick, TInput input)
        {
            if (tick <= LastApplied || _waiting.ContainsKey(tick)) return;                                   // repeated on purpose against packet loss
            if (_waiting.Count >= _burst * 4) { Refused++; return; }
            _waiting.Add(tick, input);
        }

        /// <summary>Applies what may be applied now. A missing number is skipped: it was lost, and the client will be corrected.</summary>
        public int Drain(double dt, Action<TInput> apply)
        {
            _credit = Math.Min(_burst, _credit + dt * _perSecond);
            int n = 0;
            while (_credit >= 1 && _waiting.Count > 0)
            {
                var e = _waiting.GetEnumerator();
                e.MoveNext();
                var (tick, input) = (e.Current.Key, e.Current.Value);
                _waiting.Remove(tick);
                LastApplied = tick;
                _credit--;
                apply(input);
                n++;
            }
            return n;
        }
    }
}
