using AIGameStudio.Combat;
using AIGameStudio.Foundation;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Patrols, chases, stops to announce an attack, strikes. Four states in one state machine.</summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(Damageable))]
    public sealed class WalkerEnemy : MonoBehaviour
    {
        private enum State { Patrol, Chase, Windup, Strike, Stunned }

        [SerializeField] private PlayerActor player;
        [SerializeField] private SpriteRenderer body;
        [SerializeField] private float patrolDistance = 2.5f, patrolSpeed = 1.5f, chaseSpeed = 3.2f, sight = 6, reach = 1.3f, windup = 0.45f, damage = 10;
        [SerializeField] private Color normal = new Color(0.9f, 0.5f, 0.3f), warning = new Color(1, 0.95f, 0.3f);

        private readonly HitArea _area = new HitArea { Radius = 0.9f, Team = 2 };
        private StateMachine<State> _fsm;
        private Rigidbody2D _rb;
        private Damageable _d;
        private Vector2 _home;
        private float _vx, _stun;
        private int _dir = 1;

        public string CurrentState => _fsm.Current.ToString();
        public Damageable Damageable => _d;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _d = GetComponent<Damageable>();
            _home = transform.position;
            _fsm = new StateMachine<State>()
                .Add(State.Patrol, tick: _ => { if ((transform.position.x - _home.x) * _dir > patrolDistance) _dir = -_dir; _vx = _dir * patrolSpeed; })
                .Add(State.Chase, tick: _ => { _dir = ToPlayer > 0 ? 1 : -1; _vx = _dir * chaseSpeed; })
                .Add(State.Windup, () => { _vx = 0; body.color = warning; GameSignals.Cue("combat.danger.cue", transform.position); }, exit: () => body.color = normal)
                .Add(State.Strike, Strike)
                .Add(State.Stunned, () => _vx = 0)
                .WhenAny(State.Stunned, () => _stun > 0)
                .When(State.Patrol, State.Chase, () => SeesPlayer)
                .When(State.Chase, State.Windup, () => Mathf.Abs(ToPlayer) < reach && Mathf.Abs(player.transform.position.y - transform.position.y) < 1.2f)
                .When(State.Chase, State.Patrol, () => !SeesPlayer)
                .When(State.Windup, State.Strike, () => _fsm.TimeInState >= windup)
                .When(State.Strike, State.Chase, () => _fsm.TimeInState >= 0.5f)
                .When(State.Stunned, State.Chase, () => _stun <= 0);
            _fsm.Start(State.Patrol);
        }

        private float ToPlayer => player.transform.position.x - transform.position.x;
        private bool SeesPlayer => !player.Damageable.Health.Dead && Vector2.Distance(player.transform.position, transform.position) < sight;

        private void OnEnable() { _d.Health.HitTaken += OnHit; _d.Health.Died += OnDied; }
        private void OnDisable() { _d.Health.HitTaken -= OnHit; _d.Health.Died -= OnDied; }

        private void OnHit(Hit hit, HitResult r)
        {
            _stun = 0.25f;
            if (hit.Source is Component c) _rb.linearVelocity = new Vector2(Mathf.Sign(transform.position.x - c.transform.position.x) * hit.Knockback, 2);
        }
        private void OnDied() { GameSignals.Cue("combat.enemy.destroy", transform.position); gameObject.SetActive(false); }

        private void Strike()
        {
            _vx = 0;
            _area.Begin();
            _area.Sweep2D((Vector2)transform.position + Vector2.right * _dir * 0.8f, t =>
            {
                if (t == player.Damageable && player.Body.Motor.Dashing) player.ReportDodged();
                return new Hit { Damage = damage, Source = this };
            });
        }

        private void FixedUpdate()
        {
            _stun -= Time.fixedDeltaTime;
            _fsm.Tick(Time.fixedDeltaTime);
            if (_stun <= 0) _rb.linearVelocity = new Vector2(_vx, _rb.linearVelocity.y);
        }

        public void Respawn() { gameObject.SetActive(true); transform.position = _home; _d.Health.Revive(); _stun = 0; _fsm.Go(State.Patrol); }
    }
}
