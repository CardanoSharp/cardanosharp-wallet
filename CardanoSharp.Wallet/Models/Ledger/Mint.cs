using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record MintAssets
    {
        public IReadOnlyDictionary<Bytes, long> Entries { get; }
        public MintAssets(IEnumerable<KeyValuePair<Bytes, long>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var sorted = new SortedDictionary<Bytes, long>(AssetKeyComparer.Instance);
            foreach (var entry in entries)
            {
                if (entry.Key.Length > 32) throw new ArgumentException("Asset names must contain at most 32 bytes.", nameof(entries));
                if (entry.Value == 0) throw new ArgumentException("Mint quantities must be nonzero.", nameof(entries));
                if (sorted.ContainsKey(entry.Key)) throw new ArgumentException("Duplicate asset name.", nameof(entries));
                sorted.Add(entry.Key, entry.Value);
            }
            if (sorted.Count == 0) throw new ArgumentException("A minting policy needs at least one asset.", nameof(entries));
            Entries = new ReadOnlyDictionary<Bytes, long>(sorted);
        }

        public bool Equals(MintAssets? other) => other != null && Entries.SequenceEqual(other.Entries);
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var entry in Entries) hash = (hash * 397 ^ entry.Key.GetHashCode()) * 397 ^ entry.Value.GetHashCode();
                return hash;
            }
        }
    }

    public sealed record Mint
    {
        public IReadOnlyDictionary<Bytes, MintAssets> Entries { get; }
        public Mint(IEnumerable<KeyValuePair<Bytes, MintAssets>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var ordered = new OrderedMap<Bytes, MintAssets>();
            foreach (var entry in entries)
            {
                if (entry.Key.Length != 28 || entry.Value == null)
                    throw new ArgumentException("Policies require 28-byte IDs and non-null assets.", nameof(entries));
                if (ordered.ContainsKey(entry.Key)) throw new ArgumentException("Duplicate minting policy.", nameof(entries));
                ordered.Add(entry.Key, entry.Value);
            }
            if (ordered.Count == 0) throw new ArgumentException("Mint needs at least one policy.", nameof(entries));
            Entries = new ReadOnlyDictionary<Bytes, MintAssets>(ordered);
        }

        public bool Equals(Mint? other) => other != null && Entries.SequenceEqual(other.Entries);
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var entry in Entries) hash = (hash * 397 ^ entry.Key.GetHashCode()) * 397 ^ entry.Value.GetHashCode();
                return hash;
            }
        }
    }
}
