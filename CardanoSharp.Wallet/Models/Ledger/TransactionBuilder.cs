using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Addresses;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed class TransactionBuilder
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

        public Transaction Complete(CompletionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (inputs.Count == 0) throw new InvalidOperationException("Supply an explicit input.");
            if (change.Length == 0) throw new InvalidOperationException("Supply a change address.");
            var changeNetwork = DestinationNetwork(change);
            var resolved = TransactionFees.Index(context.Resolved);
            var draft = new TransactionBody(inputs, outputs, 0, ttl)
            {
                ReferenceInputs = references.Count == 0 ? null : references,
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
            if (scriptWitnesses.Redeemers != null || scriptWitnesses.PlutusData?.Count > 0)
                draft = draft with { ScriptDataHash = TransactionScriptData.Calculate(draft, scriptWitnesses, p.CostModels, resolved) };
            var witnesses = EstimateWitnesses(draft, resolved, p.MaxTxSize);
            ulong available = 0;
            foreach (var input in draft.Inputs)
                available = checked(available + resolved[input.Value].Coin);
            int? outputNetwork = draft.NetworkId;
            foreach (var output in draft.Outputs)
            {
                RequireAda(output.Value);
                var destination = DestinationNetwork(output.Value.Address);
                outputNetwork ??= destination;
                if (destination != outputNetwork)
                    throw new InvalidOperationException("Output network conflicts with the transaction network.");
                output.ValidateOutput(p.CoinsPerUtxoByte, p.MaxValueSize, p.MaxTxSize);
                if (output.Value.Coin > available) throw new InvalidOperationException("Insufficient ADA for outputs.");
                available -= output.Value.Coin;
            }
            var transaction = Balance(p, resolved, draft, witnesses, available);
            var hasChange = transaction.Body.Value.Outputs.Count > draft.Outputs.Count;
            if (hasChange && outputNetwork.HasValue && outputNetwork != changeNetwork)
                throw new InvalidOperationException("Change network conflicts with the transaction network.");
            return transaction;
        }

        private static void RequireAda(TransactionOutput output)
        {
            if (output.Amount.NonEmptyMultiAsset != null)
                throw new NotSupportedException("Completion requires ADA-only inputs and outputs.");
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

        private Transaction Balance(ProtocolParameters p, IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved,
            TransactionBody draft, KeepRaw<TransactionWitnessSet> witnesses, ulong available)
        {
            var fee = exact ?? floor;
            if (fee > available) throw new InvalidOperationException("Insufficient ADA for the requested fee.");
            var minimumChange = new TransactionOutput(change, 0).WithMinCoin(p.CoinsPerUtxoByte).Coin;
            while (fee < available && available - fee >= minimumChange)
            {
                var coin = available - fee;
                var output = new TransactionOutput(change, coin);
                var body = draft.ToBuilder();
                body.Fee = fee;
                body.Outputs.Add(output.ToRaw());
                var sized = new Transaction(body.Build(), witnesses);
                var minimum = sized.MinimumFee(p.Fees, resolved);
                if (fee >= minimum)
                {
                    output.ValidateOutput(p.CoinsPerUtxoByte, p.MaxValueSize, p.MaxTxSize);
                    return Unsigned(sized, p);
                }
                if (exact.HasValue) throw new InvalidOperationException("Fee is below the minimum.");
                fee = Math.Min(minimum, available - LargestCoinWithShorterEncoding(coin));
            }

            var withoutChange = new Transaction((draft with { Fee = available }).ToRaw(), witnesses);
            var required = Math.Max(floor, withoutChange.MinimumFee(p.Fees, resolved));
            if (available < required) throw new InvalidOperationException("Insufficient ADA for the minimum fee.");
            if ((exact.HasValue && available != exact) || (preserveDust && available > (exact ?? required)))
                throw new InvalidOperationException("Not enough ADA left for a change output.");
            return Unsigned(withoutChange, p);
        }

        private static ulong LargestCoinWithShorterEncoding(ulong coin) => coin switch
        {
            > uint.MaxValue => uint.MaxValue,
            > ushort.MaxValue => ushort.MaxValue,
            > byte.MaxValue => byte.MaxValue,
            > 23 => 23,
            _ => 0
        };

        private Transaction Unsigned(Transaction sized, ProtocolParameters parameters)
        {
            if (sized.FeeSize() > parameters.MaxTxSize)
                throw new InvalidOperationException("Signed transaction exceeds maximum transaction size.");
            return sized with { WitnessSet = scriptWitnesses.ToRaw() };
        }

        private KeepRaw<TransactionWitnessSet> EstimateWitnesses(TransactionBody body,
            IReadOnlyDictionary<TransactionInput, TransactionOutput> resolved, uint maxSize)
        {
            var keys = new HashSet<Bytes>(body.RequiredSigners ?? Array.Empty<Bytes>());
            var byron = new Dictionary<Bytes, Bytes>();
            foreach (var input in body.Inputs.Concat(body.Collateral ?? Array.Empty<KeepRaw<TransactionInput>>()).Select(x => x.Value).Distinct())
            {
                if (!resolved.TryGetValue(input, out var output))
                    throw new ArgumentException($"Missing resolved output {input.TransactionId}#{input.Index}.", nameof(resolved));
                RequireAda(output);
                var address = Address.FromBytes(output.Address.ToArray());
                if (address.ByronAttributes != null)
                    byron[output.Address] = new Bytes(address.ByronAttributes);
                else if (address.AddressType is AddressType.Base or AddressType.BaseWithScriptDelegation
                    or AddressType.BaseWithPtrDelegation or AddressType.Enterprise)
                    keys.Add(new Bytes(address.GetPublicKeyHash()));
                else if (scriptWitnesses.Redeemers != null &&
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
            return (scriptWitnesses with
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
