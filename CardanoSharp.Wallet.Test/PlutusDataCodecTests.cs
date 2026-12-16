using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class PlutusDataCodecTests
{
    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Plutus", name));
    internal static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }
    private static JsonElement Data(string section) => Manifest("plutusData").GetProperty(section);
    private static string Hex(byte[] bytes) => bytes.ToStringHex();
    private static PlutusData Decode(string hex) => PlutusData.FromBytes(hex.HexToByteArray());

    [Fact]
    public void EquivalentDatumFormsKeepDistinctHashes()
    {
        var cases = Data("sameDatum");
        var indefinite = Decode(cases.GetProperty("indefinite").GetProperty("input").GetString());
        var definite = Decode(cases.GetProperty("definite").GetProperty("input").GetString());

        Assert.Equal(indefinite, definite);
        Assert.Equal(indefinite.GetHashCode(), definite.GetHashCode());
        Assert.Equal("ec3028f46325b983a470893a8bdc1b4a100695b635fb1237d301c3490b23e89b", indefinite.Hash().ToString());
        Assert.Equal("816cdf6d4d8cba3ad0188ca643db95ddf0e03cdfc0e75a9550a72a82cb146222", definite.Hash().ToString());
        foreach (var (name, datum) in new[] { ("indefinite", indefinite), ("definite", definite) })
        {
            var expected = cases.GetProperty(name);
            Assert.Equal(expected.GetProperty("input").GetString(), Hex(datum.ToBytes()));
            Assert.Equal(expected.GetProperty("hash").GetString(), datum.Hash().ToString());
            AssertJson(expected.GetProperty("json").GetString(), datum);
            Assert.Equal(expected.GetProperty("rebuilt").GetString(), Hex(Rebuild(datum).ToBytes()));
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("6")]
    [InlineData("7")]
    [InlineData("127")]
    [InlineData("128")]
    [InlineData("1854")]
    [InlineData("18446744073709551615")]
    public void ConstructorAlternativesUseCslTagsAtEveryBoundary(string alternative)
    {
        var expected = Data("constrs").GetProperty(alternative);
        var alt = ulong.Parse(alternative);
        AssertFresh(expected.GetProperty("empty"), PlutusData.Constr(alt));
        AssertFresh(expected.GetProperty("oneField"), PlutusData.Constr(alt, PlutusData.Integer(1)));
    }

    [Fact]
    public void PlutusConstrDataAndEmptyConstrSourcePorts()
    {
        Assert.Equal(Data("plutusConstrData").GetString(), PlutusData.Constr(0).Hash().ToString());
        Assert.Equal("923918e403bf43c34b4ef6b48eb2ee04babed17320d8d1b9ff9ad086e86f44ec", PlutusData.Constr(0).Hash().ToString());
        Assert.Equal(PlutusData.Constr(1), new PlutusConstr(1, new List<PlutusData>()));
    }

    [Fact]
    public void IntegersUseCborIntegersInsideTheirRangeAndBignumsBeyond()
    {
        foreach (var expected in Data("integers").EnumerateObject())
            AssertFresh(expected.Value, PlutusData.Integer(BigInteger.Parse(expected.Name)));
        Assert.Equal("c349010000000000000000", Hex(PlutusData.Integer(BigInteger.Parse("-18446744073709551617")).ToBytes()));
        Assert.Equal("c249010000000000000000", Hex(PlutusData.Integer(BigInteger.Parse("18446744073709551616")).ToBytes()));
        Assert.Equal("1b000000e8d4a51000", Hex(PlutusData.Integer(1000000000000).ToBytes()));
        Assert.Equal("3bffffffffffffffff", Hex(PlutusData.Integer(BigInteger.Parse("-18446744073709551616")).ToBytes()));
        Assert.Equal("3b8000000000000000", Hex(PlutusData.Integer(BigInteger.Parse("-9223372036854775809")).ToBytes()));
        Assert.Equal("3903e7", Hex(PlutusData.Integer(-1000).ToBytes()));
    }

    [Fact]
    public void BytesAreOneStringUpTo64AndChunkedBeyond()
    {
        foreach (var expected in Data("bytes").EnumerateObject())
            AssertFresh(expected.Value, PlutusData.Bytes(expected.Value.GetProperty("value").GetString().HexToByteArray()));
        var write = Data("chunked").GetProperty("bounded_bytes_write_chunked");
        AssertFresh(write, PlutusData.Bytes(write.GetProperty("value").GetString().HexToByteArray()));
        Assert.Equal("5f5840" + string.Concat(Enumerable.Repeat("25", 64)) + "4401020304ff", Hex(PlutusData.Bytes(write.GetProperty("value").GetString().HexToByteArray()).ToBytes()));

        var read = Data("chunked").GetProperty("bounded_bytes_read_chunked");
        var decoded = Assert.IsType<PlutusBytes>(Decode(read.GetProperty("input").GetString()));
        Assert.Equal("736f6d652072616e646f6d20737472696e6701020304", decoded.Value.ToString());
        AssertAccepted(read);
    }

    [Fact]
    public void FreshListsAreDefiniteWhenEmptyAndIndefiniteOtherwise()
    {
        var lists = Data("lists");
        AssertFresh(lists.GetProperty("empty"), PlutusData.List());
        AssertFresh(lists.GetProperty("one"), PlutusData.List(PlutusData.Integer(1)));
        AssertFresh(lists.GetProperty("nested"), PlutusData.List(PlutusData.List(), PlutusData.List(PlutusData.Integer(2))));
        Assert.Equal("80", Hex(PlutusData.List().ToBytes()));
        Assert.Equal("9f01ff", Hex(PlutusData.List(PlutusData.Integer(1)).ToBytes()));
        AssertAccepted(lists.GetProperty("cliDatum"));
        var respect = Data("respectOriginal");
        Assert.Equal(respect.GetProperty("csl").GetString(), Hex(Decode(respect.GetProperty("input").GetString()).ToBytes()));
    }

    [Fact]
    public void FreshMapsAreDefiniteAndGroupValuesByKey()
    {
        var maps = Data("maps");
        AssertFresh(maps.GetProperty("empty"), PlutusData.Map());
        var a = PlutusData.Bytes(new[] { (byte)'A' });
        var b = PlutusData.Bytes(new[] { (byte)'B' });
        AssertFresh(maps.GetProperty("grouped"), new PlutusMap(new[]
        {
            Entry(b, PlutusData.Integer(2)),
            Entry(a, PlutusData.Integer(1), PlutusData.Integer(3))
        }));
        AssertFresh(maps.GetProperty("constrKey"), new PlutusMap(new[] { Entry(PlutusData.Constr(0, PlutusData.Integer(1)), PlutusData.List()) }));
    }

    [Fact]
    public void InterleavedDuplicateKeysKeepOriginalBytesAndRebuildInCslOrder()
    {
        var expected = Data("maps").GetProperty("interleaved");
        var map = Assert.IsType<PlutusMap>(Decode(expected.GetProperty("input").GetString()));
        Assert.Equal(expected.GetProperty("keys").GetInt32(), map.Entries.Count);
        Assert.Equal(new[] { "42", "41" }, map.Entries.Select(x => ((PlutusBytes)x.Key).Value.ToString()));
        Assert.Equal(new BigInteger[] { 1, 3 }, map.Entries[1].Value.Select(x => ((PlutusInteger)x).Value));
        AssertAccepted(expected);
        Assert.Equal(expected.GetProperty("rebuiltMap").GetString(), Hex(new PlutusMap(map.Entries).ToBytes()));
        var pairs = new[] { "A1", "B2", "A3" }.Select(x => new KeyValuePair<PlutusData, PlutusData>(PlutusData.Bytes(new[] { (byte)x[0] }), PlutusData.Integer(x[1] - '0')));
        Assert.Equal(expected.GetProperty("rebuiltMap").GetString(), Hex(PlutusData.Map(pairs.ToArray()).ToBytes()));
    }

    [Theory]
    [InlineData("integerEncodings")]
    [InlineData("bytesChunking")]
    [InlineData("constrTagForms")]
    [InlineData("emptyListEncodings")]
    [InlineData("listEncodings")]
    [InlineData("nestedListEncodings")]
    [InlineData("constrFieldEncodings")]
    [InlineData("mapEncodings")]
    public void MapKeysGroupByValueAndListEncodingLikeCsl(string name)
    {
        var expected = Data("maps").GetProperty("keyIdentity").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var map = Assert.IsType<PlutusMap>(Decode(input));
        Assert.Equal(input, Hex(map.ToBytes()));
        Assert.Equal(expected.GetProperty("keys").GetInt32(), map.Entries.Count);
        Assert.Equal(expected.GetProperty("rebuiltMap").GetString(), Hex(new PlutusMap(map.Entries).ToBytes()));
        Assert.Equal(expected.GetProperty("rebuiltMap").GetString(), Hex(PlutusData.Map(RawPairs(input)).ToBytes()));
    }

    [Fact]
    public void MapConstructionRejectsOnlyKeysCslWouldGroup()
    {
        var definite = Decode("80");
        var indefinite = Decode("9fff");
        Assert.Equal(definite, indefinite);
        var map = new PlutusMap(new[] { Group(definite, PlutusData.Integer(1)), Group(indefinite, PlutusData.Integer(2)) });
        Assert.Equal("a280019fff02", Hex(map.ToBytes()));
        Assert.Throws<ArgumentException>(() => new PlutusMap(new[] { Group(Decode("01"), PlutusData.Integer(1)), Group(Decode("1801"), PlutusData.Integer(2)) }));
    }

    private static KeyValuePair<PlutusData, IReadOnlyList<PlutusData>> Group(PlutusData key, params PlutusData[] values) => new(key, values);

    private static KeyValuePair<PlutusData, PlutusData>[] RawPairs(string mapHex)
    {
        var reader = new System.Formats.Cbor.CborReader(mapHex.HexToByteArray(), System.Formats.Cbor.CborConformanceMode.Lax);
        reader.ReadStartMap();
        var pairs = new List<KeyValuePair<PlutusData, PlutusData>>();
        while (reader.PeekState() != System.Formats.Cbor.CborReaderState.EndMap)
            pairs.Add(new(PlutusData.FromBytes(reader.ReadEncodedValue().ToArray()), PlutusData.FromBytes(reader.ReadEncodedValue().ToArray())));
        reader.ReadEndMap();
        return pairs.ToArray();
    }

    [Theory]
    [InlineData("constrGeneralFormSmall")]
    [InlineData("constrGeneralFormIndefinite")]
    [InlineData("constrGeneralFormIndefiniteFields")]
    [InlineData("constrDefiniteFields")]
    [InlineData("bignumSmall")]
    [InlineData("bignumEmpty")]
    [InlineData("negativeBignumSmall")]
    [InlineData("bignumLeadingZeros")]
    [InlineData("bignumChunked")]
    [InlineData("indefiniteMap")]
    [InlineData("indefiniteEmptyBytes")]
    [InlineData("nonMinimalInteger")]
    [InlineData("nonMinimalBytesHeader")]
    [InlineData("definiteBytes64")]
    public void AlternateEncodingsKeepOriginalBytesUntilRebuilt(string name) => AssertAccepted(Data("variants").GetProperty(name));

    [Theory]
    [InlineData("definiteBytes65")]
    [InlineData("indefiniteChunk65")]
    [InlineData("indefiniteNestedChunk")]
    [InlineData("indefiniteTextChunk")]
    [InlineData("constrGeneralFormOne")]
    [InlineData("constrGeneralFormNegative")]
    [InlineData("constrGeneralFormBigAlternative")]
    [InlineData("tag120")]
    [InlineData("tag128")]
    [InlineData("tag1279")]
    [InlineData("tag1401")]
    [InlineData("tag4")]
    [InlineData("text")]
    [InlineData("float")]
    [InlineData("trueValue")]
    [InlineData("nullValue")]
    [InlineData("undefinedValue")]
    [InlineData("bignumText")]
    [InlineData("bignumChunk65")]
    [InlineData("mapMissingValue")]
    [InlineData("listMissingBreak")]
    public void MalformedDataIsRejectedLikeCsl(string name)
    {
        var expected = Data("variants").GetProperty(name);
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => Decode(expected.GetProperty("input").GetString()));
    }

    [Theory]
    [InlineData("constrGeneralFormThree")]
    [InlineData("setTaggedList")]
    [InlineData("setTaggedConstrFields")]
    public void ShapesOutsideTheLedgerGrammarAreRejectedThoughCslAcceptsThem(string name)
    {
        var expected = Data("variants").GetProperty(name);
        Assert.NotEqual("rejected", expected.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => Decode(expected.GetProperty("input").GetString()));
    }

    [Fact]
    public void ChildrenAreReadOnlyAndConstructionCopiesInputs()
    {
        var fields = new PlutusData[] { PlutusData.Integer(1) };
        var constr = new PlutusConstr(0, fields);
        fields[0] = PlutusData.Integer(2);
        Assert.Equal(PlutusData.Integer(1), constr.Fields[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<PlutusData>)constr.Fields)[0] = PlutusData.Integer(3));
        var raw = new byte[] { 1, 2 };
        var bytes = PlutusData.Bytes(raw);
        raw[0] = 9;
        Assert.Equal("0102", bytes.Value.ToString());
        Assert.Throws<ArgumentException>(() => new PlutusConstr(0, new PlutusData[] { null! }));
        Assert.Throws<ArgumentException>(() => new PlutusMap(new[] { Entry(PlutusData.Integer(1)) }));
        Assert.Throws<ArgumentException>(() => new PlutusMap(new[] { Entry(PlutusData.Integer(1), PlutusData.Integer(2)), Entry(PlutusData.Integer(1), PlutusData.Integer(3)) }));
    }

    [Fact]
    public void InlineDatumAndDatumHashOutputsRebuildThroughATransaction()
    {
        var expected = Data("outputs");
        var address = new Bytes("60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc".HexToByteArray());
        var imported = Decode(expected.GetProperty("importedDatum").GetProperty("bytes").GetString());
        Assert.Equal(expected.GetProperty("importedDatum").GetProperty("fresh").GetString(), Hex(Rebuild(imported).ToBytes()));
        var freshDatum = PlutusData.Constr(0, PlutusData.Bytes(Enumerable.Repeat((byte)0x11, 28).ToArray()), PlutusData.List(PlutusData.Integer(1), PlutusData.Integer(2)), PlutusData.Integer(1000000));
        AssertFresh(expected.GetProperty("freshDatum"), freshDatum);

        var inline = new TransactionOutput(address, new Value(2000000), inlineDatum: imported);
        var byHash = new TransactionOutput(address, new Value(3000000), imported.Hash());
        var fresh = new TransactionOutput(address, new Value(2000000), inlineDatum: freshDatum);
        Assert.Equal(expected.GetProperty("inlineOutput").GetString(), Hex(inline.ToRaw().ToBytes()));
        Assert.Equal(expected.GetProperty("hashOutput").GetString(), Hex(byHash.ToRaw().ToBytes()));
        Assert.Equal(expected.GetProperty("freshInlineOutput").GetString(), Hex(fresh.ToRaw().ToBytes()));

        var input = new TransactionInput(new Bytes(Enumerable.Repeat((byte)1, 32).ToArray()), 0);
        var body = new TransactionBody(new[] { input.ToRaw() }, new[] { inline.ToRaw(), byHash.ToRaw(), fresh.ToRaw() }, 200000);
        Assert.Equal(expected.GetProperty("body").GetString(), Hex(body.ToBytes()));
        var transaction = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        Assert.Equal(expected.GetProperty("transaction").GetString(), Hex(transaction.ToBytes()));

        var decoded = Transaction.FromBytes(transaction.ToBytes());
        var output = decoded.Value.Body.Value.Outputs[0].Value;
        Assert.Equal(imported, output.InlineDatum);
        Assert.Equal(expected.GetProperty("decodedOutputDatum").GetString(), Hex(output.InlineDatum!.ToBytes()));
        Assert.Equal(expected.GetProperty("importedDatum").GetProperty("hash").GetString(), output.InlineDatum.Hash().ToString());
        Assert.Equal(output.InlineDatum.Hash(), decoded.Value.Body.Value.Outputs[1].Value.DatumHash);
        var builder = decoded.Value.Body.ToBuilder();
        builder.Fee = 200001;
        var edited = builder.Build();
        Assert.Equal(expected.GetProperty("editedBody").GetString(), Hex(edited.ToBytes()));
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), decoded.Value.Body.GetHash().ToString());
    }

    [Fact]
    public void BoolAndOptionHelpersFollowMeshConventions()
    {
        Assert.Equal(PlutusData.Constr(0), PlutusData.Bool(false));
        Assert.Equal(PlutusData.Constr(1), PlutusData.Bool(true));
        Assert.Equal(PlutusData.Constr(0, PlutusData.Integer(5)), PlutusData.Some(PlutusData.Integer(5)));
        Assert.Equal(PlutusData.Constr(1), PlutusData.None());
        Assert.Equal("d87a80", Hex(PlutusData.Bool(true).ToBytes()));
    }

    [Fact]
    public void PlutusArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }

    internal static KeyValuePair<PlutusData, IReadOnlyList<PlutusData>> Entry(PlutusData key, params PlutusData[] values) => new(key, values);

    internal static PlutusData Rebuild(PlutusData data) => data switch
    {
        PlutusConstr x => new PlutusConstr(x.Alternative, x.Fields.Select(Rebuild)),
        PlutusList x => new PlutusList(x.Items.Select(Rebuild)),
        PlutusMap x => new PlutusMap(x.Entries.Select(e => new KeyValuePair<PlutusData, IReadOnlyList<PlutusData>>(Rebuild(e.Key), e.Value.Select(Rebuild).ToArray()))),
        PlutusInteger x => new PlutusInteger(x.Value),
        PlutusBytes x => new PlutusBytes(x.Value),
        _ => throw new ArgumentException()
    };

    private static void AssertFresh(JsonElement expected, PlutusData built)
    {
        var bytes = expected.GetProperty("bytes").GetString();
        Assert.Equal(bytes, Hex(built.ToBytes()));
        Assert.Equal(expected.GetProperty("hash").GetString(), built.Hash().ToString());
        AssertJson(expected.GetProperty("json").GetString(), built);
        var decoded = Decode(bytes);
        Assert.Equal(built, decoded);
        Assert.Equal(built.GetHashCode(), decoded.GetHashCode());
        Assert.Equal(bytes, Hex(decoded.ToBytes()));
    }

    private static void AssertAccepted(JsonElement expected)
    {
        var input = expected.GetProperty("input").GetString();
        var decoded = Decode(input);
        Assert.Equal(input, expected.GetProperty("csl").GetString());
        Assert.Equal(input, Hex(decoded.ToBytes()));
        Assert.Equal(expected.GetProperty("hash").GetString(), decoded.Hash().ToString());
        AssertJson(expected.GetProperty("json").GetString(), decoded);
        Assert.Equal(expected.GetProperty("rebuilt").GetString(), Hex(Rebuild(decoded).ToBytes()));
        Assert.Equal(decoded, Rebuild(decoded));
    }

    internal static void AssertJson(string cslDetailed, PlutusData data)
    {
        using var document = JsonDocument.Parse(cslDetailed);
        Assert.True(Matches(document.RootElement, data), "Detailed JSON differs: " + cslDetailed);
    }

    private static bool Matches(JsonElement json, PlutusData data)
    {
        switch (data)
        {
            case PlutusConstr constr:
                return json.TryGetProperty("constructor", out var alternative) && ulong.Parse(alternative.GetRawText()) == constr.Alternative &&
                    SameItems(json.GetProperty("fields"), constr.Fields);
            case PlutusList list:
                return json.TryGetProperty("list", out var items) && SameItems(items, list.Items);
            case PlutusMap map:
                if (!json.TryGetProperty("map", out var pairs)) return false;
                var flat = map.Entries.SelectMany(e => e.Value.Select(v => (e.Key, v))).ToArray();
                return pairs.GetArrayLength() == flat.Length &&
                    pairs.EnumerateArray().Zip(flat, (p, f) => Matches(p.GetProperty("k"), f.Key) && Matches(p.GetProperty("v"), f.v)).All(x => x);
            case PlutusInteger integer:
                return json.TryGetProperty("int", out var value) && BigInteger.Parse(value.GetRawText()) == integer.Value;
            case PlutusBytes bytes:
                return json.TryGetProperty("bytes", out var hex) && hex.GetString() == bytes.Value.ToString();
            default:
                return false;
        }
    }

    private static bool SameItems(JsonElement json, IReadOnlyList<PlutusData> items) =>
        json.GetArrayLength() == items.Count && json.EnumerateArray().Zip(items, Matches).All(x => x);
}
