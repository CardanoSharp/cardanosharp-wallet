using System.IO;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Security.Cryptography;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class FoundationCodecTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Foundation", name));

    [Fact]
    public void ChainH14BodyKeepsBytesAndHash()
    {
        var bytes = Fixture("chain-h14.body.cbor");
        var body = TransactionBody.FromBytes(bytes);

        var input = Assert.Single(body.Value.Inputs).Value;
        Assert.Equal("232af0dafbd6e7453254e89b2b0e4ab3559c36092a03479f1c1d6bc708bbc2a5", input.TransactionId.ToString());
        Assert.Equal(0u, input.Index);
        var output = Assert.Single(body.Value.Outputs).Value;
        Assert.Equal("016445bb08465c26cf435a4274b8dadff753b3b9a87f4aa8f88479431d4eb646b86f18f6f4266684f37fbcf4027c650747dc45278ab0bf8c8e", output.Address.ToString());
        Assert.Equal(4291423UL, output.Coin);
        Assert.Equal(208577UL, body.Value.Fee);
        Assert.Equal(16238487UL, body.Value.Ttl);
        var update = body.Value.Update.Value;
        Assert.Equal(235UL, update.Epoch);
        Assert.Equal(new[] {
            "162f94554ac8c225383a2248c245659eda870eaa82d0ef25fc7dcd82",
            "2075a095b3c844a29c24317a94a643ab8e22d54a3a3a72a420260af6",
            "268cfc0b89e910ead22e0ade91493d8212f53f3e2164b2e4bef0819b",
            "60baee25cbc90047e83fd01e1e57dc0b06d3d0cb150d0ab40bbfead1",
            "ad5463153dc3d24b9ff133e46136028bdc1edbb897f5a7cf1b37950c",
            "b9547b8a57656539a8d9bc42c008e38d9c8bd9c8adbb1e73ad529497",
            "f7b341c14cd58fca4195a9b278cce1ef402dc0e06deb77e543cd1757"
        }, update.Proposals.Keys.Select(x => x.ToString()));
        Assert.All(update.Proposals.Values, proposal => {
            Assert.Equal(3UL, proposal.Value.ProtocolVersion.Major);
            Assert.Equal(0u, proposal.Value.ProtocolVersion.Minor);
        });
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal("1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8", body.GetHash().ToString());
    }

    [Fact]
    public void FeeEditDropsBodyBytesAndPreservesUntouchedChildren()
    {
        var originalBytes = Fixture("chain-h14.body.cbor");
        var original = TransactionBody.FromBytes(originalBytes);
        var builder = original.ToBuilder();
        builder.Fee = 208578;
        var edited = builder.Build();

        Assert.False(edited.HasOriginalBytes);
        Assert.True(edited.Value.Update.HasOriginalBytes);
        Assert.Equal(original.Value.Update.ToBytes(), edited.Value.Update.ToBytes());
        Assert.Same(original.Value.Outputs[0], edited.Value.Outputs[0]);
        Assert.NotEqual(original.GetHash(), edited.GetHash());
        Assert.Equal(originalBytes, original.ToBytes());
        var rebuilt = TransactionBody.FromBytes(edited.ToBytes());
        Assert.Equal(208578UL, rebuilt.Value.Fee);
        Assert.Equal(original.Value.Update.ToBytes(), rebuilt.Value.Update.ToBytes());
        Assert.Equal(original.Value.Inputs[0].Value, rebuilt.Value.Inputs[0].Value);
        Assert.Equal(original.Value.Outputs[0].Value, rebuilt.Value.Outputs[0].Value);
        Assert.Equal(original.Value.Ttl, rebuilt.Value.Ttl);
    }

    [Fact]
    public void FreshAndFeeEditedBodiesMatchExecutedCsl17Controls()
    {
        var original = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor"));
        Assert.Equal(Fixture("chain-h14.csl-fresh.body.cbor"), original.Value.ToBytes());
        var builder = original.ToBuilder();
        builder.Fee = 208578;
        Assert.Equal(Fixture("chain-h14.csl-rebuilt.body.cbor"), builder.Build().ToBytes());
    }

    [Fact]
    public void CustomCodecChangesFreshEncodingWhileOriginalBytesWin()
    {
        var bytes = Fixture("chain-h14.body.cbor");
        var original = TransactionBody.FromBytes(bytes, new FeeArrayCodec());
        Assert.Equal(bytes, original.ToBytes(new FeeArrayCodec()));
        Assert.Equal("811a00032ec1", original.Value.ToBytes(new FeeArrayCodec()).ToStringHex());
        Assert.Equal("811a00032ec1", original.ToBuilder().Build().ToBytes(new FeeArrayCodec()).ToStringHex());
    }

    [Fact]
    public void DecodedBuffersAndNestedCollectionsCannotBeMutated()
    {
        var bytes = Fixture("chain-h14.body.cbor");
        var originalBytes = (byte[])bytes.Clone();
        var body = TransactionBody.FromBytes(bytes);
        bytes[0] = 0;
        var exported = body.ToBytes();
        exported[0] = 0;
        var address = body.Value.Outputs[0].Value.Address.ToArray();
        address[0] = 0;
        var keyBuffer = body.Value.Update.Value.Proposals.Keys.First().ToArray();
        var equalKey = new Bytes(keyBuffer);
        keyBuffer[0] = 0;
        Assert.True(body.Value.Update.Value.Proposals.ContainsKey(equalKey));
        Assert.Equal(body.Value.Update.Value.Proposals.Keys.First().GetHashCode(), equalKey.GetHashCode());
        Assert.Equal(body.Value.Update.Value.Proposals.Keys.First(), equalKey);
        Assert.Throws<NotSupportedException>(() => ((IList<KeepRaw<TransactionOutput>>)body.Value.Outputs).Clear());
        Assert.Throws<NotSupportedException>(() => ((IDictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>)body.Value.Update.Value.Proposals).Clear());
        Assert.Equal(originalBytes, body.ToBytes());
        var builder = body.ToBuilder();
        var built = builder.Build();
        builder.Outputs.Clear();
        Assert.Single(built.Value.Outputs);
    }

    [Fact]
    public void NonminimalIntegerWidthSurvivesImportAndNormalizesOnRebuild()
    {
        var bytes = Fixture("chain-h14.body.cbor").ToStringHex()
            .Replace("021a00032ec1", "021b0000000000032ec1").HexToByteArray();
        var body = TransactionBody.FromBytes(bytes);
        Assert.Equal(208577UL, body.Value.Fee);
        Assert.Equal(bytes, body.ToBytes());
        Assert.Equal(Fixture("chain-h14.csl-fresh.body.cbor"), body.Value.ToBytes());
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    public void EditedFeeRetainsTheFullUnsignedIntegerRange(ulong fee)
    {
        var builder = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor")).ToBuilder();
        builder.Fee = fee;
        Assert.Equal(fee, TransactionBody.FromBytes(builder.Build().ToBytes()).Value.Fee);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a3")]
    [InlineData("a300800180020000")]
    [InlineData("a30080018002f6")]
    [InlineData("a40080018002000200")]
    [InlineData("a200800180")]
    [InlineData("a3008001800220")]
    [InlineData("a40080018002000700")]
    [InlineData("a30080018002c249010000000000000000")]
    public void PublicImportRejectsMalformedUnsupportedAndTrailingCbor(string hex)
    {
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(hex.HexToByteArray()));
    }

    private sealed class FeeArrayCodec : ICborCodec<TransactionBody>
    {
        public TransactionBody Read(CborReader reader) => TransactionBodyCodec.Instance.Read(reader);
        public void Write(CborWriter writer, TransactionBody value)
        {
            writer.WriteStartArray(1);
            writer.WriteUInt64(value.Fee);
            writer.WriteEndArray();
        }
    }

    [Fact]
    public void RetainedChainEnvelopeContainsTheExactIdentifiedBody()
    {
        var envelope = Fixture("chain-h14.tx.cbor");
        using var sha256 = SHA256.Create();
        Assert.Equal("e47649a59d2bdfe92c23e7387d0ea2a0db4e95d3e34a2774e790de93f8348d48", sha256.ComputeHash(envelope).ToStringHex());
        var reader = new CborReader(envelope, CborConformanceMode.Lax);
        Assert.Equal(3, reader.ReadStartArray());
        Assert.Equal(1, envelope.Length - reader.BytesRemaining);
        Assert.Equal(Fixture("chain-h14.body.cbor"), reader.ReadEncodedValue().ToArray());
        Assert.Equal(369, envelope.Length - reader.BytesRemaining);
        var block = System.Text.Encoding.ASCII.GetString(Fixture("pallas-alonzo16.block")).Trim().HexToByteArray();
        Assert.Equal(Fixture("chain-h14.body.cbor"), block.Skip(1882).Take(368).ToArray());
    }

    [Fact]
    public void FeeEditKeepsAnUntouchedIndefiniteOutputEncoding()
    {
        var original = TransactionBody.FromBytes(Fixture("chain-h14.body.cbor"));
        var output = original.Value.Outputs[0].ToBytes().ToStringHex();
        var indefinite = ("9f" + output.Substring(2) + "ff").HexToByteArray();
        var modifiedInput = Fixture("chain-h14.body.cbor").ToStringHex()
            .Replace(output, indefinite.ToStringHex()).HexToByteArray();
        var decoded = TransactionBody.FromBytes(modifiedInput);
        Assert.Equal(original.Value.Outputs[0].Value, decoded.Value.Outputs[0].Value);
        Assert.Equal(modifiedInput, decoded.ToBytes());
        var builder = decoded.ToBuilder();
        builder.Fee++;
        var edited = TransactionBody.FromBytes(builder.Build().ToBytes());
        Assert.Equal(indefinite, edited.Value.Outputs[0].ToBytes());
        Assert.NotEqual(original.GetHash(), decoded.GetHash());
    }
}
