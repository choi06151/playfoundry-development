using System;
using System.Collections;
using System.IO;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Persistence;
using AIGameStudio.Runs;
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
        private RogueGame G => UnityEngine.Object.FindFirstObjectByType<RogueGame>();

        [UnitySetUp] public IEnumerator Open()
        {
            var files = new MemoryFiles();
            RogueGame.SaveFactory = () => new SaveStore<SaveData>(files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));
            RogueGame.NewSeed = () => 42;
            GameSignals.Reset();
            SceneManager.LoadScene("Roguelite");
            yield return null; yield return null;
        }
        [TearDown] public void Close() { Time.timeScale = 1; RogueGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); RogueGame.NewSeed = () => (ulong)DateTime.UtcNow.Ticks; }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { if (Time.realtimeSinceStartup >= end) Assert.Fail("timed out: " + what); yield return null; }
        }

        /// <summary>Screens and sounds of other studios, when they are installed, have to show and play this session.</summary>
        private static void DeliveriesWork() { var p = SignalDeliveries.Problems(); Assert.IsEmpty(p, string.Join("\n", p)); }

        [UnityTest] public IEnumerator Session_MatchesSignalsJson()
        {
            // The listener starts before the scene, because the first offer opens at once.
            using var log = new SignalRecorder();
            G.Restart();
            yield return null; yield return null;
            CollectionAssert.Contains(log.Screens, "level_up");
            Assert.AreEqual(G.Run.RoomChoices.Count, GameSignals.Rows("choices").Count);
            Assert.IsFalse(GameSignals.Send("choose_reward", "", "9"), "no such card"); Assert.IsFalse(GameSignals.Send("reroll"), "rooms are not rerolled"); Assert.IsFalse(GameSignals.Send("use_skill", "skills.q"), "no skill yet");
            G.Run.Build.Take("nova");
            Assert.IsTrue(GameSignals.Send("choose_reward", "", "0"));
            Assert.AreEqual(RunPhase.InRoom, G.Run.Phase);
            yield return Until(() => log.Cues.Contains("combat.player.hurt"), 20, "an enemy hits");
            G.Player.Health.MakeInvincible(60);
            yield return Until(() => { GameSignals.Send("use_skill", "skills.q"); return G.Run.Phase == RunPhase.ChoosePerk; }, 40, "the room is cleared");
            CollectionAssert.IsSubsetOf(new[] { "combat.blaster.fire", "combat.magic.nova", "reward.stage.clear" }, log.Cues);
            yield return null; yield return null;
            Assert.AreEqual(G.Run.PerkChoices[0].Name, GameSignals.Rows("choices")[0]["name"]);
            Assert.IsTrue(GameSignals.Send("reroll")); Assert.IsFalse(GameSignals.Send("reroll"), "one reroll per run");
            for (int guard = 0; guard < 80 && G.Run.Phase != RunPhase.Won; guard++)
            {
                if (G.Run.Phase == RunPhase.InRoom) foreach (var e in G.Enemies.ToList()) e.Damageable.Take(new Hit { Damage = 1e9 }, 1);
                else Assert.IsTrue(GameSignals.Send("choose_reward", "", "0"));
                yield return null;
            }
            yield return Until(() => GameSignals.Text("result.title") == "@result.victory", 3, "victory");
            yield return null;
            DeliveriesWork();
            Assert.IsTrue(GameSignals.Send("retry"));
            Assert.AreEqual(1, G.Run.Floor);
            yield return null;
            GameSignals.Send("choose_reward", "", "0");
            G.Player.Health.Take(new Hit { Damage = 1e6, IgnoresInvincibility = true });
            yield return Until(() => GameSignals.Text("result.title") == "@result.defeat", 3, "defeat");
            Assert.IsTrue(GameSignals.Send("continue"));
            CollectionAssert.Contains(log.Screens, "result");
            yield return null;
            DeliveriesWork();
            var wrong = log.Differences(SignalManifest.Read(File.ReadAllText(Application.dataPath + "/Game/Data/signals.json")));
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }
    }
}
