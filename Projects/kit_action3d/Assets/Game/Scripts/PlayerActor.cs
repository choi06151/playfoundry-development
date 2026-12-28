using System;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Third-person player: input to movement, combo, skill and dash.</summary>
    [RequireComponent(typeof(ThirdPersonBody), typeof(Damageable))]
    public sealed class PlayerActor : MonoBehaviour
    {
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private CameraRig rig;
        [SerializeField] private TimeControl time;
        [SerializeField] private Transform swing;
        [SerializeField] private HitArea hitArea = new HitArea { Radius = 1.3f, Team = 1 };
        [SerializeField] private float attackDamage = 14, reach = 1.4f, attackSeconds = 0.14f, attackRecovery = 0.16f, finisherMultiplier = 1.8f, assistRange = 3.5f;
        [SerializeField] private float dashInvincibility = 0.28f;

        private readonly HitArea _nova = new HitArea { Team = 1 };
        private ThirdPersonBody _body;
        private Damageable _damageable;
        private ComboCounter _combo;
        private InputBuffer _attack;
        private SkillRunner _skills;
        private SkillDef _skill;
        private float _active, _recover;
        private int _step;

        public Damageable Damageable => _damageable;
        public ThirdPersonBody Body => _body;
        public SkillRunner Skills => _skills;
        public event Action<HitResult> HitLanded;

        private void Awake()
        {
            _body = GetComponent<ThirdPersonBody>();
            _damageable = GetComponent<Damageable>();
            _combo = new ComboCounter(3, 0.5f);
        }

        public void Setup(SkillDef skill)
        {
            _skill = skill;
            _skills = new SkillRunner(new[] { skill });
            _skills.Activated += Nova;
        }

        private void OnEnable() { input.Pressed += OnPressed; _body.Dashed += OnDashed; _body.Jumped += OnJumped; _damageable.Health.HitTaken += OnHit; }
        private void OnDisable() { input.Pressed -= OnPressed; _body.Dashed -= OnDashed; _body.Jumped -= OnJumped; _damageable.Health.HitTaken -= OnHit; }
        private void OnDashed() { _damageable.Health.MakeInvincible(dashInvincibility); GameSignals.Cue("movement.dash", transform.position); }
        private void OnJumped() => GameSignals.Cue("movement.jump", transform.position);

        private Vector3 WorldMove => rig.PlanarRotation * new Vector3(input.Move.x, 0, input.Move.y);

        private void OnPressed(string action)
        {
            if (_damageable.Health.Dead || GameSignals.ScreenCoversGame) return;
            switch (action)
            {
                case PlayerInputSource.Jump: _body.TryJump(); break;
                case PlayerInputSource.Dash: if (_body.TryDash(WorldMove)) _active = 0; break;
                case PlayerInputSource.Attack: _attack.Press(0.2f); break;
                case PlayerInputSource.Skill: _skills.TryUse(_skill.SkillId); break;
            }
        }

        private void OnHit(Hit hit, HitResult r)
        {
            if (!r.Landed) return;
            rig.Shake(0.5f);
            GameSignals.Cue("combat.player.hurt", transform.position);
            if (hit.Source is Component c) { var away = transform.position - c.transform.position; away.y = 0; _body.Knockback(away.normalized * hit.Knockback); }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            bool dead = _damageable.Health.Dead;
            if (!GameSignals.ScreenCoversGame) rig.Look(input.Look);
            _combo.Tick(dt);
            _attack.Tick(dt);
            _skills.Tick(dt);
            _recover -= dt;
            bool busy = _active > 0 || _skills.Phase != SkillPhase.None;
            _body.MoveInput = dead ? Vector3.zero : WorldMove * (busy ? 0.3f : 1);
            if (!dead && !busy && _recover <= 0 && !_body.Dashing && _attack.Consume())
            {
                _step = _combo.Next();
                _active = attackSeconds;
                hitArea.Begin();
                Aim();
                GameSignals.Cue("combat.sword.swing", transform.position);
            }
            swing.gameObject.SetActive(_active > 0);
        }

        /// <summary>Turns to the nearest enemy in front, because aiming a melee swing with a stick is imprecise.</summary>
        private void Aim()
        {
            Transform best = null;
            float bestScore = assistRange;
            foreach (var e in EnemyActor.Alive)
            {
                var to = e.transform.position - transform.position;
                to.y = 0;
                var wanted = WorldMove.sqrMagnitude > 0.05f ? WorldMove : transform.forward;
                float score = to.magnitude * (1 + Vector3.Angle(wanted, to) / 90);
                if (score < bestScore) { bestScore = score; best = e.transform; }
            }
            if (best == null) return;
            var d = best.position - transform.position;
            d.y = 0;
            if (d.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(d);
        }

        private void FixedUpdate()
        {
            if (_active <= 0) return;
            if ((_active -= Time.fixedDeltaTime) <= 0) _recover = attackRecovery;
            float mult = _step == 2 ? finisherMultiplier : 1;
            hitArea.Sweep3D(transform.position + Vector3.up + transform.forward * reach, _ => new Hit { Damage = attackDamage * mult, Critical = _step == 2, Knockback = 5 * mult, Source = this }, Landed);
        }

        private void Nova(SkillDef s)
        {
            _nova.Radius = s.Radius;
            _nova.Begin();
            _nova.Sweep3D(transform.position + Vector3.up, _ => new Hit { Damage = attackDamage * s.DamageMultiplier, Knockback = 10, Source = this }, Landed);
            rig.Shake(0.4f);
            GameSignals.Cue("combat.magic.nova", transform.position);
        }

        private void Landed(Damageable d, HitResult r)
        {
            HitLanded?.Invoke(r);
            if (!r.Landed) return;
            time.HitStop(_step == 2 ? 0.06f : 0.03f);
            GameSignals.Cue(r.Critical ? "combat.hit.critical" : "combat.enemy.hit", d.transform.position);
        }

        public void Respawn(Vector3 position) { _damageable.Health.Revive(); _body.Teleport(position); _active = _recover = 0; _skills.Interrupt(); }
    }
}
