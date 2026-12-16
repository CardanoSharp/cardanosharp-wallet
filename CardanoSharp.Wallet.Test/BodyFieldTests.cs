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

public class BodyFieldTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Transactions", name));
    private static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }
    private static Bytes HexBytes(string hex) => new(hex.HexToByteArray());
    private static Bytes FakeBytes32(byte x) => new(new byte[] { x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4 });
    private static Bytes KeyHash(byte x) => new(FakeBytes32(x).ToArray().Take(28).ToArray());
    private static Bytes Reward(byte network, byte x) => new(new[] { (byte)(0xe0 | network) }.Concat(KeyHash(x).ToArray()).ToArray());
    private static Bytes Repeat(byte x, int count) => new(Enumerable.Repeat(x, count).ToArray());
    private static Bytes Address(int index) => HexBytes(Manifest("fakeBaseAddresses").GetProperty(index.ToString()).GetString());
    private static KeepRaw<TransactionInput> Input(byte id, uint index = 0) => new TransactionInput(Repeat(id, 32), index).ToRaw();
    private static Mint MintOf(params (Bytes Policy, (Bytes Name, long Amount)[] Assets)[] policies) =>
        new(policies.Select(p => new KeyValuePair<Bytes, MintAssets>(p.Policy,
            new MintAssets(p.Assets.Select(a => new KeyValuePair<Bytes, long>(a.Name, a.Amount))))));
    private static Dictionary<Bytes, ulong> WithdrawalsOf(params (Bytes Account, ulong Amount)[] entries)
    {
        var result = new Dictionary<Bytes, ulong>();
        foreach (var (account, amount) in entries) result.Add(account, amount);
        return result;
    }

    [Fact]
    public void WithdrawalAboveUInt32SurvivesFeeEdit()
    {
        var expected = Manifest("bodies").GetProperty("withdrawalAboveUInt32");
        var account = HexBytes(expected.GetProperty("account").GetString());
        var body = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray());
        Assert.Equal(4294967301UL, body.Value.Withdrawals[account]);

        var builder = body.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        var edited = builder.Build();

        Assert.Equal(4294967301UL, edited.Value.Withdrawals[account]);
        Assert.Equal(expected.GetProperty("editedBody").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
    }

    [Fact]
    public void TransactionRoundTripTestSourcePortAtBodyFields()
    {
        var update = new HistoricalUpdate(new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>(), 1).ToRaw();
        var body = new TransactionBody(new[] { Input(1) }, new[] { new TransactionOutput(Address(2), 1000001).ToRaw() }, 1000002, 1000003, update)
        {
            Withdrawals = WithdrawalsOf((Reward(0, 9), 1000010)),
            ValidityIntervalStart = 1000004,
            Mint = MintOf((Repeat(3, 28), new[] { (Repeat(4, 32), 1000003L) })),
            ReferenceInputs = new[] { Input(7) },
            Collateral = new[] { Input(6) },
            RequiredSigners = new[] { KeyHash(5) },
            NetworkId = 0,
            CollateralReturn = new TransactionOutput(Address(4), 1000005).ToRaw(),
            TotalCollateral = 1000006,
            Donation = 1000007,
            CurrentTreasuryValue = 1000008
        };
        AssertSourceBody(Manifest("bodies").GetProperty("transaction_round_trip_test"), body);
    }

    [Fact]
    public void TestTxBodyRoundtripSourcePortIsComplete()
    {
        var body = new TransactionBody(new[] { Input(0) }, new[] { new TransactionOutput(Address(1), 1000000).ToRaw() }, 1234567, 12345678)
        {
            CollateralReturn = new TransactionOutput(Address(2), 1000000).ToRaw(),
            TotalCollateral = 1234
        };
        AssertSourceBody(Manifest("bodies").GetProperty("test_tx_body_roundtrip"), body);
    }

    [Fact]
    public void InsertionOrderSignedMintBoundsAndPayloadCollateralReturnMatchCsl()
    {
        var expected = Manifest("bodies").GetProperty("ordered");
        var collateralReturn = TransactionBody.FromBytes(("a400800180020010" + expected.GetProperty("fields").GetProperty("collateralReturn").GetString()).HexToByteArray()).Value.CollateralReturn;
        var body = new TransactionBody(new[] { Input(1) }, Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            Withdrawals = WithdrawalsOf((Reward(1, 10), ulong.MaxValue), (Reward(0, 9), 1)),
            Mint = MintOf(
                (Repeat(3, 28), new[] { (HexBytes("0101"), long.MaxValue), (HexBytes("02"), long.MinValue), (new Bytes(Array.Empty<byte>()), -1L) }),
                (Repeat(2, 28), new[] { (Repeat(4, 32), 1L) })),
            ValidityIntervalStart = ulong.MaxValue,
            Collateral = new[] { Input(9, 1), Input(8) },
            RequiredSigners = new[] { KeyHash(7), KeyHash(6) },
            ReferenceInputs = new[] { Input(5), Input(4, 3) },
            NetworkId = 1,
            CollateralReturn = collateralReturn,
            TotalCollateral = 0,
            CurrentTreasuryValue = 0,
            Donation = 1
        };
        AssertSourceBody(expected, body);
        Assert.Equal(new[] { Repeat(3, 28), Repeat(2, 28) }, body.Mint.Entries.Keys);
        Assert.Equal(new[] { "", "02", "0101" }, body.Mint.Entries[Repeat(3, 28)].Entries.Keys.Select(x => x.ToString()));
        Assert.Equal(new[] { Reward(1, 10), Reward(0, 9) }, body.Withdrawals.Keys);
    }

    [Theory]
    [InlineData("transaction_round_trip_test")]
    [InlineData("ordered")]
    public void UnrelatedEditPreservesEveryPopulatedField(string name)
    {
        var expected = Manifest("bodies").GetProperty(name);
        var original = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray());
        var builder = original.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        var edited = builder.Build();

        Assert.Equal(expected.GetProperty("editedBody").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
        AssertFields(expected.GetProperty("fields"), edited.Value);
        Assert.Equal(original.Value with { Fee = edited.Value.Fee }, edited.Value);
        Assert.Same(original.Value.CollateralReturn, edited.Value.CollateralReturn);
        Assert.Equal(original.Value.Collateral, edited.Value.Collateral);
        Assert.Equal(original.Value.ReferenceInputs, edited.Value.ReferenceInputs);
        Assert.Equal(expected.GetProperty("body").GetString(), original.ToBytes().ToStringHex());
    }

    [Fact]
    public void LookupsUseEqualRewardAccountAndPolicyBytes()
    {
        var body = TransactionBody.FromBytes(Manifest("bodies").GetProperty("ordered").GetProperty("body").GetString().HexToByteArray()).Value;
        var account = new Bytes(Reward(1, 10).ToArray());
        var policy = new Bytes(Enumerable.Repeat((byte)3, 28).ToArray());
        Assert.Equal(ulong.MaxValue, body.Withdrawals[account]);
        Assert.True(body.Mint.Entries.ContainsKey(policy));
        Assert.Equal(long.MinValue, body.Mint.Entries[policy].Entries[new Bytes(new byte[] { 2 })]);
        Assert.Equal(-1L, body.Mint.Entries[policy].Entries[new Bytes(Array.Empty<byte>())]);
        Assert.Equal(new[] { Reward(1, 10), Reward(0, 9) }, body.Withdrawals.ToArray().Select(x => x.Key));
        Assert.Equal(new[] { Repeat(3, 28), Repeat(2, 28) }, body.Mint.Entries.ToList().Select(x => x.Key));
        Assert.Equal(new[] { Reward(1, 10), Reward(0, 9) }, body.ToBuilder().Withdrawals.ToArray().Select(x => x.Key));
    }

    [Fact]
    public void AbsentFieldsStayNullAndPresentZeroesStayPresent()
    {
        var minimal = TransactionBody.FromBytes("a3008001800200".HexToByteArray()).Value;
        Assert.Null(minimal.Withdrawals);
        Assert.Null(minimal.ValidityIntervalStart);
        Assert.Null(minimal.Mint);
        Assert.Null(minimal.Collateral);
        Assert.Null(minimal.RequiredSigners);
        Assert.Null(minimal.NetworkId);
        Assert.Null(minimal.CollateralReturn);
        Assert.Null(minimal.TotalCollateral);
        Assert.Null(minimal.ReferenceInputs);
        Assert.Null(minimal.CurrentTreasuryValue);
        Assert.Null(minimal.Donation);
        Assert.Equal("a300d901028001800200", minimal.ToBytes().ToStringHex());

        var variants = Manifest("variants");
        Assert.Equal(0UL, TransactionBody.FromBytes(variants.GetProperty("treasuryZero").GetProperty("input").GetString().HexToByteArray()).Value.CurrentTreasuryValue);
        Assert.Equal(0UL, TransactionBody.FromBytes(variants.GetProperty("totalCollateralZero").GetProperty("input").GetString().HexToByteArray()).Value.TotalCollateral);
        Assert.Equal((byte)0, TransactionBody.FromBytes("a40080018002000f00".HexToByteArray()).Value.NetworkId);
    }

    [Fact]
    public void CurrentTreasuryValueIsIndependentOfDonation()
    {
        var empty = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0);
        var treasuryOnly = empty with { CurrentTreasuryValue = 5 };
        var donationOnly = empty with { Donation = 5 };
        var both = treasuryOnly with { Donation = 7 };
        Assert.Null(treasuryOnly.Donation);
        Assert.Null(donationOnly.CurrentTreasuryValue);
        Assert.NotEqual(treasuryOnly, donationOnly);
        Assert.Equal("a400d9010280018002001505", treasuryOnly.ToBytes().ToStringHex());
        Assert.Equal("a400d9010280018002001605", donationOnly.ToBytes().ToStringHex());
        Assert.Equal("a500d90102800180020015051607", both.ToBytes().ToStringHex());

        var decoded = TransactionBody.FromBytes(both.ToBytes());
        var builder = decoded.ToBuilder();
        builder.CurrentTreasuryValue = 0;
        Assert.Equal(7UL, builder.Build().Value.Donation);
        Assert.Equal(0UL, builder.Build().Value.CurrentTreasuryValue);
        builder.Donation = null;
        Assert.Equal("a400d9010280018002001500", builder.Build().ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("0d", "tagged")]
    [InlineData("0d", "untagged")]
    [InlineData("0d", "indefiniteUntagged")]
    [InlineData("0d", "indefiniteTagged")]
    [InlineData("0e", "tagged")]
    [InlineData("0e", "untagged")]
    [InlineData("0e", "indefiniteUntagged")]
    [InlineData("0e", "indefiniteTagged")]
    [InlineData("12", "tagged")]
    [InlineData("12", "untagged")]
    [InlineData("12", "indefiniteUntagged")]
    [InlineData("12", "indefiniteTagged")]
    public void BodySetsAcceptPermittedFormsAndRebuildTagged(string key, string form)
    {
        AssertAcceptedVariant(Manifest("sets").GetProperty(key).GetProperty(form));
    }

    [Theory]
    [InlineData("0d", "emptyTagged", true)]
    [InlineData("0d", "emptyUntagged", true)]
    [InlineData("0d", "duplicateTagged", true)]
    [InlineData("0d", "duplicateUntagged", true)]
    [InlineData("0d", "tag259", false)]
    [InlineData("0e", "emptyTagged", true)]
    [InlineData("0e", "emptyUntagged", true)]
    [InlineData("0e", "duplicateTagged", true)]
    [InlineData("0e", "duplicateUntagged", true)]
    [InlineData("0e", "tag259", false)]
    [InlineData("12", "emptyTagged", true)]
    [InlineData("12", "emptyUntagged", true)]
    [InlineData("12", "duplicateTagged", true)]
    [InlineData("12", "duplicateUntagged", true)]
    [InlineData("12", "tag259", false)]
    public void BodySetsRejectEmptyDuplicateAndWrongTagForms(string key, string form, bool cslAccepts)
    {
        AssertRejectedVariant(Manifest("sets").GetProperty(key).GetProperty(form), cslAccepts);
    }

    [Theory]
    [InlineData("withdrawalsInWireOrder")]
    [InlineData("withdrawalsIndefinite")]
    [InlineData("mintWireOrder")]
    [InlineData("mintInt64Max")]
    [InlineData("mintIndefinite")]
    [InlineData("validityStartMax")]
    [InlineData("networkIdMainnet")]
    [InlineData("collateralReturnMap")]
    [InlineData("totalCollateralZero")]
    [InlineData("treasuryZero")]
    [InlineData("treasuryMax")]
    [InlineData("donationOne")]
    public void FieldVariantsDecodeKeepOriginalBytesAndRebuildLikeCsl(string name)
    {
        AssertAcceptedVariant(Manifest("variants").GetProperty(name));
    }

    [Theory]
    [InlineData("withdrawalsEmpty", true)]
    [InlineData("withdrawalsDuplicate", false)]
    [InlineData("withdrawalsEnterpriseKey", false)]
    [InlineData("withdrawalsShortKey", false)]
    [InlineData("withdrawalsNegative", false)]
    [InlineData("mintZero", true)]
    [InlineData("mintEmpty", true)]
    [InlineData("mintEmptyAssets", true)]
    [InlineData("mintDuplicatePolicy", true)]
    [InlineData("mintDuplicateAsset", false)]
    [InlineData("mintAboveInt64", true)]
    [InlineData("mintBelowInt64", true)]
    [InlineData("mintShortPolicy", false)]
    [InlineData("mintLongAssetName", false)]
    [InlineData("networkIdTwo", false)]
    [InlineData("withdrawalsReservedNetwork", true)]
    [InlineData("withdrawalsScriptReservedNetwork", true)]
    [InlineData("donationZero", true)]
    [InlineData("donationNegative", false)]
    public void FieldVariantsOutsideTheLedgerDomainAreRejected(string name, bool cslAccepts)
    {
        AssertRejectedVariant(Manifest("variants").GetProperty(name), cslAccepts);
    }

    [Fact]
    public void ConstructionEnforcesTheSameDomains()
    {
        var empty = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0);
        Assert.Throws<ArgumentException>(() => empty with { Withdrawals = new Dictionary<Bytes, ulong>() });
        Assert.Throws<ArgumentException>(() => empty with { Withdrawals = WithdrawalsOf((new Bytes(new byte[] { 0x60 }.Concat(KeyHash(9).ToArray()).ToArray()), 1)) });
        var headers = Enumerable.Range(0, 256).Where(h =>
        {
            try { _ = empty with { Withdrawals = WithdrawalsOf((new Bytes(new[] { (byte)h }.Concat(KeyHash(9).ToArray()).ToArray()), 1)) }; return true; }
            catch (ArgumentException) { return false; }
        });
        Assert.Equal(new[] { 0xe0, 0xe1, 0xf0, 0xf1 }, headers);
        Assert.Throws<ArgumentException>(() => empty with { Collateral = Array.Empty<KeepRaw<TransactionInput>>() });
        Assert.Throws<ArgumentException>(() => empty with { ReferenceInputs = Array.Empty<KeepRaw<TransactionInput>>() });
        Assert.Throws<ArgumentException>(() => empty with { RequiredSigners = Array.Empty<Bytes>() });
        Assert.Throws<ArgumentException>(() => empty with { RequiredSigners = new[] { Repeat(1, 27) } });
        Assert.Throws<ArgumentException>(() => empty with { NetworkId = 2 });
        Assert.Throws<ArgumentException>(() => empty with { Donation = 0 });
        Assert.Throws<ArgumentException>(() => MintOf((Repeat(3, 28), new[] { (Repeat(4, 1), 0L) })));
        Assert.Throws<ArgumentException>(() => MintOf((Repeat(3, 28), Array.Empty<(Bytes, long)>())));
        Assert.Throws<ArgumentException>(() => MintOf());
        Assert.Throws<ArgumentException>(() => MintOf((Repeat(3, 27), new[] { (Repeat(4, 1), 1L) })));
        Assert.Throws<ArgumentException>(() => MintOf((Repeat(3, 28), new[] { (Repeat(4, 33), 1L) })));
        Assert.Throws<ArgumentException>(() => MintOf((Repeat(3, 28), new[] { (Repeat(4, 1), 1L) }), (Repeat(3, 28), new[] { (Repeat(5, 1), 1L) })));

        var deduplicated = empty with
        {
            Collateral = new[] { Input(1), Input(1), Input(2) },
            ReferenceInputs = new[] { Input(3), Input(3) },
            RequiredSigners = new[] { KeyHash(1), KeyHash(1) }
        };
        Assert.Equal(new[] { Input(1).Value, Input(2).Value }, deduplicated.Collateral.Select(x => x.Value));
        Assert.Single(deduplicated.ReferenceInputs);
        Assert.Single(deduplicated.RequiredSigners);
    }

    [Fact]
    public void FreshSetsCarryTag258SourcePorts()
    {
        var forms = Manifest("setForms");
        var inputs = forms.GetProperty("transaction_inputs_set_always_should_be_with_tag");
        var body = new TransactionBody(new[] { Input(1), Input(2), Input(3) }, Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            Collateral = new[] { Input(1), Input(2), Input(3) },
            ReferenceInputs = new[] { Input(1), Input(2), Input(3) }
        };
        var fields = BodyFields(body.ToBytes());
        foreach (var key in new ulong[] { 0, 13, 18 }) Assert.Equal(inputs.GetProperty("set").GetString(), fields[key]);

        var signers = forms.GetProperty("ed25519keyhashes_set_always_should_be_with_tag");
        var withSigners = body with { RequiredSigners = new[] { KeyHash(1), KeyHash(2), KeyHash(3) } };
        Assert.Equal(signers.GetProperty("set").GetString(), BodyFields(withSigners.ToBytes())[14]);

        foreach (var (key, form) in new[] { ("0d", inputs), ("12", inputs), ("0e", signers) })
        {
            var untagged = "a4008001800200" + key + form.GetProperty("untagged").GetString();
            var decoded = TransactionBody.FromBytes(untagged.HexToByteArray());
            Assert.Equal(untagged, decoded.ToBytes().ToStringHex());
            Assert.Equal(form.GetProperty("untaggedReencoded").GetString(), BodyFields(decoded.ToBuilder().Build().ToBytes())[Convert.ToUInt64(key, 16)]);
        }
    }

    [Fact]
    public void TransactionArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        foreach (var input in manifest.RootElement.GetProperty("inputs").EnumerateObject())
            Assert.Equal(input.Value.GetString(), sha.ComputeHash(Fixture(input.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }

    private static void AssertSourceBody(JsonElement expected, TransactionBody body)
    {
        var bytes = expected.GetProperty("body").GetString();
        Assert.Equal(bytes, body.ToBytes().ToStringHex());
        var decoded = TransactionBody.FromBytes(bytes.HexToByteArray());
        Assert.Equal(body, decoded.Value);
        Assert.Equal(body.GetHashCode(), decoded.Value.GetHashCode());
        Assert.Equal(bytes, decoded.Value.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), decoded.GetHash().ToString());
        AssertFields(expected.GetProperty("fields"), decoded.Value);
    }

    private static void AssertAcceptedVariant(JsonElement expected)
    {
        var input = expected.GetProperty("input").GetString();
        Assert.NotEqual("rejected", expected.GetProperty("csl").GetString());
        var decoded = TransactionBody.FromBytes(input.HexToByteArray());
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("inputHash").GetString(), decoded.GetHash().ToString());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
        AssertFields(expected.GetProperty("fields"), decoded.Value);
        var builder = decoded.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        Assert.Equal(expected.GetProperty("editedBody").GetString(), builder.Build().ToBytes().ToStringHex());
    }

    private static void AssertRejectedVariant(JsonElement expected, bool cslAccepts)
    {
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    private static void AssertFields(JsonElement fields, TransactionBody body)
    {
        string? Text(string name) => fields.GetProperty(name).ValueKind == JsonValueKind.Null ? null : fields.GetProperty(name).ToString();
        string[]? List(string name) => fields.GetProperty(name).ValueKind == JsonValueKind.Null ? null : fields.GetProperty(name).EnumerateArray().Select(x => x.GetString()).ToArray();

        var withdrawals = fields.GetProperty("withdrawals");
        if (withdrawals.ValueKind == JsonValueKind.Null) Assert.Null(body.Withdrawals);
        else Assert.Equal(withdrawals.EnumerateArray().Select(x => (x[0].GetString(), x[1].GetString())),
            body.Withdrawals.Select(x => (x.Key.ToString(), x.Value.ToString())));
        Assert.Equal(Text("validityIntervalStart"), body.ValidityIntervalStart?.ToString());
        var mint = fields.GetProperty("mint");
        if (mint.ValueKind == JsonValueKind.Null) Assert.Null(body.Mint);
        else Assert.Equal(
            mint.EnumerateArray().SelectMany(p => p[1].EnumerateArray().Select(a => (p[0].GetString(), a[0].GetString(), a[1].GetString()))),
            body.Mint.Entries.SelectMany(p => p.Value.Entries.Select(a => (p.Key.ToString(), a.Key.ToString(), a.Value.ToString()))));
        Assert.Equal(List("collateral"), body.Collateral?.Select(x => x.ToBytes().ToStringHex()).ToArray());
        Assert.Equal(List("requiredSigners"), body.RequiredSigners?.Select(x => x.ToString()).ToArray());
        Assert.Equal(Text("networkId"), body.NetworkId?.ToString());
        Assert.Equal(Text("collateralReturn"), body.CollateralReturn?.ToBytes().ToStringHex());
        Assert.Equal(Text("totalCollateral"), body.TotalCollateral?.ToString());
        Assert.Equal(List("referenceInputs"), body.ReferenceInputs?.Select(x => x.ToBytes().ToStringHex()).ToArray());
        Assert.Equal(Text("currentTreasuryValue"), body.CurrentTreasuryValue?.ToString());
        Assert.Equal(Text("donation"), body.Donation?.ToString());
    }

    private static Dictionary<ulong, string> BodyFields(byte[] body)
    {
        var reader = new CborReader(body, CborConformanceMode.Lax);
        var result = new Dictionary<ulong, string>();
        reader.ReadStartMap();
        while (reader.PeekState() != CborReaderState.EndMap) result.Add(reader.ReadUInt64(), reader.ReadEncodedValue().ToArray().ToStringHex());
        return result;
    }
}
