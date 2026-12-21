using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;
using LedgerBytes = CardanoSharp.Wallet.Models.Ledger.Bytes;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public abstract partial record PlutusData
    {
        internal LedgerBytes? Original { get; set; }

        private protected PlutusData() { }

        public static PlutusConstr Constr(ulong alternative, params PlutusData[] fields) => new PlutusConstr(alternative, fields);
        public static PlutusList List(params PlutusData[] items) => new PlutusList(items);
        public static PlutusInteger Integer(BigInteger value) => new PlutusInteger(value);
        public static PlutusBytes Bytes(byte[] value) => new PlutusBytes(new LedgerBytes(value));
        public static PlutusMap Map(params KeyValuePair<PlutusData, PlutusData>[] pairs) => PlutusMap.FromPairs(pairs);
        public static PlutusConstr Bool(bool value) => new PlutusConstr(value ? 1UL : 0UL, Array.Empty<PlutusData>());
        public static PlutusConstr Some(PlutusData value) => new PlutusConstr(0, new[] { value });
        public static PlutusConstr None() => new PlutusConstr(1, Array.Empty<PlutusData>());

        public static PlutusData FromBytes(byte[] bytes) =>
            CborEncoding.FromBytes(bytes, PlutusDataCodec.Instance).Value;

        public byte[] ToBytes() => new KeepRaw<PlutusData>(this, PlutusDataCodec.Instance).ToBytes();

        public LedgerBytes Hash() => new LedgerBytes(HashUtility.Blake2b256(ToBytes()));

        public virtual bool Equals(PlutusData? other) => ReferenceEquals(this, other) || other != null && EqualityContract == other.EqualityContract;

        public override int GetHashCode() => EqualityContract.GetHashCode();

        internal static IReadOnlyList<PlutusData> ReadOnly(IEnumerable<PlutusData> items, string name)
        {
            if (items == null) throw new ArgumentNullException(name);
            var array = items.ToArray();
            if (array.Any(x => x == null)) throw new ArgumentException(name + " must contain non-null values.", name);
            return new ReadOnlyCollection<PlutusData>(array);
        }

        internal static int SequenceHash(IEnumerable<PlutusData> items)
        {
            unchecked
            {
                var hash = 17;
                foreach (var item in items) hash = hash * 397 ^ item.GetHashCode();
                return hash;
            }
        }
    }

    public sealed record PlutusConstr : PlutusData
    {
        public ulong Alternative { get; }
        public IReadOnlyList<PlutusData> Fields { get; }

        internal bool? DefiniteList { get; set; }

        public PlutusConstr(ulong alternative, IEnumerable<PlutusData> fields)
        {
            Alternative = alternative;
            Fields = ReadOnly(fields, nameof(fields));
        }

        public bool Equals(PlutusConstr? other) => other != null && Alternative == other.Alternative && Fields.SequenceEqual(other.Fields);
        public override int GetHashCode() => Alternative.GetHashCode() * 397 ^ SequenceHash(Fields);
    }

    public sealed record PlutusList : PlutusData
    {
        public IReadOnlyList<PlutusData> Items { get; }

        internal bool? DefiniteList { get; set; }

        public PlutusList(IEnumerable<PlutusData> items) => Items = ReadOnly(items, nameof(items));

        public bool Equals(PlutusList? other) => other != null && Items.SequenceEqual(other.Items);
        public override int GetHashCode() => SequenceHash(Items) * 31;
    }

    public sealed record PlutusMap : PlutusData
    {
        public IReadOnlyList<KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>> Entries { get; }

        public PlutusMap(IEnumerable<KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var keys = new HashSet<PlutusData>(MapKeyComparer.Instance);
            var result = new List<KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>>();
            foreach (var entry in entries)
            {
                if (entry.Key == null) throw new ArgumentException("Map keys must be non-null.", nameof(entries));
                if (!keys.Add(entry.Key)) throw new ArgumentException("Map keys must be distinct; group repeated values under one key.", nameof(entries));
                var values = ReadOnly(entry.Value ?? throw new ArgumentException("Map values must be non-null.", nameof(entries)), nameof(entries));
                if (values.Count == 0) throw new ArgumentException("Each map key needs at least one value.", nameof(entries));
                result.Add(new KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>(entry.Key, values));
            }
            Entries = new ReadOnlyCollection<KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>>(result);
        }

        public static PlutusMap FromPairs(IEnumerable<KeyValuePair<PlutusData, PlutusData>> pairs)
        {
            if (pairs == null) throw new ArgumentNullException(nameof(pairs));
            var order = new LinkedList<KeyValuePair<PlutusData, List<PlutusData>>>();
            var groups = new Dictionary<PlutusData, LinkedListNode<KeyValuePair<PlutusData, List<PlutusData>>>>(MapKeyComparer.Instance);
            foreach (var pair in pairs)
            {
                if (pair.Key == null || pair.Value == null) throw new ArgumentException("Map keys and values must be non-null.", nameof(pairs));
                if (groups.TryGetValue(pair.Key, out var node)) order.Remove(node);
                else node = new LinkedListNode<KeyValuePair<PlutusData, List<PlutusData>>>(new KeyValuePair<PlutusData, List<PlutusData>>(pair.Key, new List<PlutusData>()));
                node.Value.Value.Add(pair.Value);
                order.AddLast(node);
                groups[pair.Key] = node;
            }
            return new PlutusMap(order.Select(x => new KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>(x.Key, x.Value)));
        }

        public bool Equals(PlutusMap? other) => other != null && Entries.Count == other.Entries.Count &&
            Entries.Zip(other.Entries, (a, b) => a.Key.Equals(b.Key) && a.Value.SequenceEqual(b.Value)).All(x => x);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 19;
                foreach (var entry in Entries) hash = (hash * 397 ^ entry.Key.GetHashCode()) * 397 ^ SequenceHash(entry.Value);
                return hash;
            }
        }
    }

    internal sealed class MapKeyComparer : IEqualityComparer<PlutusData>
    {
        public static MapKeyComparer Instance { get; } = new MapKeyComparer();

        public bool Equals(PlutusData? x, PlutusData? y) =>
            x == null || y == null ? x == null && y == null : x.Equals(y) && SameListEncodings(x, y);

        public int GetHashCode(PlutusData obj) => obj.GetHashCode();

        private static bool SameListEncodings(PlutusData x, PlutusData y) => (x, y) switch
        {
            (PlutusList a, PlutusList b) => a.DefiniteList == b.DefiniteList && a.Items.Zip(b.Items, SameListEncodings).All(same => same),
            (PlutusConstr a, PlutusConstr b) => a.DefiniteList == b.DefiniteList && a.Fields.Zip(b.Fields, SameListEncodings).All(same => same),
            (PlutusMap a, PlutusMap b) => a.Entries.Zip(b.Entries, (l, r) => SameListEncodings(l.Key, r.Key) && l.Value.Zip(r.Value, SameListEncodings).All(same => same)).All(same => same),
            _ => true
        };
    }

    public sealed record PlutusInteger : PlutusData
    {
        public BigInteger Value { get; }

        public PlutusInteger(BigInteger value) => Value = value;

        public bool Equals(PlutusInteger? other) => other != null && Value == other.Value;
        public override int GetHashCode() => Value.GetHashCode();
    }

    public sealed record PlutusBytes : PlutusData
    {
        public LedgerBytes Value { get; }

        public PlutusBytes(LedgerBytes value) => Value = value;

        public bool Equals(PlutusBytes? other) => other != null && Value == other.Value;
        public override int GetHashCode() => Value.GetHashCode() * 7;
    }
}
