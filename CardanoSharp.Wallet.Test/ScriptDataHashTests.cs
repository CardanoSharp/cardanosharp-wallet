using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class ScriptDataHashTests
{
    private static JsonElement Read(string file) =>
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ScriptDataHash", file)));

    [Fact]
    public void DatumOnlyUsesA0WithAbsentWitnessKey5()
    {
        var hex = Read("imported-datum-only-absent.stdout").GetProperty("results")[0]
            .GetProperty("originalSlices").GetProperty("witnessHex").GetString()!;
        var witnesses = TransactionWitnessSet.FromBytes(Convert.FromHexString(hex)).Value;
        Assert.Equal(new Bytes(Convert.FromHexString("fd53a28a846ae6ccf8b221d03d4af122b0b3c442089c05b87e3d86c6792b3ef0")),
            witnesses.ScriptDataHash(null, Array.Empty<Language>()));
        Assert.Null(witnesses.Redeemers);
        Assert.Equal(Convert.FromHexString(hex), witnesses.ToBytes());
    }

    private static CostModels Models(JsonElement models) => new(models.EnumerateObject().Select(p =>
        new KeyValuePair<byte, IEnumerable<long>>((byte)Enum.Parse<Language>(p.Name), p.Value.Deserialize<long[]>()!)));

    [Theory]
    [InlineData("execution")]
    [InlineData("all-empty-absent")]
    [InlineData("imported-datum-only-absent")]
    [InlineData("imported-v2-no-datums")]
    [InlineData("constructed-plutusv2-list")]
    [InlineData("constructed-plutusv2-map")]
    [InlineData("constructed-plutusv3-list")]
    [InlineData("constructed-plutusv3-map")]
    public void LedgerDriver(string name)
    {
        var run = Read(name + ".stdout");
        var models = Models(run.GetProperty("effectiveParameters").GetProperty("costModels"));
        var cases = Read(name == "execution" ? "cases.json" : name + ".json").GetProperty("cases");
        int i = 0;
        foreach (var result in run.GetProperty("results").EnumerateArray())
        {
            var input = cases[i++];
            Assert.Equal(input.GetProperty("name").GetString(), result.GetProperty("name").GetString());
            var bytes = Convert.FromHexString(input.GetProperty("transactionHex").GetString()!);
            var tx = Transaction.FromBytes(bytes);
            Assert.Equal(bytes, tx.ToBytes());
            var slices = result.GetProperty("originalSlices");
            Assert.Equal(Convert.FromHexString(slices.GetProperty("bodyHex").GetString()!), tx.Value.Body.ToBytes());
            Assert.Equal(Convert.FromHexString(slices.GetProperty("witnessHex").GetString()!), tx.Value.WitnessSet.ToBytes());
            if (name == "execution")
                Assert.Equal(input.GetProperty("expected").GetProperty("storedKey11Hex").GetString(), tx.Value.Body.Value.ScriptDataHash?.ToString());
            Assert.Equal(result.GetProperty("bodyHash").GetString(), tx.Value.Id.ToString());
            var signed = tx.Value.Sign(PrivateKey.FromBytes(new byte[32]));
            Assert.Equal(tx.Value.Body.ToBytes(), signed.Body.ToBytes());
            Assert.Equal(tx.Value.Id, signed.Id);
            var languages = result.GetProperty("neededLanguages").EnumerateArray().Select(x => Enum.Parse<Language>(x.GetString()!));
            var integrity = result.GetProperty("originalIntegrity");
            var witnesses = tx.Value.WitnessSet.Value;
            Assert.Equal(integrity.GetProperty("hash").GetString(), witnesses.ScriptDataHash(models, languages)?.ToString());
            Assert.Equal(witnesses.ScriptDataHash(models, languages), signed.WitnessSet.Value.ScriptDataHash(models, languages));
            Assert.Equal(integrity.GetProperty("preimageHex").GetString(), witnesses.ScriptDataPreimage(models, languages)?.ToString());
        }
        Assert.Equal(cases.GetArrayLength(), i);
    }

    [Theory]
    [InlineData("map")]
    [InlineData("list")]
    public void ExplicitEmptyFails(string form)
    {
        var name = "imported-datum-only-" + form;
        var hex = Read(name + ".json").GetProperty("cases")[0].GetProperty("transactionHex").GetString()!;
        var witnesses = Transaction.FromBytes(Convert.FromHexString(hex)).Value.WitnessSet.Value;
        Assert.Throws<InvalidOperationException>(() => witnesses.ScriptDataHash(null, Array.Empty<Language>()));
    }

    private static JsonElement Vectors => Read("execution.json").GetProperty("vectors");

    private static TransactionWitnessSet Fresh(JsonElement vector)
    {
        var witnesses = new TransactionWitnessSet();
        if (vector.TryGetProperty("datum", out var datum))
            witnesses = witnesses with { PlutusData = new[] { PlutusData.FromBytes(Convert.FromHexString(datum.GetString()!)) } };
        if (vector.GetProperty("data").ValueKind != JsonValueKind.Null)
        {
            var key = new RedeemerKey(RedeemerTag.Spend, vector.GetProperty("index").GetUInt32());
            var data = PlutusData.FromBytes(Convert.FromHexString(vector.GetProperty("data").GetString()!));
            var units = new ExUnits(vector.GetProperty("memory").GetUInt64(), vector.GetProperty("steps").GetUInt64());
            witnesses = witnesses with { Redeemers = new Redeemers(new Dictionary<RedeemerKey, Redeemer> { [key] = new(data, units) }) };
            Assert.Equal(Convert.FromHexString(vector.GetProperty("redeemers").GetString()!), witnesses.Redeemers.ToBytes());
        }
        return witnesses;
    }

    [Fact]
    public void PinnedSourcesAndCaptures()
    {
        foreach (var item in Read("execution.json").GetProperty("files").EnumerateArray())
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ScriptDataHash", item.GetProperty("file").GetString()!);
            Assert.Equal(item.GetProperty("sha256").GetString(), new Bytes(SHA256.HashData(File.ReadAllBytes(file))).ToString());
        }
    }

    [Theory]
    [InlineData("test_known_plutus_data_hash")]
    [InlineData("test_known_plutus_data_hash_with_no_datums")]
    [InlineData("test_known_plutus_data_hash_2")]
    [InlineData("script_data_hash_no_redeemers")]
    [InlineData("correct_script_data_hash")]
    [InlineData("test_vasil_v1_costmodel_hashing")]
    public void CslFresh(string name)
    {
        var vector = Vectors.EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        var models = Models(vector.GetProperty("models"));
        Assert.Equal(vector.GetProperty("hash").GetString(), Fresh(vector).ScriptDataHash(models, models.Keys.Select(x => (Language)x))?.ToString());
    }

    [Fact]
    public void LanguageViewsUseCanonicalOrderAndKeepEveryCost()
    {
        var models = new CostModels(new Dictionary<byte, IEnumerable<long>> {
            [0] = new long[] { -1 }, [1] = new long[] { 2 }, [2] = new long[] { 3, 4 }, [3] = new long[] { 5 }
        });
        var languages = new[] { Language.PlutusV1, Language.PlutusV3, Language.PlutusV2, Language.PlutusV1 };
        Assert.Equal("a0a3018102028203044100439f20ff", new TransactionWitnessSet().ScriptDataPreimage(models, languages)?.ToString());
    }

    private static Bytes Address(byte header, Bytes hash) => new(new[] { header }.Concat(hash.ToArray()).ToArray());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompleteRetainsOnlyNeededV1AndFailsWithoutItsModel(bool reference)
    {
        var v1 = Vectors[5];
        var v2 = Models(Vectors[1].GetProperty("models"));
        var both = v2.Update(Models(v1.GetProperty("models")));
        var script = PlutusScript.FromRawBytes(Language.PlutusV1, new byte[32]);
        var unused = PlutusScript.FromRawBytes(Language.PlutusV3, new byte[32]);
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var other = new TransactionInput(input.TransactionId, 1);
        var change = Address(0x60, new Bytes(new byte[28]));
        var witnesses = Fresh(v1) with { PlutusScripts = reference ? new[] { unused } : new[] { script, unused } };
        var builder = new TransactionBuilder().AddInput(input).SetChangeAddress(change).SetScriptWitnesses(witnesses);
        if (reference) builder.AddReferenceInput(other);
        CompletionContext Context(CostModels models)
        {
            var p = Parameters;
            return new CompletionContext(new ProtocolParameters(p.Version, p.Fees, models, p.CoinsPerUtxoByte, p.MaxTxSize,
                p.MaxValueSize, p.MaxTxExUnits, p.CollateralPercentage, p.MaxCollateralInputs, p.KeyDeposit, p.PoolDeposit,
                p.DRepDeposit, p.GovActionDeposit), new[] {
                    new Utxo(input, new TransactionOutput(Address(0x70, script.Hash()), 10_000_000)),
                    new Utxo(other, new TransactionOutput(change, new Value(1_000_000), scriptRef: new ScriptRef(script)))
                });
        }
        var ctx = Context(Parameters.CostModels.Update(both));
        var tx = builder.Complete(ctx);
        Assert.Equal(v1.GetProperty("hash").GetString(), tx.Body.Value.ScriptDataHash?.ToString());
        Assert.Equal(witnesses, tx.WitnessSet.Value);
        Assert.Equal(tx.Body.Value.ScriptDataHash, tx.CalculateScriptDataHash(ctx));
        Assert.Equal(tx.MinimumFee(ctx.Parameters.Fees, ctx.Resolved), tx.Body.Value.Fee);
        Assert.Contains("PlutusV1", Assert.Throws<InvalidOperationException>(() => witnesses.ScriptDataHash(v2, new[] { Language.PlutusV1 })).Message);
    }

    private static ProtocolParameters Parameters => ProtocolParameters.FromBlockfrostJson(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fees", "blockfrost.json")));

    [Theory]
    [InlineData(RedeemerTag.Mint)]
    [InlineData(RedeemerTag.Cert)]
    [InlineData(RedeemerTag.Reward)]
    [InlineData(RedeemerTag.Vote)]
    [InlineData(RedeemerTag.Propose)]
    public void BodyPurposeSelectsOnlyTheMatchingScript(RedeemerTag purpose)
    {
        var script = PlutusScript.FromRawBytes(Language.PlutusV3, new byte[] { 1 });
        var hash = script.Hash();
        var account = Address(0xf0, hash);
        var withdrawals = new Dictionary<Bytes, ulong> { [account] = 1 };
        var id = new Bytes(new byte[32]);
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 1);
        body = purpose switch
        {
            RedeemerTag.Mint => body with { Mint = new Mint(new Dictionary<Bytes, MintAssets>
                { [hash] = new(new Dictionary<Bytes, long> { [default] = 1 }) }) },
            RedeemerTag.Cert => body with { Certificates = new[] {
                new Certificate.Registration(new Credential.ScriptHash(hash), 1).ToKeepRaw() } },
            RedeemerTag.Reward => body with { Withdrawals = withdrawals },
            RedeemerTag.Vote => body with { VotingProcedures = new VotingProcedures(
                new VotingProcedure(new Voter.DRepScript(hash), new GovernanceActionId(id, 0), Vote.Yes)) },
            RedeemerTag.Propose => body with { ProposalProcedures = new[] {
                new ProposalProcedure(1, account, new TreasuryWithdrawalsAction(withdrawals, hash), new Anchor("a", id)).ToRaw() } },
            _ => throw new ArgumentException()
        };
        var witnesses = new TransactionWitnessSet
        {
            PlutusScripts = new[] { script, PlutusScript.FromRawBytes(Language.PlutusV1, new byte[] { 2 }) },
            Redeemers = new Redeemers(new Dictionary<RedeemerKey, Redeemer>
                { [new RedeemerKey(purpose, 0)] = new(PlutusData.Integer(42), new ExUnits(1, 2)) })
        };
        var ctx = new CompletionContext(Parameters, Array.Empty<Utxo>());
        var tx = new Transaction(body.ToRaw(), witnesses.ToRaw());
        Assert.Equal(witnesses.ScriptDataHash(ctx.Parameters.CostModels, new[] { Language.PlutusV3 }), tx.CalculateScriptDataHash(ctx));
        Assert.Throws<ArgumentException>(() => (tx with { WitnessSet = (witnesses with { PlutusScripts = null }).ToRaw() })
            .CalculateScriptDataHash(ctx));
    }

    [Fact]
    public void CompleteDatumOnlyRebuildsAfterEditAndOmitsEmpty()
    {
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var change = Address(0x60, new Bytes(new byte[28]));
        var ctx = new CompletionContext(Parameters, new[] { new Utxo(input, new TransactionOutput(change, 10_000_000)) });
        var builder = new TransactionBuilder().AddInput(input).SetChangeAddress(change);
        var original = TransactionWitnessSet.FromBytes(Convert.FromHexString("a10481182a")).Value;
        var tx = builder.SetScriptWitnesses(original).Complete(ctx);
        Assert.Equal(original.ScriptDataHash(null, Array.Empty<Language>()), tx.Body.Value.ScriptDataHash);
        Assert.Equal("a081182aa0", original.ScriptDataPreimage(null, Array.Empty<Language>())?.ToString());
        var edited = original with { PlutusData = new[] { PlutusData.Integer(42) } };
        var fresh = builder.SetScriptWitnesses(edited).Complete(ctx);
        Assert.NotEqual(tx.Body.Value.ScriptDataHash, fresh.Body.Value.ScriptDataHash);
        Assert.Equal(fresh.CalculateScriptDataHash(ctx), fresh.Body.Value.ScriptDataHash);
        Assert.Null(builder.SetScriptWitnesses(new TransactionWitnessSet()).Complete(ctx).Body.Value.ScriptDataHash);
    }

    [Fact]
    public void FreshV1ReplacesTheDriverDatumContainerAndBodyHash()
    {
        var run = Read("execution.stdout");
        var driver = run.GetProperty("results")[0].GetProperty("freshTransaction");
        var tx = Transaction.FromBytes(Convert.FromHexString(driver.GetProperty("transactionHex").GetString()!)).Value;
        var datum = PlutusData.Integer(42);
        var witnesses = new TransactionWitnessSet
        {
            PlutusScripts = tx.WitnessSet.Value.PlutusScripts,
            PlutusData = new[] { datum },
            Redeemers = new Redeemers(new Dictionary<RedeemerKey, Redeemer>
                { [new RedeemerKey(RedeemerTag.Spend, 0)] = new(datum, new ExUnits(1000, 500000)) })
        };
        var models = Models(run.GetProperty("effectiveParameters").GetProperty("costModels"));
        var body = tx.Body.Value.ToBuilder();
        body.ScriptDataHash = witnesses.ScriptDataHash(models, new[] { Language.PlutusV1 });
        var rebuilt = new Transaction(body.Build(), witnesses.ToRaw());
        Assert.NotEqual(tx.Id, rebuilt.Id);
        Assert.Equal(Convert.FromHexString(Read("execution.json").GetProperty("freshV1").GetString()!), rebuilt.ToBytes());
    }

    [Fact]
    public void UnlistedReferencesCannotSupplyScriptsAndNativeScriptsNeedNoView()
    {
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var other = new TransactionInput(input.TransactionId, 1);
        var native = new TimelockStart(1);
        var body = new TransactionBody(new[] { input.ToRaw() }, Array.Empty<KeepRaw<TransactionOutput>>(), 1);
        var tx = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        var spend = new TransactionOutput(Address(0x70, native.Hash()), 1_000_000);
        var provided = new TransactionOutput(spend.Address, spend.Amount, scriptRef: new ScriptRef(native));
        var ctx = new CompletionContext(Parameters, new[] { new Utxo(input, spend), new Utxo(other, provided) });
        Assert.Throws<ArgumentException>(() => tx.CalculateScriptDataHash(ctx));
        Assert.Null(tx.CalculateScriptDataHash(new CompletionContext(Parameters, new[] { new Utxo(input, provided) })));
    }
}
