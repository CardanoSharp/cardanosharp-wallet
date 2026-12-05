using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record Assets
    {
        public IReadOnlyDictionary<Bytes, ulong> Entries { get; }
        public Assets(IReadOnlyDictionary<Bytes, ulong> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            Entries = new ReadOnlyDictionary<Bytes, ulong>(new SortedDictionary<Bytes, ulong>(entries.ToDictionary(x => x.Key, x => x.Value), AssetKeyComparer.Instance));
            if (Entries.Keys.Any(x => x.Length > 32)) throw new ArgumentException("Asset names must contain at most 32 bytes.", nameof(entries));
        }

        public bool Equals(Assets? other) => other != null && Entries.SequenceEqual(other.Entries);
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

    public sealed record MultiAsset
    {
        public IReadOnlyDictionary<Bytes, Assets> Entries { get; }
        public MultiAsset(IReadOnlyDictionary<Bytes, Assets> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            Entries = new ReadOnlyDictionary<Bytes, Assets>(new SortedDictionary<Bytes, Assets>(entries.ToDictionary(x => x.Key, x => x.Value), AssetKeyComparer.Instance));
            if (Entries.Any(x => x.Key.Length != 28 || x.Value == null))
                throw new ArgumentException("Policies require 28-byte IDs and non-null assets.", nameof(entries));
        }

        public bool Equals(MultiAsset? other) => other != null && Entries.SequenceEqual(other.Entries);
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

    public sealed record Value
    {
        public ulong Coin { get; init; }
        public MultiAsset? MultiAsset { get; }
        internal MultiAsset? NonEmptyMultiAsset => MultiAsset != null && MultiAsset.Entries.Any(x => x.Value.Entries.Count > 0) ? MultiAsset : null;
        public Value(ulong coin, MultiAsset? multiAsset = null)
        {
            Coin = coin;
            MultiAsset = multiAsset;
        }

        public bool Equals(Value? other) => other != null && Coin == other.Coin && Equals(NonEmptyMultiAsset, other.NonEmptyMultiAsset);
        public override int GetHashCode()
        {
            unchecked { return Coin.GetHashCode() * 397 ^ (NonEmptyMultiAsset?.GetHashCode() ?? 0); }
        }
    }

    internal sealed class AssetKeyComparer : IComparer<Bytes>
    {
        internal static AssetKeyComparer Instance { get; } = new AssetKeyComparer();
        public int Compare(Bytes x, Bytes y)
        {
            var length = x.Length.CompareTo(y.Length);
            if (length != 0) return length;
            var left = x.ToArray();
            var right = y.ToArray();
            for (var i = 0; i < left.Length; i++)
            {
                var order = left[i].CompareTo(right[i]);
                if (order != 0) return order;
            }
            return 0;
        }
    }
}
