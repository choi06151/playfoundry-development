using System;
using System.Globalization;

namespace AIGameStudio.Progression
{
    /// <summary>
    /// Non-negative or negative number up to about 1e(9e15): mantissa (1..10) and a decimal exponent. About 15 correct digits, like double.
    /// Use plain double while a game stays below 1e300; it is faster and simpler.
    /// </summary>
    [Serializable]
    public readonly struct BigNum : IComparable<BigNum>, IEquatable<BigNum>
    {
        public readonly double Mantissa;
        public readonly long Exponent;

        public static readonly BigNum Zero = default;
        public static readonly BigNum One = new BigNum(1, 0);

        public BigNum(double mantissa, long exponent)
        {
            if (double.IsNaN(mantissa) || double.IsInfinity(mantissa)) throw new ArgumentException("mantissa must be finite");
            if (mantissa == 0) { Mantissa = 0; Exponent = 0; return; }
            int shift = (int)Math.Floor(Math.Log10(Math.Abs(mantissa)));
            double m = shift == 0 ? mantissa : shift > 0 ? mantissa / Pow10(shift) : mantissa * Pow10(-shift);
            if (Math.Abs(m) >= 10) { m /= 10; shift++; } else if (Math.Abs(m) < 1) { m *= 10; shift--; }
            Mantissa = m;
            Exponent = checked(exponent + shift);
        }

        // Splitting keeps the power finite for subnormal inputs.
        private static double Pow10(int n) => n <= 300 ? Math.Pow(10, n) : Math.Pow(10, 300) * Math.Pow(10, n - 300);

        public bool IsZero => Mantissa == 0;
        public int Sign => Math.Sign(Mantissa);
        public static implicit operator BigNum(double v) => new BigNum(v, 0);

        /// <summary>Infinity when the value does not fit.</summary>
        public double ToDouble()
        {
            if (Exponent > 308) return Mantissa > 0 ? double.PositiveInfinity : double.NegativeInfinity;
            if (Exponent < -330) return 0;
            return double.Parse(Mantissa.ToString("R", CultureInfo.InvariantCulture) + "E" + Exponent, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public double Log10() => Mantissa <= 0 ? double.NegativeInfinity : Math.Log10(Mantissa) + Exponent;

        public static BigNum operator -(BigNum a) => a.IsZero ? a : new BigNum(-a.Mantissa, a.Exponent);
        public static BigNum operator +(BigNum a, BigNum b)
        {
            if (a.IsZero) return b;
            if (b.IsZero) return a;
            if (a.Exponent < b.Exponent) (a, b) = (b, a);
            long d = a.Exponent - b.Exponent;
            return d > 17 ? a : new BigNum(a.Mantissa + b.Mantissa / Math.Pow(10, d), a.Exponent);
        }
        public static BigNum operator -(BigNum a, BigNum b) => a + -b;
        public static BigNum operator *(BigNum a, BigNum b) => a.IsZero || b.IsZero ? Zero : new BigNum(a.Mantissa * b.Mantissa, checked(a.Exponent + b.Exponent));
        public static BigNum operator /(BigNum a, BigNum b)
        {
            if (b.IsZero) throw new DivideByZeroException();
            return a.IsZero ? Zero : new BigNum(a.Mantissa / b.Mantissa, checked(a.Exponent - b.Exponent));
        }

        public static BigNum Pow(double b, double e) => Pow((BigNum)b, e);
        public static BigNum Pow(BigNum b, double e)
        {
            if (e == 0) return One;
            if (b.IsZero) return e > 0 ? Zero : throw new DivideByZeroException();
            if (b.Sign < 0) throw new ArgumentOutOfRangeException(nameof(b), "the base must not be negative");
            double small = Math.Pow(b.ToDouble(), e);                      // exact path while everything fits in a double
            if (b.Exponent <= 300 && small > 1e-300 && small < 1e300) return small;
            double log = b.Log10() * e;
            double whole = Math.Floor(log);
            return new BigNum(Math.Pow(10, log - whole), checked((long)whole));
        }

        public static BigNum Min(BigNum a, BigNum b) => a <= b ? a : b;
        public static BigNum Max(BigNum a, BigNum b) => a >= b ? a : b;

        public static BigNum Floor(BigNum a) => a.Exponent >= 15 ? a : (BigNum)Math.Floor(a.ToDouble());

        public int CompareTo(BigNum o)
        {
            if (Sign != o.Sign) return Sign.CompareTo(o.Sign);
            if (IsZero) return 0;
            int c = Exponent != o.Exponent ? Exponent.CompareTo(o.Exponent) * Sign : Mantissa.CompareTo(o.Mantissa);
            return c;
        }
        public static bool operator <(BigNum a, BigNum b) => a.CompareTo(b) < 0;
        public static bool operator >(BigNum a, BigNum b) => a.CompareTo(b) > 0;
        public static bool operator <=(BigNum a, BigNum b) => a.CompareTo(b) <= 0;
        public static bool operator >=(BigNum a, BigNum b) => a.CompareTo(b) >= 0;
        public static bool operator ==(BigNum a, BigNum b) => a.Equals(b);
        public static bool operator !=(BigNum a, BigNum b) => !a.Equals(b);
        public bool Equals(BigNum o) => Mantissa == o.Mantissa && Exponent == o.Exponent;
        public override bool Equals(object o) => o is BigNum b && Equals(b);
        public override int GetHashCode() => unchecked(Mantissa.GetHashCode() * 397 ^ Exponent.GetHashCode());

        /// <summary>Lossless text for save files: "1.5e42".</summary>
        public override string ToString() => Mantissa.ToString("R", CultureInfo.InvariantCulture) + "e" + Exponent.ToString(CultureInfo.InvariantCulture);

        public static bool TryParse(string s, out BigNum v)
        {
            v = Zero;
            if (string.IsNullOrWhiteSpace(s)) return false;
            int i = s.IndexOfAny(new[] { 'e', 'E' });
            string m = i < 0 ? s : s.Substring(0, i);
            long e = 0;
            if (!double.TryParse(m, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || double.IsNaN(d) || double.IsInfinity(d)) return false;
            if (i >= 0 && !long.TryParse(s.Substring(i + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out e)) return false;
            try { v = new BigNum(d, e); return true; } catch (OverflowException) { return false; }
        }
        public static BigNum Parse(string s) => TryParse(s, out var v) ? v : throw new FormatException($"'{s}' is not a number");

        private static readonly string[] Short = { "", "K", "M", "B", "T" };

        /// <summary>For the screen: 950, 1.23K, 45.6M, then aa, ab ... after T, scientific beyond zz. Rounds down, so a price never looks affordable when it is not.</summary>
        public string Format(int digits = 3)
        {
            if (IsZero) return "0";
            if (Exponent < 0) return ToDouble().ToString("0.##", CultureInfo.InvariantCulture);
            long group = Exponent / 3;
            if (group >= Short.Length + 26 * 26) return Cut(Mantissa, digits - 1) + "e" + Exponent;
            int lead = (int)(Exponent % 3);
            string suffix = group < Short.Length ? Short[group] : "" + (char)('a' + (group - Short.Length) / 26) + (char)('a' + (group - Short.Length) % 26);
            int decimals = group == 0 ? (Math.Abs(ToDouble() - Math.Round(ToDouble())) < 1e-9 ? 0 : Math.Max(0, digits - 1 - lead)) : Math.Max(0, digits - 1 - lead);
            return Cut(Mantissa * Math.Pow(10, lead), decimals) + suffix;
        }

        private static string Cut(double v, int decimals)
        {
            double p = Math.Pow(10, decimals);
            return (Math.Truncate(v * p + Math.Sign(v) * 1e-6) / p).ToString("F" + decimals, CultureInfo.InvariantCulture);
        }
    }
}
