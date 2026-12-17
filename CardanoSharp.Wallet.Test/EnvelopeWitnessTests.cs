using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class EnvelopeWitnessTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Transactions", name));
    private static byte[] Foundation(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Foundation", name));
    private static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }
    private static Bytes HexBytes(string hex) => new(hex.HexToByteArray());
    private static Bytes Repeat(byte x, int count) => new(Enumerable.Repeat(x, count).ToArray());
    private static VKeyWitness FakeVKeyWitness(byte x) => new(Repeat(x, 32), Repeat(x, 64));
    private static BootstrapWitness FakeBootstrapWitness(byte x) => new(Repeat(x, 32), Repeat(x, 64), Repeat(x, 32), Repeat(x, 32));

    [Theory]
    [InlineData("icarus")]
    [InlineData("daedalus")]
    public void BootstrapWitnessRetainsAttributesAndPublicKey(string name)
    {
        var expected = Manifest("bootstrapAttributes").GetProperty(name);
        var bytes = expected.GetProperty("witnessSet").GetString().HexToByteArray();
        var decoded = TransactionWitnessSet.FromBytes(bytes);
        var witness = Assert.Single(decoded.Value.BootstrapWitnesses);
        Assert.Equal(HexBytes(expected.GetProperty("publicKey").GetString()), witness.PublicKey);
        Assert.Equal(HexBytes(expected.GetProperty("signature").GetString()), witness.Signature);
        Assert.Equal(HexBytes(expected.GetProperty("chainCode").GetString()), witness.ChainCode);
        Assert.Equal(HexBytes(expected.GetProperty("attributes").GetString()), witness.Attributes);

        var rebuilt = new TransactionWitnessSet
        {
            BootstrapWitnesses = new[] { new BootstrapWitness(witness.PublicKey, witness.Signature, witness.ChainCode, witness.Attributes) }
        };
        Assert.Equal(bytes, rebuilt.ToBytes());
        Assert.Equal(bytes, decoded.ToBytes());
    }

    [Fact]
    public void VKeyWitnessesRoundTripSourcePort()
    {
        var expected = Manifest("witnesses").GetProperty("vkey_witnesses_round_trip");
        var built = new TransactionWitnessSet { VKeyWitnesses = new[] { FakeVKeyWitness(1), FakeVKeyWitness(2), FakeVKeyWitness(3) } };
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), built.ToBytes().ToStringHex());
        Assert.Equal("a100" + expected.GetProperty("set").GetString(), built.ToBytes().ToStringHex());
        var decoded = TransactionWitnessSet.FromBytes(built.ToBytes());
        Assert.Equal(built, decoded.Value);
        Assert.Equal(built.GetHashCode(), decoded.Value.GetHashCode());
        Assert.Equal(built.ToBytes(), decoded.Value.ToBytes());
    }

    [Fact]
    public void BootstrapWitnessesRoundTripSourcePort()
    {
        var expected = Manifest("witnesses").GetProperty("boostrap_witnesses_round_trip");
        var built = new TransactionWitnessSet { BootstrapWitnesses = new[] { FakeBootstrapWitness(1), FakeBootstrapWitness(2), FakeBootstrapWitness(3) } };
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), built.ToBytes().ToStringHex());
        Assert.Equal("a102" + expected.GetProperty("set").GetString(), built.ToBytes().ToStringHex());
        var decoded = TransactionWitnessSet.FromBytes(built.ToBytes());
        Assert.Equal(built, decoded.Value);
        Assert.Equal(built.ToBytes(), decoded.Value.ToBytes());
    }

    [Theory]
    [InlineData("vkeywitnesses_set_always_should_be_with_tag", "00")]
    [InlineData("bootstrap_witnesses_set_always_should_be_with_tag", "02")]
    public void WitnessSetsAreFreshlyTaggedAndUntaggedOriginalsKeepTheirBytes(string name, string key)
    {
        var expected = Manifest("witnesses").GetProperty(name);
        var untagged = "a1" + key + expected.GetProperty("untagged").GetString();
        var decoded = TransactionWitnessSet.FromBytes(untagged.HexToByteArray());
        Assert.Equal(untagged, decoded.ToBytes().ToStringHex());
        Assert.Equal("a1" + key + expected.GetProperty("untaggedReencoded").GetString(), decoded.Value.ToBytes().ToStringHex());
        Assert.StartsWith("a1" + key + "d90102", decoded.Value.ToBytes().ToStringHex());
    }

    [Fact]
    public void TestWitnessSetRoundtripSourcePortCarriesScriptDataAndRedeemerBytes()
    {
        foreach (var expected in Manifest("witnessSetRoundtrip").EnumerateArray())
        {
            var bytes = expected.GetProperty("witnessSet").GetString();
            var decoded = TransactionWitnessSet.FromBytes(bytes.HexToByteArray());
            var witness = Assert.Single(decoded.Value.VKeyWitnesses);
            Assert.Equal(new VKeyWitness(Repeat(9, 32), Repeat(1, 64)), witness);
            var fields = MapFields(bytes);
            var languages = expected.GetProperty("languages").EnumerateArray().Select(x => x.GetInt32()).ToArray();
            Assert.Equal(new ulong[] { 0 }.Concat(new[] { (0, 3UL), (1, 6UL), (2, 7UL) }.Where(x => languages.Contains(x.Item1)).Select(x => x.Item2)).Concat(new ulong[] { 4, 5 }), fields.Keys);
            Assert.Equal("d901029f01ff", fields[4]);
            Assert.Equal(new PlutusData[] { PlutusData.Integer(1) }, decoded.Value.PlutusData);
            Assert.Equal(fields[5], decoded.Value.Redeemers!.ToBytes().ToStringHex());
            Assert.Equal(languages.OrderBy(x => x), (decoded.Value.PlutusScripts ?? Array.Empty<PlutusScript>()).Select(x => (int)x.Language));
            Assert.All(decoded.Value.PlutusScripts ?? Array.Empty<PlutusScript>(), x => Assert.Equal("4d01000033222220051200120011", x.Bytes.ToString()));
            Assert.Null(decoded.Value.NativeScripts);
            Assert.Equal(bytes, decoded.ToBytes().ToStringHex());
            Assert.Equal(bytes, decoded.Value.ToBytes().ToStringHex());
        }
    }

    private static Dictionary<ulong, string> MapFields(string hex)
    {
        var reader = new System.Formats.Cbor.CborReader(hex.HexToByteArray(), System.Formats.Cbor.CborConformanceMode.Lax);
        var result = new Dictionary<ulong, string>();
        reader.ReadStartMap();
        while (reader.PeekState() != System.Formats.Cbor.CborReaderState.EndMap) result.Add(reader.ReadUInt64(), reader.ReadEncodedValue().ToArray().ToStringHex());
        return result;
    }

    [Theory]
    [InlineData("vkeysDuplicateTagged", 2, 0)]
    [InlineData("vkeysDuplicateUntagged", 2, 0)]
    [InlineData("bootstrapsDuplicateTagged", 0, 1)]
    [InlineData("bootstrapsDuplicateUntagged", 0, 1)]
    [InlineData("vkeysIndefinite", 2, 0)]
    public void WitnessFieldsTolerateDuplicatesAndKeepOriginalBytes(string name, int vKeys, int bootstraps)
    {
        var expected = Manifest("witnessVariants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = TransactionWitnessSet.FromBytes(input.HexToByteArray());
        Assert.Equal(vKeys, decoded.Value.VKeyWitnesses?.Count ?? 0);
        Assert.Equal(bootstraps, decoded.Value.BootstrapWitnesses?.Count ?? 0);
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("vkeysEmptyUntagged")]
    [InlineData("vkeysEmptyTagged")]
    [InlineData("bootstrapsEmptyUntagged")]
    [InlineData("bootstrapsEmptyTagged")]
    public void EmptyWitnessFieldsAreAcceptedAndKeepTheirBytes(string name)
    {
        var expected = Manifest("witnessVariants").GetProperty(name);
        Assert.NotEqual("rejected", expected.GetProperty("csl").GetString());
        var input = expected.GetProperty("input").GetString();
        var decoded = TransactionWitnessSet.FromBytes(input.HexToByteArray());
        Assert.Empty((System.Collections.IEnumerable?)decoded.Value.VKeyWitnesses ?? decoded.Value.BootstrapWitnesses!);
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal("a0", decoded.Value.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("vkeysTag259", false)]
    [InlineData("bootstrapsTag259", false)]
    [InlineData("unknownKey8", false)]
    [InlineData("duplicateKey", false)]
    [InlineData("vkeyShortKey", false)]
    [InlineData("vkeyShortSignature", false)]
    [InlineData("vkeyThreeItems", false)]
    [InlineData("bootstrapShortChainCode", true)]
    [InlineData("bootstrapThreeItems", false)]
    public void WitnessFieldsOutsideTheLedgerGrammarAreRejected(string name, bool cslAccepts)
    {
        var expected = Manifest("witnessVariants").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        Assert.Throws<FormatException>(() => TransactionWitnessSet.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    [Fact]
    public void CslWritesAnInvalidMapForPresentEmptyVKeys()
    {
        var expected = Manifest("witnessVariants");
        Assert.Equal("a1", expected.GetProperty("vkeysEmptyUntagged").GetProperty("csl").GetString());
        Assert.Equal("a0", expected.GetProperty("emptySet").GetProperty("csl").GetString());
        Assert.Equal("a0", new TransactionWitnessSet().ToBytes().ToStringHex());
        Assert.Equal(new TransactionWitnessSet(), TransactionWitnessSet.FromBytes("a0".HexToByteArray()).Value);
    }

    [Fact]
    public void ChainH14EnvelopeKeepsItsBoundariesAndBodyHash()
    {
        var expected = Manifest("envelopes").GetProperty("chainH14");
        var bytes = Foundation("chain-h14.tx.cbor");
        var transaction = Transaction.FromBytes(bytes);

        Assert.Equal(bytes, transaction.ToBytes());
        Assert.Equal(Foundation("chain-h14.body.cbor"), transaction.Value.Body.ToBytes());
        Assert.Equal("1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8", transaction.Value.Id.ToString());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), transaction.Value.Id.ToString());
        Assert.True(transaction.Value.IsValid);
        Assert.Null(transaction.Value.AuxiliaryData);
        Assert.Equal(expected.GetProperty("vkeys").EnumerateArray().Select(x => x.GetString()),
            transaction.Value.WitnessSet.Value.VKeyWitnesses.Select(x => "825820" + x.VKey + "5840" + x.Signature));
        Assert.Null(transaction.Value.WitnessSet.Value.BootstrapWitnesses);
        Assert.StartsWith("a10088", transaction.Value.WitnessSet.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), transaction.Value.WitnessSet.Value.ToBytes().ToStringHex());
        Assert.StartsWith("a100d9010288", expected.GetProperty("witnessSet").GetString());

        var normalized = transaction.Value.ToBytes();
        Assert.Equal(expected.GetProperty("cslFixed").GetString(), normalized.ToStringHex());
        Assert.NotEqual(bytes, normalized);
        Assert.Equal(0x83, bytes[0]);
        Assert.Equal(0x84, normalized[0]);
    }

    [Fact]
    public void ReplacingTheWitnessSetLeavesBodyAndAuxiliaryBytesUntouched()
    {
        var original = Transaction.FromBytes(Foundation("chain-h14.tx.cbor")).Value;
        var witnesses = new TransactionWitnessSet { VKeyWitnesses = original.WitnessSet.Value.VKeyWitnesses.Take(7).ToArray() }.ToRaw();
        var edited = original with { WitnessSet = witnesses };
        Assert.Same(original.Body, edited.Body);
        Assert.Equal("84" + Foundation("chain-h14.body.cbor").ToStringHex() + witnesses.ToBytes().ToStringHex() + "f5f6", edited.ToBytes().ToStringHex());
        Assert.Equal(original.Id, edited.Id);

        var withAuxiliary = Transaction.FromBytes(Manifest("envelopes").GetProperty("threeItemWithAuxiliary").GetProperty("input").GetString().HexToByteArray()).Value;
        var replaced = withAuxiliary with { WitnessSet = witnesses };
        Assert.EndsWith(withAuxiliary.AuxiliaryData.ToBytes().ToStringHex(), replaced.ToBytes().ToStringHex());
        Assert.Equal(withAuxiliary.Body.ToBytes(), replaced.Body.ToBytes());
    }

    [Fact]
    public void FreshEnvelopeMatchesCslWithIsValidAndAuxiliaryData()
    {
        var expected = Manifest("envelopes").GetProperty("freshInvalidWithAuxiliary");
        var body = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray()).Value.ToRaw();
        var witnesses = new TransactionWitnessSet
        {
            VKeyWitnesses = new[] { FakeVKeyWitness(1), FakeVKeyWitness(2), FakeVKeyWitness(3) },
            BootstrapWitnesses = new[] { FakeBootstrapWitness(1), FakeBootstrapWitness(2), FakeBootstrapWitness(3) }
        };
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), witnesses.ToBytes().ToStringHex());
        var transaction = new Transaction(body, witnesses.ToRaw(), false, AuxiliaryData.FromBytes(expected.GetProperty("auxiliaryData").GetString().HexToByteArray()).Value.ToRaw());
        Assert.Equal(expected.GetProperty("transaction").GetString(), transaction.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("transactionHash").GetString(), transaction.Id.ToString());

        var decoded = Transaction.FromBytes(transaction.ToBytes());
        Assert.Equal(transaction, decoded.Value);
        Assert.Equal(transaction.GetHashCode(), decoded.Value.GetHashCode());
        Assert.False(decoded.Value.IsValid);

        var nullAuxiliary = new Transaction(TransactionBody.FromBytes(Manifest("bodies").GetProperty("test_tx_body_roundtrip").GetProperty("body").GetString().HexToByteArray()).Value.ToRaw(),
            new TransactionWitnessSet().ToRaw());
        Assert.Equal(Manifest("envelopes").GetProperty("freshNullAuxiliary").GetProperty("transaction").GetString(), nullAuxiliary.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("threeItemWithAuxiliary")]
    [InlineData("threeItemNull")]
    [InlineData("fourItemInvalidNull")]
    [InlineData("indefiniteFourItem")]
    [InlineData("auxiliaryTag259")]
    [InlineData("auxiliaryShelleyMa")]
    public void EraEnvelopesDecodeWithOriginalBytes(string name)
    {
        var expected = Manifest("envelopes").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var transaction = Transaction.FromBytes(input.HexToByteArray());
        Assert.Equal(input, transaction.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("isValid").GetBoolean(), transaction.Value.IsValid);
        var auxiliary = expected.GetProperty("auxiliaryData");
        Assert.Equal(auxiliary.ValueKind == JsonValueKind.Null ? null : auxiliary.GetString(), transaction.Value.AuxiliaryData?.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("transactionHash").GetString(), transaction.Value.Id.ToString());
        Assert.Equal(expected.GetProperty("cslFixed").GetString(), transaction.Value.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("twoItems", false)]
    [InlineData("threeItemBoolean", false)]
    [InlineData("auxiliaryInteger", false)]
    [InlineData("fiveItems", true)]
    [InlineData("fourItemNullValidity", true)]
    public void EnvelopesOutsideTheEraGrammarAreRejected(string name, bool cslAccepts)
    {
        var expected = Manifest("envelopes").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        Assert.Throws<FormatException>(() => Transaction.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    [Fact]
    public void ConstructionEnforcesWitnessAndEnvelopeShapes()
    {
        Assert.Throws<ArgumentException>(() => new VKeyWitness(Repeat(1, 31), Repeat(1, 64)));
        Assert.Throws<ArgumentException>(() => new VKeyWitness(Repeat(1, 32), Repeat(1, 63)));
        Assert.Throws<ArgumentException>(() => new BootstrapWitness(Repeat(1, 32), Repeat(1, 64), Repeat(1, 31), Repeat(1, 1)));
        Assert.Equal("a0", new TransactionWitnessSet { VKeyWitnesses = Array.Empty<VKeyWitness>(), BootstrapWitnesses = Array.Empty<BootstrapWitness>() }.ToBytes().ToStringHex());
        Assert.Throws<ArgumentException>(() => new TransactionWitnessSet { VKeyWitnesses = new VKeyWitness[] { null! } });
        var spend = new KeyValuePair<RedeemerKey, Redeemer>(new RedeemerKey(RedeemerTag.Spend, 0), new Redeemer(PlutusData.Integer(1), new ExUnits(1, 1)));
        Assert.Throws<ArgumentException>(() => new Redeemers(new[] { spend, spend }));
        Assert.Throws<ArgumentException>(() => new TransactionWitnessSet { NativeScripts = new NativeScript[] { null! } });

        var set = new TransactionWitnessSet { VKeyWitnesses = new[] { FakeVKeyWitness(1), FakeVKeyWitness(1), FakeVKeyWitness(2) } };
        Assert.Equal(new[] { FakeVKeyWitness(1), FakeVKeyWitness(2) }, set.VKeyWitnesses);

        var body = TransactionBody.FromBytes("a3008001800200".HexToByteArray());
        var witnesses = new TransactionWitnessSet().ToRaw();
        Assert.Throws<FormatException>(() => AuxiliaryData.FromBytes("01".HexToByteArray()));
        Assert.Throws<FormatException>(() => AuxiliaryData.FromBytes("d9010280".HexToByteArray()));
        Assert.Throws<ArgumentNullException>(() => new Transaction(null!, witnesses));
        Assert.Equal("84a300d901028001800200a0f5d90103a0", new Transaction(body.Value.ToRaw(), witnesses, true, AuxiliaryData.FromBytes("d90103a0".HexToByteArray())).ToBytes().ToStringHex());
    }
}
