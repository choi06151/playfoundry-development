using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.Combat
{
    public enum StackRule { Refresh, Stack, Ignore }

    /// <summary>Data of a buff or debuff.</summary>
    [Serializable]
    public sealed class StatusDef
    {
        public string Id;
        public float Duration = 3;
        public StackRule Rule = StackRule.Refresh;
        public int MaxStacks = 5;
        /// <summary>Applied while active, once per stack.</summary>
        public List<StatModifier> Modifiers = new List<StatModifier>();
        /// <summary>Damage per second and stack. Negative heals.</summary>
        public double DamagePerSecond;
        public float TickInterval = 0.5f;
        public string Element = "";
    }

    /// <summary>Runs the effects on one target. Modifiers go to its StatSheet, periodic damage to its Health.</summary>
    public sealed class StatusController
    {
        private sealed class Active { public StatusDef Def; public float Left, Next; public int Stacks; }

        private readonly Dictionary<string, Active> _active = new Dictionary<string, Active>();
        private readonly List<string> _ended = new List<string>();
        private readonly List<Active> _run = new List<Active>();
        private readonly StatSheet _stats;
        private readonly Health _health;

        public event Action<StatusDef, int> Applied;
        public event Action<StatusDef> Ended;

        public StatusController(StatSheet stats, Health health) { _stats = stats; _health = health; }

        public int Stacks(string id) => _active.TryGetValue(id, out var a) ? a.Stacks : 0;
        public float TimeLeft(string id) => _active.TryGetValue(id, out var a) ? a.Left : 0;

        public void Apply(StatusDef def)
        {
            if (_active.TryGetValue(def.Id, out var a))
            {
                if (def.Rule == StackRule.Ignore) return;
                a.Left = def.Duration;
                if (def.Rule == StackRule.Stack) a.Stacks = Math.Min(def.MaxStacks, a.Stacks + 1);
            }
            else _active[def.Id] = a = new Active { Def = def, Left = def.Duration, Next = def.TickInterval, Stacks = 1 };
            if (_stats != null && def.Modifiers.Count > 0)
            {
                var mods = new List<StatModifier>();
                for (int i = 0; i < a.Stacks; i++) mods.AddRange(def.Modifiers);
                _stats.Set(def.Id, mods);
            }
            Applied?.Invoke(def, a.Stacks);
        }

        public bool Remove(string id)
        {
            if (!_active.TryGetValue(id, out var a)) return false;
            _active.Remove(id);
            _stats?.Remove(id);
            Ended?.Invoke(a.Def);
            return true;
        }

        public void Clear() { foreach (var id in new List<string>(_active.Keys)) Remove(id); }

        public void Tick(float dt)
        {
            _ended.Clear();
            _run.Clear();
            _run.AddRange(_active.Values);                              // damage may kill the target, and its listeners may clear the effects
            foreach (var a in _run)
            {
                if (!_active.TryGetValue(a.Def.Id, out var now) || now != a) continue;
                float span = Math.Min(dt, a.Left);
                a.Left -= dt;
                if (a.Def.DamagePerSecond != 0 && _health != null)
                {
                    a.Next -= span;
                    while (a.Next <= 1e-5f)
                    {
                        a.Next += a.Def.TickInterval;
                        double amount = a.Def.DamagePerSecond * a.Def.TickInterval * a.Stacks;
                        if (amount > 0) _health.Take(new Hit { Damage = amount, Element = a.Def.Element, IgnoresInvincibility = true, Source = a.Def });
                        else _health.Heal(-amount);
                    }
                }
                if (a.Left <= 1e-5f) _ended.Add(a.Def.Id);
            }
            foreach (var id in _ended) Remove(id);
        }
    }
}
