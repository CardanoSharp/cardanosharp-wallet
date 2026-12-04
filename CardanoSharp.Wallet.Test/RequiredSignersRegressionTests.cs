using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using CardanoSharp.Wallet.Utilities;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class RequiredSignersRegressionTests
{
    // Exact CSL-created transaction reported in GitHub issue #111.
    private const string ReportedTransaction = "84a700818258207043c6744f9c699e2e5f43df08ffc3dbb259a89383a4023d133cc3b8bc5b5bae0101838258390005acdfa65952ac8a7b0cf168d4912535b117f5998967ee742644dcc405bc59d947656b4167d84497085d372b58f74b2057c8c542a11c22be1a001e848082583900c010c94c93bbe65283293a9946719b9277b325a0ab07e787b78572bac151e09314abc3031eae0f450ac4f3bbac851b9947ab4651433d47a81a003d0900825839001bcb60012703fcb4d6c97f1a177163e1797133b859a2b4feed0635657bcba45a50d5547e72cbad7a330c051a14b410a08dca551ed40e998d821a0048d9a3a1581c373b7956817434b15b87717075359307b1f1f6911ee03c4cb2004eb3a1581c6f636361656361746943686965664d6f62696c6974794f726368657301021a0003719d031a00bc177f0758206d600030ef909d098d217e07f0f34efee88a9b67740ad747a2833ec06cb091ae09a1581c373b7956817434b15b87717075359307b1f1f6911ee03c4cb2004eb3a1581c6f636361656361746943686965664d6f62696c6974794f7263686573010e82581c25ab8e56be62c4bf8a22db139f2c6a90793d21c17b99b9aaebf5f5f2581c20763045c339d6f996e02a0a81ca5f41aa3898e964fd3206caf12f75a101818201818200581c20763045c339d6f996e02a0a81ca5f41aa3898e964fd3206caf12f75f5f6";

    [Fact]
    public void ReportedCslTransaction_RetainsRequiredSignersBytesAndBodyHash()
    {
        var bytes = ReportedTransaction.HexToByteArray();
        var transaction = bytes.DeserializeTransaction();

        Assert.Collection(transaction.TransactionBody.RequiredSigners,
            signer => Assert.Equal("25ab8e56be62c4bf8a22db139f2c6a90793d21c17b99b9aaebf5f5f2".HexToByteArray(), signer),
            signer => Assert.Equal("20763045c339d6f996e02a0a81ca5f41aa3898e964fd3206caf12f75".HexToByteArray(), signer));
        Assert.Equal(bytes, transaction.Serialize());
        Assert.Equal("fc65b8e2bb040d8eb9b15aed7e11b07605f26212fdf7f2903c5970a2c17b9c0a",
            HashUtility.Blake2b256(transaction.TransactionBody.Serialize(null)).ToStringHex());
    }
}
