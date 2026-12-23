using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record TransactionInput
    {
        public static KeepRaw<TransactionInput> FromBytes(byte[] bytes) =>
            KeepRaw<TransactionInput>.FromBytes(bytes, TransactionBodyCodec.InputCodec.Instance);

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
        public static KeepRaw<TransactionOutput> FromBytes(byte[] bytes) =>
            KeepRaw<TransactionOutput>.FromBytes(bytes, TransactionBodyCodec.OutputCodec.Instance);

        public Bytes Address { get; }
        public Value Amount { get; }
        public Bytes? DatumHash { get; }
        public PlutusData? InlineDatum { get; }
        public ScriptRef? ScriptRef { get; }
        public ulong Coin => Amount.Coin;
        public TransactionOutput(Bytes address, ulong coin) : this(address, new Value(coin)) { }
        public TransactionOutput(Bytes address, Value amount, Bytes? datumHash = null, PlutusData? inlineDatum = null, ScriptRef? scriptRef = null)
        {
            if (address.Length == 0) throw new ArgumentException("Address must contain bytes.", nameof(address));
            if (datumHash.HasValue && datumHash.Value.Length != 32)
                throw new ArgumentException("Datum hash must contain 32 bytes.", nameof(datumHash));
            if (datumHash.HasValue && inlineDatum != null)
                throw new ArgumentException("An output holds either a datum hash or an inline datum.", nameof(inlineDatum));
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
        private IReadOnlyDictionary<Bytes, ulong>? withdrawals;
        private Mint? mint;
        private IReadOnlyList<KeepRaw<TransactionInput>>? collateral;
        private IReadOnlyList<Bytes>? requiredSigners;
        private byte? networkId;
        private IReadOnlyList<KeepRaw<TransactionInput>>? referenceInputs;
        private ulong? donation;
        private IReadOnlyList<KeepRaw<Certificate>>? certificates;
        private IReadOnlyList<KeepRaw<ProposalProcedure>>? proposalProcedures;

        public IReadOnlyList<KeepRaw<TransactionInput>> Inputs { get; }
        public IReadOnlyList<KeepRaw<TransactionOutput>> Outputs { get; }
        public ulong Fee { get; init; }
        public ulong? Ttl { get; init; }
        public KeepRaw<HistoricalUpdate>? Update { get; init; }
        public IReadOnlyDictionary<Bytes, ulong>? Withdrawals { get => withdrawals; init => withdrawals = WithdrawalMap(value); }
        private Bytes? auxiliaryDataHash;
        public Bytes? AuxiliaryDataHash
        {
            get => auxiliaryDataHash;
            init => auxiliaryDataHash = value.HasValue && value.Value.Length != 32
                ? throw new ArgumentException("Auxiliary data hash must contain 32 bytes.", nameof(AuxiliaryDataHash)) : value;
        }
        private Bytes? scriptDataHash;
        public Bytes? ScriptDataHash
        {
            get => scriptDataHash;
            init => scriptDataHash = value.HasValue && value.Value.Length != 32
                ? throw new ArgumentException("Script data hash must contain 32 bytes.", nameof(ScriptDataHash)) : value;
        }
        public ulong? ValidityIntervalStart { get; init; }
        public Mint? Mint { get => mint; init => mint = value; }
        public IReadOnlyList<KeepRaw<TransactionInput>>? Collateral { get => collateral; init => collateral = InputSet(value, nameof(Collateral)); }
        public IReadOnlyList<Bytes>? RequiredSigners { get => requiredSigners; init => requiredSigners = SignerSet(value); }
        public byte? NetworkId
        {
            get => networkId;
            init => networkId = value is null or 0 or 1 ? value : throw new ArgumentException("Network ID must be 0 or 1.", nameof(NetworkId));
        }
        public KeepRaw<TransactionOutput>? CollateralReturn { get; init; }
        public ulong? TotalCollateral { get; init; }
        public IReadOnlyList<KeepRaw<TransactionInput>>? ReferenceInputs { get => referenceInputs; init => referenceInputs = InputSet(value, nameof(ReferenceInputs)); }
        public ulong? CurrentTreasuryValue { get; init; }
        public ulong? Donation
        {
            get => donation;
            init => donation = value == 0 ? throw new ArgumentException("Donation must be positive.", nameof(Donation)) : value;
        }
        public VotingProcedures? VotingProcedures { get; init; }
        internal bool UsesCertificateList { get; init; }

        public IReadOnlyList<KeepRaw<Certificate>>? Certificates
        {
            get => certificates;
            init
            {
                if (value == null)
                {
                    certificates = null;
                    return;
                }
                var items = value.ToArray();
                if (items.Any(x => x == null)) throw new ArgumentException("Certificates must be non-null.", nameof(Certificates));
                UsesCertificateList = UsesCertificateList || Update != null || items.Any(x => x.Value.Tag is 5 or 6);
                certificates = UsesCertificateList ? Array.AsReadOnly(items) : UniqueSet(items, nameof(Certificates));
            }
        }
        public IReadOnlyList<KeepRaw<ProposalProcedure>>? ProposalProcedures
        {
            get => proposalProcedures;
            init => proposalProcedures = UniqueSet(value, nameof(ProposalProcedures));
        }

        public TransactionBody(IEnumerable<KeepRaw<TransactionInput>> inputs, IEnumerable<KeepRaw<TransactionOutput>> outputs,
            ulong fee, ulong? ttl = null, KeepRaw<HistoricalUpdate>? update = null)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (outputs == null) throw new ArgumentNullException(nameof(outputs));
            Inputs = UniqueSet(inputs, nameof(inputs))!;
            Outputs = new ReadOnlyCollection<KeepRaw<TransactionOutput>>(outputs.ToArray());
            if (Outputs.Any(x => x == null)) throw new ArgumentException("Outputs must contain non-null values.", nameof(outputs));
            Fee = fee;
            Ttl = ttl;
            Update = update;
        }

        public TransactionBody(LedgerEra era, IEnumerable<KeepRaw<TransactionInput>> inputs,
            IEnumerable<KeepRaw<TransactionOutput>> outputs, ulong fee, ulong? ttl = null, KeepRaw<HistoricalUpdate>? update = null)
            : this(inputs, outputs, fee, ttl, update)
        {
            if (!Enum.IsDefined(typeof(LedgerEra), era)) throw new ArgumentOutOfRangeException(nameof(era));
            UsesCertificateList = era != LedgerEra.Conway;
        }

        public static KeepRaw<TransactionBody> FromBytes(byte[] bytes, LedgerEra era)
        {
            var body = FromBytes(bytes, TransactionBodyCodec.ForEra(era));
            body.Value.CheckEra(era);
            return body;
        }

        public void CheckEra(LedgerEra era)
        {
            if (!Enum.IsDefined(typeof(LedgerEra), era)) throw new ArgumentOutOfRangeException(nameof(era));
            if (Certificates != null && Certificates.Any(c => era == LedgerEra.Conway ? c.Value.Tag is 5 or 6 : c.Value.Tag > 6))
                throw new FormatException($"Certificate tag is unavailable in {era}.");
            if (era == LedgerEra.Conway && UsesCertificateList && Certificates != null &&
                Certificates.Select(x => x.Value).Distinct().Count() != Certificates.Count)
                throw new FormatException("A historical certificate list with repeated entries cannot be represented as a Conway set.");
            if (Update == null) return;
            if (era == LedgerEra.Conway) throw new FormatException("Conway excludes body key 6.");
            foreach (var update in Update.Value.Proposals.Values) update.Value.CheckEra(era);
        }

        public static KeepRaw<TransactionBody> FromBytes(byte[] bytes, ICborCodec<TransactionBody>? codec = null) =>
            CborEncoding.FromBytes(bytes, codec ?? TransactionBodyCodec.Instance);

        public byte[] ToBytes(LedgerEra era)
        {
            CheckEra(era);
            return ToBytes(TransactionBodyCodec.ForEra(era));
        }

        public byte[] ToBytes(ICborCodec<TransactionBody>? codec = null) =>
            new KeepRaw<TransactionBody>(this, codec ?? TransactionBodyCodec.Instance).ToBytes();

        public TransactionBodyBuilder ToBuilder() => new TransactionBodyBuilder(this);

        public bool Equals(TransactionBody? other) => other != null && Fee == other.Fee && Ttl == other.Ttl &&
            Inputs.Select(x => x.Value).SequenceEqual(other.Inputs.Select(x => x.Value)) &&
            Outputs.Select(x => x.Value).SequenceEqual(other.Outputs.Select(x => x.Value)) &&
            Equals(Update?.Value, other.Update?.Value) &&
            SameEntries(Withdrawals, other.Withdrawals) &&
            AuxiliaryDataHash == other.AuxiliaryDataHash &&
            ScriptDataHash == other.ScriptDataHash &&
            ValidityIntervalStart == other.ValidityIntervalStart &&
            Equals(Mint, other.Mint) &&
            SameItems(Collateral?.Select(x => x.Value), other.Collateral?.Select(x => x.Value)) &&
            SameItems(RequiredSigners, other.RequiredSigners) &&
            NetworkId == other.NetworkId &&
            Equals(CollateralReturn?.Value, other.CollateralReturn?.Value) &&
            TotalCollateral == other.TotalCollateral &&
            SameItems(ReferenceInputs?.Select(x => x.Value), other.ReferenceInputs?.Select(x => x.Value)) &&
            CurrentTreasuryValue == other.CurrentTreasuryValue &&
            Donation == other.Donation &&
            VotingProcedures == other.VotingProcedures &&
            SameItems(Certificates?.Select(x => x.Value), other.Certificates?.Select(x => x.Value)) &&
            SameItems(ProposalProcedures?.Select(x => x.Value), other.ProposalProcedures?.Select(x => x.Value));

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Fee.GetHashCode() * 397 ^ Ttl.GetHashCode();
                foreach (var input in Inputs) hash = hash * 397 ^ input.Value.GetHashCode();
                foreach (var output in Outputs) hash = hash * 397 ^ output.Value.GetHashCode();
                hash = hash * 397 ^ (Update?.Value.GetHashCode() ?? 0);
                hash = hash * 397 ^ AuxiliaryDataHash.GetHashCode();
                hash = hash * 397 ^ ScriptDataHash.GetHashCode();
                foreach (var withdrawal in Withdrawals ?? Enumerable.Empty<KeyValuePair<Bytes, ulong>>())
                    hash = (hash * 397 ^ withdrawal.Key.GetHashCode()) * 397 ^ withdrawal.Value.GetHashCode();
                hash = (hash * 397 ^ ValidityIntervalStart.GetHashCode()) * 397 ^ (Mint?.GetHashCode() ?? 0);
                foreach (var input in Collateral ?? Array.Empty<KeepRaw<TransactionInput>>()) hash = hash * 397 ^ input.Value.GetHashCode();
                foreach (var signer in RequiredSigners ?? Array.Empty<Bytes>()) hash = hash * 397 ^ signer.GetHashCode();
                hash = (hash * 397 ^ NetworkId.GetHashCode()) * 397 ^ (CollateralReturn?.Value.GetHashCode() ?? 0);
                hash = hash * 397 ^ TotalCollateral.GetHashCode();
                foreach (var input in ReferenceInputs ?? Array.Empty<KeepRaw<TransactionInput>>()) hash = hash * 397 ^ input.Value.GetHashCode();
                hash = (hash * 397 ^ CurrentTreasuryValue.GetHashCode()) * 397 ^ Donation.GetHashCode();
                hash = hash * 397 ^ (VotingProcedures?.GetHashCode() ?? 0);
                foreach (var certificate in Certificates ?? Array.Empty<KeepRaw<Certificate>>()) hash = hash * 397 ^ certificate.Value.GetHashCode();
                foreach (var proposal in ProposalProcedures ?? Array.Empty<KeepRaw<ProposalProcedure>>()) hash = hash * 397 ^ proposal.Value.GetHashCode();
                return hash;
            }
        }

        private static IReadOnlyList<KeepRaw<TransactionInput>>? InputSet(IEnumerable<KeepRaw<TransactionInput>>? inputs, string name) =>
            UniqueSet(inputs, name);

        private static IReadOnlyList<Bytes>? SignerSet(IEnumerable<Bytes>? signers)
        {
            if (signers == null) return null;
            var seen = new HashSet<Bytes>();
            var result = signers.Where(x => seen.Add(x)).ToArray();
            if (result.Any(x => x.Length != 28)) throw new ArgumentException("Required signers are 28-byte key hashes.", nameof(RequiredSigners));
            return new ReadOnlyCollection<Bytes>(result);
        }

        private static IReadOnlyList<KeepRaw<T>>? UniqueSet<T>(IEnumerable<KeepRaw<T>>? values, string name)
        {
            if (values == null) return null;
            var seen = new HashSet<T>();
            var result = new List<KeepRaw<T>>();
            foreach (var item in values)
            {
                if (item == null) throw new ArgumentException("Set members must be non-null.", name);
                if (seen.Add(item.Value)) result.Add(item);
            }
            return result.AsReadOnly();
        }

        private static IReadOnlyDictionary<Bytes, ulong>? WithdrawalMap(IEnumerable<KeyValuePair<Bytes, ulong>>? entries)
        {
            if (entries == null) return null;
            var map = new OrderedMap<Bytes, ulong>();
            foreach (var entry in entries)
            {
                if (!IsRewardAccount(entry.Key)) throw new ArgumentException("Withdrawals are keyed by 29-byte reward accounts.", nameof(Withdrawals));
                if (map.ContainsKey(entry.Key)) throw new ArgumentException("Duplicate withdrawal reward account.", nameof(Withdrawals));
                map.Add(entry.Key, entry.Value);
            }
            if (map.Count == 0) throw new ArgumentException("Withdrawals must be null or non-empty.", nameof(Withdrawals));
            return new ReadOnlyDictionary<Bytes, ulong>(map);
        }

        internal static bool IsRewardAccount(Bytes account) => account.Length == 29 && (account.ToArray()[0] & 0xEE) == 0xE0;

        private static bool SameEntries(IReadOnlyDictionary<Bytes, ulong>? left, IReadOnlyDictionary<Bytes, ulong>? right) =>
            left == null || right == null ? left == right : left.SequenceEqual(right);

        private static bool SameItems<T>(IEnumerable<T>? left, IEnumerable<T>? right) =>
            left == null || right == null ? left == null && right == null : left.SequenceEqual(right);
    }

    public sealed class TransactionBodyBuilder
    {
        public IList<KeepRaw<TransactionInput>> Inputs { get; }
        public IList<KeepRaw<TransactionOutput>> Outputs { get; }
        public ulong Fee { get; set; }
        public ulong? Ttl { get; set; }
        public KeepRaw<HistoricalUpdate>? Update { get; set; }
        public IDictionary<Bytes, ulong>? Withdrawals { get; set; }
        public Bytes? AuxiliaryDataHash { get; set; }
        public Bytes? ScriptDataHash { get; set; }
        public ulong? ValidityIntervalStart { get; set; }
        public Mint? Mint { get; set; }
        public IList<KeepRaw<TransactionInput>>? Collateral { get; set; }
        public IList<Bytes>? RequiredSigners { get; set; }
        public byte? NetworkId { get; set; }
        public KeepRaw<TransactionOutput>? CollateralReturn { get; set; }
        public ulong? TotalCollateral { get; set; }
        public IList<KeepRaw<TransactionInput>>? ReferenceInputs { get; set; }
        public ulong? CurrentTreasuryValue { get; set; }
        public ulong? Donation { get; set; }
        public VotingProcedures? VotingProcedures { get; set; }
        public IList<KeepRaw<Certificate>>? Certificates { get; set; }
        public IList<KeepRaw<ProposalProcedure>>? ProposalProcedures { get; set; }

        private readonly bool usesCertificateList;

        internal TransactionBodyBuilder(TransactionBody body)
        {
            usesCertificateList = body.UsesCertificateList;
            Inputs = body.Inputs.ToList();
            Outputs = body.Outputs.ToList();
            Fee = body.Fee;
            Ttl = body.Ttl;
            Update = body.Update;
            Withdrawals = body.Withdrawals == null ? null : new OrderedMap<Bytes, ulong>(body.Withdrawals);
            AuxiliaryDataHash = body.AuxiliaryDataHash;
            ScriptDataHash = body.ScriptDataHash;
            ValidityIntervalStart = body.ValidityIntervalStart;
            Mint = body.Mint;
            Collateral = body.Collateral?.ToList();
            RequiredSigners = body.RequiredSigners?.ToList();
            NetworkId = body.NetworkId;
            CollateralReturn = body.CollateralReturn;
            TotalCollateral = body.TotalCollateral;
            ReferenceInputs = body.ReferenceInputs?.ToList();
            CurrentTreasuryValue = body.CurrentTreasuryValue;
            Donation = body.Donation;
            VotingProcedures = body.VotingProcedures;
            Certificates = body.Certificates?.ToList();
            ProposalProcedures = body.ProposalProcedures?.ToList();
        }

        public KeepRaw<TransactionBody> Build() => new KeepRaw<TransactionBody>(
            new TransactionBody(Inputs, Outputs, Fee, Ttl, Update)
            {
                Withdrawals = Withdrawals == null ? null : new OrderedMap<Bytes, ulong>(Withdrawals),
                AuxiliaryDataHash = AuxiliaryDataHash,
                ScriptDataHash = ScriptDataHash,
                ValidityIntervalStart = ValidityIntervalStart,
                Mint = Mint,
                Collateral = Collateral?.ToList(),
                RequiredSigners = RequiredSigners?.ToList(),
                NetworkId = NetworkId,
                CollateralReturn = CollateralReturn,
                TotalCollateral = TotalCollateral,
                ReferenceInputs = ReferenceInputs?.ToList(),
                CurrentTreasuryValue = CurrentTreasuryValue,
                Donation = Donation,
                VotingProcedures = VotingProcedures,
                UsesCertificateList = usesCertificateList,
                Certificates = Certificates?.ToList(),
                ProposalProcedures = ProposalProcedures?.ToList()
            }, TransactionBodyCodec.Instance);
    }

    public static class TransactionBodyBytes
    {
        public static Bytes GetHash(this KeepRaw<TransactionBody> body) => new Bytes(HashUtility.Blake2b256(body.ToBytes()));
        public static TransactionBodyBuilder ToBuilder(this KeepRaw<TransactionBody> body) => body.Value.ToBuilder();
    }
}
