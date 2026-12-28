using System;
using UnityEngine;

namespace AIGameStudio.Combat
{
    /// <summary>
    /// Straight projectile for 2D and 3D. It casts along its path each step, so a fast one cannot pass through a thin target.
    /// The owner decides what "finished" means (return to a pool or destroy).
    /// </summary>
    public sealed class Projectile : MonoBehaviour
    {
        [SerializeField] private bool is2D = true;
        [SerializeField, Min(0.01f)] private float radius = 0.15f;
        [SerializeField] private LayerMask layers = ~0;

        private Vector3 _velocity;
        private float _life;
        private int _team, _pierce;
        private Hit _hit;
        private Action<Projectile> _finished;
        private Damageable _last;

        public event Action<Damageable, HitResult> Landed;

        public void Launch(Vector3 velocity, Hit hit, int team, float lifetime, Action<Projectile> finished, int pierce = 0)
        {
            _velocity = velocity; _hit = hit; _team = team; _life = lifetime; _finished = finished; _pierce = pierce; _last = null;
        }

        private void FixedUpdate()
        {
            if (_finished == null) return;
            float dt = Time.fixedDeltaTime;
            Vector3 step = _velocity * dt;
            Component other = null;
            if (is2D)
            {
                var h = Physics2D.CircleCast(transform.position, radius, step, step.magnitude, layers);
                if (h.collider != null) other = h.collider;
            }
            else if (Physics.SphereCast(transform.position, radius, step, out var h, step.magnitude, layers, QueryTriggerInteraction.Ignore)) other = h.collider;
            transform.position += step;
            if ((_life -= dt) <= 0) { Finish(); return; }
            if (other == null) return;
            var d = other.GetComponentInParent<Damageable>();
            if (d == null) { Finish(); return; }                                   // wall
            if (d.Team == _team || d == _last) return;
            _last = d;
            var r = d.Take(_hit, _team);
            if (r.Outcome == HitOutcome.Ignored) return;                           // invincible: fly on
            Landed?.Invoke(d, r);
            if (_pierce-- <= 0) Finish();
        }

        private void Finish() { var f = _finished; _finished = null; f?.Invoke(this); }
    }
}
