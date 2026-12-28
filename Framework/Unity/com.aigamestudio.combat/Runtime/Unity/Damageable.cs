using UnityEngine;
using UnityEngine.Events;

namespace AIGameStudio.Combat
{
    /// <summary>Puts <see cref="Health"/> on a GameObject. Colliders on it and on its children are its hurtboxes.</summary>
    public class Damageable : MonoBehaviour
    {
        [SerializeField, Min(0.01f)] private float maxHealth = 100;
        [SerializeField, Min(0)] private float invincibilityAfterHit;
        [Tooltip("Hits from the same team do nothing.")]
        [SerializeField] private int team;
        [SerializeField] private UnityEvent onDied;

        private Health _health;
        /// <summary>Created on first use, so other components may subscribe in their Awake.</summary>
        public Health Health => _health ??= new Health(maxHealth, invincibilityAfterHit);
        public int Team { get => team; set => team = value; }

        private void OnEnable() => Health.Died += Raise;
        private void OnDisable() => Health.Died -= Raise;
        private void Update() => Health.Tick(Time.deltaTime);
        private void Raise() => onDied?.Invoke();

        public HitResult Take(Hit hit, int fromTeam) => fromTeam == team ? new HitResult(HitOutcome.Ignored) : Health.Take(hit);

        /// <summary>New maximum and full health; for pooled enemies whose strength depends on the wave.</summary>
        public void Setup(double max) { Health.SetMax(max); Health.Revive(); }
    }
}
