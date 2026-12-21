using System;
using System.Numerics;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;
using static CardanoSharp.Wallet.Cbor.GovernanceCbor;
using static CardanoSharp.Wallet.Cbor.TransactionBodyCodec;

namespace CardanoSharp.Wallet.Cbor
{
    internal sealed class CertificateCodec : ICborCodec<Certificate>
    {
        internal static CertificateCodec Instance { get; } = new();

        public Certificate Read(CborReader reader)
        {
            reader.ReadStartArray();
            Certificate certificate = reader.ReadUInt64() switch
            {
                0 => new Certificate.StakeRegistration(ReadCredential(reader)),
                1 => new Certificate.StakeDeregistration(ReadCredential(reader)),
                2 => new Certificate.StakeDelegation(ReadCredential(reader), ReadBytes(reader, 28)),
                3 => new Certificate.PoolRegistration(PoolCbor.Read(reader)),
                4 => new Certificate.PoolRetirement(ReadBytes(reader, 28), checked((uint)reader.ReadUInt64())),
                5 => new Certificate.GenesisKeyDelegation(ReadBytes(reader, 28), ReadBytes(reader, 28), ReadBytes(reader, 32)),
                6 => ReadRewards(reader),
                7 => new Certificate.Registration(ReadCredential(reader), reader.ReadUInt64()),
                8 => new Certificate.Deregistration(ReadCredential(reader), reader.ReadUInt64()),
                9 => new Certificate.VoteDelegation(ReadCredential(reader), ReadDRep(reader)),
                10 => new Certificate.StakeVoteDelegation(ReadCredential(reader), ReadBytes(reader, 28), ReadDRep(reader)),
                11 => new Certificate.StakeRegistrationDelegation(ReadCredential(reader), ReadBytes(reader, 28), reader.ReadUInt64()),
                12 => new Certificate.VoteRegistrationDelegation(ReadCredential(reader), ReadDRep(reader), reader.ReadUInt64()),
                13 => new Certificate.StakeVoteRegistrationDelegation(ReadCredential(reader), ReadBytes(reader, 28), ReadDRep(reader), reader.ReadUInt64()),
                14 => new Certificate.CommitteeHotAuth(ReadCredential(reader), ReadCredential(reader)),
                15 => new Certificate.CommitteeColdResign(ReadCredential(reader), ReadNull(reader) ? null : ReadAnchor(reader)),
                16 => new Certificate.DRepRegistration(ReadCredential(reader), reader.ReadUInt64(), ReadNull(reader) ? null : ReadAnchor(reader)),
                17 => new Certificate.DRepDeregistration(ReadCredential(reader), reader.ReadUInt64()),
                18 => new Certificate.DRepUpdate(ReadCredential(reader), ReadNull(reader) ? null : ReadAnchor(reader)),
                _ => throw new FormatException("Unsupported certificate tag.")
            };
            reader.ReadEndArray();
            return certificate;
        }

        private static Certificate ReadRewards(CborReader reader)
        {
            reader.ReadStartArray();
            var pot = reader.ReadUInt64() switch
            {
                0 => RewardPot.Reserves,
                1 => RewardPot.Treasury,
                _ => throw new FormatException("Unknown reward pot.")
            };
            var rewards = reader.PeekState() == CborReaderState.StartMap
                ? new Certificate.MoveInstantaneousRewards(pot, ReadUniqueMap(reader, ReadCredential, ReadDelta, "instantaneous rewards"))
                : new Certificate.MoveInstantaneousRewards(pot, reader.ReadUInt64());
            reader.ReadEndArray();
            return rewards;
        }

        private static BigInteger ReadDelta(CborReader reader) =>
            reader.PeekState() == CborReaderState.NegativeInteger
                ? -BigInteger.One - reader.ReadCborNegativeIntegerRepresentation()
                : reader.ReadUInt64();

        private static void WriteRewards(CborWriter writer, Certificate.MoveInstantaneousRewards rewards)
        {
            writer.WriteStartArray(2);
            writer.WriteUInt64((ulong)rewards.Pot);
            if (rewards.Rewards != null)
            {
                writer.WriteStartMap(rewards.Rewards.Count);
                foreach (var entry in rewards.Rewards)
                {
                    WriteCredential(writer, entry.Key);
                    if (entry.Value.Sign < 0) writer.WriteCborNegativeIntegerRepresentation((ulong)(-BigInteger.One - entry.Value));
                    else writer.WriteUInt64((ulong)entry.Value);
                }
                writer.WriteEndMap();
            }
            else writer.WriteUInt64(rewards.Transfer!.Value);
            writer.WriteEndArray();
        }

        public void Write(CborWriter writer, Certificate value)
        {
            switch (value)
            {
                case Certificate.StakeRegistration x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    break;
                case Certificate.StakeDeregistration x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    break;
                case Certificate.StakeDelegation x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteByteString(x.Pool.ToArray());
                    break;
                case Certificate.PoolRegistration x:
                    writer.WriteStartArray(10);
                    writer.WriteUInt64(x.Tag);
                    PoolCbor.Write(writer, x.Parameters);
                    break;
                case Certificate.PoolRetirement x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    writer.WriteByteString(x.Pool.ToArray());
                    writer.WriteUInt64(x.Epoch);
                    break;
                case Certificate.GenesisKeyDelegation x:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(x.Tag);
                    writer.WriteByteString(x.Genesis.ToArray());
                    writer.WriteByteString(x.Delegate.ToArray());
                    writer.WriteByteString(x.Vrf.ToArray());
                    break;
                case Certificate.MoveInstantaneousRewards x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(x.Tag);
                    WriteRewards(writer, x);
                    break;
                case Certificate.Registration x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteUInt64(x.Deposit);
                    break;
                case Certificate.Deregistration x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteUInt64(x.Refund);
                    break;
                case Certificate.VoteDelegation x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    WriteDRep(writer, x.DRep);
                    break;
                case Certificate.StakeVoteDelegation x:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteByteString(x.Pool.ToArray());
                    WriteDRep(writer, x.DRep);
                    break;
                case Certificate.StakeRegistrationDelegation x:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteByteString(x.Pool.ToArray());
                    writer.WriteUInt64(x.Deposit);
                    break;
                case Certificate.VoteRegistrationDelegation x:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    WriteDRep(writer, x.DRep);
                    writer.WriteUInt64(x.Deposit);
                    break;
                case Certificate.StakeVoteRegistrationDelegation x:
                    writer.WriteStartArray(5);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteByteString(x.Pool.ToArray());
                    WriteDRep(writer, x.DRep);
                    writer.WriteUInt64(x.Deposit);
                    break;
                case Certificate.CommitteeHotAuth x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Cold);
                    WriteCredential(writer, x.Hot);
                    break;
                case Certificate.CommitteeColdResign x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Cold);
                    if (x.Anchor == null) writer.WriteNull(); else WriteAnchor(writer, x.Anchor);
                    break;
                case Certificate.DRepRegistration x:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteUInt64(x.Deposit);
                    if (x.Anchor == null) writer.WriteNull(); else WriteAnchor(writer, x.Anchor);
                    break;
                case Certificate.DRepDeregistration x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    writer.WriteUInt64(x.Refund);
                    break;
                case Certificate.DRepUpdate x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(x.Tag);
                    WriteCredential(writer, x.Credential);
                    if (x.Anchor == null) writer.WriteNull(); else WriteAnchor(writer, x.Anchor);
                    break;
                default: throw new ArgumentException("Unknown certificate.", nameof(value));
            }
            writer.WriteEndArray();
        }

        private static DRep ReadDRep(CborReader reader)
        {
            reader.ReadStartArray();
            DRep target = reader.ReadUInt64() switch
            {
                0 => new DRep.KeyHash(ReadBytes(reader, 28)),
                1 => new DRep.ScriptHash(ReadBytes(reader, 28)),
                2 => new DRep.AlwaysAbstain(),
                3 => new DRep.AlwaysNoConfidence(),
                _ => throw new FormatException("Unknown DRep target.")
            };
            reader.ReadEndArray();
            return target;
        }

        private static void WriteDRep(CborWriter writer, DRep target)
        {
            writer.WriteStartArray(target.Kind < 2 ? 2 : 1);
            writer.WriteUInt64(target.Kind);
            if (target is DRep.KeyHash key) writer.WriteByteString(key.Hash.ToArray());
            if (target is DRep.ScriptHash script) writer.WriteByteString(script.Hash.ToArray());
            writer.WriteEndArray();
        }
    }
}
