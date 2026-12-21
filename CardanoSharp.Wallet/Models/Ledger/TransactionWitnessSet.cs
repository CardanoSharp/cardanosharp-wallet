using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;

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

        public Bytes? ScriptDataHash(CostModels? models, IEnumerable<Language> languages)
        {
            var preimage = ScriptDataPreimage(models, languages);
            return preimage.HasValue ? new Bytes(HashUtility.Blake2b256(preimage.Value.ToArray())) : null;
        }

        public Bytes? ScriptDataPreimage(CostModels? models, IEnumerable<Language> languages)
        {
            if (Redeemers?.Count == 0)
                throw new InvalidOperationException("An explicit redeemer container must be nonempty.");
            var needed = languages.Distinct().OrderBy(x => x == Language.PlutusV1 ? 3 : (int)x).ToArray();
            if (Redeemers == null && !(PlutusData?.Count > 0) && needed.Length == 0) return null;

            var writer = new CborWriter(CborConformanceMode.Lax, allowMultipleRootLevelValues: true);
            if (Redeemers == null)
            {
                writer.WriteStartMap(0);
                writer.WriteEndMap();
            }
            else RedeemersCodec.Instance.Write(writer, Redeemers);
            if (PlutusData?.Count > 0) TransactionWitnessSetCodec.WriteDatums(writer, this);
            writer.WriteStartMap(needed.Length);
            foreach (var language in needed)
            {
                if (!Enum.IsDefined(typeof(Language), language) || models == null || !models.TryGetValue((byte)language, out var costs))
                    throw new InvalidOperationException($"Missing cost model for {language}.");
                if (language == Language.PlutusV1)
                {
                    writer.WriteByteString(new byte[] { 0 });
                    var inner = new CborWriter(CborConformanceMode.Lax);
                    inner.WriteStartArray(null);
                    foreach (var cost in costs) inner.WriteInt64(cost);
                    inner.WriteEndArray();
                    writer.WriteByteString(inner.Encode());
                }
                else
                {
                    writer.WriteInt32((int)language);
                    writer.WriteStartArray(costs.Count);
                    foreach (var cost in costs) writer.WriteInt64(cost);
                    writer.WriteEndArray();
                }
            }
            writer.WriteEndMap();
            return new Bytes(writer.Encode());
        }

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
