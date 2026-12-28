using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;

namespace AIGameStudio.Runs
{
    /// <summary>When a kind of room may be offered. What the room contains is the game's business; its shape comes from World Studio.</summary>
    [Serializable]
    public sealed class RoomRule
    {
        public string Kind;
        public double Weight = 1;
        public int FromFloor = 1, MaxPerRun = 999, MinFloorsBetween;
    }

    [Serializable]
    public sealed class RouteDef
    {
        public int Floors = 8, Choices = 2;
        /// <summary>Always possible, so that a floor is never empty.</summary>
        public string Fallback = "fight";
        /// <summary>Floors with exactly one kind of room, for example {"4": "shop", "8": "boss"}.</summary>
        public Dictionary<int, string> Fixed = new Dictionary<int, string>();
        public List<RoomRule> Rooms = new List<RoomRule>();

        public List<string> Validate()
        {
            var e = new List<string>();
            if (Floors < 1) e.Add("floors must be at least 1");
            if (Choices < 1) e.Add("choices must be at least 1");
            foreach (var g in Rooms.GroupBy(r => r.Kind)) if (g.Count() > 1) e.Add($"room kind '{g.Key}' exists twice");
            foreach (var f in Fixed) if (f.Key < 1 || f.Key > Floors) e.Add($"fixed room on floor {f.Key}, but the run has {Floors} floors");
            return e;
        }
    }

    public static class Route
    {
        /// <summary>Different kinds for the next floor. <paramref name="visited"/> holds the kinds of the floors before it, in order.</summary>
        public static List<string> Next(RouteDef def, IReadOnlyList<string> visited, Rng rng)
        {
            int floor = visited.Count + 1;
            if (def.Fixed.TryGetValue(floor, out var only)) return new List<string> { only };
            var result = new List<string>();
            while (result.Count < def.Choices)
            {
                var t = new WeightedTable<string>();
                foreach (var r in def.Rooms)
                    if (r.Weight > 0 && !result.Contains(r.Kind) && floor >= r.FromFloor && visited.Count(v => v == r.Kind) < r.MaxPerRun && Gap(r)) t.Add(r.Kind, r.Weight);
                if (t.Total <= 0) break;
                result.Add(t.Roll(rng));
            }
            if (result.Count == 0) result.Add(def.Fallback);
            return result;

            bool Gap(RoomRule r)
            {
                for (int i = visited.Count - 1, n = 0; i >= 0 && n < r.MinFloorsBetween; i--, n++) if (visited[i] == r.Kind) return false;
                return true;
            }
        }
    }
}
