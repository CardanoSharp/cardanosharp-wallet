using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionWitnessSetCodec : ICborCodec<TransactionWitnessSet>
    {
        public static TransactionWitnessSetCodec Instance { get; } = new TransactionWitnessSetCodec();

        public TransactionWitnessSet Read(CborReader reader)
        {
            reader.ReadStartMap();
            var items = new Dictionary<ulong, Bytes>();
            List<VKeyWitness>? vKeys = null;
            List<BootstrapWitness>? bootstraps = null;
            var keys = new HashSet<ulong>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!keys.Add(key)) throw new FormatException("Duplicate witness set field.");
                switch (key)
                {
                    case 0: vKeys = ReadWitnesses(reader, ReadVKeyWitness); break;
                    case 2: bootstraps = ReadWitnesses(reader, ReadBootstrapWitness); break;
                    case 1:
                    case 3:
                    case 4:
                    case 5:
                    case 6:
                    case 7: items[key] = new Bytes(reader.ReadEncodedValue().ToArray()); break;
                    default: throw new FormatException("Unsupported witness set field: " + key);
                }
            }
            reader.ReadEndMap();
            Bytes? Item(ulong key) => items.TryGetValue(key, out var value) ? value : (Bytes?)null;
            return new TransactionWitnessSet
            {
                VKeyWitnesses = vKeys,
                BootstrapWitnesses = bootstraps,
                NativeScripts = Item(1),
                PlutusV1Scripts = Item(3),
                PlutusData = Item(4),
                Redeemers = Item(5),
                PlutusV2Scripts = Item(6),
                PlutusV3Scripts = Item(7)
            };
        }

        public void Write(CborWriter writer, TransactionWitnessSet value)
        {
            var fields = new (ulong Key, bool Present, Action Write)[]
            {
                (0, value.VKeyWitnesses != null, () => TransactionBodyCodec.WriteSet(writer, value.VKeyWitnesses!, x => WriteVKeyWitness(writer, x))),
                (1, value.NativeScripts.HasValue, () => writer.WriteEncodedValue(value.NativeScripts!.Value.ToArray())),
                (2, value.BootstrapWitnesses != null, () => TransactionBodyCodec.WriteSet(writer, value.BootstrapWitnesses!, x => WriteBootstrapWitness(writer, x))),
                (3, value.PlutusV1Scripts.HasValue, () => writer.WriteEncodedValue(value.PlutusV1Scripts!.Value.ToArray())),
                (6, value.PlutusV2Scripts.HasValue, () => writer.WriteEncodedValue(value.PlutusV2Scripts!.Value.ToArray())),
                (7, value.PlutusV3Scripts.HasValue, () => writer.WriteEncodedValue(value.PlutusV3Scripts!.Value.ToArray())),
                (4, value.PlutusData.HasValue, () => writer.WriteEncodedValue(value.PlutusData!.Value.ToArray())),
                (5, value.Redeemers.HasValue, () => writer.WriteEncodedValue(value.Redeemers!.Value.ToArray()))
            };
            writer.WriteStartMap(fields.Count(x => x.Present));
            foreach (var field in fields.Where(x => x.Present))
            {
                writer.WriteUInt64(field.Key);
                field.Write();
            }
            writer.WriteEndMap();
        }

        private static List<T> ReadWitnesses<T>(CborReader reader, Func<CborReader, T> read)
        {
            TransactionBodyCodec.ReadSetTag(reader);
            reader.ReadStartArray();
            var result = new List<T>();
            while (reader.PeekState() != CborReaderState.EndArray) result.Add(read(reader));
            reader.ReadEndArray();
            if (result.Count == 0) throw new FormatException("Witness set field must be non-empty when present.");
            return result;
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

        private static void WriteVKeyWitness(CborWriter writer, VKeyWitness witness)
        {
            writer.WriteStartArray(2);
            writer.WriteByteString(witness.VKey.ToArray());
            writer.WriteByteString(witness.Signature.ToArray());
            writer.WriteEndArray();
        }

        private static void WriteBootstrapWitness(CborWriter writer, BootstrapWitness witness)
        {
            writer.WriteStartArray(4);
            writer.WriteByteString(witness.PublicKey.ToArray());
            writer.WriteByteString(witness.Signature.ToArray());
            writer.WriteByteString(witness.ChainCode.ToArray());
            writer.WriteByteString(witness.Attributes.ToArray());
            writer.WriteEndArray();
        }
    }
}
