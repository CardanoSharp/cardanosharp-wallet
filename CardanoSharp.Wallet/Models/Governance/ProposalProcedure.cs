using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public sealed record ProposalProcedure : IComparable<ProposalProcedure>
    {
        public ulong Deposit { get; }
        public Bytes RewardAccount { get; }
        public GovernanceAction Action { get; }
        public Anchor Anchor { get; }

        public ProposalProcedure(ulong deposit, Bytes rewardAccount, GovernanceAction action, Anchor anchor)
        {
            if (!TransactionBody.IsRewardAccount(rewardAccount))
                throw new ArgumentException("A proposal's return account is a 29-byte reward account.", nameof(rewardAccount));
            Deposit = deposit;
            RewardAccount = rewardAccount;
            Action = action ?? throw new ArgumentNullException(nameof(action));
            Anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
        }

        public static IComparer<ProposalProcedure> CslOrder { get; } = Comparer<ProposalProcedure>.Create((a, b) => a.CompareTo(b));

        public static IReadOnlyList<ProposalProcedure> SortLikeCsl(IEnumerable<ProposalProcedure> proposals)
        {
            if (proposals == null) throw new ArgumentNullException(nameof(proposals));
            var sorted = new SortedSet<ProposalProcedure>(CslOrder);
            foreach (var proposal in proposals) sorted.Add(proposal ?? throw new ArgumentException("Proposals must be non-null.", nameof(proposals)));
            return sorted.ToList().AsReadOnly();
        }

        public static KeepRaw<ProposalProcedure> FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, ProposalProcedureCodec.Instance);

        public byte[] ToBytes() => ToRaw().ToBytes();

        public KeepRaw<ProposalProcedure> ToRaw() => new KeepRaw<ProposalProcedure>(this, ProposalProcedureCodec.Instance);

        public int CompareTo(ProposalProcedure? other)
        {
            if (other is null) return 1;
            var action = Action.CompareTo(other.Action);
            if (action != 0) return action;
            var anchor = Anchor.CompareTo(other.Anchor);
            if (anchor != 0) return anchor;
            var account = LedgerOrder.CompareRewardAccounts(RewardAccount, other.RewardAccount);
            return account != 0 ? account : Deposit.CompareTo(other.Deposit);
        }
    }
}
