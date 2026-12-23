using System.Linq;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models.Transactions.TransactionWitnesses;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class TransactionWitnessRegressionTests
{
    [Theory]
    [InlineData(false, "a10681420203")]
    [InlineData(true, "a2038141010681420203")]
    public void PlutusV2Witnesses_RoundTripTheirOwnScripts(bool includeV1, string expectedCbor)
    {
        var witnesses = new TransactionWitnessSet();
        if (includeV1)
            witnesses.PlutusV1Scripts.Add(new PlutusV1Script { script = new byte[] { 0x41, 1 } });
        witnesses.PlutusV2Scripts.Add(new PlutusV2Script { script = new byte[] { 0x42, 2, 3 } });

        var encoded = witnesses.Serialize(null, null);
        Assert.Equal(expectedCbor, encoded.ToStringHex());
        var decoded = encoded.DeserializeTransactionWitnessSet();
        Assert.Equal(encoded, decoded.Serialize());
        var scripts = decoded.Value.PlutusScripts;
        Assert.Equal(includeV1 ? 2 : 1, scripts.Count);
        Assert.Equal(new byte[] { 2, 3 }, scripts.Single(s => s.Language == Models.Ledger.Language.PlutusV2).Bytes.ToArray());
        if (includeV1)
            Assert.Equal(new byte[] { 1 }, scripts.Single(s => s.Language == Models.Ledger.Language.PlutusV1).Bytes.ToArray());
    }
}
