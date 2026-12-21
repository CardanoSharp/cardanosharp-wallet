using System;
using System.Linq;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Extensions.Models;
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

        public Transaction Sign(PrivateKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return AddWitness(new VKeyWitness(new Bytes(key.GetPublicKey(false).Key), new Bytes(key.Sign(Id.ToArray()))));
        }

        public Transaction SignBootstrap(PrivateKey key, Address address)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (key.Key.Length != 64 || key.Chaincode?.Length != 32)
                throw new ArgumentException("Bootstrap signing requires a 96-byte extended key.", nameof(key));
            if (address?.ByronAttributes == null) throw new ArgumentException("Expected a Byron address.", nameof(address));
            return AddWitness(new BootstrapWitness(new Bytes(key.GetPublicKey(false).Key), new Bytes(key.Sign(Id.ToArray())),
                new Bytes(key.Chaincode), new Bytes(address.ByronAttributes)));
        }

        public Transaction AddWitness(VKeyWitness witness)
        {
            if (witness == null) throw new ArgumentNullException(nameof(witness));
            if (WitnessSet.Value.VKeyWitnesses?.Contains(witness) == true) return this;
            return this with { WitnessSet = TransactionWitnessSetCodec.Append(this, 0, w => TransactionWitnessSetCodec.WriteVKeyWitness(w, witness)) };
        }

        public Transaction AddWitness(BootstrapWitness witness)
        {
            if (witness == null) throw new ArgumentNullException(nameof(witness));
            if (WitnessSet.Value.BootstrapWitnesses?.Contains(witness) == true) return this;
            return this with { WitnessSet = TransactionWitnessSetCodec.Append(this, 2, w => TransactionWitnessSetCodec.WriteBootstrapWitness(w, witness)) };
        }

        public Transaction AddMetadata(ulong label, object value) =>
            AddMetadata(label, value as Metadatum ?? Metadatum.FromJson(
                Newtonsoft.Json.JsonConvert.SerializeObject(value), MetadataJsonSchema.BasicConversions));

        public Transaction AddMetadata(ulong label, Metadatum value) =>
            WithAuxiliaryData((AuxiliaryData?.Value ?? new AuxiliaryData()).AddMetadata(label, value));

        public static KeepRaw<Transaction> FromBytes(byte[] bytes, ICborCodec<Transaction>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionCodec.Instance);

        public static KeepRaw<Transaction> FromBytes(byte[] bytes, LedgerEra era)
        {
            var tx = FromBytes(bytes, TransactionCodec.ForEra(era));
            tx.Value.Body.Value.CheckEra(era);
            return tx;
        }

        public byte[] ToBytes(LedgerEra era)
        {
            Body.Value.CheckEra(era);
            return ToBytes(TransactionCodec.ForEra(era));
        }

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
