using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGameStudio.Net
{
    public enum JoinResult { Accepted, Rejoined, WrongVersion, Full, Closed, BadRequest }

    /// <summary>
    /// Who may be in a session, decided by the server. A player who loses the connection keeps the seat for a while and gets it back with the secret that
    /// the client made itself; the seat number stays the same, so score and character stay too.
    /// </summary>
    public sealed class Roster
    {
        private sealed class Seat { public int Index; public string Secret; public ulong? Client; public double Left; }

        private readonly List<Seat> _seats = new List<Seat>();
        private readonly int _max;
        private readonly string _version;
        private readonly double _grace;

        /// <summary>False: nobody new, but known players may return.</summary>
        public bool Open = true;
        public int Connected => _seats.Count(s => s.Client.HasValue);
        public int Reserved => _seats.Count;
        public event Action<int> SeatLost;

        public Roster(int maxPlayers, string version, double reconnectSeconds = 30) { _max = maxPlayers; _version = version; _grace = reconnectSeconds; }

        public JoinResult Join(ulong client, string version, string secret, double now, out int seat)
        {
            seat = -1;
            Expire(now);
            if (string.IsNullOrEmpty(secret) || secret.Length > 64) return JoinResult.BadRequest;
            if (version != _version) return JoinResult.WrongVersion;
            var known = _seats.Find(s => s.Secret == secret);
            if (known != null)
            {
                if (known.Client.HasValue) return JoinResult.BadRequest;     // still connected: a copied secret must not push the player out
                known.Client = client;
                seat = known.Index;
                return JoinResult.Rejoined;
            }
            if (!Open) return JoinResult.Closed;
            if (_seats.Count >= _max) return JoinResult.Full;
            seat = Enumerable.Range(0, _max).First(i => _seats.All(s => s.Index != i));
            _seats.Add(new Seat { Index = seat, Secret = secret, Client = client });
            return JoinResult.Accepted;
        }

        public void Left(ulong client, double now)
        {
            var s = _seats.Find(x => x.Client == client);
            if (s == null) return;
            s.Client = null; s.Left = now;
        }

        public int? SeatOf(ulong client) => _seats.Find(s => s.Client == client)?.Index;

        public void Expire(double now)
        {
            foreach (var s in _seats.FindAll(x => !x.Client.HasValue && now - x.Left >= _grace)) { _seats.Remove(s); SeatLost?.Invoke(s.Index); }
        }
    }

    public enum MatchPhase : byte { Waiting, Countdown, Playing, Finished }

    /// <summary>Waiting for players, counting down, playing, finished. Runs on the server; clients only show it.</summary>
    public sealed class MatchFlow
    {
        private readonly int _min;
        private readonly float _countdown, _length;

        public MatchPhase Phase { get; private set; } = MatchPhase.Waiting;
        public float TimeLeft { get; private set; }
        public event Action<MatchPhase> Changed;

        /// <param name="length">Seconds of play; 0 = until <see cref="Finish"/>.</param>
        public MatchFlow(int minPlayers, float countdown = 3, float length = 0) { _min = minPlayers; _countdown = countdown; _length = length; }

        public void Tick(float dt, int players)
        {
            switch (Phase)
            {
                case MatchPhase.Waiting: if (players >= _min) Go(MatchPhase.Countdown, _countdown); break;
                case MatchPhase.Countdown:
                    if (players < _min) Go(MatchPhase.Waiting, 0);
                    else if ((TimeLeft -= dt) <= 0) Go(MatchPhase.Playing, _length);
                    break;
                case MatchPhase.Playing: if (_length > 0 && (TimeLeft -= dt) <= 0) Go(MatchPhase.Finished, 0); break;
            }
        }

        public void Finish() { if (Phase == MatchPhase.Playing) Go(MatchPhase.Finished, 0); }
        public void Reset() => Go(MatchPhase.Waiting, 0);
        private void Go(MatchPhase p, float time) { Phase = p; TimeLeft = time; Changed?.Invoke(p); }
    }
}
