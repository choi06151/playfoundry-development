using System;
using System.Collections;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Signals;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    public class MarblePlayTests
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
            Time.timeScale = 4;
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; MarbleGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); MarbleGame.Clock = new SystemClock(); }

        private static IEnumerator Load() { SceneManager.LoadScene("Marbles"); yield return null; yield return null; }
        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }
        /// <summary>The button of the placeholder HUD, or what a button of UI Studio sends when its screens replace the HUD.</summary>
        private static void Buy(string id)
        {
            if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", id));
            else UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None).First(b => b.name == id).onClick.Invoke();
        }

        [UnityTest] public IEnumerator Drop_HitsPegs_PaysAndReturnsToThePool()
        {
            foreach (float x in new[] { -1f, -0.5f, 0, 0.5f, 1 }) Assert.IsNotNull(G.Drop(x));
            yield return Until(() => G.Growth.Money.ToDouble() > 0, 10, "first reward");
            yield return Until(() => G.Live == 0, 30, "all marbles finished");
            Assert.GreaterOrEqual(G.Growth.Money.ToDouble(), 5 * 2, "several hits or bins per marble");
            int created = G.Created;
            G.Drop(); Assert.AreEqual(created, G.Created, "a returned marble was used again");
        }

        [UnityTest] public IEnumerator Marbles_AreLimited()
        {
            for (int i = 0; i < G.MaxMarbles; i++) G.Drop();
            Assert.IsNull(G.Drop()); Assert.AreEqual(G.MaxMarbles, G.Live);
            yield return null;
        }

        [UnityTest] public IEnumerator Upgrades_Automate_AndRaiseValue()
        {
            G.Growth.Gain(100000);
            yield return new WaitForSecondsRealtime(0.3f);
            double value = G.Growth.ClickIncome.ToDouble();
            Buy("value");
            Assert.Greater(G.Growth.ClickIncome.ToDouble(), value);
            Assert.AreEqual(0, G.Live);
            Buy("auto");
            yield return Until(() => G.Live > 0, 10, "automatic drop");
        }

        [UnityTest] public IEnumerator Restart_KeepsMoneyAndUpgrades()
        {
            G.Growth.Gain(1000); Assert.IsTrue(G.Growth.TryBuy("value"));
            double money = G.Growth.Money.ToDouble();
            G.Save();
            _clock.Advance(TimeSpan.FromMinutes(5));
            yield return Load();
            Assert.AreEqual(1, G.Growth.Level("value")); Assert.GreaterOrEqual(G.Growth.Money.ToDouble(), money);
        }
    }
}
