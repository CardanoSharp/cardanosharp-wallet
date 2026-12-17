using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record AuxiliaryData
    {
        private IReadOnlyDictionary<ulong, Metadatum>? metadata;
        public IReadOnlyDictionary<ulong, Metadatum>? Metadata
        {
            get => metadata;
            init
            {
                var copy = value == null ? null : new OrderedMap<ulong, Metadatum>(value);
                if (copy != null && copy.Values.Any(x => x == null)) throw new ArgumentException("Missing metadata value.");
                metadata = copy == null ? null : new ReadOnlyDictionary<ulong, Metadatum>(copy);
            }
        }

        private IReadOnlyList<NativeScript>? nativeScripts;
        private IReadOnlyList<PlutusScript>? plutusScripts;
        public bool PreferAlonzoFormat { get; init; }
        public IReadOnlyList<NativeScript>? NativeScripts
        {
            get => nativeScripts;
            init => nativeScripts = Snapshot(value);
        }

        public IReadOnlyList<PlutusScript>? PlutusScripts
        {
            get => plutusScripts;
            init => plutusScripts = Snapshot(value?.OrderBy(x => x?.Language));
        }

        private static IReadOnlyList<T>? Snapshot<T>(IEnumerable<T>? scripts) where T : Script
        {
            if (scripts == null) return null;
            var copy = scripts.ToArray();
            if (copy.Any(x => x == null)) throw new ArgumentException("Missing auxiliary script.", nameof(scripts));
            return Array.AsReadOnly(copy);
        }

        public AuxiliaryData AddMetadata(ulong label, Metadatum value)
        {
            var entries = Metadata == null ? new OrderedMap<ulong, Metadatum>() : new OrderedMap<ulong, Metadatum>(Metadata);
            entries[label] = value ?? throw new ArgumentNullException(nameof(value));
            return this with { Metadata = entries };
        }

        public static KeepRaw<AuxiliaryData> FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, AuxiliaryDataCodec.Instance);
        public KeepRaw<AuxiliaryData> ToRaw() => new KeepRaw<AuxiliaryData>(this, AuxiliaryDataCodec.Instance);
        public byte[] ToBytes() => ToRaw().ToBytes();

        internal bool UsesTag => PreferAlonzoFormat || Metadata == null || PlutusScripts != null;

        public bool Equals(AuxiliaryData? other) => other != null && UsesTag == other.UsesTag &&
            Same(Metadata, other.Metadata) && Same(NativeScripts, other.NativeScripts) && Same(PlutusScripts, other.PlutusScripts);

        private static bool Same<T>(IEnumerable<T>? a, IEnumerable<T>? b) =>
            a == null ? b == null : b != null && a.SequenceEqual(b);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = UsesTag.GetHashCode();
                if (Metadata != null)
                    foreach (var entry in Metadata)
                        hash = (hash * 397 ^ entry.Key.GetHashCode()) * 397 ^ entry.Value.GetHashCode();
                if (NativeScripts != null)
                    foreach (var script in NativeScripts) hash = hash * 397 ^ script.GetHashCode();
                if (PlutusScripts != null)
                    foreach (var script in PlutusScripts) hash = hash * 397 ^ script.GetHashCode();
                return hash;
            }
        }
    }

    public static class AuxiliaryDataBytes
    {
        public static Bytes GetHash(this KeepRaw<AuxiliaryData> data) => new Bytes(HashUtility.Blake2b256(data.ToBytes()));
    }
}
