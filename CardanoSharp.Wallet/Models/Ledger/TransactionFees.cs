using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record FeeParameters(ulong PerByte, ulong Fixed, ExUnitPrices Execution, NonnegativeInterval ReferenceScriptPrice)
    {
        public ExUnitPrices Execution { get; } = Execution ?? throw new ArgumentNullException(nameof(Execution));
        public NonnegativeInterval ReferenceScriptPrice { get; } = ReferenceScriptPrice ?? throw new ArgumentNullException(nameof(ReferenceScriptPrice));
    }

    public sealed record Utxo(TransactionInput Input, TransactionOutput Output)
    {
        public TransactionInput Input { get; } = Input ?? throw new ArgumentNullException(nameof(Input));
        public TransactionOutput Output { get; } = Output ?? throw new ArgumentNullException(nameof(Output));
    }

    public static class TransactionFees
    {
        public static int FeeSize(this Transaction transaction) =>
            checked(1 + transaction.Body.ToBytes().Length + transaction.WitnessSet.ToBytes().Length +
                (transaction.AuxiliaryData?.ToBytes().Length ?? 1));

        public static ulong MinimumFeeWithoutReferenceScripts(this Transaction transaction, FeeParameters fees)
        {
            var units = transaction.WitnessSet.Value.Redeemers?.Entries.Select(entry => entry.Value.ExUnits);
            return checked(fees.Fixed + fees.PerByte * (ulong)transaction.FeeSize() +
                (units == null ? 0 : fees.Execution.ExecutionFee(units)));
        }

        public static ulong MinimumFee(this Transaction transaction, FeeParameters fees, IEnumerable<Utxo> resolved) =>
            transaction.MinimumFee(fees, Index(resolved));

        internal static ulong MinimumFee(this Transaction transaction, FeeParameters fees,
            IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved)
        {
            var body = transaction.Body.Value;
            var inputs = new HashSet<TransactionInput>(body.Inputs.Select(x => x.Value));
            if (body.ReferenceInputs != null) inputs.UnionWith(body.ReferenceInputs.Select(x => x.Value));

            int bytes = 0;
            foreach (var input in inputs)
            {
                if (!resolved.TryGetValue(input, out var output))
                    throw new ArgumentException($"Missing resolved output {input.TransactionId}#{input.Index}.", nameof(resolved));
                bytes = checked(bytes + (output.ScriptRef?.Script.HashedBytes().Length ?? 0));
            }
            return checked(transaction.MinimumFeeWithoutReferenceScripts(fees) + fees.ReferenceScriptPrice.ReferenceScriptFee(bytes));
        }

        internal static Dictionary<TransactionInput, TransactionOutput> Index(IEnumerable<Utxo> resolved)
        {
            if (resolved == null) throw new ArgumentNullException(nameof(resolved));
            var outputs = new Dictionary<TransactionInput, TransactionOutput>();
            foreach (var utxo in resolved)
            {
                if (utxo == null) throw new ArgumentException("Expected a resolved UTxO.", nameof(resolved));
                if (outputs.TryGetValue(utxo.Input, out var prior) &&
                    (prior != utxo.Output || !prior.ToRaw().ToBytes().SequenceEqual(utxo.Output.ToRaw().ToBytes())))
                    throw new ArgumentException($"Conflicting outputs for {utxo.Input}.", nameof(resolved));
                outputs[utxo.Input] = utxo.Output;
            }
            return outputs;
        }

        public static ulong ReferenceScriptFee(this NonnegativeInterval price, int bytes)
        {
            const int tier = 25600;
            if (bytes < 0 || bytes > 200 * 1024) throw new ArgumentOutOfRangeException(nameof(bytes));
            BigInteger numerator = 0, denominator = price.Denominator, rate = price.Numerator;
            while (bytes > 0)
            {
                numerator += Math.Min(bytes, tier) * rate;
                bytes -= tier;
                if (bytes <= 0) break;
                numerator *= 5;
                denominator *= 5;
                rate *= 6;
            }
            return (ulong)(numerator / denominator);
        }

        public static ulong ExecutionFee(this ExUnitPrices prices, IEnumerable<ExUnits> units)
        {
            BigInteger memory = 0, steps = 0;
            foreach (var budget in units)
            {
                memory += budget.Memory;
                steps += budget.Steps;
            }

            var m = prices.MemoryPrice;
            var s = prices.StepPrice;
            var denominator = (BigInteger)m.Denominator * s.Denominator;
            var numerator = memory * m.Numerator * s.Denominator + steps * s.Numerator * m.Denominator;
            return (ulong)((numerator + denominator - 1) / denominator);
        }
    }
}
