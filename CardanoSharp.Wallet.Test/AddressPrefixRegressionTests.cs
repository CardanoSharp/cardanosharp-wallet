using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Utilities;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class AddressPrefixRegressionTests
{
    // CIP-19 by Matthias Benkort, CC-BY-4.0 (https://creativecommons.org/licenses/by/4.0/). Harness adapted here.
    // https://github.com/cardano-foundation/CIPs/blob/6424b4fd8c76e61b78feb303182a7aa61453e78d/CIP-0019/README.md#test-vectors
    [Theory]
    [InlineData("addr1qx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3n0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgse35a3x", AddressType.Base, "addr", NetworkType.Mainnet)]
    [InlineData("addr1z8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gten0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgs9yc0hh", AddressType.Script, "addr", NetworkType.Mainnet)]
    [InlineData("addr1yx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerkr0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shs2z78ve", AddressType.BaseWithScriptDelegation, "addr", NetworkType.Mainnet)]
    [InlineData("addr1x8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gt7r0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shskhj42g", AddressType.ScriptWithScriptDelegation, "addr", NetworkType.Mainnet)]
    [InlineData("addr1gx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer5pnz75xxcrzqf96k", AddressType.BaseWithPtrDelegation, "addr", NetworkType.Mainnet)]
    [InlineData("addr128phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcrtw79hu", AddressType.ScriptWithPtrDelegation, "addr", NetworkType.Mainnet)]
    [InlineData("addr1vx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzers66hrl8", AddressType.Enterprise, "addr", NetworkType.Mainnet)]
    [InlineData("addr1w8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcyjy7wx", AddressType.EnterpriseScript, "addr", NetworkType.Mainnet)]
    [InlineData("stake1uyehkck0lajq8gr28t9uxnuvgcqrc6070x3k9r8048z8y5gh6ffgw", AddressType.Stake, "stake", NetworkType.Mainnet)]
    [InlineData("stake178phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcccycj5", AddressType.ScriptStake, "stake", NetworkType.Mainnet)]
    [InlineData("addr_test1qz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3n0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgs68faae", AddressType.Base, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1zrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gten0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgsxj90mg", AddressType.Script, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1yz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerkr0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shsf5r8qx", AddressType.BaseWithScriptDelegation, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1xrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gt7r0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shs4p04xh", AddressType.ScriptWithScriptDelegation, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1gz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer5pnz75xxcrdw5vky", AddressType.BaseWithPtrDelegation, "addr", NetworkType.Testnet)]
    [InlineData("addr_test12rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcryqrvmw", AddressType.ScriptWithPtrDelegation, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1vz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerspjrlsz", AddressType.Enterprise, "addr", NetworkType.Testnet)]
    [InlineData("addr_test1wrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcl6szpr", AddressType.EnterpriseScript, "addr", NetworkType.Testnet)]
    [InlineData("stake_test1uqehkck0lajq8gr28t9uxnuvgcqrc6070x3k9r8048z8y5gssrtvn", AddressType.Stake, "stake", NetworkType.Testnet)]
    [InlineData("stake_test17rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcljw6kf", AddressType.ScriptStake, "stake", NetworkType.Testnet)]
    public void Cip19_AllAddressTypesRoundTripThroughBytes(string bech32, AddressType type, string prefix, NetworkType network)
    {
        var decoded = new Address(bech32);

        Assert.Equal(type, decoded.AddressType);
        Assert.Equal(prefix, AddressUtility.GetPrefixHeader(type));
        var rebuilt = new Address(decoded.GetBytes());
        Assert.Equal(type, rebuilt.AddressType);
        Assert.Equal(network, rebuilt.NetworkType);
        Assert.Equal(bech32, rebuilt.ToString());
    }
}
