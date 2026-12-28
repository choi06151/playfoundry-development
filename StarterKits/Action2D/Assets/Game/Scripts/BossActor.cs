using System;
using AIGameStudio.Combat;
using AIGameStudio.Foundation;
using AIGameStudio.Signals;
using Newtonsoft.Json;
using UnityEngine;

namespace Game
{
    /// <summary>Performs the patterns that <see cref="BossBrain"/> chooses from boss.json.</summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(Damageable))]
    public sealed class BossActor : MonoBehaviour
    {
        [SerializeField] private TextAsset data;
        [SerializeField] private PlayerActor player;
        [SerializeField] private GameObject bulletPrefab;
        [SerializeField] private SpriteRenderer body, telegraph;
        [SerializeField] private float arenaMinX = -11, arenaMaxX = 11;
        [SerializeField] private int seed = 7;

        private readonly HitArea _area = new HitArea { Team = 2 };
        private GameObjectPool _bullets;
        private Rigidbody2D _rb;
        private Damageable _d;
        private BossDef _def;
        private Vector2 _home;
        private Color _color;
        private int _dir, _shots;
        private float _activeLeft, _activeTotal;

        public BossBrain Brain { get; private set; }
        public Damageable Damageable => _d;
        public GameObjectPool Bullets => _bullets;
        public string Title => _def.Id.ToUpperInvariant();
        public int PhaseCount => _def.Phases.Count;
        public event Action Defeated;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _d = GetComponent<Damageable>();
            _def = JsonConvert.DeserializeObject<BossDef>(data.text);
            var problems = _def.Validate();
            if (problems.Count > 0) throw new InvalidOperationException("boss.json: " + string.Join("; ", problems));
            _bullets = new GameObjectPool(bulletPrefab, null, 8);
            _home = transform.position;
            _color = body.color;
            _d.Setup(_def.MaxHealth);
            _d.Health.Died += OnDied;
            NewBrain();
        }

        private void OnDestroy() { _d.Health.Died -= OnDied; _bullets.Dispose(); }
        private void OnDied() { telegraph.enabled = false; _activeLeft = 0; body.color = Color.gray; GameSignals.Cue("combat.enemy.destroy", transform.position); Defeated?.Invoke(); }

        private void NewBrain()
        {
            Brain = new BossBrain(_def, _d.Health, new Rng((ulong)seed));
            Brain.TelegraphStarted += Announce;
            Brain.AttackStarted += Begin;
            Brain.AttackEnded += _ => { telegraph.enabled = false; _activeLeft = 0; };
            Brain.PhaseStarted += p => { body.color = Color.Lerp(_color, Color.red, 0.5f); GameSignals.Cue("combat.boss.phase", transform.position); };
            telegraph.enabled = false;
        }

        private void Announce(PatternDef p, float seconds)
        {
            _dir = player.transform.position.x >= transform.position.x ? 1 : -1;
            telegraph.enabled = true;
            GameSignals.Cue("combat.danger.cue", transform.position);
            telegraph.color = new Color(1, 0.3f, 0.2f, 0.35f);
            if (p.Id == "slam") Area(Vector2.zero, Vector2.one * p.Param("radius", 2) * 2);
            else if (p.Id == "charge") Area(new Vector2(_dir * 5, 0), new Vector2(10, 1.6f));
            else Area(Vector2.zero, Vector2.one * 2.6f);
        }
        private void Area(Vector2 offset, Vector2 size) { telegraph.transform.position = (Vector2)transform.position + offset; telegraph.transform.localScale = size; }

        private void Begin(PatternDef p, float seconds)
        {
            _activeLeft = _activeTotal = seconds;
            _shots = 0;
            GameSignals.Cue("combat.boss.attack", transform.position);
            _area.Begin();
            _area.Radius = p.Id == "slam" ? p.Param("radius", 2) : 1.1f;
        }

        private Hit HitFor(Damageable t)
        {
            if (t == player.Damageable && player.Body.Motor.Dashing) player.ReportDodged();
            return new Hit { Damage = Brain.Pattern.Damage, Source = this };
        }

        private void FixedUpdate()
        {
            Brain.TargetDistance = Mathf.Abs(player.transform.position.x - transform.position.x);
            if (!player.Damageable.Health.Dead || Brain.Step != BossStep.Choosing) Brain.Tick(Time.fixedDeltaTime);
            float vx = 0;
            if (_activeLeft > 0 && !_d.Health.Dead)
            {
                _activeLeft -= Time.fixedDeltaTime;
                var p = Brain.Pattern;
                if (p.Id == "volley") Volley(p);
                else
                {
                    if (p.Id == "charge") vx = _dir * p.Param("speed", 12);
                    _area.Sweep2D(transform.position, HitFor);
                }
            }
            float x = Mathf.Clamp(_rb.position.x + vx * Time.fixedDeltaTime, arenaMinX, arenaMaxX);
            _rb.MovePosition(new Vector2(x, _home.y));
        }

        private void Volley(PatternDef p)
        {
            int count = (int)p.Param("count", 3);
            int due = Mathf.Min(count, 1 + (int)((1 - _activeLeft / _activeTotal) * count));
            for (; _shots < due; _shots++)
            {
                Vector2 to = ((Vector2)player.transform.position - (Vector2)transform.position).normalized;
                float angle = count == 1 ? 0 : (_shots / (count - 1f) - 0.5f) * p.Param("spread", 30);
                var g = _bullets.Take(transform.position, Quaternion.identity);
                g.GetComponent<Projectile>().Launch(Quaternion.Euler(0, 0, angle) * to * p.Param("speed", 8), new Hit { Damage = p.Damage, Source = this }, _d.Team, 4, b => _bullets.Return(b.gameObject));
            }
        }

        public void ResetBoss()
        {
            _d.Setup(_def.MaxHealth);
            _rb.position = _home;
            transform.position = _home;
            body.color = _color;
            _activeLeft = 0;
            NewBrain();
        }
    }
}
