using System;
using System.Collections;
using System.IO;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Signals;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    /// <summary>signals.json is what the studio compares with a delivered UI and sound package, so a played session has to match it exactly.</summary>
    public class SignalsPlayTests
    {
        private MemoryFiles _files;
        private ManualClock _clock;
        private IncrementalSession S => UnityEngine.Object.FindFirstObjectByType<IncrementalGame>().Session;

        [UnitySetUp] public IEnumerator Open()
        {
            _files = new MemoryFiles();
            _clock = new ManualClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            IncrementalGame.SaveFactory = () => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));
            IncrementalGame.Clock = _clock;
            GameSignals.Reset();
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; IncrementalGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); IncrementalGame.Clock = new SystemClock(); }

        private static IEnumerator Load() { SceneManager.LoadScene("Incremental"); yield return null; yield return null; }
        /// <summary>Like quitting the game: the closing scene writes its last save, so the clock may only move after it.</summary>
        private static IEnumerator Quit()
        {
            var old = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Blank" + Guid.NewGuid().ToString("N")));
            yield return SceneManager.UnloadSceneAsync(old);
        }
        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }

        /// <summary>Screens and sounds of other studios, when they are installed, have to show and play this session.</summary>
        private static void DeliveriesWork() { var p = SignalDeliveries.Problems(); Assert.IsEmpty(p, string.Join("\n", p)); }

        [UnityTest] public IEnumerator Session_MatchesSignalsJson()
        {
            using var log = new SignalRecorder();
            bool crits = S.Growth.Stat("crit_chance").Sign > 0;
            var stages = S.Growth.Def.Stages;
            string attack = S.Growth.Def.Upgrades.First(u => S.Growth.IsOpen(u.Unlock) && u.Effects.Any(e => e.Stat == "attack" || e.Stat == "power" || e.Stat == "attack_speed")).Id;

            Assert.IsFalse(GameSignals.Send("purchase_upgrade", "", attack), "too expensive");
            Assert.IsFalse(GameSignals.Send("purchase_upgrade", "", "no_such_upgrade"));
            S.Growth.Gain(1e12);
            GameSignals.Set("upgrade.amount", "max");
            Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", attack));
            Assert.Greater(S.Growth.Level(attack), 1, "'max' buys more than one");
            GameSignals.Set("upgrade.amount", "1");

            Time.timeScale = 20;
            yield return Until(() => log.Cues.Contains("combat.enemy.destroy") && (!crits || log.Cues.Contains("combat.hit.critical")), 20, "a kill and a critical hit");
            // to the next boss, which gets no time
            double? limit = stages.BossTimeLimitS;
            stages.BossTimeLimitS = 0.0001;
            for (int guard = 0; !S.IsBoss && guard < 2000; guard++) S.Growth.EnemyKilled();
            yield return Until(() => log.Cues.Contains("combat.boss.escape") && log.Cues.Contains("combat.boss.appear"), 20, "a boss that escapes");
            stages.BossTimeLimitS = limit;
            // many strong hits: bosses drop a part sooner or later
            yield return null;
            DeliveriesWork();
            S.Growth.Gain(1e30);
            GameSignals.Set("upgrade.amount", "max");
            GameSignals.Send("purchase_upgrade", "", attack);
            yield return Until(() => log.Cues.Contains("reward.unlock"), 60, "a part from a boss");

            S.Bag.Add("lens_red");
            var part = S.Bag.Items.First(i => i.DefId == "lens_red");
            double damage = S.PulseDamage.ToDouble();
            Assert.IsFalse(GameSignals.Send("equip"), "nothing is selected");
            Assert.IsTrue(GameSignals.Send("select_item", "", part.InstanceId));
            yield return null; yield return null;
            Assert.AreEqual(S.Catalog["lens_red"].Name, GameSignals.Text("selected.name"));
            Assert.IsTrue(GameSignals.Send("equip"));
            Assert.Greater(S.PulseDamage.ToDouble(), damage);
            yield return null; yield return null;
            Assert.AreEqual(S.PulseDamage.ToDouble(), GameSignals.Number("laser.power"), S.PulseDamage.ToDouble() * 1e-9);

            if (S.Growth.Def.Prestige != null)
            {
                Assert.IsTrue(GameSignals.Send("prestige"));
                Assert.AreEqual(1, S.Growth.Stage);
            }

            var income = S.Growth.Def.Upgrades.First(u => S.Growth.IsOpen(u.Unlock) && u.Effects.Any(e => e.Stat == "income"));
            GameSignals.Set("upgrade.amount", "1");
            S.Growth.Gain(S.Growth.Cost(income.Id));
            Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", income.Id));
            yield return Quit();
            _clock.Advance(TimeSpan.FromHours(2));
            Time.timeScale = 1;
            yield return Load();
            Assert.AreEqual(7200, GameSignals.Number("offline.seconds"), 1);
            Assert.AreEqual(S.OfflineReward.ToDouble(), GameSignals.Number("offline.gold"));
            Assert.IsTrue(GameSignals.Send("claim_offline"));

            yield return null;
            DeliveriesWork();
            var m = SignalManifest.Read(File.ReadAllText(Application.dataPath + "/Game/Data/signals.json"));
            var wrong = log.Differences(m).Where(d => !(d.Contains("critical") && !crits) && !(d.Contains("reward.prestige") && S.Growth.Def.Prestige == null)).ToList();       // a balance file may leave these out
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }
    }
}
