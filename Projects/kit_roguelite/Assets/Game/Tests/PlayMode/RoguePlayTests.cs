using System;
using System.Collections;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Goals;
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
    /// <summary>Plays the real scene with a fixed seed. The player's own save is never touched.</summary>
    public class RoguePlayTests
    {
        private MemoryFiles _files;
        private RogueGame G => UnityEngine.Object.FindFirstObjectByType<RogueGame>();
        private PlayerInputSource In => UnityEngine.Object.FindFirstObjectByType<PlayerInputSource>();

        [UnitySetUp] public IEnumerator Open()
        {
            _files = new MemoryFiles();
            RogueGame.SaveFactory = () => new SaveStore<SaveData>(_files, 1, d => JsonConvert.SerializeObject(d), t => JsonConvert.DeserializeObject<SaveData>(t));
            RogueGame.NewSeed = () => 42;
            yield return Load();
        }

        [TearDown] public void Close() { Time.timeScale = 1; RogueGame.SaveFactory = () => UnitySaves.Create<SaveData>(1); RogueGame.NewSeed = () => (ulong)DateTime.UtcNow.Ticks; }

        private static IEnumerator Load() { SceneManager.LoadScene("Roguelite"); yield return null; yield return null; }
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
        /// <summary>The key of the placeholder HUD, or what the button of a result screen sends when screens of UI Studio are installed.</summary>
        private void Again(string key) { if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("retry")); else In.PressVirtual(key); }
        private void KillAll() { foreach (var e in G.Enemies.ToList()) e.Damageable.Take(new Hit { Damage = 1e9 }, 1); }

        /// <summary>Clears rooms and takes the first card until the condition holds.</summary>
        private IEnumerator Advance(Func<bool> stop)
        {
            for (int guard = 0; guard < 60 && !stop(); guard++)
            {
                if (G.Run.Phase == RunPhase.InRoom) KillAll(); else G.Choose(0);
                yield return null;
            }
            Assert.IsTrue(stop(), "not reached, phase " + G.Run.Phase);
        }

        [UnityTest] public IEnumerator AutoFire_KillsEnemies_AndThePlayerMoves()
        {
            G.Choose(0);
            G.Player.Health.MakeInvincible(30);
            int before = G.Enemies.Count; Assert.Greater(before, 0);
            var from = G.Player.transform.position;
            In.SetVirtualMove(Vector2.right);
            yield return new WaitForSeconds(0.4f);
            In.SetVirtualMove(Vector2.zero);
            Assert.Greater(G.Player.transform.position.x - from.x, 1.2f);
            Time.timeScale = 3;
            yield return Until(() => G.Run.Phase != RunPhase.InRoom, 30, "room cleared by shooting");
            Assert.AreEqual(RunPhase.ChoosePerk, G.Run.Phase);
            Assert.AreEqual(before, G.Goals.Value("kills"));
        }

        [UnityTest] public IEnumerator Perk_ChangesStats_ThroughTheCardButton()
        {
            yield return Advance(() => G.Run.Phase == RunPhase.ChoosePerk);
            yield return null;
            var perk = G.Run.PerkChoices[0];
            if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("choose_reward", "", "0"));              // a card of UI Studio sends this
            else
            {
                var hud = UnityEngine.Object.FindFirstObjectByType<RogueHud>();
                Assert.IsTrue(hud.Cards[0].gameObject.activeSelf);
                hud.Cards[0].onClick.Invoke();
            }
            Assert.AreEqual(1, G.Run.Build.Count(perk.Id));
            Assert.AreEqual(RunPhase.ChooseRoom, G.Run.Phase);
        }

        [UnityTest] public IEnumerator WholeRun_EndsAtTheBoss_AndRestarts()
        {
            yield return Advance(() => G.Run.Phase == RunPhase.Won);
            Assert.AreEqual(G.Data.Run.Route.Floors, G.Run.Floor);
            Assert.AreEqual(GoalStatus.Claimable, G.Goals.Status("champion"));
            Again(PlayerInputSource.Jump);
            yield return null;
            Assert.AreEqual(RunPhase.ChooseRoom, G.Run.Phase); Assert.AreEqual(1, G.Run.Floor); Assert.AreEqual(0, G.Run.Build.Stacks.Count);
            Assert.AreEqual(GoalStatus.Claimable, G.Goals.Status("champion"), "achievements outlive the run");
        }

        [UnityTest] public IEnumerator Quit_AndContinue_KeepsRunOfferAndHealth()
        {
            yield return Advance(() => G.Run.Phase == RunPhase.ChoosePerk && G.Run.Floor >= 2);
            G.Player.Health.Take(new Hit { Damage = 30, IgnoresInvincibility = true });
            var offer = G.Run.PerkChoices.Select(p => p.Id).ToArray(); var perks = G.Run.Build.Stacks.ToDictionary(p => p.Key, p => p.Value);
            int floor = G.Run.Floor; double hp = G.Player.Health.Current;
            yield return Quit();
            RogueGame.NewSeed = () => 7;
            yield return Load();
            CollectionAssert.AreEqual(offer, G.Run.PerkChoices.Select(p => p.Id).ToArray());
            CollectionAssert.AreEquivalent(perks, G.Run.Build.Stacks);
            Assert.AreEqual(floor, G.Run.Floor); Assert.AreEqual(hp, G.Player.Health.Current, 0.01);
        }

        [UnityTest] public IEnumerator Death_EndsTheRun_AndNothingIsResumed()
        {
            G.Choose(0);
            G.Player.Health.Take(new Hit { Damage = 1e6, IgnoresInvincibility = true });
            Assert.AreEqual(RunPhase.Lost, G.Run.Phase); Assert.AreEqual(0, G.Enemies.Count);
            yield return Quit(); yield return Load();
            Assert.AreEqual(RunPhase.ChooseRoom, G.Run.Phase); Assert.AreEqual(1, G.Run.Floor);
        }

        [UnityTest] public IEnumerator Nova_HitsEverythingInRange()
        {
            G.Run.Build.Take("nova");
            G.Choose(0);
            G.Player.Health.MakeInvincible(10);
            var e = G.Enemies[0];
            e.transform.position = G.Player.transform.position + Vector3.right * 2;
            double before = e.Damageable.Health.Current;
            yield return null;
            yield return Until(() => !GameSignals.ScreenCoversGame, 3, "the cards close");
            In.PressVirtual(PlayerInputSource.Skill);
            yield return Until(() => e == null || e.Damageable.Health.Current < before, 3, "nova damage");
            Assert.Greater(G.Skills.CooldownLeft("nova"), 0);
        }

        [UnityTest] public IEnumerator Treasure_GivesARelic_ThatChangesStats()
        {
            for (ulong seed = 1; seed < 40; seed++)
            {
                RogueGame.NewSeed = () => seed;
                G.Restart();
                for (int guard = 0; guard < 30 && G.Run.Phase != RunPhase.Won; guard++)
                {
                    if (G.Run.Phase == RunPhase.ChooseRoom && G.Run.RoomChoices.Contains("treasure"))
                    {
                        double Sum() => G.Stats["damage"] + G.Stats["speed"] + G.Stats["health"];
                        double before = Sum();
                        G.Choose(G.Run.RoomChoices.ToList().IndexOf("treasure"));
                        Assert.AreEqual(1, G.Relics.Items.Count); Assert.Greater(Sum(), before);
                        yield break;
                    }
                    if (G.Run.Phase == RunPhase.InRoom) KillAll(); else G.Choose(0);
                    yield return null;
                }
            }
            Assert.Fail("no treasure room in 40 runs");
        }
    }
}
