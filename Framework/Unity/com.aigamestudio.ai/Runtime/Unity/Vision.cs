using UnityEngine;
using UnityEngine.AI;

namespace AIGameStudio.AI
{
    /// <summary>Range, view angle and line of sight, with a short memory so that an enemy does not forget a player behind a pillar.</summary>
    [System.Serializable]
    public sealed class Vision
    {
        public float Range = 10, Angle = 120, HearingRange = 3, MemorySeconds = 2;
        public LayerMask Obstacles = 1;
        private float _seenAt = float.NegativeInfinity;
        public Vector3 LastKnown { get; private set; }
        public bool Aware => Time.time - _seenAt <= MemorySeconds;

        public bool Look(Vector3 eye, Vector3 forward, Vector3 target)
        {
            var to = target - eye;
            float d = to.magnitude;
            bool sees = d <= HearingRange || (d <= Range && Vector3.Angle(forward, to) <= Angle * 0.5f && !Physics.Linecast(eye, target, Obstacles, QueryTriggerInteraction.Ignore));
            if (sees) { _seenAt = Time.time; LastKnown = target; }
            return sees;
        }
        public void Forget() => _seenAt = float.NegativeInfinity;
    }
}
