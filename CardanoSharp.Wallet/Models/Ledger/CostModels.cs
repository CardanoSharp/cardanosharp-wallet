using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record ExUnitPrices : IComparable<ExUnitPrices>
    {
        public NonnegativeInterval MemoryPrice { get; }
        public NonnegativeInterval StepPrice { get; }

        public ExUnitPrices(NonnegativeInterval memoryPrice, NonnegativeInterval stepPrice)
        {
            MemoryPrice = memoryPrice ?? throw new ArgumentNullException(nameof(memoryPrice));
            StepPrice = stepPrice ?? throw new ArgumentNullException(nameof(stepPrice));
        }

        public int CompareTo(ExUnitPrices? other)
        {
            if (other is null) return 1;
            var memory = MemoryPrice.CompareTo(other.MemoryPrice);
            return memory != 0 ? memory : StepPrice.CompareTo(other.StepPrice);
        }
    }

    public sealed class CostModels : IReadOnlyDictionary<byte, IReadOnlyList<long>>, IEquatable<CostModels>, IComparable<CostModels>
    {
        public const byte PlutusV1Id = 0;
        public const byte PlutusV2Id = 1;
        public const byte PlutusV3Id = 2;
        public const byte HighestKnownLanguageId = 3;

        private static readonly IReadOnlyDictionary<byte, int> InitialParameterCounts = new Dictionary<byte, int> { [0] = 166, [1] = 175 };

        private readonly SortedDictionary<byte, IReadOnlyList<long>> models = new SortedDictionary<byte, IReadOnlyList<long>>();

        public CostModels(IEnumerable<KeyValuePair<byte, IEnumerable<long>>> models)
        {
            if (models == null) throw new ArgumentNullException(nameof(models));
            foreach (var model in models)
            {
                if (model.Value == null) throw new ArgumentException("Cost model values must be non-null.", nameof(models));
                if (this.models.ContainsKey(model.Key)) throw new ArgumentException($"Duplicate cost model for language {model.Key}.", nameof(models));
                this.models.Add(model.Key, new ReadOnlyCollection<long>(model.Value.ToArray()));
            }
        }

        public CostModels(IReadOnlyDictionary<byte, long[]> models)
            : this((models ?? throw new ArgumentNullException(nameof(models))).Select(x => new KeyValuePair<byte, IEnumerable<long>>(x.Key, x.Value)))
        {
        }

        public IReadOnlyList<long>? PlutusV1 => Get(PlutusV1Id);
        public IReadOnlyList<long>? PlutusV2 => Get(PlutusV2Id);
        public IReadOnlyList<long>? PlutusV3 => Get(PlutusV3Id);

        public IReadOnlyDictionary<byte, IReadOnlyList<long>> KnownLanguages =>
            new ReadOnlyDictionary<byte, IReadOnlyList<long>>(models.Where(x => x.Key <= HighestKnownLanguageId).ToDictionary(x => x.Key, x => x.Value));

        public IReadOnlyDictionary<byte, IReadOnlyList<long>> UnknownLanguages =>
            new ReadOnlyDictionary<byte, IReadOnlyList<long>>(models.Where(x => x.Key > HighestKnownLanguageId).ToDictionary(x => x.Key, x => x.Value));

        public static CostModels FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, CostModelsCodec.Instance).Value;

        public static CostModels FromBytes(byte[] bytes, uint protocolMajorVersion)
        {
            var result = FromBytes(bytes);
            result.CheckProtocolVersion(protocolMajorVersion);
            return result;
        }

        public byte[] ToBytes() => new KeepRaw<CostModels>(this, CostModelsCodec.Instance).ToBytes();

        public void CheckProtocolVersion(uint protocolMajorVersion)
        {
            if (protocolMajorVersion >= 9) return;
            foreach (var model in models)
            {
                if (!InitialParameterCounts.TryGetValue(model.Key, out var count))
                    throw new FormatException($"Before protocol version 9 only Plutus V1 and V2 cost models decode, not language {model.Key}.");
                if (model.Value.Count != count)
                    throw new FormatException($"Before protocol version 9 a language {model.Key} cost model has exactly {count} values, not {model.Value.Count}.");
            }
        }

        public CostModels Update(CostModels update)
        {
            if (update == null) throw new ArgumentNullException(nameof(update));
            var merged = models.ToDictionary(x => x.Key, x => (IEnumerable<long>)x.Value);
            foreach (var model in update.models) merged[model.Key] = model.Value;
            return new CostModels(merged);
        }

        public IReadOnlyList<long> this[byte key] => models[key];
        public IEnumerable<byte> Keys => models.Keys;
        public IEnumerable<IReadOnlyList<long>> Values => models.Values;
        public int Count => models.Count;
        public bool ContainsKey(byte key) => models.ContainsKey(key);
        public bool TryGetValue(byte key, out IReadOnlyList<long> value) => models.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<byte, IReadOnlyList<long>>> GetEnumerator() => models.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private IReadOnlyList<long>? Get(byte id) => models.TryGetValue(id, out var value) ? value : null;

        public bool Equals(CostModels? other) =>
            other != null && models.Count == other.models.Count &&
            models.Zip(other.models, (a, b) => a.Key == b.Key && a.Value.SequenceEqual(b.Value)).All(x => x);

        public override bool Equals(object? obj) => obj is CostModels other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var model in models)
                {
                    hash = hash * 397 ^ model.Key;
                    foreach (var value in model.Value) hash = hash * 397 ^ value.GetHashCode();
                }
                return hash;
            }
        }

        public int CompareTo(CostModels? other)
        {
            if (other is null) return 1;
            using var a = models.GetEnumerator();
            using var b = other.models.GetEnumerator();
            while (true)
            {
                var hasA = a.MoveNext();
                var hasB = b.MoveNext();
                if (!hasA || !hasB) return hasA.CompareTo(hasB);
                if (a.Current.Key != b.Current.Key) return a.Current.Key.CompareTo(b.Current.Key);
                var count = Math.Min(a.Current.Value.Count, b.Current.Value.Count);
                for (var i = 0; i < count; i++)
                    if (a.Current.Value[i] != b.Current.Value[i]) return a.Current.Value[i].CompareTo(b.Current.Value[i]);
                if (a.Current.Value.Count != b.Current.Value.Count) return a.Current.Value.Count.CompareTo(b.Current.Value.Count);
            }
        }
    }
}
