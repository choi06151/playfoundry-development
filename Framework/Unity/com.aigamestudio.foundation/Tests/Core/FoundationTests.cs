using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace AIGameStudio.Foundation.Tests
{
    public class FoundationTests
    {
        [Test] public void Rng_SameSeed_SameSequence_AndSaveRestore()
        {
            var a = new Rng(42); var b = new Rng(42);
            for (int i = 0; i < 100; i++) Assert.AreEqual(a.NextUInt(), b.NextUInt());
            var c = Rng.Restore(a.Save());
            Assert.AreEqual(a.NextUInt(), c.NextUInt());
            Assert.AreNotEqual(new Rng(42).Fork("loot").NextUInt(), new Rng(42).Fork("spawn").NextUInt());
        }

        [Test] public void Rng_KnownVector()
        {
            // Reference output of pcg32 (seed 42, stream 54), so that a refactor cannot silently change saved seeds.
            var r = new Rng(42, 54);
            Assert.AreEqual(new uint[] { 0xa15c02b7, 0x7b47f409, 0xba1d3330 }, new[] { r.NextUInt(), r.NextUInt(), r.NextUInt() });
        }

        [Test] public void Rng_Range_StaysInside()
        {
            var r = new Rng(1); var seen = new HashSet<int>();
            for (int i = 0; i < 1000; i++) { int v = r.Range(-2, 3); Assert.That(v, Is.InRange(-2, 2)); seen.Add(v); }
            Assert.AreEqual(5, seen.Count);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.Range(3, 3));
        }

        [Test] public void Weighted_FollowsWeights_AndDistinctNeverRepeats()
        {
            var t = new WeightedTable<string>().Add("a", 1).Add("b", 3).Add("never", 0);
            var r = new Rng(7); int b = 0;
            for (int i = 0; i < 20000; i++) { var x = t.Roll(r); Assert.AreNotEqual("never", x); if (x == "b") b++; }
            Assert.That(b / 20000.0, Is.EqualTo(0.75).Within(0.02));
            CollectionAssert.AreEquivalent(new[] { "a", "b" }, t.RollDistinct(r, 3));
        }

        private enum S { Idle, Run, Dead }

        [Test] public void StateMachine_TransitionsOncePerTick_AnyStateFirst()
        {
            bool run = false, dead = false; var log = new List<string>();
            var m = new StateMachine<S>()
                .Add(S.Idle, () => log.Add("+idle"), null, () => log.Add("-idle")).Add(S.Run, () => log.Add("+run")).Add(S.Dead, () => log.Add("+dead"))
                .When(S.Idle, S.Run, () => run).When(S.Run, S.Idle, () => run).WhenAny(S.Dead, () => dead);
            m.Start(S.Idle); m.Tick(0.1f); Assert.AreEqual(S.Idle, m.Current);
            run = true; m.Tick(0.1f); Assert.AreEqual(S.Run, m.Current); Assert.AreEqual(0, m.TimeInState);
            dead = true; m.Tick(0.1f); m.Tick(0.1f); Assert.AreEqual(S.Dead, m.Current);
            CollectionAssert.AreEqual(new[] { "+idle", "-idle", "+run", "+dead" }, log);
        }

        [Test] public void StateMachine_RejectsUnknownStateAndNestedGo()
        {
            var m = new StateMachine<S>(); m.Add(S.Idle).Add(S.Run, () => m.Go(S.Idle));
            Assert.Throws<KeyNotFoundException>(() => m.When(S.Idle, S.Dead, () => true));
            m.Start(S.Idle);
            Assert.Throws<InvalidOperationException>(() => m.Go(S.Run));
        }

        [Test] public void EventChannel_UnsubscribeWhileRaising()
        {
            var e = new EventChannel<int>(); int first = 0, second = 0; IDisposable h = null;
            h = e.Subscribe(_ => { first++; h.Dispose(); });
            e.Subscribe(_ => second++);
            e.Raise(1); e.Raise(1);
            Assert.AreEqual(1, first); Assert.AreEqual(2, second); Assert.AreEqual(1, e.ListenerCount);
            h.Dispose(); Assert.AreEqual(1, e.ListenerCount);
        }

        [Test] public void Scheduler_RunsInDueOrder_AndCatchesUp()
        {
            var s = new Scheduler(); var log = new List<string>();
            s.After(0.5, () => log.Add("b")); s.After(0.2, () => log.Add("a"));
            var every = s.Every(0.3, () => log.Add("t"));
            s.Tick(1.0);
            Assert.AreEqual("a,t,b,t,t", string.Join(",", log));
            every.Dispose(); s.Tick(10); Assert.AreEqual(5, log.Count); Assert.AreEqual(0, s.Pending);
        }

        [Test] public void Cooldown_BlocksUntilReady()
        {
            var c = new Cooldown(1f); Assert.IsTrue(c.TryUse()); Assert.IsFalse(c.TryUse());
            c.Tick(0.5f); Assert.AreEqual(0.5f, c.Progress, 1e-6f); c.Tick(0.5f); Assert.IsTrue(c.TryUse());
        }

        [Test] public void Pool_Reuses_AndRejectsDoubleRelease()
        {
            var p = new Pool<object>(() => new object()); var a = p.Get(); p.Release(a);
            Assert.AreSame(a, p.Get()); Assert.AreEqual(1, p.Created);
            p.Release(a); Assert.Throws<InvalidOperationException>(() => p.Release(a));
        }

        private sealed class Svc : IInitializable, ITickable, IDisposable
        {
            private readonly string _n; private readonly List<string> _log;
            public Svc(string n, List<string> log) { _n = n; _log = log; }
            public void Initialize() => _log.Add("i" + _n); public void Tick(float dt) => _log.Add("t" + _n); public void Dispose() => _log.Add("d" + _n);
        }
        private sealed class Wrapper : IDisposable { public Action OnDispose; public void Dispose() => OnDispose(); }

        [Test] public void ServiceHost_OrderAndReverseDispose_EvenWhenOneFails()
        {
            var log = new List<string>(); var h = new ServiceHost();
            h.Add(new Svc("1", log)); h.Add(new Wrapper { OnDispose = () => throw new Exception("x") }); h.Start(); h.Tick(0.1f);
            Assert.Throws<AggregateException>(() => h.Dispose());
            Assert.AreEqual("i1,t1,d1", string.Join(",", log));
            Assert.Throws<InvalidOperationException>(() => h.Get<string>());
        }

        [Test] public void Stats_CombineAndRemoveBySource()
        {
            var s = new StatSheet().Base("atk", 10); object sword = new object();
            s.Set(sword, new[] { new StatModifier("atk", ModOp.Add, 5), new StatModifier("atk", ModOp.Percent, 0.1) });
            s.Set("buff", new[] { new StatModifier("atk", ModOp.Percent, 0.1), new StatModifier("atk", ModOp.Multiply, 2) });
            Assert.AreEqual(15 * 1.2 * 2, s["atk"], 1e-9);
            s.Remove(sword); Assert.AreEqual(10 * 1.1 * 2, s["atk"], 1e-9);
        }
    }
}
