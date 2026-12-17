using System;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public sealed record Anchor : IComparable<Anchor>
    {
        public const int MaxUrlBytes = 128;
        internal static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

        public string Url { get; }
        public Bytes DataHash { get; }

        public Anchor(string url, Bytes dataHash)
        {
            if (url == null) throw new ArgumentNullException(nameof(url));
            int length;
            try { length = StrictUtf8.GetByteCount(url); }
            catch (ArgumentException e) { throw new ArgumentException("An anchor URL must be valid Unicode text.", nameof(url), e); }
            if (length > MaxUrlBytes) throw new ArgumentException($"An anchor URL is at most {MaxUrlBytes} UTF-8 bytes, not {length}.", nameof(url));
            if (dataHash.Length != 32) throw new ArgumentException($"An anchor data hash is 32 bytes, not {dataHash.Length}.", nameof(dataHash));
            Url = url;
            DataHash = dataHash;
        }

        public int CompareTo(Anchor? other)
        {
            if (other is null) return 1;
            var url = LedgerOrder.Compare(new Bytes(System.Text.Encoding.UTF8.GetBytes(Url)), new Bytes(System.Text.Encoding.UTF8.GetBytes(other.Url)));
            return url != 0 ? url : LedgerOrder.Compare(DataHash, other.DataHash);
        }
    }

    public sealed record Constitution : IComparable<Constitution>
    {
        public Anchor Anchor { get; }
        public Bytes? ScriptHash { get; }

        public Constitution(Anchor anchor, Bytes? scriptHash = null)
        {
            if (scriptHash.HasValue && scriptHash.Value.Length != 28)
                throw new ArgumentException($"A guardrail script hash is 28 bytes, not {scriptHash.Value.Length}.", nameof(scriptHash));
            Anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
            ScriptHash = scriptHash;
        }

        public int CompareTo(Constitution? other)
        {
            if (other is null) return 1;
            var anchor = Anchor.CompareTo(other.Anchor);
            return anchor != 0 ? anchor : LedgerOrder.CompareOptional(ScriptHash, other.ScriptHash, LedgerOrder.Compare);
        }
    }
}
