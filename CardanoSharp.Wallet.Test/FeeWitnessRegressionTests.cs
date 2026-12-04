using System.Collections.Generic;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Transactions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class FeeWitnessRegressionTests
{
    private const string UnsignedTransaction = "84a30081825820000000000000000000000000000000000000000000000000000000000000000000018182581d60000000000000000000000000000000000000000000000000000000001a001e8480021a00029810a0f5f6";

    [Theory]
    [InlineData(0, 159253u)]
    [InlineData(1, 163785u)]
    [InlineData(2, 168229u)]
    public void CalculateAndSetFee_WithoutWitnessSetCountsMocksAndRestoresAbsence(int mockCount, uint expectedFee)
    {
        var transaction = UnsignedTransaction.HexToByteArray().DeserializeTransaction();
        Assert.Null(transaction.TransactionWitnessSet);

        var fee = transaction.CalculateAndSetFee(a: 44, b: 155381, numberOfVKeyWitnessesToMock: mockCount);

        Assert.Equal(expectedFee, fee);
        Assert.Equal((ulong)expectedFee, transaction.TransactionBody.Fee);
        Assert.Null(transaction.TransactionWitnessSet);
    }

    [Fact]
    public void CalculateAndSetFee_PreservesExistingListWitnessesAndRemovesOnlyMocks()
    {
        var transaction = UnsignedTransaction.HexToByteArray().DeserializeTransaction();
        var witness = new VKeyWitness { VKey = new PublicKey(new byte[32], null), Signature = new byte[64] };
        var witnesses = new TransactionWitnessSet { VKeyWitnesses = new List<VKeyWitness> { witness } };
        transaction.TransactionWitnessSet = witnesses;

        transaction.CalculateAndSetFee(a: 44, b: 155381, numberOfVKeyWitnessesToMock: 2);

        Assert.Same(witnesses, transaction.TransactionWitnessSet);
        Assert.Same(witness, Assert.Single(witnesses.VKeyWitnesses));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CalculateAndSetFee_WhenCalculationThrowsRestoresWitnessState(bool hasWitnessSet)
    {
        var witnesses = hasWitnessSet ? new TransactionWitnessSet() : null;
        var transaction = new Transaction { TransactionWitnessSet = witnesses };

        Assert.Throws<System.NullReferenceException>(() =>
            transaction.CalculateAndSetFee(numberOfVKeyWitnessesToMock: 2));

        Assert.Same(witnesses, transaction.TransactionWitnessSet);
        if (witnesses != null)
            Assert.Empty(witnesses.VKeyWitnesses);
    }
}
