using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Addresses;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed partial class TransactionBuilder
    {
        private readonly List<KeepRaw<TransactionInput>> inputs = new();
        private readonly List<KeepRaw<TransactionOutput>> outputs = new();
        private readonly List<KeepRaw<TransactionInput>> collateral = new();
        private readonly List<Bytes> signers = new();
        private readonly List<KeepRaw<TransactionInput>> references = new();
        private TransactionWitnessSet scriptWitnesses = new();
        private byte? network;
        private ulong? start;
        private ulong? ttl;
        private int extra;
        private Bytes change;
        private ulong? exact;
        private ulong floor;
        private bool preserveDust;
        private bool preferPure;
        private PlutusData? changeDatum;
        private Bytes? changeHash;
        private ScriptRef? changeScript;
        private CoinSelectionStrategyCIP2 strategy = CoinSelectionStrategyCIP2.LargestFirstMultiAsset;
        private Func<Utxo, bool> walletFilter = _ => true;

        public TransactionBuilder SetCoinSelectionStrategy(CoinSelectionStrategyCIP2 value)
        {
            if (!Enum.IsDefined(typeof(CoinSelectionStrategyCIP2), value)) throw new ArgumentOutOfRangeException(nameof(value));
            strategy = value;
            return this;
        }

        public TransactionBuilder FilterWallet(Func<Utxo, bool> filter)
        {
            walletFilter = filter ?? throw new ArgumentNullException(nameof(filter));
            return this;
        }

        public TransactionBuilder PreferPureChange(bool enabled = true) { preferPure = enabled; return this; }
        public TransactionBuilder SetChangeDatum(PlutusData datum) { changeDatum = datum; changeHash = null; return this; }
        public TransactionBuilder SetChangeDatumHash(Bytes hash) { changeHash = hash; changeDatum = null; return this; }
        public TransactionBuilder SetChangeScriptRef(ScriptRef script) { changeScript = script; return this; }

        public TransactionBuilder AddInput(TransactionInput input) { inputs.Add(input.ToRaw()); return this; }
        public TransactionBuilder AddOutput(TransactionOutput output) => AddOutput(output.ToRaw());
        public TransactionBuilder AddOutput(KeepRaw<TransactionOutput> output) { outputs.Add(output); return this; }
        public TransactionBuilder SetChangeAddress(Bytes address) { change = address; return this; }
        public TransactionBuilder SetFee(ulong fee) { exact = fee; floor = 0; return this; }
        public TransactionBuilder SetMinFee(ulong fee) { floor = fee; exact = null; return this; }
        public TransactionBuilder DoNotBurnExtraChange(bool enabled = true) { preserveDust = enabled; return this; }
        public TransactionBuilder AddCollateral(TransactionInput input) { collateral.Add(input.ToRaw()); return this; }
        public TransactionBuilder AddRequiredSigner(Bytes hash) { signers.Add(hash); return this; }
        public TransactionBuilder SetNetworkId(byte id) { network = id; return this; }
        public TransactionBuilder SetValidityIntervalStart(ulong slot) { start = slot; return this; }
        public TransactionBuilder SetTtl(ulong slot) { ttl = slot; return this; }

        public TransactionBuilder AddReferenceInput(TransactionInput input) { references.Add(input.ToRaw()); return this; }

        public TransactionBuilder SetScriptWitnesses(TransactionWitnessSet witnesses)
        {
            if (witnesses == null) throw new ArgumentNullException(nameof(witnesses));
            if (witnesses.VKeyWitnesses?.Count > 0 || witnesses.BootstrapWitnesses?.Count > 0)
                throw new ArgumentException("Sign after completion.", nameof(witnesses));
            scriptWitnesses = witnesses;
            return this;
        }

        public TransactionBuilder WithExtraSigners(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            extra = count;
            return this;
        }

        public Transaction Complete(CompletionContext context) =>
            context?.Evaluator == null ? CompleteAsync(context!).GetAwaiter().GetResult()
                : Task.Run(() => CompleteAsync(context)).GetAwaiter().GetResult();

        public async Task<Transaction> CompleteAsync(CompletionContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (change.Length == 0) throw new InvalidOperationException("Supply a change address.");
            var changeNetwork = DestinationNetwork(change);
            var resolved = TransactionFees.Index(context.Resolved);
            var balances = new CertificateBalances(context);
            var certificates = certificateRequests.Select(request => balances.Apply(request(balances))).ToArray();
            var draft = new TransactionBody(inputs, outputs, 0, ttl)
            {
                Mint = mint.Count == 0 ? null : new Mint(mint),
                Withdrawals = withdrawals.Count == 0 ? null : withdrawals,
                ReferenceInputs = references.Count == 0 ? null : references,
                Certificates = certificates.Length == 0 ? null : certificates,
                Collateral = collateral.Count == 0 ? null : collateral,
                RequiredSigners = signers.Count == 0 ? null : signers,
                NetworkId = network,
                ValidityIntervalStart = start
            };
            if (draft.ReferenceInputs != null &&
                draft.Inputs.Select(x => x.Value).Intersect(draft.ReferenceInputs.Select(x => x.Value)).Any())
                throw new InvalidOperationException("A spending input cannot also be a reference input.");
            var p = context.Parameters;
            if (draft.Collateral?.Count > p.MaxCollateralInputs)
                throw new InvalidOperationException($"Protocol allows at most {p.MaxCollateralInputs} collateral inputs.");

            int? outputNetwork = draft.NetworkId;
            foreach (var output in draft.Outputs)
            {
                var destination = DestinationNetwork(output.Value.Address);
                outputNetwork ??= destination;
                if (destination != outputNetwork)
                    throw new InvalidOperationException("Output network conflicts with the transaction network.");
                output.ValidateOutput(p.CoinsPerUtxoByte, p.MaxValueSize, p.MaxTxSize);
            }
            if (context.Evaluator == null && operations.Any(op => op.Units == null))
                throw new InvalidOperationException("MISSING_EVALUATOR");
            var reserved = new HashSet<TransactionInput>(inputs.Concat(references).Concat(collateral).Select(i => i.Value));
            var wallet = (context.Wallet ?? Array.Empty<Utxo>())
                .Where(u => !reserved.Contains(u.Input) && (operations.Count == 0 || IsPaymentKey(u.Output)))
                .Where(walletFilter).ToArray();
            var selection = new WalletSelection(draft, resolved, wallet, strategy, balances.Refunds, balances.Deposits);
            var budgets = new Dictionary<Operation, ExUnits>();
            for (var round = 0; round < 5; round++)
            {
                var tx = CompleteRound(selection, resolved, wallet, p, outputNetwork, changeNetwork, budgets);
                if (context.Evaluator == null || operations.Count == 0) return tx;
                var current = tx.Body.Value;
                var needed = current.Inputs.Concat(current.ReferenceInputs ?? Array.Empty<KeepRaw<TransactionInput>>())
                    .Concat(current.Collateral ?? Array.Empty<KeepRaw<TransactionInput>>())
                    .Select(i => i.Value).Distinct().Select(i => new Utxo(i, resolved[i])).ToArray();
                var result = await context.Evaluator.EvaluateAsync(tx, needed, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (ApplyEvaluation(current, result, budgets)) return tx;
            }
            throw new InvalidOperationException("EVALUATION_NOT_CONVERGED");
        }

        private Transaction CompleteRound(WalletSelection selection, Dictionary<TransactionInput, TransactionOutput> resolved,
            Utxo[] wallet, ProtocolParameters p, int? outputNetwork, int changeNetwork, Dictionary<Operation, ExUnits> budgets)
        {
            TransactionBody draft;
            Transaction? transaction;
            var collateralFee = exact ?? Math.Max(floor, p.Fees.Fixed);
            TransactionWitnessSet bound;
            var attempts = 0;
            while (true)
            {
                draft = selection.Body;
                if (draft.Collateral != null || operations.Count != 0 || collateralAddress != null || collateralTotal.HasValue)
                    draft = WithCollateral(draft, p, resolved, collateralFee, wallet, outputNetwork ?? changeNetwork);
                bound = Bind(draft, resolved, budgets, p.MaxTxExUnits);
                if (overrideHash) draft = draft with { ScriptDataHash = scriptHash };
                else if (bound.Redeemers != null || bound.PlutusData?.Count > 0)
                    draft = draft with { ScriptDataHash = TransactionScriptData.Calculate(draft, bound, p.CostModels, resolved) };
                var witnesses = EstimateWitnesses(draft, resolved, p.MaxTxSize, bound);
                var minimum = exact ?? floor;
                while (true)
                {
                    var required = new Transaction((draft with { Fee = minimum }).ToRaw(), witnesses)
                        .MinimumFee(p.Fees, resolved);
                    if (minimum >= required) break;
                    if (exact.HasValue) throw new InvalidOperationException("Fee is below the minimum.");
                    minimum = required;
                }
                if (draft.Inputs.Count == 0 || selection.Coin < checked(selection.Target + minimum))
                {
                    selection.SelectCoin();
                    continue;
                }
                transaction = Balance(p, resolved, draft, witnesses, selection.Coin - selection.Target, selection.Surplus(), minimum);
                if (transaction != null)
                {
                    if (draft.Collateral == null || collateralFee == transaction.Body.Value.Fee) break;
                    if (++attempts > 16) throw new InvalidOperationException("Collateral fee did not settle.");
                    collateralFee = transaction.Body.Value.Fee;
                    continue;
                }
                if (!selection.RetryChange()) throw new InvalidOperationException("Insufficient ADA for change and fee.");
            }
            var hasChange = transaction.Body.Value.Outputs.Count > draft.Outputs.Count;
            if (hasChange && outputNetwork.HasValue && outputNetwork != changeNetwork)
                throw new InvalidOperationException("Change network conflicts with the transaction network.");
            return transaction with { WitnessSet = bound.ToRaw() };
        }

        private static int DestinationNetwork(Bytes bytes)
        {
            var address = Address.FromBytes(bytes.ToArray());
            if (address.AddressType is AddressType.Stake or AddressType.ScriptStake)
                throw new ArgumentException("Expected a payment address.", nameof(bytes));
            if (address.NetworkId is not (0 or 1))
                throw new InvalidOperationException("Expected a mainnet or testnet network ID.");
            return address.NetworkId;
        }

        private TransactionOutput ChangeOutput(ulong coin, MultiAsset? assets) =>
            new(change, new Value(coin, assets), changeHash, changeDatum, changeScript);

        private Transaction? Balance(ProtocolParameters p, IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved,
            TransactionBody draft, KeepRaw<TransactionWitnessSet> witnesses, ulong available, MultiAsset? assets,
            ulong fee)
        {
            var bundles = SplitChange(assets, available - fee, p);
            Transaction? TryAllocation(bool pure)
            {
                var result = Allocate(p, resolved, draft, witnesses, available, bundles, fee, pure, true);
                if (result != null || bundles.Count <= (pure ? 0 : 1)) return result;
                return Allocate(p, resolved, draft, witnesses, available, bundles, fee, pure, false);
            }

            if (assets == null) return TryAllocation(false);
            return TryAllocation(preferPure) ?? TryAllocation(!preferPure);
        }

        private Transaction? Allocate(ProtocolParameters p, IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved,
            TransactionBody draft, KeepRaw<TransactionWitnessSet> witnesses, ulong available,
            IReadOnlyList<MultiAsset> bundles, ulong fee, bool pure, bool useReserve)
        {
            var parts = new List<TransactionOutput>();
            for (var i = 0; i < bundles.Count - (pure ? 0 : 1); i++)
            {
                var part = ChangeOutput(0, bundles[i]).WithMinCoin(p.CoinsPerUtxoByte);
                if (useReserve)
                {
                    // Preserve CSL's base-address allocation when it fits the actual budget and value limit.
                    var estimate = new TransactionOutput(new Bytes(new byte[57]), new Value(available, bundles[i]),
                        changeHash, changeDatum, changeScript);
                    var reserve = checked((160UL + (ulong)estimate.ToRaw().ToBytes().Length) * p.CoinsPerUtxoByte);
                    if (reserve > part.Coin && Fits(reserve, bundles[i], p.MaxValueSize))
                        part = ChangeOutput(reserve, bundles[i]);
                }
                if (part.Coin > available) return null;
                parts.Add(part);
                available -= part.Coin;
            }
            var last = pure ? null : bundles.LastOrDefault();
            parts.Add(ChangeOutput(0, last).WithMinCoin(p.CoinsPerUtxoByte));
            var minimumChange = parts[parts.Count - 1].Coin;
            while (fee <= available && available - fee >= minimumChange && (last != null || available > fee))
            {
                var body = draft.ToBuilder();
                body.Fee = fee;
                var surplus = available - fee - minimumChange;
                var (unallocated, nextWidth) = AddChange(body, parts, surplus, p.MaxValueSize);
                var sized = new Transaction(body.Build(), witnesses);
                var minimum = sized.MinimumFee(p.Fees, resolved);
                if (fee >= minimum)
                {
                    if (unallocated != 0) return null;
                    if (pure && ((preferPure && surplus == 0) || sized.FeeSize() > p.MaxTxSize)) return null;
                    foreach (var output in body.Outputs.Skip(draft.Outputs.Count))
                        output.ValidateOutput(p.CoinsPerUtxoByte, p.MaxValueSize, p.MaxTxSize);
                    return CheckSize(sized, p);
                }
                if (exact.HasValue && (pure || (useReserve && parts.Count > 1))) return null;
                if (exact.HasValue) throw new InvalidOperationException("Fee is below the minimum.");
                if (nextWidth == 0) break;
                fee = Math.Min(minimum, fee + nextWidth);
            }

            if (pure || last != null) return null;
            var withoutChange = new Transaction((draft with { Fee = available }).ToRaw(), witnesses);
            var required = Math.Max(floor, withoutChange.MinimumFee(p.Fees, resolved));
            if (available < required || (exact.HasValue && available != exact) ||
                (preserveDust && available > (exact ?? required))) return null;
            return CheckSize(withoutChange, p);
        }

        private (ulong Unallocated, ulong NextWidth) AddChange(TransactionBodyBuilder body,
            IReadOnlyList<TransactionOutput> parts, ulong surplus, uint maxValueSize)
        {
            var changeOutputs = new TransactionOutput[parts.Count];
            ulong untilShorter = 0;
            // Fill the last output first, carrying only what exceeds its CBOR width into earlier bundles.
            for (var i = parts.Count - 1; i >= 0; i--)
            {
                var part = parts[i];
                var assets = part.Amount.NonEmptyMultiAsset;
                var desired = checked(part.Coin + surplus);
                var coin = assets == null ? desired : MaxFittingCoin(desired, assets, maxValueSize);
                changeOutputs[i] = coin == part.Coin ? part : ChangeOutput(coin, assets);
                surplus = desired - coin;
                if (coin > part.Coin)
                    untilShorter = coin - Math.Max(part.Coin, LargestCoinWithShorterEncoding(coin));
            }
            foreach (var output in changeOutputs) body.Outputs.Add(output.ToRaw());
            return (surplus, surplus + untilShorter);
        }

        private static ulong MaxFittingCoin(ulong coin, MultiAsset assets, uint limit)
        {
            while (!Fits(coin, assets, limit))
            {
                if (coin == 0) throw new InvalidOperationException("Asset exceeds maximum change value size.");
                coin = LargestCoinWithShorterEncoding(coin);
            }
            return coin;
        }

        private static bool Fits(ulong coin, MultiAsset assets, uint limit)
        {
            var writer = new System.Formats.Cbor.CborWriter();
            ValueCodec.Instance.Write(writer, new Value(coin, assets));
            return writer.Encode().Length <= limit;
        }

        private List<MultiAsset> SplitChange(MultiAsset? assets, ulong upperBound, ProtocolParameters p)
        {
            var result = new List<MultiAsset>();
            if (assets == null) return result;
            var group = new Dictionary<Bytes, Dictionary<Bytes, ulong>>();
            MultiAsset Bundle() => new(group.ToDictionary(x => x.Key, x => new Assets(x.Value)));
            bool CanPack()
            {
                var bundle = Bundle();
                if (Fits(upperBound, bundle, p.MaxValueSize)) return true;
                var minimum = ChangeOutput(0, bundle).WithMinCoin(p.CoinsPerUtxoByte);
                return Fits(minimum.Coin, bundle, p.MaxValueSize);
            }
            foreach (var policy in assets.Entries)
            foreach (var token in policy.Value.Entries)
            {
                if (!group.TryGetValue(policy.Key, out var names)) group[policy.Key] = names = new();
                names.Add(token.Key, token.Value);
                if (CanPack()) continue;
                names.Remove(token.Key);
                if (names.Count == 0) group.Remove(policy.Key);
                if (group.Count != 0) result.Add(Bundle());
                group.Clear();
                group[policy.Key] = new Dictionary<Bytes, ulong> { [token.Key] = token.Value };
                if (!CanPack()) throw new InvalidOperationException("Asset exceeds maximum change value size.");
            }
            result.Add(Bundle());
            return result;
        }

        private static ulong LargestCoinWithShorterEncoding(ulong coin) => coin switch
        {
            > uint.MaxValue => uint.MaxValue,
            > ushort.MaxValue => ushort.MaxValue,
            > byte.MaxValue => byte.MaxValue,
            > 23 => 23,
            _ => 0
        };

        private static Transaction CheckSize(Transaction sized, ProtocolParameters parameters)
        {
            if (sized.FeeSize() > parameters.MaxTxSize)
                throw new InvalidOperationException("Signed transaction exceeds maximum transaction size.");
            return sized;
        }

        private KeepRaw<TransactionWitnessSet> EstimateWitnesses(TransactionBody body,
            IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved, uint maxSize, TransactionWitnessSet bound)
        {
            var keys = new HashSet<Bytes>(body.RequiredSigners ?? Array.Empty<Bytes>());
            foreach (var cert in body.Certificates ?? Array.Empty<KeepRaw<Certificate>>())
                CertificateBalances.AddKeys(cert.Value, keys);
            var byron = new Dictionary<Bytes, Bytes>();
            foreach (var input in body.Inputs.Concat(body.Collateral ?? Array.Empty<KeepRaw<TransactionInput>>()).Select(x => x.Value).Distinct())
            {
                if (!resolved.TryGetValue(input, out var output))
                    throw new ArgumentException($"Missing resolved output {input.TransactionId}#{input.Index}.", nameof(resolved));
                var address = Address.FromBytes(output.Address.ToArray());
                if (address.ByronAttributes != null)
                    byron[output.Address] = new Bytes(address.ByronAttributes);
                else if (address.AddressType is AddressType.Base or AddressType.BaseWithScriptDelegation
                    or AddressType.BaseWithPtrDelegation or AddressType.Enterprise)
                    keys.Add(new Bytes(address.GetPublicKeyHash()));
                else if (bound.Redeemers != null &&
                    address.AddressType is AddressType.Script or AddressType.ScriptWithScriptDelegation
                        or AddressType.ScriptWithPtrDelegation or AddressType.EnterpriseScript &&
                    body.Collateral?.Any(x => x.Value == input) != true)
                    continue;
                else throw new ArgumentException("Input needs a payment key address.", nameof(resolved));
            }

            const int vkeyWitnessSize = 1 + 2 + 32 + 2 + 64;
            if ((long)keys.Count + extra > maxSize / vkeyWitnessSize)
                throw new InvalidOperationException("Witnesses exceed maximum transaction size.");
            var count = keys.Count + extra;
            var signature = new Bytes(new byte[64]);
            var chainCode = new Bytes(new byte[32]);
            return (bound with
            {
                VKeyWitnesses = count == 0 ? null : Enumerable.Range(0, count)
                    .Select(i => new VKeyWitness(FakeKey(i), signature)).ToArray(),
                BootstrapWitnesses = byron.Count == 0 ? null : byron.Values
                    .Select((attrs, i) => new BootstrapWitness(FakeKey(i), signature, chainCode, attrs)).ToArray()
            }).ToRaw();
        }

        private static Bytes FakeKey(int index)
        {
            var key = new byte[32];
            BitConverter.GetBytes(index).CopyTo(key, 0);
            return new Bytes(key);
        }
    }
}
