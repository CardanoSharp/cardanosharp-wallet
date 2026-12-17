using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public enum GovernanceActionKind
    {
        ParameterChange = 0,
        HardForkInitiation = 1,
        TreasuryWithdrawals = 2,
        NoConfidence = 3,
        UpdateCommittee = 4,
        NewConstitution = 5,
        Info = 6
    }

    public abstract record GovernanceAction : IComparable<GovernanceAction>
    {
        private protected GovernanceAction() { }

        public abstract GovernanceActionKind Kind { get; }

        public static KeepRaw<GovernanceAction> FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, GovernanceActionCodec.Instance);

        public byte[] ToBytes() => new KeepRaw<GovernanceAction>(this, GovernanceActionCodec.Instance).ToBytes();

        public int CompareTo(GovernanceAction? other)
        {
            if (other is null) return 1;
            return Kind != other.Kind ? Kind.CompareTo(other.Kind) : CompareSameKind(other);
        }

        private protected abstract int CompareSameKind(GovernanceAction other);

        internal static int CompareIds(GovernanceActionId? left, GovernanceActionId? right) =>
            LedgerOrder.CompareOptional(left, right, (a, b) =>
            {
                var id = LedgerOrder.Compare(a.TransactionId, b.TransactionId);
                return id != 0 ? id : a.Index.CompareTo(b.Index);
            });

        internal static Bytes? CheckHash(Bytes? hash, string name)
        {
            if (hash.HasValue && hash.Value.Length != 28)
                throw new ArgumentException($"A script hash is 28 bytes, not {hash.Value.Length}.", name);
            return hash;
        }
    }

    public sealed record ParameterChangeAction : GovernanceAction
    {
        public GovernanceActionId? PreviousActionId { get; }
        public ProtocolParamUpdate Update { get; }
        public Bytes? PolicyHash { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.ParameterChange;

        public ParameterChangeAction(ProtocolParamUpdate update, GovernanceActionId? previousActionId = null, Bytes? policyHash = null)
        {
            Update = update ?? throw new ArgumentNullException(nameof(update));
            PreviousActionId = previousActionId;
            PolicyHash = CheckHash(policyHash, nameof(policyHash));
        }

        private protected override int CompareSameKind(GovernanceAction other)
        {
            var o = (ParameterChangeAction)other;
            var id = CompareIds(PreviousActionId, o.PreviousActionId);
            if (id != 0) return id;
            var update = Update.CompareTo(o.Update);
            return update != 0 ? update : LedgerOrder.CompareOptional(PolicyHash, o.PolicyHash, LedgerOrder.Compare);
        }
    }

    public sealed record HardForkInitiationAction : GovernanceAction
    {
        public GovernanceActionId? PreviousActionId { get; }
        public ProtocolVersion ProtocolVersion { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.HardForkInitiation;

        public const uint MaxMajorVersion = 12;

        public HardForkInitiationAction(ProtocolVersion protocolVersion, GovernanceActionId? previousActionId = null)
        {
            if (protocolVersion == null) throw new ArgumentNullException(nameof(protocolVersion));
            if (protocolVersion.Major > MaxMajorVersion)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion), $"A Conway major protocol version is at most {MaxMajorVersion}, not {protocolVersion.Major}.");
            ProtocolVersion = protocolVersion;
            PreviousActionId = previousActionId;
        }

        private protected override int CompareSameKind(GovernanceAction other)
        {
            var o = (HardForkInitiationAction)other;
            var id = CompareIds(PreviousActionId, o.PreviousActionId);
            if (id != 0) return id;
            return ProtocolVersion.Major != o.ProtocolVersion.Major
                ? ProtocolVersion.Major.CompareTo(o.ProtocolVersion.Major)
                : ProtocolVersion.Minor.CompareTo(o.ProtocolVersion.Minor);
        }
    }

    public sealed record TreasuryWithdrawalsAction : GovernanceAction
    {
        public IReadOnlyDictionary<Bytes, ulong> Withdrawals { get; }
        public Bytes? PolicyHash { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.TreasuryWithdrawals;

        public TreasuryWithdrawalsAction(IEnumerable<KeyValuePair<Bytes, ulong>> withdrawals, Bytes? policyHash = null)
        {
            if (withdrawals == null) throw new ArgumentNullException(nameof(withdrawals));
            var sorted = new SortedDictionary<Bytes, ulong>(Comparer<Bytes>.Create(LedgerOrder.CompareRewardAccounts));
            foreach (var entry in withdrawals)
            {
                if (!TransactionBody.IsRewardAccount(entry.Key))
                    throw new ArgumentException("Treasury withdrawals are keyed by 29-byte reward accounts.", nameof(withdrawals));
                sorted[entry.Key] = entry.Value;
            }
            Withdrawals = new ReadOnlyDictionary<Bytes, ulong>(new OrderedMap<Bytes, ulong>(sorted));
            PolicyHash = CheckHash(policyHash, nameof(policyHash));
        }

        public bool Equals(TreasuryWithdrawalsAction? other) =>
            other != null && Withdrawals.SequenceEqual(other.Withdrawals) && Nullable.Equals(PolicyHash, other.PolicyHash);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = PolicyHash.GetHashCode();
                foreach (var entry in Withdrawals) hash = (hash * 397 ^ entry.Key.GetHashCode()) * 397 ^ entry.Value.GetHashCode();
                return hash;
            }
        }

        private protected override int CompareSameKind(GovernanceAction other)
        {
            var o = (TreasuryWithdrawalsAction)other;
            var withdrawals = Sequence.Compare(Withdrawals, o.Withdrawals, (a, b) =>
            {
                var key = LedgerOrder.CompareRewardAccounts(a.Key, b.Key);
                return key != 0 ? key : a.Value.CompareTo(b.Value);
            });
            return withdrawals != 0 ? withdrawals : LedgerOrder.CompareOptional(PolicyHash, o.PolicyHash, LedgerOrder.Compare);
        }
    }

    public sealed record NoConfidenceAction : GovernanceAction
    {
        public GovernanceActionId? PreviousActionId { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.NoConfidence;

        public NoConfidenceAction(GovernanceActionId? previousActionId = null) => PreviousActionId = previousActionId;

        private protected override int CompareSameKind(GovernanceAction other) =>
            CompareIds(PreviousActionId, ((NoConfidenceAction)other).PreviousActionId);
    }

    public sealed record UpdateCommitteeAction : GovernanceAction
    {
        public GovernanceActionId? PreviousActionId { get; }
        public IReadOnlyList<Credential> MembersToRemove { get; }
        public IReadOnlyDictionary<Credential, ulong> Members { get; }
        public UnitInterval Quorum { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.UpdateCommittee;

        public UpdateCommitteeAction(IEnumerable<Credential> membersToRemove, IEnumerable<KeyValuePair<Credential, ulong>> members,
            UnitInterval quorum, GovernanceActionId? previousActionId = null)
        {
            if (membersToRemove == null) throw new ArgumentNullException(nameof(membersToRemove));
            if (members == null) throw new ArgumentNullException(nameof(members));
            var seen = new HashSet<Credential>();
            var remove = new List<Credential>();
            foreach (var credential in membersToRemove)
            {
                if (credential == null) throw new ArgumentException("Members to remove must be non-null.", nameof(membersToRemove));
                if (seen.Add(credential)) remove.Add(credential);
            }
            var sorted = new SortedDictionary<Credential, ulong>();
            foreach (var member in members)
                sorted[member.Key ?? throw new ArgumentException("Committee members must be non-null.", nameof(members))] = member.Value;
            MembersToRemove = remove.AsReadOnly();
            Members = new ReadOnlyDictionary<Credential, ulong>(new OrderedMap<Credential, ulong>(sorted));
            Quorum = quorum ?? throw new ArgumentNullException(nameof(quorum));
            PreviousActionId = previousActionId;
        }

        public bool Equals(UpdateCommitteeAction? other) =>
            other != null && Equals(PreviousActionId, other.PreviousActionId) && MembersToRemove.SequenceEqual(other.MembersToRemove) &&
            Members.SequenceEqual(other.Members) && Quorum.Equals(other.Quorum);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (PreviousActionId?.GetHashCode() ?? 0) * 397 ^ Quorum.GetHashCode();
                foreach (var credential in MembersToRemove) hash = hash * 397 ^ credential.GetHashCode();
                foreach (var member in Members) hash = (hash * 397 ^ member.Key.GetHashCode()) * 397 ^ member.Value.GetHashCode();
                return hash;
            }
        }

        private protected override int CompareSameKind(GovernanceAction other)
        {
            var o = (UpdateCommitteeAction)other;
            var id = CompareIds(PreviousActionId, o.PreviousActionId);
            if (id != 0) return id;
            var members = Sequence.Compare(Members, o.Members, (a, b) =>
            {
                var key = a.Key.CompareTo(b.Key);
                return key != 0 ? key : a.Value.CompareTo(b.Value);
            });
            if (members != 0) return members;
            var quorum = Quorum.CompareTo(o.Quorum);
            return quorum != 0 ? quorum : Sequence.Compare(MembersToRemove, o.MembersToRemove, (a, b) => a.CompareTo(b));
        }
    }

    public sealed record NewConstitutionAction : GovernanceAction
    {
        public GovernanceActionId? PreviousActionId { get; }
        public Constitution Constitution { get; }
        public override GovernanceActionKind Kind => GovernanceActionKind.NewConstitution;

        public NewConstitutionAction(Constitution constitution, GovernanceActionId? previousActionId = null)
        {
            Constitution = constitution ?? throw new ArgumentNullException(nameof(constitution));
            PreviousActionId = previousActionId;
        }

        private protected override int CompareSameKind(GovernanceAction other)
        {
            var o = (NewConstitutionAction)other;
            var id = CompareIds(PreviousActionId, o.PreviousActionId);
            return id != 0 ? id : Constitution.CompareTo(o.Constitution);
        }
    }

    public sealed record InfoAction : GovernanceAction
    {
        public override GovernanceActionKind Kind => GovernanceActionKind.Info;
        private protected override int CompareSameKind(GovernanceAction other) => 0;
    }

    internal static class Sequence
    {
        internal static int Compare<T>(IEnumerable<T> left, IEnumerable<T> right, Func<T, T, int> compare)
        {
            using var a = left.GetEnumerator();
            using var b = right.GetEnumerator();
            while (true)
            {
                var hasA = a.MoveNext();
                var hasB = b.MoveNext();
                if (!hasA || !hasB) return hasA.CompareTo(hasB);
                var result = compare(a.Current, b.Current);
                if (result != 0) return result;
            }
        }
    }
}
