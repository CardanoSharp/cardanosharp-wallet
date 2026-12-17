using System;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public abstract record Credential : IComparable<Credential>
    {
        public Bytes Hash { get; }

        private Credential(Bytes hash)
        {
            if (hash.Length != 28) throw new ArgumentException($"A credential hash is 28 bytes, not {hash.Length}.", nameof(hash));
            Hash = hash;
        }

        internal abstract uint Kind { get; }

        public sealed record KeyHash : Credential
        {
            public KeyHash(Bytes hash) : base(hash) { }
            internal override uint Kind => 0;
        }

        public sealed record ScriptHash : Credential
        {
            public ScriptHash(Bytes hash) : base(hash) { }
            internal override uint Kind => 1;
        }

        public int CompareTo(Credential? other)
        {
            if (other is null) return 1;
            if (Kind != other.Kind) return other.Kind.CompareTo(Kind);
            return LedgerOrder.Compare(Hash, other.Hash);
        }
    }

    internal static class LedgerOrder
    {
        internal static int Compare(Bytes left, Bytes right)
        {
            var a = left.ToArray();
            var b = right.ToArray();
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return a.Length.CompareTo(b.Length);
        }

        internal static int CompareRewardAccounts(Bytes left, Bytes right)
        {
            var a = left.ToArray();
            var b = right.ToArray();
            var network = (a[0] & 0x0F).CompareTo(b[0] & 0x0F);
            if (network != 0) return network;
            var leftScript = (a[0] & 0x10) != 0;
            var rightScript = (b[0] & 0x10) != 0;
            if (leftScript != rightScript) return leftScript ? -1 : 1;
            return Compare(left, right);
        }

        internal static int CompareOptional<T>(T? left, T? right, Func<T, T, int> compare) where T : class =>
            left == null ? (right == null ? 0 : -1) : right == null ? 1 : compare(left, right);

        internal static int CompareOptional<T>(T? left, T? right, Func<T, T, int> compare) where T : struct =>
            left == null ? (right == null ? 0 : -1) : right == null ? 1 : compare(left.Value, right.Value);
    }
}
