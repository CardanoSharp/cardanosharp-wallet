using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record VKeyWitness
    {
        public Bytes VKey { get; }
        public Bytes Signature { get; }
        public VKeyWitness(Bytes vKey, Bytes signature)
        {
            if (vKey.Length != 32) throw new ArgumentException("Verification key must contain 32 bytes.", nameof(vKey));
            if (signature.Length != 64) throw new ArgumentException("Signature must contain 64 bytes.", nameof(signature));
            VKey = vKey;
            Signature = signature;
        }
    }

    public sealed record BootstrapWitness
    {
        public Bytes PublicKey { get; }
        public Bytes Signature { get; }
        public Bytes ChainCode { get; }
        public Bytes Attributes { get; }
        public BootstrapWitness(Bytes publicKey, Bytes signature, Bytes chainCode, Bytes attributes)
        {
            if (publicKey.Length != 32) throw new ArgumentException("Public key must contain 32 bytes.", nameof(publicKey));
            if (signature.Length != 64) throw new ArgumentException("Signature must contain 64 bytes.", nameof(signature));
            if (chainCode.Length != 32) throw new ArgumentException("Chain code must contain 32 bytes.", nameof(chainCode));
            PublicKey = publicKey;
            Signature = signature;
            ChainCode = chainCode;
            Attributes = attributes;
        }
    }

    public sealed record TransactionWitnessSet
    {
        private IReadOnlyList<VKeyWitness>? vKeyWitnesses;
        private IReadOnlyList<BootstrapWitness>? bootstrapWitnesses;
        private Bytes? nativeScripts, plutusV1Scripts, plutusData, redeemers, plutusV2Scripts, plutusV3Scripts;

        public IReadOnlyList<VKeyWitness>? VKeyWitnesses { get => vKeyWitnesses; init => vKeyWitnesses = WitnessSet(value, nameof(VKeyWitnesses)); }
        public IReadOnlyList<BootstrapWitness>? BootstrapWitnesses { get => bootstrapWitnesses; init => bootstrapWitnesses = WitnessSet(value, nameof(BootstrapWitnesses)); }
        public Bytes? NativeScripts { get => nativeScripts; init => nativeScripts = Item(value, nameof(NativeScripts)); }
        public Bytes? PlutusV1Scripts { get => plutusV1Scripts; init => plutusV1Scripts = Item(value, nameof(PlutusV1Scripts)); }
        public Bytes? PlutusData { get => plutusData; init => plutusData = Item(value, nameof(PlutusData)); }
        public Bytes? Redeemers { get => redeemers; init => redeemers = Item(value, nameof(Redeemers)); }
        public Bytes? PlutusV2Scripts { get => plutusV2Scripts; init => plutusV2Scripts = Item(value, nameof(PlutusV2Scripts)); }
        public Bytes? PlutusV3Scripts { get => plutusV3Scripts; init => plutusV3Scripts = Item(value, nameof(PlutusV3Scripts)); }

        public static KeepRaw<TransactionWitnessSet> FromBytes(byte[] bytes, ICborCodec<TransactionWitnessSet>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionWitnessSetCodec.Instance);

        public byte[] ToBytes(ICborCodec<TransactionWitnessSet>? codec = null) =>
            new KeepRaw<TransactionWitnessSet>(this, codec ?? TransactionWitnessSetCodec.Instance).ToBytes();

        public bool Equals(TransactionWitnessSet? other) => other != null &&
            SameItems(VKeyWitnesses, other.VKeyWitnesses) && SameItems(BootstrapWitnesses, other.BootstrapWitnesses) &&
            NativeScripts == other.NativeScripts && PlutusV1Scripts == other.PlutusV1Scripts && PlutusData == other.PlutusData &&
            Redeemers == other.Redeemers && PlutusV2Scripts == other.PlutusV2Scripts && PlutusV3Scripts == other.PlutusV3Scripts;

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var witness in VKeyWitnesses ?? Array.Empty<VKeyWitness>()) hash = hash * 397 ^ witness.GetHashCode();
                foreach (var witness in BootstrapWitnesses ?? Array.Empty<BootstrapWitness>()) hash = hash * 397 ^ witness.GetHashCode();
                foreach (var item in new[] { NativeScripts, PlutusV1Scripts, PlutusData, Redeemers, PlutusV2Scripts, PlutusV3Scripts })
                    hash = hash * 397 ^ item.GetHashCode();
                return hash;
            }
        }

        private static IReadOnlyList<T>? WitnessSet<T>(IEnumerable<T>? witnesses, string name) where T : class
        {
            if (witnesses == null) return null;
            var array = witnesses.ToArray();
            if (array.Any(x => x == null)) throw new ArgumentException(name + " must contain non-null values.", name);
            var seen = new HashSet<T>();
            var result = array.Where(x => seen.Add(x)).ToArray();
            if (result.Length == 0) throw new ArgumentException(name + " must be null or non-empty.", name);
            return new ReadOnlyCollection<T>(result);
        }

        private static Bytes? Item(Bytes? value, string name) =>
            value.HasValue && !OutputPayload.IsSingleItem(value.Value)
                ? throw new ArgumentException(name + " must be one complete CBOR item.", name)
                : value;

        private static bool SameItems<T>(IEnumerable<T>? left, IEnumerable<T>? right) =>
            left == null || right == null ? left == null && right == null : left.SequenceEqual(right);
    }
}
