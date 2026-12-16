using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class RedeemersCodec : ICborCodec<Redeemers>
    {
        public static RedeemersCodec Instance { get; } = new RedeemersCodec();

        public Redeemers Read(CborReader reader)
        {
            var original = reader.ReadEncodedValue().ToArray();
            var inner = new CborReader(original, CborConformanceMode.Lax);
            var entries = new List<KeyValuePair<RedeemerKey, Redeemer>>();
            var positions = new Dictionary<RedeemerKey, int>();
            void Add(RedeemerKey key, Redeemer value)
            {
                var entry = new KeyValuePair<RedeemerKey, Redeemer>(key, value);
                if (positions.TryGetValue(key, out var position)) entries[position] = entry;
                else
                {
                    positions.Add(key, entries.Count);
                    entries.Add(entry);
                }
            }
            switch (inner.PeekState())
            {
                case CborReaderState.StartArray:
                    inner.ReadStartArray();
                    while (inner.PeekState() != CborReaderState.EndArray)
                    {
                        ReadFixedArray(inner, 4);
                        var key = ReadKeyFields(inner);
                        var value = new Redeemer(PlutusDataCodec.Instance.Read(inner), ReadExUnits(inner));
                        inner.ReadEndArray();
                        Add(key, value);
                    }
                    inner.ReadEndArray();
                    break;
                case CborReaderState.StartMap:
                    inner.ReadStartMap();
                    while (inner.PeekState() != CborReaderState.EndMap)
                    {
                        ReadFixedArray(inner, 2);
                        var key = ReadKeyFields(inner);
                        inner.ReadEndArray();
                        ReadFixedArray(inner, 2);
                        var value = new Redeemer(PlutusDataCodec.Instance.Read(inner), ReadExUnits(inner));
                        inner.ReadEndArray();
                        Add(key, value);
                    }
                    inner.ReadEndMap();
                    break;
                default:
                    throw new FormatException("Redeemers are a list or a map.");
            }
            if (inner.BytesRemaining != 0) throw new FormatException("Redeemers are not one complete CBOR item.");
            return new Redeemers(entries) { Original = new Bytes(original) };
        }

        public void Write(CborWriter writer, Redeemers value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value.Original.HasValue)
            {
                writer.WriteEncodedValue(value.Original.Value.ToArray());
                return;
            }
            writer.WriteStartMap(value.Count);
            foreach (var entry in value.Entries)
            {
                writer.WriteStartArray(2);
                writer.WriteUInt64((ulong)entry.Key.Tag);
                writer.WriteUInt64(entry.Key.Index);
                writer.WriteEndArray();
                writer.WriteStartArray(2);
                PlutusDataCodec.Instance.Write(writer, entry.Value.Data);
                writer.WriteStartArray(2);
                writer.WriteUInt64(entry.Value.ExUnits.Memory);
                writer.WriteUInt64(entry.Value.ExUnits.Steps);
                writer.WriteEndArray();
                writer.WriteEndArray();
            }
            writer.WriteEndMap();
        }

        private static void ReadFixedArray(CborReader reader, int length)
        {
            var count = reader.ReadStartArray();
            if (count.HasValue && count.Value != length) throw new FormatException("Expected an array of " + length + " items.");
        }

        private static RedeemerKey ReadKeyFields(CborReader reader)
        {
            var tag = reader.ReadUInt64();
            if (tag > 5) throw new FormatException("Unknown redeemer tag: " + tag);
            return new RedeemerKey((RedeemerTag)tag, checked((uint)reader.ReadUInt64()));
        }

        private static ExUnits ReadExUnits(CborReader reader)
        {
            ReadFixedArray(reader, 2);
            var units = new ExUnits(reader.ReadUInt64(), reader.ReadUInt64());
            reader.ReadEndArray();
            return units;
        }
    }
}
