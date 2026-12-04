using System;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using PeterO.Cbor2;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class PlutusConstructorRegressionTests
{
    [Theory]
    [InlineData(0, "d87980")]
    [InlineData(6, "d87f80")]
    [InlineData(7, "d9050080")]
    [InlineData(127, "d9057880")]
    [InlineData(128, "d86682188080")]
    [InlineData(1854, "d8668219073e80")]
    public void PlutusConstructor_UsesCompactOrGeneralTagAndRoundTrips(long alternative, string expectedCbor)
    {
        var data = new PlutusDataConstr
        {
            Alternative = alternative,
            Value = new PlutusDataArray { Value = Array.Empty<IPlutusData>() }
        };

        var encoded = data.Serialize();
        Assert.Equal(expectedCbor, encoded.ToStringHex());
        var decoded = CBORObject.DecodeFromBytes(encoded).GetPlutusDataConstr();
        Assert.Equal(alternative, decoded.Alternative);
        Assert.Empty(decoded.Value.Value);
        Assert.Equal(encoded, decoded.Serialize());
    }
}
