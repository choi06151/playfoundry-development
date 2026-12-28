using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;
using NUnit.Framework;

namespace AIGameStudio.Inventory.Tests
{
    public class InventoryTests
    {
        private static ItemCatalog Catalog() => new ItemCatalog(new[]
        {
            new ItemDef { Id = "ore", MaxStack = 10 },
            new ItemDef { Id = "core", Slot = "core", Sockets = { "lens", "lens" }, Modifiers = { new StatModifier("dmg", ModOp.Add, 10) } },
            new ItemDef { Id = "red", Slot = "lens", Tags = { "fire" }, Modifiers = { new StatModifier("dmg", ModOp.Percent, 0.5) } },
            new ItemDef { Id = "blue", Slot = "lens", Tags = { "ice" } },
        });

        [Test] public void Bag_StacksAndReportsOverflow()
        {
            var b = new Bag(Catalog(), 2); Assert.AreEqual(5, b.Add("ore", 25)); Assert.AreEqual(20, b.Count("ore")); Assert.IsFalse(b.Remove("ore", 21)); Assert.IsTrue(b.Remove("ore", 11)); Assert.AreEqual(9, b.Count("ore")); Assert.AreEqual(1, b.Items.Count);
        }

        private static (Bag, Loadout, StatSheet) Build(int capacity = 10)
        {
            var c = Catalog(); var b = new Bag(c, capacity); var s = new StatSheet().Base("dmg", 10);
            return (b, new Loadout(c, s, new[] { "core" }, new[] { new SynergyDef { Id = "blaze", Tag = "fire", Count = 2, Modifiers = { new StatModifier("dmg", ModOp.Multiply, 2) } } }), s);
        }
        private static string Id(Bag b, string def) => b.Items.First(i => i.DefId == def).InstanceId;

        [Test] public void Loadout_PartsOpenSockets_SynergyAndRemoval()
        {
            var (b, l, s) = Build(); b.Add("core"); b.Add("red", 2);
            Assert.IsNotNull(l.Mount(b, Id(b, "red"), "core/lens")); Assert.IsNull(l.Mount(b, Id(b, "core"), "core")); Assert.AreEqual(20, s["dmg"], 1e-9);
            Assert.IsNull(l.Mount(b, Id(b, "red"), "core/lens")); Assert.IsNull(l.Mount(b, Id(b, "red"), "core/lens#1"));
            Assert.AreEqual(20 * 2 * 2, s["dmg"], 1e-9); Assert.AreEqual("blaze", l.ActiveSynergies().Single().Id);
            Assert.IsNull(l.Unmount(b, "core")); Assert.AreEqual(3, b.Items.Count); Assert.AreEqual(10, s["dmg"], 1e-9);
        }

        [Test] public void Loadout_RefusesWrongSlot_AndFullBag()
        {
            var (b, l, _) = Build(2); b.Add("core"); l.Mount(b, Id(b, "core"), "core"); b.Add("red"); l.Mount(b, Id(b, "red"), "core/lens"); b.Add("core");
            StringAssert.Contains("fits", l.Mount(b, Id(b, "core"), "core/lens#1")); b.Add("ore");
            Assert.AreEqual("the bag is full", l.Unmount(b, "core")); StringAssert.Contains("no room", l.Mount(b, Id(b, "core"), "core")); Assert.AreEqual(2, l.Mounted.Count);
        }

        [Test] public void Loadout_SaveLoad_ReturnsOrphans()
        {
            var (b, l, s) = Build(); b.Add("core"); b.Add("red"); l.Mount(b, Id(b, "core"), "core"); l.Mount(b, Id(b, "red"), "core/lens");
            var saved = l.Mounted.ToDictionary(k => k.Key, k => k.Value); saved["gone/lens"] = new ItemInstance { InstanceId = "z", DefId = "blue" };
            var (_, l2, s2) = Build(); var orphans = l2.Load(saved); Assert.AreEqual(s["dmg"], s2["dmg"]); Assert.AreEqual("blue", orphans.Single().DefId);
        }

        [Test] public void Bag_LoadDropsUnknownAndRepairsDuplicates()
        {
            var b = new Bag(Catalog(), 5); b.Load(new[] { new ItemInstance { InstanceId = "a", DefId = "ore", Count = 99 }, new ItemInstance { InstanceId = "a", DefId = "red" }, new ItemInstance { DefId = "deleted" }, new ItemInstance { InstanceId = "q", DefId = "ore", Count = -1 } });
            Assert.AreEqual(2, b.Items.Count); Assert.AreEqual(10, b.Items[0].Count); Assert.AreNotEqual(b.Items[0].InstanceId, b.Items[1].InstanceId);
        }

        [Test] public void Craft_IsAllOrNothing()
        {
            var r = new RecipeDef { Id = "r", Output = "red", OutputCount = 2, Inputs = { ["ore"] = 5 } };
            var b = new Bag(Catalog(), 1); b.Add("ore", 5); Assert.IsFalse(Crafting.Craft(b, r)); Assert.AreEqual(5, b.Count("ore"));
            var c = new Bag(Catalog(), 2); c.Add("ore", 5); Assert.IsTrue(Crafting.Craft(c, r)); Assert.AreEqual(2, c.Count("red")); Assert.IsFalse(Crafting.Craft(c, r));
        }

        [Test] public void Loot_PityGuarantee()
        {
            var t = new LootTable(new[] { new LootEntry { Item = "", Weight = 1 }, new LootEntry { Item = "rare", Weight = 0 } }, "rare", 9); var r = new Rng(1);
            for (int i = 0; i < 9; i++) Assert.AreEqual(0, t.Roll(r).count); Assert.AreEqual("rare", t.Roll(r).item); Assert.AreEqual(0, t.Misses);
        }
    }
}
