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

    private static ProtocolParameters BoundaryParameters(ulong perByte = 0, uint maxValueSize = 38)
    {
        var p = Parameters;
        return new ProtocolParameters(p.Version, p.Fees with { PerByte = perByte, Fixed = 1 },
            p.CostModels, 1, 8000, maxValueSize, p.MaxTxExUnits, 150, 3, 1, 1, 1, 1);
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

    [Theory]
    [InlineData(2, 250, false)]
    [InlineData(2, 250, true)]
    [InlineData(2, 255, false)]
    [InlineData(3, 250, true)]
    public void SplitSharesSurplusBeforeSelectingMoreInputs(int count, int coin, bool spare)
    {
        var dest = Repeat(0x60, 29);
        var funding = new TransactionInput(Repeat(9, 32), 0);
        var tokens = Enumerable.Range(1, count).Select(i => new Utxo(
            new TransactionInput(Repeat((byte)i, 32), 0),
            new TransactionOutput(dest, new Value((ulong)coin, Token((byte)i))))).ToArray();
        var wallet = new[] { new Utxo(new TransactionInput(Repeat(10, 32), 0), new TransactionOutput(Change, 1000)) };
        var ctx = new CompletionContext(BoundaryParameters(maxValueSize: 37),
            tokens.Append(new Utxo(funding, new TransactionOutput(Change, 301))), spare ? wallet : null);
        TransactionBuilder Make()
        {
            var builder = Payment().SetChangeAddress(dest).AddOutput(new TransactionOutput(Change, 300));
            foreach (var token in tokens.Skip(1)) builder.AddInput(token.Input);
            return builder.AddInput(funding);
        }
        var control = Make();
        foreach (var token in tokens) control.AddOutput(token.Output);
        Assert.Equal(1UL, control.Complete(ctx).Body.Value.Fee);

        var body = Make().Complete(ctx).Body.Value;
        Assert.Equal(count + 1, body.Inputs.Count);
        Assert.Equal(1UL, body.Fee);
        var change = body.Outputs.Skip(1).ToArray();
        Assert.Equal(tokens.Select(t => t.Output.Amount.MultiAsset), change.Select(o => o.Value.Amount.MultiAsset));
        Assert.Equal((ulong)(coin * count), change.Aggregate(0UL, (sum, o) => sum + o.Value.Coin));
        Assert.All(change, output =>
        {
            Assert.Equal(dest, output.Value.Address);
            output.ValidateOutput(1, 37, 8000);
        });
    }

    [Fact]
    public void SplitCannotReturnMoreThanTheCombinedCapacityAtAnExactFee()
    {
        var dest = Repeat(0x60, 29);
        var second = new TransactionInput(Repeat(2, 32), 0);
        var third = new TransactionInput(Repeat(3, 32), 0);
        var ctx = new CompletionContext(BoundaryParameters(maxValueSize: 37), new[]
        {
            new Utxo(Input, new TransactionOutput(dest, new Value(255, Token(1)))),
            new Utxo(second, new TransactionOutput(dest, new Value(255, Token(2)))),
            new Utxo(third, new TransactionOutput(Change, 302))
        });
        var builder = Payment().AddInput(second).AddInput(third).SetChangeAddress(dest)
            .AddOutput(new TransactionOutput(Change, 300));
        Assert.Throws<System.InvalidOperationException>(() => builder.SetFee(1).Complete(ctx));
        var body = builder.SetFee(2).Complete(ctx).Body.Value;
        Assert.Equal(2UL, body.Fee);
        Assert.Equal(3, body.Outputs.Count);
        Assert.All(body.Outputs.Skip(1), output => Assert.Equal(255UL, output.Value.Coin));
    }

    [Fact]
    public void RedistributedChangeUsesTheSignedSizeFee()
    {
        var dest = Repeat(0x60, 29);
        var second = new TransactionInput(Repeat(2, 32), 0);
        var third = new TransactionInput(Repeat(3, 32), 0);
        var a = new TransactionOutput(dest, new Value(250, Token(1)));
        var b = new TransactionOutput(dest, new Value(250, Token(2)));
        var p = BoundaryParameters(perByte: 1, maxValueSize: 37);
        CompletionContext Funds(ulong fee) => new(p, new[]
        {
            new Utxo(Input, a), new Utxo(second, b), new Utxo(third, new TransactionOutput(dest, 300 + fee))
        });
        TransactionBuilder Make() => Payment().AddInput(second).AddInput(third).SetChangeAddress(dest)
            .AddOutput(new TransactionOutput(Change, 300));
        var key = CardanoSharp.Wallet.Models.Keys.PrivateKey.FromHex((string)Data["signingKey"]);
        var control = Make().SetFee(1000).AddOutput(a).AddOutput(b).Complete(Funds(1000)).Sign(key);
        var expected = control.MinimumFee(p.Fees, Funds(1000).Resolved);
        var ctx = Funds(expected);
        var signed = Make().Complete(ctx).Sign(key);
        var body = signed.Body.Value;
        Assert.Equal(expected, body.Fee);
        Assert.Equal(signed.MinimumFee(p.Fees, ctx.Resolved), body.Fee);
        Assert.Equal(3, body.Outputs.Count);
        Assert.Equal(500UL, body.Outputs[1].Value.Coin + body.Outputs[2].Value.Coin);
        Assert.All(body.Outputs, output => output.ValidateOutput(1, 37, 8000));
    }
}
