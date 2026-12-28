using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.Inventory
{
    /// <summary>What an item is. Shared by all copies and never changed at run time.</summary>
    [Serializable]
    public sealed class ItemDef
    {
        public string Id, Name = "", Rarity = "common";
        /// <summary>Slot or socket this fits, e.g. "weapon", "lens", "core". Empty = not equippable.</summary>
        public string Slot = "";
        public int MaxStack = 1;
        public List<string> Tags = new List<string>();
        public List<StatModifier> Modifiers = new List<StatModifier>();
        /// <summary>Sockets that this part adds for other parts (slot names).</summary>
        public List<string> Sockets = new List<string>();
    }

    /// <summary>One owned item or stack. Only this is saved.</summary>
    [Serializable]
    public sealed class ItemInstance
    {
        public string InstanceId, DefId;
        public int Count = 1, Level;
    }

    public sealed class ItemCatalog
    {
        private readonly Dictionary<string, ItemDef> _defs = new Dictionary<string, ItemDef>();
        public ItemCatalog(IEnumerable<ItemDef> defs)
        {
            foreach (var d in defs)
            {
                if (string.IsNullOrEmpty(d.Id)) throw new ArgumentException("an item has no id");
                if (d.MaxStack < 1) throw new ArgumentException($"{d.Id}: max_stack must be at least 1");
                if (_defs.ContainsKey(d.Id)) throw new ArgumentException($"{d.Id}: duplicate id");
                _defs[d.Id] = d;
            }
        }
        public IEnumerable<ItemDef> All => _defs.Values;
        public ItemDef this[string id] => _defs.TryGetValue(id, out var d) ? d : throw new KeyNotFoundException($"unknown item '{id}'");
        public bool Has(string id) => _defs.ContainsKey(id);
    }

    /// <summary>A list of stacks with a slot limit.</summary>
    public sealed class Bag
    {
        private readonly ItemCatalog _catalog;
        private readonly List<ItemInstance> _items = new List<ItemInstance>();
        private long _next = 1;

        public int Capacity { get; }
        public IReadOnlyList<ItemInstance> Items => _items;
        public event Action Changed;

        public Bag(ItemCatalog catalog, int capacity) { _catalog = catalog; Capacity = capacity; }

        public int Count(string defId) { int n = 0; foreach (var i in _items) if (i.DefId == defId) n += i.Count; return n; }
        public ItemInstance Find(string instanceId) => _items.Find(i => i.InstanceId == instanceId);

        /// <summary>Returns how many did not fit.</summary>
        public int Add(string defId, int count = 1)
        {
            if (count <= 0) return 0;
            var def = _catalog[defId];
            int left = count;
            foreach (var i in _items)
            {
                if (left == 0) break;
                if (i.DefId != defId || i.Level != 0 || i.Count >= def.MaxStack) continue;
                int n = Math.Min(left, def.MaxStack - i.Count);
                i.Count += n;
                left -= n;
            }
            while (left > 0 && _items.Count < Capacity)
            {
                int n = Math.Min(left, def.MaxStack);
                _items.Add(new ItemInstance { InstanceId = NewId(), DefId = defId, Count = n });
                left -= n;
            }
            if (left != count) Changed?.Invoke();
            return left;
        }

        /// <summary>All or nothing.</summary>
        public bool Remove(string defId, int count)
        {
            if (count <= 0 || Count(defId) < count) return false;
            for (int k = _items.Count - 1; k >= 0 && count > 0; k--)
            {
                var i = _items[k];
                if (i.DefId != defId) continue;
                int n = Math.Min(count, i.Count);
                i.Count -= n;
                count -= n;
                if (i.Count == 0) _items.RemoveAt(k);
            }
            Changed?.Invoke();
            return true;
        }

        internal bool Take(ItemInstance i) { bool ok = _items.Remove(i); if (ok) Changed?.Invoke(); return ok; }
        internal bool Put(ItemInstance i) { if (_items.Count >= Capacity) return false; _items.Add(i); Changed?.Invoke(); return true; }

        public void Load(IEnumerable<ItemInstance> items)
        {
            _items.Clear();
            var ids = new HashSet<string>();
            foreach (var i in items)
            {
                if (_items.Count >= Capacity) break;
                if (!_catalog.Has(i.DefId) || i.Count <= 0) continue;                 // removed from the game or damaged
                if (string.IsNullOrEmpty(i.InstanceId) || !ids.Add(i.InstanceId)) ids.Add(i.InstanceId = NewId());
                i.Count = Math.Min(i.Count, _catalog[i.DefId].MaxStack);
                _items.Add(i);
            }
            Changed?.Invoke();
        }

        private string NewId() { string id; do id = "i" + _next++; while (_items.Exists(x => x.InstanceId == id)); return id; }
    }

    /// <summary>A bonus for having enough parts with a tag, e.g. three "fire" parts.</summary>
    [Serializable]
    public sealed class SynergyDef
    {
        public string Id, Tag;
        public int Count = 2;
        public List<StatModifier> Modifiers = new List<StatModifier>();
    }

    /// <summary>
    /// Equipment and modular builds in one class: fixed slots plus the sockets that mounted parts add. A slot is addressed by a path such as "core" or
    /// "core/lens#1". Stats and synergies are written to the owner's StatSheet.
    /// </summary>
    public sealed class Loadout
    {
        private readonly ItemCatalog _catalog;
        private readonly StatSheet _stats;
        private readonly List<string> _root;
        private readonly List<SynergyDef> _synergies;
        private readonly Dictionary<string, ItemInstance> _mounted = new Dictionary<string, ItemInstance>();

        public event Action Changed;

        /// <param name="slots">Slot names of the frame. A name used twice becomes "lens" and "lens#1".</param>
        public Loadout(ItemCatalog catalog, StatSheet stats, IEnumerable<string> slots, IEnumerable<SynergyDef> synergies = null)
        {
            _catalog = catalog; _stats = stats; _root = Paths("", slots);
            _synergies = synergies == null ? new List<SynergyDef>() : new List<SynergyDef>(synergies);
        }

        public IReadOnlyDictionary<string, ItemInstance> Mounted => _mounted;
        public ItemInstance this[string path] => _mounted.TryGetValue(path, out var i) ? i : null;

        /// <summary>Every slot that exists now, including the sockets of mounted parts.</summary>
        public List<string> OpenPaths()
        {
            var all = new List<string>(_root);
            for (int k = 0; k < all.Count; k++)
                if (_mounted.TryGetValue(all[k], out var i)) all.AddRange(Paths(all[k] + "/", _catalog[i.DefId].Sockets));
            return all;
        }

        public static string SlotName(string path)
        {
            string s = path.Substring(path.LastIndexOf('/') + 1);
            int h = s.IndexOf('#');
            return h < 0 ? s : s.Substring(0, h);
        }

        private static List<string> Paths(string prefix, IEnumerable<string> names)
        {
            var seen = new Dictionary<string, int>();
            var r = new List<string>();
            foreach (var n in names) { seen.TryGetValue(n, out int c); seen[n] = c + 1; r.Add(prefix + n + (c == 0 ? "" : "#" + c)); }
            return r;
        }

        /// <summary>Moves an item from the bag into a slot. What was mounted there, with everything on it, goes back to the bag. Null = done, otherwise the reason.</summary>
        public string Mount(Bag bag, string instanceId, string path)
        {
            var item = bag.Find(instanceId);
            if (item == null) return "the item is not in the bag";
            var def = _catalog[item.DefId];
            if (!OpenPaths().Contains(path)) return $"there is no slot '{path}'";
            if (def.Slot != SlotName(path)) return $"'{def.Id}' fits '{def.Slot}', not '{SlotName(path)}'";
            if (item.Count != 1) return "a stack cannot be mounted";
            int freed = Below(path).Count;
            if (bag.Items.Count - 1 + freed > bag.Capacity) return "the bag has no room for the parts that would be removed";
            bag.Take(item);
            foreach (var p in Below(path)) { bag.Put(_mounted[p]); _mounted.Remove(p); }
            _mounted[path] = item;
            Refresh();
            return null;
        }

        public string Unmount(Bag bag, string path)
        {
            var below = Below(path);
            if (!_mounted.ContainsKey(path)) return "the slot is empty";
            if (bag.Items.Count + below.Count > bag.Capacity) return "the bag is full";
            foreach (var p in below) { bag.Put(_mounted[p]); _mounted.Remove(p); }
            Refresh();
            return null;
        }

        /// <summary>Restores saved parts; parts whose slot no longer exists are returned instead of lost.</summary>
        public List<ItemInstance> Load(IReadOnlyDictionary<string, ItemInstance> saved)
        {
            _mounted.Clear();
            var rest = new Dictionary<string, ItemInstance>();
            foreach (var s in saved) if (_catalog.Has(s.Value.DefId)) rest[s.Key] = s.Value;
            bool any = true;
            while (any)
            {
                any = false;
                foreach (var p in OpenPaths())
                    if (!_mounted.ContainsKey(p) && rest.TryGetValue(p, out var i) && _catalog[i.DefId].Slot == SlotName(p)) { _mounted[p] = i; rest.Remove(p); any = true; }
            }
            Refresh();
            return new List<ItemInstance>(rest.Values);
        }

        private List<string> Below(string path)
        {
            var r = new List<string>();
            foreach (var k in _mounted.Keys) if (k == path || k.StartsWith(path + "/", StringComparison.Ordinal)) r.Add(k);
            return r;
        }

        public int TagCount(string tag) { int n = 0; foreach (var i in _mounted.Values) if (_catalog[i.DefId].Tags.Contains(tag)) n++; return n; }

        public List<SynergyDef> ActiveSynergies() => _synergies.FindAll(s => TagCount(s.Tag) >= s.Count);

        private void Refresh()
        {
            var mods = new List<StatModifier>();
            foreach (var i in _mounted.Values) mods.AddRange(_catalog[i.DefId].Modifiers);
            foreach (var s in ActiveSynergies()) mods.AddRange(s.Modifiers);
            _stats?.Set(this, mods);
            Changed?.Invoke();
        }
    }

    [Serializable] public sealed class RecipeDef { public string Id, Output; public int OutputCount = 1; public Dictionary<string, int> Inputs = new Dictionary<string, int>(); }

    public static class Crafting
    {
        public static bool CanCraft(Bag bag, RecipeDef r) { foreach (var i in r.Inputs) if (bag.Count(i.Key) < i.Value) return false; return true; }

        /// <summary>False, with nothing consumed, when ingredients are missing or the result does not fit.</summary>
        public static bool Craft(Bag bag, RecipeDef r)
        {
            if (!CanCraft(bag, r)) return false;
            var before = new List<ItemInstance>();
            foreach (var i in bag.Items) before.Add(new ItemInstance { InstanceId = i.InstanceId, DefId = i.DefId, Count = i.Count, Level = i.Level });
            foreach (var i in r.Inputs) bag.Remove(i.Key, i.Value);
            if (bag.Add(r.Output, r.OutputCount) == 0) return true;
            bag.Load(before);
            return false;
        }
    }

    [Serializable] public sealed class LootEntry { public string Item; public double Weight = 1; public int Min = 1, Max = 1; }

    /// <summary>Weighted drops, with an optional guarantee: after <see cref="PityAfter"/> rolls without the rare item it drops for sure.</summary>
    public sealed class LootTable
    {
        private readonly WeightedTable<LootEntry> _table = new WeightedTable<LootEntry>();
        private readonly LootEntry _rare;
        public int PityAfter { get; }
        /// <summary>Save this, or reloading resets the guarantee.</summary>
        public int Misses;

        public LootTable(IEnumerable<LootEntry> entries, string rareItem = null, int pityAfter = 0)
        {
            foreach (var e in entries) { _table.Add(e, e.Weight); if (e.Item == rareItem) _rare = e; }
            if (pityAfter > 0 && _rare == null) throw new ArgumentException($"rare item '{rareItem}' is not in the table");
            PityAfter = pityAfter;
        }

        /// <summary>An entry with an empty item means "nothing".</summary>
        public (string item, int count) Roll(Rng rng)
        {
            var e = PityAfter > 0 && Misses >= PityAfter ? _rare : _table.Roll(rng);
            Misses = e == _rare ? 0 : Misses + 1;
            return (e.Item, string.IsNullOrEmpty(e.Item) ? 0 : rng.Range(e.Min, e.Max + 1));
        }
    }
}
