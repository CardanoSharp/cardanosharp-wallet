using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Models.Governance;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public static class TransactionScriptData
    {
        public static Bytes? CalculateScriptDataHash(this Transaction transaction, CompletionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var resolved = TransactionFees.Index(context.Resolved);
            if (context.Wallet != null)
            {
                var spent = new HashSet<TransactionInput>(transaction.Body.Value.Inputs.Select(i => i.Value));
                foreach (var utxo in context.Wallet)
                    if (spent.Contains(utxo.Input)) resolved[utxo.Input] = utxo.Output;
            }
            return Calculate(transaction.Body.Value, transaction.WitnessSet.Value, context.Parameters.CostModels, resolved);
        }

        internal static Bytes? Calculate(TransactionBody body, TransactionWitnessSet witnesses, CostModels models,
            IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved)
        {
            var scripts = new Dictionary<Bytes, Script>();
            void Include(Script? script)
            {
                if (script != null) scripts[script.Hash()] = script;
            }
            foreach (var script in witnesses.NativeScripts ?? Array.Empty<NativeScript>()) Include(script);
            foreach (var script in witnesses.PlutusScripts ?? Array.Empty<PlutusScript>()) Include(script);

            TransactionOutput Resolve(TransactionInput input) => resolved.TryGetValue(input, out var output)
                ? output : throw new ArgumentException($"Missing resolved output {input.TransactionId}#{input.Index}.", nameof(resolved));

            var needed = new HashSet<Bytes>();
            foreach (var input in body.Inputs)
            {
                var output = Resolve(input.Value);
                Include(output.ScriptRef?.Script);
                var address = output.Address.ToArray();
                if ((address[0] >> 4) is 1 or 3 or 5 or 7)
                    needed.Add(new Bytes(address.Skip(1).Take(28).ToArray()));
            }
            if (body.ReferenceInputs != null)
                foreach (var input in body.ReferenceInputs) Include(Resolve(input.Value).ScriptRef?.Script);
            if (body.Mint != null) needed.UnionWith(body.Mint.Entries.Keys);
            if (body.Withdrawals != null)
                foreach (var account in body.Withdrawals.Keys)
                {
                    var bytes = account.ToArray();
                    if (bytes[0] >> 4 == 15) needed.Add(new Bytes(bytes.Skip(1).ToArray()));
                }
            if (body.Certificates != null)
                foreach (var cert in body.Certificates)
                    if (Witness(cert.Value) is Credential.ScriptHash credential) needed.Add(credential.Hash);
            if (body.VotingProcedures != null)
                foreach (var vote in body.VotingProcedures.Entries)
                    if (vote.Voter is Voter.CommitteeHotScript or Voter.DRepScript) needed.Add(vote.Voter.Hash);
            if (body.ProposalProcedures != null)
                foreach (var proposal in body.ProposalProcedures)
                {
                    var policy = proposal.Value.Action switch
                    {
                        ParameterChangeAction change => change.PolicyHash,
                        TreasuryWithdrawalsAction treasury => treasury.PolicyHash,
                        _ => null
                    };
                    if (policy.HasValue) needed.Add(policy.Value);
                }

            var languages = new HashSet<Language>();
            foreach (var hash in needed)
            {
                if (!scripts.TryGetValue(hash, out var script))
                    throw new ArgumentException($"Missing script {hash} for a transaction purpose.");
                if (script is PlutusScript plutus) languages.Add(plutus.Language);
            }
            return witnesses.ScriptDataHash(models, languages);
        }

        private static Credential? Witness(Certificate certificate) => certificate switch
        {
            Certificate.StakeDeregistration x => x.Credential,
            Certificate.StakeDelegation x => x.Credential,
            Certificate.Registration x => x.Credential,
            Certificate.Deregistration x => x.Credential,
            Certificate.VoteDelegation x => x.Credential,
            Certificate.StakeVoteDelegation x => x.Credential,
            Certificate.StakeRegistrationDelegation x => x.Credential,
            Certificate.VoteRegistrationDelegation x => x.Credential,
            Certificate.StakeVoteRegistrationDelegation x => x.Credential,
            Certificate.CommitteeHotAuth x => x.Cold,
            Certificate.CommitteeColdResign x => x.Cold,
            Certificate.DRepRegistration x => x.Credential,
            Certificate.DRepDeregistration x => x.Credential,
            Certificate.DRepUpdate x => x.Credential,
            _ => null
        };
    }
}
