using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using System.Numerics;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class PlutusDataCodec : ICborCodec<PlutusData>
    {
        private const int ChunkSize = 64;
        private static readonly BigInteger CborIntegerLimit = BigInteger.One << 64;

        public static PlutusDataCodec Instance { get; } = new PlutusDataCodec();

        public PlutusData Read(CborReader reader)
        {
            var bytes = reader.ReadEncodedValue().ToArray();
            var inner = new CborReader(bytes, CborConformanceMode.Lax);
            var value = ReadNode(inner, bytes);
            if (inner.BytesRemaining != 0) throw new FormatException("Plutus data is not one complete CBOR item.");
            return value;
        }

        public void Write(CborWriter writer, PlutusData value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value.Original.HasValue)
            {
                writer.WriteEncodedValue(value.Original.Value.ToArray());
                return;
            }
            switch (value)
            {
                case PlutusConstr constr: WriteConstr(writer, constr); break;
                case PlutusMap map: WriteMap(writer, map); break;
                case PlutusList list: WriteList(writer, list.Items); break;
                case PlutusInteger integer: WriteInteger(writer, integer.Value); break;
                case PlutusBytes bytes: WriteBoundedBytes(writer, bytes.Value.ToArray()); break;
                default: throw new ArgumentException("Unknown Plutus data variant.", nameof(value));
            }
        }

        internal static PlutusData ReadNested(CborReader reader) => Instance.Read(reader);

        private static PlutusData ReadNode(CborReader reader, byte[] source)
        {
            var start = source.Length - reader.BytesRemaining;
            PlutusData result;
            switch (reader.PeekState())
            {
                case CborReaderState.Tag:
                    result = ReadTagged(reader, source);
                    break;
                case CborReaderState.StartMap:
                    result = ReadMap(reader, source);
                    break;
                case CborReaderState.StartArray:
                    var (items, definite) = ReadItems(reader, source);
                    result = new PlutusList(items) { DefiniteList = definite };
                    break;
                case CborReaderState.UnsignedInteger:
                    result = new PlutusInteger(reader.ReadUInt64());
                    break;
                case CborReaderState.NegativeInteger:
                    result = new PlutusInteger(-BigInteger.One - reader.ReadCborNegativeIntegerRepresentation());
                    break;
                case CborReaderState.ByteString:
                case CborReaderState.StartIndefiniteLengthByteString:
                    result = new PlutusBytes(new Bytes(ReadBoundedBytes(reader)));
                    break;
                default:
                    throw new FormatException("Plutus data must be a constructor, map, list, integer or bytes.");
            }
            var end = source.Length - reader.BytesRemaining;
            result.Original = Slice(source, start, end);
            return result;
        }

        internal static Bytes Slice(byte[] source, int start, int end)
        {
            var slice = new byte[end - start];
            Buffer.BlockCopy(source, start, slice, 0, slice.Length);
            return new Bytes(slice);
        }

        private static PlutusData ReadTagged(CborReader reader, byte[] source)
        {
            var tag = (ulong)reader.ReadTag();
            if (tag >= 121 && tag <= 127) return Constr(tag - 121, ReadItems(reader, source));
            if (tag >= 1280 && tag <= 1400) return Constr(tag - 1280 + 7, ReadItems(reader, source));
            if (tag == 102)
            {
                var length = reader.ReadStartArray();
                if (length.HasValue && length.Value != 2) throw new FormatException("Constructor tag 102 holds [alternative, fields].");
                var alternative = reader.ReadUInt64();
                var fields = ReadItems(reader, source);
                reader.ReadEndArray();
                return Constr(alternative, fields);
            }
            if (tag == 2 || tag == 3)
            {
                var magnitude = FromBigEndian(ReadBoundedBytes(reader));
                return new PlutusInteger(tag == 2 ? magnitude : -BigInteger.One - magnitude);
            }
            throw new FormatException("Unsupported Plutus data tag: " + tag);
        }

        private static PlutusConstr Constr(ulong alternative, (List<PlutusData> Items, bool Definite) fields) =>
            new PlutusConstr(alternative, fields.Items) { DefiniteList = fields.Definite };

        private static (List<PlutusData> Items, bool Definite) ReadItems(CborReader reader, byte[] source)
        {
            var definite = reader.ReadStartArray().HasValue;
            var items = new List<PlutusData>();
            while (reader.PeekState() != CborReaderState.EndArray) items.Add(ReadNode(reader, source));
            reader.ReadEndArray();
            return (items, definite);
        }

        private static PlutusMap ReadMap(CborReader reader, byte[] source)
        {
            reader.ReadStartMap();
            var pairs = new List<KeyValuePair<PlutusData, PlutusData>>();
            while (reader.PeekState() != CborReaderState.EndMap)
                pairs.Add(new KeyValuePair<PlutusData, PlutusData>(ReadNode(reader, source), ReadNode(reader, source)));
            reader.ReadEndMap();
            return PlutusMap.FromPairs(pairs);
        }

        internal static byte[] ReadBoundedBytes(CborReader reader)
        {
            if (reader.PeekState() == CborReaderState.ByteString)
            {
                var bytes = reader.ReadByteString();
                if (bytes.Length > ChunkSize) throw new FormatException("Plutus bytes are at most 64 bytes per chunk.");
                return bytes;
            }
            reader.ReadStartIndefiniteLengthByteString();
            var result = new List<byte>();
            while (reader.PeekState() != CborReaderState.EndIndefiniteLengthByteString)
            {
                var chunk = reader.ReadByteString();
                if (chunk.Length > ChunkSize) throw new FormatException("Plutus bytes are at most 64 bytes per chunk.");
                result.AddRange(chunk);
            }
            reader.ReadEndIndefiniteLengthByteString();
            return result.ToArray();
        }

        private static void WriteConstr(CborWriter writer, PlutusConstr constr)
        {
            if (constr.Alternative <= 6) writer.WriteTag((CborTag)(121 + constr.Alternative));
            else if (constr.Alternative <= 127) writer.WriteTag((CborTag)(1280 - 7 + constr.Alternative));
            else
            {
                writer.WriteTag((CborTag)102);
                writer.WriteStartArray(2);
                writer.WriteUInt64(constr.Alternative);
                WriteList(writer, constr.Fields);
                writer.WriteEndArray();
                return;
            }
            WriteList(writer, constr.Fields);
        }

        private static void WriteList(CborWriter writer, IReadOnlyList<PlutusData> items)
        {
            if (items.Count == 0)
            {
                writer.WriteStartArray(0);
                writer.WriteEndArray();
                return;
            }
            writer.WriteStartArray(null);
            foreach (var item in items) Instance.Write(writer, item);
            writer.WriteEndArray();
        }

        private static void WriteMap(CborWriter writer, PlutusMap map)
        {
            writer.WriteStartMap(map.Entries.Sum(x => x.Value.Count));
            foreach (var entry in map.Entries)
                foreach (var value in entry.Value)
                {
                    Instance.Write(writer, entry.Key);
                    Instance.Write(writer, value);
                }
            writer.WriteEndMap();
        }

        private static void WriteInteger(CborWriter writer, BigInteger value)
        {
            if (value.Sign >= 0 && value < CborIntegerLimit) writer.WriteUInt64((ulong)value);
            else if (value.Sign < 0 && value >= -CborIntegerLimit) writer.WriteCborNegativeIntegerRepresentation((ulong)(-BigInteger.One - value));
            else
            {
                writer.WriteTag(value.Sign > 0 ? CborTag.UnsignedBigNum : CborTag.NegativeBigNum);
                WriteBoundedBytes(writer, ToBigEndian(value.Sign > 0 ? value : -BigInteger.One - value));
            }
        }

        internal static void WriteBoundedBytes(CborWriter writer, byte[] bytes)
        {
            if (bytes.Length <= ChunkSize)
            {
                writer.WriteByteString(bytes);
                return;
            }
            writer.WriteStartIndefiniteLengthByteString();
            for (var offset = 0; offset < bytes.Length; offset += ChunkSize)
                writer.WriteByteString(bytes.Skip(offset).Take(ChunkSize).ToArray());
            writer.WriteEndIndefiniteLengthByteString();
        }

        private static BigInteger FromBigEndian(byte[] bytes) =>
            new BigInteger(bytes.Reverse().Concat(new byte[] { 0 }).ToArray());

        private static byte[] ToBigEndian(BigInteger magnitude)
        {
            var little = magnitude.ToByteArray();
            var length = little.Length;
            while (length > 0 && little[length - 1] == 0) length--;
            return little.Take(length).Reverse().ToArray();
        }
    }
}
