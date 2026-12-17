using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json;
using CardanoSharp.Wallet.Models.Ledger;
using CardanoSharp.Wallet.Cbor;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class FeeTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fees", name);

    [Fact]
    public void WideFeeBodyChangesMinimum()
    {
        using var driver = JsonDocument.Parse(File.ReadAllBytes(Fixture("cases.json")));
        using var execution = JsonDocument.Parse(File.ReadAllBytes(Fixture("execution.stdout")));
        var fees = ProtocolParameters.FromBlockfrostJson(File.ReadAllText(Fixture("blockfrost.json"))).Fees;
        Assert.Equal(Prices, fees);
        foreach (var item in driver.RootElement.GetProperty("cases").EnumerateArray())
        {
            var expected = item.GetProperty("expected");
            var result = execution.RootElement.GetProperty("results").EnumerateArray()
                .Single(r => r.GetProperty("name").GetString() == item.GetProperty("name").GetString());
            var bytes = Convert.FromHexString(item.GetProperty("transactionHex").GetString()!);
            var raw = Transaction.FromBytes(bytes);
            var tx = raw.Value;
            Assert.Equal(bytes, raw.ToBytes());
            Assert.Equal(expected.GetProperty("bodyHex").GetString(), Convert.ToHexString(tx.Body.ToBytes()).ToLowerInvariant());
            Assert.Equal(expected.GetProperty("witnessHex").GetString(), Convert.ToHexString(tx.WitnessSet.ToBytes()).ToLowerInvariant());
            Assert.Equal(result.GetProperty("originalSizedMinimum").GetUInt64(), tx.MinimumFeeWithoutReferenceScripts(fees));
            Assert.Equal(result.GetProperty("ledgerSize").GetInt32(), tx.FeeSize());
            if (item.GetProperty("name").GetString() == "fee-wide")
            {
                Assert.Equal(275771UL, expected.GetProperty("cliBuilderEstimate").GetUInt64());
                Assert.Equal(275947UL, tx.MinimumFeeWithoutReferenceScripts(fees));
            }
            Assert.Equal(expected.GetProperty("storedKey11Hex").GetString(), tx.Body.Value.ScriptDataHash.ToString());
            var rebuilt = tx with { Body = tx.Body.ToBuilder().Build() };
            Assert.Equal(tx.Body.Value.ScriptDataHash, Transaction.FromBytes(rebuilt.ToBytes()).Value.Body.Value.ScriptDataHash);
            Assert.Equal(expected.GetProperty("bodyHashHex").GetString(), tx.Id.ToString());
            Assert.Equal(expected.GetProperty("paidFee").GetUInt64(), tx.Body.Value.Fee);
            Assert.Equal(expected.GetProperty("sizingBytes").GetInt32(), tx.FeeSize());
            Assert.Equal(expected.GetProperty("minimumFee").GetUInt64(), tx.MinimumFeeWithoutReferenceScripts(fees));
        }
    }

    private static readonly Bytes Address = new(Convert.FromHexString("611c616f1acb460668a9b2f123c80372c2adad3583b9c6cd2b1deeed1c"));
    private static readonly FeeParameters Prices = new(44, 155381, new(new(577, 10000), new(721, 10000000)), new(15, 1));

    [Fact]
    public void SixtyThousandBytesAtPrice15Costs1034880()
    {
        var a = new TransactionInput(new Bytes(new byte[32]), 0);
        var b = new TransactionInput(a.TransactionId, 1);
        var body = new TransactionBody(new[] { a.ToRaw() }, new[] { new TransactionOutput(Address, 1000000).ToRaw() }, 200000)
        {
            ReferenceInputs = new[] { a.ToRaw(), b.ToRaw() },
            Collateral = new[] { new TransactionInput(a.TransactionId, 2).ToRaw() }
        };
        var tx = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        var output = new TransactionOutput(Address, new Value(1), scriptRef: new(PlutusScript.FromRawBytes(Language.PlutusV2, new byte[30000])));
        var inputs = new[] { new Utxo(a, output), new Utxo(b, output) };
        Assert.Equal(1034880UL, tx.MinimumFee(Prices, inputs) - tx.MinimumFeeWithoutReferenceScripts(Prices));
        Assert.Throws<ArgumentException>(() => tx.MinimumFee(Prices, new[] { inputs[0] }));
    }

    [Fact]
    public void DatumAndReferenceOutputUsesSerializedSize()
    {
        var script = PlutusScript.FromRawBytes(Language.PlutusV2, Enumerable.Repeat((byte)61, 100).ToArray());
        var output = new TransactionOutput(Address, new Value(0), inlineDatum: new PlutusInteger(42), scriptRef: new(script));
        var funded = output.WithMinCoin(4310);
        Assert.Equal(156, funded.ToRaw().ToBytes().Length);
        Assert.Equal(1361960UL, funded.Coin);
        Assert.Equal(0UL, output.Coin);
        funded.ValidateOutput(4310, 5, 156);
        Assert.Throws<ArgumentException>(() => output.ValidateOutput(4310, 5000, 16384));
        Assert.Throws<ArgumentException>(() => funded.ValidateOutput(4310, 4, 156));
        Assert.Throws<ArgumentException>(() => funded.ValidateOutput(4310, 5, 155));
    }

    [Fact]
    public void KoiosRationalPriceRemainsExact()
    {
        var parameters = ProtocolParameters.FromKoiosJson(File.ReadAllText(Fixture("koios.json")));
        Assert.Equal(new NonnegativeInterval(577, 10000), parameters.Fees.Execution.MemoryPrice);
        Assert.Equal(new NonnegativeInterval(721, 10000000), parameters.Fees.Execution.StepPrice);
        Assert.Equal(4310UL, parameters.CoinsPerUtxoByte);
        Assert.Equal(297, parameters.CostModels.PlutusV3!.Count);
        var context = new CompletionContext(parameters, Array.Empty<Utxo>());
        Assert.Equal(parameters, context.Parameters);
    }

    [Fact]
    public void SlotsFloorOnBothSidesOfEpochAnchor()
    {
        var config = new SlotConfig(100, 50000, 1000);
        Assert.Equal(99UL, config.UnixTimeToSlot(49999));
        Assert.Equal(100UL, config.UnixTimeToSlot(50000));
        Assert.Equal(100UL, config.UnixTimeToSlot(50999));
        Assert.Equal(101UL, config.UnixTimeToSlot(51000));
        Assert.Equal(49000L, config.SlotToUnixTime(99));
        Assert.Throws<ArgumentOutOfRangeException>(() => config.UnixTimeToSlot(-50001));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlotConfig(0, 0, 0));
    }

    private static JsonDocument Vectors() => JsonDocument.Parse(File.ReadAllBytes(Fixture("vectors.json")));

    [Fact]
    public void HistoricalFeesExcludeTheEnvelopeValidityByte()
    {
        using var vectors = Vectors();
        var fees = new FeeParameters(500, 2, Prices.Execution, new(0, 1));
        foreach (var item in vectors.RootElement.GetProperty("historical").EnumerateArray())
        {
            var bytes = Convert.FromHexString(item.GetProperty("hex").GetString()!);
            var tx = Transaction.FromBytes(bytes).Value;
            Assert.Equal(bytes, tx.ToBytes());
            Assert.Equal(item.GetProperty("hash").GetString(), tx.Id.ToString());
            Assert.Equal(item.GetProperty("ledger").GetUInt64(), tx.MinimumFeeWithoutReferenceScripts(fees));
            Assert.Equal(tx.FeeSize(), (tx with { IsValid = false }).FeeSize());
            if (item.GetProperty("name").GetString() == "tx_simple_byron_utxo")
                Assert.True(Assert.Single(tx.WitnessSet.Value.BootstrapWitnesses!).Attributes.Length > 0);
        }
    }

    [Fact]
    public void CslOutputBytesAndAmountsConverge()
    {
        using var vectors = Vectors();
        foreach (var item in vectors.RootElement.GetProperty("outputs").EnumerateArray())
        {
            var hex = item.GetProperty("hex").GetString()!;
            var tx = Transaction.FromBytes(Convert.FromHexString("84a300800181" + hex + "0200a0f5f6")).Value;
            var output = tx.Body.Value.Outputs[0].Value;
            var draft = new TransactionOutput(output.Address, output.Amount with { Coin = ulong.MaxValue },
                output.DatumHash, output.InlineDatum, output.ScriptRef);
            var price = item.GetProperty("cost").GetUInt64();
            var funded = draft.WithMinCoin(price);
            Assert.Equal(item.GetProperty("coin").GetUInt64(), funded.Coin);
            Assert.Equal(Convert.FromHexString(hex), funded.ToRaw().ToBytes());
            funded.ValidateOutput(price, 5000, 16384);
        }
    }

    [Fact]
    public void FeeVectorsUseOneRoundingAndEnforceConwayLimit()
    {
        using var vectors = Vectors();
        foreach (var row in vectors.RootElement.GetProperty("execution").EnumerateArray())
        {
            var v = row.Deserialize<ulong[]>()!;
            var prices = new ExUnitPrices(new(v[2], v[3]), new(v[4], v[5]));
            Assert.Equal(v[6], prices.ExecutionFee(new[] { new ExUnits(v[0], v[1]) }));
        }
        Assert.Equal(1UL, Prices.Execution.ExecutionFee(new[] { new ExUnits(1, 1), new ExUnits(1, 1) }));
        foreach (var row in vectors.RootElement.GetProperty("references").EnumerateArray())
        {
            var v = row.Deserialize<ulong[]>()!;
            var price = new NonnegativeInterval(v[1], v[2]);
            if (v[0] > 204800) Assert.Throws<ArgumentOutOfRangeException>(() => price.ReferenceScriptFee((int)v[0]));
            else Assert.Equal(v[3], price.ReferenceScriptFee((int)v[0]));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new NonnegativeInterval(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Prices.ReferenceScriptPrice.ReferenceScriptFee(204801));
    }

    [Fact]
    public void OriginalAuxiliaryAndWitnessWidthsAffectFee()
    {
        var tx = Transaction.FromBytes(Convert.FromHexString("84a3008001800200bffff5bf011800ff")).Value;
        Assert.Equal(15, tx.FeeSize());
        Assert.Equal(156041UL, tx.MinimumFee(Prices, Array.Empty<Utxo>()));
        Assert.Throws<ArgumentException>(() => tx.Body.Value with { ScriptDataHash = new Bytes(new byte[31]) });
    }

    [Fact]
    public void FoundationAdaOutputUsesSuppliedConwayPrice()
    {
        var bytes = File.ReadAllBytes(Fixture("../Foundation/chain-h14.body.cbor"));
        var output = Assert.Single(TransactionBody.FromBytes(bytes).Value.Outputs).Value;
        Assert.Equal(969750UL, output.WithMinCoin(4310).Coin);
        Assert.Throws<OverflowException>(() => output.WithMinCoin(ulong.MaxValue));
    }

    [Fact]
    public void ResolvedNativeScriptUsesOriginalBytesAndRejectsConflicts()
    {
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var script = NativeScript.FromBytes(Convert.FromHexString("9f0419002aff"));
        var output = new TransactionOutput(Address, new Value(42), scriptRef: new(script));
        var source = new Utxo(input, output);
        var body = new TransactionBody(new[] { input.ToRaw() }, new[] { output.ToRaw() }, 100);
        var tx = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        Assert.Equal(90UL, tx.MinimumFee(Prices, new[] { source, source }) - tx.MinimumFeeWithoutReferenceScripts(Prices));
        var conflict = new Utxo(input, new TransactionOutput(Address, 42));
        Assert.Throws<ArgumentException>(() => tx.MinimumFee(Prices, new[] { source, conflict }));
    }

    [Fact]
    public void BothProviderShapesRetainExactPricesAndCallerState()
    {
        var parameters = ProtocolParameters.FromKoiosJson(File.ReadAllText(Fixture("koios.json")));
        var blockfrost = JsonNode.Parse(File.ReadAllText(Fixture("blockfrost.json")))!;
        blockfrost["price_mem"] = "577/10000";
        blockfrost["price_step"] = "7.21e-5";
        Assert.Equal(parameters, ProtocolParameters.FromBlockfrostJson(blockfrost.ToJsonString()));
        var wallet = new[] { new Utxo(new TransactionInput(new Bytes(new byte[32]), 0), new TransactionOutput(Address, 42)) };
        var stake = new Credential.KeyHash(new Bytes(new byte[28]));
        var deposits = new System.Collections.Generic.Dictionary<Credential, ulong> { [stake] = 99 };
        var context = new CompletionContext(parameters, Array.Empty<Utxo>(), wallet, stakeDeposits: deposits);
        deposits.Clear();
        wallet[0] = null!;
        Assert.Equal(99UL, context.StakeDeposits![stake]);
        Assert.Equal(42UL, Assert.Single(context.Wallet!).Output.Coin);
        Assert.Null(context.Evaluator);
        Assert.Null(context.RegisteredPools);
        Assert.Throws<ArgumentNullException>(() => new CompletionContext(parameters, null!));
    }

    [Theory]
    [InlineData("price_mem", "1/0")]
    [InlineData("price_step", "-1")]
    [InlineData("max_tx_size", "0")]
    [InlineData("protocol_major", "8")]
    [InlineData("max_val_size", "5000.5")]
    [InlineData("coins_per_utxo_size", "4310/byte")]
    public void MalformedContextFailsAtConversion(string key, string value)
    {
        var data = JsonNode.Parse(File.ReadAllText(Fixture("koios.json")))![0]!;
        data[key] = value;
        var error = Record.Exception(() => ProtocolParameters.FromKoiosJson(data.ToJsonString()));
        Assert.True(error is ArgumentException or FormatException);
    }

    [Fact]
    public void PerWordUnitsAndPartialModelsAreRejected()
    {
        var data = JsonNode.Parse(File.ReadAllText(Fixture("blockfrost.json")))!.AsObject();
        data["coins_per_utxo_word"] = 34480;
        data.Remove("coins_per_utxo_size");
        Assert.Contains("coins_per_utxo_size", Assert.Throws<FormatException>(() => ProtocolParameters.FromBlockfrostJson(data.ToJsonString())).Message);
        data["coins_per_utxo_size"] = 4310;
        data["cost_models_raw"]!["PlutusV3"] = new JsonArray(1, 2);
        Assert.Contains("PlutusV3", Assert.Throws<ArgumentException>(() => ProtocolParameters.FromBlockfrostJson(data.ToJsonString())).Message);
        Assert.Throws<FormatException>(() => ProtocolParameters.FromKoiosJson("[]"));
    }

    [Fact]
    public void ArtifactHashesMatchExecution()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Fixture("execution.json")));
        foreach (var file in manifest.RootElement.GetProperty("sha256").EnumerateObject())
            Assert.Equal(file.Value.GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Fixture(file.Name)))).ToLowerInvariant());
    }

    [Fact]
    public void OversizedBundleFailsEvenWithZeroCoinPrice()
    {
        using var vectors = Vectors();
        var hex = vectors.RootElement.GetProperty("tooBig").GetString();
        var tx = Transaction.FromBytes(Convert.FromHexString("84a300800181" + hex + "0200a0f5f6")).Value;
        var output = Assert.Single(tx.Body.Value.Outputs).Value;
        Assert.Throws<ArgumentException>(() => output.ValidateOutput(0, 10, 16384));
    }

    [Fact]
    public void ResolvedSourcesAcrossPurposesMatchBuilderFee()
    {
        var sizes = new[] { 10, 11, 111, 200, 3000, 5000, 10000, 50000, 16000 };
        var inputs = sizes.Select((size, i) => new Utxo(new TransactionInput(new Bytes(new byte[32]), (uint)i),
            new TransactionOutput(Address, new Value(1), scriptRef: new(PlutusScript.FromRawBytes(Language.PlutusV2, new byte[size]))))).ToArray();
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            ReferenceInputs = inputs.Select(x => x.Input.ToRaw()).ToArray()
        };
        var tx = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        var fees = new FeeParameters(44, 155381, Prices.Execution, new(1, 2));
        Assert.Equal(53099UL, tx.MinimumFee(fees, inputs) - tx.MinimumFeeWithoutReferenceScripts(fees));
    }

    [Fact]
    public void NativeScriptEncodingsWithDifferentSizesConflictForOneOutref()
    {
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        Utxo Source(string hex) => new(input, new TransactionOutput(Address, new Value(1),
            scriptRef: new(NativeScript.FromBytes(Convert.FromHexString(hex)))));
        var parameters = ProtocolParameters.FromKoiosJson(File.ReadAllText(Fixture("koios.json")));
        Assert.Throws<ArgumentException>(() => new CompletionContext(parameters, new[] { Source("8204182a"), Source("9f0419002aff") }));
    }

    [Fact]
    public void FreshV1MatchesCslAndRetainedDatumSetMatchesDriverSize()
    {
        using var driver = JsonDocument.Parse(File.ReadAllBytes(Fixture("execution.stdout")));
        var expected = driver.RootElement.GetProperty("results")[0].GetProperty("freshTransaction");
        var original = Transaction.FromBytes(Convert.FromHexString(expected.GetProperty("transactionHex").GetString()!)).Value;
        var body = original.Body.Value;
        var freshBody = new TransactionBody(body.Inputs.Select(x => x.Value.ToRaw()), body.Outputs.Select(x => x.Value.ToRaw()), body.Fee)
        {
            Collateral = body.Collateral!.Select(x => x.Value.ToRaw()).ToArray(),
            ScriptDataHash = body.ScriptDataHash
        };
        var witnesses = new TransactionWitnessSet
        {
            PlutusScripts = original.WitnessSet.Value.PlutusScripts,
            PlutusData = new[] { new PlutusInteger(42) },
            Redeemers = new Redeemers(new System.Collections.Generic.Dictionary<RedeemerKey, Redeemer>
            {
                [new(RedeemerTag.Spend, 0)] = new(new PlutusInteger(42), new ExUnits(1000, 500000))
            })
        };
        var tx = new Transaction(freshBody.ToRaw(), witnesses.ToRaw());
        using var vectors = Vectors();
        Assert.Equal(vectors.RootElement.GetProperty("freshHex").GetString(), Convert.ToHexString(tx.ToBytes()).ToLowerInvariant());
        Assert.Equal(vectors.RootElement.GetProperty("freshHash").GetString(), tx.Id.ToString());
        Assert.Equal(275815UL, tx.MinimumFeeWithoutReferenceScripts(Prices));
        var retained = tx with { WitnessSet = (original.WitnessSet.Value with { Redeemers = witnesses.Redeemers }).ToRaw() };
        Assert.Equal(expected.GetProperty("ledgerSize").GetInt32(), retained.FeeSize());
        Assert.Equal(expected.GetProperty("originalSizedMinimum").GetUInt64(), retained.MinimumFeeWithoutReferenceScripts(Prices));
    }

    [Theory]
    [InlineData("icarus", 152, 162069UL)]
    [InlineData("daedalus", 186, 163565UL)]
    public void BootstrapAttributeBytesAreCharged(string name, int size, ulong fee)
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(Fixture("../Transactions/execution.json")));
        var hex = source.RootElement.GetProperty("bootstrapAttributes").GetProperty(name).GetProperty("witnessSet").GetString();
        var tx = Transaction.FromBytes(Convert.FromHexString("84a3008001800200" + hex + "f5f6")).Value;
        Assert.Equal(size, tx.FeeSize());
        Assert.Equal(fee, tx.MinimumFee(Prices, Array.Empty<Utxo>()));
    }

    [Theory]
    [InlineData(25600, 384000UL)]
    [InlineData(25601, 384018UL)]
    public void PriceFifteenTierBoundary(int bytes, ulong expected) =>
        Assert.Equal(expected, Prices.ReferenceScriptPrice.ReferenceScriptFee(bytes));

    private static KeepRaw<TransactionOutput> DecodeOutput(string hex) =>
        Transaction.FromBytes(Convert.FromHexString("84a300800181" + hex + "0200a0f5f6")).Value.Body.Value.Outputs[0];

    [Theory]
    [InlineData("a200581d", "01", 39, "000d1659", "000d165a", 857690)]
    [InlineData("82581d", "", 37, "000cf4ad", "000cf4ae", 849070)]
    public void RetainedOutputChecksItsOwnCoinAndSizeBoundaries(string prefix, string key, int size,
        string below, string exact, int required)
    {
        var start = prefix + Address + key + "1a";
        var funded = DecodeOutput(start + exact);
        Assert.Equal(size, funded.ToBytes().Length);
        funded.ValidateOutput(4310, 5, (uint)size);
        var error = Assert.Throws<ArgumentException>(() => DecodeOutput(start + below).ValidateOutput(4310, 5, 16384));
        Assert.Contains(required.ToString(), error.Message);
        Assert.Throws<ArgumentException>(() => funded.ValidateOutput(4310, 5, (uint)size - 1));
    }

    [Fact]
    public void RetainedMapNeedsMoreCoinThanTheRebuiltArray()
    {
        var map = DecodeOutput("a200581d" + Address + "011a000cf4ae");
        var rebuilt = map.Value.ToRaw();
        Assert.Equal(37, rebuilt.ToBytes().Length);
        rebuilt.ValidateOutput(4310, 5, 37);
        var error = Assert.Throws<ArgumentException>(() => map.ValidateOutput(4310, 5000, 16384));
        Assert.Contains("857690", error.Message);
    }

    [Theory]
    [InlineData("9f581d", "1b00000000000d165aff")]
    [InlineData("bf011b00000000000d165a00581d", "ff")]
    public void RetainedValueLimitCountsWideCoinEvenWhenMapKeysAreReordered(string prefix, string suffix)
    {
        var output = DecodeOutput(prefix + Address + suffix);
        output.ValidateOutput(0, 9, 16384);
        Assert.Throws<ArgumentException>(() => output.ValidateOutput(0, 8, 16384));
        output.Value.ValidateOutput(0, 5, 16384);
    }
}
