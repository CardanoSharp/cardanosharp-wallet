using System;
using System.Collections.Generic;
using System.Linq;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed partial class TransactionBuilder
    {
        private sealed record Operation(RedeemerTag Tag, PlutusScript Script, PlutusData Data,
            ExUnits? Units, string Label, Func<TransactionBody, int> Index, TransactionInput? Input = null);
        private readonly List<Operation> operations = new();

        public TransactionBuilder Spend(TransactionInput input, PlutusScript script, PlutusData data,
            ExUnits? units = null, string? label = null)
        {
            if (inputs.Any(x => x.Value == input)) throw new ArgumentException("Duplicate spend.", nameof(input));
            operations.Add(new Operation(RedeemerTag.Spend, script, data, units, label ?? $"spend {input.TransactionId}#{input.Index}",
                body => body.Inputs.Select(x => x.Value).OrderBy(i => i.TransactionId, AssetKeyComparer.Instance)
                    .ThenBy(i => i.Index).ToList().IndexOf(input), input));
            return AddInput(input);
        }

        private readonly SortedDictionary<Bytes, MintAssets> mint = new(AssetKeyComparer.Instance);
        private readonly SortedDictionary<Bytes, ulong> withdrawals = new(AssetKeyComparer.Instance);
        private bool overrideHash;
        private Bytes? scriptHash;

        public TransactionBuilder SetScriptDataHash(Bytes hash) { overrideHash = true; scriptHash = hash; return this; }
        public TransactionBuilder RemoveScriptDataHash() { overrideHash = true; scriptHash = null; return this; }

        public TransactionBuilder Mint(PlutusScript script, MintAssets assets, PlutusData data,
            ExUnits? units = null, string? label = null)
        {
            var policy = script.Hash();
            mint.Add(policy, assets);
            operations.Add(new Operation(RedeemerTag.Mint, script, data, units, label ?? $"mint {policy}",
                body => body.Mint!.Entries.Keys.ToList().IndexOf(policy)));
            return this;
        }

        public TransactionBuilder Withdraw(Bytes account, ulong amount, PlutusScript script, PlutusData data,
            ExUnits? units = null, string? label = null)
        {
            if (!TransactionBody.IsRewardAccount(account) || account.ToArray()[0] >> 4 != 15 ||
                new Bytes(account.ToArray().Skip(1).ToArray()) != script.Hash())
                throw new ArgumentException("Expected this script's reward account.", nameof(account));
            withdrawals.Add(account, amount);
            operations.Add(new Operation(RedeemerTag.Reward, script, data, units, label ?? $"reward {account}",
                body => body.Withdrawals!.Keys.ToList().IndexOf(account)));
            return this;
        }

        private bool ApplyEvaluation(TransactionBody body, IReadOnlyDictionary<RedeemerKey, ExUnits> result,
            Dictionary<Operation, ExUnits> budgets)
        {
            if (result == null || result.Count != operations.Count)
                throw new InvalidOperationException("EVALUATION_FAILED: Expected one evaluation per operation.");
            var settled = true;
            foreach (var op in operations)
            {
                var key = new RedeemerKey(op.Tag, checked((uint)op.Index(body)));
                if (!result.TryGetValue(key, out var needed) || needed == null)
                    throw new InvalidOperationException($"EVALUATION_FAILED: Missing evaluation for {op.Label}.");
                if (op.Units != null)
                {
                    if (needed.Memory > op.Units.Memory || needed.Steps > op.Units.Steps)
                        throw new InvalidOperationException($"EXUNITS_TOO_LOW for {op.Label}: needed {needed}, given {op.Units}.");
                    continue;
                }
                if (budgets.TryGetValue(op, out var prior))
                {
                    if (needed.Memory <= prior.Memory && needed.Steps <= prior.Steps) continue;
                    needed = new ExUnits(Math.Max(needed.Memory, prior.Memory), Math.Max(needed.Steps, prior.Steps));
                }
                settled = false;
                budgets[op] = needed;
            }
            return settled;
        }

        private TransactionWitnessSet Bind(TransactionBody body, Dictionary<TransactionInput, TransactionOutput> resolved,
            Dictionary<Operation, ExUnits> budgets, ExUnits limit)
        {
            if (operations.Count == 0) return scriptWitnesses;
            if (scriptWitnesses.Redeemers != null) throw new InvalidOperationException("Use either paired or indexed redeemers.");
            var entries = new Dictionary<RedeemerKey, Redeemer>();
            foreach (var op in operations)
            {
                var index = op.Index(body);
                if (op.Input != null)
                {
                    var bytes = resolved[op.Input].Address.ToArray();
                    if ((bytes[0] >> 4) is not (1 or 3 or 5 or 7) || new Bytes(bytes.Skip(1).Take(28).ToArray()) != op.Script.Hash())
                        throw new InvalidOperationException($"Wrong script for {op.Label}.");
                }
                entries.Add(new RedeemerKey(op.Tag, checked((uint)index)), new Redeemer(op.Data,
                    op.Units ?? (budgets.TryGetValue(op, out var budget) ? budget : new ExUnits(0, 0))));
            }
            if (entries.Values.Sum(r => (decimal)r.ExUnits.Memory) > limit.Memory ||
                entries.Values.Sum(r => (decimal)r.ExUnits.Steps) > limit.Steps)
                throw new InvalidOperationException("EXUNITS_EXCEEDED");
            var referenced = new HashSet<Bytes>();
            if (body.ReferenceInputs != null)
                foreach (var reference in body.ReferenceInputs)
                {
                    if (!resolved.TryGetValue(reference.Value, out var output))
                        throw new ArgumentException($"Missing resolved reference {reference.Value}.");
                    if (output.ScriptRef?.Script is PlutusScript script) referenced.Add(script.Hash());
                }
            var inline = (scriptWitnesses.PlutusScripts ?? Array.Empty<PlutusScript>())
                .Concat(operations.Select(op => op.Script).Where(s => !referenced.Contains(s.Hash())))
                .Distinct().ToArray();
            return scriptWitnesses with
            {
                PlutusScripts = inline.Length == 0 ? null : inline,
                Redeemers = new Redeemers(entries.OrderBy(x => x.Key.Tag).ThenBy(x => x.Key.Index))
            };
        }
    }
}