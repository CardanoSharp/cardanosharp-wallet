using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public abstract record Voter : IComparable<Voter>
    {
        public Bytes Hash { get; }
        internal abstract uint Tag { get; }

        private Voter(Bytes hash)
        {
            if (hash.Length != 28) throw new ArgumentException("Expected a 28-byte voter hash.", nameof(hash));
            Hash = hash;
        }

        public sealed record CommitteeHotKey : Voter
        {
            public CommitteeHotKey(Bytes hash) : base(hash) { }
            internal override uint Tag => 0;
        }

        public sealed record CommitteeHotScript : Voter
        {
            public CommitteeHotScript(Bytes hash) : base(hash) { }
            internal override uint Tag => 1;
        }

        public sealed record DRepKey : Voter
        {
            public DRepKey(Bytes hash) : base(hash) { }
            internal override uint Tag => 2;
        }

        public sealed record DRepScript : Voter
        {
            public DRepScript(Bytes hash) : base(hash) { }
            internal override uint Tag => 3;
        }

        public sealed record StakePool : Voter
        {
            public StakePool(Bytes hash) : base(hash) { }
            internal override uint Tag => 4;
        }

        // CSL orders scripts before keys within each role.
        private uint SortOrder => Tag switch { 1 => 0, 0 => 1, 3 => 2, 2 => 3, _ => 4 };

        public int CompareTo(Voter? other) => other == null ? 1 :
            Tag == other.Tag ? LedgerOrder.Compare(Hash, other.Hash) : SortOrder.CompareTo(other.SortOrder);
    }

    public enum Vote { No, Yes, Abstain }

    public sealed record VotingProcedure(Voter Voter, GovernanceActionId Action, Vote Vote, Anchor? Anchor = null)
    {
        public Voter Voter { get; } = Voter ?? throw new ArgumentNullException(nameof(Voter));
        public GovernanceActionId Action { get; } = Action ?? throw new ArgumentNullException(nameof(Action));
        public Vote Vote { get; } = (uint)Vote <= 2 ? Vote : throw new ArgumentOutOfRangeException(nameof(Vote));
    }

    public sealed record VotingProcedures
    {
        public IReadOnlyList<VotingProcedure> Entries { get; }

        public VotingProcedures(params VotingProcedure[] entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            if (entries.Length == 0) throw new ArgumentException("Expected at least one vote.", nameof(entries));
            var votes = new Dictionary<(Voter, GovernanceActionId), VotingProcedure>();
            foreach (var entry in entries)
            {
                if (entry == null) throw new ArgumentException("Expected a vote.", nameof(entries));
                votes[(entry.Voter, entry.Action)] = entry;
            }
            Entries = votes.Values.OrderBy(x => x.Voter)
                .ThenBy(x => x.Action.TransactionId, Comparer<Bytes>.Create(LedgerOrder.Compare))
                .ThenBy(x => x.Action.Index).ToList().AsReadOnly();
        }

        public VotingProcedures Insert(VotingProcedure entry) => new(Entries.Concat(new[] { entry }).ToArray());
        public bool Equals(VotingProcedures? other) => other != null && Entries.SequenceEqual(other.Entries);
        public override int GetHashCode() => Entries.Aggregate(17, (hash, entry) => unchecked(hash * 397 ^ entry.GetHashCode()));
    }
}
