using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public partial class CompletionTests
{
    private static Utxo Security(byte id, ulong coin, MultiAsset assets = null) =>
        new(new TransactionInput(Repeat(id, 32), 0), new TransactionOutput(Change, new Value(coin, assets)));

    [Fact]
    public void CollateralExactMultipleAddsOne()
    {
        var assets = new MultiAsset(new Dictionary<Bytes, Assets>
            { [Repeat(4, 28)] = new(new Dictionary<Bytes, ulong> { [Repeat(1, 1)] = 12 }) });
        var held = Security(2, 5_000_000, assets);
        var tx = Payment().AddCollateral(held.Input).SetFee(200_000)
            .Complete(new CompletionContext(Parameters, Context.Resolved.Append(held)));
        Assert.Equal(300_001UL, tx.Body.Value.TotalCollateral);
        Assert.Equal(4_699_999UL, tx.Body.Value.CollateralReturn.Value.Coin);
        Assert.Equal(assets, tx.Body.Value.CollateralReturn.Value.Amount.MultiAsset);
        Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
    }

    [Fact]
    public void ExplicitCollateralValidatesTotalAndReturnWithoutChangingTheBuilder()
    {
        var held = Security(2, 2_000_000);
        var ctx = new CompletionContext(Parameters, Context.Resolved.Append(held));
        var builder = Payment().SetFee(200_000).AddCollateral(held.Input).SetCollateralReturnAddress(AddressAt(0));
        Assert.Throws<InvalidOperationException>(() => builder.SetTotalCollateral(299_999).Complete(ctx));
        Assert.Throws<InvalidOperationException>(() => builder.SetTotalCollateral(2_000_001).Complete(ctx));
        Assert.Throws<ArgumentException>(() => builder.SetTotalCollateral(1_030_251).Complete(ctx));
        var minimum = builder.SetTotalCollateral(1_030_250).Complete(ctx).Body.Value.CollateralReturn.Value;
        Assert.Equal(969_750UL, minimum.Coin);
        Assert.Equal(AddressAt(0), minimum.Address);
        Assert.Null(builder.SetTotalCollateral(2_000_000).Complete(ctx).Body.Value.CollateralReturn);
    }

    private static readonly PlutusScript Validator = PlutusScript.FromRawBytes(Language.PlutusV3,
        Convert.FromHexString("58340101002332259800a518a4d153300249011856616c696461746f722072657475726e65642066616c736500136564004ae715cd01"));
    private static Bytes ScriptAddress(byte header, PlutusScript script) =>
        new(new[] { header }.Concat(script.Hash().ToArray()).ToArray());
    private static Utxo Locked(byte n, ulong coin = 10_000_000) =>
        new(new TransactionInput(Repeat((byte)(0xf0 + n), 32), 0),
            new TransactionOutput(ScriptAddress(0x70, Validator), new Value(coin), inlineDatum: PlutusData.Constr(0)));
    private static readonly ExUnits Budget = new(6000, 8000);
    private static TransactionBuilder Spend(byte n, ExUnits units) => new TransactionBuilder().SetChangeAddress(Change)
        .Spend(Locked(n).Input, Validator, PlutusData.Constr(0, PlutusData.Integer(n)), units, $"spend {n}");

    [Fact]
    public void PickerFiltersOnceAndReindexesExplicitSpendAfterFunding()
    {
        var seen = new HashSet<TransactionInput>();
        var allowed = Security(3, 5_000_000);
        var large = Security(4, 10_000_000);
        var ctx = new CompletionContext(Parameters, new[] { Locked(1) },
            new[] { Security(2, 3_000_000), large, allowed });
        var builder = Spend(1, Budget).AddOutput(new TransactionOutput(Change, 12_000_000))
            .FilterWallet(u => { Assert.True(seen.Add(u.Input)); return u.Input != Security(2, 0).Input; });
        var tx = builder.Complete(ctx);
        Assert.Equal(3, seen.Count);
        Assert.Equal(allowed.Input, Assert.Single(tx.Body.Value.Collateral).Value);
        Assert.Equal(Budget, tx.WitnessSet.Value.Redeemers[new RedeemerKey(RedeemerTag.Spend, 1)].ExUnits);
        Assert.Equal(tx.CalculateScriptDataHash(ctx), tx.Body.Value.ScriptDataHash);
        Assert.Null(tx.Body.Value.RequiredSigners);
        Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
    }

    [Fact]
    public void MintAndRewardBindSortedOperationsAndBalanceTokensAndWithdrawals()
    {
        var other = PlutusScript.FromRawBytes(Language.PlutusV3, new byte[] { 2 });
        var scripts = new[] { Validator, other }.OrderBy(s => s.Hash().ToString(), StringComparer.Ordinal).ToArray();
        var builder = Payment();
        for (var i = 1; i >= 0; i--)
        {
            var mint = new MintAssets(new Dictionary<Bytes, long> { [Repeat(1, 1)] = i + 1 });
            builder.Mint(scripts[i], mint, PlutusData.Integer(i), Budget)
                .Withdraw(ScriptAddress(0xf0, scripts[i]), 500_000, scripts[i], PlutusData.Integer(i + 2), Budget);
        }
        var ctx = new CompletionContext(Parameters, Context.Resolved, new[] { Security(3, 5_000_000) });
        var tx = builder.Complete(ctx);
        var body = tx.Body.Value;
        Assert.Equal(11_000_000UL, body.Fee + body.Outputs.Single().Value.Coin);
        Assert.Equal(2UL, body.Outputs.Single().Value.Amount.MultiAsset.Entries[scripts[1].Hash()].Entries.Single().Value);
        Assert.Equal(new[] { 0, 1, 2, 3 }.Select(n => PlutusData.Integer(n)),
            tx.WitnessSet.Value.Redeemers.Entries.Select(x => x.Value.Data));
        Assert.Equal(tx.CalculateScriptDataHash(ctx), body.ScriptDataHash);
        Assert.Equal(Repeat(8, 32), builder.SetScriptDataHash(Repeat(8, 32)).Complete(ctx).Body.Value.ScriptDataHash);
        Assert.Null(builder.RemoveScriptDataHash().Complete(ctx).Body.Value.ScriptDataHash);
        Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
    }

    [Theory]
    [InlineData("flow")]
    [InlineData("assets")]
    [InlineData("zero")]
    public void CslCollateralCases(string name)
    {
        var row = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(Fixture("scripts.json")))[name];
        var original = Convert.FromHexString((string)row["tx"]);
        Assert.Equal((string)row["sha256"], Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)).ToLowerInvariant());
        var imported = Transaction.FromBytes(original);
        Assert.Equal(original, imported.ToBytes());
        Assert.Equal((string)row["id"], imported.Value.Id.ToString());
        var expected = imported.Value.Body;
        Assert.Equal(Convert.FromHexString((string)row["body"]), expected.ToBytes());
        var pool = row["wallet"].Select(x => DecodeUtxo((string)x)).ToArray();
        var p = Parameters;
        var builder = new TransactionBuilder();
        CompletionContext ctx;
        if (name == "flow")
        {
            var address = expected.Value.Outputs[1].Value.Address;
            builder.SetChangeAddress(address).SetCollateralReturnAddress(address)
                .AddOutput(expected.Value.Outputs[0].Value);
            CompletionContext Flow(uint percent) => new(new ProtocolParameters(p.Version, p.Fees, p.CostModels,
                4310, 8000, 4000, p.MaxTxExUnits, percent, 3, 1, 1, 1, 1), Array.Empty<Utxo>(), pool);
            Assert.Throws<InvalidOperationException>(() => builder.Complete(Flow(15000)));
            ctx = Flow(150);
            var automatic = builder.Complete(ctx);
            Assert.Equal(automatic.Body.Value.Fee * 150 / 100 + 1, automatic.Body.Value.TotalCollateral);
            Assert.Equal(2, automatic.Body.Value.Inputs.Count);
            AssertSizedFor(automatic, new CompletionContext(p, pool), 2);
        }
        else
        {
            var fees = p.Fees with { Fixed = 123456, PerByte = 0 };
            ctx = new CompletionContext(new ProtocolParameters(p.Version, fees, p.CostModels,
                4310, 8000, 4000, p.MaxTxExUnits, 150, 3, 1, 1, 1, 1), Context.Resolved.Concat(pool));
            builder = Payment().AddCollateral(pool[0].Input).SetTotalCollateral(name == "assets" ? 345678UL : 2000000UL);
        }
        var tx = builder.SetFee(expected.Value.Fee).Complete(ctx);
        Assert.Equal(expected.ToBytes(), tx.Body.ToBytes());
        var signed = tx.Sign(PrivateKey.FromHex((string)Data["signingKey"]));
        Assert.Single(signed.WitnessSet.Value.VKeyWitnesses);
        Assert.Equal(expected.ToBytes(), signed.Body.ToBytes());
    }

    [Fact]
    public void MeshCollateralFilterSkipsScriptLocksAndRespectsMaximum()
    {
        var small = Security(2, 5_000_000);
        var large = Security(3, 8_000_000);
        var ctx = new CompletionContext(Parameters, new[] { Locked(1) }, new[] { small, large, Locked(2, 50_000_000) });
        var builder = Spend(1, Budget).AddOutput(new TransactionOutput(Change, 2_000_000));
        Assert.Equal(small.Input, builder.Complete(ctx).Body.Value.Collateral.Single().Value);
        var asked = new List<TransactionInput>();
        builder.FilterWallet(u => { asked.Add(u.Input); return u != small; });
        Assert.Equal(large.Input, builder.Complete(ctx).Body.Value.Collateral.Single().Value);
        Assert.Equal(new[] { small.Input, large.Input }, asked);
        Assert.Contains("INSUFFICIENT_COLLATERAL", Assert.Throws<InvalidOperationException>(
            () => builder.FilterWallet(_ => false).Complete(ctx)).Message);
        var pieces = new CompletionContext(Parameters, new[] { Locked(1) },
            Enumerable.Range(1, 4).Select(i => Security((byte)i, 500_000)));
        Assert.Equal(3, builder.FilterWallet(_ => true).SetFee(200_000).Complete(pieces).Body.Value.Collateral.Count);
        Assert.Throws<InvalidOperationException>(() => builder.SetFee(500_000).Complete(pieces));
    }

    private sealed class Evaluator : IEvaluator
    {
        public List<Transaction> Calls { get; } = new();
        public Func<int, RedeemerKey, ExUnits> Measure { get; init; } = (_, _) => new(5000, 7000);

        public async System.Threading.Tasks.Task<IReadOnlyDictionary<RedeemerKey, ExUnits>> EvaluateAsync(
            Transaction draft, IReadOnlyList<Utxo> resolved, System.Threading.CancellationToken cancellationToken)
        {
            await System.Threading.Tasks.Task.Yield();
            foreach (var input in draft.Body.Value.Inputs.Concat(draft.Body.Value.Collateral))
                Assert.Contains(resolved, u => u.Input == input.Value);
            Calls.Add(draft);
            return draft.WitnessSet.Value.Redeemers.Entries.ToDictionary(e => e.Key, e => Measure(Calls.Count, e.Key));
        }
    }

    [Fact]
    public void EvaluationReindexesAfterInputChange()
    {
        var evaluator = new Evaluator();
        var payer = new Bytes(new byte[] { 0 }.Concat(System.Text.Encoding.ASCII.GetBytes(
            "1".PadLeft(28, '0') + "1".PadRight(28, '0'))).ToArray());
        var wallet = new Utxo(new TransactionInput(new Bytes(Convert.FromHexString("1".PadLeft(64, '0'))), 0),
            new TransactionOutput(payer, 10_000_000));
        var ctx = new CompletionContext(Parameters, new[] { Locked(2), Locked(1) }, new[] { wallet }, evaluator);
        var tx = Spend(2, null).SetChangeAddress(payer)
            .Spend(Locked(1).Input, Validator, PlutusData.Constr(0, PlutusData.Integer(1)), label: "spend 1")
            .Complete(ctx);
        Assert.Equal(2, evaluator.Calls.Count);
        Assert.Equal(tx.ToBytes(), evaluator.Calls.Last().ToBytes());
        var entries = tx.WitnessSet.Value.Redeemers.Entries;
        Assert.Equal(new[] { new RedeemerKey(RedeemerTag.Spend, 0), new RedeemerKey(RedeemerTag.Spend, 1) },
            entries.Select(e => e.Key));
        Assert.Equal(new[] { 1, 2 }.Select(i => PlutusData.Constr(0, PlutusData.Integer(i))), entries.Select(e => e.Value.Data));
        Assert.Equal(10000L, entries.Sum(e => (long)e.Value.ExUnits.Memory));
        Assert.Equal(14000L, entries.Sum(e => (long)e.Value.ExUnits.Steps));
        Assert.Equal(tx.Body.Value.Fee * 150 / 100 + 1, tx.Body.Value.TotalCollateral);
        Assert.NotNull(tx.Body.Value.CollateralReturn);
        Assert.Equal(tx.CalculateScriptDataHash(ctx), tx.Body.Value.ScriptDataHash);
        var oracle = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(Fixture("scripts.json")));
        Assert.Equal((string)oracle["hash"], tx.Body.Value.ScriptDataHash.ToString());
        Assert.True(tx.Body.Value.Fee > evaluator.Calls[0].Body.Value.Fee);
        Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
    }

    private static CompletionContext EvaluationContext(IEvaluator evaluator) =>
        new(Parameters, new[] { Locked(1) }, new[] { Security(3, 10_000_000) }, evaluator);

    [Fact]
    public async System.Threading.Tasks.Task EvaluationTracksTheSpendWhenHigherFeesSelectAnotherInput()
    {
        var evaluator = new Evaluator { Measure = (_, _) => new(4_000_000, 7000) };
        var asked = 0;
        var tx = await Spend(1, null).FilterWallet(u => ++asked == 1)
            .DoNotBurnExtraChange().AddOutput(new TransactionOutput(Change, 8_700_000))
            .CompleteAsync(EvaluationContext(evaluator));
        Assert.Equal(1, asked);
        Assert.Equal(new uint[] { 0, 1 }, evaluator.Calls.Select(t => t.WitnessSet.Value.Redeemers.Entries.Single().Key.Index));
        Assert.Equal(2, tx.Body.Value.Inputs.Count);
        Assert.Equal(4_000_000UL, tx.WitnessSet.Value.Redeemers.Entries.Single().Value.ExUnits.Memory);
        Assert.NotEqual(evaluator.Calls[0].Body.Value.ScriptDataHash, tx.Body.Value.ScriptDataHash);
        Assert.Equal(tx.CalculateScriptDataHash(EvaluationContext(null)), tx.Body.Value.ScriptDataHash);
    }

    [Fact]
    public void EvaluationChecksExplicitUnitsAndAllowsOfflineCompletion()
    {
        var evaluator = new Evaluator();
        var ctx = EvaluationContext(evaluator);
        var builder = Spend(1, Budget);
        var offline = builder.Complete(EvaluationContext(null));
        Assert.Equal(Budget, offline.WitnessSet.Value.Redeemers.Entries.Single().Value.ExUnits);
        Assert.Equal(offline.ToBytes(), builder.Complete(ctx).ToBytes());
        Assert.Single(evaluator.Calls);
        foreach (var given in new[] { new ExUnits(4000, 8000), new ExUnits(6000, 6999) })
        {
            var error = Assert.Throws<InvalidOperationException>(() => Spend(1, given).Complete(ctx));
            Assert.Contains("EXUNITS_TOO_LOW", error.Message);
            Assert.Contains("spend 1", error.Message);
            Assert.Contains(new ExUnits(5000, 7000).ToString(), error.Message);
            Assert.Contains(given.ToString(), error.Message);
        }
        Assert.Contains("MISSING_EVALUATOR", Assert.Throws<InvalidOperationException>(
            () => Spend(1, null).Complete(EvaluationContext(null))).Message);
    }

    [Fact]
    public void AlternatingGrowthStopsAfterFiveEvaluationsAndLeavesNoBudgetsBehind()
    {
        var evaluator = new Evaluator { Measure = (round, _) => round % 2 == 0
            ? new ExUnits(1, (ulong)round) : new ExUnits((ulong)round, 1) };
        var builder = Spend(1, null);
        Assert.Contains("EVALUATION_NOT_CONVERGED", Assert.Throws<InvalidOperationException>(
            () => builder.Complete(EvaluationContext(evaluator))).Message);
        Assert.Equal(5, evaluator.Calls.Count);
        Assert.Equal(new ExUnits(3, 4), evaluator.Calls.Last().WitnessSet.Value.Redeemers.Entries.Single().Value.ExUnits);
        var retry = new Evaluator();
        builder.Complete(EvaluationContext(retry));
        Assert.Equal(new ExUnits(0, 0), retry.Calls.First().WitnessSet.Value.Redeemers.Entries.Single().Value.ExUnits);
    }

    [Fact]
    public void PairedReferenceSpendUsesResolvedScriptOnceAndReservesItsInput()
    {
        var reference = new Utxo(Security(5, 0).Input,
            new TransactionOutput(Change, new Value(3_000_000), scriptRef: new ScriptRef(Validator)));
        var held = Security(6, 5_000_000);
        var ctx = new CompletionContext(Parameters, new[] { Locked(1), reference }, new[] { reference, held });
        var tx = Spend(1, Budget).AddReferenceInput(reference.Input).Complete(ctx);
        Assert.Null(tx.WitnessSet.Value.PlutusScripts);
        Assert.Equal(held.Input, tx.Body.Value.Collateral.Single().Value);
        Assert.Equal(tx.CalculateScriptDataHash(ctx), tx.Body.Value.ScriptDataHash);
        AssertSizedFor(tx, ctx, 1);
        Assert.Single(Transaction.FromBytes(tx.ToBytes()).Value.Body.Value.ReferenceInputs);
    }

    [Theory]
    [InlineData(CoinSelectionStrategyCIP2.LargestFirstMultiAsset)]
    [InlineData(CoinSelectionStrategyCIP2.RandomImproveMultiAsset)]
    public void BurnRequiresWalletTokensAndReturnsTheUnburnedQuantity(CoinSelectionStrategyCIP2 strategy)
    {
        var name = Repeat(1, 1);
        var policy = Validator.Hash();
        var assets = new MultiAsset(new Dictionary<Bytes, Assets>
            { [policy] = new(new Dictionary<Bytes, ulong> { [name] = 5 }) });
        var builder = Payment().SetCoinSelectionStrategy(strategy).Mint(Validator, new MintAssets(new Dictionary<Bytes, long> { [name] = -3 }),
            PlutusData.Integer(0), Budget);
        var collateral = Security(2, 3_000_000);
        Assert.Throws<InvalidOperationException>(() => builder.Complete(
            new CompletionContext(Parameters, Context.Resolved, new[] { collateral })));
        var ctx = new CompletionContext(Parameters, Context.Resolved, new[] { collateral, Security(3, 3_000_000, assets) });
        var tx = builder.Complete(ctx);
        Assert.Equal(2UL, tx.Body.Value.Outputs.Single().Value.Amount.MultiAsset.Entries[policy].Entries[name]);
        Assert.Equal(collateral.Input, tx.Body.Value.Collateral.Single().Value);
    }

    [Fact]
    public void ScriptBudgetsAndLocksAreValidatedBeforeSigning()
    {
        var ctx = EvaluationContext(null);
        var error = Assert.Throws<InvalidOperationException>(() => Spend(1, new ExUnits(14_000_001, 1)).Complete(ctx));
        Assert.Contains("EXUNITS_EXCEEDED", error.Message);
        var other = PlutusScript.FromRawBytes(Language.PlutusV2, new byte[] { 1 });
        var wrong = new TransactionBuilder().Spend(Locked(1).Input, other, PlutusData.Integer(0), Budget)
            .SetChangeAddress(Change);
        Assert.Contains("Wrong script", Assert.Throws<InvalidOperationException>(() => wrong.Complete(ctx)).Message);
        Assert.Throws<ArgumentException>(() => Spend(1, Budget).AddCollateral(Locked(1).Input).Complete(ctx));
    }

    [Fact]
    public void MixedBudgetsFollowThePurposeAcrossRounds()
    {
        var evaluator = new Evaluator { Measure = (round, key) => key.Tag == RedeemerTag.Mint
            ? new ExUnits(round == 1 ? 9100UL : 9000UL, 1234) : new ExUnits(5000, 7000) };
        var tx = Spend(1, Budget).Mint(Validator,
            new MintAssets(new Dictionary<Bytes, long> { [Repeat(1, 1)] = 1 }), PlutusData.Integer(2))
            .Complete(EvaluationContext(evaluator));
        Assert.Equal(2, evaluator.Calls.Count);
        var rs = tx.WitnessSet.Value.Redeemers;
        Assert.Equal(Budget, rs[new RedeemerKey(RedeemerTag.Spend, 0)].ExUnits);
        Assert.Equal(new ExUnits(9100, 1234), rs[new RedeemerKey(RedeemerTag.Mint, 0)].ExUnits);
        Assert.Single(tx.WitnessSet.Value.PlutusScripts);
    }

    [Fact]
    public void CollateralReturnMustMatchThePaymentNetworkEvenWithoutChange()
    {
        var other = Change.ToArray();
        other[0] |= 1;
        var held = Security(5, 5_000_000);
        var ctx = new CompletionContext(Parameters, Context.Resolved.Append(held));
        var builder = Payment().AddCollateral(held.Input).SetFee(200_000)
            .AddOutput(new TransactionOutput(new Bytes(other), 9_800_000));
        Assert.Throws<InvalidOperationException>(() => builder.Complete(ctx));
        Assert.Equal(new Bytes(other), builder.SetCollateralReturnAddress(new Bytes(other))
            .Complete(ctx).Body.Value.CollateralReturn.Value.Address);
    }
}