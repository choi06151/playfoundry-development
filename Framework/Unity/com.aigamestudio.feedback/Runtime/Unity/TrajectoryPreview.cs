using UnityEngine;

namespace AIGameStudio.Feedback
{
    /// <summary>Draws where a thrown object will fly, up to the first thing it would hit (3D colliders).</summary>
    [RequireComponent(typeof(LineRenderer))]
    public sealed class TrajectoryPreview : MonoBehaviour
    {
        [SerializeField, Range(2, 256)] private int points = 48;
        [SerializeField, Min(0.005f)] private float step = 0.05f;
        [SerializeField] private LayerMask obstacles = ~0;
        private LineRenderer _line;
        private LineRenderer Line => _line != null ? _line : _line = GetComponent<LineRenderer>();

        /// <summary>Returns the end of the line; <paramref name="hit"/> is true when it ends on a collider.</summary>
        public Vector3 Show(Vector3 origin, Vector3 velocity, out bool hit) => Show(origin, velocity, Physics.gravity, out hit);

        public Vector3 Show(Vector3 origin, Vector3 velocity, Vector3 gravity, out bool hit)
        {
            hit = false;
            Line.enabled = true;
            Line.positionCount = points;
            Line.SetPosition(0, origin);
            var last = origin;
            for (int i = 1; i < points; i++)
            {
                float t = i * step;
                var p = new Vector3(Ballistics.At(origin.x, velocity.x, gravity.x, t), Ballistics.At(origin.y, velocity.y, gravity.y, t), Ballistics.At(origin.z, velocity.z, gravity.z, t));
                if (Physics.Linecast(last, p, out var h, obstacles, QueryTriggerInteraction.Ignore))
                {
                    hit = true;
                    Line.positionCount = i + 1;
                    Line.SetPosition(i, h.point);
                    return h.point;
                }
                Line.SetPosition(i, p);
                last = p;
            }
            return last;
        }

        public void Hide() => Line.enabled = false;
    }
}
