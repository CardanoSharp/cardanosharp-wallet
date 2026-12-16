using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record TransactionInput
    {
        public Bytes TransactionId { get; }
        public uint Index { get; }
        public TransactionInput(Bytes transactionId, uint index)
        {
            if (transactionId.Length != 32) throw new ArgumentException("Transaction ID must contain 32 bytes.", nameof(transactionId));
            TransactionId = transactionId;
            Index = index;
        }
    }

    public sealed record TransactionOutput
    {
        public Bytes Address { get; }
        public Value Amount { get; }
        public Bytes? DatumHash { get; }
        public Bytes? InlineDatum { get; }
        public Bytes? ScriptRef { get; }
        public ulong Coin => Amount.Coin;
        public TransactionOutput(Bytes address, ulong coin) : this(address, new Value(coin)) { }
        public TransactionOutput(Bytes address, Value amount, Bytes? datumHash = null, Bytes? inlineDatum = null, Bytes? scriptRef = null)
        {
            if (address.Length == 0) throw new ArgumentException("Address must contain bytes.", nameof(address));
            if (datumHash.HasValue && datumHash.Value.Length != 32)
                throw new ArgumentException("Datum hash must contain 32 bytes.", nameof(datumHash));
            if (datumHash.HasValue && inlineDatum.HasValue)
                throw new ArgumentException("An output holds either a datum hash or an inline datum.", nameof(inlineDatum));
            if (inlineDatum.HasValue && !OutputPayload.IsSingleItem(inlineDatum.Value))
                throw new ArgumentException("Inline datum must be one complete CBOR item.", nameof(inlineDatum));
            if (scriptRef.HasValue && !OutputPayload.IsScriptRef(scriptRef.Value))
                throw new ArgumentException("Script reference must be [0, native_script] or [1-3, bytes].", nameof(scriptRef));
            Address = address;
            Amount = amount ?? throw new ArgumentNullException(nameof(amount));
            DatumHash = datumHash;
            InlineDatum = inlineDatum;
            ScriptRef = scriptRef;
        }
    }
    public sealed record ProtocolVersion
    {
        public uint Major { get; }
        public uint Minor { get; }
        public ProtocolVersion(uint major, uint minor)
        {
            Major = major;
            Minor = minor;
        }
    }
    public sealed record HistoricalProtocolParameterUpdate
    {
        public ProtocolVersion ProtocolVersion { get; }
        public HistoricalProtocolParameterUpdate(ProtocolVersion protocolVersion) =>
            ProtocolVersion = protocolVersion ?? throw new ArgumentNullException(nameof(protocolVersion));
    }

    public sealed record HistoricalUpdate
    {
        public IReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> Proposals { get; }
        public uint Epoch { get; }
        public HistoricalUpdate(IReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> proposals, uint epoch)
        {
            if (proposals == null) throw new ArgumentNullException(nameof(proposals));
            if (proposals.Any(x => x.Key.Length != 28 || x.Value == null))
                throw new ArgumentException("Proposals require 28-byte genesis keys and non-null updates.", nameof(proposals));
            Proposals = new ReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>(proposals.ToDictionary(x => x.Key, x => x.Value));
            Epoch = epoch;
        }

        public bool Equals(HistoricalUpdate? other) => other != null && Epoch == other.Epoch &&
            Proposals.Select(x => new KeyValuePair<Bytes, HistoricalProtocolParameterUpdate>(x.Key, x.Value.Value))
                .SequenceEqual(other.Proposals.Select(x => new KeyValuePair<Bytes, HistoricalProtocolParameterUpdate>(x.Key, x.Value.Value)));

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Epoch.GetHashCode();
                foreach (var proposal in Proposals)
                    hash = (hash * 397 ^ proposal.Key.GetHashCode()) * 397 ^ proposal.Value.Value.GetHashCode();
                return hash;
            }
        }
    }

    public sealed record TransactionBody
    {
        public IReadOnlyList<KeepRaw<TransactionInput>> Inputs { get; }
        public IReadOnlyList<KeepRaw<TransactionOutput>> Outputs { get; }
        public ulong Fee { get; init; }
        public ulong? Ttl { get; init; }
        public KeepRaw<HistoricalUpdate>? Update { get; init; }

        public TransactionBody(IEnumerable<KeepRaw<TransactionInput>> inputs, IEnumerable<KeepRaw<TransactionOutput>> outputs,
            ulong fee, ulong? ttl = null, KeepRaw<HistoricalUpdate>? update = null)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (outputs == null) throw new ArgumentNullException(nameof(outputs));
            var inputArray = inputs.ToArray();
            if (inputArray.Any(x => x == null)) throw new ArgumentException("Inputs must contain non-null values.", nameof(inputs));
            var seen = new HashSet<TransactionInput>();
            Inputs = new ReadOnlyCollection<KeepRaw<TransactionInput>>(inputArray.Where(x => seen.Add(x.Value)).ToArray());
            Outputs = new ReadOnlyCollection<KeepRaw<TransactionOutput>>(outputs.ToArray());
            if (Outputs.Any(x => x == null)) throw new ArgumentException("Outputs must contain non-null values.", nameof(outputs));
            Fee = fee;
            Ttl = ttl;
            Update = update;
        }

        public static KeepRaw<TransactionBody> FromBytes(byte[] bytes, ICborCodec<TransactionBody>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionBodyCodec.Instance);

        public byte[] ToBytes(ICborCodec<TransactionBody>? codec = null) =>
            new KeepRaw<TransactionBody>(this, codec ?? TransactionBodyCodec.Instance).ToBytes();

        public TransactionBodyBuilder ToBuilder() => new TransactionBodyBuilder(this);

        public bool Equals(TransactionBody? other) => other != null && Fee == other.Fee && Ttl == other.Ttl &&
            Inputs.Select(x => x.Value).SequenceEqual(other.Inputs.Select(x => x.Value)) &&
            Outputs.Select(x => x.Value).SequenceEqual(other.Outputs.Select(x => x.Value)) &&
            Equals(Update?.Value, other.Update?.Value);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Fee.GetHashCode() * 397 ^ Ttl.GetHashCode();
                foreach (var input in Inputs) hash = hash * 397 ^ input.Value.GetHashCode();
                foreach (var output in Outputs) hash = hash * 397 ^ output.Value.GetHashCode();
                return hash * 397 ^ (Update?.Value.GetHashCode() ?? 0);
            }
        }
    }

    public sealed class TransactionBodyBuilder
    {
        public IList<KeepRaw<TransactionInput>> Inputs { get; }
        public IList<KeepRaw<TransactionOutput>> Outputs { get; }
        public ulong Fee { get; set; }
        public ulong? Ttl { get; set; }
        public KeepRaw<HistoricalUpdate>? Update { get; set; }

        internal TransactionBodyBuilder(TransactionBody body)
        {
            Inputs = body.Inputs.ToList();
            Outputs = body.Outputs.ToList();
            Fee = body.Fee;
            Ttl = body.Ttl;
            Update = body.Update;
        }

        public KeepRaw<TransactionBody> Build() => new KeepRaw<TransactionBody>(
            new TransactionBody(Inputs, Outputs, Fee, Ttl, Update), TransactionBodyCodec.Instance);
    }

    public static class TransactionBodyBytes
    {
        public static Bytes GetHash(this KeepRaw<TransactionBody> body) => new Bytes(HashUtility.Blake2b256(body.ToBytes()));
        public static TransactionBodyBuilder ToBuilder(this KeepRaw<TransactionBody> body) => body.Value.ToBuilder();
    }
}
