using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum RedeemerTag
    {
        Spend = 0,
        Mint = 1,
        Cert = 2,
        Reward = 3,
        Vote = 4,
        Propose = 5
    }

    public sealed record RedeemerKey
    {
        public RedeemerTag Tag { get; }
        public uint Index { get; }

        public RedeemerKey(RedeemerTag tag, uint index)
        {
            if (!Enum.IsDefined(typeof(RedeemerTag), tag)) throw new ArgumentException("Unknown redeemer tag: " + (int)tag, nameof(tag));
            Tag = tag;
            Index = index;
        }
    }

    public sealed record Redeemer
    {
        public PlutusData Data { get; }
        public ExUnits ExUnits { get; }

        public Redeemer(PlutusData data, ExUnits exUnits)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            ExUnits = exUnits ?? throw new ArgumentNullException(nameof(exUnits));
        }
    }

    public sealed record Redeemers
    {
        private readonly Dictionary<RedeemerKey, Redeemer> lookup;

        internal Bytes? Original { get; set; }

        public IReadOnlyList<KeyValuePair<RedeemerKey, Redeemer>> Entries { get; }

        public int Count => Entries.Count;

        public Redeemer this[RedeemerKey key] => lookup[key];

        public Redeemers(IEnumerable<KeyValuePair<RedeemerKey, Redeemer>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var array = entries.ToArray();
            lookup = new Dictionary<RedeemerKey, Redeemer>();
            foreach (var entry in array)
            {
                if (entry.Key == null || entry.Value == null) throw new ArgumentException("Redeemer entries must be non-null.", nameof(entries));
                if (lookup.ContainsKey(entry.Key)) throw new ArgumentException("Duplicate redeemer key: " + entry.Key, nameof(entries));
                lookup.Add(entry.Key, entry.Value);
            }
            Entries = new ReadOnlyCollection<KeyValuePair<RedeemerKey, Redeemer>>(array);
        }

        public bool TryGetValue(RedeemerKey key, out Redeemer redeemer) => lookup.TryGetValue(key, out redeemer!);

        public static Redeemers FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, RedeemersCodec.Instance).Value;

        public byte[] ToBytes() => new KeepRaw<Redeemers>(this, RedeemersCodec.Instance).ToBytes();

        public bool Equals(Redeemers? other) => other != null && Entries.SequenceEqual(other.Entries);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var entry in Entries) hash = hash * 397 ^ entry.Key.GetHashCode() ^ entry.Value.GetHashCode() * 31;
                return hash;
            }
        }
    }
}
