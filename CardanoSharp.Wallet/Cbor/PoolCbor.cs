using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;
using static CardanoSharp.Wallet.Cbor.GovernanceCbor;
using static CardanoSharp.Wallet.Cbor.TransactionBodyCodec;

namespace CardanoSharp.Wallet.Cbor
{
    internal static class PoolCbor
    {
        internal static PoolParameters Read(CborReader reader)
        {
            var op = ReadBytes(reader, 28);
            var vrf = ReadBytes(reader, 32);
            var pledge = reader.ReadUInt64();
            var cost = reader.ReadUInt64();
            var margin = ReadUnitInterval(reader);
            var reward = ReadBytes(reader, 29);
            var owners = ReadSet(reader, r => ReadBytes(r, 28), x => x);
            var relays = new List<Relay>();
            reader.ReadStartArray();
            while (More(reader))
            {
                reader.ReadStartArray();
                relays.Add(reader.ReadUInt64() switch
                {
                    0 => new Relay.SingleHostAddr(ReadPort(reader),
                        ReadNull(reader) ? null : new Ipv4(ReadIp(reader, 4)),
                        ReadNull(reader) ? null : new Ipv6(ReadIp(reader, 16))),
                    1 => new Relay.SingleHostName(ReadPort(reader), ReadText(reader)),
                    2 => new Relay.MultiHostName(ReadText(reader)),
                    _ => throw new FormatException("Unknown relay tag.")
                });
                reader.ReadEndArray();
            }
            reader.ReadEndArray();
            PoolMetadata? metadata = null;
            if (!ReadNull(reader))
            {
                reader.ReadStartArray();
                metadata = new PoolMetadata(ReadText(reader), ReadBytes(reader, 32));
                reader.ReadEndArray();
            }
            return new PoolParameters(op, vrf, pledge, cost, margin, reward, owners, relays, metadata);
        }

        private static string ReadText(CborReader reader) =>
            new CborReader(reader.ReadEncodedValue(), CborConformanceMode.Strict).ReadTextString();

        private static ushort? ReadPort(CborReader reader) => ReadNull(reader) ? null : checked((ushort)reader.ReadUInt64());

        private static Bytes ReadIp(CborReader reader, int length)
        {
            var bytes = reader.ReadByteString();
            if (bytes.Length < length) throw new FormatException("Truncated relay address.");
            // Older transactions can include trailing padding. KeepRaw retains the whole certificate.
            Array.Resize(ref bytes, length);
            return new Bytes(bytes);
        }

        internal static void Write(CborWriter writer, PoolParameters pool)
        {
            writer.WriteByteString(pool.Operator.ToArray());
            writer.WriteByteString(pool.VrfKeyHash.ToArray());
            writer.WriteUInt64(pool.Pledge);
            writer.WriteUInt64(pool.Cost);
            GovernanceCbor.Write(writer, pool.Margin);
            writer.WriteByteString(pool.RewardAccount.ToArray());
            WriteSet(writer, pool.Owners, owner => writer.WriteByteString(owner.ToArray()));
            writer.WriteStartArray(pool.Relays.Count);
            foreach (var relay in pool.Relays)
            {
                writer.WriteStartArray(4 - (int)relay.Tag);
                writer.WriteUInt64(relay.Tag);
                switch (relay)
                {
                    case Relay.SingleHostAddr address:
                        WritePort(writer, address.Port);
                        WriteNullableHash(writer, address.Ipv4?.Value);
                        WriteNullableHash(writer, address.Ipv6?.Value);
                        break;
                    case Relay.SingleHostName host:
                        WritePort(writer, host.Port);
                        writer.WriteTextString(host.DnsName);
                        break;
                    case Relay.MultiHostName multi:
                        writer.WriteTextString(multi.DnsName);
                        break;
                }
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
            if (pool.Metadata == null) writer.WriteNull();
            else
            {
                writer.WriteStartArray(2);
                writer.WriteTextString(pool.Metadata.Url);
                writer.WriteByteString(pool.Metadata.Hash.ToArray());
                writer.WriteEndArray();
            }
        }

        private static void WritePort(CborWriter writer, ushort? port)
        {
            if (port.HasValue) writer.WriteUInt64(port.Value);
            else writer.WriteNull();
        }
    }
}
