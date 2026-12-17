using System;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record UnitInterval : IComparable<UnitInterval>
    {
        public ulong Numerator { get; }
        public ulong Denominator { get; }

        public UnitInterval(ulong numerator, ulong denominator)
        {
            if (denominator == 0) throw new ArgumentOutOfRangeException(nameof(denominator), "A unit interval needs a positive denominator.");
            if (numerator > denominator) throw new ArgumentOutOfRangeException(nameof(numerator), $"A unit interval is at most 1, not {numerator}/{denominator}.");
            Numerator = numerator;
            Denominator = denominator;
        }

        public int CompareTo(UnitInterval? other) =>
            other is null ? 1 : Numerator != other.Numerator ? Numerator.CompareTo(other.Numerator) : Denominator.CompareTo(other.Denominator);

        public override string ToString() => Numerator + "/" + Denominator;
    }

    public sealed record NonnegativeInterval : IComparable<NonnegativeInterval>
    {
        public ulong Numerator { get; }
        public ulong Denominator { get; }

        public NonnegativeInterval(ulong numerator, ulong denominator)
        {
            if (denominator == 0) throw new ArgumentOutOfRangeException(nameof(denominator), "A nonnegative interval needs a positive denominator.");
            Numerator = numerator;
            Denominator = denominator;
        }

        public int CompareTo(NonnegativeInterval? other) =>
            other is null ? 1 : Numerator != other.Numerator ? Numerator.CompareTo(other.Numerator) : Denominator.CompareTo(other.Denominator);

        public override string ToString() => Numerator + "/" + Denominator;
    }
}
