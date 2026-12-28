using System;
using System.Collections;
using System.IO;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Signals;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    /// <summary>signals.json is what the studio compares with a delivered UI and sound package, so a played session has to match it exactly.</summary>
    public class SignalsPlayTests
    {
        private ActionGame _g;
        private PlayerActor P => _g.Player;

        [UnitySetUp] public IEnumerator Open()
        {
            GameSignals.Reset();
            SceneManager.LoadScene("Action2D");
            yield return null; yield return null;
            _g = UnityEngine.Object.FindFirstObjectByType<ActionGame>();
        }
        [TearDown] public void Reset() => Time.timeScale = 1;

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { if (Time.realtimeSinceStartup >= end) Assert.Fail("timed out: " + what); yield return null; }
        }

        /// <summary>Screens and sounds of other studios, when they are installed, have to show and play this session.</summary>
        private static void DeliveriesWork() { var p = SignalDeliveries.Problems(); Assert.IsEmpty(p, string.Join("\n", p)); }

        [UnityTest] public IEnumerator Session_MatchesSignalsJson()
        {
            using var log = new SignalRecorder();
            yield return Until(() => P.Body.Grounded, 3, "landing");
            Assert.IsFalse(GameSignals.Send("use_skill", "skills.r"), "this game has three actions");
            Assert.IsTrue(GameSignals.Send("use_skill", "skills.w"));
            yield return Until(() => log.Cues.Contains("movement.jump"), 2, "a jump");                            // a dash in the same frame would outlast the buffered jump
            Assert.IsTrue(GameSignals.Send("use_skill", "skills.e"));
            yield return Until(() => P.Body.Grounded && log.Cues.Contains("movement.land"), 3, "landing after a jump");
            var e = _g.Enemies[0];
            yield return Until(() => { P.Body.Teleport((Vector2)e.transform.position + Vector2.left * 1.2f); return log.Cues.Contains("combat.player.hurt"); }, 20, "an enemy hits");
            // stand in an attack while dashing: the perfect dodge
            yield return Until(() =>
            {
                if (P.Damageable.Health.Fraction < 0.5) P.Damageable.Health.Heal(1000);
                if (!P.Body.Motor.Dashing) P.Body.Teleport((Vector2)e.transform.position + Vector2.left * 0.9f);
                if (e.CurrentState == "Windup" || e.CurrentState == "Strike") P.Body.Motor.TryDash(1);
                return log.Cues.Contains("movement.dodge");
            }, 40, "a dodge");
            yield return Until(() =>
            {
                P.Damageable.Health.MakeInvincible(1);
                var boss = _g.Boss.transform.position;
                P.Body.Teleport(new Vector2(boss.x - 1.4f, P.transform.position.y));
                if (P.Body.Motor.Facing < 0) P.Body.Motor.TryDash(1);
                GameSignals.Send("use_skill", "skills.q");
                return log.Cues.Contains("combat.hit.critical") && log.Cues.Contains("combat.enemy.hit") && log.Cues.Contains("combat.boss.attack");
            }, 40, "a combo on the boss");
            var h = _g.Boss.Damageable.Health;
            h.Take(new Hit { Damage = h.Max * 0.6 });
            yield return Until(() => { P.Damageable.Health.MakeInvincible(1); return log.Cues.Contains("combat.boss.phase"); }, 15, "second phase");
            h.Take(new Hit { Damage = h.Max });
            yield return Until(() => log.Screens.Contains("result"), 5, "result screen");
            Assert.AreEqual("@result.victory", GameSignals.Text("result.title")); Assert.AreEqual(0, GameSignals.Number("boss.hp01", 1));
            yield return null;
            DeliveriesWork();
            Assert.IsTrue(GameSignals.Send("retry"));
            Assert.AreEqual(FightState.Fighting, _g.State);
            P.Damageable.Take(new Hit { Damage = 9999, IgnoresInvincibility = true }, 2);
            yield return Until(() => GameSignals.Text("result.title") == "@result.defeat", 5, "defeat");
            Assert.IsTrue(GameSignals.Send("continue"));
            yield return null;
            DeliveriesWork();
            var wrong = log.Differences(SignalManifest.Read(File.ReadAllText(Application.dataPath + "/Game/Data/signals.json")));
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }
    }
}
