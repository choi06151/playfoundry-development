using NUnit.Framework;

namespace AIGameStudio.Feedback.Tests
{
    public class CurveTests
    {
        [Test] public void Pulse_RisesHoldsFades()
        {
            var p = new Pulse(0.1f, 0.2f, 0.4f);
            Assert.AreEqual(0.5f, p.At(0.05f), 1e-5f); Assert.AreEqual(1, p.At(0.2f)); Assert.AreEqual(0.5f, p.At(0.5f), 1e-5f);
            Assert.AreEqual(0, p.At(p.Length)); Assert.AreEqual(0, p.At(-1));
        }
        [Test] public void Pulse_WithoutFadeIn_StartsFull() => Assert.AreEqual(1, new Pulse(0, 0.1f, 0.1f).At(0));
        [Test] public void Ballistics_MatchesTheFormula() => Assert.AreEqual(1 + 3 * 2 - 0.5f * 10 * 4, Ballistics.At(1, 3, -10, 2), 1e-4f);
    }
}
