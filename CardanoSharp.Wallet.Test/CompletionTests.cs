using System;
using System.IO;
using CardanoSharp.Wallet.Models.Ledger;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Extensions.Models;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public partial class CompletionTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Complete", name);
    private static readonly JObject Data = JObject.Parse(File.ReadAllText(Fixture("vectors.json")));
    private static Bytes AddressAt(int index) => new(Convert.FromHexString((string)Data["addresses"][index]));

    private static readonly ProtocolParameters Parameters = ProtocolParameters.FromBlockfrostJson(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fees", "blockfrost.json")));
    private static readonly TransactionInput Input = new(new Bytes(Enumerable.Repeat((byte)1, 32).ToArray()), 0);
    private static readonly Bytes Change = AddressAt(1);
    private static readonly CompletionContext Context = new(Parameters,
        new[] { new Utxo(Input, new TransactionOutput(AddressAt(2), 10_000_000)) });

    private static TransactionBuilder Payment() => new TransactionBuilder().AddInput(Input).SetChangeAddress(Change);

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public void CompletionRejectsOverlappingSpendingAndReferenceInputs(int major)
    {
        var json = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fees", "blockfrost.json")));
        json["protocol_major_ver"] = major;
        var context = new CompletionContext(ProtocolParameters.FromBlockfrostJson(json.ToString()), Context.Resolved);
        var sameInput = new TransactionInput(Input.TransactionId, Input.Index);
        var builder = Payment().AddReferenceInput(sameInput);

        var error = Assert.Throws<InvalidOperationException>(() => builder.Complete(context));
        Assert.Contains("reference input", error.Message);
    }

    [Fact]
    public void ExplicitAdaPaymentCompletesWithExactFee()
    {
        var builder = Payment().SetFee(1_000_000);
        var body = builder.Complete(Context).Body.Value;
        Assert.Equal(1_000_000UL, body.Fee);
        Assert.Equal(9_000_000UL, Assert.Single(body.Outputs).Value.Coin);
        Assert.Contains("minimum", Assert.Throws<InvalidOperationException>(
            () => builder.SetFee((ulong)Data["rejected"]).Complete(Context)).Message);
    }

    [Theory]
    [InlineData(100, 165237)]
    [InlineData(1000000, 1000000)]
    public void MinimumFeeIsAFloor(int floor, int expected)
    {
        var body = Payment().SetMinFee((ulong)floor).Complete(Context).Body.Value;
        Assert.Equal((ulong)expected, body.Fee);
        Assert.Equal(10_000_000UL, body.Fee + Assert.Single(body.Outputs).Value.Coin);
    }

    [Fact]
    public void PaymentMatchesCslBytesAndSignsAtLedgerMinimum()
    {
        var key = PrivateKey.FromHex((string)Data["signingKey"]);
        foreach (var row in Data["vectors"])
        {
            var original = Convert.FromHexString((string)row["signed"]);
            Assert.Equal((string)row["signedSha256"], Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant());
            var imported = Transaction.FromBytes(original);
            Assert.Equal(original, imported.ToBytes());
            Assert.Equal((string)row["id"], imported.Value.Id.ToString());
            Assert.Equal((ulong)row["ledgerMinimum"], imported.Value.MinimumFee(Parameters.Fees, Context.Resolved));
            var builder = Payment();
            var payment = (ulong)row["payment"];
            if (payment > 0) builder.AddOutput(new TransactionOutput(AddressAt(0), payment));
            switch ((string)row["mode"])
            {
                case "floor": builder.SetMinFee((ulong)row["amount"]); break;
                case "exact": builder.SetFee((ulong)row["amount"]); break;
            }
            var tx = builder.Complete(Context);
            var body = tx.Body.Value;
            Assert.Null(body.RequiredSigners);
            Assert.Null(body.NetworkId);
            Assert.Null(body.ValidityIntervalStart);
            Assert.Null(body.Ttl);
            Assert.Null(tx.WitnessSet.Value.VKeyWitnesses);
            Assert.Equal(10_000_000UL, payment + body.Fee + body.Outputs.Last().Value.Coin);
            var signed = tx.Sign(key);
            Assert.Equal((ulong)row["ledgerMinimum"], signed.MinimumFee(Parameters.Fees, Context.Resolved));
            if ((string)row["mode"] is "auto" || (ulong)row["amount"] == 100)
            {
                Assert.Equal((ulong)row["fee"] - 220, body.Fee);
                continue;
            }
            Assert.Equal((ulong)row["fee"], body.Fee);
            Assert.Equal((ulong)row["change"], body.Outputs.Last().Value.Coin);
            Assert.Equal(Convert.FromHexString((string)row["unsigned"]), tx.ToBytes());
            Assert.Equal(Convert.FromHexString((string)row["body"]), tx.Body.ToBytes());
            Assert.Equal((string)row["id"], tx.Id.ToString());
            Assert.Equal(original, signed.ToBytes());
            var decoded = Transaction.FromBytes(signed.ToBytes());
            Assert.Equal(signed.ToBytes(), decoded.ToBytes());
            Assert.Equal(tx.Id, decoded.Value.Id);
            var witness = Assert.Single(decoded.Value.WitnessSet.Value.VKeyWitnesses);
            Assert.True(key.GetPublicKey(false).Verify(tx.Id.ToArray(), witness.Signature.ToArray()));
        }
    }

    [Theory]
    [InlineData(new int[] { }, 1)]
    [InlineData(new[] { 1 }, 2)]
    [InlineData(new[] { 1, 2 }, 3)]
    [InlineData(new[] { 1, 2, 0 }, 3)]
    [InlineData(new[] { 1, 2, 3 }, 4)]
    public void RequiredSignersShareTheInputWitness(int[] signerIndexes, int count)
    {
        Bytes Hash(int i) => new(Convert.FromHexString(i.ToString("x2") + "efb5788e8713c844dfd32b2e91de1e309fefffd555f827cc9ee164"));
        var source = new Bytes(new byte[] { 0 }.Concat(Hash(0).ToArray()).Concat(Change.ToArray().Skip(29)).ToArray());
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var ctx = new CompletionContext(Parameters, new[] { new Utxo(input, new TransactionOutput(source, 10_000_000)) });
        var builder = new TransactionBuilder().AddInput(input).SetChangeAddress(Change);
        foreach (var index in signerIndexes) builder.AddRequiredSigner(Hash(index));
        var tx = builder.Complete(ctx);
        Assert.Equal(signerIndexes.Length, tx.Body.Value.RequiredSigners?.Count ?? 0);
        AssertSizedFor(tx, ctx, count);
    }

    private static void AssertSizedFor(Transaction tx, CompletionContext ctx, int count)
    {
        Assert.Null(tx.WitnessSet.Value.VKeyWitnesses);
        var signed = tx;
        for (int i = 0; i < count; i++)
            signed = signed.Sign(PrivateKey.FromBytes(Enumerable.Repeat((byte)i, 32).ToArray()));
        Assert.Equal(signed.MinimumFee(ctx.Parameters.Fees, ctx.Resolved), tx.Body.Value.Fee);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void RegularAndCollateralKeysCountOnce(bool more, int count)
    {
        var first = new TransactionInput(new Bytes(new byte[32]), 0);
        var second = new TransactionInput(first.TransactionId, 1);
        var third = new TransactionInput(first.TransactionId, 2);
        var ctx = new CompletionContext(Parameters, new[] { first, second, third }.Select((input, i) =>
            new Utxo(input, new TransactionOutput(AddressAt(i), 2_000_000))));
        var builder = new TransactionBuilder().AddInput(first).AddCollateral(first).SetChangeAddress(Change);
        if (more) builder.AddInput(second).AddCollateral(third);
        var tx = builder.Complete(ctx);
        AssertSizedFor(tx, ctx, count);
        Assert.Equal(more ? 4_000_000UL : 2_000_000UL, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
    }

    [Fact]
    public void ExtraWitnessesAffectOnlySizing()
    {
        var tx = Payment().WithExtraSigners(2).SetNetworkId(0).SetTtl(500).SetValidityIntervalStart(123).Complete(Context);
        AssertSizedFor(tx, Context, 3);
        var body = Transaction.FromBytes(tx.ToBytes()).Value.Body.Value;
        Assert.Null(body.RequiredSigners);
        Assert.Equal((byte)0, body.NetworkId);
        Assert.Equal(500UL, body.Ttl);
        Assert.Equal(123UL, body.ValidityIntervalStart);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void BootstrapEstimateIncludesOriginalAttributes(int index)
    {
        var signing = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Signing", "vectors.json")));
        var address = Address.FromHex((string)signing["byron"][index]["bytes"]);
        var ctx = new CompletionContext(Parameters,
            new[] { new Utxo(Input, new TransactionOutput(new Bytes(address.GetBytes()), 10_000_000)) });
        var tx = Payment().Complete(ctx);
        Assert.Null(tx.WitnessSet.Value.BootstrapWitnesses);
        var signed = tx.SignBootstrap(PrivateKey.FromHex((string)signing["keys"][0]), address);
        Assert.Equal(signed.MinimumFee(Parameters.Fees, ctx.Resolved), tx.Body.Value.Fee);
    }

    [Fact]
    public void DustIsAbsorbedOnlyByAutomaticFees()
    {
        var builder = Payment().AddOutput(new TransactionOutput(Change, 9_000_000));
        var body = builder.Complete(Context).Body.Value;
        Assert.Single(body.Outputs);
        Assert.Equal(1_000_000UL, body.Fee);
        Assert.Throws<InvalidOperationException>(() => builder.SetFee(200_000).Complete(Context));
        Assert.Single(builder.SetFee(1_000_000).Complete(Context).Body.Value.Outputs);
    }

    [Fact]
    public void ChangeMustCoverItsOwnFeeAndMinimumCoin()
    {
        const ulong minimumCoin = 225 * 4310;
        var exact = Payment().AddOutput(new TransactionOutput(Change, 10_000_000 - minimumCoin - 168097)).Complete(Context);
        Assert.Equal(minimumCoin, exact.Body.Value.Outputs.Last().Value.Coin);
        var dust = Payment().AddOutput(new TransactionOutput(Change, 10_000_001 - minimumCoin - 168097));
        Assert.Single(dust.Complete(Context).Body.Value.Outputs);
        Assert.Throws<InvalidOperationException>(() => dust.DoNotBurnExtraChange().Complete(Context));
    }

    [Fact]
    public void MissingContextAndInsufficientFundsFailClearly()
    {
        Assert.Throws<ArgumentNullException>(() => Payment().Complete(null));
        Assert.Contains("change", Assert.Throws<InvalidOperationException>(() =>
            new TransactionBuilder().AddInput(Input).Complete(Context)).Message);
        Assert.Contains("input", Assert.Throws<InvalidOperationException>(() =>
            new TransactionBuilder().SetChangeAddress(Change).Complete(Context)).Message);
        var ctx = new CompletionContext(Parameters, Array.Empty<Utxo>(), Context.Resolved);
        Assert.Contains(Input.TransactionId.ToString(), Assert.Throws<ArgumentException>(() => Payment().Complete(ctx)).Message);
        Assert.Throws<InvalidOperationException>(() => Payment().SetFee(10_000_001).Complete(Context));
        Assert.Throws<InvalidOperationException>(() => Payment().AddOutput(new TransactionOutput(Change, 9_900_000)).Complete(Context));
        Assert.Throws<InvalidOperationException>(() => Payment().AddOutput(new TransactionOutput(Change, 10_000_001)).Complete(Context));
    }

    [Fact]
    public void RetainedOutputIsValidatedAndEmittedAtOriginalWidth()
    {
        KeepRaw<TransactionOutput> Map(string coin) => Transaction.FromBytes(Convert.FromHexString(
            "84a300800181a200581d60" + new string('0', 56) + "011a" + coin + "0200a0f5f6")).Value.Body.Value.Outputs[0];
        Assert.Contains("857690", Assert.Throws<ArgumentException>(() =>
            Payment().AddOutput(Map("000cf4ae")).Complete(Context)).Message);
        var original = Map("000d165a");
        var tx = Payment().AddOutput(original).Complete(Context);
        Assert.Equal(original.ToBytes(), Transaction.FromBytes(tx.ToBytes()).Value.Body.Value.Outputs[0].ToBytes());
        AssertSizedFor(tx, Context, 1);
    }

    [Fact]
    public void UnsupportedFundsAndInvalidDestinationsAreRejected()
    {
        var assets = new Assets(new Dictionary<Bytes, ulong> { [default] = 1 });
        var tokens = new MultiAsset(new Dictionary<Bytes, Assets> { [new Bytes(new byte[28])] = assets });
        var multi = new TransactionOutput(Change, new Value(5_000_000, tokens));
        CompletionContext Resolve(TransactionOutput output) => new(Parameters, new[] { new Utxo(Input, output) });
        Assert.Equal(tokens, Payment().Complete(Resolve(multi)).Body.Value.Outputs.Single().Value.Amount.MultiAsset);
        Assert.Throws<InvalidOperationException>(() => Payment().AddOutput(multi).Complete(Context));
        var script = new Bytes(new byte[] { 0x70 }.Concat(new byte[28]).ToArray());
        Assert.Throws<ArgumentException>(() => Payment().Complete(Resolve(new TransactionOutput(script, 5_000_000))));
        var reward = new Bytes(new byte[] { 0xe0 }.Concat(new byte[28]).ToArray());
        Assert.Throws<ArgumentException>(() => Payment().SetChangeAddress(reward).Complete(Context));
        Assert.Throws<ArgumentException>(() => Payment().AddOutput(new TransactionOutput(reward, 2_000_000)).Complete(Context));
        Assert.Throws<ArgumentException>(() => Payment().AddOutput(new TransactionOutput(Change, 1)).Complete(Context));
    }

    [Fact]
    public void CompletedSizeIncludesAllWitnesses()
    {
        Assert.Throws<InvalidOperationException>(() => Payment().WithExtraSigners(160).Complete(Context));
        Assert.Throws<ArgumentOutOfRangeException>(() => Payment().WithExtraSigners(-1));
        AssertSizedFor(Payment().WithExtraSigners(23).Complete(Context), Context, 24);
    }

    [Fact]
    public void DuplicateInputsCannotFundChangeTwice()
    {
        var builder = Payment().AddInput(Input);
        var tx = builder.Complete(Context);
        Assert.Equal(10_000_000UL, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
        Assert.Equal(tx.ToBytes(), builder.Complete(Context).ToBytes());
    }

    [Theory]
    [InlineData(165237, 165237)]
    [InlineData(165240, 165240)]
    [InlineData(165500, 165413)]
    public void FeeRespectsChangeWidthBoundary(int excess, int expected)
    {
        var source = new TransactionOutput(Change, (ulong)uint.MaxValue + (ulong)excess);
        var ctx = new CompletionContext(Parameters, new[] { new Utxo(Input, source) });
        var tx = Payment().Complete(ctx);
        Assert.Equal((ulong)expected, tx.Body.Value.Fee);
        Assert.Equal(source.Coin, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
    }

    [Fact]
    public void CompleteFixturesMatchManifest()
    {
        var manifest = JObject.Parse(File.ReadAllText(Fixture("execution.json")));
        Assert.Equal("17.0.0", (string)manifest["version"]);
        Assert.Equal("6b4253814f1831fee06cda2718fd47174960ace1", (string)manifest["pins"]["csl"]);
        foreach (var file in ((JObject)manifest["sha256"]).Properties())
            Assert.Equal((string)file.Value, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Fixture(file.Name)))).ToLowerInvariant());
    }

    [Fact]
    public void DistinctInputsWithTheSamePaymentKeyNeedOneSignature()
    {
        var other = new TransactionInput(Input.TransactionId, 1);
        var enterprise = new Bytes(new byte[] { 0x60 }.Concat(AddressAt(2).ToArray().Skip(1).Take(28)).ToArray());
        var ctx = new CompletionContext(Parameters, Context.Resolved.Concat(
            new[] { new Utxo(other, new TransactionOutput(enterprise, 3_000_000)) }));
        var tx = Payment().AddInput(other).Complete(ctx);
        AssertSizedFor(tx, ctx, 1);
        Assert.Equal(13_000_000UL, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
    }

    private static Bytes MainnetAddress()
    {
        var bytes = AddressAt(0).ToArray();
        bytes[0] = 0x01;
        return new Bytes(bytes);
    }

    [Fact]
    public void ExplicitNetworkMustMatchChange()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Payment().SetNetworkId(1).Complete(Context));
        Assert.Contains("network", error.Message);
    }

    [Fact]
    public void MixedDestinationsFailWithoutAnExplicitNetwork()
    {
        var builder = Payment().AddOutput(new TransactionOutput(MainnetAddress(), 2_000_000));
        var error = Assert.Throws<InvalidOperationException>(() => builder.Complete(Context));
        Assert.Contains("network", error.Message);
    }

    [Fact]
    public void NoChangeChecksOnlyEmittedDestinations()
    {
        var builder = Payment().SetFee(1_000_000).AddOutput(new TransactionOutput(MainnetAddress(), 9_000_000));
        var body = Transaction.FromBytes(builder.Complete(Context).ToBytes()).Value.Body.Value;
        Assert.Single(body.Outputs);
        Assert.Null(body.NetworkId);
        Assert.Equal((byte)1, builder.SetNetworkId(1).Complete(Context).Body.Value.NetworkId);
        Assert.Throws<InvalidOperationException>(() => builder.SetNetworkId(0).Complete(Context));
    }

    [Fact]
    public void MixedExplicitOutputsFailEvenWithoutChange()
    {
        var builder = Payment().SetFee(1_000_000)
            .AddOutput(new TransactionOutput(Change, 4_000_000))
            .AddOutput(new TransactionOutput(MainnetAddress(), 5_000_000));
        Assert.Throws<InvalidOperationException>(() => builder.Complete(Context));
    }

    [Fact]
    public void CollateralLimitCountsDistinctReferencesBeforeSizing()
    {
        Assert.Equal(3U, Parameters.MaxCollateralInputs);
        var collateral = Enumerable.Range(1, 4)
            .Select(i => new TransactionInput(Input.TransactionId, (uint)i)).ToArray();
        var resolved = collateral.Select(input => new Utxo(input, Context.Resolved.Single().Output));
        var ctx = new CompletionContext(Parameters, Context.Resolved.Concat(resolved));
        var builder = Payment().AddCollateral(collateral[0]);
        foreach (var input in collateral.Take(3)) builder.AddCollateral(input);
        var body = Transaction.FromBytes(builder.Complete(ctx).ToBytes()).Value.Body.Value;
        Assert.Equal(3, body.Collateral.Count);
        var error = Assert.Throws<InvalidOperationException>(() => builder.AddCollateral(collateral[3]).Complete(ctx));
        Assert.Contains("collateral", error.Message);
        Assert.Contains("3", error.Message);
    }

    [Fact]
    public void ReservedDestinationNetworkIsRejected()
    {
        var address = Change.ToArray();
        address[0] = 0x02;
        Assert.Throws<InvalidOperationException>(() => Payment().SetChangeAddress(new Bytes(address)).Complete(Context));
    }
}
