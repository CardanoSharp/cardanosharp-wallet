using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Governance;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed partial class TransactionBuilder
    {
        private readonly List<Func<CertificateBalances, Certificate>> certificateRequests = new();

        private TransactionBuilder Request(Func<CertificateBalances, Certificate> request)
        {
            certificateRequests.Add(request);
            return this;
        }

        public TransactionBuilder AddCertificate(Certificate certificate)
        {
            if (certificate == null) throw new ArgumentNullException(nameof(certificate));
            return Request(_ => certificate);
        }

        public TransactionBuilder RegisterStake(Credential credential, ulong? deposit = null) =>
            Request(b => new Certificate.Registration(credential, deposit ?? b.Parameters.KeyDeposit));

        public TransactionBuilder RegisterStakeLegacy(Credential credential) =>
            AddCertificate(new Certificate.StakeRegistration(credential));

        public TransactionBuilder DeregisterStakeLegacy(Credential credential) =>
            AddCertificate(new Certificate.StakeDeregistration(credential));

        public TransactionBuilder RegisterStakeAndDelegate(Credential credential, Bytes pool, ulong? deposit = null) =>
            Request(b => new Certificate.StakeRegistrationDelegation(credential, pool, deposit ?? b.Parameters.KeyDeposit));

        public TransactionBuilder RegisterVoteAndDelegate(Credential credential, DRep drep, ulong? deposit = null) =>
            Request(b => new Certificate.VoteRegistrationDelegation(credential, drep, deposit ?? b.Parameters.KeyDeposit));

        public TransactionBuilder RegisterStakeAndVote(Credential credential, Bytes pool, DRep drep, ulong? deposit = null) =>
            Request(b => new Certificate.StakeVoteRegistrationDelegation(credential, pool, drep, deposit ?? b.Parameters.KeyDeposit));

        public TransactionBuilder RegisterPool(PoolParameters pool) => AddCertificate(new Certificate.PoolRegistration(pool));

        public TransactionBuilder RegisterDRep(Credential credential, ulong? deposit = null, Anchor? anchor = null) =>
            Request(b => new Certificate.DRepRegistration(credential, deposit ?? b.Parameters.DRepDeposit, anchor));

        public TransactionBuilder UpdateDRep(Credential credential, Anchor? anchor = null) =>
            AddCertificate(new Certificate.DRepUpdate(credential, anchor));

        public TransactionBuilder DeregisterDRep(Credential credential, ulong? refund = null) =>
            Request(b => new Certificate.DRepDeregistration(credential, refund ?? b.DRepRefund(credential)));

        public TransactionBuilder DeregisterStake(Credential credential, ulong? refund = null) =>
            Request(b => new Certificate.Deregistration(credential, refund ?? b.StakeRefund(credential)));
    }

    internal sealed class CertificateBalances
    {
        private readonly Dictionary<Credential, ulong> stakes;
        private readonly Dictionary<Credential, ulong> representatives;
        private readonly HashSet<Bytes>? pools;
        private readonly HashSet<Certificate> seen = new();
        internal ProtocolParameters Parameters { get; }
        internal ulong Refunds { get; private set; }
        internal ulong Deposits { get; private set; }

        internal CertificateBalances(CompletionContext context)
        {
            Parameters = context.Parameters;
            pools = context.RegisteredPools == null ? null : new HashSet<Bytes>(context.RegisteredPools);
            representatives = context.DRepDeposits?.ToDictionary(x => x.Key, x => x.Value) ?? new();
            stakes = context.StakeDeposits?.ToDictionary(x => x.Key, x => x.Value) ?? new();
        }

        internal ulong StakeRefund(Credential credential) => stakes.TryGetValue(credential, out var coin)
            ? coin : throw new InvalidOperationException("Missing recorded stake deposit.");

        internal ulong DRepRefund(Credential credential) => representatives.TryGetValue(credential, out var coin)
            ? coin : throw new InvalidOperationException("Missing recorded DRep deposit.");

        private void Register(Dictionary<Credential, ulong> state, Credential credential, ulong deposit, ulong expected)
        {
            if (deposit != expected) throw new InvalidOperationException($"Expected deposit {expected}, received {deposit}.");
            if (state.ContainsKey(credential)) throw new InvalidOperationException("Credential already registered.");
            state.Add(credential, deposit);
            Deposits = checked(Deposits + deposit);
        }

        internal KeepRaw<Certificate> Apply(Certificate cert)
        {
            if (!seen.Add(cert)) throw new InvalidOperationException("Duplicate certificate.");
            switch (cert)
            {
                case Certificate.StakeRegistration c:
                    Register(stakes, c.Credential, Parameters.KeyDeposit, Parameters.KeyDeposit);
                    break;
                case Certificate.Registration c:
                    Register(stakes, c.Credential, c.Deposit, Parameters.KeyDeposit);
                    break;
                case Certificate.StakeRegistrationDelegation c:
                    Register(stakes, c.Credential, c.Deposit, Parameters.KeyDeposit);
                    break;
                case Certificate.VoteRegistrationDelegation c:
                    Register(stakes, c.Credential, c.Deposit, Parameters.KeyDeposit);
                    break;
                case Certificate.StakeVoteRegistrationDelegation c:
                    Register(stakes, c.Credential, c.Deposit, Parameters.KeyDeposit);
                    break;
                case Certificate.StakeDeregistration c:
                    Refunds = checked(Refunds + StakeRefund(c.Credential));
                    stakes.Remove(c.Credential);
                    break;
                case Certificate.Deregistration c:
                    if (c.Refund != StakeRefund(c.Credential)) throw new InvalidOperationException("Incorrect stake refund.");
                    Refunds = checked(Refunds + c.Refund);
                    stakes.Remove(c.Credential);
                    break;
                case Certificate.DRepRegistration c:
                    Register(representatives, c.Credential, c.Deposit, Parameters.DRepDeposit);
                    break;
                case Certificate.DRepDeregistration c:
                    if (c.Refund != DRepRefund(c.Credential)) throw new InvalidOperationException("Incorrect DRep refund.");
                    Refunds = checked(Refunds + c.Refund);
                    representatives.Remove(c.Credential);
                    break;
                case Certificate.PoolRegistration c:
                    if (pools == null) throw new InvalidOperationException("Supply registered pool IDs, including an empty set for new pools.");
                    if (pools.Add(c.Parameters.Operator)) Deposits = checked(Deposits + Parameters.PoolDeposit);
                    break;
                case Certificate.GenesisKeyDelegation or Certificate.MoveInstantaneousRewards:
                    throw new InvalidOperationException("Expected a Conway certificate.");
            }
            return cert.ToKeepRaw();
        }

        internal static void AddKeys(Certificate cert, HashSet<Bytes> keys)
        {
            if (cert is Certificate.PoolRegistration pool)
            {
                keys.Add(pool.Parameters.Operator);
                keys.UnionWith(pool.Parameters.Owners);
                return;
            }
            if (cert is Certificate.PoolRetirement retirement)
            {
                keys.Add(retirement.Pool);
                return;
            }
            Credential? witness = cert switch
            {
                Certificate.StakeRegistration => null,
                Certificate.StakeDeregistration c => c.Credential,
                Certificate.StakeDelegation c => c.Credential,
                Certificate.Registration c => c.Credential,
                Certificate.Deregistration c => c.Credential,
                Certificate.VoteDelegation c => c.Credential,
                Certificate.StakeVoteDelegation c => c.Credential,
                Certificate.StakeRegistrationDelegation c => c.Credential,
                Certificate.VoteRegistrationDelegation c => c.Credential,
                Certificate.StakeVoteRegistrationDelegation c => c.Credential,
                Certificate.DRepRegistration c => c.Credential,
                Certificate.DRepDeregistration c => c.Credential,
                Certificate.DRepUpdate c => c.Credential,
                Certificate.CommitteeHotAuth c => c.Cold,
                Certificate.CommitteeColdResign c => c.Cold,
                _ => throw new InvalidOperationException("Unsupported certificate.")
            };
            if (witness is Credential.ScriptHash)
                throw new NotSupportedException("Certificate requires a script witness.");
            if (witness != null) keys.Add(witness.Hash);
        }
    }
}
