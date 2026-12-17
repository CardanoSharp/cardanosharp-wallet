using System;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record Transaction
    {
        private KeepRaw<TransactionBody> body;
        private KeepRaw<TransactionWitnessSet> witnessSet;

        public KeepRaw<TransactionBody> Body { get => body; init => body = value ?? throw new ArgumentNullException(nameof(Body)); }
        public KeepRaw<TransactionWitnessSet> WitnessSet { get => witnessSet; init => witnessSet = value ?? throw new ArgumentNullException(nameof(WitnessSet)); }
        public bool IsValid { get; init; }
        public KeepRaw<AuxiliaryData>? AuxiliaryData { get; private init; }
        public Bytes Id => Body.GetHash();

        public Transaction(KeepRaw<TransactionBody> body, KeepRaw<TransactionWitnessSet> witnessSet, bool isValid = true, KeepRaw<AuxiliaryData>? auxiliaryData = null)
        {
            this.body = body ?? throw new ArgumentNullException(nameof(body));
            this.witnessSet = witnessSet ?? throw new ArgumentNullException(nameof(witnessSet));
            IsValid = isValid;
            AuxiliaryData = auxiliaryData;
        }

        public Transaction WithAuxiliaryData(AuxiliaryData? value) => WithAuxiliaryData(value?.ToRaw());

        public Transaction WithAuxiliaryData(KeepRaw<AuxiliaryData>? raw)
        {
            var builder = Body.ToBuilder();
            builder.AuxiliaryDataHash = raw?.GetHash();
            return this with { Body = builder.Build(), AuxiliaryData = raw };
        }

        public Transaction AddMetadata(ulong label, object value) =>
            AddMetadata(label, value as Metadatum ?? Metadatum.FromJson(
                Newtonsoft.Json.JsonConvert.SerializeObject(value), MetadataJsonSchema.BasicConversions));

        public Transaction AddMetadata(ulong label, Metadatum value) =>
            WithAuxiliaryData((AuxiliaryData?.Value ?? new AuxiliaryData()).AddMetadata(label, value));

        public static KeepRaw<Transaction> FromBytes(byte[] bytes, ICborCodec<Transaction>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionCodec.Instance);

        public byte[] ToBytes(ICborCodec<Transaction>? codec = null) =>
            new KeepRaw<Transaction>(this, codec ?? TransactionCodec.Instance).ToBytes();

        public bool Equals(Transaction? other) => other != null && Equals(Body.Value, other.Body.Value) &&
            Equals(WitnessSet.Value, other.WitnessSet.Value) && IsValid == other.IsValid && Equals(AuxiliaryData?.Value, other.AuxiliaryData?.Value);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((Body.Value.GetHashCode() * 397 ^ WitnessSet.Value.GetHashCode()) * 397 ^ IsValid.GetHashCode()) * 397 ^ (AuxiliaryData?.Value.GetHashCode() ?? 0);
            }
        }
    }
}
