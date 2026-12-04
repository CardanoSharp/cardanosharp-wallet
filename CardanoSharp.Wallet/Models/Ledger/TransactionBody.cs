using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record TransactionInput(Bytes TransactionId, uint Index);
    public sealed record TransactionOutput(Bytes Address, ulong Coin);
    public sealed record ProtocolVersion(ulong Major, uint Minor);
    public sealed record HistoricalProtocolParameterUpdate(ProtocolVersion ProtocolVersion);

    public sealed record HistoricalUpdate
    {
        public IReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> Proposals { get; }
        public ulong Epoch { get; }
        public HistoricalUpdate(IReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> proposals, ulong epoch)
        {
            Proposals = new ReadOnlyDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>(proposals.ToDictionary(x => x.Key, x => x.Value));
            Epoch = epoch;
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
            Inputs = new ReadOnlyCollection<KeepRaw<TransactionInput>>(inputs.ToArray());
            Outputs = new ReadOnlyCollection<KeepRaw<TransactionOutput>>(outputs.ToArray());
            Fee = fee;
            Ttl = ttl;
            Update = update;
        }

        public static KeepRaw<TransactionBody> FromBytes(byte[] bytes, ICborCodec<TransactionBody>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionBodyCodec.Instance);

        public byte[] ToBytes(ICborCodec<TransactionBody>? codec = null) =>
            new KeepRaw<TransactionBody>(this, codec ?? TransactionBodyCodec.Instance).ToBytes();

        public TransactionBodyBuilder ToBuilder() => new TransactionBodyBuilder(this);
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
