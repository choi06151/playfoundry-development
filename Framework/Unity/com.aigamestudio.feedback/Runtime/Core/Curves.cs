using System;

namespace AIGameStudio.Feedback
{
    /// <summary>Strength over time of a short effect: rises, holds, fades. Values from 0 to 1.</summary>
    [Serializable]
    public struct Pulse
    {
        public float In, Hold, Out;
        public Pulse(float fadeIn, float hold, float fadeOut) { In = fadeIn; Hold = hold; Out = fadeOut; }
        public float Length => In + Hold + Out;

        public float At(float t)
        {
            if (t < 0 || t >= Length) return 0;
            if (t < In) return t / In;
            if (t < In + Hold) return 1;
            return 1 - (t - In - Hold) / Out;
        }
    }

    public static class Ballistics
    {
        /// <summary>Position along an axis after t seconds under constant acceleration.</summary>
        public static float At(float start, float velocity, float acceleration, float t) => start + velocity * t + 0.5f * acceleration * t * t;
    }
}
