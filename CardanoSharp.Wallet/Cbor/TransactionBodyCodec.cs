using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionBodyCodec : ICborCodec<TransactionBody>
    {
        public static TransactionBodyCodec Instance { get; } = new TransactionBodyCodec();

        public TransactionBody Read(CborReader reader)
        {
            reader.ReadStartMap();
            var keys = new HashSet<ulong>();
            List<KeepRaw<TransactionInput>>? inputs = null;
            List<KeepRaw<TransactionOutput>>? outputs = null;
            ulong? fee = null, ttl = null;
            KeepRaw<HistoricalUpdate>? update = null;
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!keys.Add(key)) throw new FormatException("Duplicate transaction body field.");
                switch (key)
                {
                    case 0:
                        if (reader.PeekState() == CborReaderState.Tag && reader.ReadTag() != (CborTag)258)
                            throw new FormatException("Expected input set tag 258.");
                        inputs = ReadArray(reader, InputCodec.Instance);
                        break;
                    case 1: outputs = ReadArray(reader, OutputCodec.Instance); break;
                    case 2: fee = reader.ReadUInt64(); break;
                    case 3: ttl = reader.ReadUInt64(); break;
                    case 6: update = CborEncoding.Read(reader, UpdateCodec.Instance); break;
                    default: throw new FormatException("Unsupported transaction body field: " + key);
                }
            }
            reader.ReadEndMap();
            if (inputs == null || outputs == null || fee == null) throw new FormatException("Missing required transaction body field.");
            return new TransactionBody(inputs, outputs, fee.Value, ttl, update);
        }

        public void Write(CborWriter writer, TransactionBody value)
        {
            writer.WriteStartMap(3 + (value.Ttl.HasValue ? 1 : 0) + (value.Update != null ? 1 : 0));
            writer.WriteUInt64(0);
            writer.WriteTag((CborTag)258);
            WriteArray(writer, value.Inputs);
            writer.WriteUInt64(1);
            WriteArray(writer, value.Outputs);
            writer.WriteUInt64(2);
            writer.WriteUInt64(value.Fee);
            if (value.Ttl.HasValue) { writer.WriteUInt64(3); writer.WriteUInt64(value.Ttl.Value); }
            if (value.Update != null) { writer.WriteUInt64(6); value.Update.Write(writer); }
            writer.WriteEndMap();
        }

        private static List<KeepRaw<T>> ReadArray<T>(CborReader reader, ICborCodec<T> codec)
        {
            reader.ReadStartArray();
            var result = new List<KeepRaw<T>>();
            while (reader.PeekState() != CborReaderState.EndArray) result.Add(CborEncoding.Read(reader, codec));
            reader.ReadEndArray();
            return result;
        }

        private static void WriteArray<T>(CborWriter writer, IReadOnlyList<KeepRaw<T>> values)
        {
            writer.WriteStartArray(values.Count);
            foreach (var value in values) value.Write(writer);
            writer.WriteEndArray();
        }

        private static Bytes ReadBytes(CborReader reader, int length)
        {
            var result = new Bytes(reader.ReadByteString());
            if (result.Length != length) throw new FormatException("Unexpected byte string length.");
            return result;
        }

        internal sealed class InputCodec : ICborCodec<TransactionInput>
        {
            internal static InputCodec Instance { get; } = new InputCodec();
            public TransactionInput Read(CborReader reader)
            {
                reader.ReadStartArray();
                var id = ReadBytes(reader, 32);
                var index = checked((uint)reader.ReadUInt64());
                reader.ReadEndArray();
                return new TransactionInput(id, index);
            }
            public void Write(CborWriter writer, TransactionInput value)
            {
                writer.WriteStartArray(2);
                writer.WriteByteString(value.TransactionId.ToArray());
                writer.WriteUInt64(value.Index);
                writer.WriteEndArray();
            }
        }

        internal sealed class OutputCodec : ICborCodec<TransactionOutput>
        {
            internal static OutputCodec Instance { get; } = new OutputCodec();
            public TransactionOutput Read(CborReader reader)
            {
                if (reader.PeekState() == CborReaderState.StartMap)
                {
                    reader.ReadStartMap();
                    var keys = new HashSet<ulong>();
                    Bytes? mapAddress = null;
                    Value? mapAmount = null;
                    Bytes? datumHash = null, inlineDatum = null, scriptRef = null;
                    while (reader.PeekState() != CborReaderState.EndMap)
                    {
                        var key = reader.ReadUInt64();
                        if (!keys.Add(key)) throw new FormatException("Duplicate transaction output field.");
                        switch (key)
                        {
                            case 0: mapAddress = new Bytes(reader.ReadByteString()); break;
                            case 1: mapAmount = ValueCodec.Instance.Read(reader); break;
                            case 2:
                                reader.ReadStartArray();
                                var datumKind = reader.ReadUInt64();
                                if (datumKind == 0) datumHash = ReadBytes(reader, 32);
                                else if (datumKind == 1) inlineDatum = ReadEmbedded(reader);
                                else throw new FormatException("Unknown datum option: " + datumKind);
                                reader.ReadEndArray();
                                break;
                            case 3: scriptRef = ReadEmbedded(reader); break;
                            default: throw new FormatException("Unsupported transaction output field: " + key);
                        }
                    }
                    reader.ReadEndMap();
                    if (mapAddress == null || mapAmount == null) throw new FormatException("Missing required transaction output field.");
                    return new TransactionOutput(mapAddress.Value, mapAmount, datumHash, inlineDatum, scriptRef);
                }
                reader.ReadStartArray();
                var address = new Bytes(reader.ReadByteString());
                var amount = ValueCodec.Instance.Read(reader);
                var hash = reader.PeekState() == CborReaderState.EndArray ? (Bytes?)null : ReadBytes(reader, 32);
                reader.ReadEndArray();
                return new TransactionOutput(address, amount, hash);
            }
            public void Write(CborWriter writer, TransactionOutput value)
            {
                if (value.InlineDatum.HasValue || value.ScriptRef.HasValue)
                {
                    var datum = value.DatumHash.HasValue || value.InlineDatum.HasValue;
                    writer.WriteStartMap(2 + (datum ? 1 : 0) + (value.ScriptRef.HasValue ? 1 : 0));
                    writer.WriteUInt64(0);
                    writer.WriteByteString(value.Address.ToArray());
                    writer.WriteUInt64(1);
                    ValueCodec.Instance.Write(writer, value.Amount);
                    if (datum)
                    {
                        writer.WriteUInt64(2);
                        writer.WriteStartArray(2);
                        if (value.DatumHash.HasValue)
                        {
                            writer.WriteUInt64(0);
                            writer.WriteByteString(value.DatumHash.Value.ToArray());
                        }
                        else
                        {
                            writer.WriteUInt64(1);
                            WriteEmbedded(writer, value.InlineDatum!.Value);
                        }
                        writer.WriteEndArray();
                    }
                    if (value.ScriptRef.HasValue)
                    {
                        writer.WriteUInt64(3);
                        WriteEmbedded(writer, value.ScriptRef.Value);
                    }
                    writer.WriteEndMap();
                    return;
                }
                writer.WriteStartArray(value.DatumHash.HasValue ? 3 : 2);
                writer.WriteByteString(value.Address.ToArray());
                ValueCodec.Instance.Write(writer, value.Amount);
                if (value.DatumHash.HasValue) writer.WriteByteString(value.DatumHash.Value.ToArray());
                writer.WriteEndArray();
            }

            private static Bytes ReadEmbedded(CborReader reader)
            {
                if (reader.ReadTag() != CborTag.EncodedCborDataItem) throw new FormatException("Expected embedded CBOR tag 24.");
                return new Bytes(reader.ReadByteString());
            }

            private static void WriteEmbedded(CborWriter writer, Bytes payload)
            {
                writer.WriteTag(CborTag.EncodedCborDataItem);
                writer.WriteByteString(payload.ToArray());
            }
        }

        internal sealed class UpdateCodec : ICborCodec<HistoricalUpdate>
        {
            internal static UpdateCodec Instance { get; } = new UpdateCodec();
            public HistoricalUpdate Read(CborReader reader)
            {
                reader.ReadStartArray();
                reader.ReadStartMap();
                var proposals = new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>();
                while (reader.PeekState() != CborReaderState.EndMap)
                {
                    var genesis = ReadBytes(reader, 28);
                    if (proposals.ContainsKey(genesis)) throw new FormatException("Duplicate genesis key.");
                    proposals.Add(genesis, CborEncoding.Read(reader, ParameterCodec.Instance));
                }
                reader.ReadEndMap();
                var epoch = checked((uint)reader.ReadUInt64());
                reader.ReadEndArray();
                return new HistoricalUpdate(proposals, epoch);
            }
            public void Write(CborWriter writer, HistoricalUpdate value)
            {
                writer.WriteStartArray(2);
                writer.WriteStartMap(value.Proposals.Count);
                foreach (var proposal in value.Proposals)
                {
                    writer.WriteByteString(proposal.Key.ToArray());
                    proposal.Value.Write(writer);
                }
                writer.WriteEndMap();
                writer.WriteUInt64(value.Epoch);
                writer.WriteEndArray();
            }
        }

        internal sealed class ParameterCodec : ICborCodec<HistoricalProtocolParameterUpdate>
        {
            internal static ParameterCodec Instance { get; } = new ParameterCodec();
            public HistoricalProtocolParameterUpdate Read(CborReader reader)
            {
                reader.ReadStartMap();
                if (reader.ReadUInt64() != 14) throw new FormatException("Only historical protocol version is supported.");
                reader.ReadStartArray();
                var version = new ProtocolVersion(checked((uint)reader.ReadUInt64()), checked((uint)reader.ReadUInt64()));
                reader.ReadEndArray();
                reader.ReadEndMap();
                return new HistoricalProtocolParameterUpdate(version);
            }
            public void Write(CborWriter writer, HistoricalProtocolParameterUpdate value)
            {
                writer.WriteStartMap(1);
                writer.WriteUInt64(14);
                writer.WriteStartArray(2);
                writer.WriteUInt64(value.ProtocolVersion.Major);
                writer.WriteUInt64(value.ProtocolVersion.Minor);
                writer.WriteEndArray();
                writer.WriteEndMap();
            }
        }
    }
}
