using System;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record Transaction
    {
        private KeepRaw<TransactionBody> body;
        private KeepRaw<TransactionWitnessSet> witnessSet;
        private Bytes? auxiliaryData;

        public KeepRaw<TransactionBody> Body { get => body; init => body = value ?? throw new ArgumentNullException(nameof(Body)); }
        public KeepRaw<TransactionWitnessSet> WitnessSet { get => witnessSet; init => witnessSet = value ?? throw new ArgumentNullException(nameof(WitnessSet)); }
        public bool IsValid { get; init; }
        public Bytes? AuxiliaryData
        {
            get => auxiliaryData;
            init => auxiliaryData = value.HasValue && !TransactionCodec.IsAuxiliaryDataShape(value.Value)
                ? throw new ArgumentException("Auxiliary data must be one map, array or tag 259 item.", nameof(AuxiliaryData))
                : value;
        }
        public Bytes Id => Body.GetHash();

        public Transaction(KeepRaw<TransactionBody> body, KeepRaw<TransactionWitnessSet> witnessSet, bool isValid = true, Bytes? auxiliaryData = null)
        {
            this.body = body ?? throw new ArgumentNullException(nameof(body));
            this.witnessSet = witnessSet ?? throw new ArgumentNullException(nameof(witnessSet));
            IsValid = isValid;
            AuxiliaryData = auxiliaryData;
        }

        public static KeepRaw<Transaction> FromBytes(byte[] bytes, ICborCodec<Transaction>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionCodec.Instance);

        public byte[] ToBytes(ICborCodec<Transaction>? codec = null) =>
            new KeepRaw<Transaction>(this, codec ?? TransactionCodec.Instance).ToBytes();

        public bool Equals(Transaction? other) => other != null && Equals(Body.Value, other.Body.Value) &&
            Equals(WitnessSet.Value, other.WitnessSet.Value) && IsValid == other.IsValid && AuxiliaryData == other.AuxiliaryData;

        public override int GetHashCode()
        {
            unchecked
            {
                return ((Body.Value.GetHashCode() * 397 ^ WitnessSet.Value.GetHashCode()) * 397 ^ IsValid.GetHashCode()) * 397 ^ AuxiliaryData.GetHashCode();
            }
        }
    }
}
