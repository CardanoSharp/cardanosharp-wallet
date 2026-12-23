using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionWitnessSetCodec : ICborCodec<TransactionWitnessSet>
    {
        private static readonly (ulong Key, Language Language)[] ScriptFields = { (3, Language.PlutusV1), (6, Language.PlutusV2), (7, Language.PlutusV3) };

        private static readonly ulong[] FieldOrder = { 0, 1, 2, 3, 6, 7, 4, 5 };

        public static TransactionWitnessSetCodec Instance { get; } = new TransactionWitnessSetCodec();

        public TransactionWitnessSet Read(CborReader reader)
        {
            reader.ReadStartMap();
            List<VKeyWitness>? vKeys = null;
            List<BootstrapWitness>? bootstraps = null;
            List<NativeScript>? nativeScripts = null;
            List<PlutusScript>? plutusScripts = null;
            List<PlutusData>? datums = null;
            Bytes? datumsOriginal = null;
            Redeemers? redeemers = null;
            var keys = new HashSet<ulong>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!keys.Add(key)) throw new FormatException("Duplicate witness set field.");
                switch (key)
                {
                    case 0: vKeys = ReadSet(reader, ReadVKeyWitness); break;
                    case 1: nativeScripts = ReadSet(reader, NativeScriptCodec.Instance.Read); break;
                    case 2: bootstraps = ReadSet(reader, ReadBootstrapWitness); break;
                    case 3:
                    case 6:
                    case 7:
                        var language = ScriptFields.First(x => x.Key == key).Language;
                        (plutusScripts ??= new List<PlutusScript>()).AddRange(ReadSet(reader, r => PlutusScript.FromRawBytes(language, r.ReadByteString())));
                        break;
                    case 4:
                        var encoded = reader.ReadEncodedValue().ToArray();
                        var inner = new CborReader(encoded, CborConformanceMode.Lax);
                        datums = ReadSet(inner, PlutusDataCodec.Instance.Read);
                        if (inner.BytesRemaining != 0) throw new FormatException("Plutus data field is not one complete CBOR item.");
                        datumsOriginal = new Bytes(encoded);
                        break;
                    case 5: redeemers = RedeemersCodec.Instance.Read(reader); break;
                    default: throw new FormatException("Unsupported witness set field: " + key);
                }
            }
            reader.ReadEndMap();
            return new TransactionWitnessSet
            {
                VKeyWitnesses = vKeys,
                NativeScripts = nativeScripts,
                BootstrapWitnesses = bootstraps,
                PlutusScripts = plutusScripts,
                PlutusData = datums,
                Redeemers = redeemers
            }.WithPlutusDataOriginal(datumsOriginal);
        }

        public void Write(CborWriter writer, TransactionWitnessSet value)
        {
            var scripts = value.PlutusScripts ?? Array.Empty<PlutusScript>();
            var fields = new List<(ulong Key, Action Write)>();
            if (value.VKeyWitnesses?.Count > 0) fields.Add((0, () => WriteSet(writer, value.VKeyWitnesses, x => WriteVKeyWitness(writer, x))));
            if (value.NativeScripts?.Count > 0) fields.Add((1, () => WriteSet(writer, value.NativeScripts, x => NativeScriptCodec.Instance.Write(writer, x))));
            if (value.BootstrapWitnesses?.Count > 0) fields.Add((2, () => WriteSet(writer, value.BootstrapWitnesses, x => WriteBootstrapWitness(writer, x))));
            foreach (var (key, language) in ScriptFields)
            {
                var ofLanguage = scripts.Where(x => x.Language == language).ToList();
                if (ofLanguage.Count > 0) fields.Add((key, () => WriteSet(writer, ofLanguage, x => writer.WriteByteString(x.Bytes.ToArray()))));
            }
            if (value.PlutusDataOriginal.HasValue || value.PlutusData?.Count > 0)
                fields.Add((4, () => WriteDatums(writer, value)));
            if (value.Redeemers != null && (value.Redeemers.Count > 0 || value.Redeemers.Original.HasValue)) fields.Add((5, () => RedeemersCodec.Instance.Write(writer, value.Redeemers)));
            writer.WriteStartMap(fields.Count);
            foreach (var field in fields)
            {
                writer.WriteUInt64(field.Key);
                field.Write();
            }
            writer.WriteEndMap();
        }

        private static List<T> ReadSet<T>(CborReader reader, Func<CborReader, T> read)
        {
            if (reader.PeekState() == CborReaderState.Tag && reader.ReadTag() != (CborTag)258)
                throw new FormatException("Expected set tag 258.");
            reader.ReadStartArray();
            var result = new List<T>();
            while (reader.PeekState() != CborReaderState.EndArray) result.Add(read(reader));
            reader.ReadEndArray();
            return result;
        }

        private static void WriteSet<T>(CborWriter writer, IReadOnlyList<T> values, Action<T> write)
        {
            writer.WriteTag((CborTag)258);
            writer.WriteStartArray(values.Count);
            foreach (var value in values) write(value);
            writer.WriteEndArray();
        }

        internal static void WriteDatums(CborWriter writer, TransactionWitnessSet value)
        {
            if (value.PlutusDataOriginal.HasValue)
            {
                writer.WriteEncodedValue(value.PlutusDataOriginal.Value.ToArray());
                return;
            }
            writer.WriteTag((CborTag)258);
            PlutusDataCodec.Instance.Write(writer, PlutusData.List(value.PlutusData!.ToArray()));
        }

        private static VKeyWitness ReadVKeyWitness(CborReader reader)
        {
            reader.ReadStartArray();
            var witness = new VKeyWitness(new Bytes(reader.ReadByteString()), new Bytes(reader.ReadByteString()));
            reader.ReadEndArray();
            return witness;
        }

        private static BootstrapWitness ReadBootstrapWitness(CborReader reader)
        {
            reader.ReadStartArray();
            var witness = new BootstrapWitness(new Bytes(reader.ReadByteString()), new Bytes(reader.ReadByteString()),
                new Bytes(reader.ReadByteString()), new Bytes(reader.ReadByteString()));
            reader.ReadEndArray();
            return witness;
        }

        internal static KeepRaw<TransactionWitnessSet> Append(Transaction tx, ulong field, Action<CborWriter> write)
        {
            var bytes = tx.WitnessSet.ToBytes();
            var reader = new CborReader(bytes, CborConformanceMode.Lax);
            reader.ReadStartMap();
            var fields = new Dictionary<ulong, (ReadOnlyMemory<byte> RawKey, ReadOnlyMemory<byte> RawValue)>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var offset = bytes.Length - reader.BytesRemaining;
                var key = reader.ReadUInt64();
                var rawKey = bytes.AsMemory(offset, bytes.Length - reader.BytesRemaining - offset);
                fields.Add(key, (rawKey, reader.ReadEncodedValue()));
            }

            var writer = new CborWriter(CborConformanceMode.Lax);
            writer.WriteStartMap(fields.Count + (fields.ContainsKey(field) ? 0 : 1));
            foreach (var key in FieldOrder)
            {
                if (fields.TryGetValue(key, out var item))
                {
                    writer.WriteEncodedValue(item.RawKey.Span);
                    if (key == field) AppendSet(writer, item.RawValue, write);
                    else writer.WriteEncodedValue(item.RawValue.Span);
                }
                else if (key == field)
                {
                    writer.WriteUInt64(field);
                    if (fields.Any(x => x.Key != 5 && IsTagged(x.Value.RawValue)) || BodyUsesTags(tx.Body.ToBytes()))
                        writer.WriteTag((CborTag)258);
                    writer.WriteStartArray(1);
                    write(writer);
                    writer.WriteEndArray();
                }
            }
            writer.WriteEndMap();
            return TransactionWitnessSet.FromBytes(writer.Encode());
        }

        private static void AppendSet(CborWriter writer, ReadOnlyMemory<byte> bytes, Action<CborWriter> write)
        {
            var reader = new CborReader(bytes, CborConformanceMode.Lax);
            if (reader.PeekState() == CborReaderState.Tag) writer.WriteTag(reader.ReadTag());
            writer.WriteStartArray(reader.ReadStartArray() + 1);
            while (reader.PeekState() != CborReaderState.EndArray)
                writer.WriteEncodedValue(reader.ReadEncodedValue().Span);
            write(writer);
            writer.WriteEndArray();
        }

        private static bool IsTagged(ReadOnlyMemory<byte> bytes) => new CborReader(bytes, CborConformanceMode.Lax).PeekState() == CborReaderState.Tag;

        private static bool BodyUsesTags(byte[] body)
        {
            var reader = new CborReader(body, CborConformanceMode.Lax);
            reader.ReadStartMap();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (key is 0 or 4 or 13 or 14 or 18 or 20 && reader.PeekState() == CborReaderState.Tag) return true;
                reader.SkipValue();
            }
            return false;
        }

        internal static void WriteVKeyWitness(CborWriter writer, VKeyWitness witness)
        {
            writer.WriteStartArray(2);
            writer.WriteByteString(witness.VKey.ToArray());
            writer.WriteByteString(witness.Signature.ToArray());
            writer.WriteEndArray();
        }

        internal static void WriteBootstrapWitness(CborWriter writer, BootstrapWitness witness)
        {
            writer.WriteStartArray(4);
            writer.WriteByteString(witness.PublicKey.ToArray());
            writer.WriteByteString(witness.Signature.ToArray());
            writer.WriteByteString(witness.ChainCode.ToArray());
            writer.WriteByteString(witness.Attributes.ToArray());
            writer.WriteEndArray();
        }
    }

    internal static class TransactionWitnessSetOriginals
    {
        internal static TransactionWitnessSet WithPlutusDataOriginal(this TransactionWitnessSet set, Bytes? original)
        {
            set.PlutusDataOriginal = original;
            return set;
        }
    }
}
