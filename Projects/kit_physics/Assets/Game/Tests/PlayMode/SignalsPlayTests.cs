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
        private MarbleGame G => UnityEngine.Object.FindFirstObjectByType<MarbleGame>();

        [UnitySetUp] public IEnumerator Open()
        {
            _files = new MemoryFiles();
            _clock = new ManualClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            MarbleGame.SaveFactory = () => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));
            MarbleGame.Clock = _clock;
            GameSignals.Reset();
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; MarbleGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); MarbleGame.Clock = new SystemClock(); }

        private static IEnumerator Load() { SceneManager.LoadScene("Marbles"); yield return null; yield return null; }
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
            Time.timeScale = 6;
            Assert.IsFalse(GameSignals.Send("purchase_upgrade", "", "value"), "too expensive");
            G.Growth.Gain(1e7);
            GameSignals.Set("upgrade.amount", "max");
            Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", "gold"));
            GameSignals.Set("upgrade.amount", "10");
            Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", "value"));
            Assert.AreEqual(10, G.Growth.Level("value"));
            yield return Until(() => { G.Drop(UnityEngine.Random.Range(-1f, 1f)); return log.Cues.Contains("reward.jackpot") && log.Cues.Contains("reward.currency.gain") && GameSignals.Number("wallet.gold_rate") > 0; }, 40, "a golden and a plain marble in a bin");
            GameSignals.Set("upgrade.amount", "1");
            yield return null;
            DeliveriesWork();
            yield return Quit();
            _clock.Advance(TimeSpan.FromMinutes(30));
            yield return Load();
            Assert.AreEqual(1800, GameSignals.Number("offline.seconds"), 1);
            // This kit's own balance pays nothing while away; a design with income does, and then the screen opens.
            bool pays = G.OfflineReward.Sign > 0;
            Assert.AreEqual(pays, log.Screens.Contains("offline_reward"));
            Assert.IsTrue(GameSignals.Send("claim_offline"));
            yield return null;
            DeliveriesWork();
            var m = SignalManifest.Read(File.ReadAllText(Application.dataPath + "/Game/Data/signals.json"));
            var wrong = log.Differences(m).Where(d => pays || !d.Contains("offline_reward")).ToList();
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }
    }
}
