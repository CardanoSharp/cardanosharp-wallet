using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class OutputFormTests
{
    private const string AddressHex = "60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc";
    private const string Indefinite = "bf00581d" + AddressHex + "011a00493e00ff";
    private const string Definite = "a200581d" + AddressHex + "011a00493e00";
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Payments", "OutputForms", name));
    private static KeepRaw<TransactionOutput> Import(string hex) =>
        TransactionBody.FromBytes(("a300800181" + hex + "0200").HexToByteArray()).Value.Outputs[0];

    [Fact]
    public void CslIndefiniteMapInspectsPaymentAndPreservesOriginalForm()
    {
        var indefinite = TransactionBody.FromBytes(("a300800181" + Indefinite + "0200").HexToByteArray()).Value.Outputs[0];
        var definite = TransactionBody.FromBytes(("a300800181" + Definite + "0200").HexToByteArray()).Value.Outputs[0];
        Assert.Equal(AddressHex, indefinite.Value.Address.ToString());
        Assert.Equal(4800000UL, indefinite.Value.Coin);
        Assert.Equal(definite.Value, indefinite.Value);
        Assert.Equal(definite.Value.GetHashCode(), indefinite.Value.GetHashCode());
        Assert.Equal(Indefinite, indefinite.ToBytes().ToStringHex());
        Assert.Equal(Definite, definite.ToBytes().ToStringHex());
        Assert.Equal("82581d" + AddressHex + "1a00493e00", indefinite.Replace(indefinite.Value).ToBytes().ToStringHex());
    }

    [Fact]
    public void DatumHashOutputsCompareAcrossFormsAndRebuildAsCslLegacy()
    {
        var hash = new string('2', 64);
        var legacy = "83581d" + AddressHex + "1a00493e005820" + hash;
        var map = "bf0282005820" + hash + "011a00493e0000581d" + AddressHex + "ff";
        var left = TransactionBody.FromBytes(("a300800181" + legacy + "0200").HexToByteArray()).Value.Outputs[0];
        var right = TransactionBody.FromBytes(("a300800181" + map + "0200").HexToByteArray()).Value.Outputs[0];
        Assert.Equal(left.Value, right.Value);
        Assert.Equal(left.Value.GetHashCode(), right.Value.GetHashCode());
        Assert.Equal(map, right.ToBytes().ToStringHex());
        Assert.Equal(legacy, right.Replace(right.Value).ToBytes().ToStringHex());
        Assert.Equal(legacy, left.Replace(left.Value).ToBytes().ToStringHex());
        Assert.NotEqual(new TransactionOutput(left.Value.Address, left.Value.Amount), left.Value);
        Assert.Equal(hash, right.Value.DatumHash.Value.ToString());
    }

    [Fact]
    public void CslLegacyOutputSourcePortsRetainValuesAndBytes()
    {
        var bytes = Fixture("tx_output_deser_lagacy.outputs.cbor");
        var body = TransactionBody.FromBytes(("a3008001" + bytes.ToStringHex() + "0200").HexToByteArray());
        Assert.Equal(6, body.Value.Outputs.Count);
        for (var i = 0; i < 6; i++)
        {
            var output = body.Value.Outputs[i];
            Assert.Equal(435464757UL, output.Value.Coin);
            Assert.Equal(i == 1 || i == 2 || i == 5 ? string.Concat(Enumerable.Repeat("2f", 32)) : null,
                output.Value.DatumHash?.ToString());
            Assert.Equal(output.ToBytes(), output.Value.ToRaw().ToBytes());
        }
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        for (var i = 0; i < 2; i++)
        {
            var raw = Import(Fixture("legacy_output_roundtrip-" + i + ".output.cbor").ToStringHex());
            var expected = manifest.RootElement.GetProperty("cases").GetProperty("legacy-" + i);
            Assert.Equal(expected.GetProperty("address").GetString(), raw.Value.Address.ToString());
            Assert.Equal(1000000UL, raw.Value.Coin);
            Assert.Equal(expected.GetProperty("datumHash").GetString(), raw.Value.DatumHash?.ToString());
            Assert.Equal(raw.Value, Import(raw.Value.ToRaw().ToBytes().ToStringHex()).Value);
            Assert.Equal(raw.ToBytes(), raw.Value.ToRaw().ToBytes());
        }
    }

    [Theory]
    [InlineData("indefinite")]
    [InlineData("definite")]
    [InlineData("hash")]
    public void OutputCoinEditMatchesExecutedCslBytesAndHashes(string name)
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        var expected = manifest.RootElement.GetProperty("cases").GetProperty(name);
        var bytes = Fixture(name + ".body.cbor");
        var body = TransactionBody.FromBytes(bytes);
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal(expected.GetProperty("originalBodyHash").GetString(), body.GetHash().ToString());
        var original = body.Value.Outputs[0];
        Assert.Equal(expected.GetProperty("fresh").GetString(), original.Replace(original.Value).ToBytes().ToStringHex());
        var builder = body.ToBuilder();
        builder.Outputs[0] = original.Replace(new TransactionOutput(original.Value.Address,
            original.Value.Amount with { Coin = 4800001 }, original.Value.DatumHash));
        var edited = builder.Build();
        Assert.Equal(Fixture(name + "-edited.body.cbor"), edited.ToBytes());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
        Assert.Equal(original.Value.DatumHash, edited.Value.Outputs[0].Value.DatumHash);
        Assert.Same(body.Value.Outputs[1], edited.Value.Outputs[1]);
        Assert.Equal(body.Value.Outputs[1].ToBytes(), edited.Value.Outputs[1].ToBytes());
        Assert.Equal(bytes, body.ToBytes());
        var feeBuilder = body.ToBuilder();
        feeBuilder.Fee = 1;
        Assert.Equal(original.ToBytes(), TransactionBody.FromBytes(feeBuilder.Build().ToBytes()).Value.Outputs[0].ToBytes());
    }

    [Fact]
    public void ExactCslMalformedMapSourcePortsAreRejected()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        foreach (var rejected in manifest.RootElement.GetProperty("rejects").EnumerateObject())
            Assert.Throws<FormatException>(() => Import(rejected.Value.GetString()));
    }

    [Theory]
    [InlineData("a10100")]
    [InlineData("a200400100")]
    [InlineData("bf00581d" + AddressHex + "01010102ff")]
    [InlineData("bf00581d" + AddressHex + "01010282005820" + "2222222222222222222222222222222222222222222222222222222222222222" + "0282005820" + "2222222222222222222222222222222222222222222222222222222222222222" + "ff")]
    [InlineData("a300581d" + AddressHex + "0101028100")]
    [InlineData("a300581d" + AddressHex + "01010283005820" + "2222222222222222222222222222222222222222222222222222222222222222" + "00")]
    [InlineData("a300581d" + AddressHex + "0101028200581f" + "22222222222222222222222222222222222222222222222222222222222222")]
    [InlineData("9f581d" + AddressHex + "015820" + "2222222222222222222222222222222222222222222222222222222222222222")]
    [InlineData("84581d" + AddressHex + "015820" + "2222222222222222222222222222222222222222222222222222222222222222" + "00")]
    [InlineData("a300581d" + AddressHex + "0101028201d8184100")]
    [InlineData("a300581d" + AddressHex + "010103d8184100")]
    public void MalformedOrDeferredOutputFieldsFailExplicitly(string hex)
    {
        Assert.Throws<FormatException>(() => Import(hex));
    }

    [Fact]
    public void DatumHashConstructionValidatesWidthAndCopiesCallerBytes()
    {
        var address = new Bytes(AddressHex.HexToByteArray());
        Assert.Throws<ArgumentException>(() => new TransactionOutput(address, new Value(1), default(Bytes)));
        Assert.Throws<ArgumentException>(() => new TransactionOutput(address, new Value(1), new Bytes(new byte[31])));
        var bytes = Enumerable.Repeat((byte)0x22, 32).ToArray();
        var output = new TransactionOutput(address, new Value(1), new Bytes(bytes));
        bytes[0] = 0;
        Assert.Equal(new string('2', 64), output.DatumHash.Value.ToString());
    }

    [Theory]
    [InlineData("9f581d" + AddressHex + "1a00493e00ff")]
    [InlineData("9f581d" + AddressHex + "1a00493e005820" + "2222222222222222222222222222222222222222222222222222222222222222" + "ff")]
    public void IndefiniteLegacyOutputKeepsBytesAndMatchesFreshValue(string hex)
    {
        var output = Import(hex);
        Assert.Equal(4800000UL, output.Value.Coin);
        Assert.Equal(hex, output.ToBytes().ToStringHex());
        var fresh = output.Value.ToRaw();
        Assert.Equal(output.Value, Import(fresh.ToBytes().ToStringHex()).Value);
        Assert.Equal(hex.Contains("5820") ? (byte)0x83 : (byte)0x82, fresh.ToBytes()[0]);
    }

    [Fact]
    public void OutputFormArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }
}
