using System;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Connects input, movement and combat of the player. Numbers live in the serialized fields and in <see cref="PlatformerConfig"/>.</summary>
    [RequireComponent(typeof(PlatformerBody2D), typeof(Damageable))]
    public sealed class PlayerActor : MonoBehaviour
    {
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private TimeControl time;
        [SerializeField] private CameraRig rig;
        [SerializeField] private Transform visual;
        [SerializeField] private SpriteRenderer slash;
        [Header("Attack")]
        [SerializeField] private HitArea hitArea = new HitArea { Radius = 1.1f, Team = 1 };
        [SerializeField] private float attackDamage = 12, attackReach = 1.1f, attackSeconds = 0.12f, attackRecovery = 0.14f, comboWindow = 0.45f, finisherMultiplier = 1.8f;
        [Header("Dodge")]
        [SerializeField] private float dashInvincibility = 0.22f, perfectDodgeSlow = 0.3f, perfectDodgeSeconds = 0.6f;

        private PlatformerBody2D _body;
        private Damageable _damageable;
        private ComboCounter _combo;
        private InputBuffer _attack;
        private float _active, _recover;
        private int _step;

        public Damageable Damageable => _damageable;
        public PlatformerBody2D Body => _body;
        /// <summary>An attack passed through the player during a dash.</summary>
        public event Action PerfectDodge;
        public event Action<HitResult> HitLanded;

        private void Awake()
        {
            _body = GetComponent<PlatformerBody2D>();
            _damageable = GetComponent<Damageable>();
            _combo = new ComboCounter(3, comboWindow);
        }

        private void OnEnable()
        {
            input.Pressed += OnPressed;
            input.Released += OnReleased;
            _body.Motor.Dashed += OnDashed;
            _body.Motor.Jumped += OnJumped;
            _body.Motor.Landed += OnLanded;
            _damageable.Health.HitTaken += OnHit;
        }

        private void OnDisable()
        {
            input.Pressed -= OnPressed;
            input.Released -= OnReleased;
            _body.Motor.Dashed -= OnDashed;
            _body.Motor.Jumped -= OnJumped;
            _body.Motor.Landed -= OnLanded;
            _damageable.Health.HitTaken -= OnHit;
        }

        private void OnPressed(string action)
        {
            if (_damageable.Health.Dead || GameSignals.ScreenCoversGame) return;
            if (action == PlayerInputSource.Jump) _body.Motor.PressJump();
            else if (action == PlayerInputSource.Attack) _attack.Press(0.15f);
            else if (action == PlayerInputSource.Dash) _body.Motor.TryDash(Mathf.Abs(input.Move.x) > 0.1f ? (int)Mathf.Sign(input.Move.x) : 0);
        }
        private void OnReleased(string action) { if (action == PlayerInputSource.Jump) _body.Motor.ReleaseJump(); }
        private void OnDashed() { _damageable.Health.MakeInvincible(dashInvincibility); GameSignals.Cue("movement.dash", transform.position); }
        private void OnJumped() => GameSignals.Cue("movement.jump", transform.position);
        private void OnLanded() => GameSignals.Cue("movement.land", transform.position);

        private void OnHit(Hit hit, HitResult r)
        {
            if (!r.Landed) return;
            _active = _recover = 0;
            _body.Motor.Knockback((hit.Source is Component c && c.transform.position.x > transform.position.x ? -1 : 1) * 7, 6);
            rig.Shake(0.6f);
            time.HitStop(0.06f);
            GameSignals.Cue("combat.player.hurt", transform.position);
        }

        /// <summary>Called by attacks that reached the player and were ignored.</summary>
        public void ReportDodged()
        {
            if (!_body.Motor.Dashing && _damageable.Health.InvincibleFor <= 0) return;
            time.Slow(perfectDodgeSlow, perfectDodgeSeconds);
            PerfectDodge?.Invoke();
        }

        private void Update()
        {
            bool dead = _damageable.Health.Dead;
            _body.MoveInput = dead ? 0 : input.Move.x * (_active > 0 && _body.Grounded ? 0.25f : 1);
            _combo.Tick(Time.deltaTime);
            _attack.Tick(Time.deltaTime);
            _recover -= Time.deltaTime;
            if (!dead && _active <= 0 && _recover <= 0 && _attack.Consume())
            {
                _step = _combo.Next();
                _active = attackSeconds;
                hitArea.Begin();
                GameSignals.Cue("combat.sword.swing", transform.position);
            }
            visual.localScale = new Vector3(_body.Motor.Facing * (_body.Motor.Dashing ? 1.4f : 1), _body.Motor.Dashing ? 0.7f : 1, 1);
            slash.enabled = _active > 0;
            slash.transform.localPosition = new Vector3(_body.Motor.Facing * attackReach, 0, 0);
        }

        private void FixedUpdate()
        {
            if (_active <= 0) return;
            _active -= Time.fixedDeltaTime;
            if (_active <= 0) _recover = attackRecovery;
            float mult = _step == 2 ? finisherMultiplier : 1;
            hitArea.Sweep2D((Vector2)transform.position + new Vector2(_body.Motor.Facing * attackReach, 0),
                _ => new Hit { Damage = attackDamage * mult, Critical = _step == 2, Knockback = 4 * mult, Source = this },
                (d, r) =>
                {
                    HitLanded?.Invoke(r);
                    if (!r.Landed) return;
                    time.HitStop(_step == 2 ? 0.07f : 0.03f);
                    rig.Shake(0.2f * mult);
                    GameSignals.Cue(r.Critical ? "combat.hit.critical" : "combat.enemy.hit", d.transform.position);
                });
        }

        public void Respawn(Vector2 position)
        {
            _damageable.Health.Revive();
            _body.Teleport(position);
            _active = _recover = 0;
        }
    }
}
