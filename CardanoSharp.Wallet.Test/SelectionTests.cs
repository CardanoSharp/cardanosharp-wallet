using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Newtonsoft.Json.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public partial class CompletionTests
{
    private static readonly JObject Selection = JObject.Parse(File.ReadAllText(Fixture("selection.json")));
    private static Bytes Repeat(byte b, int length) => new(Enumerable.Repeat(b, length).ToArray());

    [Fact]
    public void ChangeRetryUsesFewestPoliciesFirst()
    {
        Utxo Funds(byte id, ulong coin, params byte[] policies) => new(new TransactionInput(Repeat(id, 32), 0),
            new TransactionOutput(AddressAt(2), new Value(coin, new MultiAsset(policies.ToDictionary(
                p => Repeat(p, 28), p => new Assets(Enumerable.Range(1, p == 4 ? 3 : 1)
                    .ToDictionary(i => Repeat((byte)i, 1), i => 1UL)))))));
        var initial = Funds(1, 2_500_000, 1);
        var two = Funds(2, 6_000_000, 2, 3);
        var one = Funds(3, 5_000_000, 4);
        var builder = Payment().AddOutput(new TransactionOutput(Change, 2_000_000));
        var ctx = new CompletionContext(Parameters, new[] { initial }, new[] { two, one });
        var tx = builder.Complete(ctx);
        var expected = TransactionBody.FromBytes(Convert.FromHexString((string)Selection["retry"]["body"]));
        Assert.Equal((string)Selection["retry"]["id"], expected.GetHash().ToString());
        Assert.Equal(expected.ToBytes(), builder.SetFee(expected.Value.Fee).Complete(ctx).Body.ToBytes());
        Assert.Equal(new[] { Input, one.Input }, tx.Body.Value.Inputs.Select(x => x.Value));
        Assert.Equal(2, tx.Body.Value.Outputs.Last().Value.Amount.MultiAsset.Entries.Count);
        Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
    }

    private static Utxo DecodeUtxo(string hex)
    {
        var reader = new System.Formats.Cbor.CborReader(Convert.FromHexString(hex));
        reader.ReadStartArray();
        var input = Convert.ToHexString(reader.ReadEncodedValue().Span);
        var output = Convert.ToHexString(reader.ReadEncodedValue().Span);
        var body = TransactionBody.FromBytes(Convert.FromHexString($"a30081{input}0181{output}0200")).Value;
        return new Utxo(body.Inputs.Single().Value, body.Outputs.Single().Value);
    }

    [Theory]
    [InlineData("multi")]
    [InlineData("minimum")]
    [InlineData("split")]
    [InlineData("burn")]
    [InlineData("preserve")]
    public void SelectionMatchesCsl(string name)
    {
        var row = Selection[name];
        var wallet = row["wallet"].Select(x => DecodeUtxo((string)x)).ToArray();
        var original = Convert.FromHexString((string)row["body"]);
        var expected = TransactionBody.FromBytes(original);
        Assert.Equal(original, expected.ToBytes());
        Assert.Equal((string)row["id"], new Transaction(expected, new TransactionWitnessSet().ToRaw()).Id.ToString());
        var p = Parameters;
        var fixedFee = (ulong?)row["fixed"];
        var fees = fixedFee.HasValue ? p.Fees with { PerByte = 0, Fixed = fixedFee.Value } : p.Fees;
        var config = new ProtocolParameters(p.Version, fees, p.CostModels, fixedFee.HasValue ? 1UL : 4310UL,
            8000, (uint)row["maxValue"], p.MaxTxExUnits, 150, 3, 1, 1, 1, 1);
        var builder = new TransactionBuilder().SetChangeAddress(new Bytes(Convert.FromHexString((string)row["change"])))
            .DoNotBurnExtraChange((bool)row["preserve"]).AddOutput(expected.Value.Outputs[0].Value);
        var ctx = new CompletionContext(config, Array.Empty<Utxo>(), wallet);
        var tx = builder.Complete(ctx);
        var body = tx.Body.Value;
        Assert.Equal(expected.Value.Inputs.Select(x => x.Value), body.Inputs.Select(x => x.Value));
        Assert.Equal(expected.Value.Outputs.Count, body.Outputs.Count);
        Assert.Equal(expected.Value.Outputs.Select(x => x.Value.Amount.MultiAsset), body.Outputs.Select(x => x.Value.Amount.MultiAsset));
        foreach (var output in body.Outputs)
            output.ValidateOutput(config.CoinsPerUtxoByte, config.MaxValueSize, config.MaxTxSize);
        Assert.Equal(wallet.Where(u => body.Inputs.Any(i => i.Value == u.Input)).Aggregate(0UL, (v,u) => v + u.Output.Coin),
            body.Outputs.Aggregate(body.Fee, (v,o) => v + o.Value.Coin));
        if (name == "multi")
        {
            Assert.Equal(new byte[] { 2, 3, 5, 6 }, body.Inputs.Select(i => i.Value.TransactionId.ToArray()[0]));
            Assert.Equal(555UL, body.Outputs[1].Value.Coin);
        }
        if (name == "preserve") Assert.True(body.Fee < 1_000_000);
        if (name is "multi" or "split" or "burn") Assert.Equal(original, tx.Body.ToBytes());
        else
        {
            Assert.Equal(expected.Value.Fee - 220UL, body.Fee);
            Assert.Equal(original, builder.SetFee(expected.Value.Fee).Complete(ctx).Body.ToBytes());
        }
    }

    [Theory]
    [InlineData(CoinSelectionStrategyCIP2.LargestFirst)]
    [InlineData(CoinSelectionStrategyCIP2.RandomImprove)]
    [InlineData(CoinSelectionStrategyCIP2.LargestFirstMultiAsset)]
    [InlineData(CoinSelectionStrategyCIP2.RandomImproveMultiAsset)]
    public void FilterAndCollateralExcludeWalletInputs(CoinSelectionStrategyCIP2 strategy)
    {
        Utxo Fund(byte id) => new(new TransactionInput(Repeat(id, 32), 0), new TransactionOutput(AddressAt(2), 5_000_000));
        var pool = new[] { Fund(1), Fund(2), Fund(3) };
        var ctx = new CompletionContext(Parameters, pool.Take(1), pool);
        var builder = new TransactionBuilder().SetChangeAddress(Change).AddCollateral(Input)
            .SetCoinSelectionStrategy(strategy).FilterWallet(u => u.Input != pool[1].Input)
            .AddOutput(new TransactionOutput(Change, 2_000_000));
        Assert.Equal(pool[2].Input, builder.Complete(ctx).Body.Value.Inputs.Single().Value);
        Assert.Throws<InvalidOperationException>(() => builder.AddOutput(new TransactionOutput(Change, 4_000_000)).Complete(ctx));
    }

    [Fact]
    public void PureChangeCarriesDatumAndScript()
    {
        var tokens = new MultiAsset(new Dictionary<Bytes, Assets> {
            [Repeat(1, 28)] = new(new Dictionary<Bytes, ulong> { [default] = 5 }) });
        var wallet = new[] { new Utxo(Input, new TransactionOutput(AddressAt(2), new Value(10_000_000, tokens))) };
        var datum = new PlutusInteger(42);
        var script = new ScriptRef(PlutusScript.FromRawBytes(Language.PlutusV2, new byte[] { 1, 2 }));
        var builder = new TransactionBuilder().SetChangeAddress(Change).SetChangeDatum(datum)
            .SetChangeScriptRef(script).PreferPureChange().AddOutput(new TransactionOutput(Change, new Value(2_000_000,
                new MultiAsset(new Dictionary<Bytes, Assets> { [Repeat(1,28)] = new(new Dictionary<Bytes,ulong> { [default] = 2 }) }))));
        var ctx = new CompletionContext(Parameters, Array.Empty<Utxo>(), wallet);
        var tx = builder.SetCoinSelectionStrategy(CoinSelectionStrategyCIP2.RandomImproveMultiAsset).Complete(ctx);
        Assert.Equal(3, tx.Body.Value.Outputs.Count);
        Assert.Null(tx.Body.Value.Outputs.Last().Value.Amount.MultiAsset);
        Assert.All(tx.Body.Value.Outputs.Skip(1), o => {
            Assert.Equal(Change, o.Value.Address);
            Assert.Equal(datum, o.Value.InlineDatum);
            Assert.Equal(script, o.Value.ScriptRef);
            o.ValidateOutput(Parameters.CoinsPerUtxoByte, Parameters.MaxValueSize, Parameters.MaxTxSize);
        });
        Assert.Throws<InvalidOperationException>(() => builder.SetCoinSelectionStrategy(CoinSelectionStrategyCIP2.LargestFirst).Complete(ctx));
    }

    [Fact]
    public void ChangeCannotDiscardAnAssetOrReuseAnExplicitInput()
    {
        var tokens = new MultiAsset(new Dictionary<Bytes, Assets> {
            [Repeat(1, 28)] = new(new Dictionary<Bytes, ulong> { [default] = 1 }) });
        var funds = new[] { new Utxo(Input, new TransactionOutput(AddressAt(2), new Value(2_500_000, tokens))) };
        var ctx = new CompletionContext(Parameters, funds, funds);
        var builder = Payment().AddOutput(new TransactionOutput(Change, 2_000_000));
        Assert.Contains("change", Assert.Throws<InvalidOperationException>(() => builder.Complete(ctx)).Message);
        var hash = Repeat(9, 32);
        var tx = Payment().PreferPureChange().SetChangeDatumHash(hash).Complete(ctx);
        Assert.Equal(tokens, tx.Body.Value.Outputs[0].Value.Amount.MultiAsset);
        Assert.All(tx.Body.Value.Outputs, o => Assert.Equal(hash, o.Value.DatumHash));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WalletSelectionPreservesReferenceInputsAndScriptData(bool includeReferenceInWallet)
    {
        var reference = Context.Resolved.Single();
        var spend = new Utxo(new TransactionInput(Repeat(3, 32), 0), new TransactionOutput(AddressAt(2), 5_000_000));
        var wallet = includeReferenceInWallet ? new[] { reference, spend } : new[] { spend };
        var ctx = new CompletionContext(Parameters, Context.Resolved, wallet);
        var witnesses = TransactionWitnessSet.FromBytes(Convert.FromHexString("a10481182a")).Value;
        var tx = new TransactionBuilder().AddReferenceInput(reference.Input).SetScriptWitnesses(witnesses)
            .SetChangeAddress(Change).AddOutput(new TransactionOutput(Change, 2_000_000)).Complete(ctx);
        Assert.Equal(spend.Input, tx.Body.Value.Inputs.Single().Value);
        Assert.Equal(reference.Input, tx.Body.Value.ReferenceInputs.Single().Value);
        Assert.Equal(witnesses.ScriptDataHash(null, Array.Empty<Language>()), tx.Body.Value.ScriptDataHash);
        Assert.Equal(tx.Body.Value.ScriptDataHash, tx.CalculateScriptDataHash(ctx));
        var signed = tx.Sign(PrivateKey.FromHex((string)Data["signingKey"]));
        Assert.Equal(signed.MinimumFee(Parameters.Fees, ctx.Resolved.Concat(wallet)), tx.Body.Value.Fee);
    }
}
