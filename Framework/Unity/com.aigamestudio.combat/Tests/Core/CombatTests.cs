using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;
using NUnit.Framework;

namespace AIGameStudio.Combat.Tests
{
    public class CombatTests
    {
        [Test] public void Health_ShieldFirst_ThenHealth_ThenDeathOnce()
        {
            var h = new Health(100); int died = 0; h.Died += () => died++; h.AddShield(30);
            var r = h.Take(new Hit { Damage = 50 }); Assert.AreEqual(30, r.ToShield); Assert.AreEqual(20, r.ToHealth); Assert.AreEqual(80, h.Current);
            Assert.AreEqual(HitOutcome.Killed, h.Take(new Hit { Damage = 999 }).Outcome); Assert.AreEqual(HitOutcome.Ignored, h.Take(new Hit { Damage = 1 }).Outcome);
            Assert.AreEqual(1, died); Assert.AreEqual(0, h.Heal(10)); h.Revive(0.5); Assert.AreEqual(50, h.Current);
        }

        [Test] public void Health_InvincibilityFrames()
        {
            var h = new Health(100, 0.5f); h.Take(new Hit { Damage = 10 }); Assert.IsFalse(h.Take(new Hit { Damage = 10 }).Landed);
            Assert.IsTrue(h.Take(new Hit { Damage = 10, IgnoresInvincibility = true }).Landed); h.Tick(0.5f); Assert.IsTrue(h.Take(new Hit { Damage = 10 }).Landed); Assert.AreEqual(70, h.Current);
            h.Tick(1); h.Guarding = true; Assert.AreEqual(HitOutcome.Blocked, h.Take(new Hit { Damage = 10 }).Outcome);
        }

        [Test] public void Health_RejectsNaNAndNegative()
        {
            var h = new Health(10); Assert.AreEqual(HitOutcome.Ignored, h.Take(new Hit { Damage = double.NaN }).Outcome); Assert.AreEqual(HitOutcome.Ignored, h.Take(new Hit { Damage = -5 }).Outcome); Assert.AreEqual(10, h.Current);
        }

        [Test] public void Damage_AverageMatchesExpected()
        {
            var r = new Rng(3); double sum = 0; const int n = 200000;
            for (int i = 0; i < n; i++) sum += DamageFormula.Roll(r, 20, 1.5, 0.25, 2, 50).Damage;
            Assert.AreEqual(DamageFormula.Expected(20, 1.5, 0.25, 2, 50), sum / n, 0.1);
            Assert.AreEqual(0, DamageFormula.Roll(r, 10, element: "fire", resistance: new Dictionary<string, double> { ["fire"] = 1 }).Damage);
        }

        [Test] public void Status_DamageOverTime_TotalIsIndependentOfFrameRate()
        {
            foreach (float dt in new[] { 1f / 144, 1f / 30, 0.25f })
            {
                var h = new Health(100, 1f); var c = new StatusController(null, h);
                c.Apply(new StatusDef { Id = "burn", Duration = 2, DamagePerSecond = 10, TickInterval = 0.5f });
                for (float t = 0; t < 2.5f; t += dt) c.Tick(dt);
                Assert.AreEqual(80, h.Current, 1e-6, $"dt {dt}"); Assert.AreEqual(0, c.Stacks("burn"));
            }
        }

        [Test] public void Status_StacksModifiers_AndRestores()
        {
            var s = new StatSheet().Base("speed", 10); var c = new StatusController(s, null);
            var slow = new StatusDef { Id = "slow", Rule = StackRule.Stack, MaxStacks = 2, Duration = 1, Modifiers = { new StatModifier("speed", ModOp.Percent, -0.2) } };
            c.Apply(slow); c.Apply(slow); c.Apply(slow); Assert.AreEqual(6, s["speed"], 1e-9); c.Tick(1.1f); Assert.AreEqual(10, s["speed"], 1e-9);
        }

        [Test] public void Status_TargetDiesFromDot_WhileListenerClears()
        {
            var h = new Health(5); var c = new StatusController(null, h); h.Died += c.Clear;
            c.Apply(new StatusDef { Id = "a", DamagePerSecond = 100 }); c.Apply(new StatusDef { Id = "b", DamagePerSecond = 100 });
            Assert.DoesNotThrow(() => c.Tick(1)); Assert.IsTrue(h.Dead);
        }

        [Test] public void Skill_PhasesCostAndCooldown()
        {
            var k = new SkillRunner(new[] { new SkillDef { SkillId = "slash", Cooldown = 1, ResourceCost = 5, Windup = 0.2f, Active = 0.1f, Recovery = 0.2f } }, 8);
            int hits = 0; k.Activated += _ => hits++;
            Assert.IsTrue(k.TryUse("slash")); Assert.AreEqual(0, hits); Assert.AreEqual(SkillRefusal.Busy, k.Check("slash"));
            k.Tick(0.25f); Assert.AreEqual(1, hits); k.Tick(0.3f); Assert.AreEqual(SkillPhase.None, k.Phase); Assert.AreEqual(SkillRefusal.Cooldown, k.Check("slash"));
            k.Tick(1); Assert.AreEqual(SkillRefusal.Resource, k.Check("slash")); Assert.AreEqual(SkillRefusal.Unknown, k.Check("x"));
        }

        [Test] public void Combo_ResetsAfterWindow()
        {
            var c = new ComboCounter(3, 0.5f); Assert.AreEqual(0, c.Next()); Assert.AreEqual(1, c.Next()); Assert.AreEqual(2, c.Next()); Assert.AreEqual(0, c.Next());
            c.Tick(0.6f); Assert.AreEqual(0, c.Next());
        }

        private static BossDef Boss() => new BossDef
        {
            Id = "b", MaxHealth = 100, Phases =
            {
                new PhaseDef { Id = "p1", Patterns = { new PatternDef { Id = "a" }, new PatternDef { Id = "b" }, new PatternDef { Id = "far", MinRange = 10 } } },
                new PhaseDef { Id = "p2", AtHealth = 0.5, Speed = 2, Patterns = { new PatternDef { Id = "c" } } },
            }
        };

        [Test] public void Boss_NoRepeat_TelegraphBeforeAttack_PhaseChange()
        {
            var h = new Health(100); var b = new BossBrain(Boss(), h, new Rng(1)); var log = new List<string>();
            b.TelegraphStarted += (p, _) => log.Add("t:" + p.Id); b.AttackStarted += (p, _) => log.Add("a:" + p.Id); b.PhaseStarted += p => log.Add("phase:" + p.Id);
            for (int i = 0; i < 1000; i++) b.Tick(0.02f);
            var a = log.Where(x => x.StartsWith("a:")).ToList(); Assert.Greater(a.Count, 5); Assert.IsFalse(a.Contains("a:far"));
            for (int i = 1; i < a.Count; i++) Assert.AreNotEqual(a[i - 1], a[i]);
            for (int i = 0; i < log.Count; i++) if (log[i].StartsWith("a:")) Assert.AreEqual("t:" + log[i].Substring(2), log[i - 1]);
            h.Take(new Hit { Damage = 60 }); log.Clear(); for (int i = 0; i < 500; i++) b.Tick(0.02f);
            Assert.AreEqual(1, log.Count(x => x == "phase:p2")); Assert.AreEqual("a:c", log.Last(x => x.StartsWith("a:")));
            h.Take(new Hit { Damage = 999 }); b.Tick(0.02f); Assert.AreEqual(BossStep.Dead, b.Step);
        }

        [Test] public void Boss_ValidationNamesTheProblem()
        {
            var d = Boss(); d.Phases[1].Patterns[0].Telegraph = 0.4f; d.Phases[1].AtHealth = 1;
            var e = d.Validate(); Assert.AreEqual(2, e.Count); StringAssert.Contains("p2/c", e[1]);
        }
    }
}
