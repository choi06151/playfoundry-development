using System;

namespace AIGameStudio.Combat
{
    public enum HitOutcome { Damaged, Killed, Blocked, Ignored }

    /// <summary>One attempt to hurt something. Direction and knockback are plain numbers for the presentation layer.</summary>
    public struct Hit
    {
        public double Damage;
        /// <summary>For resistances, e.g. "fire". Empty = physical.</summary>
        public string Element;
        public bool Critical;
        /// <summary>Damage over time and similar effects go through invincibility frames.</summary>
        public bool IgnoresInvincibility;
        public float Knockback;
        public object Source;
    }

    public readonly struct HitResult
    {
        public readonly HitOutcome Outcome;
        public readonly double ToShield, ToHealth;
        public readonly bool Critical;
        public HitResult(HitOutcome outcome, double toShield = 0, double toHealth = 0, bool critical = false) { Outcome = outcome; ToShield = toShield; ToHealth = toHealth; Critical = critical; }
        public bool Landed => Outcome == HitOutcome.Damaged || Outcome == HitOutcome.Killed;
        public double Total => ToShield + ToHealth;
    }

    /// <summary>Hit points, shield and invincibility. Knows nothing about visuals: listeners react to the events.</summary>
    public sealed class Health
    {
        public double Max { get; private set; }
        public double Current { get; private set; }
        public double Shield { get; private set; }
        public bool Dead { get; private set; }
        /// <summary>Seconds of invincibility after a hit that landed.</summary>
        public float InvincibilityAfterHit;
        public float InvincibleFor { get; private set; }
        /// <summary>While true every hit is blocked (parry, guard).</summary>
        public bool Guarding;

        public event Action<Hit, HitResult> HitTaken;
        public event Action Died;
        public event Action Changed;

        public Health(double max, float invincibilityAfterHit = 0)
        {
            if (!(max > 0)) throw new ArgumentOutOfRangeException(nameof(max));
            Max = Current = max;
            InvincibilityAfterHit = invincibilityAfterHit;
        }

        public double Fraction => Current / Max;

        public HitResult Take(Hit hit)
        {
            if (Dead || !(hit.Damage >= 0)) return new HitResult(HitOutcome.Ignored);
            if (InvincibleFor > 0 && !hit.IgnoresInvincibility) return new HitResult(HitOutcome.Ignored);
            if (Guarding && !hit.IgnoresInvincibility)
            {
                var blocked = new HitResult(HitOutcome.Blocked);
                HitTaken?.Invoke(hit, blocked);
                return blocked;
            }
            double shield = Math.Min(Shield, hit.Damage), hp = Math.Min(Current, hit.Damage - shield);
            Shield -= shield;
            Current -= hp;
            Dead = Current <= 0;
            if (!hit.IgnoresInvincibility) InvincibleFor = Math.Max(InvincibleFor, InvincibilityAfterHit);
            var r = new HitResult(Dead ? HitOutcome.Killed : HitOutcome.Damaged, shield, hp, hit.Critical);
            Changed?.Invoke();
            HitTaken?.Invoke(hit, r);
            if (Dead) Died?.Invoke();
            return r;
        }

        public double Heal(double amount)
        {
            if (Dead || !(amount > 0)) return 0;
            double healed = Math.Min(amount, Max - Current);
            Current += healed;
            Changed?.Invoke();
            return healed;
        }

        public void AddShield(double amount) { if (!Dead && amount > 0) { Shield += amount; Changed?.Invoke(); } }

        /// <summary>For dashes. Keeps the longer of the running and the new time.</summary>
        public void MakeInvincible(float seconds) => InvincibleFor = Math.Max(InvincibleFor, seconds);

        public void SetMax(double max, bool keepFraction = true)
        {
            if (!(max > 0)) throw new ArgumentOutOfRangeException(nameof(max));
            double f = Fraction;
            Max = max;
            if (!Dead) Current = keepFraction ? max * f : Math.Min(Current, max);
            Changed?.Invoke();
        }

        public void Revive(double fraction = 1)
        {
            Dead = false;
            Shield = 0;
            InvincibleFor = 0;
            Current = Max * Math.Max(0.0001, Math.Min(1, fraction));
            Changed?.Invoke();
        }

        public void Tick(float dt) { if (InvincibleFor > 0) InvincibleFor = Math.Max(0, InvincibleFor - dt); }
    }
}
