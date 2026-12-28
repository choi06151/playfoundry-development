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
    /// Overdrive feature. The scene's own clock is stopped (timeScale 0) and the session is ticked by hand, so every duration is exact.
    /// One test lets the scene run by itself. Heat is only ever raised by real laser pulses.
    /// </summary>
    public class Feature_Overdrive_Tests
    {
        // From the specification.
        private const double MaxHeat = 100, HeatPerPulse = 2, Duration = 6, Multiplier = 3, OverheatSeconds = 2, OverheatMultiplier = 0.5;
        private const float Dt = 0.01f;

        private MemoryFiles _files;
        private ManualClock _clock;
        private IncrementalSession S => Object.FindFirstObjectByType<IncrementalGame>().Session;
        private Transform Hud => Object.FindFirstObjectByType<IncrementalHud>().transform;
        private Button OverdriveButton => Hud.Find("Canvas/Overdrive").GetComponent<Button>();
        private RectTransform HeatFill => (RectTransform)Hud.Find("Canvas/HeatBar/Fill");

        private SaveStore<SaveData> Store() => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));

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
                return game != null && game.Session != null && hud != null && hud.transform.Find("Canvas/Overdrive") != null;
            }, 30, "the Incremental scene with its session and HUD");
        }

        private static IEnumerator Quit()
        {
            var old = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Blank" + Guid.NewGuid().ToString("N")));
            var unload = SceneManager.UnloadSceneAsync(old);
            yield return Until(() => unload.isDone, 30, "the scene to unload");
        }

        private static IEnumerator Until(Func<bool> done, float realSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + realSeconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }

        /// <summary>Normal pulses per second of a fresh game: the attack_speed of the growth data; the starting core does not change the rate.</summary>
        private double BaseRate => S.Growth.Def.Stats["attack_speed"];

        private void TickUntil(Func<bool> done, float dt, int maxTicks, string what)
        {
            var s = S;
            for (int i = 0; !done(); i++)
            {
                Assert.Less(i, maxTicks, "timed out: " + what);
                s.Tick(dt);
            }
        }

        private void TickFor(float seconds)
        {
            var s = S;
            for (int i = 0, n = Mathf.RoundToInt(seconds / Dt); i < n; i++) s.Tick(Dt);
        }

        private void Charge() => TickUntil(() => S.Overdrive.State == OverdriveState.Ready, 0.1f, 5000, "a full heat gauge from laser pulses");

        /// <summary>A mouse click as uGUI delivers it: a disabled button ignores it.</summary>
        private static void Click(Button button) =>
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);

        private IEnumerator PressOverdrive()
        {
            yield return Until(() => OverdriveButton.interactable, 5, "the overdrive button to become clickable");
            Click(OverdriveButton);
            Assert.AreEqual(OverdriveState.Active, S.Overdrive.State, "clicking the button with full heat must start the overdrive");
        }

        [Test] public void Data_HoldsTheOverdriveNumbersOfTheSpecification()
        {
            // The parts data as the scene has loaded it.
            var data = Resources.FindObjectsOfTypeAll<TextAsset>().FirstOrDefault(t => t.name == "parts" && t.text.Contains("boss_drops"));
            Assert.IsNotNull(data, "the parts data is not loaded with the scene");
            var od = JObject.Parse(data.text)["overdrive"];
            Assert.IsNotNull(od, "the parts data has no 'overdrive' block");
            Assert.AreEqual(MaxHeat, (double)od["max_heat"]);
            Assert.AreEqual(HeatPerPulse, (double)od["heat_per_pulse"]);
            Assert.AreEqual(Duration, (double)od["duration_seconds"]);
            Assert.AreEqual(Multiplier, (double)od["rate_multiplier"]);
            Assert.AreEqual(OverheatSeconds, (double)od["overheat_seconds"]);
            Assert.AreEqual(OverheatMultiplier, (double)od["overheat_rate_multiplier"]);
        }

        [UnityTest] public IEnumerator Od1_TenPulses_GiveTwentyHeat()
        {
            Assert.AreEqual(0, S.Overdrive.Heat, 1e-9, "heat must start at 0");
            Assert.AreEqual(MaxHeat, S.Overdrive.MaxHeat, 1e-9);
            int pulses = 0;
            S.Pulsed += (_, __) => pulses++;
            TickUntil(() => pulses >= 10, 0.05f, 2000, "10 laser pulses");
            Assert.AreEqual(10, pulses);
            Assert.AreEqual(10 * HeatPerPulse, S.Overdrive.Heat, 1e-6);
            yield return null;
            Assert.AreEqual(0.2f, HeatFill.anchorMax.x, 0.001f, "the heat gauge must show 20 of 100");
        }

        [UnityTest] public IEnumerator Od2_BelowFullHeat_TheButtonDoesNothing()
        {
            int pulses = 0;
            S.Pulsed += (_, __) => pulses++;
            foreach (int target in new[] { 0, 10, 49 })          // 49 pulses: heat 98, just below full
            {
                TickUntil(() => pulses >= target, 0.05f, 5000, target + " laser pulses");
                yield return null;
                double heat = S.Overdrive.Heat;
                Assert.AreEqual(target * HeatPerPulse, heat, 1e-6);
                Assert.IsFalse(OverdriveButton.interactable, "button enabled at heat " + heat);

                Click(OverdriveButton);
                OverdriveButton.onClick.Invoke();                // even if the click got through, the game must refuse
                Assert.IsFalse(S.StartOverdrive(), "StartOverdrive accepted at heat " + heat);

                Assert.AreEqual(heat, S.Overdrive.Heat, 1e-9, "heat changed by the press");
                Assert.AreEqual(OverdriveState.Charging, S.Overdrive.State);
                Assert.AreEqual(BaseRate, S.PulsesPerSecond, 1e-9);
            }
        }

        [UnityTest] public IEnumerator Od3_FullHeat_ButtonTriplesThePulses_ForSixSeconds()
        {
            Charge();
            Assert.AreEqual(MaxHeat, S.Overdrive.Heat, 1e-6);
            TickFor(10);                                          // it never starts by itself, and heat stays capped
            Assert.AreEqual(OverdriveState.Ready, S.Overdrive.State);
            Assert.AreEqual(MaxHeat, S.Overdrive.Heat, 1e-6);
            Assert.AreEqual(BaseRate, S.PulsesPerSecond, 1e-9);

            yield return PressOverdrive();
            Assert.AreEqual(BaseRate * Multiplier, S.PulsesPerSecond, 1e-9);

            int pulses = 0, ticks = 0;
            double aliveSeconds = 0;
            S.Pulsed += (_, __) => pulses++;
            while (S.Overdrive.State == OverdriveState.Active)
            {
                Assert.Less(ticks, 1000, "timed out: the end of the overdrive");
                Assert.AreEqual(BaseRate * Multiplier, S.PulsesPerSecond, 1e-9);
                Assert.AreEqual(MaxHeat * (1 - ticks * (double)Dt / Duration), S.Overdrive.Heat, 0.25, "heat must fall evenly, after " + ticks * Dt + " s");
                if (S.EnemyAlive) aliveSeconds += Dt;            // no pulses are fired while there is no enemy
                S.Tick(Dt);
                ticks++;
            }
            Assert.AreEqual(Duration, ticks * (double)Dt, 0.015, "overdrive duration");
            Assert.AreEqual(BaseRate * Multiplier * aliveSeconds, pulses, 1.5, "pulses really fired during " + aliveSeconds + " s with an enemy");
        }

        [UnityTest] public IEnumerator Od3_InTheRunningScene_TheOverdriveLastsSixGameSeconds()
        {
            Charge();
            yield return PressOverdrive();
            float start = Time.time;
            Time.timeScale = 4;
            yield return Until(() => S.Overdrive.State != OverdriveState.Active, 20, "the overdrive to end in the running scene");
            float elapsed = Time.time - start;
            Assert.GreaterOrEqual(elapsed, (float)Duration - 0.05f);
            Assert.LessOrEqual(elapsed, (float)Duration + Time.deltaTime + 0.05f);
            Assert.AreEqual(OverdriveState.Overheated, S.Overdrive.State);
        }

        [UnityTest] public IEnumerator Od4_Overheat_HalvesThePulsesForTwoSeconds_ThenBackToNormal()
        {
            Charge();
            yield return PressOverdrive();
            TickUntil(() => S.Overdrive.State != OverdriveState.Active, Dt, 1000, "the end of the overdrive");

            int pulses = 0, ticks = 0;
            double aliveSeconds = 0;
            S.Pulsed += (_, __) => pulses++;
            Assert.AreEqual(OverdriveState.Overheated, S.Overdrive.State);
            while (S.Overdrive.State == OverdriveState.Overheated)
            {
                Assert.Less(ticks, 500, "timed out: the end of the overheat");
                Assert.AreEqual(BaseRate * OverheatMultiplier, S.PulsesPerSecond, 1e-9);
                Assert.AreEqual(0, S.Overdrive.Heat, 1e-6, "heat must not rise while overheated");
                Assert.IsFalse(S.StartOverdrive());
                if (S.EnemyAlive) aliveSeconds += Dt;
                S.Tick(Dt);
                ticks++;
            }
            Assert.AreEqual(OverheatSeconds, ticks * (double)Dt, 0.015, "overheat duration");
            Assert.AreEqual(BaseRate * OverheatMultiplier * aliveSeconds, pulses, 1.01, "pulses really fired while overheated");

            Assert.AreEqual(OverdriveState.Charging, S.Overdrive.State);
            Assert.AreEqual(BaseRate, S.PulsesPerSecond, 1e-9);
            Assert.AreEqual(0, S.Overdrive.Heat, 1e-6, "heat starts again from 0");
            int before = pulses;
            TickUntil(() => pulses > before, Dt, 1000, "a pulse after the overheat");
            Assert.AreEqual(HeatPerPulse, S.Overdrive.Heat, 1e-6);
        }

        [UnityTest] public IEnumerator Od5_PrestigeDuringOverdrive_EndsIt() => PrestigeClears(OverdriveState.Active);

        [UnityTest] public IEnumerator Od5_PrestigeDuringOverheat_EndsIt() => PrestigeClears(OverdriveState.Overheated);

        private IEnumerator PrestigeClears(OverdriveState during)
        {
            double normal = BaseRate;
            Charge();
            yield return PressOverdrive();
            TickFor(1);
            if (during == OverdriveState.Overheated)
                TickUntil(() => S.Overdrive.State == OverdriveState.Overheated, Dt, 1000, "the overheat");
            Assert.AreEqual(during, S.Overdrive.State);
            Assert.AreNotEqual(normal, S.PulsesPerSecond);

            S.Growth.Gain(S.Growth.Def.Prestige.Divisor * 4);     // shortcut: earn enough to be allowed to prestige
            var prestige = Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
                .First(b => b.GetComponentInChildren<Text>() is Text t && t.text.StartsWith("Prestige"));
            Click(prestige);
            Assert.Greater(S.Growth.PrestigePoints.ToDouble(), 0, "the prestige button did not prestige");

            Assert.AreEqual(OverdriveState.Charging, S.Overdrive.State);
            Assert.AreEqual(0, S.Overdrive.Heat, 1e-9);
            Assert.AreEqual(0, S.Overdrive.TimeLeft, 1e-9);
            Assert.AreEqual(1, S.Overdrive.RateMultiplier, 1e-9);
            Assert.AreEqual(normal, S.PulsesPerSecond, 1e-9);
        }

        [UnityTest] public IEnumerator LongFrame_DoesNotStretchTheOverdrive()
        {
            Charge();
            yield return PressOverdrive();
            TickFor(5.5f);
            Assert.AreEqual(OverdriveState.Active, S.Overdrive.State);
            S.Tick(1f);                                           // 0.5 s of overdrive left, so 0.5 s belong to the overheat
            Assert.AreEqual(OverdriveState.Overheated, S.Overdrive.State);
            Assert.AreEqual(OverheatSeconds - 0.5, S.Overdrive.TimeLeft, 0.02);
        }

        [UnityTest] public IEnumerator OverdriveTime_RunsWhileThereIsNoEnemy()
        {
            Charge();
            yield return PressOverdrive();
            TickUntil(() => !S.EnemyAlive, Dt, 500, "an enemy to die during the overdrive");
            Assert.AreEqual(OverdriveState.Active, S.Overdrive.State);
            double left = S.Overdrive.TimeLeft;
            S.Tick(0.1f);
            Assert.IsFalse(S.EnemyAlive, "the next enemy should not be there yet");
            Assert.AreEqual(left - 0.1, S.Overdrive.TimeLeft, 0.001);
        }

        [UnityTest] public IEnumerator Restart_StartsWithZeroHeat()
        {
            Charge();
            S.Save();
            yield return Quit();
            yield return Load();
            Assert.AreEqual(LoadStatus.Ok, S.LoadStatus);
            Assert.AreEqual(0, S.Overdrive.Heat, 1e-9);
            Assert.AreEqual(OverdriveState.Charging, S.Overdrive.State);
        }

        [UnityTest] public IEnumerator Button_NamesTheFourStatesDifferently()
        {
            // Numbers and punctuation are removed, so the states must differ in words.
            string Words() => new string(OverdriveButton.GetComponentInChildren<Text>().text.Where(c => char.IsLetter(c) || c == ' ').ToArray()).Trim();

            yield return Until(() => Words().Length > 0, 5, "the charging label");
            string charging = Words();
            Charge();
            yield return Until(() => Words() != charging, 5, "a label for 'ready' that differs from 'charging'");
            string ready = Words();
            yield return PressOverdrive();
            yield return Until(() => Words() != ready, 5, "a label for 'active' that differs from 'ready'");
            string active = Words();
            TickUntil(() => S.Overdrive.State == OverdriveState.Overheated, Dt, 1000, "the overheat");
            yield return Until(() => Words() != active, 5, "a label for 'overheated' that differs from 'active'");
            string overheated = Words();

            var all = new[] { charging, ready, active, overheated };
            Assert.AreEqual(4, all.Distinct().Count(), string.Join(" | ", all));
        }
    }
}
