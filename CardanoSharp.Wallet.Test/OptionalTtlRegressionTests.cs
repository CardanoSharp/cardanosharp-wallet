using System;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using PeterO.Cbor2;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class OptionalTtlRegressionTests
{
    private const string WithoutTtl = "84a30081825820000000000000000000000000000000000000000000000000000000000000000000018182581d60000000000000000000000000000000000000000000000000000000001a001e8480021a00029810a0f5f6";

    [Fact]
    public void TransactionWithoutTtl_DeserializesAndReserializesWithoutKey3()
    {
        var bytes = WithoutTtl.HexToByteArray();
        var transaction = bytes.DeserializeTransaction();

        Assert.Null(transaction.TransactionBody.Ttl);
        Assert.Equal(170000UL, transaction.TransactionBody.Fee);
        Assert.Single(transaction.TransactionBody.TransactionInputs);
        Assert.Equal(2000000UL, Assert.Single(transaction.TransactionBody.TransactionOutputs).Value.Coin);
        Assert.Equal(bytes, transaction.Serialize());
    }

    [Theory]
    [InlineData("00", 0u)]
    [InlineData("1864", 100u)]
    [InlineData("1affffffff", uint.MaxValue)]
    public void ExplicitTtl_RetainsItsValue(string encodedTtl, uint expected)
    {
        var cbor = CBORObject.DecodeFromBytes(WithoutTtl.HexToByteArray());
        cbor[0].Add(3, CBORObject.DecodeFromBytes(encodedTtl.HexToByteArray()));

        var transaction = cbor.EncodeToBytes().DeserializeTransaction();

        Assert.Equal(expected, transaction.TransactionBody.Ttl);
        Assert.Equal(expected, transaction.Serialize().DeserializeTransaction().TransactionBody.Ttl);
    }

    [Theory]
    [InlineData("f6")]
    [InlineData("6161")]
    public void NonIntegerTtl_IsRejected(string encodedTtl)
    {
        var cbor = CBORObject.DecodeFromBytes(WithoutTtl.HexToByteArray());
        cbor[0].Add(3, CBORObject.DecodeFromBytes(encodedTtl.HexToByteArray()));

        var error = Assert.Throws<ArgumentException>(() => cbor.EncodeToBytes().DeserializeTransaction());

        Assert.Contains("TTL", error.Message);
    }
}
