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
        private ArenaGame _g;
        private PlayerActor P => _g.Player;

        [UnitySetUp] public IEnumerator Open()
        {
            GameSignals.Reset();
            SceneManager.LoadScene("Action3D");
            yield return null; yield return null;
            _g = UnityEngine.Object.FindFirstObjectByType<ArenaGame>();
            yield return Until(() => P.Body.Grounded, 3, "landing");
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
            Assert.IsFalse(GameSignals.Send("use_skill", "skills.x"), "unknown skill");
            Assert.IsTrue(GameSignals.Send("use_skill", "skills.r"));
            Assert.IsTrue(GameSignals.Send("use_skill", "skills.e"));
            yield return Until(() => log.Cues.Contains("combat.player.hurt"), 20, "an enemy hits");
            yield return Until(() => GameSignals.Number("player.hp") < GameSignals.Number("player.hp_max"), 1, "the health on the screen follows");       // values are sent a few times a second, not in the frame of the hit
            yield return Until(() =>
            {
                P.Damageable.Health.MakeInvincible(1);
                var e = EnemyActor.Alive.FirstOrDefault();
                if (e != null && Vector3.Distance(P.transform.position, e.transform.position) > 2) { P.Body.Teleport(e.transform.position - e.transform.forward * 1.4f + Vector3.up * 0.1f); P.transform.rotation = Quaternion.LookRotation(e.transform.forward); }
                GameSignals.Send("use_skill", "skills.q");
                GameSignals.Send("use_skill", "skills.w");
                return log.Cues.Contains("combat.hit.critical") && log.Cues.Contains("combat.enemy.hit") && log.Cues.Contains("combat.magic.nova") && log.Cues.Contains("combat.enemy.destroy");
            }, 40, "hits, a critical hit, a skill and a kill");
            Time.timeScale = 6;
            yield return Until(() =>
            {
                P.Damageable.Health.MakeInvincible(10);
                foreach (var e in EnemyActor.Alive.ToArray()) e.Damageable.Take(new Hit { Damage = 9999, IgnoresInvincibility = true }, 1);
                return _g.State == ArenaState.Won;
            }, 40, "victory");
            yield return Until(() => log.Screens.Contains("result"), 5, "result screen");
            Assert.AreEqual("@result.victory", GameSignals.Text("result.title"));
            Time.timeScale = 1;
            yield return null;
            DeliveriesWork();
            Assert.IsTrue(GameSignals.Send("retry"));
            Assert.AreEqual(ArenaState.Fighting, _g.State);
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
