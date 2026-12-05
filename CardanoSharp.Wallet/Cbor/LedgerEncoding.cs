using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public static class LedgerEncoding
    {
        public static KeepRaw<TransactionInput> ToRaw(this TransactionInput value) =>
            new KeepRaw<TransactionInput>(value, TransactionBodyCodec.InputCodec.Instance);

        public static KeepRaw<TransactionOutput> ToRaw(this TransactionOutput value) =>
            new KeepRaw<TransactionOutput>(value, TransactionBodyCodec.OutputCodec.Instance);

        public static KeepRaw<HistoricalProtocolParameterUpdate> ToRaw(this HistoricalProtocolParameterUpdate value) =>
            new KeepRaw<HistoricalProtocolParameterUpdate>(value, TransactionBodyCodec.ParameterCodec.Instance);

        public static KeepRaw<HistoricalUpdate> ToRaw(this HistoricalUpdate value) =>
            new KeepRaw<HistoricalUpdate>(value, TransactionBodyCodec.UpdateCodec.Instance);
    }
}
