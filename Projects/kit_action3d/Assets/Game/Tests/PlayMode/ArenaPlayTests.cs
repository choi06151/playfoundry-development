using System;
using System.Collections;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public class ArenaPlayTests
    {
        private ArenaGame _g;
        private PlayerInputSource _in;
        private PlayerActor P => _g.Player;

        [UnitySetUp] public IEnumerator Open()
        {
            SceneManager.LoadScene("Action3D");
            yield return null; yield return null;
            _g = UnityEngine.Object.FindFirstObjectByType<ArenaGame>();
            _in = UnityEngine.Object.FindFirstObjectByType<PlayerInputSource>();
            _in.SetVirtualMove(Vector2.zero);
            yield return Until(() => P.Body.Grounded, 3, "landing");
        }
        [TearDown] public void Reset() { Time.timeScale = 1; Time.captureDeltaTime = 0; }

        /// <summary>The key of the placeholder HUD, or what the button of a result screen sends when screens of UI Studio are installed.</summary>
        private void Again(string key) { if (GameSignals.HasScreens) Assert.IsTrue(GameSignals.Send("retry")); else _in.PressVirtual(key); }

        private static IEnumerator Until(Func<bool> done, float seconds, string what, Func<string> state = null)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { if (Time.realtimeSinceStartup >= end) Assert.Fail($"timed out: {what} {state?.Invoke()}"); yield return null; }
        }

        [UnityTest] public IEnumerator Move_IsRelativeToCamera()
        {
            _g.enabled = false; var rig = UnityEngine.Object.FindFirstObjectByType<CameraRig>(); var from = P.transform.position; var forward = rig.PlanarRotation * Vector3.forward;
            _in.SetVirtualMove(Vector2.up); yield return new WaitForSeconds(0.6f);
            var moved = P.transform.position - from; moved.y = 0;
            Assert.Greater(moved.magnitude, 1.8f); Assert.Less(Vector3.Angle(forward, moved), 5); Assert.Less(Vector3.Angle(P.transform.forward, moved), 10);
        }

        [UnityTest] public IEnumerator Dash_CoversDistance_Invincible()
        {
            _g.enabled = false; var from = P.transform.position; _in.PressVirtual(PlayerInputSource.Dash);
            Assert.AreEqual(HitOutcome.Ignored, P.Damageable.Take(new Hit { Damage = 10 }, 2).Outcome);
            yield return Until(() => !P.Body.Dashing, 1, "dash"); yield return null;
            var d = P.transform.position - from; d.y = 0; Assert.AreEqual(P.Body.Config.DashDistance, d.magnitude, 0.6f);
        }

        [UnityTest] public IEnumerator Standing_StaysGrounded_SoNoJumpPressIsLost()
        {
            _g.enabled = false; int air = 0, frames = 0; for (float end = Time.time + 1; Time.time < end; frames++) { if (!P.Body.Grounded) air++; yield return null; }
            Assert.AreEqual(0, air, $"not grounded in {air} of {frames} frames while standing still");
            float y = P.transform.position.y, top = y;
            // a fixed short frame (250 per second): the height is sampled once per frame, so a long hitch would miss the top of the jump
            Time.captureDeltaTime = 0.004f; try { _in.PressVirtual(PlayerInputSource.Jump); _in.PressVirtual(PlayerInputSource.Jump); for (int i = 0; i < 300; i++) { yield return null; top = Mathf.Max(top, P.transform.position.y); } } finally { Time.captureDeltaTime = 0; }
            Assert.AreEqual(P.Body.Config.JumpHeight, top - y, 0.15f, "one press, one jump, full height"); Assert.IsTrue(P.Body.Grounded, "landed");
            // the same height when frames are long
            Time.captureDeltaTime = 0.05f; top = y; try { _in.PressVirtual(PlayerInputSource.Jump); for (int i = 0; i < 20; i++) { yield return null; top = Mathf.Max(top, P.transform.position.y); } } finally { Time.captureDeltaTime = 0; }
            Assert.AreEqual(P.Body.Config.JumpHeight, top - y, 0.15f, "jump height at 20 frames per second");
        }

        [UnityTest] public IEnumerator Enemies_NavigateOnNavMesh_Announce_AndHit()
        {
            yield return Until(() => EnemyActor.Alive.Count > 0, 5, "spawn"); var e = EnemyActor.Alive[0]; yield return null;
            Assert.IsTrue(e.Mover.UsesNavMesh, "the enemy must stand on the NavMesh");
            bool warned = false; double hp = P.Damageable.Health.Current;
            yield return Until(() => { warned |= EnemyActor.Alive.Any(x => x.Current == EnemyActor.State.Windup); Assert.LessOrEqual(_g.Turns.Held, _g.Turns.Max); return P.Damageable.Health.Current < hp; }, 15, "enemy hit"); Assert.IsTrue(warned);
        }

        [UnityTest] public IEnumerator Attack_KillsEnemy_AndReturnsItToThePool()
        {
            yield return Until(() => EnemyActor.Alive.Count > 0, 5, "spawn"); var e = EnemyActor.Alive[0]; int landed = 0; P.HitLanded += _ => landed++;
            var rig = UnityEngine.Object.FindFirstObjectByType<CameraRig>();
            yield return Until(() =>
            {
                P.Damageable.Health.MakeInvincible(1);
                if (Vector3.Distance(P.transform.position, e.transform.position) > 2) P.Body.Teleport(e.transform.position - e.transform.forward * 1.4f + Vector3.up * 0.1f);
                // steer towards the target like a person does: aim assist only covers enemies in front
                var to = Quaternion.Inverse(rig.PlanarRotation) * (e.transform.position - P.transform.position); _in.SetVirtualMove(new Vector2(to.x, to.z).normalized * 0.3f);
                _in.PressVirtual(PlayerInputSource.Attack); return !e.gameObject.activeSelf;
            }, 12, "kill", () => $"landed={landed} target={e.Damageable.Health.Current}@{e.transform.position} {e.Current} player=@{P.transform.position} forward={P.transform.forward} grounded={P.Body.Grounded} alive={string.Join(" ", EnemyActor.Alive.Select(x => $"{x.transform.position}:{x.Damageable.Health.Current}"))}"); Assert.GreaterOrEqual(landed, 2);
        }

        [UnityTest] public IEnumerator Skill_HitsArea_AndHasCooldown()
        {
            yield return Until(() => EnemyActor.Alive.Count > 1, 8, "two enemies"); P.Damageable.Health.MakeInvincible(5);
            yield return Until(() => EnemyActor.Alive.Count(x => Vector3.Distance(x.transform.position, P.transform.position) < 3.5f) >= 2, 12, "enemies close");
            double before = EnemyActor.Alive.Sum(x => x.Damageable.Health.Current); int n = EnemyActor.Alive.Count;
            _in.PressVirtual(PlayerInputSource.Skill); yield return new WaitForSeconds(0.4f);
            Assert.Less(EnemyActor.Alive.Sum(x => x.Damageable.Health.Current), before); Assert.AreEqual(SkillRefusal.Cooldown, P.Skills.Check("nova") == SkillRefusal.Busy ? SkillRefusal.Cooldown : P.Skills.Check("nova"));
        }

        [UnityTest] public IEnumerator AllWaves_CanBeCleared_ThenRestart()
        {
            Time.timeScale = 6;
            yield return Until(() =>
            {
                P.Damageable.Health.MakeInvincible(10);
                foreach (var e in EnemyActor.Alive.ToArray()) e.Damageable.Take(new Hit { Damage = 9999, IgnoresInvincibility = true }, 1);
                return _g.State == ArenaState.Won;
            }, 30, "all waves"); Assert.AreEqual(5, _g.Waves.Wave); Assert.AreEqual(0, _g.Pool.InUse); Assert.LessOrEqual(_g.Pool.Created, 12);
            Time.timeScale = 1; yield return new WaitForSecondsRealtime(1); Again(PlayerInputSource.Jump); yield return null; Assert.AreEqual(ArenaState.Fighting, _g.State);
        }

        [UnityTest] public IEnumerator PlayerDies_AndRestarts()
        {
            yield return Until(() => EnemyActor.Alive.Count > 0, 5, "spawn"); P.Damageable.Take(new Hit { Damage = 9999 }, 2); yield return null; Assert.AreEqual(ArenaState.Lost, _g.State);
            yield return new WaitForSecondsRealtime(1); Again(PlayerInputSource.Jump); yield return null; Assert.IsFalse(P.Damageable.Health.Dead); Assert.AreEqual(1, _g.Waves.Wave); Assert.AreEqual(_g.Waves.Alive, _g.Pool.InUse, "only enemies of the new run"); Assert.AreEqual(_g.Waves.Alive, EnemyActor.Alive.Count); Assert.LessOrEqual(_g.Waves.Alive, 1); Assert.AreEqual(0, _g.Turns.Held);
        }
    }
}
