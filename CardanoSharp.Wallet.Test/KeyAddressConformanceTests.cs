using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Utilities;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class KeyAddressConformanceTests
{
    [Theory]
    [InlineData("bytes", true)]
    [InlineData("prefix", true)]
    [InlineData("bytes", false)]
    [InlineData("prefix", false)]
    [InlineData("factory", false)]
    [InlineData("bech32", false)]
    public void ShelleyHashKeysSurviveBufferMutation(string source, bool mutateInput)
    {
        var input = new byte[57];
        var equivalent = Address.FromBytes(input);
        var address = source switch
        {
            "bytes" => new Address(input),
            "prefix" => new Address("addr_test", input),
            "factory" => Address.FromBytes(input),
            "bech32" => Address.FromBech32(equivalent.ToString()),
            _ => throw new ArgumentException(nameof(source))
        };
        var byDefault = new HashSet<Address> { address };
        var byAddress = new HashSet<Address>(address) { address };
        var hash = address.GetHashCode();
        var buffer = mutateInput ? input : address.GetBytes();
        buffer[1] ^= 1;

        Assert.Equal(hash, address.GetHashCode());
        Assert.Equal(equivalent.GetBytes(), address.GetBytes());
        foreach (var set in new[] { byDefault, byAddress })
        {
            Assert.True(set.TryGetValue(address, out var same));
            Assert.True(set.TryGetValue(equivalent, out var decoded));
            Assert.Same(address, same);
            Assert.Same(address, decoded);
        }
    }

    [Theory]
    [InlineData("invalid-one", "invalid-two")]
    [InlineData("addr1mykd6t", "addr_test1yvklnf")]
    [InlineData("addr1mykd6t", "addr1mykd6t")]
    public void FailedAddressParsesUseReferenceIdentity(string left, string right)
    {
        var first = new Address(left);
        var second = new Address(right);
        Assert.Equal(2, new HashSet<Address> { first, second, first }.Count);
        Assert.Equal(2, new HashSet<Address>(first) { first, second, first }.Count);
        Assert.False(first.Equals(second));
        Assert.False(object.Equals(first, second));
        Assert.False(first.Equals(new Address(left)));
        Assert.False(first.Equals(Array.Empty<byte>()));
        Assert.True(first.Equals(first));
        Assert.Null(first.GetBytes());
        Assert.Null(second.GetBytes());
    }

    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Keys", name));
    internal static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }

    [Theory]
    [InlineData("addr128phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcrtw79hu", 1)]
    [InlineData("addr_test12rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcryqrvmw", 0)]
    public void AddressHeader05RoundTripsAsPointerAddress(string bech32, int networkId)
    {
        var csl = Manifest("cip19Addresses").GetProperty(bech32);
        var cslHex = csl.GetProperty("hex").GetString()!;

        var address = Address.FromBech32(bech32);

        Assert.Equal(AddressType.ScriptWithPtrDelegation, address.AddressType);
        Assert.Equal(networkId, address.NetworkId);
        Assert.Equal(csl.GetProperty("networkId").GetInt32(), address.NetworkId);
        Assert.Equal(cslHex, address.ToStringHex());
        Assert.Equal(bech32, Address.FromBytes(cslHex.HexToByteArray()).ToString());
        Assert.Equal(bech32, Address.FromHex(cslHex).ToString());
    }

    private const string Entropy12 = "df9ed25ed146bf43336a5d7cf7395994";
    private const string Entropy15 = "0ccb74f36b7da1649a8144675522d4d8097c6412";
    private const string Entropy24 = "4e828f9a67ddcff0e6391ad4f26ddb7579f59ba14b6dd4baf63dcfdb9d2420da";
    private const string Mnemonic12 = "test walk nut penalty hip pave soap entry language right filter choice";
    private const string Mnemonic15 = "art forum devote street sure rather head chuckle guard poverty release quote oak craft enemy";
    private static readonly MnemonicService Mnemonics = new();

    private static PrivateKey Root(string entropyHex) => new Mnemonic("", entropyHex.HexToByteArray()).GetRootKey();

    private static PublicKey PublicAt(PrivateKey root, PurposeType purpose, int account, RoleType role, int index) =>
        root.Derive().Derive(purpose).Derive(CoinType.Ada).Derive(account).Derive(role).Derive(index).PublicKey;

    private static void AssertCslPublicKey(JsonElement csl, PublicKey key)
    {
        Assert.Equal(csl.GetProperty("key").GetString(), key.Key.ToStringHex());
        Assert.Equal(csl.GetProperty("chaincode").GetString(), key.Chaincode.ToStringHex());
        Assert.Equal(csl.GetProperty("keyHash").GetString(), key.GetKeyHash().ToStringHex());
    }

    [Theory]
    [InlineData("base_serialize_consistency", AddressType.BaseWithScriptDelegation)]
    [InlineData("ptr_serialize_consistency", AddressType.BaseWithPtrDelegation)]
    [InlineData("enterprise_serialize_consistency", AddressType.Enterprise)]
    [InlineData("reward_serialize_consistency", AddressType.ScriptStake)]
    public void CslSerializeConsistencyRoundTripsThroughBytes(string name, AddressType type)
    {
        var csl = Manifest("consistency").GetProperty(name);
        var hex = csl.GetProperty("hex").GetString()!;

        var address = Address.FromHex(hex);

        Assert.Equal(type, address.AddressType);
        Assert.Equal(hex, address.ToStringHex());
        Assert.Equal(hex, Address.FromBech32(address.ToString()).ToStringHex());
        Assert.Equal(csl.GetProperty("decodedNetworkId").GetInt32(), address.NetworkId);
    }

    [Theory]
    [InlineData("base", AddressType.Base, 1)]
    [InlineData("pointer", AddressType.BaseWithPtrDelegation, 2)]
    [InlineData("enterprise", AddressType.Enterprise, 3)]
    [InlineData("reward", AddressType.Stake, 4)]
    public void AddressesNetworkIdMatchesCsl(string name, AddressType type, int networkId)
    {
        var csl = Manifest("networkIds").GetProperty(name);

        var address = Address.FromHex(csl.GetProperty("hex").GetString()!);

        Assert.Equal(type, address.AddressType);
        Assert.Equal(networkId, address.NetworkId);
        Assert.Equal(csl.GetProperty("networkId").GetInt32(), address.NetworkId);
        Assert.Equal(csl.GetProperty("bech32").GetString(), address.ToString());
    }

    [Fact]
    public void EveryCip19HeaderDecodesToCslBytesAndNetwork()
    {
        var vectors = Manifest("cip19Addresses").EnumerateObject().ToArray();
        Assert.Equal(20, vectors.Length);
        foreach (var vector in vectors)
        {
            var hex = vector.Value.GetProperty("hex").GetString()!;
            var address = Address.FromBech32(vector.Name);
            Assert.Equal(hex, address.ToStringHex());
            Assert.Equal(vector.Value.GetProperty("networkId").GetInt32(), address.NetworkId);
            Assert.Equal(vector.Name, Address.FromBytes(hex.HexToByteArray()).ToString());
        }
    }

    [Fact]
    public void MalformedAddressDeserialisationErrors()
    {
        Assert.Throws<FormatException>(() => Address.FromBech32("addr1q9d66zzs27kppmx8qc8h43q7m4hkxp5d39377lvxefvxd8j7eukjsdqc5c97t2zg5guqadepqqx6rc9m7wtnxy6tajjvk4a0kze4ljyuvvrpexg5up2sqxj33363v35gtew"));
    }

    [Fact]
    public void MalformedAddressBytesAreRejectedLikeCsl()
    {
        var cases = Manifest("malformedBytes").EnumerateObject().ToArray();
        Assert.Equal(14, cases.Length);
        foreach (var malformed in cases)
        {
            var hex = malformed.Value.GetString()!;
            Assert.Throws<FormatException>(() => Address.FromBytes(hex.HexToByteArray()));
            Assert.Throws<FormatException>(() => Address.FromHex(hex));
        }
    }

    [Theory]
    [InlineData("qwe")]
    [InlineData("addr1")]
    [InlineData("addr1vx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzers66hrl9")]
    [InlineData("addr1VX2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzers66hrl8")]
    [InlineData("addr1vx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzers66hrlb")]
    public void MalformedBech32IsRejected(string bech32)
    {
        Assert.Throws<FormatException>(() => Address.FromBech32(bech32));
    }

    [Theory]
    [InlineData("zz")]
    [InlineData("619")]
    public void MalformedHexIsRejected(string hex)
    {
        Assert.Throws<FormatException>(() => Address.FromHex(hex));
    }

    [Fact]
    public void ByronAddressBytesAndBase58RequireValidChecksum()
    {
        var bytes = Manifest("bip32").GetProperty("bip32_15_byron").GetProperty("byronBytes").GetString()!.HexToByteArray();
        var address = Address.FromBytes(bytes);
        Assert.Equal(AddressType.Byron, address.AddressType);
        Assert.Equal(bytes, Address.FromBase58(address.ToString()).GetBytes());
        bytes[^1] ^= 1;
        Assert.Throws<FormatException>(() => Address.FromBytes(bytes));
        Assert.Throws<FormatException>(() => Address.FromBase58("0" + address));
    }

    [Fact]
    public void Bip32Base12MatchesCsl()
    {
        var csl = Manifest("bip32").GetProperty("bip32_12_base");
        var mnemonic = Mnemonics.Restore(Mnemonic12);
        Assert.Equal(Entropy12, mnemonic.Entropy.ToStringHex());
        var root = mnemonic.GetRootKey();

        var spend = PublicAt(root, PurposeType.Shelley, 0, RoleType.ExternalChain, 0);
        var stake = PublicAt(root, PurposeType.Shelley, 0, RoleType.Staking, 0);

        AssertCslPublicKey(csl.GetProperty("spend"), spend);
        AssertCslPublicKey(csl.GetProperty("stake"), stake);
        Assert.Equal("addr_test1qz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3jcu5d8ps7zex2k2xt3uqxgjqnnj83ws8lhrn648jjxtwq2ytjqp", AddressUtility.GetBaseAddress(spend, stake, NetworkType.Testnet).ToString());
        Assert.Equal("addr1qx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3jcu5d8ps7zex2k2xt3uqxgjqnnj83ws8lhrn648jjxtwqfjkjv7", AddressUtility.GetBaseAddress(spend, stake, NetworkType.Mainnet).ToString());
    }

    [Fact]
    public void Bip32Base12PathAndPublicDerivationFormsAgree()
    {
        var csl = Manifest("bip32").GetProperty("bip32_12_base");
        var root = Root(Entropy12);

        var (_, spendFromPath) = root.GetKeyPairFromPath("m/1852'/1815'/0'/0/0", withZeroByte: false);
        var account = root.Derive("m/1852'/1815'/0'").GetPublicKey(false);
        var stakeFromAccountPublic = account.Derive(RoleType.Staking).Derive(0).PublicKey;

        AssertCslPublicKey(csl.GetProperty("spend"), spendFromPath);
        AssertCslPublicKey(csl.GetProperty("stake"), stakeFromAccountPublic);
    }

    [Fact]
    public void Bip32Reward12MatchesCsl()
    {
        var stake = PublicAt(Root(Entropy12), PurposeType.Shelley, 0, RoleType.Staking, 0);

        Assert.Equal("stake_test1uqevw2xnsc0pvn9t9r9c7qryfqfeerchgrlm3ea2nefr9hqp8n5xl", AddressUtility.GetStakeAddress(stake, NetworkType.Testnet).ToString());
        Assert.Equal("stake1uyevw2xnsc0pvn9t9r9c7qryfqfeerchgrlm3ea2nefr9hqxdekzz", AddressUtility.GetStakeAddress(stake, NetworkType.Mainnet).ToString());
    }

    [Fact]
    public void Bip32Byron15DerivesTheCslIcarusKey()
    {
        var csl = Manifest("bip32").GetProperty("bip32_15_byron");
        var mnemonic = Mnemonics.Restore(Mnemonic15);
        Assert.Equal(Entropy15, mnemonic.Entropy.ToStringHex());

        var key = PublicAt(mnemonic.GetRootKey(), PurposeType.Byron, 0, RoleType.ExternalChain, 0);

        AssertCslPublicKey(csl.GetProperty("key"), key);
        Assert.Equal("Ae2tdPwUPEZHtBmjZBF4YpMkK9tMSPTE2ADEZTPN97saNkhG78TvXdp3GDk", csl.GetProperty("base58").GetString());
    }

    [Fact]
    public void Bip32Base24MultisigHdDerivationMatchesCsl()
    {
        var csl = Manifest("bip32").GetProperty("bip32_24_base_multisig_hd_derivation");
        var root = Root(Entropy24);

        var spend = PublicAt(root, PurposeType.MultiSig, 0, RoleType.ExternalChain, 0);
        var stake = PublicAt(root, PurposeType.MultiSig, 0, RoleType.Staking, 0);

        AssertCslPublicKey(csl.GetProperty("spend"), spend);
        AssertCslPublicKey(csl.GetProperty("stake"), stake);
        Assert.Equal("addr_test1qz8fg2e9yn0ga6sav0760cxmx0antql96mfuhqgzcc5swugw2jqqlugnx9qjep9xvcx40z0zfyep55r2t3lav5smyjrs96cusg", AddressUtility.GetBaseAddress(spend, stake, NetworkType.Testnet).ToString());
        Assert.Equal("addr1qx8fg2e9yn0ga6sav0760cxmx0antql96mfuhqgzcc5swugw2jqqlugnx9qjep9xvcx40z0zfyep55r2t3lav5smyjrsxv9uuh", AddressUtility.GetBaseAddress(spend, stake, NetworkType.Mainnet).ToString());
    }

    [Fact]
    public void Xprv128RoundTripsTheRootKey()
    {
        const string root = "b8f2bece9bdfe2b0282f5bad705562ac996efb6af96b648f4445ec44f47ad95c10e3d72f26ed075422a36ed8585c745a0e1150bcceba2357d058636991f38a3791e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4";
        const string xprv128 = "b8f2bece9bdfe2b0282f5bad705562ac996efb6af96b648f4445ec44f47ad95c10e3d72f26ed075422a36ed8585c745a0e1150bcceba2357d058636991f38a37cf76399a210de8720e9fa894e45e41e29ab525e30bc402801c076250d1585bcd91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4";
        var csl = Manifest("xprv");

        var key = Root(Entropy15);

        Assert.Equal(root, key.ToBytes().ToStringHex());
        Assert.Equal(xprv128, key.To128Xprv().ToStringHex());
        var copy = PrivateKey.From128Xprv(xprv128.HexToByteArray());
        Assert.Equal(root, copy.ToBytes().ToStringHex());
        Assert.Equal(csl.GetProperty("rootBech32").GetString(), key.ToBech32());
        Assert.Equal(csl.GetProperty("rootBech32").GetString(), copy.ToBech32());
        Assert.Equal(root, PrivateKey.FromBech32(key.ToBech32()).ToBytes().ToStringHex());
        Assert.Equal(root, PrivateKey.FromHex(root).ToBytes().ToStringHex());
    }

    [Fact]
    public void Xprv128IgnoresTheEmbeddedPublicKeyLikeCsl()
    {
        var csl = Manifest("xprv");
        Assert.True(csl.GetProperty("mismatchedPublicKeyAccepted").GetBoolean());
        var bytes = Root(Entropy15).To128Xprv();
        for (var i = 64; i < 96; i++) bytes[i] = 1;

        Assert.Equal(csl.GetProperty("root").GetString(), PrivateKey.From128Xprv(bytes).ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData(127)]
    [InlineData(129)]
    [InlineData(0)]
    public void Xprv128RejectsOtherLengths(int length)
    {
        Assert.Throws<FormatException>(() => PrivateKey.From128Xprv(new byte[length]));
    }

    [Fact]
    public void ChaincodeGenMatchesCsl()
    {
        var key = Root(Entropy15);

        Assert.Equal("91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4", key.Chaincode.ToStringHex());
        Assert.Equal("91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4", key.GetPublicKey(false).Chaincode.ToStringHex());
        Assert.Equal(Manifest("xprv").GetProperty("rootPublicKey").GetString(), key.GetPublicKey(false).Key.ToStringHex());
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("extended")]
    public void PrivateKeyFromBech32MatchesCsl(string name)
    {
        var csl = Manifest("privateKeys").GetProperty(name);
        var hex = csl.GetProperty("hex").GetString()!;

        var key = PrivateKey.FromHex(hex);

        Assert.Equal(csl.GetProperty("bech32").GetString(), key.ToBech32());
        Assert.Equal(hex, PrivateKey.FromBech32(key.ToBech32()).ToBytes().ToStringHex());
        Assert.Equal(csl.GetProperty("publicKey").GetString(), key.GetPublicKey(false).Key.ToStringHex());
    }

    [Theory]
    [InlineData("qwe")]
    [InlineData("stake1uyevw2xnsc0pvn9t9r9c7qryfqfeerchgrlm3ea2nefr9hqxdekzz")]
    public void PrivateKeyFromBech32RejectsOtherStrings(string bech32)
    {
        Assert.Throws<FormatException>(() => PrivateKey.FromBech32(bech32));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(65)]
    [InlineData(97)]
    public void PrivateKeyBytesRejectOtherLengths(int length)
    {
        Assert.Throws<FormatException>(() => PrivateKey.FromBytes(new byte[length]));
    }

    [Fact]
    public void KeyHashesExcludeTheChainCode()
    {
        var csl = Manifest("bip32").GetProperty("bip32_12_base").GetProperty("spend");
        var key = PublicAt(Root(Entropy12), PurposeType.Shelley, 0, RoleType.ExternalChain, 0);

        Assert.Equal(32, key.Key.Length);
        Assert.Equal(32, key.Chaincode.Length);
        Assert.Equal(csl.GetProperty("keyHash").GetString(), key.GetKeyHash().ToStringHex());
        Assert.Equal(HashUtility.Blake2b224(key.Key), key.GetKeyHash());
        Assert.NotEqual(HashUtility.Blake2b224(key.Key.Concat(key.Chaincode).ToArray()), key.GetKeyHash());
        Assert.Equal(key.GetKeyHash(), new PublicKey(key.Key, Array.Empty<byte>()).GetKeyHash());
    }

    [Fact]
    public void KeyHashRejectsKeysThatAreNot32Bytes()
    {
        var withZeroByte = Root(Entropy12).GetPublicKey(withZeroByte: true);

        Assert.Equal(33, withZeroByte.Key.Length);
        Assert.Throws<ArgumentException>(() => withZeroByte.GetKeyHash());
    }

    [Theory]
    [InlineData(9, 12)]
    [InlineData(12, 16)]
    [InlineData(15, 20)]
    [InlineData(18, 24)]
    [InlineData(21, 28)]
    [InlineData(24, 32)]
    public void SupportedMnemonicLengthsGenerateAndRestore(int words, int entropyBytes)
    {
        var generated = Mnemonics.Generate(words);

        Assert.Equal(words, generated.Words.Split(' ').Length);
        Assert.Equal(entropyBytes, generated.Entropy.Length);
        Assert.Equal(generated.Entropy, Mnemonics.Restore(generated.Words).Entropy);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(27)]
    public void UnsupportedMnemonicLengthsAreRejected(int words)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Mnemonics.Generate(words));
        Assert.Throws<FormatException>(() => Mnemonics.Restore(string.Join(" ", Enumerable.Repeat("abandon", words))));
    }

    [Fact]
    public void MnemonicWithWrongChecksumIsRejected()
    {
        Assert.Throws<FormatException>(() => Mnemonics.Restore("test walk nut penalty hip pave soap entry language right filter filter"));
    }

    [Fact]
    public void SeedKeySignaturesVerifyWithItsPublicKey()
    {
        var key = PrivateKey.FromHex(Manifest("privateKeys").GetProperty("normal").GetProperty("hex").GetString()!);
        var message = new byte[] { 1, 2, 3 };

        Assert.True(key.GetPublicKey(false).Verify(message, key.Sign(message)));
    }

    [Fact]
    public void KeyFixtureArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = SHA256.Create();
        var artifacts = manifest.RootElement.GetProperty("artifacts").EnumerateObject().ToArray();
        Assert.Equal(17, artifacts.Length);
        foreach (var artifact in artifacts)
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }
}
