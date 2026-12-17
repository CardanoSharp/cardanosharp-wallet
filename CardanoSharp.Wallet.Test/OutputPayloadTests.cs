using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class OutputPayloadTests
{
    private const string AddressHex = "60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc";
    private static readonly Bytes Address = new(AddressHex.HexToByteArray());
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Payments", "OutputPayloads", name));
    private static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }
    private static KeepRaw<TransactionOutput> Import(string hex) =>
        TransactionBody.FromBytes(("a300800181" + hex + "0200").HexToByteArray()).Value.Outputs[0];
    private static Bytes? OptionalBytes(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : new Bytes(value.GetString().HexToByteArray());
    private static PlutusData? OptionalDatum(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : PlutusData.FromBytes(value.GetString().HexToByteArray());
    private static ScriptRef Reference(string payload)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteTag(CborTag.EncodedCborDataItem);
        writer.WriteByteString(payload.HexToByteArray());
        return new ScriptRef(ScriptRef.FromBytes(writer.Encode()).Script);
    }
    private static string Payload(ScriptRef? reference)
    {
        var reader = new CborReader(reference!.ToBytes(), CborConformanceMode.Lax);
        Assert.Equal(CborTag.EncodedCborDataItem, reader.ReadTag());
        return reader.ReadByteString().ToStringHex();
    }
    private static string Hex(KeepRaw<TransactionOutput> output) => output.ToBytes().ToStringHex();
    private static TransactionInput Input(byte id, uint index = 0) => new(new Bytes(Enumerable.Repeat(id, 32).ToArray()), index);

    [Theory]
    [InlineData("o1")]
    [InlineData("o2")]
    [InlineData("o3")]
    [InlineData("o4")]
    [InlineData("o5")]
    [InlineData("o6")]
    [InlineData("o7")]
    public void BabbageOutputRoundtripMatchesCslAndCarriesPayloadsThroughEdits(string name)
    {
        var expected = Manifest("babbage").GetProperty(name);
        var built = new TransactionOutput(new Bytes(expected.GetProperty("address").GetString().HexToByteArray()),
            new Value(ulong.Parse(expected.GetProperty("coin").GetString())),
            OptionalBytes(expected.GetProperty("datumHash")),
            OptionalDatum(expected.GetProperty("inlineDatum")),
            expected.GetProperty("scriptRef").ValueKind == JsonValueKind.Null ? null : Reference(expected.GetProperty("scriptRef").GetString()));
        Assert.Equal(expected.GetProperty("bytes").GetString(), Hex(built.ToRaw()));

        var decoded = Import(expected.GetProperty("bytes").GetString());
        Assert.Equal(built, decoded.Value);
        Assert.Equal(built.GetHashCode(), decoded.Value.GetHashCode());
        Assert.Equal(expected.GetProperty("bytes").GetString(), Hex(decoded));

        var edited = decoded.Replace(new TransactionOutput(decoded.Value.Address,
            new Value(ulong.Parse(expected.GetProperty("editedCoin").GetString())),
            decoded.Value.DatumHash, decoded.Value.InlineDatum, decoded.Value.ScriptRef));
        Assert.Equal(expected.GetProperty("edited").GetString(), Hex(edited));
    }

    [Fact]
    public void InlineDatumAndScriptRefSurviveNestedCoinEditWithCslBodyBytesAndHashes()
    {
        var expected = Manifest("payloadEdit");
        var bytes = expected.GetProperty("body").GetString().HexToByteArray();
        var body = TransactionBody.FromBytes(bytes);
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal(expected.GetProperty("originalBodyHash").GetString(), body.GetHash().ToString());
        var original = body.Value.Outputs[0];
        Assert.Equal("9f01ff", original.Value.InlineDatum!.ToBytes().ToStringHex());
        Assert.Equal("820082041a0001e240", Payload(original.Value.ScriptRef));
        Assert.Equal(new TimelockStart(123456), original.Value.ScriptRef!.Script);
        Assert.Equal(expected.GetProperty("freshOutput").GetString(), Hex(original.Replace(original.Value)));

        var builder = body.ToBuilder();
        builder.Outputs[0] = original.Replace(new TransactionOutput(original.Value.Address, new Value(4800001),
            inlineDatum: original.Value.InlineDatum, scriptRef: original.Value.ScriptRef));
        var edited = builder.Build();
        Assert.Equal(expected.GetProperty("editedBody").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
        Assert.Same(body.Value.Outputs[1], edited.Value.Outputs[1]);
    }

    [Fact]
    public void ContainerFormFollowsCslForDecodedNewAndEditedOutputs()
    {
        var cases = Manifest("containers");
        string Expected(string name) => cases.GetProperty(name).GetProperty("bytes").GetString();
        string From(string name) => cases.GetProperty(name).GetProperty("from").GetString();
        var hash = new Bytes(Enumerable.Repeat((byte)0x22, 32).ToArray());
        var zero = PlutusData.Integer(0);

        foreach (var name in new[] { "decodedMapPayment", "decodedMapDatumHash", "decodedMapInline" })
        {
            Assert.Equal("map", cases.GetProperty(name).GetProperty("format").GetString());
            var decoded = Import(From(name));
            Assert.Equal(From(name), Hex(decoded));
            Assert.Equal(Expected(name), Hex(decoded.Replace(decoded.Value)));
        }

        Assert.Equal(Expected("newPayment"), Hex(new TransactionOutput(Address, new Value(4800000)).ToRaw()));
        Assert.Equal(Expected("newInline"), Hex(new TransactionOutput(Address, new Value(4800000), inlineDatum: zero).ToRaw()));

        var map = Import(From("editedMapSetDatumHash"));
        Assert.Equal(Expected("editedMapSetDatumHash"), Hex(map.Replace(new TransactionOutput(map.Value.Address, map.Value.Amount, hash))));
        var array = Import(From("editedArraySetInline"));
        Assert.Equal(Expected("editedArraySetInline"), Hex(array.Replace(new TransactionOutput(array.Value.Address, array.Value.Amount, inlineDatum: zero))));
        Assert.Equal(Expected("editedArraySetScriptRef"), Hex(array.Replace(new TransactionOutput(array.Value.Address, array.Value.Amount,
            scriptRef: new ScriptRef(new TimelockStart(123456))))));
    }

    [Fact]
    public void PayloadShapesCslRejectsAreRejected()
    {
        foreach (var rejected in Manifest("outputRejects").EnumerateObject())
            Assert.Throws<FormatException>(() => Import(rejected.Value.GetString()));
    }

    [Fact]
    public void PayloadBytesAreKeptWhereCslNormalizesOrTruncates()
    {
        var lenient = Manifest("cslLenient");
        var indefinite = lenient.GetProperty("nativeScriptIndefinite");
        var output = Import(indefinite.GetProperty("input").GetString());
        Assert.Equal("9f0082041a0001e240ff", Payload(output.Value.ScriptRef));
        Assert.Equal(indefinite.GetProperty("input").GetString(), Hex(output.Replace(output.Value)));
        Assert.NotEqual(indefinite.GetProperty("csl").GetString(), Hex(output.Replace(output.Value)));

        var trailing = lenient.GetProperty("datumTrailingBytes");
        Assert.NotEqual("rejected", trailing.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => Import(trailing.GetProperty("input").GetString()));
    }

    [Fact]
    public void PayloadConstructionEnforcesTheSameBoundary()
    {
        var hash = new Bytes(Enumerable.Repeat((byte)0x22, 32).ToArray());
        var zero = PlutusData.Integer(0);
        Assert.Throws<ArgumentException>(() => new TransactionOutput(Address, new Value(1), hash, zero));
        foreach (var script in new[] { "00", "82044100", "83014100", "820100", "8200820404" + "00" })
            Assert.Throws<FormatException>(() => Reference(script));
        Assert.Throws<ArgumentNullException>(() => new ScriptRef(null!));
        var output = new TransactionOutput(Address, new Value(1), inlineDatum: PlutusData.Constr(0));
        Assert.Equal("d87980", output.InlineDatum!.ToBytes().ToStringHex());
        Assert.NotEqual(output, new TransactionOutput(Address, new Value(1)));
    }

    [Theory]
    [InlineData("tagged")]
    [InlineData("untagged")]
    [InlineData("emptyTagged")]
    [InlineData("emptyUntagged")]
    [InlineData("indefiniteUntagged")]
    [InlineData("indefiniteTagged")]
    public void InputSetsFollowCslTagDuplicateAndEmptyRules(string name)
    {
        var expected = Manifest("inputSets").GetProperty(name);
        var bytes = expected.GetProperty("body").GetString().HexToByteArray();
        var body = TransactionBody.FromBytes(bytes);
        Assert.Equal(expected.GetProperty("inputs").EnumerateArray().Select(x => x.GetString()),
            body.Value.Inputs.Select(x => x.ToBytes().ToStringHex()));
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal(expected.GetProperty("originalBodyHash").GetString(), body.GetHash().ToString());
        Assert.Equal(expected.GetProperty("fresh").GetString(), body.ToBuilder().Build().ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("duplicateTagged", 3)]
    [InlineData("duplicateUntagged", 3)]
    public void DuplicateInputsDecodeLikeCslAndKeepOriginalBytes(string name, int wireCount)
    {
        var csl = Manifest("inputSets").GetProperty(name);
        var bytes = csl.GetProperty("body").GetString().HexToByteArray();
        var body = TransactionBody.FromBytes(bytes);
        Assert.Equal(wireCount - 1, body.Value.Inputs.Count);
        Assert.Equal(csl.GetProperty("inputs").EnumerateArray().Select(x => x.GetString()),
            body.Value.Inputs.Select(x => x.ToBytes().ToStringHex()));
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal(csl.GetProperty("originalBodyHash").GetString(), body.GetHash().ToString());
        Assert.Equal(csl.GetProperty("fresh").GetString(), body.ToBuilder().Build().ToBytes().ToStringHex());
    }

    [Fact]
    public void InputSetTagsOtherThan258AreRejected()
    {
        foreach (var rejected in Manifest("inputRejects").EnumerateObject())
            Assert.Throws<FormatException>(() => TransactionBody.FromBytes(rejected.Value.GetString().HexToByteArray()));
    }

    [Fact]
    public void ConstructedInputsDropLaterDuplicatesLikeCslAdd()
    {
        Assert.Equal(new[] { true, false, true }, Manifest("duplicateAdd").EnumerateArray().Select(x => x.GetBoolean()));
        var body = new TransactionBody(new[] { Input(1).ToRaw(), Input(1).ToRaw(), Input(2).ToRaw() }, Array.Empty<KeepRaw<TransactionOutput>>(), 0);
        Assert.Equal(new[] { Input(1), Input(2) }, body.Inputs.Select(x => x.Value));
        var builder = body.ToBuilder();
        builder.Inputs.Add(Input(2).ToRaw());
        Assert.Equal(2, builder.Build().Value.Inputs.Count);
    }

    [Fact]
    public void TxInputsRoundTripSourcePort()
    {
        var expected = Manifest("sourceBodies").GetProperty("tx_inputs_round_trip");
        var body = new TransactionBody(new[] { Input(1).ToRaw(), Input(2).ToRaw(), Input(3).ToRaw() }, Array.Empty<KeepRaw<TransactionOutput>>(), 0);
        var bytes = body.ToBytes();
        Assert.Equal(expected.GetProperty("body").GetString(), bytes.ToStringHex());
        Assert.Contains(expected.GetProperty("inputs").GetString(), bytes.ToStringHex());
        var decoded = TransactionBody.FromBytes(bytes);
        Assert.Equal(body, decoded.Value);
        Assert.Equal(bytes, decoded.ToBuilder().Build().ToBytes());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), decoded.GetHash().ToString());
    }

    [Fact]
    public void TestTxBodyRoundtripSourcePortAtSupportedFields()
    {
        var expected = Manifest("sourceBodies").GetProperty("test_tx_body_roundtrip");
        var address = new Bytes(expected.GetProperty("address").GetString().HexToByteArray());
        var body = new TransactionBody(new[] { Input(0).ToRaw() }, new[] { new TransactionOutput(address, 1000000).ToRaw() }, 1234567, 12345678);
        AssertSourceBody(expected, body);
    }

    [Fact]
    public void TransactionRoundTripTestSourcePortAtSupportedFields()
    {
        var expected = Manifest("sourceBodies").GetProperty("transaction_round_trip_test");
        var address = new Bytes(expected.GetProperty("address").GetString().HexToByteArray());
        var update = new HistoricalUpdate(new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>(), 1).ToRaw();
        var body = new TransactionBody(new[] { Input(1).ToRaw() }, new[] { new TransactionOutput(address, 1000001).ToRaw() }, 1000002, 1000003, update);
        AssertSourceBody(expected, body);
    }

    private static void AssertSourceBody(JsonElement expected, TransactionBody body)
    {
        Assert.Equal(expected.GetProperty("body").GetString(), body.ToBytes().ToStringHex());
        var decoded = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray());
        Assert.Equal(body, decoded.Value);
        Assert.Equal(body.GetHashCode(), decoded.Value.GetHashCode());
        Assert.Equal(expected.GetProperty("body").GetString(), decoded.Value.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), decoded.GetHash().ToString());
    }

    [Fact]
    public void PallasTokenOutputOutputsMatchItsCrossCheck()
    {
        var tx = System.Text.Encoding.ASCII.GetString(Fixture("token_output.tx")).Trim().HexToByteArray();
        var fields = new Dictionary<ulong, byte[]>();
        var reader = new CborReader(tx, CborConformanceMode.Lax);
        reader.ReadStartArray();
        reader.ReadStartMap();
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            var key = reader.ReadUInt64();
            fields.Add(key, reader.ReadEncodedValue().ToArray());
        }
        Assert.Equal(new ulong[] { 0, 1, 2, 3, 8 }, fields.Keys);

        var transaction = Transaction.FromBytes(tx);
        Assert.Equal(tx, transaction.ToBytes());
        Assert.True(transaction.Value.IsValid);
        Assert.Null(transaction.Value.AuxiliaryData);
        Assert.Equal(new TransactionWitnessSet(), transaction.Value.WitnessSet.Value);
        var body = transaction.Value.Body;
        Assert.Equal(1UL, body.Value.ValidityIntervalStart);
        Assert.Equal(new[] { ("d3c742ca3c01719349ff3d969651e78802f93ebae48fc9c43ca247374e372aa6", 1u), ("df4f3e2f340764a40834d3a54d32a159f97fcdacc4d780b860e7b626b80fcf2d", 2u) },
            body.Value.Inputs.Select(x => (x.Value.TransactionId.ToString(), x.Value.Index)).OrderBy(x => x.Item1));
        Assert.Equal(182617UL, body.Value.Fee);
        Assert.Equal(124418634UL, body.Value.Ttl);

        const string datumAddress = "00dd996ca1174aa2e32dbbad88046b440ff563a3cde0716a56865400c6b5c562bdedfb6d283af13b35a63556c0d4acc5ea01069f96e7975a6b";
        const string changeAddress = "006864e676b09a8e5a6d8fac297f7e7f6dd9e2fae27bdd5e7b2aac24e08a49fde31d74eb97199efb297c375da5f6876596198360af927cd37a";
        const string inlineDatum = "d8799fa145627974657358383439356362343666393066643538623434656363633939623136306561343138326566313764663434636237646561633438303430656261ff";
        var policy = new Bytes("c35ca45f0a48f857063665fdd83b8703110fce2abb88188760c0c2ef".HexToByteArray());
        var name = new Bytes("001bc280021c22239e3a0d64bdb158e1563b2ac4b8be3a2b5d89c7ef7104790d".HexToByteArray());
        Value Token(ulong coin, ulong quantity) => new(coin, new MultiAsset(new Dictionary<Bytes, Assets>
            { [policy] = new Assets(new Dictionary<Bytes, ulong> { [name] = quantity }) }));
        var expected = new[]
        {
            new TransactionOutput(new Bytes(datumAddress.HexToByteArray()), Token(1599010, 12), inlineDatum: PlutusData.FromBytes(inlineDatum.HexToByteArray())),
            new TransactionOutput(new Bytes(changeAddress.HexToByteArray()), 6786790345),
            new TransactionOutput(new Bytes(changeAddress.HexToByteArray()), Token(2706249, 605))
        };
        Assert.Equal(expected, body.Value.Outputs.Select(x => x.Value));

        var csl = Manifest("tokenOutput").GetProperty("outputs").EnumerateArray().ToArray();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(csl[i].GetProperty("fresh").GetString(), Hex(expected[i].ToRaw()));
            Assert.Equal(Hex(body.Value.Outputs[i]), Hex(expected[i].ToRaw()));
        }
        Assert.Equal("map", csl[0].GetProperty("format").GetString());
        Assert.Equal(Manifest("tokenOutput").GetProperty("validityStart").GetString(), body.Value.ValidityIntervalStart.ToString());
    }

    [Fact]
    public void OutputPayloadArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }
}
