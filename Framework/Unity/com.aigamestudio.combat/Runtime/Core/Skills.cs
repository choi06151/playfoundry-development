using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.Combat
{
    /// <summary>Data of one skill. References are ids that the game maps to its own assets, so this stays free of engine types.</summary>
    [Serializable]
    public sealed class SkillDef
    {
        public string SkillId;
        /// <summary>self | target | area | projectile | direction</summary>
        public string TargetType = "target";
        public float Cooldown = 1;
        public double ResourceCost;
        public double DamageMultiplier = 1;
        public float Windup, Active = 0.1f, Recovery = 0.2f;
        public float Range = 1.5f, Radius = 1;
        public string Element = "";
        public List<string> StatusIds = new List<string>();
        public string AnimationReference, VfxReference, SfxReference;
    }

    public enum SkillPhase { None, Windup, Active, Recovery }
    public enum SkillRefusal { None, Unknown, Busy, Cooldown, Resource, Condition }

    /// <summary>
    /// Cooldowns, cost and the windup / active / recovery phases of the skills of one character. It decides when a skill acts, not what it does:
    /// subscribe to Activated. A game with one or two attacks can use <see cref="Cooldown"/> alone.
    /// </summary>
    public sealed class SkillRunner
    {
        private readonly Dictionary<string, SkillDef> _defs = new Dictionary<string, SkillDef>();
        private readonly Dictionary<string, float> _cooldowns = new Dictionary<string, float>();
        private readonly List<string> _ids = new List<string>();
        private float _phaseLeft;

        public double Resource;
        public Func<SkillDef, bool> Condition;
        public SkillDef Current { get; private set; }
        public SkillPhase Phase { get; private set; }

        public event Action<SkillDef> Started, Activated, Finished;

        public SkillRunner(IEnumerable<SkillDef> skills, double resource = 0)
        {
            foreach (var s in skills) { _defs.Add(s.SkillId, s); _cooldowns[s.SkillId] = 0; _ids.Add(s.SkillId); }
            Resource = resource;
        }

        public float CooldownLeft(string id) => _cooldowns.TryGetValue(id, out float v) ? v : 0;

        public SkillRefusal Check(string id)
        {
            if (!_defs.TryGetValue(id, out var d)) return SkillRefusal.Unknown;
            if (Phase != SkillPhase.None) return SkillRefusal.Busy;
            if (_cooldowns[id] > 0) return SkillRefusal.Cooldown;
            if (Resource < d.ResourceCost) return SkillRefusal.Resource;
            return Condition != null && !Condition(d) ? SkillRefusal.Condition : SkillRefusal.None;
        }

        public bool TryUse(string id)
        {
            if (Check(id) != SkillRefusal.None) return false;
            Current = _defs[id];
            Resource -= Current.ResourceCost;
            _cooldowns[id] = Current.Cooldown;
            Phase = SkillPhase.Windup;
            _phaseLeft = Current.Windup;
            Started?.Invoke(Current);
            Advance();
            return true;
        }

        /// <summary>Stagger or death. The cooldown stays spent.</summary>
        public void Interrupt()
        {
            if (Phase == SkillPhase.None) return;
            var d = Current;
            Phase = SkillPhase.None;
            Current = null;
            Finished?.Invoke(d);
        }

        public void Tick(float dt)
        {
            foreach (var id in _ids) if (_cooldowns[id] > 0) _cooldowns[id] = Math.Max(0, _cooldowns[id] - dt);
            if (Phase == SkillPhase.None) return;
            _phaseLeft -= dt;
            Advance();
        }

        private void Advance()
        {
            while (Phase != SkillPhase.None && _phaseLeft <= 0)
            {
                var d = Current;
                if (Phase == SkillPhase.Windup) { Phase = SkillPhase.Active; _phaseLeft += d.Active; Activated?.Invoke(d); }
                else if (Phase == SkillPhase.Active) { Phase = SkillPhase.Recovery; _phaseLeft += d.Recovery; }
                else { Phase = SkillPhase.None; Current = null; Finished?.Invoke(d); }
            }
        }
    }

    /// <summary>Counts attacks that follow each other inside a time window and says which step of the combo comes next.</summary>
    public sealed class ComboCounter
    {
        private readonly int _steps;
        private readonly float _window;
        private float _left;
        public int Step { get; private set; }
        public ComboCounter(int steps, float window) { _steps = steps; _window = window; }
        /// <summary>0-based step of this attack.</summary>
        public int Next()
        {
            int s = _left > 0 ? Step : 0;
            Step = (s + 1) % _steps;
            _left = _window;
            return s;
        }
        public void Tick(float dt) { if (_left > 0 && (_left -= dt) <= 0) Step = 0; }
    }
}
