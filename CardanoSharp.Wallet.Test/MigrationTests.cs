using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.CIPs.CIP2;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using CardanoSharp.Wallet.TransactionBuilding;
using Ledger = CardanoSharp.Wallet.Models.Ledger;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class MigrationTests
{
    private static string Fixture(string path) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", path));
    private static readonly JObject Data = JObject.Parse(Fixture("Complete/vectors.json"));
    private static readonly JToken Exact = Data["vectors"].Single(row => (string)row["mode"] == "exact" && (ulong)row["payment"] == 0);
    private static readonly byte[] Id = Enumerable.Repeat((byte)1, 32).ToArray();
    private static byte[] Address(int i) => Convert.FromHexString((string)Data["addresses"][i]);

    [Fact]
    public void ObsoleteBuildAssemblesWithoutContext()
    {
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0).AddOutput(Address(1), 9_000_000).SetFee(1_000_000);
        var builder = TransactionBuilder.Create.SetBody(body);
        var tx = builder.Build();
        Assert.Equal(Convert.FromHexString((string)Exact["unsigned"]), tx.ToBytes());
        Assert.Equal((string)Exact["id"], tx.Id.ToString());
        body.SetFee(0);
        var free = builder.Build().Body.Value;
        Assert.Equal(0UL, free.Fee);
        Assert.Equal(9_000_000UL, Assert.Single(free.Outputs).Value.Coin);
        Assert.Equal(1_000_000UL, tx.Body.Value.Fee);
    }

    private static Ledger.CompletionContext Context() => new(
        Ledger.ProtocolParameters.FromBlockfrostJson(Fixture("Fees/blockfrost.json")),
        new[] { new Ledger.Utxo(new Ledger.TransactionInput(new Ledger.Bytes(Id), 0),
            new Ledger.TransactionOutput(new Ledger.Bytes(Address(2)), 10_000_000)) });

    [Fact]
    public void CompletionRequiresContextAndHonorsExactFees()
    {
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0);
        var builder = TransactionBuilder.Create.SetBody(body).SetChangeAddress(Address(1));
        Assert.Throws<ArgumentNullException>(() => builder.Complete(null));
        var context = Context();
        Assert.Equal(165237UL, builder.Complete(context).Body.Value.Fee);
        body.SetFee(0);
        Assert.Throws<InvalidOperationException>(() => builder.Complete(context));
        body.SetFee((ulong)Data["rejected"]);
        Assert.Throws<InvalidOperationException>(() => builder.Complete(context));
        body.SetFee(1_000_000);
        var tx = builder.Complete(context);
        Assert.Equal(Convert.FromHexString((string)Exact["unsigned"]), tx.ToBytes());
        Assert.Equal((string)Exact["id"], tx.Id.ToString());
        Assert.Empty(body.Build().TransactionOutputs);
        body.SetMint(TokenBundleBuilder.Create.AddToken(new byte[28], new byte[] { 1 }, 1));
        Assert.Throws<NotSupportedException>(() => builder.Complete(context));
    }

    [Fact]
    public void BuildIncludesExplicitBodyFieldsAndScriptWitnesses()
    {
        var json = Fixture("Migration/execution.json");
        Assert.Equal("0A493E5E2C44C6E5912B2697E64981686E8C1D6CCB3A824B8CF3A0D5F1010460",
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json))));
        var expected = JObject.Parse(json);
        var key = Enumerable.Repeat((byte)2, 28).ToArray();
        var bundle = TokenBundleBuilder.Create.AddToken(key, new byte[] { 3 }, 4);
        var datum = new PlutusDataInt { Value = 5 };
        var script = PlutusV2ScriptBuilder.Create;
        script.SetScript("420607");
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0)
            .AddOutput(Address(1), 1, bundle, new DatumOption { Data = datum },
                new ScriptReference { PlutusV2Script = script.Build() })
            .SetFee(7).SetTtl(8).SetCertificate(CertificateBuilder.Create.SetStakeRegistration(key))
            .SetMint(bundle).SetScriptDataHash(Id).AddCollateralInput(Id, 1).AddRequiredSigner(key)
            .SetNetworkId(0).SetCollateralOutput(Address(1), 10).SetTotalCollateral(11).AddReferenceInput(Id, 2);
        body.Build().TransactionStartInterval = 9;
        var v1 = PlutusV1ScriptBuilder.Create;
        v1.SetScript(new byte[] { 1 });
        var witnesses = TransactionWitnessSetBuilder.Create.AddNativeScript(NativeScriptBuilder.Create.SetKeyHash(key))
            .AddPlutusV1Script(v1).AddPlutusV2Script(script).AddPlutusData(datum)
            .AddRedeemer(new Redeemer { PlutusData = datum, ExUnits = new ExUnits { Mem = 1, Steps = 2 } });
        var aux = AuxiliaryDataBuilder.Create.AddMetadata(673, "hi");
        var tx = TransactionBuilder.Create.SetBody(body).SetWitnesses(witnesses).SetAuxData(aux).Build();
        Assert.Equal((string)expected["id"], tx.Id.ToString());
        Assert.Equal(Convert.FromHexString((string)expected["tx"]), tx.ToBytes());
        Assert.Equal(Convert.FromHexString((string)expected["native"]), witnesses.Build().NativeScripts.Single().GetPolicyId());
        Assert.Equal(Convert.FromHexString((string)expected["v1"]), v1.Build().GetPolicyId());
        Assert.Equal(Convert.FromHexString((string)expected["v2"]), script.Build().GetPolicyId());
        Assert.Equal(Convert.FromHexString((string)expected["datum"]), new DatumOption { Data = datum }.HashDatum());
        Assert.Equal((string)expected["auxHash"], body.SetMetadataHash(aux).Build().MetadataHash);
    }

    [Fact]
    public void VKeySignsAssembledBytesOnly()
    {
        var key = PrivateKey.FromHex((string)Data["signingKey"]);
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0).AddOutput(Address(1), 9_000_000).SetFee(1_000_000);
        var witnesses = TransactionWitnessSetBuilder.Create.AddVKeyWitness(key.GetPublicKey(false), key);
        var builder = TransactionBuilder.Create.SetBody(body).SetWitnesses(witnesses);
        Assert.Equal(Convert.FromHexString((string)Exact["signed"]), builder.Build().ToBytes());
        Assert.Throws<InvalidOperationException>(() => builder.SetChangeAddress(Address(1)).Complete(Context()));
        witnesses.MockVKeyWitness();
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void AddressConstructorsRejectMalformedPayloads()
    {
        Assert.Throws<FormatException>(() => new Models.Addresses.Address(new byte[] { 0x60 }));
        Assert.Throws<FormatException>(() => new Models.Addresses.Address("addr_test", new byte[] { 0x60 }));
        Assert.Throws<FormatException>(() => new Models.Addresses.Address("addr1invalid"));
        var byron = JObject.Parse(Fixture("Signing/vectors.json"))["cases"].First(x => x["base58"] != null);
        Assert.Equal((string)byron["base58"], new Models.Addresses.Address(Convert.FromHexString((string)byron["byron"])).ToString());
    }

    [Fact]
    public void ByteImportKeepsShelleyEnvelope()
    {
        var original = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Foundation", "chain-h14.tx.cbor"));
        var imported = original.DeserializeTransaction();
        Assert.Equal(original, imported.Serialize());
        Assert.Equal("1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8", imported.Value.Id.ToString());
        Assert.Single(imported.Value.Body.Value.Inputs);
    }

    [Fact]
    public void ImportedSignaturesMatchFixedTxAddSignature()
    {
        var vectors = JObject.Parse(Fixture("Signing/vectors.json"));
        var row = vectors["cases"].Single(x => (string)x["name"] == "fixed_tx_add_signature");
        var bytes = Convert.FromHexString((string)row["input"]);
        var imported = bytes.DeserializeTransaction();
        Assert.Equal(bytes, imported.Serialize());
        var signed = imported.Value;
        foreach (var k in vectors["keys"].Take((int)row["count"]))
            signed = signed.Sign(PrivateKey.FromHex((string)k));
        Assert.Equal((string)row["id"], signed.Id.ToString());
        Assert.Equal(Convert.FromHexString((string)row["witnesses"]), signed.WitnessSet.ToBytes());
    }

    [Fact]
    public void SelectionAndFeeForwardsRequireContext()
    {
        var resolved = Context();
        var wallet = new Ledger.CompletionContext(resolved.Parameters, Array.Empty<Ledger.Utxo>(), resolved.Resolved);
        var change = Address(1);
        var body = TransactionBodyBuilder.Create.SetFee(1_000_000);
        Assert.Throws<ArgumentNullException>(() => body.UseLargestFirst(null, change));
        Assert.Throws<ArgumentNullException>(() => body.UseRandomImprove(null, change));
        Assert.Throws<InvalidOperationException>(() => body.RemoveFeeFromChange());
        Assert.Throws<ArgumentNullException>(() => body.RemoveFeeFromChange(null, change));
        var builder = TransactionBuilder.Create.SetBody(body).SetChangeAddress(change);
        Assert.Throws<ArgumentNullException>(() => builder.CalculateAndSetFee(null));
        foreach (var tx in new[] { body.UseLargestFirst(wallet, change), body.UseRandomImprove(wallet, change),
            body.RemoveFeeFromChange(wallet, change), builder.CalculateAndSetFee(wallet) })
        {
            Assert.Equal(Convert.FromHexString((string)Exact["unsigned"]), tx.Serialize());
            Assert.Equal((string)Exact["id"], tx.Id.ToString());
        }
        Assert.Empty(body.Build().TransactionInputs);
    }

    [Fact]
    public void FeeQueriesAndScriptHashRejectMissingProtocolData()
    {
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0).AddOutput(Address(1), 9_000_000).SetFee(1_000_000);
        var tx = TransactionBuilder.Create.SetBody(body).Build();
        Assert.Throws<ArgumentNullException>(() => tx.CalculateFee(null));
        var signed = tx.Sign(PrivateKey.FromHex((string)Data["signingKey"]));
        Assert.Equal(165237UL, signed.CalculateFee(Context()));
        Assert.Throws<InvalidOperationException>(() => body.SetScriptDataHash(null, null));
    }

    [Fact]
    public void WrappedScriptRequiresExactlyOneByteString()
    {
        Assert.Throws<FormatException>(() => PlutusV2ScriptBuilder.Create.SetScript("01"));
        Assert.Throws<FormatException>(() => PlutusV1ScriptBuilder.Create.SetScript("410100"));
        var raw = new byte[] { 0x41, 1 };
        var script = PlutusV2ScriptBuilder.Create.SetScript(raw).Build();
        raw[0] = 0;
        Assert.Equal(new byte[] { 0x41, 1 }, script.script);
    }

    [Fact]
    public void ImportComponentsKeepOriginalWidths()
    {
        var bytes = Convert.FromHexString((string)Exact["body"]);
        var body = bytes.DeserializeTransactionBody();
        Assert.Equal(bytes, body.Serialize());
        Assert.Equal((string)Exact["id"], Ledger.TransactionBodyBytes.GetHash(body).ToString());
        var input = Convert.FromHexString("825820" + Convert.ToHexString(Id) + "1800");
        Assert.Equal(input, input.DeserializeTransactionInput().Serialize());
        var aux = Convert.FromHexString("a11902a1626869").DeserializeAuxiliaryData();
        Assert.Equal("1f0bdddfa37ca25582a0f7892173118670f7ff0c9c2e82e0115be58523751f12",
            Ledger.AuxiliaryDataBytes.GetHash(aux).ToString());
    }

    [Fact]
    public void MutableFeeCallRequiresContextAndReturnsNewTransaction()
    {
        var source = new Models.Transactions.Transaction
        {
            TransactionBody = TransactionBodyBuilder.Create.AddInput(Id, 0).SetFee(1_000_000).Build()
        };
        Assert.Throws<InvalidOperationException>(() => source.CalculateAndSetFee());
        Assert.Throws<ArgumentNullException>(() => source.CalculateAndSetFee(null, Address(1)));
        var tx = source.CalculateAndSetFee(Context(), Address(1));
        Assert.Equal(Convert.FromHexString((string)Exact["unsigned"]), tx.ToBytes());
        Assert.Empty(source.TransactionBody.TransactionOutputs);
        Assert.Null(source.TransactionWitnessSet);
    }

    [Fact]
    public void SpendIndexUsesInputValueAndRejectsMissingInputs()
    {
        var source = new Models.Transactions.Transaction
        {
            TransactionBody = TransactionBodyBuilder.Create.AddInput(Id, 3).AddInput(Id, 1).Build()
        };
        var input = new Models.Transactions.TransactionInput { TransactionId = Id.ToArray(), TransactionIndex = 3 };
        var redeemer = RedeemerBuilder.Create;
        redeemer.SetIndex(source, input);
        Assert.Equal(1U, redeemer.Build().Index);
        input.TransactionIndex = 4;
        Assert.Throws<ArgumentException>(() => redeemer.SetIndex(source, input));
    }

    [Fact]
    public void DirectLedgerExamplesMatchExactPayment()
    {
        var input = new Ledger.TransactionInput(new Ledger.Bytes(Id), 0);
        var destination = new Ledger.Bytes(Address(1));
        var output = new Ledger.TransactionOutput(destination, 9_000_000);
        var explicitBody = new Ledger.TransactionBody(new[] { input.ToRaw() }, new[] { output.ToRaw() }, 1_000_000);
        var assembled = new Ledger.Transaction(explicitBody.ToRaw(), new Ledger.TransactionWitnessSet().ToRaw());
        var completed = new Ledger.TransactionBuilder().AddInput(input).SetChangeAddress(destination)
            .SetFee(1_000_000).Complete(Context());
        foreach (var tx in new[] { assembled, completed })
        {
            Assert.Equal(Convert.FromHexString((string)Exact["unsigned"]), tx.ToBytes());
            Assert.Equal((string)Exact["id"], tx.Id.ToString());
        }
    }

    [Fact]
    public void AssemblyRejectsConflictingFieldsAndStaleSignatures()
    {
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0).AddOutput(Address(1), 9_000_000).SetFee(1_000_000);
        var signed = Ledger.Transaction.FromBytes(Convert.FromHexString((string)Exact["signed"])).Value;
        var witness = signed.WitnessSet.Value.VKeyWitnesses.Single();
        var witnesses = TransactionWitnessSetBuilder.Create;
        witnesses.Build().VKeyWitnesses.Add(new VKeyWitnessBuilder()
            .WithVKey(new PublicKey(witness.VKey.ToArray(), null)).WithSignature(witness.Signature.ToArray()).Build());
        var builder = TransactionBuilder.Create.SetBody(body).SetWitnesses(witnesses);
        Assert.Equal(Convert.FromHexString((string)Exact["signed"]), builder.Build().ToBytes());
        body.SetFee(1);
        Assert.Throws<ArgumentException>(() => builder.Build());
        var aux = AuxiliaryDataBuilder.Create.AddMetadata(673, "hi");
        body.SetMetadataHash(aux);
        aux.AddMetadata(674, "changed");
        Assert.Throws<ArgumentException>(() => TransactionBuilder.Create.SetBody(body).SetAuxData(aux).Build());
    }

    [Fact]
    public void CompletionRequiresChangeDestinationAndRejectsPrebuiltChange()
    {
        var body = TransactionBodyBuilder.Create.AddInput(Id, 0);
        var builder = TransactionBuilder.Create.SetBody(body);
        Assert.Throws<InvalidOperationException>(() => builder.Complete(Context()));
        builder.SetChangeAddress(Address(1));
        body.AddOutput(Address(1), 9_000_000, outputPurpose: Enums.OutputPurpose.Change);
        Assert.Throws<InvalidOperationException>(() => builder.Complete(Context()));
    }
}
