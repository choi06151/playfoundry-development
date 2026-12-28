using System;
using System.Collections;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Progression;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Game.Tests
{
    /// <summary>
    /// Research achievements. The scene's own clock is stopped (timeScale 0) and the session is ticked by hand.
    /// Kills come from real laser combat, purchases and claims from the HUD buttons.
    /// </summary>
    public class Feature_Milestones_Tests
    {
        // From the specification.
        private const string Kill50 = "kill_50", Stage5 = "stage_5", Buy20 = "buy_20";
        private const int KillTarget = 50, StageTarget = 5, BuyTarget = 20;
        private const double KillPrize = 200, StagePrize = 300, BuyPrize = 500;
        private const float Dt = 0.05f;

        private MemoryFiles _files;
        private ManualClock _clock;
        private IncrementalSession S => Object.FindFirstObjectByType<IncrementalGame>().Session;
        private Transform Hud => Object.FindFirstObjectByType<IncrementalHud>().transform;
        private double Money => S.Growth.Money.ToDouble();

        private static SaveData Read(string text) => JsonConvert.DeserializeObject<SaveData>(text);
        private SaveStore<SaveData> Store() => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), Read);

        [UnitySetUp] public IEnumerator Open()
        {
            _files = new MemoryFiles();
            _clock = new ManualClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            IncrementalGame.SaveFactory = Store;
            IncrementalGame.Clock = _clock;
            Time.timeScale = 0;
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; IncrementalGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); IncrementalGame.Clock = new SystemClock(); }

        private static IEnumerator Load()
        {
            SceneManager.LoadScene("Incremental");
            yield return null;
            yield return null;
            yield return Until(() =>
            {
                var game = Object.FindFirstObjectByType<IncrementalGame>();
                var hud = Object.FindFirstObjectByType<IncrementalHud>();
                return game != null && game.Session != null && hud != null && hud.transform.Find("Canvas/Achievements") != null;
            }, 30, "the Incremental scene with its session and the achievement list");
        }

        private static IEnumerator Quit()
        {
            var old = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Blank" + Guid.NewGuid().ToString("N")));
            var unload = SceneManager.UnloadSceneAsync(old);
            yield return Until(() => unload.isDone, 30, "the scene to unload");
        }

        private IEnumerator Restart(double minutesAway = 5)
        {
            S.Save();
            yield return Quit();
            _clock.Advance(TimeSpan.FromMinutes(minutesAway));
            yield return Load();
            Assert.AreEqual(LoadStatus.Ok, S.LoadStatus);
        }

        private static IEnumerator Until(Func<bool> done, float realSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + realSeconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }

        /// <summary>Ticks the session until the laser has killed this many more enemies.</summary>
        private void KillByLaser(int count)
        {
            var s = S;
            int kills = 0;
            Action died = () => kills++;
            s.EnemyDied += died;
            for (int i = 0; kills < count; i++)
            {
                Assert.Less(i, 200000, "timed out: " + count + " enemies killed by the laser, got " + kills);
                s.Tick(Dt);
            }
            s.EnemyDied -= died;
        }

        private AchievementDef Def(string id) => S.Achievements.All.Single(a => a.Id == id);
        private long Progress(string id) => S.Achievements.Progress(Def(id));
        private AchievementStatus Status(string id) => S.Achievements.Status(id);

        private Button FindButton(string panel, string labelStart) =>
            Hud.Find(panel).GetComponentsInChildren<Button>()
                .FirstOrDefault(b => b.GetComponentInChildren<Text>() is Text t && t.text.StartsWith(labelStart));

        private Button Entry(string id) => FindButton("Canvas/Achievements", Def(id).Name);
        private string EntryText(string id) => Entry(id).GetComponentInChildren<Text>().text;

        /// <summary>The words of an entry without its name and numbers: the state.</summary>
        private string StateWords(string id) =>
            new string(EntryText(id).Replace(Def(id).Name, "").Where(c => char.IsLetter(c) || c == ' ').ToArray()).Trim();

        /// <summary>Waits until the list shows the entry and its button has the wanted state.</summary>
        private IEnumerator Shown(string id, bool clickable) =>
            Until(() => Entry(id) != null && Entry(id).interactable == clickable, 5,
                  "the entry of " + id + " to be listed with a " + (clickable ? "clickable" : "disabled") + " button");

        /// <summary>A mouse click as uGUI delivers it: a disabled button ignores it.</summary>
        private static void Click(Button button) =>
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);

        private UpgradeDef Upgrade(string stat) => S.Growth.Def.Upgrades.First(u => S.Growth.IsOpen(u.Unlock) && u.Effects.Any(e => e.Stat == stat));

        private void Buy(string stat, int count)
        {
            var up = Upgrade(stat);
            S.Growth.Gain(S.Growth.Cost(up.Id, count));
            S.Growth.Gain(1);                                     // cover rounding
            Assert.IsTrue(S.Growth.TryBuy(up.Id, count), "could not buy " + count + " of " + up.Id);
        }

        [UnityTest] public IEnumerator Data_ListHoldsTheThreeAchievementsOfTheSpecification()
        {
            Assert.AreEqual(3, S.Achievements.All.Count);
            void Check(string id, AchievementMetric metric, int target, double reward)
            {
                var d = Def(id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(d.Name), id + " has no name");
                Assert.AreEqual(metric, d.Metric, id);
                Assert.AreEqual(target, d.Target, id);
                Assert.AreEqual(reward, d.Reward, id);
                Assert.AreEqual(AchievementStatus.InProgress, Status(id), id);
            }
            Check(Kill50, AchievementMetric.Kills, KillTarget, KillPrize);
            Check(Stage5, AchievementMetric.Stage, StageTarget, StagePrize);
            Check(Buy20, AchievementMetric.Upgrades, BuyTarget, BuyPrize);
            yield return Until(() => S.Achievements.All.All(a => FindButton("Canvas/Achievements", a.Name) != null), 5, "one list entry per achievement");
            Assert.AreEqual(3, Hud.Find("Canvas/Achievements").GetComponentsInChildren<Button>().Length);
        }

        [UnityTest] public IEnumerator Ms1_FiftiethKill_CompletesKill50_AndPaysOnlyTheKillReward()
        {
            KillByLaser(KillTarget - 1);
            Assert.AreEqual(AchievementStatus.InProgress, Status(Kill50));
            Assert.AreEqual(KillTarget - 1, Progress(Kill50));
            yield return Until(() => Entry(Kill50) != null && EntryText(Kill50).Replace(Def(Kill50).Name, "").Contains("49"), 5, "the list to show 49 kills");
            StringAssert.Contains("50", EntryText(Kill50).Replace(Def(Kill50).Name, ""), "the progress must show the target");
            Assert.IsFalse(Entry(Kill50).interactable, "the claim button must be disabled while in progress");
            string inProgress = StateWords(Kill50);

            var s = S;
            int kills = 0;
            s.EnemyDied += () => kills++;
            double before = 0, reward = 0;
            for (int i = 0; kills < 1; i++)
            {
                Assert.Less(i, 20000, "timed out: the 50th kill");
                before = Money;
                reward = s.Growth.KillReward.ToDouble();
                s.Tick(Dt);
            }

            Assert.AreEqual(AchievementStatus.Claimable, Status(Kill50));
            Assert.AreEqual(KillTarget, Progress(Kill50));
            Assert.Greater(reward, 0);
            Assert.AreEqual(reward, Money - before, 1e-6, "completing must not pay the achievement reward by itself");
            yield return Shown(Kill50, true);
            Assert.AreNotEqual(inProgress, StateWords(Kill50), "'in progress' and 'claim' must read differently");
        }

        [UnityTest] public IEnumerator Ms2_PressingClaimTwice_Pays200Once()
        {
            KillByLaser(KillTarget);
            yield return Shown(Kill50, true);
            string claimable = StateWords(Kill50);
            var button = Entry(Kill50);
            double before = Money;

            Click(button);
            Click(button);                                        // same frame: the list has not been redrawn yet
            Assert.AreEqual(before + KillPrize, Money, 1e-6);
            Assert.AreEqual(AchievementStatus.Claimed, Status(Kill50));

            yield return Shown(Kill50, false);
            Click(button);
            button.onClick.Invoke();                              // even if a click got through, nothing may be paid
            Assert.IsFalse(S.ClaimAchievement(Kill50));
            Assert.AreEqual(before + KillPrize, Money, 1e-6);
            yield return Until(() => StateWords(Kill50) != claimable, 5, "the 'claimed' label");
        }

        [UnityTest] public IEnumerator Ms3_AfterRestart_ClaimedStays_AndCannotBeClaimedAgain()
        {
            KillByLaser(KillTarget);
            yield return Shown(Kill50, true);
            double unclaimed = Money;
            Click(Entry(Kill50));
            Assert.AreEqual(unclaimed + KillPrize, Money, 1e-6);
            yield return Shown(Kill50, false);
            string claimed = StateWords(Kill50);
            Buy("attack", 7);
            Assert.AreEqual(7, Progress(Buy20));
            double money = Money;

            yield return Restart(0);                              // no time away, so no offline income is due

            Assert.AreEqual(AchievementStatus.Claimed, Status(Kill50));
            Assert.AreEqual(KillTarget, Progress(Kill50));
            Assert.AreEqual(AchievementStatus.Claimable, Status(Stage5), "completed but unclaimed must stay claimable");
            Assert.AreEqual(AchievementStatus.InProgress, Status(Buy20));
            Assert.AreEqual(7, Progress(Buy20), "progress must be saved");
            yield return Shown(Kill50, false);
            Assert.AreEqual(claimed, StateWords(Kill50));
            Assert.AreEqual(money, Money, 1e-6, "a restart with no time away must not pay anything");
            Click(Entry(Kill50));
            Entry(Kill50).onClick.Invoke();
            Assert.IsFalse(S.ClaimAchievement(Kill50));
            Assert.AreEqual(money, Money, 1e-6);

            Buy("attack", 1);
            Assert.AreEqual(8, Progress(Buy20), "levels owned before the restart must not be counted again");
        }

        [UnityTest] public IEnumerator Ms4_TwoPurchasesOfTen_CompleteBuy20()
        {
            var first = Upgrade("attack");
            var second = Upgrade("income");
            S.Growth.Gain(1000000);                               // shortcut: enough money for both purchases
            yield return Until(() => FindButton("Canvas/Upgrades", "Buy x1") != null, 5, "the bulk button");
            Click(FindButton("Canvas/Upgrades", "Buy x1"));
            Assert.IsNotNull(FindButton("Canvas/Upgrades", "Buy x10"), "the bulk button did not switch to x10");

            Button Row(UpgradeDef u) => FindButton("Canvas/Upgrades", u.Name + " ");
            bool Ready(UpgradeDef u) => Row(u) != null && Row(u).interactable && Row(u).GetComponentInChildren<Text>().text.Contains("x10");

            yield return Until(() => Ready(first), 5, "a clickable x10 button for " + first.Id);
            Click(Row(first));
            Assert.AreEqual(10, S.Growth.Level(first.Id));
            Assert.AreEqual(10, Progress(Buy20));
            Assert.AreEqual(AchievementStatus.InProgress, Status(Buy20));

            yield return Until(() => Ready(second), 5, "a clickable x10 button for " + second.Id);
            double before = Money;
            double cost = S.Growth.Cost(second.Id, 10).ToDouble();
            Click(Row(second));
            Assert.AreEqual(10, S.Growth.Level(second.Id));
            Assert.AreEqual(BuyTarget, Progress(Buy20));
            Assert.AreEqual(AchievementStatus.Claimable, Status(Buy20));
            Assert.AreEqual(before - cost, Money, 1e-6, "completing must not pay the reward by itself");

            yield return Shown(Buy20, true);
            double unclaimed = Money;
            Click(Entry(Buy20));
            Assert.AreEqual(unclaimed + BuyPrize, Money, 1e-6);
        }

        [UnityTest] public IEnumerator Ms5_Prestige_KeepsCompletedAndClaimed()
        {
            KillByLaser(KillTarget);                              // also passes stage 5
            yield return Shown(Kill50, true);
            Click(Entry(Kill50));
            Assert.AreEqual(AchievementStatus.Claimed, Status(Kill50));
            Assert.AreEqual(AchievementStatus.Claimable, Status(Stage5));
            Buy("attack", 7);

            S.Growth.Gain(S.Growth.Def.Prestige.Divisor * 4);     // shortcut: earn enough to be allowed to prestige
            yield return Until(() => FindButton("Canvas/Upgrades", "Prestige") != null, 5, "the prestige button");
            Click(FindButton("Canvas/Upgrades", "Prestige"));
            Assert.Greater(S.Growth.PrestigePoints.ToDouble(), 0, "the prestige button did not prestige");
            Assert.AreEqual(1, S.Growth.Stage);

            Assert.AreEqual(AchievementStatus.Claimed, Status(Kill50));
            Assert.AreEqual(AchievementStatus.Claimable, Status(Stage5));
            Assert.AreEqual(StageTarget, Progress(Stage5));
            Assert.AreEqual(7, Progress(Buy20));
            Buy("attack", 1);
            Assert.AreEqual(8, Progress(Buy20), "a purchase after prestige must be counted");

            yield return Restart();
            Assert.AreEqual(AchievementStatus.Claimed, Status(Kill50));
            Assert.AreEqual(AchievementStatus.Claimable, Status(Stage5));
            Assert.AreEqual(8, Progress(Buy20));
            yield return Shown(Kill50, false);
            double money = Money;
            Assert.IsFalse(S.ClaimAchievement(Kill50));
            Assert.AreEqual(money, Money, 1e-6);
            yield return Shown(Stage5, true);
            Click(Entry(Stage5));
            Assert.AreEqual(money + StagePrize, Money, 1e-6);
        }

        [UnityTest] public IEnumerator Stage5_CompletesExactlyOnReachingStage5()
        {
            var s = S;
            for (int i = 0; s.Growth.Stage < StageTarget; i++)
            {
                Assert.Less(i, 200000, "timed out: stage 5");
                Assert.AreEqual(AchievementStatus.InProgress, Status(Stage5), "completed early at stage " + s.Growth.Stage);
                Assert.AreEqual(s.Growth.Stage, Progress(Stage5));
                s.Tick(Dt);
            }
            Assert.AreEqual(AchievementStatus.Claimable, Status(Stage5));
            yield return null;
        }

        [UnityTest] public IEnumerator SaveFromBeforeAchievements_CountsFromZero()
        {
            Buy("attack", 5);
            KillByLaser(3);
            S.Save();
            yield return Quit();
            var data = Store().Load(IncrementalSession.Slot).Data;
            var oldStore = new SaveStore<SaveData>(_files, 1, d =>
            {
                var json = JObject.FromObject(d);
                Assert.IsTrue(json.Remove("Achievements"), "the save has no achievement part to remove");
                return json.ToString(Formatting.None);
            }, Read);
            oldStore.Save(IncrementalSession.Slot, data);
            yield return Load();

            Assert.AreEqual(LoadStatus.Ok, S.LoadStatus);
            Assert.AreEqual(5, S.Growth.Level(Upgrade("attack").Id), "the old save was not loaded");
            Assert.AreEqual(0, Progress(Kill50));
            Assert.AreEqual(0, Progress(Buy20));
            foreach (var id in new[] { Kill50, Stage5, Buy20 }) Assert.AreEqual(AchievementStatus.InProgress, Status(id), id);
            KillByLaser(1);
            Buy("attack", 1);
            Assert.AreEqual(1, Progress(Kill50));
            Assert.AreEqual(1, Progress(Buy20));
        }
    }
}
