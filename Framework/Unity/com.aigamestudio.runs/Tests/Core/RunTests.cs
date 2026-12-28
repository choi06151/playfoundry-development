using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Goals;
using NUnit.Framework;

namespace AIGameStudio.Runs.Tests
{
    public class RunTests
    {
        private static RunDef Def() => new RunDef
        {
            Route = new RouteDef
            {
                Floors = 8, Choices = 2, Fixed = { [4] = "shop", [8] = "boss" },
                Rooms = { new RoomRule { Kind = "fight", Weight = 5 }, new RoomRule { Kind = "elite", Weight = 2, FromFloor = 3, MinFloorsBetween = 1 }, new RoomRule { Kind = "treasure", MaxPerRun = 1 } },
            },
            Perks =
            {
                new PerkDef { Id = "power", Tags = { "fire" }, MaxStacks = 5, Modifiers = { new StatModifier("damage", ModOp.Percent, 0.2) } },
                new PerkDef { Id = "burn", Tags = { "fire" }, Requires = { "power" }, Grants = "status:burn" },
                new PerkDef { Id = "haste", Excludes = { "heavy" }, Modifiers = { new StatModifier("rate", ModOp.Multiply, 1.5) } },
                new PerkDef { Id = "heavy", Modifiers = { new StatModifier("damage", ModOp.Add, 10) } },
                new PerkDef { Id = "nova", Rarity = "rare", Weight = 0.01 },
                new PerkDef { Id = "life", MaxStacks = 3 }, new PerkDef { Id = "luck", MaxStacks = 3 },
            },
        };
        private static StatSheet Stats() => new StatSheet().Base("damage", 10).Base("rate", 1);
        private static void Play(RunDirector r, Func<RunDirector, bool> stop)
        {
            while (!stop(r) && r.Phase != RunPhase.Won)
                if (r.Phase == RunPhase.ChooseRoom) r.Enter(0); else if (r.Phase == RunPhase.InRoom) r.Cleared(); else r.Take(0);
        }

        [Test] public void SameSeed_SameRun_OtherSeed_OtherRun()
        {
            string Log(ulong seed)
            {
                var s = new List<string>(); var r = new RunDirector(Def(), Stats(), seed);
                Play(r, x => { s.Add(x.Phase + ":" + string.Join(",", x.RoomChoices) + string.Join(",", x.PerkChoices.Select(p => p.Id))); return false; });
                return string.Join("|", s);
            }
            Assert.AreEqual(Log(7), Log(7)); Assert.AreNotEqual(Log(7), Log(8));
        }

        [Test] public void Run_ReachesTheBoss_AndIsWon()
        {
            var r = new RunDirector(Def(), Stats(), 3); string last = null;
            Play(r, x => { if (x.Room != null) last = x.Room; return false; });
            Assert.AreEqual(RunPhase.Won, r.Phase); Assert.AreEqual("boss", last); Assert.AreEqual(8, r.Floor);
        }

        [Test] public void RoomRules_Hold_ForManySeeds()
        {
            var def = Def();
            for (ulong seed = 0; seed < 300; seed++)
            {
                var r = new RunDirector(def, Stats(), seed); var visited = new List<string>();
                Play(r, x =>
                {
                    if (x.Phase != RunPhase.ChooseRoom) return false;
                    CollectionAssert.IsNotEmpty(x.RoomChoices); CollectionAssert.AllItemsAreUnique(x.RoomChoices);
                    if (x.Floor == 4) CollectionAssert.AreEqual(new[] { "shop" }, x.RoomChoices);
                    if (x.Floor < 3) CollectionAssert.DoesNotContain(x.RoomChoices, "elite");
                    if (visited.Count > 0 && visited.Last() == "elite") CollectionAssert.DoesNotContain(x.RoomChoices, "elite");
                    if (visited.Contains("treasure")) CollectionAssert.DoesNotContain(x.RoomChoices, "treasure");
                    int pick = (int)(seed % (ulong)x.RoomChoices.Count); visited.Add(x.RoomChoices[pick]); x.Enter(pick); x.Cleared(); return false;
                });
            }
        }

        [Test] public void NoRoomFits_FallsBackInsteadOfStopping()
        {
            var def = new RouteDef { Floors = 5, Rooms = { new RoomRule { Kind = "treasure", MaxPerRun = 1 } } };
            CollectionAssert.AreEqual(new[] { "fight" }, Route.Next(def, new[] { "treasure" }, new Rng(1)));
        }

        [Test] public void Resume_ShowsTheSameOffer_SoLoadingIsNoReroll()
        {
            var def = Def();
            for (ulong seed = 0; seed < 50; seed++)
            {
                var a = new RunDirector(def, Stats(), seed); Play(a, x => x.Phase == RunPhase.ChoosePerk && x.Floor >= 2);
                var b = new RunDirector(def, Stats(), a.Save());
                CollectionAssert.AreEqual(a.PerkChoices.Select(p => p.Id), b.PerkChoices.Select(p => p.Id));
                a.Reroll(); var c = new RunDirector(def, Stats(), a.Save());
                CollectionAssert.AreEqual(a.PerkChoices.Select(p => p.Id), c.PerkChoices.Select(p => p.Id)); Assert.AreEqual(0, c.RerollsLeft); Assert.IsFalse(c.Reroll());
                a.Take(0); c.Take(0); CollectionAssert.AreEqual(a.RoomChoices, c.RoomChoices);
            }
        }

        [Test] public void Saving_DoesNotShareLists()
        {
            var r = new RunDirector(Def(), Stats(), 1); var s = r.Save(); r.Enter(0); Assert.AreEqual(0, s.Rooms.Count);
        }

        [Test] public void Perks_StackIntoStats_AndRespectRules()
        {
            var stats = Stats(); var b = new PerkBuild(Def().Perks, stats);
            Assert.IsFalse(b.CanTake(b["burn"]), "needs power"); b.Take("power"); b.Take("power"); Assert.AreEqual(14, stats["damage"], 1e-9);
            b.Take("burn"); CollectionAssert.AreEqual(new[] { "status:burn" }, b.Grants); Assert.AreEqual(3, b.TagCount("fire"));
            b.Take("heavy"); Assert.IsFalse(b.CanTake(b["haste"]), "exclusion works in both directions"); Assert.Throws<InvalidOperationException>(() => b.Take("heavy"));
            Assert.AreEqual(28, stats["damage"], 1e-9);
        }

        [Test] public void Load_DropsUnknownPerks_AndCutsStacks_AndRemovesOldStats()
        {
            var stats = Stats(); var b = new PerkBuild(Def().Perks, stats); b.Take("heavy");
            CollectionAssert.AreEqual(new[] { "removed" }, b.Load(new Dictionary<string, int> { ["power"] = 99, ["removed"] = 1 }));
            Assert.AreEqual(5, b.Count("power")); Assert.AreEqual(20, stats["damage"], 1e-9);
        }

        [Test] public void Offers_AreDifferentAndAllowed_AndPityGivesTheRarePerk()
        {
            var d = Def(); var none = new HashSet<string>();
            for (ulong s = 0; s < 200; s++)
            {
                var b = new PerkBuild(d.Perks, Stats()); b.Take("heavy");
                var o = PerkDraft.Offer(d.Draft, b, none, false, new Rng(s)); Assert.AreEqual(3, o.Count);
                CollectionAssert.AllItemsAreUnique(o); Assert.IsTrue(o.All(b.CanTake));
                Assert.IsTrue(PerkDraft.Offer(d.Draft, b, none, true, new Rng(s)).Any(p => p.Id == "nova"));
                Assert.IsFalse(PerkDraft.Offer(d.Draft, b, new HashSet<string> { "nova" }, true, new Rng(s)).Any(p => p.Id == "nova"));
            }
        }

        [Test] public void TagAffinity_MakesMatchingPerksMoreLikely()
        {
            var perks = Enumerable.Range(0, 10).Select(i => new PerkDef { Id = "p" + i, MaxStacks = 9, Tags = { i < 5 ? "fire" : "ice" } }).ToList();
            var b = new PerkBuild(perks, new StatSheet()); for (int i = 0; i < 4; i++) b.Take("p0");
            int Fire(double affinity) => Enumerable.Range(0, 2000).Sum(s => PerkDraft.Offer(new DraftDef { Choices = 1, TagAffinity = affinity }, b, new HashSet<string>(), false, new Rng((ulong)s)).Count(p => p.Tags[0] == "fire"));
            Assert.AreEqual(1000, Fire(0), 120); Assert.AreEqual(2000 * 2 / 3.0, Fire(0.25), 120);
        }

        [Test] public void Banish_RemovesThePerkFromTheRun()
        {
            var r = new RunDirector(Def(), Stats(), 5); Play(r, x => x.Phase == RunPhase.ChoosePerk);
            string id = r.PerkChoices[0].Id; Assert.IsTrue(r.Banish(0)); Assert.IsFalse(r.Banish(0));
            Play(r, x => { Assert.IsFalse(x.PerkChoices.Any(p => p.Id == id)); return false; });
        }

        [Test] public void EverythingOwned_SkipsTheChoice()
        {
            var d = Def(); d.Perks = new List<PerkDef> { new PerkDef { Id = "only" } }; var r = new RunDirector(d, Stats(), 1); int offers = 0;
            Play(r, x => { if (x.Phase == RunPhase.ChoosePerk) offers++; return false; });
            Assert.AreEqual(1, offers); Assert.AreEqual(RunPhase.Won, r.Phase);
        }

        [Test] public void WrongPhase_AndBadData_AreRefused()
        {
            var r = new RunDirector(Def(), Stats(), 1); Assert.Throws<InvalidOperationException>(r.Cleared); Assert.Throws<InvalidOperationException>(r.Skip);
            r.Enter(0); r.Failed(); Assert.AreEqual(RunPhase.Lost, r.Phase); Assert.Throws<InvalidOperationException>(r.Cleared);
            var d = Def(); d.Route.Fixed[9] = "boss"; Assert.Throws<ArgumentException>(() => new RunDirector(d, Stats(), 1));
            Assert.Throws<ArgumentException>(() => new PerkBuild(new[] { new PerkDef { Id = "a", Requires = { "x" } } }, Stats()));
        }

        [Test] public void Streams_AreIndependentAndStable()
        {
            var r = new RunDirector(Def(), Stats(), 9); r.Enter(0); uint a = r.Stream("enemies").NextUInt();
            Assert.AreEqual(a, r.Stream("enemies").NextUInt()); Assert.AreNotEqual(a, r.Stream("loot").NextUInt());
        }

        [Test] public void Quests_AreGoals_WithGrowingTargets()
        {
            var t = new[] { new QuestTemplate { Id = "kill", Text = "Defeat {n}", Metric = "kills", Min = 10, Max = 20, GrowthPerLevel = 2, RewardPerUnit = 3 }, new QuestTemplate { Id = "open", Metric = "chests" } };
            var q = QuestGenerator.Generate(t, 1, 5, new Rng(4), "day1"); Assert.AreEqual(2, q.Count);
            var kill = q.Single(g => g.Metric == "kills"); Assert.That(kill.Target, Is.InRange(10, 20)); Assert.AreEqual("Defeat " + kill.Target, kill.Name); Assert.AreEqual(kill.Target * 3, kill.Rewards["coins"]);
            Assert.That(QuestGenerator.Generate(t, 3, 5, new Rng(4), "day3").Single(g => g.Metric == "kills").Target, Is.InRange(40, 80));
            var track = new GoalTracker(q); track.Add("kills", kill.Target); Assert.AreEqual(GoalStatus.Claimable, track.Status(kill.Id));
        }
    }
}
