using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    internal static class GovernanceCbor
    {
        internal static bool More(CborReader reader) => reader.PeekState() != CborReaderState.EndArray;

        internal static bool ReadNull(CborReader reader)
        {
            if (reader.PeekState() != CborReaderState.Null) return false;
            reader.ReadNull();
            return true;
        }

        internal static Bytes? ReadNullableHash(CborReader reader, int length) =>
            ReadNull(reader) ? (Bytes?)null : TransactionBodyCodec.ReadBytes(reader, length);

        internal static void WriteNullableHash(CborWriter writer, Bytes? hash)
        {
            if (hash.HasValue) writer.WriteByteString(hash.Value.ToArray());
            else writer.WriteNull();
        }

        internal static GovernanceActionId? ReadNullableActionId(CborReader reader)
        {
            if (ReadNull(reader)) return null;
            reader.ReadStartArray();
            var id = TransactionBodyCodec.ReadBytes(reader, 32);
            var index = reader.ReadUInt64();
            if (index > ushort.MaxValue) throw new FormatException("A governance action index fits in 16 bits.");
            reader.ReadEndArray();
            return new GovernanceActionId(id, (uint)index);
        }

        internal static void WriteNullableActionId(CborWriter writer, GovernanceActionId? id)
        {
            if (id == null)
            {
                writer.WriteNull();
                return;
            }
            writer.WriteStartArray(2);
            writer.WriteByteString(id.TransactionId.ToArray());
            writer.WriteUInt64(id.Index);
            writer.WriteEndArray();
        }

        internal static (ulong Numerator, ulong Denominator) ReadRational(CborReader reader)
        {
            if (reader.PeekState() == CborReaderState.Tag && reader.ReadTag() != (CborTag)30)
                throw new FormatException("Expected rational tag 30.");
            reader.ReadStartArray();
            var numerator = reader.ReadUInt64();
            var denominator = reader.ReadUInt64();
            reader.ReadEndArray();
            return (numerator, denominator);
        }

        internal static UnitInterval ReadUnitInterval(CborReader reader)
        {
            var (n, d) = ReadRational(reader);
            return new UnitInterval(n, d);
        }

        internal static NonnegativeInterval ReadNonnegativeInterval(CborReader reader)
        {
            var (n, d) = ReadRational(reader);
            return new NonnegativeInterval(n, d);
        }

        internal static void WriteRational(CborWriter writer, ulong numerator, ulong denominator)
        {
            writer.WriteTag((CborTag)30);
            writer.WriteStartArray(2);
            writer.WriteUInt64(numerator);
            writer.WriteUInt64(denominator);
            writer.WriteEndArray();
        }

        internal static void Write(CborWriter writer, UnitInterval value) => WriteRational(writer, value.Numerator, value.Denominator);
        internal static void Write(CborWriter writer, NonnegativeInterval value) => WriteRational(writer, value.Numerator, value.Denominator);

        internal static Credential ReadCredential(CborReader reader)
        {
            reader.ReadStartArray();
            var kind = reader.ReadUInt64();
            if (kind > 1) throw new FormatException("A credential is [0, key hash] or [1, script hash].");
            var hash = TransactionBodyCodec.ReadBytes(reader, 28);
            reader.ReadEndArray();
            return kind == 1 ? new Credential.ScriptHash(hash) : new Credential.KeyHash(hash);
        }

        internal static void WriteCredential(CborWriter writer, Credential credential)
        {
            writer.WriteStartArray(2);
            writer.WriteUInt64(credential.Kind);
            writer.WriteByteString(credential.Hash.ToArray());
            writer.WriteEndArray();
        }

        internal static Anchor ReadAnchor(CborReader reader)
        {
            reader.ReadStartArray();
            var url = new CborReader(reader.ReadEncodedValue(), CborConformanceMode.Strict).ReadTextString();
            var hash = TransactionBodyCodec.ReadBytes(reader, 32);
            reader.ReadEndArray();
            return new Anchor(url, hash);
        }

        internal static void WriteAnchor(CborWriter writer, Anchor anchor)
        {
            writer.WriteStartArray(2);
            writer.WriteTextString(anchor.Url);
            writer.WriteByteString(anchor.DataHash.ToArray());
            writer.WriteEndArray();
        }

        internal static List<KeyValuePair<TKey, TValue>> ReadUniqueMap<TKey, TValue>(CborReader reader, Func<CborReader, TKey> key, Func<CborReader, TValue> value, string name)
        {
            reader.ReadStartMap();
            var seen = new HashSet<TKey>();
            var result = new List<KeyValuePair<TKey, TValue>>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var k = key(reader);
                if (!seen.Add(k)) throw new FormatException("Duplicate key in " + name + ".");
                result.Add(new KeyValuePair<TKey, TValue>(k, value(reader)));
            }
            reader.ReadEndMap();
            return result;
        }
    }

    internal sealed class GovernanceActionCodec : ICborCodec<GovernanceAction>
    {
        internal static GovernanceActionCodec Instance { get; } = new GovernanceActionCodec();

        public GovernanceAction Read(CborReader reader)
        {
            reader.ReadStartArray();
            var index = reader.ReadUInt64();
            GovernanceAction action;
            switch (index)
            {
                case 0:
                {
                    var previous = GovernanceCbor.ReadNullableActionId(reader);
                    var update = ProtocolParamUpdateCodec.Instance.Read(reader);
                    var policy = GovernanceCbor.More(reader) ? GovernanceCbor.ReadNullableHash(reader, 28) : null;
                    action = new ParameterChangeAction(update, previous, policy);
                    break;
                }
                case 1:
                {
                    var previous = GovernanceCbor.ReadNullableActionId(reader);
                    reader.ReadStartArray();
                    var version = new ProtocolVersion(checked((uint)reader.ReadUInt64()), checked((uint)reader.ReadUInt64()));
                    reader.ReadEndArray();
                    action = new HardForkInitiationAction(version, previous);
                    break;
                }
                case 2:
                {
                    var withdrawals = GovernanceCbor.ReadUniqueMap(reader, r => new Bytes(r.ReadByteString()), r => r.ReadUInt64(), "treasury withdrawals");
                    var policy = GovernanceCbor.More(reader) ? GovernanceCbor.ReadNullableHash(reader, 28) : null;
                    action = new TreasuryWithdrawalsAction(withdrawals, policy);
                    break;
                }
                case 3:
                    action = new NoConfidenceAction(GovernanceCbor.ReadNullableActionId(reader));
                    break;
                case 4:
                {
                    var previous = GovernanceCbor.ReadNullableActionId(reader);
                    var remove = TransactionBodyCodec.ReadSet(reader, GovernanceCbor.ReadCredential, x => x);
                    var members = GovernanceCbor.ReadUniqueMap(reader, GovernanceCbor.ReadCredential, r => r.ReadUInt64(), "committee members");
                    var quorum = GovernanceCbor.ReadUnitInterval(reader);
                    action = new UpdateCommitteeAction(remove, members, quorum, previous);
                    break;
                }
                case 5:
                {
                    var previous = GovernanceCbor.ReadNullableActionId(reader);
                    reader.ReadStartArray();
                    var anchor = GovernanceCbor.ReadAnchor(reader);
                    var hash = GovernanceCbor.ReadNullableHash(reader, 28);
                    reader.ReadEndArray();
                    action = new NewConstitutionAction(new Constitution(anchor, hash), previous);
                    break;
                }
                case 6:
                    action = new InfoAction();
                    break;
                default:
                    throw new FormatException("Unknown governance action: " + index);
            }
            reader.ReadEndArray();
            return action;
        }

        public void Write(CborWriter writer, GovernanceAction value)
        {
            switch (value)
            {
                case ParameterChangeAction a:
                    writer.WriteStartArray(4);
                    writer.WriteUInt64(0);
                    GovernanceCbor.WriteNullableActionId(writer, a.PreviousActionId);
                    ProtocolParamUpdateCodec.Instance.Write(writer, a.Update);
                    GovernanceCbor.WriteNullableHash(writer, a.PolicyHash);
                    break;
                case HardForkInitiationAction a:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(1);
                    GovernanceCbor.WriteNullableActionId(writer, a.PreviousActionId);
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(a.ProtocolVersion.Major);
                    writer.WriteUInt64(a.ProtocolVersion.Minor);
                    writer.WriteEndArray();
                    break;
                case TreasuryWithdrawalsAction a:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(2);
                    writer.WriteStartMap(a.Withdrawals.Count);
                    foreach (var entry in a.Withdrawals)
                    {
                        writer.WriteByteString(entry.Key.ToArray());
                        writer.WriteUInt64(entry.Value);
                    }
                    writer.WriteEndMap();
                    GovernanceCbor.WriteNullableHash(writer, a.PolicyHash);
                    break;
                case NoConfidenceAction a:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(3);
                    GovernanceCbor.WriteNullableActionId(writer, a.PreviousActionId);
                    break;
                case UpdateCommitteeAction a:
                    writer.WriteStartArray(5);
                    writer.WriteUInt64(4);
                    GovernanceCbor.WriteNullableActionId(writer, a.PreviousActionId);
                    TransactionBodyCodec.WriteSet(writer, a.MembersToRemove, x => GovernanceCbor.WriteCredential(writer, x));
                    writer.WriteStartMap(a.Members.Count);
                    foreach (var member in a.Members)
                    {
                        GovernanceCbor.WriteCredential(writer, member.Key);
                        writer.WriteUInt64(member.Value);
                    }
                    writer.WriteEndMap();
                    GovernanceCbor.Write(writer, a.Quorum);
                    break;
                case NewConstitutionAction a:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(5);
                    GovernanceCbor.WriteNullableActionId(writer, a.PreviousActionId);
                    writer.WriteStartArray(2);
                    GovernanceCbor.WriteAnchor(writer, a.Constitution.Anchor);
                    GovernanceCbor.WriteNullableHash(writer, a.Constitution.ScriptHash);
                    writer.WriteEndArray();
                    break;
                case InfoAction:
                    writer.WriteStartArray(1);
                    writer.WriteUInt64(6);
                    break;
                default:
                    throw new ArgumentException("Unknown governance action " + value.GetType().Name + ".", nameof(value));
            }
            writer.WriteEndArray();
        }
    }

    internal sealed class ProposalProcedureCodec : ICborCodec<ProposalProcedure>
    {
        internal static ProposalProcedureCodec Instance { get; } = new ProposalProcedureCodec();

        public ProposalProcedure Read(CborReader reader)
        {
            reader.ReadStartArray();
            var deposit = reader.ReadUInt64();
            var account = new Bytes(reader.ReadByteString());
            if (!TransactionBody.IsRewardAccount(account)) throw new FormatException("A proposal's return account is not a reward account.");
            var action = GovernanceActionCodec.Instance.Read(reader);
            var anchor = GovernanceCbor.ReadAnchor(reader);
            reader.ReadEndArray();
            return new ProposalProcedure(deposit, account, action, anchor);
        }

        public void Write(CborWriter writer, ProposalProcedure value)
        {
            writer.WriteStartArray(4);
            writer.WriteUInt64(value.Deposit);
            writer.WriteByteString(value.RewardAccount.ToArray());
            GovernanceActionCodec.Instance.Write(writer, value.Action);
            GovernanceCbor.WriteAnchor(writer, value.Anchor);
            writer.WriteEndArray();
        }
    }

    internal sealed class ProtocolParamUpdateCodec : ICborCodec<ProtocolParamUpdate>
    {
        internal static ProtocolParamUpdateCodec Instance { get; } = new ProtocolParamUpdateCodec();

        public ProtocolParamUpdate Read(CborReader reader)
        {
            reader.ReadStartMap();
            var keys = new HashSet<ulong>();
            var u = new ProtocolParamUpdate();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!keys.Add(key)) throw new FormatException("Duplicate protocol parameter update key: " + key);
                u = ReadField(reader, u, key);
            }
            reader.ReadEndMap();
            return u;
        }

        internal static ProtocolParamUpdate ReadField(CborReader reader, ProtocolParamUpdate u, ulong key) =>
            key switch
            {
                0 => u with { MinFeeA = reader.ReadUInt64() },
                1 => u with { MinFeeB = reader.ReadUInt64() },
                2 => u with { MaxBlockBodySize = U32(reader) },
                3 => u with { MaxTxSize = U32(reader) },
                4 => u with { MaxBlockHeaderSize = U16(reader) },
                5 => u with { KeyDeposit = reader.ReadUInt64() },
                6 => u with { PoolDeposit = reader.ReadUInt64() },
                7 => u with { MaxEpoch = U32(reader) },
                8 => u with { NOpt = U16(reader) },
                9 => u with { PoolPledgeInfluence = GovernanceCbor.ReadNonnegativeInterval(reader) },
                10 => u with { ExpansionRate = GovernanceCbor.ReadUnitInterval(reader) },
                11 => u with { TreasuryGrowthRate = GovernanceCbor.ReadUnitInterval(reader) },
                >= 12 and <= 15 => throw new FormatException($"Key {key} is not a Conway protocol parameter update field."),
                16 => u with { MinPoolCost = reader.ReadUInt64() },
                17 => u with { AdaPerUtxoByte = reader.ReadUInt64() },
                18 => u with { CostModels = CostModelsCodec.Instance.Read(reader) },
                19 => u with { ExecutionCosts = ReadPrices(reader) },
                20 => u with { MaxTxExUnits = ReadExUnits(reader) },
                21 => u with { MaxBlockExUnits = ReadExUnits(reader) },
                22 => u with { MaxValueSize = U32(reader) },
                23 => u with { CollateralPercentage = U16(reader) },
                24 => u with { MaxCollateralInputs = U16(reader) },
                25 => u with { PoolVotingThresholds = ReadPoolThresholds(reader) },
                26 => u with { DRepVotingThresholds = ReadDRepThresholds(reader) },
                27 => u with { MinCommitteeSize = U16(reader) },
                28 => u with { CommitteeTermLimit = U32(reader) },
                29 => u with { GovernanceActionValidityPeriod = U32(reader) },
                30 => u with { GovernanceActionDeposit = reader.ReadUInt64() },
                31 => u with { DRepDeposit = reader.ReadUInt64() },
                32 => u with { DRepInactivityPeriod = U32(reader) },
                33 => u with { RefScriptCoinsPerByte = GovernanceCbor.ReadNonnegativeInterval(reader) },
                _ => throw new FormatException("Unknown protocol parameter update key: " + key)
            };

        internal static (bool Present, ulong Key, Action Write)[] Fields(CborWriter writer, ProtocolParamUpdate value) =>
            new (bool Present, ulong Key, Action Write)[]
            {
                (value.MinFeeA.HasValue, 0, () => writer.WriteUInt64(value.MinFeeA!.Value)),
                (value.MinFeeB.HasValue, 1, () => writer.WriteUInt64(value.MinFeeB!.Value)),
                (value.MaxBlockBodySize.HasValue, 2, () => writer.WriteUInt64(value.MaxBlockBodySize!.Value)),
                (value.MaxTxSize.HasValue, 3, () => writer.WriteUInt64(value.MaxTxSize!.Value)),
                (value.MaxBlockHeaderSize.HasValue, 4, () => writer.WriteUInt64(value.MaxBlockHeaderSize!.Value)),
                (value.KeyDeposit.HasValue, 5, () => writer.WriteUInt64(value.KeyDeposit!.Value)),
                (value.PoolDeposit.HasValue, 6, () => writer.WriteUInt64(value.PoolDeposit!.Value)),
                (value.MaxEpoch.HasValue, 7, () => writer.WriteUInt64(value.MaxEpoch!.Value)),
                (value.NOpt.HasValue, 8, () => writer.WriteUInt64(value.NOpt!.Value)),
                (value.PoolPledgeInfluence != null, 9, () => GovernanceCbor.Write(writer, value.PoolPledgeInfluence!)),
                (value.ExpansionRate != null, 10, () => GovernanceCbor.Write(writer, value.ExpansionRate!)),
                (value.TreasuryGrowthRate != null, 11, () => GovernanceCbor.Write(writer, value.TreasuryGrowthRate!)),
                (value.MinPoolCost.HasValue, 16, () => writer.WriteUInt64(value.MinPoolCost!.Value)),
                (value.AdaPerUtxoByte.HasValue, 17, () => writer.WriteUInt64(value.AdaPerUtxoByte!.Value)),
                (value.CostModels != null, 18, () => CostModelsCodec.Instance.Write(writer, value.CostModels!)),
                (value.ExecutionCosts != null, 19, () => WritePrices(writer, value.ExecutionCosts!)),
                (value.MaxTxExUnits != null, 20, () => WriteExUnits(writer, value.MaxTxExUnits!)),
                (value.MaxBlockExUnits != null, 21, () => WriteExUnits(writer, value.MaxBlockExUnits!)),
                (value.MaxValueSize.HasValue, 22, () => writer.WriteUInt64(value.MaxValueSize!.Value)),
                (value.CollateralPercentage.HasValue, 23, () => writer.WriteUInt64(value.CollateralPercentage!.Value)),
                (value.MaxCollateralInputs.HasValue, 24, () => writer.WriteUInt64(value.MaxCollateralInputs!.Value)),
                (value.PoolVotingThresholds != null, 25, () => WriteThresholds(writer, value.PoolVotingThresholds!.ToArray())),
                (value.DRepVotingThresholds != null, 26, () => WriteThresholds(writer, value.DRepVotingThresholds!.ToArray())),
                (value.MinCommitteeSize.HasValue, 27, () => writer.WriteUInt64(value.MinCommitteeSize!.Value)),
                (value.CommitteeTermLimit.HasValue, 28, () => writer.WriteUInt64(value.CommitteeTermLimit!.Value)),
                (value.GovernanceActionValidityPeriod.HasValue, 29, () => writer.WriteUInt64(value.GovernanceActionValidityPeriod!.Value)),
                (value.GovernanceActionDeposit.HasValue, 30, () => writer.WriteUInt64(value.GovernanceActionDeposit!.Value)),
                (value.DRepDeposit.HasValue, 31, () => writer.WriteUInt64(value.DRepDeposit!.Value)),
                (value.DRepInactivityPeriod.HasValue, 32, () => writer.WriteUInt64(value.DRepInactivityPeriod!.Value)),
                (value.RefScriptCoinsPerByte != null, 33, () => GovernanceCbor.Write(writer, value.RefScriptCoinsPerByte!))
            };

        public void Write(CborWriter writer, ProtocolParamUpdate value)
        {
            var fields = Fields(writer, value);
            writer.WriteStartMap(fields.Count(x => x.Present));
            foreach (var field in fields.Where(x => x.Present))
            {
                writer.WriteUInt64(field.Key);
                field.Write();
            }
            writer.WriteEndMap();
        }

        private static uint U32(CborReader reader) => checked((uint)reader.ReadUInt64());
        private static ushort U16(CborReader reader) => checked((ushort)reader.ReadUInt64());

        private static ExUnitPrices ReadPrices(CborReader reader)
        {
            reader.ReadStartArray();
            var memory = GovernanceCbor.ReadNonnegativeInterval(reader);
            var steps = GovernanceCbor.ReadNonnegativeInterval(reader);
            reader.ReadEndArray();
            return new ExUnitPrices(memory, steps);
        }

        private static void WritePrices(CborWriter writer, ExUnitPrices prices)
        {
            writer.WriteStartArray(2);
            GovernanceCbor.Write(writer, prices.MemoryPrice);
            GovernanceCbor.Write(writer, prices.StepPrice);
            writer.WriteEndArray();
        }

        private static ExUnits ReadExUnits(CborReader reader)
        {
            reader.ReadStartArray();
            var memory = reader.ReadUInt64();
            var steps = reader.ReadUInt64();
            reader.ReadEndArray();
            return new ExUnits(memory, steps);
        }

        private static void WriteExUnits(CborWriter writer, ExUnits units)
        {
            writer.WriteStartArray(2);
            writer.WriteUInt64(units.Memory);
            writer.WriteUInt64(units.Steps);
            writer.WriteEndArray();
        }

        private static UnitInterval[] ReadThresholds(CborReader reader, int count, string name)
        {
            var length = reader.ReadStartArray();
            if (length.HasValue && length.Value != count) throw new FormatException($"{name} has {count} thresholds, not {length.Value}.");
            var result = new UnitInterval[count];
            for (var i = 0; i < count; i++)
            {
                if (!GovernanceCbor.More(reader)) throw new FormatException($"{name} has {count} thresholds.");
                result[i] = GovernanceCbor.ReadUnitInterval(reader);
            }
            if (GovernanceCbor.More(reader)) throw new FormatException($"{name} has {count} thresholds.");
            reader.ReadEndArray();
            return result;
        }

        private static PoolVotingThresholds ReadPoolThresholds(CborReader reader)
        {
            var t = ReadThresholds(reader, 5, "Pool voting thresholds");
            return new PoolVotingThresholds(t[0], t[1], t[2], t[3], t[4]);
        }

        private static DRepVotingThresholds ReadDRepThresholds(CborReader reader)
        {
            var t = ReadThresholds(reader, 10, "DRep voting thresholds");
            return new DRepVotingThresholds(t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[9]);
        }

        private static void WriteThresholds(CborWriter writer, UnitInterval[] thresholds)
        {
            writer.WriteStartArray(thresholds.Length);
            foreach (var threshold in thresholds) GovernanceCbor.Write(writer, threshold);
            writer.WriteEndArray();
        }
    }

    internal sealed class CostModelsCodec : ICborCodec<CostModels>
    {
        internal static CostModelsCodec Instance { get; } = new CostModelsCodec();

        public CostModels Read(CborReader reader)
        {
            var entries = GovernanceCbor.ReadUniqueMap(reader, r => checked((byte)r.ReadUInt64()), r =>
            {
                r.ReadStartArray();
                var values = new List<long>();
                while (GovernanceCbor.More(r)) values.Add(r.ReadInt64());
                r.ReadEndArray();
                return (IEnumerable<long>)values;
            }, "cost models");
            return new CostModels(entries);
        }

        public void Write(CborWriter writer, CostModels value)
        {
            writer.WriteStartMap(value.Count);
            foreach (var model in value)
            {
                writer.WriteUInt64(model.Key);
                writer.WriteStartArray(model.Value.Count);
                foreach (var parameter in model.Value) writer.WriteInt64(parameter);
                writer.WriteEndArray();
            }
            writer.WriteEndMap();
        }
    }
}
