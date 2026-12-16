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
        private IReadOnlyList<NativeScript>? nativeScripts;
        private IReadOnlyList<BootstrapWitness>? bootstrapWitnesses;
        private IReadOnlyList<PlutusScript>? plutusScripts;
        private IReadOnlyList<PlutusData>? plutusData;

        public IReadOnlyList<VKeyWitness>? VKeyWitnesses { get => vKeyWitnesses; init => vKeyWitnesses = Distinct(value, x => x, nameof(VKeyWitnesses)); }
        public IReadOnlyList<NativeScript>? NativeScripts { get => nativeScripts; init => nativeScripts = Distinct(value, x => x.Hash(), nameof(NativeScripts)); }
        public IReadOnlyList<BootstrapWitness>? BootstrapWitnesses { get => bootstrapWitnesses; init => bootstrapWitnesses = Distinct(value, x => x, nameof(BootstrapWitnesses)); }
        public IReadOnlyList<PlutusScript>? PlutusScripts { get => plutusScripts; init => plutusScripts = Distinct(value?.OrderBy(x => x?.Language ?? default), x => x, nameof(PlutusScripts)); }
        public IReadOnlyList<PlutusData>? PlutusData
        {
            get => plutusData;
            init
            {
                plutusData = Distinct(value, x => x.Hash(), nameof(PlutusData));
                PlutusDataOriginal = null;
            }
        }
        public Redeemers? Redeemers { get; init; }

        internal Bytes? PlutusDataOriginal { get; set; }

        public static KeepRaw<TransactionWitnessSet> FromBytes(byte[] bytes, ICborCodec<TransactionWitnessSet>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionWitnessSetCodec.Instance);

        public byte[] ToBytes(ICborCodec<TransactionWitnessSet>? codec = null) =>
            new KeepRaw<TransactionWitnessSet>(this, codec ?? TransactionWitnessSetCodec.Instance).ToBytes();

        public bool Equals(TransactionWitnessSet? other) => other != null &&
            SameItems(VKeyWitnesses, other.VKeyWitnesses) && SameItems(NativeScripts, other.NativeScripts) &&
            SameItems(BootstrapWitnesses, other.BootstrapWitnesses) && SameItems(PlutusScripts, other.PlutusScripts) &&
            SameItems(PlutusData, other.PlutusData) && Equals(Redeemers, other.Redeemers);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var witness in VKeyWitnesses ?? Array.Empty<VKeyWitness>()) hash = hash * 397 ^ witness.GetHashCode();
                foreach (var script in NativeScripts ?? Array.Empty<NativeScript>()) hash = hash * 397 ^ script.GetHashCode();
                foreach (var witness in BootstrapWitnesses ?? Array.Empty<BootstrapWitness>()) hash = hash * 397 ^ witness.GetHashCode();
                foreach (var script in PlutusScripts ?? Array.Empty<PlutusScript>()) hash = hash * 397 ^ script.GetHashCode();
                foreach (var datum in PlutusData ?? Array.Empty<PlutusData>()) hash = hash * 397 ^ datum.GetHashCode();
                return hash * 397 ^ (Redeemers?.GetHashCode() ?? 0);
            }
        }

        private static IReadOnlyList<T>? Distinct<T, TKey>(IEnumerable<T>? items, Func<T, TKey> key, string name) where T : class
        {
            if (items == null) return null;
            var array = items.ToArray();
            if (array.Any(x => x == null)) throw new ArgumentException(name + " must contain non-null values.", name);
            var seen = new HashSet<TKey>();
            return new ReadOnlyCollection<T>(array.Where(x => seen.Add(key(x))).ToArray());
        }

        private static bool SameItems<T>(IEnumerable<T>? left, IEnumerable<T>? right) =>
            left == null || right == null ? left == null && right == null : left.SequenceEqual(right);
    }
}
