using System;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public static class OutputCoin
    {
        public static TransactionOutput WithMinCoin(this TransactionOutput output, ulong coinsPerUtxoByte)
        {
            ulong coin = 0;
            while (true)
            {
                var candidate = new TransactionOutput(output.Address, output.Amount with { Coin = coin },
                    output.DatumHash, output.InlineDatum, output.ScriptRef);
                var required = Required(candidate.ToRaw().ToBytes().Length, coinsPerUtxoByte);
                if (coin == required) return candidate;
                coin = required;
            }
        }

        public static void ValidateOutput(this TransactionOutput output, ulong coinsPerUtxoByte, uint maxValueSize, uint maxOutputSize) =>
            output.ToRaw().ValidateOutput(coinsPerUtxoByte, maxValueSize, maxOutputSize);

        public static void ValidateOutput(this KeepRaw<TransactionOutput> output, ulong coinsPerUtxoByte, uint maxValueSize, uint maxOutputSize)
        {
            var bytes = output.ToBytes();
            if (bytes.Length > maxOutputSize) throw new ArgumentException($"Output exceeds {maxOutputSize} bytes.", nameof(output));
            if (EncodedValueSize(bytes) > maxValueSize)
                throw new ArgumentException($"Value exceeds {maxValueSize} bytes.", nameof(output));
            var required = Required(bytes.Length, coinsPerUtxoByte);
            if (output.Value.Coin < required) throw new ArgumentException($"Output needs at least {required} lovelace.", nameof(output));
        }

        private static int EncodedValueSize(byte[] output)
        {
            var reader = new CborReader(output, CborConformanceMode.Lax);
            if (reader.PeekState() == CborReaderState.StartArray)
            {
                reader.ReadStartArray();
                reader.SkipValue();
                return reader.ReadEncodedValue().Length;
            }

            reader.ReadStartMap();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                if (reader.ReadUInt64() == 1) return reader.ReadEncodedValue().Length;
                reader.SkipValue();
            }
            throw new FormatException("Missing transaction output value.");
        }

        private static ulong Required(int size, ulong price) => checked((160UL + (ulong)size) * price);
    }
}
