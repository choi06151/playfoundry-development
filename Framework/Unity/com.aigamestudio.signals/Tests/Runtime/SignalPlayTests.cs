using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace AIGameStudio.Signals.PlayTests
{
    public class SignalPlayTests
    {
        private sealed class Source : SignalSource
        {
            public int Value = 1;
            private void Awake() => Command("tap", (_, __) => { Value++; PushSoon(); return true; });
            protected override void Push() => GameSignals.Set("value", Value);
        }

        [UnityTest] public IEnumerator Source_SendsState_AndTakesItsCommandsAway()
        {
            var s = new GameObject("source").AddComponent<Source>();
            yield return null;
            Assert.AreEqual(1, GameSignals.Number("value"));
            Assert.IsTrue(GameSignals.Send("tap"));
            yield return null;
            Assert.AreEqual(2, GameSignals.Number("value"), "sent at the next frame, not after the interval");
            Object.Destroy(s.gameObject);
            yield return null;
            CollectionAssert.DoesNotContain(GameSignals.CommandNames, "tap");
        }
    }
}
