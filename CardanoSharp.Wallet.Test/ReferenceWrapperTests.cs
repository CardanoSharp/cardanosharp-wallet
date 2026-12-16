using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Utilities;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class ReferenceWrapperTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Foundation", name));

    [Fact]
    public void WhollyFreshChainH14ChildrenMatchCsl17()
    {
        var input = new TransactionInput(new Bytes("232af0dafbd6e7453254e89b2b0e4ab3559c36092a03479f1c1d6bc708bbc2a5".HexToByteArray()), 0).ToRaw();
        var output = new TransactionOutput(new Bytes("016445bb08465c26cf435a4274b8dadff753b3b9a87f4aa8f88479431d4eb646b86f18f6f4266684f37fbcf4027c650747dc45278ab0bf8c8e".HexToByteArray()), 4291423).ToRaw();
        var keys = new[] {
            "f7b341c14cd58fca4195a9b278cce1ef402dc0e06deb77e543cd1757",
            "b9547b8a57656539a8d9bc42c008e38d9c8bd9c8adbb1e73ad529497",
            "ad5463153dc3d24b9ff133e46136028bdc1edbb897f5a7cf1b37950c",
            "60baee25cbc90047e83fd01e1e57dc0b06d3d0cb150d0ab40bbfead1",
            "268cfc0b89e910ead22e0ade91493d8212f53f3e2164b2e4bef0819b",
            "2075a095b3c844a29c24317a94a643ab8e22d54a3a3a72a420260af6",
            "162f94554ac8c225383a2248c245659eda870eaa82d0ef25fc7dcd82"
        };
        var proposals = keys.ToDictionary(k => new Bytes(k.HexToByteArray()),
            _ => new HistoricalProtocolParameterUpdate(new ProtocolVersion(3, 0)).ToRaw());
        var update = new HistoricalUpdate(proposals, 235).ToRaw();
        var body = new TransactionBody(new[] { input }, new[] { output }, 208577, 16238487, update);
        proposals.Clear();
        Assert.False(input.HasOriginalBytes);
        Assert.False(output.HasOriginalBytes);
        Assert.False(update.HasOriginalBytes);
        Assert.Equal(Fixture("chain-h14.csl-wholly-fresh.body.cbor"), body.ToBytes());
    }

    [Fact]
    public void PallasKeepRawRetainsOriginal()
    {
        var raw = KeepRaw<IReadOnlyList<uint>>.FromBytes("9f0102ff".HexToByteArray(), new UIntArrayCodec());
        Assert.Equal(new uint[] { 1, 2 }, raw.Value);
        Assert.Equal("9f0102ff", raw.ToBytes().ToStringHex());
    }

    [Fact]
    public void PallasKeepRawFallbacksToEncode()
    {
        var raw = new KeepRaw<IReadOnlyList<uint>>(Array.AsReadOnly(new uint[] { 1, 2 }), new UIntArrayCodec());
        Assert.False(raw.HasOriginalBytes);
        Assert.Equal("820102", raw.ToBytes().ToStringHex());
    }

    [Fact]
    public void PallasKeepRawClearsOriginalWhenReplaced()
    {
        var original = KeepRaw<IReadOnlyList<uint>>.FromBytes("9f0102ff".HexToByteArray(), new UIntArrayCodec());
        var edited = original.Replace(Array.AsReadOnly(original.Value.Concat(new uint[] { 3 }).ToArray()));
        Assert.False(edited.HasOriginalBytes);
        Assert.Equal(new uint[] { 1, 2, 3 }, edited.Value);
        Assert.Equal("83010203", edited.ToBytes().ToStringHex());
        Assert.Equal("9f0102ff", original.ToBytes().ToStringHex());
    }
    [Fact]
    public void FreshChildrenRejectInvalidWidthsAndNullValues()
    {
        Assert.Throws<ArgumentException>(() => new TransactionInput(new Bytes(new byte[31]), 0));
        Assert.Throws<ArgumentException>(() => new TransactionOutput(new Bytes(Array.Empty<byte>()), 1));
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes("a40080018002000682a01b0000000100000000".HexToByteArray()));
        Assert.Throws<ArgumentException>(() => new HistoricalUpdate(new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>> {
            [new Bytes(new byte[27])] = new HistoricalProtocolParameterUpdate(new ProtocolVersion(3, 0)).ToRaw()
        }, 0));
        Assert.Throws<ArgumentNullException>(() => new HistoricalProtocolParameterUpdate(null));
        Assert.Throws<ArgumentNullException>(() => new TransactionBody(null, Array.Empty<KeepRaw<TransactionOutput>>(), 0));
        Assert.Throws<ArgumentException>(() => new TransactionBody(new KeepRaw<TransactionInput>[] { null }, Array.Empty<KeepRaw<TransactionOutput>>(), 0));
    }
    [Fact]
    public void DecodedModelsCompareByValueAcrossEncodingForms()
    {
        var first = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor"));
        var second = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor"));
        var fresh = TransactionBody.FromBytes(Fixture("chain-h14.csl-fresh.body.cbor"));
        Assert.True(first.Value == second.Value);
        Assert.True(first.Value == fresh.Value);
        Assert.Equal(first.Value.GetHashCode(), fresh.Value.GetHashCode());
        Assert.Equal(first.Value.Update.Value, fresh.Value.Update.Value);
        Assert.Equal(first.Value.Update.Value.GetHashCode(), fresh.Value.Update.Value.GetHashCode());
        Assert.NotEqual(first.GetHash(), fresh.GetHash());
        var changed = first.ToBuilder();
        changed.Fee++;
        Assert.NotEqual(first.Value, changed.Build().Value);
        var dictionary = new Dictionary<TransactionBody, string> { [first.Value] = "same value" };
        Assert.Equal("same value", dictionary[fresh.Value]);
    }
    [Fact]
    public void NestedProtocolReplacementChangesHashAndKeepsSiblingOriginalBytes()
    {
        var original = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor"));
        var proposals = original.Value.Update.Value.Proposals.ToDictionary(x => x.Key, x => x.Value);
        var key = proposals.Keys.First();
        proposals[key] = proposals[key].Replace(new HistoricalProtocolParameterUpdate(new ProtocolVersion(4, 0)));
        var builder = original.ToBuilder();
        builder.Update = original.Value.Update.Replace(new HistoricalUpdate(proposals, 235));
        var edited = builder.Build();
        Assert.False(edited.Value.Update.HasOriginalBytes);
        Assert.False(edited.Value.Update.Value.Proposals[key].HasOriginalBytes);
        Assert.Same(original.Value.Update.Value.Proposals.Values.Skip(1).First(), edited.Value.Update.Value.Proposals.Values.Skip(1).First());
        Assert.Equal(original.Value.Outputs[0].ToBytes(), edited.Value.Outputs[0].ToBytes());
        Assert.Equal(Fixture("chain-h14.csl-nested-edit.body.cbor"), edited.ToBytes());
        Assert.NotEqual(original.GetHash(), edited.GetHash());
        Assert.NotEqual(original.Value, edited.Value);
        Assert.Equal(3UL, original.Value.Update.Value.Proposals[key].Value.ProtocolVersion.Major);
        Assert.Equal(Fixture("chain-h14.body.cbor"), original.ToBytes());
        Assert.Equal(4UL, TransactionBody.FromBytes(edited.ToBytes()).Value.Update.Value.Proposals[key].Value.ProtocolVersion.Major);
    }
    [Theory]
    [InlineData("simple_round_trip", "05465e6ac7abb9c11f9ebb57473a100c1810ec719367bf91d05e50c8d4b44e19", 132)]
    [InlineData("round_trip_nonstandart_body", "64a88db4bd6afafceda1e8cf684653fbd4ac80c46f39b0a25d615cb7d6a18082", 133)]
    public void CslFixedTransactionOriginalBodyBoundary(string name, string hash, int length)
    {
        var bytes = Fixture(name + ".body.cbor");
        var envelope = new CborReader(Fixture(name + ".tx.cbor"), CborConformanceMode.Lax);
        Assert.Equal(4, envelope.ReadStartArray());
        Assert.Equal(bytes, envelope.ReadEncodedValue().ToArray());
        Assert.Equal(length, bytes.Length);
        var wrapped = KeepRaw<ulong>.FromBytes(bytes, new BodyFeeProjectionCodec());
        Assert.Equal(177733UL, wrapped.Value);
        Assert.Equal(bytes, wrapped.ToBytes());
        Assert.Equal(hash, HashUtility.Blake2b256(wrapped.ToBytes()).ToStringHex());
        Assert.Equal(bytes, KeepRaw<ulong>.FromBytes(wrapped.ToBytes(), new BodyFeeProjectionCodec()).ToBytes());
        Assert.NotEqual(Fixture(name + ".csl-fresh.body.cbor"), wrapped.ToBytes());
        var decoded = TransactionBody.FromBytes(bytes);
        Assert.Equal(bytes, decoded.ToBytes());
        Assert.Empty(decoded.Value.Collateral);
        Assert.Empty(decoded.Value.RequiredSigners);
        Assert.Equal(Fixture(name + ".csl-fresh.body.cbor"), decoded.Value.ToBytes());
    }

    [Fact]
    public void ReferenceArtifactsMatchRetainedDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("wrapper-execution.json"));
        using var sha = SHA256.Create();
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateObject())
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        foreach (var source in manifest.RootElement.GetProperty("sources").EnumerateObject())
            Assert.Equal(source.Value.GetString(), sha.ComputeHash(Fixture("ReferenceSources/" + source.Name)).ToStringHex());
    }

    private sealed class BodyFeeProjectionCodec : ICborCodec<ulong>
    {
        public ulong Read(CborReader reader)
        {
            reader.ReadStartMap();
            ulong? fee = null;
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (key == 2) fee = reader.ReadUInt64();
                else reader.SkipValue();
            }
            reader.ReadEndMap();
            return fee ?? throw new FormatException("Missing fee.");
        }

        public void Write(CborWriter writer, ulong value) => writer.WriteUInt64(value);
    }
    [Fact]
    public void ProtocolVersionMajorUsesCslUnsigned32BitWidth()
    {
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(
            "a40080018002000682a1581c00000000000000000000000000000000000000000000000000000000a10e821b00000001000000000000".HexToByteArray()));
        var maximum = new HistoricalProtocolParameterUpdate(new ProtocolVersion(uint.MaxValue, uint.MaxValue)).ToRaw();
        Assert.Equal("a10e821affffffff1affffffff", maximum.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("a3008001818240010200")]
    [InlineData("a40080018002000682a01b0000000100000000")]
    public void ImportReportsInvalidChildInvariantsAsMalformedCbor(string hex)
    {
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(hex.HexToByteArray()));
    }
    [Fact]
    public void ProposalOrderParticipatesInCslModelEquality()
    {
        var original = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor")).Value;
        var reversed = new HistoricalUpdate(original.Update.Value.Proposals.Reverse().ToDictionary(x => x.Key, x => x.Value), 235);
        Assert.NotEqual(original.Update.Value, reversed);
        Assert.NotEqual(original, original with { Update = reversed.ToRaw() });
    }
    [Fact]
    public void PublicChildFactoriesRejectNullModels()
    {
        Assert.Throws<ArgumentNullException>(() => ((TransactionInput)null).ToRaw());
        Assert.Throws<ArgumentNullException>(() => ((TransactionOutput)null).ToRaw());
        Assert.Throws<ArgumentNullException>(() => ((HistoricalUpdate)null).ToRaw());
        Assert.Throws<ArgumentNullException>(() => ((HistoricalProtocolParameterUpdate)null).ToRaw());
    }
    private sealed class UIntArrayCodec : ICborCodec<IReadOnlyList<uint>>
    {
        public IReadOnlyList<uint> Read(CborReader reader)
        {
            reader.ReadStartArray();
            var values = new List<uint>();
            while (reader.PeekState() != CborReaderState.EndArray) values.Add(checked((uint)reader.ReadUInt64()));
            reader.ReadEndArray();
            return values.AsReadOnly();
        }

        public void Write(CborWriter writer, IReadOnlyList<uint> value)
        {
            writer.WriteStartArray(value.Count);
            foreach (var item in value) writer.WriteUInt64(item);
            writer.WriteEndArray();
        }
    }
}
