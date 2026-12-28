using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.Combat
{
    /// <summary>One attack: a visible warning, the dangerous part, then an opening for the player.</summary>
    [Serializable]
    public sealed class PatternDef
    {
        public string Id;
        public float Telegraph = 0.8f, Active = 0.5f, Recovery = 0.8f;
        public double Weight = 1, Damage = 10;
        public float MinRange, MaxRange = 999;
        /// <summary>Free numbers for the code that performs the pattern (projectile count, speed ...).</summary>
        public Dictionary<string, float> Params = new Dictionary<string, float>();
        public float Param(string name, float fallback) => Params != null && Params.TryGetValue(name, out float v) ? v : fallback;
    }

    [Serializable]
    public sealed class PhaseDef
    {
        public string Id;
        /// <summary>The phase starts when health is at or below this fraction. The first phase uses 1.</summary>
        public double AtHealth = 1;
        /// <summary>Divides all pattern times; 1.25 = 25% faster.</summary>
        public float Speed = 1;
        public float TransitionSeconds = 1;
        public List<PatternDef> Patterns = new List<PatternDef>();
    }

    [Serializable]
    public sealed class BossDef
    {
        public string Id;
        public double MaxHealth = 500;
        public List<PhaseDef> Phases = new List<PhaseDef>();

        /// <summary>Problems a designer can fix in the data; empty when usable.</summary>
        public List<string> Validate(float shortestFairTelegraph = 0.35f)
        {
            var e = new List<string>();
            if (Phases.Count == 0) e.Add("no phases");
            for (int i = 0; i < Phases.Count; i++)
            {
                var p = Phases[i];
                if (i == 0 && p.AtHealth < 1) e.Add($"{p.Id}: the first phase must start at health 1");
                if (i > 0 && p.AtHealth >= Phases[i - 1].AtHealth) e.Add($"{p.Id}: at_health must be lower than in the phase before");
                if (p.Patterns.Count == 0) e.Add($"{p.Id}: no patterns");
                if (!(p.Speed > 0)) e.Add($"{p.Id}: speed must be positive");
                foreach (var a in p.Patterns)
                    if (a.Telegraph / Math.Max(0.01f, p.Speed) < shortestFairTelegraph) e.Add($"{p.Id}/{a.Id}: telegraph {a.Telegraph / p.Speed:0.00}s is shorter than {shortestFairTelegraph:0.00}s");
            }
            return e;
        }
    }

    public enum BossStep { Choosing, Telegraph, Active, Recovery, Transition, Dead }

    /// <summary>
    /// Chooses patterns and drives their timing. Never repeats a pattern while another one is possible. A phase change waits for the running attack
    /// to end, so a warning that was shown is always followed by the attack it announced.
    /// </summary>
    public sealed class BossBrain
    {
        private readonly BossDef _def;
        private readonly Health _health;
        private readonly Rng _rng;
        private float _left;

        public BossStep Step { get; private set; } = BossStep.Choosing;
        public int PhaseIndex { get; private set; }
        public PhaseDef Phase => _def.Phases[PhaseIndex];
        public PatternDef Pattern { get; private set; }
        public float StepLeft => _left;
        /// <summary>Distance to the player, updated by the owner.</summary>
        public float TargetDistance;

        public event Action<PatternDef, float> TelegraphStarted, AttackStarted;
        public event Action<PatternDef> AttackEnded;
        public event Action<PhaseDef> PhaseStarted;

        public BossBrain(BossDef def, Health health, Rng rng)
        {
            var problems = def.Validate(0);
            if (problems.Count > 0) throw new ArgumentException($"boss '{def.Id}': {string.Join("; ", problems)}");
            _def = def; _health = health; _rng = rng;
        }

        public void Tick(float dt)
        {
            if (Step == BossStep.Dead) return;
            if (_health.Dead)
            {
                if (Step == BossStep.Active) AttackEnded?.Invoke(Pattern);
                Step = BossStep.Dead;
                return;
            }
            _left -= dt;
            for (int guard = 0; guard < 16 && _left <= 0; guard++) Advance();
        }

        private void Advance()
        {
            switch (Step)
            {
                case BossStep.Telegraph:
                    Enter(BossStep.Active, Pattern.Active);
                    AttackStarted?.Invoke(Pattern, Pattern.Active / Phase.Speed);
                    break;
                case BossStep.Active:
                    AttackEnded?.Invoke(Pattern);
                    Enter(BossStep.Recovery, Pattern.Recovery);
                    break;
                default:
                    int next = PhaseIndex;
                    while (next + 1 < _def.Phases.Count && _health.Fraction <= _def.Phases[next + 1].AtHealth) next++;
                    if (next != PhaseIndex)
                    {
                        PhaseIndex = next;
                        Step = BossStep.Transition;
                        _left = Math.Max(0.01f, Phase.TransitionSeconds);
                        PhaseStarted?.Invoke(Phase);
                        return;
                    }
                    var choice = Choose();
                    if (choice == null) { Step = BossStep.Choosing; _left = 0.2f; return; }
                    Pattern = choice;
                    Enter(BossStep.Telegraph, choice.Telegraph);
                    TelegraphStarted?.Invoke(choice, choice.Telegraph / Phase.Speed);
                    break;
            }
        }

        private void Enter(BossStep step, float seconds) { Step = step; _left += seconds / Phase.Speed; }

        private PatternDef Choose()
        {
            var t = new WeightedTable<PatternDef>();
            PatternDef last = null;
            foreach (var p in Phase.Patterns)
            {
                if (TargetDistance < p.MinRange || TargetDistance > p.MaxRange) continue;
                if (Pattern != null && p.Id == Pattern.Id) { last = p; continue; }
                t.Add(p, p.Weight);
            }
            return t.Total > 0 ? t.Roll(_rng) : last;
        }
    }
}
