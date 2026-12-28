using System;
using System.Collections.Generic;
using AIGameStudio.Foundation;

namespace AIGameStudio.Combat
{
    /// <summary>
    /// damage = attack * skill multiplier * (crit ? crit multiplier : 1) * K / (K + defense) * (1 - resistance)
    /// The K / (K + defense) form never reaches zero or goes negative, unlike attack - defense. A game with another rule passes its own function instead.
    /// </summary>
    public static class DamageFormula
    {
        public static double Reduction(double defense, double k = 100) => k / (k + Math.Max(0, defense));

        public static Hit Roll(Rng rng, double attack, double multiplier = 1, double critChance = 0, double critMult = 2, double defense = 0,
            string element = "", IReadOnlyDictionary<string, double> resistance = null, double k = 100)
        {
            bool crit = critChance > 0 && rng.Chance(critChance);
            double d = attack * multiplier * (crit ? critMult : 1) * Reduction(defense, k);
            if (resistance != null && resistance.TryGetValue(element ?? "", out double r)) d *= 1 - Math.Max(-1, Math.Min(1, r));
            return new Hit { Damage = d, Critical = crit, Element = element };
        }

        /// <summary>Average of many rolls; use it for balance checks and tooltips.</summary>
        public static double Expected(double attack, double multiplier, double critChance, double critMult, double defense, double k = 100) =>
            attack * multiplier * (1 + Math.Max(0, Math.Min(1, critChance)) * (critMult - 1)) * Reduction(defense, k);
    }
}
