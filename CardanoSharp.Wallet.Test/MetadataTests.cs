using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using System.Numerics;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class MetadataTests
{
    [Fact]
    public void DeepMetadataDecodeEncodeCompareHashUsesStack()
    {
        var bytes = Enumerable.Repeat((byte)0x81, 16053).Append((byte)0).ToArray();
        var value = Metadatum.FromBytes(bytes);
        Assert.Equal(bytes, value.ToBytes());
        var copy = Metadatum.FromBytes(bytes);
        Assert.True(value.Equals(copy));
        Assert.Equal(value.GetHashCode(), copy.GetHashCode());
        bytes[^1] = 1;
        Assert.False(value.Equals(Metadatum.FromBytes(bytes)));
    }

    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Metadata", file);

    [Fact]
    public void ShelleyMetadataEditReplacesWrapperAndBodyHash()
    {
        var bytes = File.ReadAllText(Fixture("ReferenceSources/test_data-shelley3.tx")).Trim().HexToByteArray();
        var imported = Transaction.FromBytes(bytes);
        Assert.Equal(bytes, imported.ToBytes());
        var tx = imported.Value;
        Assert.Equal("c220e20cc480df9ce7cd871df491d7390c6a004b9252cf20f45fc3c968535b4a", tx.Id.ToString());
        var aux = tx.AuxiliaryData;
        var chain = Manifest.GetProperty("chain");
        Assert.Equal(chain.GetProperty("body").GetString(), tx.Body.ToBytes().ToStringHex());
        Assert.Equal(chain.GetProperty("auxiliary").GetString(), aux.ToBytes().ToStringHex());
        Assert.Equal(chain.GetProperty("hash").GetString(), aux.GetHash().ToString());
        Assert.True(aux.HasOriginalBytes);
        Assert.Equal(tx.Body.Value.AuxiliaryDataHash, aux.GetHash());
        var map = Assert.IsType<MetadatumMap>(aux.Value.Metadata[1]);
        Assert.Equal(new MetadatumText("abc123000"), map[new MetadatumText("vote_id")]);
        var edited = tx.AddMetadata(1, new MetadatumText("string md"));
        Assert.False(edited.AuxiliaryData.HasOriginalBytes);
        Assert.Equal("a10169737472696e67206d64", edited.AuxiliaryData.ToBytes().ToStringHex());
        Check("edit", edited with { WitnessSet = new TransactionWitnessSet().ToRaw() });
        Assert.NotEqual(tx.Id, edited.Id);
        Assert.Equal(edited.AuxiliaryData.GetHash(), Transaction.FromBytes(edited.ToBytes()).Value.Body.Value.AuxiliaryDataHash);
        Assert.Null(edited.WithAuxiliaryData(null).Body.Value.AuxiliaryDataHash);
    }

    private static Transaction Empty() => new Transaction(TransactionBody.FromBytes("a3008001800200".HexToByteArray()),
        new TransactionWitnessSet().ToRaw());

    [Fact]
    public void ObjectMetadataUsesBasicConversions()
    {
        var tx = Empty().AddMetadata(42, new Dictionary<string, object> { ["9"] = "0xdeadbeef", ["n"] = ulong.MaxValue });
        Check("object", tx);
        var map = Assert.IsType<MetadatumMap>(Transaction.FromBytes(tx.ToBytes()).Value.AuxiliaryData.Value.Metadata[42]);
        Assert.Equal(new MetadatumBytes(new Bytes("deadbeef".HexToByteArray())), map[new MetadatumInt(9)]);
        Assert.Equal(new MetadatumInt(ulong.MaxValue), map[new MetadatumText("n")]);
    }

    [Fact]
    public void ObjectMetadataKeepsNumericAndNulTerminatedKeysDistinct()
    {
        var tx = Empty().AddMetadata(42, new Dictionary<string, int> { ["1"] = 1, ["1\0"] = 2 });
        var decoded = Transaction.FromBytes(tx.ToBytes()).Value;
        var map = Assert.IsType<MetadatumMap>(decoded.AuxiliaryData.Value.Metadata[42]);
        Assert.Equal(2, map.Entries.Count);
        Assert.Equal(new MetadatumInt(1), map[1]);
        Assert.Equal(new MetadatumInt(2), map["1\0"]);
        Assert.Equal(decoded.AuxiliaryData.GetHash(), decoded.Body.Value.AuxiliaryDataHash);
    }

    [Fact]
    public void DetailedPairsAndArbitraryBytesRoundTrip()
    {
        var input = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        var chunks = Metadatum.ChunkedBytes(input);
        Assert.Equal(Manifest.GetProperty("chunks").GetString(), chunks.ToBytes().ToStringHex());
        Assert.Equal(Manifest.GetProperty("joined").GetString(), chunks.DecodeChunkedBytes().ToStringHex());
        Assert.Equal(input, chunks.DecodeChunkedBytes());
        Assert.Throws<FormatException>(() => new MetadatumList(new Metadatum[] { "text" }).DecodeChunkedBytes());
        var pairs = Metadatum.FromBytes("a201020103".HexToByteArray());
        var json = pairs.ToJson(MetadataJsonSchema.DetailedSchema);
        Assert.Equal(pairs, Metadatum.FromJson(json, MetadataJsonSchema.DetailedSchema));
        Assert.Equal(new MetadatumInt(2), ((MetadatumMap)pairs)[1]);
    }

    [Fact]
    public void V3AuxiliaryScriptUsesKey4()
    {
        var script = PlutusScript.FromRawBytes(Language.PlutusV3, new byte[] { 1 });
        var tx = Empty().WithAuxiliaryData(new AuxiliaryData { PlutusScripts = new[] { script } });
        Assert.Equal("d90103a2028004814101", tx.AuxiliaryData.ToBytes().ToStringHex());
        Check("key4", tx);
        var decoded = Transaction.FromBytes(tx.ToBytes()).Value;
        Assert.True(decoded.AuxiliaryData.Value.PreferAlonzoFormat);
        Assert.Equal(script, Assert.Single(decoded.AuxiliaryData.Value.PlutusScripts));
        Assert.Equal(decoded.AuxiliaryData.GetHash(), decoded.Body.Value.AuxiliaryDataHash);
    }

    private static readonly JsonElement Manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Fixture("execution.json")));

    private static void Check(string name, Transaction tx)
    {
        var expected = Manifest.GetProperty("cases").GetProperty(name);
        Assert.Equal(expected.GetProperty("aux").GetString(), tx.AuxiliaryData.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("hash").GetString(), tx.Body.Value.AuxiliaryDataHash.ToString());
        Assert.Equal(expected.GetProperty("body").GetString(), tx.Body.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("tx").GetString(), tx.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("id").GetString(), tx.Id.ToString());
        var decoded = Transaction.FromBytes(tx.ToBytes());
        Assert.Equal(tx, decoded.Value);
        Assert.Equal(tx.AuxiliaryData.ToBytes(), decoded.Value.AuxiliaryData.Value.ToBytes());
    }

    [Fact]
    public void MetadataArtifactsAndGeneratorMatchManifestDigests()
    {
        foreach (var entry in Manifest.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(entry.Value.GetString(), System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Fixture(entry.Name))).ToStringHex());
    }

    [Fact]
    public void CslMetadataSerializeAndAlonzoRoundTrip()
    {
        var data = new AuxiliaryData();
        Check("empty", Empty().WithAuxiliaryData(data));
        data = data.AddMetadata(100, "string md");
        Check("bare", Empty().WithAuxiliaryData(data));
        Check("prefer", Empty().WithAuxiliaryData(data with { PreferAlonzoFormat = true }));
        data = data with { NativeScripts = new[] { new TimelockStart(20) } };
        Check("allegra", Empty().WithAuxiliaryData(data));
        var script = PlutusScript.FromRawBytes(Language.PlutusV1, Enumerable.Repeat((byte)61, 29).ToArray());
        Check("alonzo", Empty().WithAuxiliaryData(data with { PlutusScripts = new[] { script } }));
    }

    private static PlutusScript ScriptFor(int version, byte last = 17) =>
        PlutusScript.FromCborBytes((Language)(version - 1), ("4e4d010000332222200512001200" + last.ToString("x2")).HexToByteArray());

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("123")]
    public void CslAuxiliaryDataRoundtrip(string versions)
    {
        var data = new AuxiliaryData
        {
            NativeScripts = new[] { new TimelockStart(1234556) },
            PlutusScripts = versions.Select(x => ScriptFor(x - '0')).ToArray()
        };
        Check("round" + versions, Empty().WithAuxiliaryData(data).AddMetadata(42, new { test = 148 }));
    }

    [Fact]
    public void AuxiliaryScriptsKeepMultiplicityAndOrder()
    {
        var scripts = new[] { 3, 1, 2 }.SelectMany(v => new[] { ScriptFor(v, 1), ScriptFor(v, 2), ScriptFor(v, 1) }).ToArray();
        var tx = Empty().WithAuxiliaryData(new AuxiliaryData { PlutusScripts = scripts });
        scripts[0] = null;
        Check("repeated", tx);
        var decoded = Transaction.FromBytes(tx.ToBytes()).Value.AuxiliaryData.Value;
        Assert.Equal(9, decoded.PlutusScripts.Count);
        var key = new ScriptPubkey(new Bytes("01efb5788e8713c844dfd32b2e91de1e309fefffd555f827cc9ee164".HexToByteArray()));
        var native = new NativeScript[] { key, new ScriptNOfK(1, new[] { key }), key };
        Check("nativeRepeated", Empty().WithAuxiliaryData(new AuxiliaryData { NativeScripts = native }));
        Assert.Equal(2, new TransactionWitnessSet { NativeScripts = native }.NativeScripts.Count);
    }

    [Fact]
    public void CslJsonExamples()
    {
        foreach (var example in Manifest.GetProperty("json").EnumerateArray())
        {
            var schema = Enum.Parse<MetadataJsonSchema>(example.GetProperty("mode").GetString());
            var value = Metadatum.FromJson(example.GetProperty("input").GetString(), schema);
            Assert.Equal(example.GetProperty("cbor").GetString(), value.ToBytes().ToStringHex());
            var output = example.GetProperty("output").GetString();
            if (example.GetProperty("name").GetString() == "ordering")
            {
                using var expected = JsonDocument.Parse(output);
                using var actual = JsonDocument.Parse(value.ToJson(schema));
                Assert.Equal(expected.RootElement.EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())),
                    actual.RootElement.EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())));
                continue;
            }
            Assert.Equal(output, value.ToJson(schema));
            var map = Assert.IsType<MetadatumMap>(value);
            if (map.Entries[0].Key is MetadatumList key)
            {
                Assert.Equal(new MetadatumInt(5), map[key]);
                var inner = Assert.IsType<MetadatumMap>(key.Items[0]);
                Assert.Equal(new MetadatumText("world"), inner["hello"]);
                Assert.Equal(new MetadatumInt(-7), inner[5]);
                Assert.Throws<FormatException>(() => value.ToJson(MetadataJsonSchema.BasicConversions));
            }
            else
            {
                Assert.Equal(new MetadatumInt(5), map[9]);
                Assert.Equal("deadbeef", Assert.IsType<MetadatumBytes>(map["8badf00d".HexToByteArray()]).Value.ToString());
                var list = Assert.IsType<MetadatumList>(Assert.IsType<MetadatumMap>(map["obj"])["a"]);
                Assert.Equal(new MetadatumInt(2), Assert.IsType<MetadatumMap>(list.Items[0])[5]);
                Assert.Empty(Assert.IsType<MetadatumMap>(list.Items[1]).Entries);
            }
        }
    }

    [Fact]
    public void CslDuplicateInputKeepsEveryPair()
    {
        var input = Manifest.GetProperty("duplicate").GetString();
        var map = Assert.IsType<MetadatumMap>(Metadatum.FromBytes(input.HexToByteArray()));
        Assert.NotEqual(Manifest.GetProperty("cslDuplicate").GetString(), input);
        Assert.Equal(input, map.ToBytes().ToStringHex());
        Assert.Equal(4, Assert.IsType<MetadatumMap>(map[5]).Entries.Count);
    }

    [Theory]
    [InlineData("00", "00")]
    [InlineData("1863", "1863")]
    [InlineData("20", "20")]
    [InlineData("3863", "3863")]
    [InlineData("43010203", "43010203")]
    [InlineData("5f4201024103ff", "43010203")]
    [InlineData("63616263", "63616263")]
    [InlineData("7f6161626263ff", "63616263")]
    [InlineData("8100", "8100")]
    [InlineData("a10001", "a10001")]
    [InlineData("bf0001ff", "a10001")]
    [InlineData("a201820043010203616bbf2063616263ff", "a201820043010203616ba12063616263")]
    public void PallasLeavesAndContainers(string input, string fresh) =>
        Assert.Equal(fresh, Metadatum.FromBytes(input.HexToByteArray()).ToBytes().ToStringHex());

    [Theory]
    [InlineData("bf00ff")]
    [InlineData("a100")]
    [InlineData("f6")]
    [InlineData("f5")]
    [InlineData("c249010000000000000000")]
    [InlineData("c34100")]
    [InlineData("61ff")]
    public void RejectsDanglingKeysAndForeignTypes(string input) =>
        Assert.Throws<FormatException>(() => Metadatum.FromBytes(input.HexToByteArray()));

    [Theory]
    [InlineData("a20000180001")]
    [InlineData("a12000")]
    [InlineData("d90103a200a000a0")]
    [InlineData("d90103a10580")]
    [InlineData("81a0")]
    [InlineData("83a08080")]
    [InlineData("d90103a1048100")]
    public void InvalidAuxiliaryData(string input) =>
        Assert.Throws<FormatException>(() => AuxiliaryData.FromBytes(input.HexToByteArray()));

    [Fact]
    public void ConstructorBoundsAllowHistoricalDecode()
    {
        var limit = BigInteger.One << 64;
        Assert.Throws<ArgumentOutOfRangeException>(() => new MetadatumInt(limit));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MetadatumInt(-limit - 1));
        Assert.Equal(new MetadatumInt(-limit), Metadatum.FromBytes("3bffffffffffffffff".HexToByteArray()));
        Assert.Equal(new MetadatumInt(ulong.MaxValue), Metadatum.FromBytes("1bffffffffffffffff".HexToByteArray()));
        Metadatum[] scalars = { 1, long.MinValue, ulong.MaxValue, new string('é', 32), new byte[64] };
        foreach (var value in scalars) Assert.Equal(value, Metadatum.FromBytes(value.ToBytes()));
        Assert.Throws<ArgumentOutOfRangeException>(() => (Metadatum)new byte[65]);
        Assert.Throws<ArgumentOutOfRangeException>(() => (Metadatum)(new string('é', 32) + "a"));
        Assert.Throws<System.Text.EncoderFallbackException>(() => new MetadatumText("\ud800"));
        foreach (var prefix in new[] { "5841", "7841" })
        {
            var hex = prefix + string.Concat(Enumerable.Repeat("61", 65));
            Assert.Equal(hex, Metadatum.FromBytes(hex.HexToByteArray()).ToBytes().ToStringHex());
        }
        Assert.Throws<ArgumentException>(() => Empty().Body.Value with { AuxiliaryDataHash = new Bytes(new byte[31]) });
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes("a4008001800200074100".HexToByteArray()));
    }

    [Theory]
    [InlineData("81", "")]
    [InlineData("9f", "ff")]
    [InlineData("a100", "")]
    [InlineData("bf00", "ff")]
    public void PallasDeepShapesThroughEnvelope(string level, string close)
    {
        var bytes = (string.Concat(Enumerable.Repeat(level, 16382)) + "00" + string.Concat(Enumerable.Repeat(close, 16382))).HexToByteArray();
        var value = Metadatum.FromBytes(bytes);
        var tx = Empty().AddMetadata(1, value);
        var decoded = Transaction.FromBytes(tx.ToBytes());
        Assert.Equal(tx.ToBytes(), decoded.ToBytes());
        Assert.Equal(tx.ToBytes(), decoded.Value.ToBytes());
        Assert.True(value.Equals(decoded.Value.AuxiliaryData.Value.Metadata[1]));
        Assert.Throws<FormatException>(() => Metadatum.FromBytes(bytes[..^1]));
    }

    [Fact]
    public void AttachingOriginalBytesHashesThemUntilALabelChanges()
    {
        var hex = Manifest.GetProperty("original").GetString();
        var raw = AuxiliaryData.FromBytes(hex.HexToByteArray());
        var linked = Empty().WithAuxiliaryData(raw);
        Assert.Equal("fa24fe0fbabe906c7febd84f939be8bae46c6b6879a4340d56c3868c880b3db6", linked.Body.Value.AuxiliaryDataHash.ToString());
        var tx = Transaction.FromBytes(linked.ToBytes()).Value;
        var witnesses = Transaction.FromBytes(File.ReadAllText(Fixture("ReferenceSources/test_data-shelley3.tx")).Trim().HexToByteArray()).Value.WitnessSet;
        var replaced = tx with { WitnessSet = witnesses };
        Assert.EndsWith(hex, replaced.ToBytes().ToStringHex());
        Assert.Equal(tx.Id, replaced.Id);
        var edited = replaced.AddMetadata(1, new MetadatumInt(3));
        Assert.Equal("a10103", edited.AuxiliaryData.ToBytes().ToStringHex());
        Assert.NotEqual(raw.GetHash(), edited.Body.Value.AuxiliaryDataHash);
        Assert.Equal(edited.AuxiliaryData.GetHash(), edited.Body.Value.AuxiliaryDataHash);
    }

    [Fact]
    public void AuxiliaryEqualityIgnoresNativeScriptWireEncoding()
    {
        var a = AuxiliaryData.FromBytes("82a081820414".HexToByteArray());
        var b = AuxiliaryData.FromBytes("82a0819f041814ff".HexToByteArray());
        Assert.NotEqual(a.GetHash(), b.GetHash());
        Assert.Equal(a.Value, b.Value);
        Assert.Equal(a.Value.GetHashCode(), b.Value.GetHashCode());
    }

    [Fact]
    public void JsonPreservesIntegerPrecisionAndRejectsInvalidTags()
    {
        const MetadataJsonSchema basic = MetadataJsonSchema.BasicConversions;
        const MetadataJsonSchema detailed = MetadataJsonSchema.DetailedSchema;
        foreach (var number in new[] { "18446744073709551615", "-18446744073709551616", "9007199254740993" })
            Assert.Equal(number, Metadatum.FromJson(number, basic).ToJson(basic));
        foreach (var invalid in new[] { "false", "null", "1.3", "1e2" })
            Assert.Throws<FormatException>(() => Metadatum.FromJson(invalid, basic));
        foreach (var invalid in new[] { "{}", "{\"map\":[{}]}", "{\"bytes\":\"xz\"}", "{\"int\":\"1\"}", "{\"text\":\"x\"}" })
            Assert.Throws<FormatException>(() => Metadatum.FromJson(invalid, detailed));
        Assert.Throws<ArgumentOutOfRangeException>(() => Metadatum.FromJson("\"" + new string('é', 33) + "\"", basic));
        Assert.Equal(new MetadatumText("0xgg"), Metadatum.FromJson("\"0xgg\"", basic));
        Assert.Equal("a20103617a00", Metadatum.FromJson("{\"z\":0,\"01\":2,\"1\":3}", basic).ToBytes().ToStringHex());
    }

    [Fact]
    public void PallasBoundsInputWhileConstructedTreesEncodeIteratively()
    {
        Metadatum value = 0;
        for (var i = 0; i < 20000; i++) value = new MetadatumList(new[] { value });
        var bytes = value.ToBytes();
        Assert.Equal(Enumerable.Repeat((byte)0x81, 20000).Append((byte)0), bytes);
        Assert.Throws<FormatException>(() => Metadatum.FromBytes(bytes));
        Assert.Throws<FormatException>(() => Metadatum.FromBytes(bytes[^16385..]));
        Assert.Equal(bytes[^16384..], Metadatum.FromBytes(bytes[^16384..]).ToBytes());
    }
}
