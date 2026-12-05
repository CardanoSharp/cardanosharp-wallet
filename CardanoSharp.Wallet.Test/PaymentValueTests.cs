using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class PaymentValueTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Payments", name));
    private static readonly Bytes Address = new Bytes("016445bb08465c26cf435a4274b8dadff753b3b9a87f4aa8f88479431d4eb646b86f18f6f4266684f37fbcf4027c650747dc45278ab0bf8c8e".HexToByteArray());
    private static readonly Bytes Policy = new Bytes(Enumerable.Repeat((byte)0x11, 28).ToArray());
    private static readonly Bytes Name = new Bytes(new byte[] { 0x41 });

    [Fact]
    public void PaymentWithAbsentTtlRebuildsValue()
    {
        var amount = new Value(2000000, new MultiAsset(new Dictionary<Bytes, Assets> {
            [Policy] = new Assets(new Dictionary<Bytes, ulong> { [Name] = 7 })
        }));
        var output = new TransactionOutput(Address, amount).ToRaw();
        var body = new TransactionBody(new[] { new TransactionInput(new Bytes(new byte[32]), 0).ToRaw() }, new[] { output }, 170000);
        var decoded = TransactionBody.FromBytes(body.ToBytes());
        Assert.Null(decoded.Value.Ttl);
        Assert.Equal(Address, decoded.Value.Outputs[0].Value.Address);
        Assert.Equal(2000000UL, decoded.Value.Outputs[0].Value.Amount.Coin);
        Assert.Equal(7UL, decoded.Value.Outputs[0].Value.Amount.MultiAsset.Entries[Policy].Entries[Name]);
        Assert.Equal(body, decoded.Value);
    }

    [Fact]
    public void MultiassetOrderEqualityAndFreshBytesMatchCsl17()
    {
        var policies = new Dictionary<Bytes, Assets>();
        foreach (var policy in new byte[] { 0x22, 0x11 })
            policies.Add(new Bytes(Enumerable.Repeat(policy, 28).ToArray()), new Assets(new Dictionary<Bytes, ulong> {
                [new Bytes(new byte[] { 0, 0 })] = ulong.MaxValue,
                [new Bytes(new byte[] { 0xff })] = 0,
                [default] = 7,
                [Name] = 42
            }));
        var amount = new Value(2000000, new MultiAsset(policies));
        var decoded = KeepRaw<Value>.FromBytes(Fixture("multiasset.value.cbor"), ValueCodec.Instance);
        Assert.Equal(decoded.Value, amount);
        Assert.Equal(decoded.Value.GetHashCode(), amount.GetHashCode());
        Assert.Equal(new[] { "", "41", "ff", "0000" }, amount.MultiAsset.Entries[Policy].Entries.Keys.Select(x => x.ToString()));
        Assert.Equal(new[] { new string('1', 56), new string('2', 56) }, amount.MultiAsset.Entries.Keys.Select(x => x.ToString()));
        Assert.Equal(Fixture("multiasset.value.cbor"), new KeepRaw<Value>(amount, ValueCodec.Instance).ToBytes());
        Assert.Equal("found", new Dictionary<Value, string> { [amount] = "found" }[decoded.Value]);
        policies.Clear();
        Assert.Equal(2, amount.MultiAsset.Entries.Count);
    }

    [Theory]
    [InlineData("8201a0")]
    [InlineData("8201a1581c11111111111111111111111111111111111111111111111111111111a0")]
    public void EmptyMultiassetEqualsAdaAndFreshEncodingUsesCoinOnly(string hex)
    {
        var original = KeepRaw<Value>.FromBytes(hex.HexToByteArray(), ValueCodec.Instance);
        var ada = new Value(1);
        Assert.Equal(ada, original.Value);
        Assert.Equal(ada.GetHashCode(), original.Value.GetHashCode());
        Assert.Equal("01", original.Replace(original.Value).ToBytes().ToStringHex());
        Assert.Equal(hex, original.ToBytes().ToStringHex());
    }

    [Fact]
    public void AssetConstructionRejectsInvalidByteWidthsAndNullChildren()
    {
        Assert.Throws<ArgumentException>(() => new Assets(new Dictionary<Bytes, ulong> { [new Bytes(new byte[33])] = 1 }));
        Assert.Throws<ArgumentException>(() => new MultiAsset(new Dictionary<Bytes, Assets> { [new Bytes(new byte[27])] = new Assets(new Dictionary<Bytes, ulong>()) }));
        Assert.Throws<ArgumentException>(() => new MultiAsset(new Dictionary<Bytes, Assets> { [Policy] = null }));
        Assert.Throws<ArgumentNullException>(() => new Assets(null));
        Assert.Throws<ArgumentNullException>(() => new MultiAsset(null));
        Assert.Throws<ArgumentNullException>(() => new TransactionOutput(Address, null));
    }

    [Fact]
    public void HistoricalVersionAndEpochExposeCslU32Bounds()
    {
        var version = new ProtocolVersion(uint.MaxValue, uint.MaxValue);
        var update = new HistoricalUpdate(new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>(), uint.MaxValue);
        Assert.IsType<uint>(version.Major);
        Assert.IsType<uint>(update.Epoch);
        Assert.Equal("82a01affffffff", update.ToRaw().ToBytes().ToStringHex());
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0,
            update: new HistoricalUpdate(new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> {
                [Policy] = new HistoricalProtocolParameterUpdate(version).ToRaw()
            }, uint.MaxValue).ToRaw());
        Assert.Equal(body, TransactionBody.FromBytes(body.ToBytes()).Value);
    }

    [Fact]
    public void PaymentConstructionAndCoinEditMatchCslBytesAndHashes()
    {
        var original = TransactionBody.FromBytes(Fixture("payment.body.cbor"));
        var amount = original.Value.Outputs[0].Value.Amount;
        var fresh = new TransactionBody(new[] { new TransactionInput(new Bytes(new byte[32]), 0).ToRaw() },
            new[] { new TransactionOutput(Address, amount).ToRaw(), new TransactionOutput(Address, 3000000).ToRaw() }, 170000);
        Assert.Equal(Fixture("payment.body.cbor"), fresh.ToBytes());
        Assert.Equal("6055537a9f4110f400978c8ce4bec30a6a37c392c3963785b6ce2f2856e8beb4", original.GetHash().ToString());
        var builder = original.ToBuilder();
        builder.Outputs[0] = builder.Outputs[0].Replace(new TransactionOutput(Address, amount with { Coin = 2000001 }));
        var edited = builder.Build();
        Assert.Equal(Fixture("payment-edited.body.cbor"), edited.ToBytes());
        Assert.Equal("37ef47950cd22e16b8729ed88196bc0aaebcdb1480496590a8ec978d7916d53f", edited.GetHash().ToString());
        Assert.Null(edited.Value.Ttl);
        Assert.Equal(amount.MultiAsset, edited.Value.Outputs[0].Value.Amount.MultiAsset);
        Assert.Equal(2000000UL, original.Value.Outputs[0].Value.Coin);
        Assert.Same(original.Value.Outputs[1], edited.Value.Outputs[1]);
        Assert.Equal(original.Value.Outputs[1].ToBytes(), edited.Value.Outputs[1].ToBytes());
        Assert.Equal(Fixture("payment.body.cbor"), original.ToBytes());
        Assert.NotEqual(original.Value, edited.Value);
    }

    [Fact]
    public void LegacyIndefinitePaymentKeepsOutputBytesWhenFeeChanges()
    {
        var hex = "a3009f825820" + new string('0', 64) + "00ff019f9f41019f01bf581c" + new string('1', 56) + "bf4007ffffffffff0200";
        var original = TransactionBody.FromBytes(hex.HexToByteArray());
        Assert.Equal(7UL, original.Value.Outputs[0].Value.Amount.MultiAsset.Entries[Policy].Entries[default]);
        Assert.Equal(hex, original.ToBytes().ToStringHex());
        var builder = original.ToBuilder();
        builder.Fee = 1;
        var edited = builder.Build();
        Assert.Equal(original.Value.Outputs[0].ToBytes(), edited.Value.Outputs[0].ToBytes());
        Assert.Equal(1UL, TransactionBody.FromBytes(edited.ToBytes()).Value.Fee);
    }

    [Fact]
    public void ValueCollectionsAreDefensiveAndOutputOrderStillMatters()
    {
        var entries = new Dictionary<Bytes, ulong> { [Name] = 7 };
        var assets = new Assets(entries);
        var multiasset = new MultiAsset(new Dictionary<Bytes, Assets> { [Policy] = assets });
        var output = new TransactionOutput(Address, new Value(1, multiasset));
        var raw = output.ToRaw();
        var before = raw.ToBytes();
        entries[Name] = 9;
        Assert.Equal(7UL, assets.Entries[Name]);
        Assert.Equal(before, raw.ToBytes());
        Assert.Throws<NotSupportedException>(() => ((IDictionary<Bytes, ulong>)assets.Entries).Add(default, 1));
        Assert.Throws<NotSupportedException>(() => ((IDictionary<Bytes, Assets>)multiasset.Entries).Clear());
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), new[] { raw, new TransactionOutput(Address, 2).ToRaw() }, 0);
        var reverse = new TransactionBody(body.Inputs, body.Outputs.Reverse(), 0);
        Assert.NotEqual(body, reverse);
        Assert.NotEqual(output, new TransactionOutput(Address, new Value(1, new MultiAsset(new Dictionary<Bytes, Assets> {
            [Policy] = new Assets(new Dictionary<Bytes, ulong> { [Name] = 8 })
        }))));
    }

    [Theory]
    [InlineData("8101")]
    [InlineData("8301a000")]
    [InlineData("9f01a0")]
    [InlineData("8201a140a0")]
    [InlineData("8201a1581c11111111111111111111111111111111111111111111111111111111a1582100000000000000000000000000000000000000000000000000000000000000000001")]
    [InlineData("8201a1581c11111111111111111111111111111111111111111111111111111111a14020")]
    [InlineData("8201a1581c11111111111111111111111111111111111111111111111111111111a240014002")]
    [InlineData("8201a2581c11111111111111111111111111111111111111111111111111111111a0581c11111111111111111111111111111111111111111111111111111111a0")]
    [InlineData("c249010000000000000000")]
    public void MalformedValuesAreRejectedAtPublicImport(string hex)
    {
        Assert.Throws<FormatException>(() => KeepRaw<Value>.FromBytes(hex.HexToByteArray(), ValueCodec.Instance));
    }

    [Fact]
    public void RetainedPaymentArtifactsMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("csl-execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        foreach (var source in manifest.RootElement.GetProperty("sources").EnumerateObject())
            Assert.Equal(source.Value.GetString(), sha.ComputeHash(Fixture("ReferenceSources/" + source.Name)).ToStringHex());
    }

    [Fact]
    public void ZeroQuantitiesAndEmptyPoliciesRemainWhenAnyAssetExists()
    {
        var empty = new Assets(new Dictionary<Bytes, ulong>());
        var zero = new Assets(new Dictionary<Bytes, ulong> { [default] = 0 });
        var value = new Value(1, new MultiAsset(new Dictionary<Bytes, Assets> {
            [Policy] = empty,
            [new Bytes(Enumerable.Repeat((byte)0x22, 28).ToArray())] = zero
        }));
        var expected = "8201a2581c" + new string('1', 56) + "a0581c" + new string('2', 56) + "a14000";
        var wrapped = new KeepRaw<Value>(value, ValueCodec.Instance);
        Assert.Equal(expected, wrapped.ToBytes().ToStringHex());
        Assert.Equal(value, KeepRaw<Value>.FromBytes(wrapped.ToBytes(), ValueCodec.Instance).Value);
        Assert.NotEqual(new Value(1), value);
        Assert.NotEqual(empty, zero);
    }
}
