using System;
using AIGameStudio.Combat;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Walks to the player and hurts on contact, with a pause between hits.</summary>
    [RequireComponent(typeof(Damageable), typeof(Rigidbody2D))]
    public sealed class Enemy : MonoBehaviour
    {
        private Damageable _self, _target;
        private Rigidbody2D _body;
        private float _speed, _damage, _cooldown, _reach;

        public string Kind { get; private set; }
        public Damageable Damageable => _self != null ? _self : _self = GetComponent<Damageable>();
        public event Action<Enemy> Died;

        public void Setup(string kind, EnemyData data, double healthScale, Damageable target)
        {
            Kind = kind;
            _body = GetComponent<Rigidbody2D>();
            _target = target;
            _speed = (float)data.Speed; _damage = (float)data.Damage; _reach = (float)data.Scale * 0.5f + 0.45f; _cooldown = 0.6f;
            transform.localScale = Vector3.one * (float)data.Scale;
            Damageable.Setup(data.Health * healthScale);
            Damageable.Health.Died += Die;
            Damageable.Health.HitTaken += Hurt;
        }

        private void OnDestroy() { if (_self == null) return; _self.Health.Died -= Die; _self.Health.HitTaken -= Hurt; }
        private void Hurt(Hit hit, HitResult r) { if (r.Landed) GameSignals.Cue("combat.enemy.hit", transform.position); }
        private void Die() { GameSignals.Cue("combat.enemy.destroy", transform.position); Died?.Invoke(this); Destroy(gameObject); }

        private void FixedUpdate()
        {
            if (_target == null) return;
            Vector2 to = (Vector2)_target.transform.position - _body.position;
            float d = to.magnitude;
            _body.linearVelocity = d > _reach * 0.9f ? to / d * _speed : Vector2.zero;
            if ((_cooldown -= Time.fixedDeltaTime) > 0 || d > _reach) return;
            _cooldown = 1;
            _target.Take(new Hit { Damage = _damage }, Damageable.Team);
        }
    }
}
