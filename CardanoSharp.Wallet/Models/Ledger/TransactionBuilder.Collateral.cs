using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed partial class TransactionBuilder
    {
        private ulong? collateralTotal;
        private Bytes? collateralAddress;

        public TransactionBuilder SetTotalCollateral(ulong total) { collateralTotal = total; return this; }
        public TransactionBuilder SetCollateralReturnAddress(Bytes address) { collateralAddress = address; return this; }

        private static bool IsPaymentKey(TransactionOutput output) => (output.Address.ToArray()[0] >> 4) is 0 or 2 or 4 or 6;

        private TransactionBody WithCollateral(TransactionBody draft, ProtocolParameters p,
            Dictionary<TransactionInput, TransactionOutput> resolved, ulong fee, Utxo[] wallet, int outputNetwork)
        {
            var address = collateralAddress ?? change;
            if (DestinationNetwork(address) != outputNetwork)
                throw new InvalidOperationException("Collateral return network mismatch.");
            var product = fee * (decimal)p.CollateralPercentage / 100;
            var total = collateralTotal ?? checked((ulong)decimal.Floor(product) + 1);
            if (total < product) throw new InvalidOperationException("Insufficient total collateral.");
            if (draft.Collateral == null)
            {
                if (p.MaxCollateralInputs == 0) throw new InvalidOperationException("INSUFFICIENT_COLLATERAL");
                var candidates = wallet.Where(u => IsPaymentKey(u.Output) && u.Output.ScriptRef == null &&
                    u.Output.Amount.NonEmptyMultiAsset == null).OrderBy(u => u.Output.Coin).ToList();
                var minimum = new TransactionOutput(address, 0).WithMinCoin(p.CoinsPerUtxoByte).Coin;
                bool Covers(ulong coin) => coin == total || (coin > total && coin - total >= minimum);
                var single = candidates.FirstOrDefault(u => Covers(u.Output.Coin));
                var chosen = new List<Utxo>();
                ulong sum = 0;
                foreach (var u in single == null ? candidates.AsEnumerable().Reverse() : new[] { single })
                {
                    chosen.Add(u);
                    sum = checked(sum + u.Output.Coin);
                    if (Covers(sum) || chosen.Count == p.MaxCollateralInputs) break;
                }
                if (!Covers(sum)) throw new InvalidOperationException("INSUFFICIENT_COLLATERAL");
                foreach (var u in chosen) resolved[u.Input] = u.Output;
                draft = draft with { Collateral = chosen.Select(u => u.Input.ToRaw()).ToArray() };
            }
            foreach (var input in draft.Collateral)
                if (!resolved.TryGetValue(input.Value, out var outputHeld) || !IsPaymentKey(outputHeld))
                    throw new ArgumentException("Collateral requires a resolved key-locked output.");
            var held = WalletSelection.Sum(draft.Collateral.Select(i => resolved[i.Value].Amount));
            if (held.Coin < total) throw new InvalidOperationException("Insufficient collateral.");
            var assets = held.NonEmptyMultiAsset;
            var output = held.Coin == total && assets == null ? null :
                new TransactionOutput(address, new Value(held.Coin - total, assets));
            output?.ValidateOutput(p.CoinsPerUtxoByte, p.MaxValueSize, p.MaxTxSize);
            return draft with { TotalCollateral = total, CollateralReturn = output?.ToRaw() };
        }
    }
}