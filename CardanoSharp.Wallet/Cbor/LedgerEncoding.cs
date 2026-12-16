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

        public static KeepRaw<TransactionBody> ToRaw(this TransactionBody value) =>
            new KeepRaw<TransactionBody>(value, TransactionBodyCodec.Instance);

        public static KeepRaw<TransactionWitnessSet> ToRaw(this TransactionWitnessSet value) =>
            new KeepRaw<TransactionWitnessSet>(value, TransactionWitnessSetCodec.Instance);

        public static KeepRaw<Transaction> ToRaw(this Transaction value) =>
            new KeepRaw<Transaction>(value, TransactionCodec.Instance);
    }
}
