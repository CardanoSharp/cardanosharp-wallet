using System;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public sealed record ProtocolParamUpdate : IComparable<ProtocolParamUpdate>
    {
        public ulong? MinFeeA { get; init; }
        public ulong? MinFeeB { get; init; }
        public uint? MaxBlockBodySize { get; init; }
        public uint? MaxTxSize { get; init; }
        public ushort? MaxBlockHeaderSize { get; init; }
        public ulong? KeyDeposit { get; init; }
        public ulong? PoolDeposit { get; init; }
        public uint? MaxEpoch { get; init; }
        public ushort? NOpt { get; init; }
        public NonnegativeInterval? PoolPledgeInfluence { get; init; }
        public UnitInterval? ExpansionRate { get; init; }
        public UnitInterval? TreasuryGrowthRate { get; init; }
        public ulong? MinPoolCost { get; init; }
        public ulong? AdaPerUtxoByte { get; init; }
        public CostModels? CostModels { get; init; }
        public ExUnitPrices? ExecutionCosts { get; init; }
        public ExUnits? MaxTxExUnits { get; init; }
        public ExUnits? MaxBlockExUnits { get; init; }
        public uint? MaxValueSize { get; init; }
        public ushort? CollateralPercentage { get; init; }
        public ushort? MaxCollateralInputs { get; init; }
        public PoolVotingThresholds? PoolVotingThresholds { get; init; }
        public DRepVotingThresholds? DRepVotingThresholds { get; init; }
        public ushort? MinCommitteeSize { get; init; }
        public uint? CommitteeTermLimit { get; init; }
        public uint? GovernanceActionValidityPeriod { get; init; }
        public ulong? GovernanceActionDeposit { get; init; }
        public ulong? DRepDeposit { get; init; }
        public uint? DRepInactivityPeriod { get; init; }
        public NonnegativeInterval? RefScriptCoinsPerByte { get; init; }

        public static KeepRaw<ProtocolParamUpdate> FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, ProtocolParamUpdateCodec.Instance);

        public byte[] ToBytes() => new KeepRaw<ProtocolParamUpdate>(this, ProtocolParamUpdateCodec.Instance).ToBytes();

        public int CompareTo(ProtocolParamUpdate? other)
        {
            if (other is null) return 1;
            int result;
            if ((result = Opt(MinFeeA, other.MinFeeA)) != 0) return result;
            if ((result = Opt(MinFeeB, other.MinFeeB)) != 0) return result;
            if ((result = Opt(MaxBlockBodySize, other.MaxBlockBodySize)) != 0) return result;
            if ((result = Opt(MaxTxSize, other.MaxTxSize)) != 0) return result;
            if ((result = Opt(MaxBlockHeaderSize, other.MaxBlockHeaderSize)) != 0) return result;
            if ((result = Opt(KeyDeposit, other.KeyDeposit)) != 0) return result;
            if ((result = Opt(PoolDeposit, other.PoolDeposit)) != 0) return result;
            if ((result = Opt(MaxEpoch, other.MaxEpoch)) != 0) return result;
            if ((result = Opt(NOpt, other.NOpt)) != 0) return result;
            if ((result = Ref(PoolPledgeInfluence, other.PoolPledgeInfluence)) != 0) return result;
            if ((result = Ref(ExpansionRate, other.ExpansionRate)) != 0) return result;
            if ((result = Ref(TreasuryGrowthRate, other.TreasuryGrowthRate)) != 0) return result;
            if ((result = Opt(MinPoolCost, other.MinPoolCost)) != 0) return result;
            if ((result = Opt(AdaPerUtxoByte, other.AdaPerUtxoByte)) != 0) return result;
            if ((result = Ref(CostModels, other.CostModels)) != 0) return result;
            if ((result = Ref(ExecutionCosts, other.ExecutionCosts)) != 0) return result;
            if ((result = LedgerOrder.CompareOptional(MaxTxExUnits, other.MaxTxExUnits, CompareUnits)) != 0) return result;
            if ((result = LedgerOrder.CompareOptional(MaxBlockExUnits, other.MaxBlockExUnits, CompareUnits)) != 0) return result;
            if ((result = Opt(MaxValueSize, other.MaxValueSize)) != 0) return result;
            if ((result = Opt(CollateralPercentage, other.CollateralPercentage)) != 0) return result;
            if ((result = Opt(MaxCollateralInputs, other.MaxCollateralInputs)) != 0) return result;
            if ((result = Ref(PoolVotingThresholds, other.PoolVotingThresholds)) != 0) return result;
            if ((result = Ref(DRepVotingThresholds, other.DRepVotingThresholds)) != 0) return result;
            if ((result = Opt(MinCommitteeSize, other.MinCommitteeSize)) != 0) return result;
            if ((result = Opt(CommitteeTermLimit, other.CommitteeTermLimit)) != 0) return result;
            if ((result = Opt(GovernanceActionValidityPeriod, other.GovernanceActionValidityPeriod)) != 0) return result;
            if ((result = Opt(GovernanceActionDeposit, other.GovernanceActionDeposit)) != 0) return result;
            if ((result = Opt(DRepDeposit, other.DRepDeposit)) != 0) return result;
            if ((result = Opt(DRepInactivityPeriod, other.DRepInactivityPeriod)) != 0) return result;
            return Ref(RefScriptCoinsPerByte, other.RefScriptCoinsPerByte);
        }

        private static int Opt<T>(T? left, T? right) where T : struct, IComparable<T> =>
            LedgerOrder.CompareOptional(left, right, (a, b) => a.CompareTo(b));

        private static int Ref<T>(T? left, T? right) where T : class, IComparable<T> =>
            LedgerOrder.CompareOptional(left, right, (a, b) => a.CompareTo(b));

        private static int CompareUnits(ExUnits a, ExUnits b) =>
            a.Memory != b.Memory ? a.Memory.CompareTo(b.Memory) : a.Steps.CompareTo(b.Steps);
    }

    public sealed record PoolVotingThresholds : IComparable<PoolVotingThresholds>
    {
        public UnitInterval MotionNoConfidence { get; }
        public UnitInterval CommitteeNormal { get; }
        public UnitInterval CommitteeNoConfidence { get; }
        public UnitInterval HardForkInitiation { get; }
        public UnitInterval SecurityRelevantThreshold { get; }

        public PoolVotingThresholds(UnitInterval motionNoConfidence, UnitInterval committeeNormal, UnitInterval committeeNoConfidence,
            UnitInterval hardForkInitiation, UnitInterval securityRelevantThreshold)
        {
            MotionNoConfidence = motionNoConfidence ?? throw new ArgumentNullException(nameof(motionNoConfidence));
            CommitteeNormal = committeeNormal ?? throw new ArgumentNullException(nameof(committeeNormal));
            CommitteeNoConfidence = committeeNoConfidence ?? throw new ArgumentNullException(nameof(committeeNoConfidence));
            HardForkInitiation = hardForkInitiation ?? throw new ArgumentNullException(nameof(hardForkInitiation));
            SecurityRelevantThreshold = securityRelevantThreshold ?? throw new ArgumentNullException(nameof(securityRelevantThreshold));
        }

        public UnitInterval[] ToArray() => new[] { MotionNoConfidence, CommitteeNormal, CommitteeNoConfidence, HardForkInitiation, SecurityRelevantThreshold };

        public int CompareTo(PoolVotingThresholds? other) =>
            other is null ? 1 : Sequence.Compare(ToArray(), other.ToArray(), (a, b) => a.CompareTo(b));
    }

    public sealed record DRepVotingThresholds : IComparable<DRepVotingThresholds>
    {
        public UnitInterval MotionNoConfidence { get; }
        public UnitInterval CommitteeNormal { get; }
        public UnitInterval CommitteeNoConfidence { get; }
        public UnitInterval UpdateConstitution { get; }
        public UnitInterval HardForkInitiation { get; }
        public UnitInterval PPNetworkGroup { get; }
        public UnitInterval PPEconomicGroup { get; }
        public UnitInterval PPTechnicalGroup { get; }
        public UnitInterval PPGovernanceGroup { get; }
        public UnitInterval TreasuryWithdrawal { get; }

        public DRepVotingThresholds(UnitInterval motionNoConfidence, UnitInterval committeeNormal, UnitInterval committeeNoConfidence,
            UnitInterval updateConstitution, UnitInterval hardForkInitiation, UnitInterval ppNetworkGroup, UnitInterval ppEconomicGroup,
            UnitInterval ppTechnicalGroup, UnitInterval ppGovernanceGroup, UnitInterval treasuryWithdrawal)
        {
            MotionNoConfidence = motionNoConfidence ?? throw new ArgumentNullException(nameof(motionNoConfidence));
            CommitteeNormal = committeeNormal ?? throw new ArgumentNullException(nameof(committeeNormal));
            CommitteeNoConfidence = committeeNoConfidence ?? throw new ArgumentNullException(nameof(committeeNoConfidence));
            UpdateConstitution = updateConstitution ?? throw new ArgumentNullException(nameof(updateConstitution));
            HardForkInitiation = hardForkInitiation ?? throw new ArgumentNullException(nameof(hardForkInitiation));
            PPNetworkGroup = ppNetworkGroup ?? throw new ArgumentNullException(nameof(ppNetworkGroup));
            PPEconomicGroup = ppEconomicGroup ?? throw new ArgumentNullException(nameof(ppEconomicGroup));
            PPTechnicalGroup = ppTechnicalGroup ?? throw new ArgumentNullException(nameof(ppTechnicalGroup));
            PPGovernanceGroup = ppGovernanceGroup ?? throw new ArgumentNullException(nameof(ppGovernanceGroup));
            TreasuryWithdrawal = treasuryWithdrawal ?? throw new ArgumentNullException(nameof(treasuryWithdrawal));
        }

        public UnitInterval[] ToArray() => new[]
        {
            MotionNoConfidence, CommitteeNormal, CommitteeNoConfidence, UpdateConstitution, HardForkInitiation,
            PPNetworkGroup, PPEconomicGroup, PPTechnicalGroup, PPGovernanceGroup, TreasuryWithdrawal
        };

        public int CompareTo(DRepVotingThresholds? other) =>
            other is null ? 1 : Sequence.Compare(ToArray(), other.ToArray(), (a, b) => a.CompareTo(b));
    }
}
