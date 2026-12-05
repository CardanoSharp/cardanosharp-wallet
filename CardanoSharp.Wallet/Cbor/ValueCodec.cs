using System.Collections.Generic;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class ValueCodec : ICborCodec<Value>
    {
        public static ValueCodec Instance { get; } = new ValueCodec();

        public Value Read(CborReader reader)
        {
            if (reader.PeekState() == CborReaderState.UnsignedInteger) return new Value(reader.ReadUInt64());
            reader.ReadStartArray();
            var coin = reader.ReadUInt64();
            reader.ReadStartMap();
            var policies = new Dictionary<Bytes, Assets>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var policy = new Bytes(reader.ReadByteString());
                reader.ReadStartMap();
                var assets = new Dictionary<Bytes, ulong>();
                while (reader.PeekState() != CborReaderState.EndMap)
                    assets.Add(new Bytes(reader.ReadByteString()), reader.ReadUInt64());
                reader.ReadEndMap();
                policies.Add(policy, new Assets(assets));
            }
            reader.ReadEndMap();
            reader.ReadEndArray();
            return new Value(coin, new MultiAsset(policies));
        }

        public void Write(CborWriter writer, Value value)
        {
            var multiAsset = value.NonEmptyMultiAsset;
            if (multiAsset == null) { writer.WriteUInt64(value.Coin); return; }
            writer.WriteStartArray(2);
            writer.WriteUInt64(value.Coin);
            writer.WriteStartMap(multiAsset.Entries.Count);
            foreach (var policy in multiAsset.Entries)
            {
                writer.WriteByteString(policy.Key.ToArray());
                writer.WriteStartMap(policy.Value.Entries.Count);
                foreach (var asset in policy.Value.Entries)
                {
                    writer.WriteByteString(asset.Key.ToArray());
                    writer.WriteUInt64(asset.Value);
                }
                writer.WriteEndMap();
            }
            writer.WriteEndMap();
            writer.WriteEndArray();
        }
    }
}
