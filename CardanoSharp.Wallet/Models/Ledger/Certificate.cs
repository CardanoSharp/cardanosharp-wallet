using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Governance;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum RewardPot { Reserves, Treasury }

    public abstract record Certificate
    {
        private Certificate() { }
        internal abstract uint Tag { get; }
        public KeepRaw<Certificate> ToKeepRaw() => new(this, CertificateCodec.Instance);

        public sealed record StakeRegistration(Credential Credential) : Certificate
        {
            internal override uint Tag => 0;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record StakeDeregistration(Credential Credential) : Certificate
        {
            internal override uint Tag => 1;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record StakeDelegation(Credential Credential, Bytes Pool) : Certificate
        {
            internal override uint Tag => 2;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public Bytes Pool { get; } = Pool.Length == 28 ? Pool : throw new ArgumentException("A pool key hash is 28 bytes.", nameof(Pool));
        }

        public sealed record PoolRegistration(PoolParameters Parameters) : Certificate
        {
            internal override uint Tag => 3;
            public PoolParameters Parameters { get; } = Parameters ?? throw new ArgumentNullException(nameof(Parameters));
        }

        public sealed record PoolRetirement(Bytes Pool, uint Epoch) : Certificate
        {
            internal override uint Tag => 4;
            public Bytes Pool { get; } = Pool.Length == 28 ? Pool : throw new ArgumentException("A pool key hash is 28 bytes.", nameof(Pool));
        }

        public sealed record GenesisKeyDelegation : Certificate
        {
            internal override uint Tag => 5;
            public Bytes Genesis { get; }
            public Bytes Delegate { get; }
            public Bytes Vrf { get; }

            public GenesisKeyDelegation(Bytes genesis, Bytes @delegate, Bytes vrf)
            {
                if (genesis.Length != 28 || @delegate.Length != 28 || vrf.Length != 32)
                    throw new ArgumentException("Genesis and delegate hashes are 28 bytes and the VRF hash is 32 bytes.");
                Genesis = genesis;
                Delegate = @delegate;
                Vrf = vrf;
            }
        }

        public sealed record MoveInstantaneousRewards : Certificate
        {
            internal override uint Tag => 6;
            public RewardPot Pot { get; }
            public ulong? Transfer { get; }
            public IReadOnlyDictionary<Credential, BigInteger>? Rewards { get; }

            private MoveInstantaneousRewards(RewardPot pot)
            {
                if (pot is not (RewardPot.Reserves or RewardPot.Treasury)) throw new ArgumentOutOfRangeException(nameof(pot));
                Pot = pot;
            }

            public MoveInstantaneousRewards(RewardPot pot, ulong transfer) : this(pot) => Transfer = transfer;

            public MoveInstantaneousRewards(RewardPot pot, IEnumerable<KeyValuePair<Credential, BigInteger>> rewards) : this(pot)
            {
                var entries = new OrderedMap<Credential, BigInteger>(rewards);
                if (entries.Values.Any(n => n > ulong.MaxValue || n < -BigInteger.One - ulong.MaxValue))
                    throw new ArgumentOutOfRangeException(nameof(rewards), "Reward deltas must fit a CBOR integer.");
                Rewards = new ReadOnlyDictionary<Credential, BigInteger>(entries);
            }

            public bool Equals(MoveInstantaneousRewards? other) =>
                other != null && Pot == other.Pot && Transfer == other.Transfer &&
                (Rewards == null || Rewards.SequenceEqual(other.Rewards!));

            public override int GetHashCode() => (int)Pot ^ (Transfer?.GetHashCode() ?? Rewards!.Count);
        }

        public sealed record Registration(Credential Credential, ulong Deposit) : Certificate
        {
            internal override uint Tag => 7;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record Deregistration(Credential Credential, ulong Refund) : Certificate
        {
            internal override uint Tag => 8;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record VoteDelegation(Credential Credential, DRep DRep) : Certificate
        {
            internal override uint Tag => 9;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public DRep DRep { get; } = DRep ?? throw new ArgumentNullException(nameof(DRep));
        }

        public sealed record StakeVoteDelegation(Credential Credential, Bytes Pool, DRep DRep) : Certificate
        {
            internal override uint Tag => 10;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public Bytes Pool { get; } = Pool.Length == 28 ? Pool : throw new ArgumentException("A pool key hash is 28 bytes.", nameof(Pool));
            public DRep DRep { get; } = DRep ?? throw new ArgumentNullException(nameof(DRep));
        }

        public sealed record StakeRegistrationDelegation(Credential Credential, Bytes Pool, ulong Deposit) : Certificate
        {
            internal override uint Tag => 11;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public Bytes Pool { get; } = Pool.Length == 28 ? Pool : throw new ArgumentException("A pool key hash is 28 bytes.", nameof(Pool));
        }

        public sealed record VoteRegistrationDelegation(Credential Credential, DRep DRep, ulong Deposit) : Certificate
        {
            internal override uint Tag => 12;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public DRep DRep { get; } = DRep ?? throw new ArgumentNullException(nameof(DRep));
        }

        public sealed record StakeVoteRegistrationDelegation(Credential Credential, Bytes Pool, DRep DRep, ulong Deposit) : Certificate
        {
            internal override uint Tag => 13;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
            public Bytes Pool { get; } = Pool.Length == 28 ? Pool : throw new ArgumentException("A pool key hash is 28 bytes.", nameof(Pool));
            public DRep DRep { get; } = DRep ?? throw new ArgumentNullException(nameof(DRep));
        }

        public sealed record CommitteeHotAuth(Credential Cold, Credential Hot) : Certificate
        {
            internal override uint Tag => 14;
            public Credential Cold { get; } = Cold ?? throw new ArgumentNullException(nameof(Cold));
            public Credential Hot { get; } = Hot ?? throw new ArgumentNullException(nameof(Hot));
        }

        public sealed record CommitteeColdResign(Credential Cold, Anchor? Anchor = null) : Certificate
        {
            internal override uint Tag => 15;
            public Credential Cold { get; } = Cold ?? throw new ArgumentNullException(nameof(Cold));
        }

        public sealed record DRepRegistration(Credential Credential, ulong Deposit, Anchor? Anchor = null) : Certificate
        {
            internal override uint Tag => 16;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record DRepDeregistration(Credential Credential, ulong Refund) : Certificate
        {
            internal override uint Tag => 17;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }

        public sealed record DRepUpdate(Credential Credential, Anchor? Anchor = null) : Certificate
        {
            internal override uint Tag => 18;
            public Credential Credential { get; } = Credential ?? throw new ArgumentNullException(nameof(Credential));
        }
    }

    public abstract record DRep
    {
        private DRep() { }
        internal abstract uint Kind { get; }

        public sealed record KeyHash(Bytes Hash) : DRep
        {
            internal override uint Kind => 0;
            public Bytes Hash { get; } = new Credential.KeyHash(Hash).Hash;
        }

        public sealed record ScriptHash(Bytes Hash) : DRep
        {
            internal override uint Kind => 1;
            public Bytes Hash { get; } = new Credential.ScriptHash(Hash).Hash;
        }

        public sealed record AlwaysAbstain : DRep { internal override uint Kind => 2; }
        public sealed record AlwaysNoConfidence : DRep { internal override uint Kind => 3; }
    }
}
