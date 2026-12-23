using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum CoinSelectionStrategyCIP2 { LargestFirst, RandomImprove, LargestFirstMultiAsset, RandomImproveMultiAsset }

    internal sealed class WalletSelection
    {
        private readonly Random? random;
        private readonly List<Utxo> remaining;
        private readonly Dictionary<(Bytes Policy, Bytes Name), ulong> held = new();
        private readonly Dictionary<(Bytes Policy, Bytes Name), ulong> required = new();
        private readonly TransactionBodyBuilder builder;
        private readonly Dictionary<TransactionInput, TransactionOutput> resolved;
        internal ulong Coin { get; private set; }
        internal ulong Target { get; }

        internal WalletSelection(TransactionBody draft, Dictionary<TransactionInput, TransactionOutput> resolved,
            IEnumerable<Utxo> wallet, CoinSelectionStrategyCIP2 strategy, ulong refunds, ulong deposits)
        {
            if (strategy is CoinSelectionStrategyCIP2.RandomImprove or CoinSelectionStrategyCIP2.RandomImproveMultiAsset)
                random = new Random();
            Coin = refunds;
            Target = deposits;
            this.resolved = resolved;
            builder = draft.ToBuilder();
            remaining = wallet.ToList();
            foreach (var input in draft.Inputs)
            {
                if (!resolved.TryGetValue(input.Value, out var output))
                    throw new ArgumentException($"Missing resolved output {input.Value.TransactionId}#{input.Value.Index}.", nameof(resolved));
                Credit(output.Amount);
            }
            if (draft.Withdrawals != null)
                foreach (var amount in draft.Withdrawals.Values) Coin = checked(Coin + amount);
            if (draft.Mint != null)
                foreach (var policy in draft.Mint.Entries)
                foreach (var asset in policy.Value.Entries)
                {
                    var totals = asset.Value > 0 ? held : required;
                    var key = (policy.Key, asset.Key);
                    totals.TryGetValue(key, out var prior);
                    totals[key] = checked(prior + (ulong)Math.Abs((decimal)asset.Value));
                }
            foreach (var output in draft.Outputs)
            {
                Target = checked(Target + output.Value.Coin);
                AddAssets(required, output.Value.Amount);
            }
            if (required.Count != 0 && strategy is CoinSelectionStrategyCIP2.LargestFirst or CoinSelectionStrategyCIP2.RandomImprove)
                throw new InvalidOperationException("Use a multi-asset strategy for token outputs.");
            if (random != null)
                RandomSelect(draft, strategy == CoinSelectionStrategyCIP2.RandomImprove);
            else
                SelectAssets();
        }

        internal static Value Sum(IEnumerable<Value> values)
        {
            var assets = new Dictionary<(Bytes Policy, Bytes Name), ulong>();
            ulong coin = 0;
            foreach (var value in values)
            {
                coin = checked(coin + value.Coin);
                AddAssets(assets, value);
            }
            return new Value(coin, Bundle(assets));
        }

        private static void AddAssets(Dictionary<(Bytes, Bytes), ulong> totals, Value amount)
        {
            if (amount.NonEmptyMultiAsset == null) return;
            foreach (var policy in amount.MultiAsset!.Entries)
            foreach (var asset in policy.Value.Entries)
            {
                if (asset.Value == 0) continue;
                var key = (policy.Key, asset.Key);
                totals.TryGetValue(key, out var prior);
                totals[key] = checked(prior + asset.Value);
            }
        }

        private void Credit(Value value)
        {
            Coin = checked(Coin + value.Coin);
            AddAssets(held, value);
        }

        private void Take(Utxo next)
        {
            remaining.Remove(next);
            builder.Inputs.Add(next.Input.ToRaw());
            resolved[next.Input] = next.Output;
            Credit(next.Output.Amount);
        }

        internal TransactionBody Body => builder.Build().Value;

        private static ulong AssetQuantity(Value value, (Bytes Policy, Bytes Name) key) =>
            value.MultiAsset?.Entries.TryGetValue(key.Policy, out var names) == true &&
            names.Entries.TryGetValue(key.Name, out var quantity) ? quantity : 0;

        private void RandomSelect(TransactionBody draft, bool improve)
        {
            foreach (var asset in OrderedTargets())
            {
                held.TryGetValue(asset.Key, out var initial);
                SelectBy(v => AssetQuantity(v, asset.Key), initial, false, asset.Value);
            }
            SelectBy(v => v.Coin, Coin, improve);

            void SelectBy(Func<Value, ulong> quantity, ulong available, bool optimize, ulong? assetTarget = null)
            {
                var candidates = remaining.Where(u => quantity(u.Output.Amount) > 0).ToList();
                var groups = new List<(ulong Needed, List<Utxo> Inputs)>();
                var targets = draft.Outputs.Select(o => quantity(o.Value.Amount)).ToList();
                if (assetTarget.HasValue)
                {
                    var burn = assetTarget.Value - targets.Aggregate(0UL, (sum, n) => checked(sum + n));
                    if (burn != 0) targets.Add(burn);
                }
                foreach (var needed in targets.OrderByDescending(n => n))
                {
                    var selected = new List<Utxo>();
                    while (available < needed)
                    {
                        if (candidates.Count == 0) throw new InvalidOperationException("Insufficient wallet inputs.");
                        var i = random!.Next(candidates.Count);
                        selected.Add(candidates[i]);
                        available = checked(available + quantity(candidates[i].Output.Amount));
                        candidates.RemoveAt(i);
                    }
                    available -= needed;
                    groups.Add((needed, selected));
                }
                groups.Reverse();
                foreach (var group in groups)
                foreach (var current in group.Inputs)
                {
                    if (optimize && candidates.Count > 0)
                    {
                        var i = random!.Next(candidates.Count);
                        var next = candidates[i];
                        var ideal = 2m * group.Needed;
                        if (next.Output.Coin < 3m * group.Needed &&
                            Math.Abs(ideal - next.Output.Coin) < Math.Abs(ideal - current.Output.Coin))
                        {
                            candidates[i] = current;
                            Take(next);
                            continue;
                        }
                    }
                    Take(current);
                }
            }
        }

        private IEnumerable<KeyValuePair<(Bytes Policy, Bytes Name), ulong>> OrderedTargets() =>
            required.OrderBy(x => x.Key.Policy, AssetKeyComparer.Instance)
                .ThenBy(x => x.Key.Name, AssetKeyComparer.Instance);

        private void SelectAssets()
        {
            foreach (var pair in OrderedTargets())
            {
                if (held.TryGetValue(pair.Key, out var prior) && prior >= pair.Value) continue;
                ulong Quantity(Utxo u) => AssetQuantity(u.Output.Amount, pair.Key);
                foreach (var u in remaining.Where(u => Quantity(u) > 0).OrderBy(Quantity).Reverse())
                {
                    if (held.TryGetValue(pair.Key, out var count) && count >= pair.Value) break;
                    Take(u);
                }
                if (!held.TryGetValue(pair.Key, out var total) || total < pair.Value)
                    throw new InvalidOperationException($"Insufficient asset {pair.Key.Policy}.{pair.Key.Name}.");
            }
        }

        internal void SelectCoin()
        {
            if (remaining.Count == 0) throw new InvalidOperationException("Insufficient ADA inputs for outputs and fees.");
            Take(random == null ? remaining.OrderBy(u => u.Output.Coin).Last() : remaining[random.Next(remaining.Count)]);
        }

        internal bool RetryChange()
        {
            if (remaining.Count == 0) return false;
            Take(remaining.OrderBy(u => u.Output.Amount.NonEmptyMultiAsset?.Entries.Count ?? 0).First());
            return true;
        }

        internal MultiAsset? Surplus()
        {
            var change = new Dictionary<(Bytes Policy, Bytes Name), ulong>(held);
            foreach (var asset in required) change[asset.Key] -= asset.Value;
            return Bundle(change);
        }

        private static MultiAsset? Bundle(Dictionary<(Bytes Policy, Bytes Name), ulong> change)
        {
            var policies = change.Where(x => x.Value > 0).GroupBy(x => x.Key.Policy)
                .ToDictionary(g => g.Key, g => new Assets(g.ToDictionary(x => x.Key.Name, x => x.Value)));
            return policies.Count == 0 ? null : new MultiAsset(policies);
        }
    }
}
