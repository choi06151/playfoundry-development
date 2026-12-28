using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;

namespace AIGameStudio.Runs
{
    [Serializable]
    public sealed class RunDef
    {
        public RouteDef Route = new RouteDef();
        public DraftDef Draft = new DraftDef();
        public List<PerkDef> Perks = new List<PerkDef>();
        /// <summary>Kinds of rooms that end with a perk choice.</summary>
        public List<string> PerkRooms = new List<string> { "fight", "elite" };
    }

    public enum RunPhase { ChooseRoom, InRoom, ChoosePerk, Won, Lost }

    /// <summary>
    /// Everything needed to continue a run. Offers are not stored: they are computed again from the seed, so leaving and loading the game
    /// shows the same choices and cannot be used to roll again.
    /// </summary>
    [Serializable]
    public sealed class RunState
    {
        public ulong Seed;
        public RunPhase Phase;
        public List<string> Rooms = new List<string>();
        public Dictionary<string, int> Perks = new Dictionary<string, int>();
        public List<string> Banished = new List<string>();
        public int RerollsUsed, OfferRerolls, DryOffers;
    }

    /// <summary>One run from the first floor to victory or defeat, without graphics.</summary>
    public sealed class RunDirector
    {
        private readonly RunDef _def;
        private readonly RunState _s;
        private readonly HashSet<string> _banished;

        public PerkBuild Build { get; }
        public ulong Seed => _s.Seed;
        public RunPhase Phase { get => _s.Phase; private set { _s.Phase = value; Changed?.Invoke(value); } }
        /// <summary>1 on the first floor. While choosing a room it is the floor that comes next.</summary>
        public int Floor => Phase == RunPhase.ChooseRoom ? _s.Rooms.Count + 1 : _s.Rooms.Count;
        public string Room => Phase == RunPhase.InRoom ? _s.Rooms[_s.Rooms.Count - 1] : null;
        public IReadOnlyList<string> RoomChoices { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<PerkDef> PerkChoices { get; private set; } = Array.Empty<PerkDef>();
        public int RerollsLeft => _def.Draft.Rerolls - _s.RerollsUsed;
        public int BanishesLeft => _def.Draft.Banishes - _s.Banished.Count;

        public event Action<RunPhase> Changed;

        public RunDirector(RunDef def, StatSheet stats, ulong seed) : this(def, stats, new RunState { Seed = seed }) { }

        /// <summary>Continues a saved run. Perks that a new version of the game removed are dropped.</summary>
        public RunDirector(RunDef def, StatSheet stats, RunState saved)
        {
            var errors = def.Route.Validate();
            if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
            _def = def;
            _s = Copy(saved);
            _banished = new HashSet<string>(_s.Banished);
            Build = new PerkBuild(def.Perks, stats);
            Build.Load(_s.Perks);
            Offer();
        }

        /// <summary>Random numbers for one purpose on this floor, e.g. "enemies". The same run always gives the same numbers.</summary>
        public Rng Stream(string purpose) => new Rng(_s.Seed).Fork($"{purpose}/{_s.Rooms.Count}");

        public void Enter(int choice)
        {
            Need(RunPhase.ChooseRoom);
            _s.Rooms.Add(RoomChoices[choice]);
            Phase = RunPhase.InRoom;
        }

        public void Cleared()
        {
            Need(RunPhase.InRoom);
            string kind = Room;
            if (_s.Rooms.Count >= _def.Route.Floors) { Phase = RunPhase.Won; return; }
            Go(_def.PerkRooms.Contains(kind) ? RunPhase.ChoosePerk : RunPhase.ChooseRoom);
        }

        public void Failed() { Need(RunPhase.InRoom); Phase = RunPhase.Lost; }

        public void Take(int choice)
        {
            Need(RunPhase.ChoosePerk);
            Build.Take(PerkChoices[choice].Id);
            LeaveOffer();
        }

        public void Skip() { Need(RunPhase.ChoosePerk); LeaveOffer(); }

        public bool Reroll()
        {
            Need(RunPhase.ChoosePerk);
            if (RerollsLeft <= 0) return false;
            _s.RerollsUsed++; _s.OfferRerolls++;
            Offer();
            return true;
        }

        /// <summary>Removes a perk from this run and offers again.</summary>
        public bool Banish(int choice)
        {
            Need(RunPhase.ChoosePerk);
            if (BanishesLeft <= 0) return false;
            string id = PerkChoices[choice].Id;
            _s.Banished.Add(id); _banished.Add(id);
            Offer();
            return true;
        }

        public RunState Save() { var s = Copy(_s); s.Perks = Build.Stacks.ToDictionary(p => p.Key, p => p.Value); return s; }

        private void LeaveOffer()
        {
            _s.DryOffers = PerkChoices.Any(p => p.Rarity == _def.Draft.PityRarity) ? 0 : _s.DryOffers + 1;
            _s.OfferRerolls = 0;
            Go(RunPhase.ChooseRoom);
        }

        private void Go(RunPhase next)
        {
            _s.Phase = next;
            Offer();
            if (next == RunPhase.ChoosePerk && PerkChoices.Count == 0) { Go(RunPhase.ChooseRoom); return; }    // everything is owned
            Changed?.Invoke(next);
        }

        private void Offer()
        {
            RoomChoices = _s.Phase == RunPhase.ChooseRoom ? Route.Next(_def.Route, _s.Rooms, Stream("rooms")) : (IReadOnlyList<string>)Array.Empty<string>();
            PerkChoices = _s.Phase == RunPhase.ChoosePerk
                ? PerkDraft.Offer(_def.Draft, Build, _banished, _def.Draft.PityAfter > 0 && _s.DryOffers >= _def.Draft.PityAfter, Stream($"perks{_s.OfferRerolls}/{_s.Banished.Count}"))
                : (IReadOnlyList<PerkDef>)Array.Empty<PerkDef>();
        }

        private void Need(RunPhase p) { if (Phase != p) throw new InvalidOperationException($"the run is in phase {Phase}, not {p}"); }

        private static RunState Copy(RunState s) => new RunState
        {
            Seed = s.Seed, Phase = s.Phase, Rooms = new List<string>(s.Rooms), Perks = new Dictionary<string, int>(s.Perks), Banished = new List<string>(s.Banished),
            RerollsUsed = s.RerollsUsed, OfferRerolls = s.OfferRerolls, DryOffers = s.DryOffers,
        };
    }
}
