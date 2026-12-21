using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public partial class CompletionTests
{
    private static MultiAsset Token(byte policy) => new(new Dictionary<Bytes, Assets>
    {
        [Repeat(policy, 28)] = new(new Dictionary<Bytes, ulong> { [default] = 1 })
    });

    private static ProtocolParameters BoundaryParameters(ulong perByte = 0)
    {
        var p = Parameters;
        return new ProtocolParameters(p.Version, p.Fees with { PerByte = perByte, Fixed = 1 },
            p.CostModels, 1, 8000, 38, p.MaxTxExUnits, 150, 3, 1, 1, 1, 1);
    }

    [Theory]
    [InlineData(0, 33068)]
    [InlineData(1, 33350)]
    public void ChangeFitsAfterDeductingFinalFee(int perByte, int secondCoin)
    {
        var dest = Repeat(0x60, 29);
        var second = new TransactionInput(Repeat(2, 32), 0);
        var ctx = new CompletionContext(BoundaryParameters((ulong)perByte), new[]
        {
            new Utxo(Input, new TransactionOutput(Change, new Value(32768, Token(1)))),
            new Utxo(second, new TransactionOutput(Change, (ulong)secondCoin))
        });
        TransactionBuilder Make() => Payment().AddInput(second).SetChangeAddress(dest)
            .AddOutput(new TransactionOutput(Change, 300));
        var available = 32768UL + (ulong)secondCoin - 300;
        if (perByte == 0)
            Assert.Equal(1UL, Make().AddOutput(new TransactionOutput(dest, new Value(65535, Token(1))))
                .Complete(ctx).Body.Value.Fee);

        var body = Make().Complete(ctx).Body.Value;
        Assert.Equal(2, body.Outputs.Count);
        Assert.Equal(new Value(available - body.Fee, Token(1)), body.Outputs[1].Value.Amount);
        Assert.True(body.Outputs[1].Value.Coin <= 65535);
        if (perByte == 0) Assert.Equal(1UL, body.Fee);
        else Assert.True(body.Fee > 283);
    }

    [Fact]
    public void ChangeThatStillExceedsTheLimitReturnsExtraCoinSeparately()
    {
        var dest = Repeat(0x60, 29);
        var second = new TransactionInput(Repeat(2, 32), 0);
        var ctx = new CompletionContext(BoundaryParameters(), new[]
        {
            new Utxo(Input, new TransactionOutput(Change, new Value(32768, Token(1)))),
            new Utxo(second, new TransactionOutput(Change, 33069))
        });
        var body = Payment().AddInput(second).SetChangeAddress(dest)
            .AddOutput(new TransactionOutput(Change, 300)).Complete(ctx).Body.Value;
        Assert.Equal(1UL, body.Fee);
        Assert.Equal(3, body.Outputs.Count);
        Assert.Equal(Token(1), body.Outputs[1].Value.Amount.MultiAsset);
        Assert.Null(body.Outputs[2].Value.Amount.MultiAsset);
        Assert.Equal(65536UL, body.Outputs[1].Value.Coin + body.Outputs[2].Value.Coin);
        Assert.All(body.Outputs, output => output.ValidateOutput(1, 38, 8000));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SplitUsesActualMinimaBeforeRetryingWallet(bool spare)
    {
        var dest = Repeat(0x60, 29);
        var second = new TransactionInput(Repeat(2, 32), 0);
        var wallet = new[] { new Utxo(new TransactionInput(Repeat(3, 32), 0), new TransactionOutput(Change, 1000)) };
        var ctx = new CompletionContext(BoundaryParameters(), new[]
        {
            new Utxo(Input, new TransactionOutput(Change, new Value(400, Token(1)))),
            new Utxo(second, new TransactionOutput(Change, new Value(400, Token(2))))
        }, spare ? wallet : null);
        TransactionBuilder Make() => Payment().AddInput(second).SetChangeAddress(dest)
            .AddOutput(new TransactionOutput(Change, 329));
        var control = Make().AddOutput(new TransactionOutput(dest, new Value(235, Token(1))))
            .AddOutput(new TransactionOutput(dest, new Value(235, Token(2))));
        Assert.Equal(1UL, control.Complete(ctx).Body.Value.Fee);

        var body = Make().Complete(ctx).Body.Value;
        Assert.Equal(2, body.Inputs.Count);
        Assert.Equal(1UL, body.Fee);
        Assert.Equal(3, body.Outputs.Count);
        Assert.Equal(470UL, body.Outputs[1].Value.Coin + body.Outputs[2].Value.Coin);
        Assert.Equal(Token(1), body.Outputs[1].Value.Amount.MultiAsset);
        Assert.Equal(Token(2), body.Outputs[2].Value.Amount.MultiAsset);
        Assert.All(body.Outputs.Skip(1), output =>
        {
            Assert.Equal(dest, output.Value.Address);
            output.ValidateOutput(1, 38, 8000);
        });
    }
}
