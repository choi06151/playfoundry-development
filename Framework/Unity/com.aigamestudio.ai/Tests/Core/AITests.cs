using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;
using NUnit.Framework;

namespace AIGameStudio.AI.Tests
{
    public class AITests
    {
        [Test] public void Utility_HighestWins_WithInertia()
        {
            float a = 0.5f, b = 0.4f; var u = new UtilitySelector<string>(0.1f).Add("a", () => a).Add("b", () => b).Add("no", () => 0).Add("nan", () => float.NaN);
            Assert.AreEqual("a", u.Decide()); b = 0.55f; Assert.AreEqual("a", u.Decide()); b = 0.7f; Assert.AreEqual("b", u.Decide());
            a = b = 0; Assert.AreEqual("b", u.Decide());
        }

        [Test] public void Think_IsSpreadAndLimited()
        {
            var s = new ThinkScheduler { MaxPerTick = 10 }; int total = 0; for (int i = 0; i < 100; i++) s.Add(() => total++, 0.5f);
            int max = 0; for (int i = 0; i < 60; i++) max = Math.Max(max, s.Tick(1 / 60f)); Assert.LessOrEqual(max, 10); Assert.That(total, Is.InRange(150, 220));
        }

        private static WaveDef Def() => new WaveDef { BudgetBase = 4, BudgetGrowth = 1.5, SpawnInterval = 0.1f, RestSeconds = 1, Waves = 3, Enemies = { new EnemyEntry { Id = "small" }, new EnemyEntry { Id = "big", Threat = 3, FromWave = 2, MaxPerWave = 1 } } };

        [Test] public void Waves_RunToTheEnd_Deterministic()
        {
            List<string> Play()
            {
                var log = new List<string>(); int alive = 0; var w = new WaveDirector(Def(), new Rng(9)); w.Spawn += id => { log.Add(id); alive++; }; w.WaveCleared += n => log.Add("clear" + n);
                for (int i = 0; i < 2000 && !w.Finished; i++) { w.Tick(0.05f); while (alive > 0) { alive--; w.Died(); } }
                Assert.IsTrue(w.Finished); return log;
            }
            var a = Play(); CollectionAssert.AreEqual(a, Play()); Assert.AreEqual(4, a.IndexOf("clear1")); Assert.IsFalse(a.Take(4).Contains("big")); Assert.LessOrEqual(a.Count(x => x == "big"), 2);
        }

        [Test] public void Waves_RespectMaxAlive_AndNeverEmpty()
        {
            var d = Def(); d.BudgetBase = 100; d.MaxAlive = 5; var w = new WaveDirector(d, new Rng(1)); for (int i = 0; i < 200; i++) w.Tick(0.1f); Assert.AreEqual(5, w.Alive);
            d.BudgetBase = 0.01; Assert.AreEqual(1, new WaveDirector(d, new Rng(1)).Compose(1, new Rng(1)).Count);
            Assert.Throws<InvalidOperationException>(() => new WaveDirector(Def(), new Rng(1)).Died());
        }

        [Test] public void Difficulty_StaysInBounds()
        {
            var d = new DifficultyDirector(); for (int i = 0; i < 100; i++) d.WaveEnded(1); Assert.AreEqual(0.7, d.Value, 1e-9); for (int i = 0; i < 100; i++) d.WaveEnded(0); Assert.AreEqual(1.5, d.Value, 1e-9);
        }
    }
}
