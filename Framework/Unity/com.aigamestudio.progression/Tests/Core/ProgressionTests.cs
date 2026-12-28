using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace AIGameStudio.Progression.Tests
{
    public class BigNumTests
    {
        [TestCase(0d)] [TestCase(1d)] [TestCase(-12.5)] [TestCase(9.999999e200)] [TestCase(1e-9)] [TestCase(999.9999999)]
        public void RoundTrip(double v)
        {
            Assert.AreEqual(v, ((BigNum)v).ToDouble(), Math.Abs(v) * 1e-14);
            Assert.AreEqual((BigNum)v, BigNum.Parse(((BigNum)v).ToString()));
        }

        [Test] public void Arithmetic_BeyondDouble()
        {
            var a = BigNum.Pow(10, 1000);
            Assert.AreEqual(1000, a.Exponent); Assert.AreEqual(1, a.Mantissa, 1e-9);
            Assert.AreEqual(2000, (a * a).Exponent); Assert.IsTrue(a / a == BigNum.One);
            Assert.IsTrue(a + 1 == a); Assert.IsTrue((a - a).IsZero); Assert.IsTrue(a > BigNum.Pow(10, 999)); Assert.IsTrue(-a < 1);
            Assert.AreEqual(double.PositiveInfinity, a.ToDouble());
        }

        [Test] public void MatchesDouble_OnRandomPairs()
        {
            var r = new Random(5);
            for (int i = 0; i < 5000; i++)
            {
                double x = (r.NextDouble() - 0.5) * Math.Pow(10, r.Next(-20, 60)), y = (r.NextDouble() - 0.5) * Math.Pow(10, r.Next(-20, 60));
                Assert.AreEqual(x + y, ((BigNum)x + y).ToDouble(), Math.Max(Math.Abs(x), Math.Abs(y)) * 1e-14);
                Assert.AreEqual(x * y, ((BigNum)x * y).ToDouble(), Math.Abs(x * y) * 1e-13);
                Assert.AreEqual(x.CompareTo(y), ((BigNum)x).CompareTo(y));
            }
        }

        [TestCase("9.5e2", "950")] [TestCase("1.2345e3", "1.23K")] [TestCase("4.56e7", "45.6M")] [TestCase("9.999e5", "999K")] [TestCase("1e15", "1.00aa")] [TestCase("1e18", "1.00ab")] [TestCase("1.5e3000", "1.50e3000")] [TestCase("5e-1", "0.5")]
        public void Format(string v, string expected) => Assert.AreEqual(expected, BigNum.Parse(v).Format());

        [TestCase("")] [TestCase("abc")] [TestCase("1e")] [TestCase("NaN")] [TestCase("1e99999999999999999999")]
        public void Parse_RejectsBadText(string s) => Assert.IsFalse(BigNum.TryParse(s, out _));
    }

    public class GrowthTests
    {
        private static GrowthDef Def() => new GrowthDef
        {
            Stats = { ["attack"] = 5, ["income"] = 1, ["income_per_click"] = 1 },
            Upgrades =
            {
                new UpgradeDef { Id = "power", CostBase = 10, CostGrowth = 1.15, Effects = { new EffectDef { Stat = "attack", Value = 5 } } },
                new UpgradeDef { Id = "gem", CostBase = 100, CostGrowth = 2, MaxLevel = 3, Unlock = new UnlockDef { Stage = 2 }, Effects = { new EffectDef { Stat = "power", Op = "mult", Value = 1.5 } } },
            },
            Stages = new StagesDef { HpBase = 10, Enemies = 2, BossEvery = 3 },
            Prestige = new PrestigeDef { Divisor = 100 },
        };

        [Test] public void Buy_SpendsAndChangesStats()
        {
            var g = new GrowthGame(Def()); Assert.IsFalse(g.TryBuy("power"));
            g.Gain(10); Assert.IsTrue(g.TryBuy("power")); Assert.IsTrue(g.Money.IsZero);
            Assert.AreEqual(10, g.Stat("attack").ToDouble(), 1e-9); Assert.AreEqual(11.5, g.Cost("power").ToDouble(), 1e-9);
        }

        [Test] public void BulkCost_EqualsSumOfSingles()
        {
            var u = Def().Upgrades[0]; double sum = 0;
            for (int i = 4; i < 29; i++) sum += GrowthMath.UpgradeCost(u, i).ToDouble();
            Assert.AreEqual(sum, GrowthMath.UpgradeCost(u, 4, 25).ToDouble(), sum * 1e-12);
        }

        [Test] public void MaxAffordable_IsExact()
        {
            var g = new GrowthGame(Def()); g.Gain(5000); int n = g.MaxAffordable("power");
            Assert.IsTrue(g.CanBuy("power", n)); Assert.IsFalse(g.CanBuy("power", n + 1)); Assert.Greater(n, 5);
        }

        [Test] public void Locks_MaxLevel_Stages()
        {
            var g = new GrowthGame(Def()); g.Gain(1e6); Assert.IsFalse(g.CanBuy("gem"));
            g.EnemyKilled(); Assert.AreEqual(1, g.Stage); g.EnemyKilled(); Assert.AreEqual(2, g.Stage);
            Assert.IsTrue(g.TryBuy("gem", 3)); Assert.IsFalse(g.CanBuy("gem"));
            g.EnemyKilled(); g.EnemyKilled(); Assert.IsTrue(GrowthMath.IsBoss(g.Def.Stages, g.Stage)); g.EnemyKilled(); Assert.AreEqual(4, g.Stage);
            g.BossFailed(); Assert.AreEqual(3, g.Stage);
        }

        [Test] public void Offline_CapsAndIgnoresClockMovedBack()
        {
            var g = new GrowthGame(Def()); var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc); g.Gain(50); g.TryBuy("power", 2);
            var s = g.Save(t);
            BigNum At(double hours) => new GrowthGame(Def()).Load(s, t.AddHours(hours));
            Assert.IsTrue(At(-5).IsZero);
            Assert.AreEqual(g.IdleRate().ToDouble() * 0.5 * 3600, At(1).ToDouble(), 1e-6);
            Assert.AreEqual(At(8).ToDouble(), At(500).ToDouble(), 1e-6);
        }

        [Test] public void SaveLoad_RestoresEverything_AndSurvivesChangedData()
        {
            var g = new GrowthGame(Def()); g.Gain(1000); g.TryBuy("power", 3); g.EnemyKilled(); var t = DateTime.UtcNow; var s = g.Save(t);
            s.Levels["removed_upgrade"] = 9; s.Levels["gem"] = 99;
            var h = new GrowthGame(Def()); h.Load(s, t);
            Assert.AreEqual(g.Money, h.Money); Assert.AreEqual(3, h.Level("power")); Assert.AreEqual(3, h.Level("gem")); Assert.AreEqual(1, h.Kills);
        }

        [Test] public void Prestige_ResetsAndBoosts()
        {
            var g = new GrowthGame(Def()); Assert.IsFalse(g.TryPrestige()); g.Gain(10000); double before = g.Dps().ToDouble();
            Assert.IsTrue(g.TryPrestige()); Assert.AreEqual(10, g.PrestigePoints.ToDouble()); Assert.IsTrue(g.Money.IsZero);
            Assert.AreEqual(before * 1.2, g.Dps().ToDouble(), 1e-9);
        }

        [Test] public void RejectsBadData()
        {
            var d = Def(); d.Upgrades[0].Effects[0].Stat = "atack"; Assert.Throws<ArgumentException>(() => new GrowthGame(d));
        }

        [Test] public void LevelTrack_MultipleLevelsAtOnce()
        {
            var l = new LevelTrack(10, 2); int ups = 0; l.LeveledUp += _ => ups++; l.Add(35);
            Assert.AreEqual(3, l.Level); Assert.AreEqual(2, ups); Assert.AreEqual(5, l.Xp, 1e-9);
        }
    }
}
