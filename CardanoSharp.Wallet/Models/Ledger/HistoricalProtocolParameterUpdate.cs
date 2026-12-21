using System;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Governance;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum LedgerEra { Shelley, Allegra, Mary, Alonzo, Babbage, Conway }

    public enum UtxoCostUnit { Word, Byte }

    public sealed record Nonce
    {
        public Bytes? Hash { get; }
        public Nonce(Bytes? hash = null)
        {
            if (hash.HasValue && hash.Value.Length != 32) throw new ArgumentException("Nonce hash must be 32 bytes.", nameof(hash));
            Hash = hash;
        }
    }

    public sealed record HistoricalProtocolParameterUpdate
    {
        internal ProtocolParamUpdate Shared { get; init; } = new();

        public ulong? MinFeeA { get => Shared.MinFeeA; init => Shared = Shared with { MinFeeA = value }; }
        public ulong? MinFeeB { get => Shared.MinFeeB; init => Shared = Shared with { MinFeeB = value }; }
        public uint? MaxBlockBodySize { get => Shared.MaxBlockBodySize; init => Shared = Shared with { MaxBlockBodySize = value }; }
        public uint? MaxTxSize { get => Shared.MaxTxSize; init => Shared = Shared with { MaxTxSize = value }; }
        public ushort? MaxBlockHeaderSize { get => Shared.MaxBlockHeaderSize; init => Shared = Shared with { MaxBlockHeaderSize = value }; }
        public ulong? KeyDeposit { get => Shared.KeyDeposit; init => Shared = Shared with { KeyDeposit = value }; }
        public ulong? PoolDeposit { get => Shared.PoolDeposit; init => Shared = Shared with { PoolDeposit = value }; }
        public uint? MaxEpoch { get => Shared.MaxEpoch; init => Shared = Shared with { MaxEpoch = value }; }
        public ushort? NOpt { get => Shared.NOpt; init => Shared = Shared with { NOpt = value }; }
        public NonnegativeInterval? PoolPledgeInfluence { get => Shared.PoolPledgeInfluence; init => Shared = Shared with { PoolPledgeInfluence = value }; }
        public UnitInterval? ExpansionRate { get => Shared.ExpansionRate; init => Shared = Shared with { ExpansionRate = value }; }
        public UnitInterval? TreasuryGrowthRate { get => Shared.TreasuryGrowthRate; init => Shared = Shared with { TreasuryGrowthRate = value }; }
        public UnitInterval? Decentralization { get; init; }
        public Nonce? ExtraEntropy { get; init; }
        public ProtocolVersion? ProtocolVersion { get; init; }
        public ulong? MinUtxoValue { get; init; }
        public ulong? MinPoolCost { get => Shared.MinPoolCost; init => Shared = Shared with { MinPoolCost = value }; }
        public ulong? UtxoCost { get => Shared.AdaPerUtxoByte; init => Shared = Shared with { AdaPerUtxoByte = value }; }
        public CostModels? CostModels { get => Shared.CostModels; init => Shared = Shared with { CostModels = value }; }
        public ExUnitPrices? ExecutionCosts { get => Shared.ExecutionCosts; init => Shared = Shared with { ExecutionCosts = value }; }
        public ExUnits? MaxTxExUnits { get => Shared.MaxTxExUnits; init => Shared = Shared with { MaxTxExUnits = value }; }
        public ExUnits? MaxBlockExUnits { get => Shared.MaxBlockExUnits; init => Shared = Shared with { MaxBlockExUnits = value }; }
        public uint? MaxValueSize { get => Shared.MaxValueSize; init => Shared = Shared with { MaxValueSize = value }; }
        public ushort? CollateralPercentage { get => Shared.CollateralPercentage; init => Shared = Shared with { CollateralPercentage = value }; }
        public ushort? MaxCollateralInputs { get => Shared.MaxCollateralInputs; init => Shared = Shared with { MaxCollateralInputs = value }; }

        public HistoricalProtocolParameterUpdate() { }
        public HistoricalProtocolParameterUpdate(ProtocolVersion protocolVersion) =>
            ProtocolVersion = protocolVersion ?? throw new ArgumentNullException(nameof(protocolVersion));

        public static KeepRaw<HistoricalProtocolParameterUpdate> FromBytes(byte[] bytes, LedgerEra era)
        {
            var raw = CborEncoding.FromBytes(bytes, TransactionBodyCodec.ParameterCodec.Instance);
            raw.Value.CheckEra(era);
            return raw;
        }

        public byte[] ToBytes(LedgerEra era)
        {
            CheckEra(era);
            return this.ToRaw().ToBytes();
        }

        public (ulong Coins, UtxoCostUnit Unit)? GetUtxoCost(LedgerEra era)
        {
            CheckEra(era);
            if (!UtxoCost.HasValue) return null;
            return (UtxoCost.Value, era == LedgerEra.Alonzo ? UtxoCostUnit.Word : UtxoCostUnit.Byte);
        }

        internal bool HasExecutionFields => UtxoCost.HasValue || CostModels != null || ExecutionCosts != null ||
            MaxTxExUnits != null || MaxBlockExUnits != null || MaxValueSize.HasValue ||
            CollateralPercentage.HasValue || MaxCollateralInputs.HasValue;

        internal void CheckEra(LedgerEra era)
        {
            var maxMajor = era switch
            {
                LedgerEra.Shelley => 3,
                LedgerEra.Allegra => 4,
                LedgerEra.Mary => 5,
                LedgerEra.Alonzo => 7,
                LedgerEra.Babbage => 9,
                LedgerEra.Conway => throw new FormatException("Conway excludes historical updates."),
                _ => throw new ArgumentOutOfRangeException(nameof(era))
            };
            if (ProtocolVersion?.Major > maxMajor) throw new FormatException($"Protocol version exceeds the {era} range.");
            if (era < LedgerEra.Alonzo && HasExecutionFields) throw new FormatException("Keys 17-24 require Alonzo or Babbage.");
            if (era >= LedgerEra.Alonzo && MinUtxoValue.HasValue) throw new FormatException("Key 15 requires Shelley through Mary.");
            if (era == LedgerEra.Babbage && (Decentralization != null || ExtraEntropy != null))
                throw new FormatException("Babbage excludes keys 12 and 13.");
        }
    }
}
