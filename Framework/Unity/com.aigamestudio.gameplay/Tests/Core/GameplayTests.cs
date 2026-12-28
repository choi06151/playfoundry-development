using System;
using NUnit.Framework;

namespace AIGameStudio.Gameplay.Tests
{
    public class MotorTests
    {
        private const float Dt = 0.02f;

        /// <summary>Flat ground at y = 0.</summary>
        private sealed class World
        {
            public readonly PlatformerMotor M; public float X, Y, Top;
            public World(PlatformerConfig c) { M = new PlatformerMotor(c); }
            public void Step(float move = 0, bool ground = true) { M.Tick(Dt, move, ground && Y <= 0.0001f); X += M.VelocityX * Dt; Y = Math.Max(ground ? 0 : -999, Y + M.VelocityY * Dt); Top = Math.Max(Top, Y); }
            public void Run(int n, float move = 0) { for (int i = 0; i < n; i++) Step(move); }
        }

        [Test] public void Jump_ReachesConfiguredHeight_ShortPressIsLower()
        {
            var c = new PlatformerConfig { JumpHeight = 3, AirJumps = 0 }; var w = new World(c); w.Run(2); w.M.PressJump(); w.Run(60); Assert.AreEqual(3, w.Top, 0.3f); Assert.AreEqual(0, w.Y);
            var s = new World(c); s.Run(2); s.M.PressJump(); s.Run(4); s.M.ReleaseJump(); s.Run(60); Assert.Less(s.Top, 2.2f);
        }

        [Test] public void DoubleJump_IsLimited()
        {
            int jumps = 0; var w = new World(new PlatformerConfig { AirJumps = 1 }); w.M.Jumped += () => jumps++; w.Run(2);
            for (int i = 0; i < 4; i++) { w.M.PressJump(); w.Run(8); } Assert.AreEqual(2, jumps); w.Run(80); w.M.PressJump(); w.Run(3); Assert.AreEqual(3, jumps);
        }

        [Test] public void CoyoteAndBuffer()
        {
            int jumps = 0; var w = new World(new PlatformerConfig { AirJumps = 0 }); w.M.Jumped += () => jumps++; w.Run(2);
            w.Step(0, false); w.Step(0, false); w.M.PressJump(); w.Step(0, false); Assert.AreEqual(1, jumps, "coyote");
            var b = new World(new PlatformerConfig { AirJumps = 0 }); int n = 0; b.M.Jumped += () => n++; b.Y = 0.2f; b.M.Tick(Dt, 0, false); for (int i = 0; i < 10; i++) b.M.Tick(Dt, 0, false);
            b.M.PressJump(); b.M.Tick(Dt, 0, false); Assert.AreEqual(0, n); b.M.Tick(Dt, 0, true); Assert.AreEqual(1, n, "buffer");
        }

        [TestCase(0.02f)] [TestCase(0.0166667f)] [TestCase(0.033f)]
        public void Dash_TravelsConfiguredDistance(float dt)
        {
            var c = new PlatformerConfig { DashDistance = 4, DashDuration = 0.16f }; var m = new PlatformerMotor(c); float x = 0; m.Tick(dt, 0, true); Assert.IsTrue(m.TryDash(-1)); Assert.IsFalse(m.TryDash(1));
            while (m.Dashing) { m.Tick(dt, 0, true); x += m.VelocityX * dt; } Assert.AreEqual(-4, x, 0.01f);
        }

        [Test] public void Knockback_LocksControlBriefly()
        {
            var m = new PlatformerMotor(new PlatformerConfig()); m.Knockback(-5, 3); m.Tick(Dt, 1, false); Assert.AreEqual(-5, m.VelocityX); for (int i = 0; i < 30; i++) m.Tick(Dt, 1, true); Assert.AreEqual(7, m.VelocityX, 0.01f);
        }
    }
}
