using CardanoSharp.Wallet.Models.Ledger;
using Xunit;
using CardanoSharp.Wallet.Cbor;
using static CardanoSharp.Wallet.Models.Ledger.PlutusData;

namespace CardanoSharp.Wallet.Test;

public class PlutusJsonTests
{
    [Fact]
    public void BasicConstructorJsonReadsAsMap()
    {
        var datum = Constr(1, Integer(42));
        var basic = datum.ToJson(PlutusJsonSchema.BasicConversions);
        Assert.Equal("{\"constructor\":1,\"fields\":[42]}", basic);
        Assert.IsType<PlutusMap>(FromJson(basic, PlutusJsonSchema.BasicConversions));
        Assert.Equal<PlutusData>(datum, FromJson(datum.ToJson()));
    }

    [Fact]
    public void CslJsonExamples()
    {
        foreach (var example in PlutusDataCodecTests.Manifest("jsonCases").EnumerateArray())
        {
            var mode = example.GetProperty("name").GetString() == "basic" ? PlutusJsonSchema.BasicConversions : PlutusJsonSchema.DetailedSchema;
            var data = FromJson(example.GetProperty("input").GetString()!, mode);
            Assert.Equal(example.GetProperty("bytes").GetString(), new Bytes(data.ToBytes()).ToString());
            Assert.Equal(example.GetProperty("json").GetString(), data.ToJson(mode));
            Assert.Equal(data, FromJson(data.ToJson(mode), mode));
            if (example.GetProperty("name").GetString() == "detailed_duplicated_keys")
                Assert.Throws<System.Text.Json.JsonException>(() => data.ToJson(PlutusJsonSchema.BasicConversions));
        }
    }

    [Theory]
    [InlineData("184467440737095516161234567890")]
    [InlineData("-184467440737095516161234567890")]
    public void IntegersStayExact(string number)
    {
        var datum = FromJson(number, PlutusJsonSchema.BasicConversions);
        Assert.Equal(number, datum.ToJson(PlutusJsonSchema.BasicConversions));
        Assert.Equal("{\"int\":" + number + "}", datum.ToJson());
        Assert.Equal(datum, FromJson(datum.ToJson()));
    }

    [Theory]
    [InlineData("{\"int\":1.2}")]
    [InlineData("{\"int\":\"2\"}")]
    [InlineData("{\"bytes\":\"0x55\"}")]
    [InlineData("{\"map\":[{}]}")]
    [InlineData("{\"constructor\":18446744073709551616,\"fields\":[]}")]
    public void RejectsInvalidDetailedData(string input) =>
        Assert.Throws<System.Text.Json.JsonException>(() => FromJson(input));

    [Fact]
    public void RebuildingInlineOutputUsesFreshDatumBytes()
    {
        var outputs = PlutusDataCodecTests.Manifest("plutusData").GetProperty("outputs");
        var tx = Transaction.FromBytes(System.Convert.FromHexString(outputs.GetProperty("transaction").GetString()!));
        var original = tx.Value.Body.Value.Outputs[0].Value.InlineDatum!;
        var rebuilt = FromJson(original.ToJson());
        Assert.Equal(original, rebuilt);
        var output = tx.Value.Body.Value.Outputs[0].Value;
        var replacement = new TransactionOutput(output.Address, output.Amount, inlineDatum: rebuilt);
        Assert.Equal(outputs.GetProperty("inlineOutput").GetString(), new Bytes(replacement.ToRaw().ToBytes()).ToString());
        var definite = FromBytes(new byte[] { 0x81, 1 });
        Assert.NotEqual(definite.Hash(), FromJson(definite.ToJson()).Hash());
        Assert.Equal(outputs.GetProperty("importedDatum").GetProperty("fresh").GetString(), new Bytes(rebuilt.ToBytes()).ToString());
    }

    [Fact]
    public void AddressConversionsMatchCsl()
    {
        foreach (var example in PlutusDataCodecTests.Manifest("addressCases").EnumerateArray())
        {
            var address = CardanoSharp.Wallet.Models.Addresses.Address.FromHex(example.GetProperty("input").GetString()!);
            var datum = FromAddress(address);
            Assert.Equal(example.GetProperty("bytes").GetString(), new Bytes(datum.ToBytes()).ToString());
            Assert.Equal(example.GetProperty("restored").GetString(), datum.AsAddress(1).ToStringHex());
        }
    }

    [Fact]
    public void DerivedMeshConstructorsAndExplicitTextEncoding()
    {
        Assert.Equal(Constr(0), Bool(false));
        Assert.Equal(Constr(1), Bool(true));
        Assert.Equal(Constr(0, Integer(7)), Some(Integer(7)));
        Assert.Equal(Constr(1), None());
        Assert.Equal(Bytes(new byte[] { 65, 0 }), FromText("A", System.Text.Encoding.Unicode));
    }

    [Fact]
    public void CredentialAndAddressShapesAreStrict()
    {
        var key = new Credential.KeyHash(new Bytes(new byte[28]));
        var payment = FromCredential(key);
        Assert.Equal<Credential>(key, payment.AsCredential());
        foreach (var bad in new PlutusData[] { Integer(1), Constr(2, Bytes(new byte[28])), Constr(1), Constr(0, Bytes(new byte[27])), Some(Integer(2)) })
            Assert.Throws<System.FormatException>(() => bad.AsCredential());
        foreach (var bad in new[] { Constr(1, payment, None()), Constr(0, payment), Constr(0, payment, Constr(1, payment)),
            Constr(0, payment, Some(Constr(2, payment))), Constr(0, payment, Some(Constr(1, Integer(-1), Integer(0), Integer(0)))) })
            Assert.Throws<System.FormatException>(() => bad.AsAddress(0));
    }

    [Fact]
    public void BasicStringsAndKeysUseCslConventions()
    {
        const PlutusJsonSchema basic = PlutusJsonSchema.BasicConversions;
        Assert.Equal("\"0x00ff\"", Bytes(new byte[] { 0, 255 }).ToJson(basic));
        Assert.Equal("\"0x0a\"", Bytes(new byte[] { 10 }).ToJson(basic));
        Assert.Equal("\"hi\"", Bytes(new byte[] { 104, 105 }).ToJson(basic));
        Assert.Equal("{\"1\":2,\"b\":3}", FromJson("{\"b\":3,\"1\":2}", basic).ToJson(basic));
        Assert.Equal("{\"constructor\":18446744073709551615,\"fields\":[]}", Constr(ulong.MaxValue).ToJson());
        Assert.Throws<System.Text.Json.JsonException>(() => FromJson("true", basic));
        Assert.Throws<System.Text.Json.JsonException>(() => FromJson("\"0x7\"", basic));
        Assert.Throws<System.Text.Json.JsonException>(() => FromJson("1e3", basic));
    }

    [Fact]
    public void NetworksAreExplicitAndStakeAddressesAreRejected()
    {
        var payment = Constr(0, Bytes(new byte[28]));
        var datum = Constr(0, payment, None());
        Assert.Equal(0x60, datum.AsAddress(0).GetBytes()[0]);
        Assert.Throws<System.ArgumentOutOfRangeException>(() => datum.AsAddress(16));
        var reward = CardanoSharp.Wallet.Models.Addresses.Address.FromHex("e1" + new string('0', 56));
        Assert.Throws<System.ArgumentException>(() => FromAddress(reward));
    }

    [Theory]
    [InlineData("1_2", "a10c00")]
    [InlineData("1\\u0000", "a142310000")]
    [InlineData("1__2", "a10c00")]
    [InlineData("+01_", "a10100")]
    [InlineData("-1_2", "a12b00")]
    [InlineData("_1", "a1425f3100")]
    [InlineData("-_1", "a1432d5f3100")]
    public void BasicIntegerKeysMatchCsl(string key, string expected)
    {
        var data = FromJson("{\"" + key + "\":0}", PlutusJsonSchema.BasicConversions);
        Assert.Equal(expected, new Bytes(data.ToBytes()).ToString());
    }

    [Fact]
    public void BasicCollisionsValidateEveryValueBeforeLastWins()
    {
        var invalid = FromBytes(System.Convert.FromHexString("a201a1810102413100"));
        Assert.Throws<System.Text.Json.JsonException>(() => invalid.ToJson(PlutusJsonSchema.BasicConversions));
        var valid = FromBytes(System.Convert.FromHexString("a20101413100"));
        Assert.Equal("{\"1\":0}", valid.ToJson(PlutusJsonSchema.BasicConversions));
    }
}
