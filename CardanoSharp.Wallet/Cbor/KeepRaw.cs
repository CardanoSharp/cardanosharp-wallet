using System;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class KeepRaw<T>
    {
        private readonly Bytes? original;
        private readonly ICborCodec<T> codec;
        public T Value { get; }
        public bool HasOriginalBytes => original.HasValue;

        public KeepRaw(T value, ICborCodec<T> codec) : this(value, codec, null) { }

        public static KeepRaw<T> FromBytes(byte[] bytes, ICborCodec<T> codec) =>
            CborEncoding.FromBytes(bytes, codec ?? throw new ArgumentNullException(nameof(codec)));

        public KeepRaw<T> Replace(T value) => new KeepRaw<T>(value, codec);

        internal KeepRaw(T value, ICborCodec<T> codec, Bytes? original)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            Value = value;
            this.codec = codec ?? throw new ArgumentNullException(nameof(codec));
            this.original = original;
        }

        public byte[] ToBytes(ICborCodec<T>? codec = null)
        {
            var writer = new CborWriter(new CborWriterOptions { ConformanceMode = CborConformanceMode.Lax, MaxDepth = CborEncoding.SupportsMetadata<T>() ? int.MaxValue : -1 });
            Write(writer, codec);
            return writer.Encode();
        }

        internal void Write(CborWriter writer, ICborCodec<T>? customCodec = null)
        {
            if (original.HasValue) writer.WriteEncodedValue(original.Value.ToArray());
            else (customCodec ?? codec).Write(writer, Value);
        }

        public static implicit operator T(KeepRaw<T> value) => value.Value;
    }

    internal static class CborEncoding
    {
        internal static bool SupportsMetadata<T>() =>
            typeof(T) == typeof(Transaction) || typeof(T) == typeof(AuxiliaryData) || typeof(T) == typeof(Metadatum);

        private static CborReader Reader<T>(byte[] bytes) => new CborReader(bytes,
            new CborReaderOptions { ConformanceMode = CborConformanceMode.Lax, MaxDepth = SupportsMetadata<T>() ? MetadatumCodec.MaxDecodeDepth + 4 : -1 });

        internal static KeepRaw<T> FromBytes<T>(byte[] bytes, ICborCodec<T> codec)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            try
            {
                var reader = Reader<T>(bytes);
                var result = Read(reader, codec);
                if (reader.BytesRemaining != 0) throw new FormatException("Trailing CBOR bytes.");
                return result;
            }
            catch (CborContentException error)
            {
                throw new FormatException("Malformed CBOR.", error);
            }
            catch (InvalidOperationException error)
            {
                throw new FormatException("Unexpected CBOR type or shape.", error);
            }
            catch (OverflowException error)
            {
                throw new FormatException("CBOR integer is outside the field's range.", error);
            }
            catch (ArgumentException error)
            {
                throw new FormatException("CBOR value violates a model constraint.", error);
            }
        }

        internal static KeepRaw<T> Read<T>(CborReader reader, ICborCodec<T> codec)
        {
            var original = new Bytes(reader.ReadEncodedValue().ToArray());
            var inner = Reader<T>(original.ToArray());
            var value = codec.Read(inner);
            if (inner.BytesRemaining != 0) throw new FormatException("Codec did not consume one complete CBOR item.");
            return new KeepRaw<T>(value, codec, original);
        }
    }
}
