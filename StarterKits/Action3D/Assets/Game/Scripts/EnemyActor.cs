using System;
using System.Collections.Generic;
using AIGameStudio.AI;
using AIGameStudio.Combat;
using AIGameStudio.Foundation;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    public sealed class EnemyStats { public double Health = 40, Damage = 8; public float Speed = 3.5f, Windup = 0.5f, Scale = 1; public string Color = "#FFFFFF"; }

    /// <summary>Limits how many enemies attack at the same time, which keeps groups readable for the player.</summary>
    public sealed class AttackTurns
    {
        private readonly HashSet<object> _held = new HashSet<object>();
        public int Max = 2;
        public int Held => _held.Count;
        public bool TryTake(object who) => _held.Contains(who) || _held.Count < Max && _held.Add(who);
        public void Give(object who) => _held.Remove(who);
    }

    /// <summary>Pooled melee enemy: chase, wait for a turn, announce, strike.</summary>
    [RequireComponent(typeof(Damageable), typeof(ChaseMover))]
    public sealed class EnemyActor : MonoBehaviour, IPooled
    {
        public static readonly List<EnemyActor> Alive = new List<EnemyActor>();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] private static void ResetStatics() => Alive.Clear();

        public enum State { Chase, Wait, Windup, Strike, Stunned }

        [SerializeField] private Renderer body;
        [SerializeField] private Transform warning;
        [SerializeField] private float reach = 1.9f, waitDistance = 4;

        private readonly HitArea _area = new HitArea { Radius = 1.2f, Team = 2 };
        private Damageable _d;
        private ChaseMover _mover;
        private StateMachine<State> _fsm;
        private EnemyStats _stats;
        private PlayerActor _player;
        private AttackTurns _turns;
        private Action<EnemyActor> _died;
        private float _stun;
        private MaterialPropertyBlock _block;

        public State Current => _fsm.Current;
        public Damageable Damageable => _d;
        public ChaseMover Mover => _mover;

        private void Awake()
        {
            _d = GetComponent<Damageable>();
            _mover = GetComponent<ChaseMover>();
            _d.Health.HitTaken += OnHit;
            _d.Health.Died += OnDied;
            _fsm = new StateMachine<State>()
                .Add(State.Chase, tick: _ => _mover.MoveTo(_player.transform.position))
                .Add(State.Wait, () => _mover.Stop(), _ => Face())
                .Add(State.Windup, () => { _mover.Stop(); warning.gameObject.SetActive(true); GameSignals.Cue("combat.danger.cue", transform.position); }, _ => Face(), () => warning.gameObject.SetActive(false))
                .Add(State.Strike, Strike, exit: () => _turns.Give(this))
                .Add(State.Stunned, () => { _mover.Stop(); _turns.Give(this); })
                .WhenAny(State.Stunned, () => _stun > 0)
                .When(State.Chase, State.Windup, () => Distance < reach && !PlayerDead && _turns.TryTake(this))
                .When(State.Chase, State.Wait, () => PlayerDead || Distance < waitDistance && _turns.Held >= _turns.Max && Distance > reach)
                .When(State.Wait, State.Chase, () => !PlayerDead && (_turns.Held < _turns.Max || Distance > waitDistance + 1))
                .When(State.Windup, State.Strike, () => _fsm.TimeInState >= _stats.Windup)
                .When(State.Strike, State.Chase, () => _fsm.TimeInState >= 0.6f)
                .When(State.Stunned, State.Chase, () => _stun <= 0);
        }

        private void OnDestroy() { _d.Health.HitTaken -= OnHit; _d.Health.Died -= OnDied; }

        public void Setup(EnemyStats stats, PlayerActor player, AttackTurns turns, Action<EnemyActor> died)
        {
            _stats = stats; _player = player; _turns = turns; _died = died; _stun = 0;
            _d.Setup(stats.Health);
            _mover.Speed = stats.Speed;
            transform.localScale = Vector3.one * stats.Scale;
            warning.gameObject.SetActive(false);
            if (ColorUtility.TryParseHtmlString(stats.Color, out var c))
            {
                _block ??= new MaterialPropertyBlock();
                _block.SetColor("_BaseColor", c);
                body.SetPropertyBlock(_block);
            }
            _fsm.Start(State.Chase);
        }

        public void OnTaken() => Alive.Add(this);
        public void OnReturned() { Alive.Remove(this); _turns?.Give(this); }

        private bool PlayerDead => _player.Damageable.Health.Dead;
        private float Distance { get { var d = _player.transform.position - transform.position; d.y = 0; return d.magnitude; } }

        private void Face()
        {
            var to = _player.transform.position - transform.position;
            to.y = 0;
            if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 240 * Time.deltaTime);
        }

        private void Strike()
        {
            _area.Begin();
            _area.Sweep3D(transform.position + Vector3.up + transform.forward * 1.2f, _ => new Hit { Damage = _stats.Damage, Knockback = 8, Source = this });
        }

        private void OnHit(Hit h, HitResult r) { if (h.Critical || h.Knockback >= 10) _stun = 0.4f; }
        private void OnDied() { GameSignals.Cue("combat.enemy.destroy", transform.position); _died?.Invoke(this); }

        private void Update()
        {
            if (!_fsm.Started || _d.Health.Dead) return;
            _stun -= Time.deltaTime;
            _fsm.Tick(Time.deltaTime);
        }
    }
}
