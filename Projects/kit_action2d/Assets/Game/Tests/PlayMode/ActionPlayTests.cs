using System;
using System.Collections;
using System.Collections.Generic;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    /// <summary>Drives the real scene through virtual input, the same path as a gamepad.</summary>
    public class ActionPlayTests
    {
        private ActionGame _g;
        private PlayerInputSource _in;
        private PlayerActor P => _g.Player;

        [UnitySetUp] public IEnumerator Open()
        {
            SceneManager.LoadScene("Action2D");
            yield return null; yield return null;
            _g = UnityEngine.Object.FindFirstObjectByType<ActionGame>();
            _in = UnityEngine.Object.FindFirstObjectByType<PlayerInputSource>();
            _in.SetVirtualMove(Vector2.zero);
            yield return Until(() => P.Body.Grounded, 3, "landing");
        }

        /// <summary>The key of the placeholder HUD, or what the button of a result screen sends when screens of UI Studio are installed.</summary>
        private void Again(string key) { if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("retry")); else _in.PressVirtual(key); }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }
        private void Peace() { _g.Boss.gameObject.SetActive(false); foreach (var e in _g.Enemies) e.gameObject.SetActive(false); }

        [UnityTest] public IEnumerator Move_Right_ThenStop()
        {
            Peace(); float x = P.transform.position.x;
            _in.SetVirtualMove(Vector2.right); yield return new WaitForSeconds(0.5f);
            Assert.Greater(P.transform.position.x, x + 2);
            _in.SetVirtualMove(Vector2.zero); yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(0, P.Body.Motor.VelocityX, 0.01f);
        }

        [UnityTest] public IEnumerator Jump_ReachesConfiguredHeight_AndLands()
        {
            Peace(); float y = P.transform.position.y, top = y;
            _in.PressVirtual(PlayerInputSource.Jump);
            yield return Until(() => { top = Mathf.Max(top, P.transform.position.y); return P.Body.Motor.VelocityY < 0; }, 2, "apex");
            Assert.AreEqual(P.Body.Config.JumpHeight, top - y, 0.35f);
            yield return Until(() => P.Body.Grounded, 2, "landing"); Assert.AreEqual(y, P.transform.position.y, 0.05f);
        }

        [UnityTest] public IEnumerator Dash_CoversDistance_AndIgnoresHits()
        {
            Peace(); float x = P.transform.position.x;
            _in.SetVirtualMove(Vector2.right); _in.PressVirtual(PlayerInputSource.Dash); _in.SetVirtualMove(Vector2.zero);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(HitOutcome.Ignored, P.Damageable.Take(new Hit { Damage = 50 }, 2).Outcome);
            yield return Until(() => !P.Body.Motor.Dashing, 1, "dash end"); yield return new WaitForFixedUpdate();
            Assert.Greater(P.transform.position.x - x, P.Body.Config.DashDistance * 0.85f);
        }

        [UnityTest] public IEnumerator Attack_HitsEnemyOncePerSwing_AndKills()
        {
            _g.Boss.gameObject.SetActive(false);
            var e = _g.Enemies[0]; var hits = new List<HitResult>(); P.HitLanded += hits.Add;
            P.Body.Teleport((Vector2)e.transform.position + Vector2.left * 1.2f); yield return new WaitForFixedUpdate();
            double before = e.Damageable.Health.Current;
            _in.PressVirtual(PlayerInputSource.Attack); yield return new WaitForSeconds(0.2f);
            Assert.AreEqual(1, hits.Count); Assert.Less(e.Damageable.Health.Current, before);
            yield return Until(() => { P.Damageable.Health.MakeInvincible(1); P.Body.Teleport((Vector2)e.transform.position + Vector2.left * 1.2f); _in.PressVirtual(PlayerInputSource.Attack); return !e.gameObject.activeSelf; }, 10, "enemy death");
        }

        [UnityTest] public IEnumerator Walker_ChasesAnnouncesAndHits()
        {
            _g.Boss.gameObject.SetActive(false); var e = _g.Enemies[0]; bool warned = false;
            P.Body.Teleport((Vector2)e.transform.position + Vector2.left * 4); double hp = P.Damageable.Health.Current;
            yield return Until(() => { warned |= e.CurrentState == "Windup"; return P.Damageable.Health.Current < hp; }, 10, "enemy hit"); Assert.IsTrue(warned);
        }

        [UnityTest] public IEnumerator Boss_ChangesPhase_AndCanBeDefeated_ThenRestart()
        {
            foreach (var e in _g.Enemies) e.gameObject.SetActive(false);
            var h = _g.Boss.Damageable.Health; h.Take(new Hit { Damage = h.Max * 0.6 });
            Time.timeScale = 1;
            yield return Until(() => { P.Damageable.Health.MakeInvincible(1); return _g.Boss.Brain.PhaseIndex == 1; }, 15, "phase 2");
            h.Take(new Hit { Damage = h.Max }); yield return null; Assert.AreEqual(FightState.Won, _g.State);
            yield return new WaitForSecondsRealtime(1.2f); Again(PlayerInputSource.Jump); yield return null;
            Assert.AreEqual(FightState.Fighting, _g.State); Assert.AreEqual(1, h.Fraction); Assert.AreEqual(0, _g.Boss.Brain.PhaseIndex);
        }

        [UnityTest] public IEnumerator PlayerDies_AndRetries_BossBulletsReturnToPool()
        {
            foreach (var e in _g.Enemies) e.gameObject.SetActive(false);
            P.Damageable.Take(new Hit { Damage = 9999 }, 2); yield return null; Assert.AreEqual(FightState.Lost, _g.State);
            yield return new WaitForSecondsRealtime(1f); Again(PlayerInputSource.Attack); yield return null;
            Assert.AreEqual(FightState.Fighting, _g.State); Assert.IsFalse(P.Damageable.Health.Dead);
            yield return Until(() => { P.Damageable.Health.MakeInvincible(1); return _g.Boss.Bullets.InUse > 0; }, 25, "volley");
            _g.Boss.enabled = false; yield return Until(() => _g.Boss.Bullets.InUse == 0, 8, "bullets returned"); Assert.LessOrEqual(_g.Boss.Bullets.Created, 16);
        }
    }
}
