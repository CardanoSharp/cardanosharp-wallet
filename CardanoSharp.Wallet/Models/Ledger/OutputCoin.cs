using System;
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

        public static void ValidateOutput(this TransactionOutput output, ulong coinsPerUtxoByte, uint maxValueSize, uint maxOutputSize)
        {
            var size = output.ToRaw().ToBytes().Length;
            if (size > maxOutputSize) throw new ArgumentException($"Output exceeds {maxOutputSize} bytes.", nameof(output));
            if (new KeepRaw<Value>(output.Amount, ValueCodec.Instance).ToBytes().Length > maxValueSize)
                throw new ArgumentException($"Value exceeds {maxValueSize} bytes.", nameof(output));
            var required = Required(size, coinsPerUtxoByte);
            if (output.Coin < required) throw new ArgumentException($"Output needs at least {required} lovelace.", nameof(output));
        }

        private static ulong Required(int size, ulong price) => checked((160UL + (ulong)size) * price);
    }
}
