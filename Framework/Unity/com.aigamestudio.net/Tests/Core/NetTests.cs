using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace AIGameStudio.Net.Tests
{
    public class NetTests
    {
        private static Predictor<double, double> P() => new Predictor<double, double>(0, (s, i) => s + i, (a, b) => Math.Abs(a - b) < 1e-6);

        [Test] public void Prediction_ThatWasRight_ChangesNothing()
        {
            var p = P(); for (int i = 0; i < 5; i++) p.Apply(1);
            Assert.IsFalse(p.Confirm(3, 3)); Assert.AreEqual(5, p.State); Assert.AreEqual(2, p.Unconfirmed); Assert.AreEqual(0, p.Corrections);
        }

        [Test] public void Prediction_ThatWasWrong_IsReplayedOnTheServersState()
        {
            var p = P(); for (int i = 0; i < 5; i++) p.Apply(1);
            Assert.IsTrue(p.Confirm(3, 2)); Assert.AreEqual(4, p.State, "2 from the server and two open inputs");
            Assert.IsFalse(p.Confirm(5, 4), "the replay also corrected the stored states");
        }

        [Test] public void LateAnswers_AreIgnored() { var p = P(); for (int i = 0; i < 5; i++) p.Apply(1); p.Confirm(4, 4); Assert.IsFalse(p.Confirm(2, 99)); Assert.AreEqual(5, p.State); }

        [Test] public void SilentServer_KeepsMemoryBounded() { var p = P(); for (int i = 0; i < 5000; i++) p.Apply(1); Assert.AreEqual(256, p.Unconfirmed); Assert.AreEqual(5000, p.State); }

        [Test] public void Inputs_AreAppliedOnceAndInOrder()
        {
            var q = new InputQueue<int>(50); var got = new List<int>();
            foreach (uint t in new uint[] { 2, 1, 2, 3, 1 }) q.Receive(t, (int)t);
            q.Drain(0.02, got.Add); CollectionAssert.AreEqual(new[] { 1, 2, 3 }, got);
            q.Receive(2, 2); q.Drain(1, got.Add); Assert.AreEqual(3, got.Count); Assert.AreEqual(3u, q.LastApplied);
        }

        [Test] public void SendingFaster_DoesNotMakeAPlayerFaster()
        {
            var q = new InputQueue<int>(50); int steps = 0; uint t = 0;
            for (int s = 0; s < 500; s++) { for (int k = 0; k < 5; k++) q.Receive(++t, 1); steps += q.Drain(0.02, _ => { }); }      // 10 s at five times the allowed rate
            Assert.That(steps, Is.InRange(495, 515)); Assert.Greater(q.Refused, 0);
        }

        [Test] public void NetworkWithLossAndDelay_EndsWithBothSidesEqual()
        {
            var p = P(); var q = new InputQueue<double>(50, 1); double server = 0; var rng = new Random(5);
            var up = new List<(int at, uint t, double i)>(); var down = new List<(int at, uint t, double s)>();
            var recent = new List<(uint t, double i)>();
            for (int s = 0; s < 600; s++)
            {
                if (s < 500) { double i = rng.Next(-1, 2); recent.Add((p.Apply(i), i)); }
                foreach (var r in recent.Skip(Math.Max(0, recent.Count - 4))) if (rng.NextDouble() > 0.2) up.Add((s + rng.Next(2, 6), r.t, r.i));     // the last four inputs are always repeated
                foreach (var m in up.Where(m => m.at <= s).OrderBy(m => m.t)) q.Receive(m.t, m.i); up.RemoveAll(m => m.at <= s);
                q.Drain(0.02, i => server += i);
                if (rng.NextDouble() > 0.2) down.Add((s + rng.Next(2, 6), q.LastApplied, server));
                foreach (var m in down.Where(m => m.at <= s)) p.Confirm(m.t, m.s); down.RemoveAll(m => m.at <= s);
            }
            Assert.AreEqual(server, p.State, 1e-9); Assert.AreEqual(0, p.Unconfirmed);
        }

        private static SnapshotBuffer<double> S() => new SnapshotBuffer<double>((a, b, t) => a + (b - a) * t);

        [Test] public void Snapshots_InterpolateInTime_WhateverTheOrder()
        {
            var b = S(); b.Add(1.0, 10); b.Add(1.2, 30); b.Add(1.1, 20); Assert.IsTrue(b.TryAt(1.15, out var v)); Assert.AreEqual(25, v, 1e-6);
            b.TryAt(0.5, out v); Assert.AreEqual(10, v); b.TryAt(9, out v); Assert.AreEqual(30, v, "no guessing ahead"); Assert.IsFalse(S().TryAt(1, out _));
        }

        [Test] public void Snapshots_ForgetOldStates() { var b = S(); for (int i = 0; i < 1000; i++) b.Add(i * 0.02, i); Assert.Less(b.Count, 60); b.TryAt(19.0, out var v); Assert.AreEqual(950, v, 1); }

        [Test] public void Rewind_IsLimited()
        {
            Assert.AreEqual(9.9, SnapshotBuffer<double>.RewindTime(10, 9.9, 0.2)); Assert.AreEqual(9.8, SnapshotBuffer<double>.RewindTime(10, 3, 0.2), 1e-9); Assert.AreEqual(10, SnapshotBuffer<double>.RewindTime(10, 12, 0.2));
        }

        [Test] public void Roster_SeatsPlayers_AndRefusesTheRest()
        {
            var r = new Roster(2, "1"); Assert.AreEqual(JoinResult.WrongVersion, r.Join(1, "0", "a", 0, out _)); Assert.AreEqual(JoinResult.BadRequest, r.Join(1, "1", "", 0, out _));
            Assert.AreEqual(JoinResult.Accepted, r.Join(1, "1", "a", 0, out int s1)); Assert.AreEqual(JoinResult.Accepted, r.Join(2, "1", "b", 0, out int s2)); Assert.AreNotEqual(s1, s2);
            Assert.AreEqual(JoinResult.Full, r.Join(3, "1", "c", 0, out _)); Assert.AreEqual(JoinResult.BadRequest, r.Join(4, "1", "a", 0, out _), "the owner of the secret is still here");
        }

        [Test] public void Reconnect_GivesTheSameSeat_UntilTheTimeIsUp()
        {
            var r = new Roster(2, "1", 30); r.Join(1, "1", "a", 0, out _); r.Join(2, "1", "b", 0, out int seat); int lost = -1; r.SeatLost += i => lost = i;
            r.Left(2, 100); r.Open = false; Assert.AreEqual(1, r.Connected); Assert.AreEqual(JoinResult.Rejoined, r.Join(9, "1", "b", 120, out int again)); Assert.AreEqual(seat, again); Assert.AreEqual(seat, r.SeatOf(9));
            r.Left(9, 200); r.Expire(229); Assert.AreEqual(-1, lost); Assert.AreEqual(JoinResult.Closed, r.Join(10, "1", "b", 231, out _)); Assert.AreEqual(seat, lost);
        }

        [Test] public void Match_WaitsCountsPlaysAndEnds()
        {
            var m = new MatchFlow(2, 3, 10); m.Tick(1, 1); Assert.AreEqual(MatchPhase.Waiting, m.Phase); m.Tick(0, 2); m.Tick(2, 2); m.Tick(0, 1); Assert.AreEqual(MatchPhase.Waiting, m.Phase, "a player left during the countdown");
            m.Tick(0, 2); m.Tick(3, 2); Assert.AreEqual(MatchPhase.Playing, m.Phase); m.Tick(9, 1); Assert.AreEqual(MatchPhase.Playing, m.Phase, "a lost connection does not end the match"); m.Tick(1, 1); Assert.AreEqual(MatchPhase.Finished, m.Phase);
        }
    }
}
