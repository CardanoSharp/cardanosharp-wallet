using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public abstract record Metadatum
    {
        internal const int MaxScalarBytes = 64;

        private protected Metadatum() { }
        internal abstract int ChildCount { get; }
        public static implicit operator Metadatum(int value) => new MetadatumInt(value);
        public static implicit operator Metadatum(long value) => new MetadatumInt(value);
        public static implicit operator Metadatum(ulong value) => new MetadatumInt(value);
        public static implicit operator Metadatum(string value) => new MetadatumText(value);
        public static implicit operator Metadatum(byte[] value) => new MetadatumBytes(new Bytes(value));

        public static MetadatumList ChunkedBytes(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            var chunks = new List<Metadatum>();
            for (var offset = 0; offset < bytes.Length;)
            {
                var chunk = new byte[Math.Min(MaxScalarBytes, bytes.Length - offset)];
                Array.Copy(bytes, offset, chunk, 0, chunk.Length);
                chunks.Add(chunk);
                offset += chunk.Length;
            }
            return new MetadatumList(chunks);
        }

        public byte[] DecodeChunkedBytes()
        {
            if (this is not MetadatumList list) throw new FormatException("Expected a list of byte strings.");
            return list.Items.SelectMany(x => x is MetadatumBytes b ? b.Value.ToArray()
                : throw new FormatException("Expected a byte string.")).ToArray();
        }

        public string ToJson(MetadataJsonSchema schema) => MetadataJson.Format(this, schema);
        public static Metadatum FromJson(string json, MetadataJsonSchema schema) => MetadataJson.Parse(json, schema);
        public static Metadatum FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, MetadatumCodec.Instance).Value;
        public byte[] ToBytes() => new KeepRaw<Metadatum>(this, MetadatumCodec.Instance).ToBytes();

        protected bool SameTree(Metadatum? other) => ReferenceEquals(this, other) ||
            other != null && ToBytes().SequenceEqual(other.ToBytes());
    }

    public sealed record MetadatumInt : Metadatum
    {
        internal override int ChildCount => 0;
        public BigInteger Value { get; }
        public MetadatumInt(BigInteger value)
        {
            if (value < -BigInteger.One - ulong.MaxValue || value > ulong.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
    }

    public sealed record MetadatumBytes : Metadatum
    {
        internal override int ChildCount => 0;
        public Bytes Value { get; }
        public MetadatumBytes(Bytes value) : this(value, false) { }
        internal MetadatumBytes(Bytes value, bool historical)
        {
            if (!historical && value.Length > MaxScalarBytes) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
    }

    public sealed record MetadatumText : Metadatum
    {
        internal override int ChildCount => 0;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        public string Value { get; }
        public MetadatumText(string value) : this(value, false) { }
        internal MetadatumText(string value, bool historical)
        {
            if (!historical && Utf8.GetByteCount(value) > MaxScalarBytes) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
    }

    public sealed record MetadatumList : Metadatum
    {
        internal override int ChildCount => Items.Count;
        public IReadOnlyList<Metadatum> Items { get; }
        public MetadatumList(IEnumerable<Metadatum> items)
        {
            Items = Array.AsReadOnly(items.ToArray());
            if (Items.Any(x => x == null)) throw new ArgumentException("Missing list item.", nameof(items));
        }
        public bool Equals(MetadatumList? other) => SameTree(other);
        public override int GetHashCode() => new Bytes(ToBytes()).GetHashCode();
    }

    public sealed record MetadatumMap : Metadatum
    {
        internal override int ChildCount => Entries.Count * 2;
        public IReadOnlyList<KeyValuePair<Metadatum, Metadatum>> Entries { get; }
        public MetadatumMap(IEnumerable<KeyValuePair<Metadatum, Metadatum>> entries)
        {
            Entries = Array.AsReadOnly(entries.ToArray());
            if (Entries.Any(x => x.Key == null || x.Value == null))
                throw new ArgumentException("Missing map key or value.", nameof(entries));
        }
        public Metadatum? this[Metadatum key] => Entries.FirstOrDefault(x => x.Key.Equals(key)).Value;
        public bool Equals(MetadatumMap? other) => SameTree(other);
        public override int GetHashCode() => new Bytes(ToBytes()).GetHashCode();
    }
}
