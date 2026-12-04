using System.Linq;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Extensions.Models.Transactions;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Models.Transactions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.NativeScripts;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using PeterO.Cbor2;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class ScriptReferenceRegressionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ScriptReference_RoundTripsNativeV1AndV2(int language)
    {
        var scriptBytes = Enumerable.Repeat((byte)61, 29).ToArray();
        var reference = language switch
        {
            0 => new ScriptReference { NativeScript = new NativeScript { InvalidBefore = new ScriptInvalidBefore { Before = 20 } } },
            1 => new ScriptReference { PlutusV1Script = new PlutusV1Script { script = scriptBytes } },
            _ => new ScriptReference { PlutusV2Script = new PlutusV2Script { script = scriptBytes } }
        };
        var expected = language == 0 ? "d818458200820414" : "d8185821820" + language + "581d" + string.Concat(Enumerable.Repeat("3d", 29));
        var bytes = reference.GetCBOR().EncodeToBytes();
        Assert.Equal(expected, bytes.ToStringHex());

        var decoded = CBORObject.DecodeFromBytes(bytes).GetScriptReference();
        Assert.Equal(bytes, decoded.GetCBOR().EncodeToBytes());
        if (language == 0)
            Assert.Equal(20U, decoded.NativeScript.InvalidBefore.Before);
        else if (language == 1)
            Assert.Equal(scriptBytes, decoded.PlutusV1Script.script);
        else
            Assert.Equal(scriptBytes, decoded.PlutusV2Script.script);

        var output = new TransactionOutput
        {
            Address = new Address("addr_test1vz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerspjrlsz").GetBytes(),
            Value = new TransactionOutputValue { Coin = 1000000 },
            ScriptReference = reference
        };
        var outputBytes = output.Serialize();
        Assert.Equal(outputBytes, outputBytes.DeserializeTransactionOutput().Serialize());
    }
}
