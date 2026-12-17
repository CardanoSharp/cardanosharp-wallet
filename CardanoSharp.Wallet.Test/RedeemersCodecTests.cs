using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class RedeemersCodecTests
{
    private static JsonElement Section(string section) => PlutusDataCodecTests.Manifest("redeemers").GetProperty(section);
    private static string Hex(byte[] bytes) => bytes.ToStringHex();

    [Fact]
    public void ImportedListRedeemersKeepBytesAfterUnrelatedBodyEdit()
    {
        var expected = Section("listTransaction");
        var transaction = Transaction.FromBytes(expected.GetProperty("original").GetString().HexToByteArray());
        var redeemers = transaction.Value.WitnessSet.Value.Redeemers!;

        Assert.Equal(6, redeemers.Count);
        var mint = redeemers[new RedeemerKey(RedeemerTag.Mint, 3)];
        Assert.Equal(PlutusData.Constr(1), mint.Data);
        Assert.Equal(new ExUnits(1001, 2001), mint.ExUnits);

        var builder = transaction.Value.Body.ToBuilder();
        builder.Ttl = 1000;
        var edited = transaction.Value with { Body = builder.Build() };
        Assert.Equal(expected.GetProperty("editedBody").GetString(), Hex(edited.Body.ToBytes()));
        Assert.Equal(expected.GetProperty("edited").GetString(), Hex(edited.ToBytes()));
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), Hex(transaction.Value.WitnessSet.Value.ToBytes()));
    }

    [Fact]
    public void EveryPurposeIsKeyedByTagAndIndexWhateverTheContainer()
    {
        var expected = Section("allPurposes");
        var tags = new[] { RedeemerTag.Spend, RedeemerTag.Mint, RedeemerTag.Cert, RedeemerTag.Reward, RedeemerTag.Vote, RedeemerTag.Propose };
        var fresh = new Redeemers(tags.Select((tag, i) => new KeyValuePair<RedeemerKey, Redeemer>(
            new RedeemerKey(tag, (uint)(i * 2 + 1)), new Redeemer(PlutusData.Constr((ulong)i), new ExUnits((ulong)(1000 + i), (ulong)(2000 + i))))));
        Assert.Equal(expected.GetProperty("map").GetString(), Hex(fresh.ToBytes()));

        foreach (var form in new[] { "map", "array" })
        {
            var bytes = expected.GetProperty(form).GetString();
            var decoded = Redeemers.FromBytes(bytes.HexToByteArray());
            Assert.Equal(fresh, decoded);
            Assert.Equal(fresh.GetHashCode(), decoded.GetHashCode());
            Assert.Equal(bytes, Hex(decoded.ToBytes()));
            Assert.Equal(expected.GetProperty("map").GetString(), Hex(new Redeemers(decoded.Entries).ToBytes()));
            for (var i = 0; i < tags.Length; i++)
            {
                var redeemer = decoded[new RedeemerKey(tags[i], (uint)(i * 2 + 1))];
                Assert.Equal(expected.GetProperty("dataHashes")[i].GetString(), Hex(redeemer.Data.ToBytes()));
                Assert.Equal((ulong)(2000 + i), redeemer.ExUnits.Steps);
            }
            Assert.False(decoded.TryGetValue(new RedeemerKey(RedeemerTag.Spend, 0), out _));
        }
    }

    [Fact]
    public void RedeemerContainerSourcePorts()
    {
        var expected = Section("sourcePorts");
        var entries = new[]
        {
            Entry(RedeemerTag.Spend, 12, PlutusData.Integer(1), 123, 456),
            Entry(RedeemerTag.Cert, 2, PlutusData.Integer(22), 23, 45)
        };
        var fresh = new Redeemers(entries);
        Assert.Equal(expected.GetProperty("redeemers_default_array_round_trip").GetString(), Hex(fresh.ToBytes()));
        Assert.Equal(expected.GetProperty("redeemers_map_round_trip").GetString(), Hex(fresh.ToBytes()));
        foreach (var name in new[] { "redeemers_default_array_round_trip", "redeemers_array_round_trip", "redeemers_map_round_trip" })
        {
            var bytes = expected.GetProperty(name).GetString();
            var decoded = Redeemers.FromBytes(bytes.HexToByteArray());
            Assert.Equal(fresh, decoded);
            Assert.Equal(bytes, Hex(decoded.ToBytes()));
        }
        Assert.StartsWith("82", expected.GetProperty("redeemers_array_round_trip").GetString());

        var deserialization = expected.GetProperty("redeemers_map_deserialization");
        var map = Redeemers.FromBytes(deserialization.GetProperty("input").GetString().HexToByteArray());
        Assert.Equal(deserialization.GetProperty("csl").GetString(), Hex(map.ToBytes()));
        Assert.Equal(ulong.Parse(deserialization.GetProperty("total").GetString()), map.Entries.Aggregate(0UL, (sum, x) => sum + x.Value.ExUnits.Memory));
        Assert.Equal(new[] { RedeemerTag.Spend, RedeemerTag.Vote }, map.Entries.Select(x => x.Key.Tag));
    }

    [Theory]
    [InlineData("listIndefinite")]
    [InlineData("entryIndefinite")]
    [InlineData("mapIndefinite")]
    [InlineData("keyIndefinite")]
    [InlineData("exUnitsIndefinite")]
    [InlineData("indexUInt32Max")]
    public void AlternateContainerEncodingsKeepTheirBytes(string name)
    {
        var expected = Section("variants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = Redeemers.FromBytes(input.HexToByteArray());
        Assert.Equal(input, Hex(decoded.ToBytes()));
        AssertEntries(expected, decoded);
        var cslForm = Redeemers.FromBytes(expected.GetProperty("csl").GetString().HexToByteArray());
        Assert.Equal(cslForm, decoded);
    }

    [Theory]
    [InlineData("listEmpty")]
    [InlineData("mapEmpty")]
    public void EmptyContainersAreAcceptedAndKeptVerbatim(string name)
    {
        var expected = Section("variants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        Assert.Equal(input, expected.GetProperty("csl").GetString());
        var decoded = Redeemers.FromBytes(input.HexToByteArray());
        Assert.Equal(0, decoded.Count);
        Assert.Equal(input, Hex(decoded.ToBytes()));
        var witnessSet = TransactionWitnessSet.FromBytes(("a105" + input).HexToByteArray());
        Assert.Equal("a105" + input, Hex(witnessSet.Value.ToBytes()));
        Assert.Equal("a0", Hex(new TransactionWitnessSet { Redeemers = new Redeemers(decoded.Entries) }.ToBytes()));
    }

    [Theory]
    [InlineData("listDuplicate")]
    [InlineData("mapDuplicate")]
    public void RepeatedKeysTakeTheLastValueLikeTheLedgerBeforePv12(string name)
    {
        var expected = Section("variants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        Assert.Equal(3, expected.GetProperty("entries").GetArrayLength());
        var decoded = Redeemers.FromBytes(input.HexToByteArray());
        Assert.Equal(new[] { Entry(RedeemerTag.Spend, 0, PlutusData.Integer(3), 10, 11), Entry(RedeemerTag.Mint, 0, PlutusData.Integer(2), 10, 11) }, decoded.Entries);
        Assert.Equal(input, Hex(decoded.ToBytes()));
    }

    [Theory]
    [InlineData("listDuplicateUnits")]
    [InlineData("mapDuplicateUnits")]
    public void RepeatedKeysTakeTheLastDataAndUnitsTogether(string name)
    {
        var expected = Section("variants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        Assert.Equal(2, expected.GetProperty("entries").GetArrayLength());
        var decoded = Redeemers.FromBytes(input.HexToByteArray());
        var spend = Assert.Single(decoded.Entries);
        Assert.Equal(Entry(RedeemerTag.Spend, 0, PlutusData.Integer(3), 4, 5), spend);
        Assert.Equal(input, Hex(decoded.ToBytes()));
        Assert.Equal("a18200008203820405", Hex(new Redeemers(decoded.Entries).ToBytes()));
    }

    [Theory]
    [InlineData("listTagged", false)]
    [InlineData("tag6", false)]
    [InlineData("indexNegative", false)]
    [InlineData("entryThreeItems", false)]
    [InlineData("mapKeyThreeItems", false)]
    [InlineData("exUnitsNegative", false)]
    [InlineData("dataText", false)]
    [InlineData("notContainer", false)]
    [InlineData("indexAboveUInt32", true)]
    [InlineData("entryFiveItems", true)]
    [InlineData("mapValueThreeItems", true)]
    [InlineData("exUnitsAboveInt64", true)]
    public void MalformedRedeemersAreRejected(string name, bool cslAccepts)
    {
        var expected = Section("variants").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        var input = expected.GetProperty("input").GetString();
        Assert.Throws<FormatException>(() => Redeemers.FromBytes(input.HexToByteArray()));
        Assert.Throws<FormatException>(() => TransactionWitnessSet.FromBytes(("a105" + input).HexToByteArray()));
    }

    [Fact]
    public void ConstructionValidatesKeysAndEntries()
    {
        Assert.Throws<ArgumentException>(() => new RedeemerKey((RedeemerTag)6, 0));
        Assert.Throws<ArgumentNullException>(() => new Redeemer(null!, new ExUnits(1, 1)));
        Assert.Throws<ArgumentNullException>(() => new Redeemer(PlutusData.Integer(1), null!));
        Assert.Throws<ArgumentNullException>(() => new Redeemers(null!));
        Assert.Throws<ArgumentException>(() => new Redeemers(new[] { new KeyValuePair<RedeemerKey, Redeemer>(null!, new Redeemer(PlutusData.Integer(1), new ExUnits(1, 1))) }));
        var spend = Entry(RedeemerTag.Spend, 0, PlutusData.Integer(1), 1, 1);
        Assert.Throws<ArgumentException>(() => new Redeemers(new[] { spend, Entry(RedeemerTag.Spend, 0, PlutusData.Integer(2), 1, 1) }));
        Assert.Throws<KeyNotFoundException>(() => new Redeemers(new[] { spend })[new RedeemerKey(RedeemerTag.Mint, 0)]);
        Assert.Equal(new RedeemerKey(RedeemerTag.Vote, 7), new RedeemerKey(RedeemerTag.Vote, 7));
    }

    private static KeyValuePair<RedeemerKey, Redeemer> Entry(RedeemerTag tag, uint index, PlutusData data, ulong memory, ulong steps) =>
        new(new RedeemerKey(tag, index), new Redeemer(data, new ExUnits(memory, steps)));

    private static void AssertEntries(JsonElement expected, Redeemers decoded)
    {
        var entries = expected.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(entries.Length, decoded.Count);
        for (var i = 0; i < entries.Length; i++)
        {
            var (key, value) = (decoded.Entries[i].Key, decoded.Entries[i].Value);
            Assert.Equal(entries[i][0].GetInt32(), (int)key.Tag);
            Assert.Equal(entries[i][1].GetString(), key.Index.ToString());
            Assert.Equal(entries[i][2].GetString(), Hex(value.Data.ToBytes()));
            Assert.Equal(entries[i][3].GetString(), value.ExUnits.Memory.ToString());
            Assert.Equal(entries[i][4].GetString(), value.ExUnits.Steps.ToString());
        }
    }
}
