using System.Linq;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Models.Transactions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using CardanoSharp.Wallet.TransactionBuilding;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class MinUtxoRegressionTests
{
    [Theory]
    [InlineData("coin", 4310UL, 849070UL)]
    [InlineData("multiasset", 4310UL, 1021470UL)]
    [InlineData("datum", 4310UL, 892170UL)]
    [InlineData("reference", 4310UL, 1327480UL)]
    [InlineData("both", 4310UL, 1361960UL)]
    [InlineData("coin", 1UL, 197UL)]
    [InlineData("coin", 0UL, 0UL)]
    public void MinUtxo_UsesSerializedSizeWithoutAdaFloor(string kind, ulong cost, ulong expected)
    {
        var output = new TransactionOutput
        {
            Address = new Address("addr_test1vz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerspjrlsz").GetBytes(),
            Value = new TransactionOutputValue { Coin = 1000000 }
        };
        if (kind == "multiasset")
            output.Value.MultiAsset = TokenBundleBuilder.Create.AddToken(new byte[28], new byte[] { 0, 1, 2, 3 }, 60).Build();
        if (kind == "datum" || kind == "both")
            output.DatumOption = new DatumOption { Data = new PlutusDataInt { Value = 42 } };
        if (kind == "reference" || kind == "both")
            output.ScriptReference = new ScriptReference { PlutusV2Script = new PlutusV2Script { script = Enumerable.Repeat((byte)61, 100).ToArray() } };

        var bytes = output.Serialize();
        Assert.Equal(expected, output.CalculateMinUtxoLovelace(cost));
        Assert.Equal(bytes, output.Serialize());
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(1000UL)]
    [InlineData(1000000UL)]
    public void MinUtxo_SettlesOnTheCoinItReturns(ulong placeholderCoin)
    {
        var output = new TransactionOutput
        {
            Address = new Address("addr_test1vz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerspjrlsz").GetBytes(),
            Value = new TransactionOutputValue { Coin = placeholderCoin }
        };

        Assert.Equal(849070UL, output.CalculateMinUtxoLovelace(4310));
        Assert.Equal(placeholderCoin, output.Value.Coin);
    }
}
