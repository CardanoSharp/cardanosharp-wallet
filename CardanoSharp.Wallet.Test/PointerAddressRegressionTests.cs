using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Addresses;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class PointerAddressRegressionTests
{
    [Theory]
    [InlineData("addr128phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcrtw79hu", NetworkType.Mainnet, "51")]
    [InlineData("addr_test12rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcryqrvmw", NetworkType.Testnet, "50")]
    public void Cip19Type05_DecodesScriptPaymentWithPointer(string bech32, NetworkType network, string header)
    {
        var expectedBytes = (header + "c37b1b5dc0669f1d3c61a6fddb2e8fde96be87b881c60bce8e8d542f8198bd431b03").HexToByteArray();
        var address = new Address(bech32);

        Assert.Equal(AddressType.ScriptWithPtrDelegation, address.AddressType);
        Assert.Equal(network, address.NetworkType);
        Assert.Equal(expectedBytes, address.GetBytes());
        var fromBytes = new Address(expectedBytes);
        Assert.Equal(AddressType.ScriptWithPtrDelegation, fromBytes.AddressType);
        Assert.Equal(bech32, fromBytes.ToString());
    }
}
