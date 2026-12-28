using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace AIGameStudio.Goals.Tests
{
    public sealed class GoalTrackerTests
    {
        private static GoalDef G(string id, string metric, double target, params string[] requires) => new GoalDef { Id = id, Metric = metric, Target = target, Requires = requires.ToList(), Rewards = { ["gold"] = 200 } };
        private static GoalTracker Make() => new GoalTracker(new[] { G("kill", "kills", 50), G("stage", "stage", 5), G("kill2", "kills", 60, "kill") });

        [Test] public void Completes_ExactlyAtTheTarget_Once()
        {
            var t = Make(); var done = new List<string>(); t.Completed += d => done.Add(d.Id);
            t.Add("kills", 49); Assert.AreEqual(GoalStatus.InProgress, t.Status("kill")); Assert.AreEqual(49, t.Progress("kill"));
            t.Add("kills"); Assert.AreEqual(GoalStatus.Claimable, t.Status("kill"));
            t.Add("kills", 5); CollectionAssert.AreEqual(new[] { "kill" }, done); Assert.AreEqual(50, t.Progress("kill"));
        }

        [Test] public void Reward_IsClaimedOnce()
        {
            var t = Make(); Assert.IsFalse(t.TryClaim("kill", out _));
            t.Add("kills", 50); Assert.IsTrue(t.TryClaim("kill", out var d)); Assert.AreEqual(200, d.Rewards["gold"]);
            Assert.IsFalse(t.TryClaim("kill", out _)); Assert.AreEqual(GoalStatus.Claimed, t.Status("kill"));
        }

        [Test] public void BestValue_NeverFalls()
        {
            var t = Make(); t.Reach("stage", 4); t.Reach("stage", 1); Assert.AreEqual(4, t.Value("stage")); t.Reach("stage", 9); Assert.AreEqual(GoalStatus.Claimable, t.Status("stage")); Assert.AreEqual(5, t.Progress("stage"));
        }

        [Test] public void Chain_OpensInOrder_AndCanCompleteTogether()
        {
            var t = Make(); var done = new List<string>(); t.Completed += d => done.Add(d.Id);
            Assert.AreEqual(GoalStatus.Locked, t.Status("kill2")); t.Add("kills", 100); CollectionAssert.AreEqual(new[] { "kill", "kill2" }, done);
        }

        [Test] public void SaveAndLoad_KeepEverything_AndClaimsStayClaimed()
        {
            var t = Make(); t.Add("kills", 55); t.Reach("stage", 3); t.TryClaim("kill", out _);
            var u = Make(); int fired = 0; u.Completed += _ => fired++; u.Load(t.Save());
            Assert.AreEqual(GoalStatus.Claimed, u.Status("kill")); Assert.IsFalse(u.TryClaim("kill", out _)); Assert.AreEqual(55, u.Value("kills")); Assert.AreEqual(3, u.Value("stage")); Assert.AreEqual(0, fired, "loading does not announce old goals again");
        }

        [Test] public void Load_OldOrStrangeSaves()
        {
            var t = Make(); t.Add("kills", 60); t.Load(null); Assert.AreEqual(0, t.Value("kills")); Assert.AreEqual(GoalStatus.InProgress, t.Status("kill"));
            t.Load(new GoalState { Values = { ["kills"] = double.NaN, ["stage"] = 7 }, Completed = null, Claimed = new List<string> { "kill", "removed_goal" } });
            Assert.AreEqual(0, t.Value("kills")); Assert.AreEqual(GoalStatus.Claimed, t.Status("kill")); Assert.AreEqual(GoalStatus.Claimable, t.Status("stage"), "a goal added after the save completes from saved values");
            Assert.Contains("removed_goal", t.Save().Claimed);
        }

        [Test] public void Bookkeeping_IgnoresNonsense()
        {
            var t = Make(); t.Add("kills", -5); t.Add("kills", 0); t.Add("kills", double.NaN); t.Add("kills", double.PositiveInfinity); t.Reach("stage", double.NaN); Assert.AreEqual(0, t.Value("kills")); Assert.AreEqual(0, t.Value("stage")); Assert.Throws<ArgumentException>(() => t.Status("nothing"));
        }

        [Test] public void ListenerMayClaimAtOnce()
        {
            var t = Make(); double gold = 0; t.Completed += d => { if (t.TryClaim(d.Id, out var g)) gold += g.Rewards["gold"]; }; t.Add("kills", 60); Assert.AreEqual(400, gold);
        }

        [TestCase("", "kills", 1.0)] [TestCase("a", "", 1.0)] [TestCase("a", "kills", 0.0)] [TestCase("a", "kills", double.NaN)]
        public void BadData_IsRefused(string id, string metric, double target) => Assert.Throws<ArgumentException>(() => new GoalTracker(new[] { G(id, metric, target) }));

        [Test] public void BadLinks_AreRefused()
        {
            Assert.Throws<ArgumentException>(() => new GoalTracker(new[] { G("a", "k", 1), G("a", "k", 1) }));
            Assert.Throws<ArgumentException>(() => new GoalTracker(new[] { G("a", "k", 1, "ghost") }));
            Assert.Throws<ArgumentException>(() => new GoalTracker(new[] { G("a", "k", 1, "b"), G("b", "k", 1, "a") }));
        }
    }
}
