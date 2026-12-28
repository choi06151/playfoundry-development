using System;
using System.Collections;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Progression;
using AIGameStudio.Signals;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    /// <summary>Plays the real scene. Time is sped up; the player's own save is never touched.</summary>
    public class IncrementalPlayTests
    {
        private MemoryFiles _files;
        private ManualClock _clock;
        private IncrementalSession S => UnityEngine.Object.FindFirstObjectByType<IncrementalGame>().Session;

        private SaveStore<SaveData> Store() => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));

        [UnitySetUp] public IEnumerator Open()
        {
            _files = new MemoryFiles();
            _clock = new ManualClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            IncrementalGame.SaveFactory = Store;
            IncrementalGame.Clock = _clock;
            Time.timeScale = 20;
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; IncrementalGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); IncrementalGame.Clock = new SystemClock(); }

        private static IEnumerator Load() { SceneManager.LoadScene("Incremental"); yield return null; yield return null; }
        /// <summary>Like quitting the game: the scene is destroyed and writes its last save.</summary>
        private static IEnumerator Quit()
        {
            var old = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Blank" + Guid.NewGuid().ToString("N")));
            yield return SceneManager.UnloadSceneAsync(old);
        }
        private static IEnumerator Until(Func<bool> done, float realSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + realSeconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }

        // The balance file may be replaced by one of Design Studio, so tests look upgrades up by effect, not by id.
        private UpgradeDef Buyable(params string[] stats) => S.Growth.Def.Upgrades.First(u => S.Growth.IsOpen(u.Unlock) && u.Effects.Any(e => stats.Contains(e.Stat)));

        [UnityTest] public IEnumerator Laser_KillsEnemies_AndStagesAdvance()
        {
            yield return Until(() => S.Growth.Stage >= 2, 20, "stage 2");
            Assert.Greater(S.Growth.Earned.ToDouble(), 0);
        }

        [UnityTest] public IEnumerator BuyButton_SpendsMoney_AndRaisesDamage()
        {
            var up = Buyable("attack", "power", "attack_speed");
            S.Growth.Gain(S.Growth.Cost(up.Id, 1));
            double before = S.PulseDamage.ToDouble() * S.PulsesPerSecond;
            yield return new WaitForSecondsRealtime(0.3f);
            if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("purchase_upgrade", "", up.Id));        // screens of UI Studio replace the placeholder HUD; their buttons send this
            else
            {
                var button = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None).First(b => b.GetComponentInChildren<Text>() is Text t && t.text.StartsWith(up.Name));
                Assert.IsTrue(button.interactable);
                button.onClick.Invoke();
            }
            Assert.AreEqual(1, S.Growth.Level(up.Id)); Assert.Greater(S.PulseDamage.ToDouble() * S.PulsesPerSecond, before);
        }

        [UnityTest] public IEnumerator Restart_RestoresProgress_AndPaysOfflineIncomeOnce()
        {
            var up = Buyable("income"); S.Growth.Gain(S.Growth.Cost(up.Id, 5) * 2); Assert.IsTrue(S.Growth.TryBuy(up.Id, 5)); double perSecond = S.Growth.PassiveIncome.ToDouble(); Assert.Greater(perSecond, 0);
            S.Bag.Add("lens_red"); Assert.AreEqual("lens_red", S.MountFirstFitting());
            double damage = S.PulseDamage.ToDouble(), money = S.Growth.Money.ToDouble();
            yield return Quit();
            _clock.Advance(TimeSpan.FromHours(2));
            yield return Load();
            Assert.AreEqual(LoadStatus.Ok, S.LoadStatus); Assert.AreEqual(5, S.Growth.Level(up.Id)); Assert.AreEqual(damage, S.PulseDamage.ToDouble(), 1e-6);
            var off = S.Growth.Def.Offline; Assert.Greater(S.OfflineReward.ToDouble(), perSecond * off.Rate * Math.Min(7200, off.CapHours * 3600) * 0.99); Assert.Greater(S.Growth.Money.ToDouble(), money);
            yield return Load();
            Assert.IsTrue(S.OfflineReward.IsZero, "a second start at the same time must not pay again");
        }

        [UnityTest] public IEnumerator DamagedSave_StartsFromBackup()
        {
            S.Growth.Gain(100); S.Save(); S.Save();
            yield return Quit();
            _files.Files["main.save"] = "broken";
            yield return Load();
            Assert.AreEqual(LoadStatus.RecoveredFromBackup, S.LoadStatus);
            Assert.GreaterOrEqual(S.Growth.Money.ToDouble(), 100);
        }

        [UnityTest] public IEnumerator Boss_TimesOut_AndSendsThePlayerBack()
        {
            int failed = 0; S.BossFailed += () => failed++;
            var stages = S.Growth.Def.Stages; stages.BossTimeLimitS = 0.5;
            for (int guard = 0; S.Growth.Stage < stages.BossEvery - 1 && guard < 1000; guard++) S.Growth.EnemyKilled();
            while (S.Growth.Kills < stages.Enemies - 1) S.Growth.EnemyKilled();
            yield return Until(() => failed > 0, 15, "boss timeout");            // the last enemy dies to the laser, then the boss appears
            Assert.AreEqual(stages.BossEvery - 1, S.Growth.Stage);
        }
    }
}
