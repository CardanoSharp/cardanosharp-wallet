using System;
using System.Linq;
using System.Text.RegularExpressions;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class GovernanceKeyTests
{
    private static Bytes TxId(byte fill) => new(Enumerable.Repeat(fill, 32).ToArray());

    [Fact]
    public void Cip129ActionIndex256RoundTrips()
    {
        var id = new GovernanceActionId(TxId(0x11), 256);

        var bech32 = id.ToCip129Bech32();
        var decoded = GovernanceActionId.FromCip129Bech32(bech32);

        Assert.StartsWith("gov_action1", bech32);
        Assert.Equal(new string('1', 64) + "0100", id.ToCip129Hex());
        Assert.Equal(256u, decoded.Index);
        Assert.Equal(id, decoded);
    }

    private sealed record Entry(string Hex, string Bech32);
    private sealed record RoleVector(GovernanceKeyRole Role, RoleType Path, Entry[] Entries)
    {
        public Entry SigningKey => Entries[0];
        public Entry VerificationKey => Entries[1];
        public Entry ExtendedSigningKey => Entries[2];
        public Entry ExtendedVerificationKey => Entries[3];
        public Entry LegacyKeyHash => Entries[4];
        public Entry KeyHash => Entries[5];
        public Entry Cip129KeyHash => Entries[6];
        public Entry[] LegacyScripts => new[] { Entries[7], Entries[9] };
        public Entry[] Cip129Scripts => new[] { Entries[8], Entries[10] };
    }

    private static (string Mnemonic, int Account, RoleVector[] Roles) Cip105Vector(int number)
    {
        var text = System.Text.Encoding.UTF8.GetString(KeyAddressConformanceTests.Fixture($"ReferenceSources/cip-0105-test-vector-{number}.md"));
        var hexes = Regex.Matches(text, "^Hex: `([0-9a-f]+)`", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
        var bech32s = Regex.Matches(text, "^Bech32: `([0-9a-z_]+)`", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(33, hexes.Length);
        Assert.Equal(33, bech32s.Length);
        var mnemonic = Regex.Match(text, @"\*\*Mnemonic:\*\* `([a-z ]+)`").Groups[1].Value;
        var account = (int)(Convert.ToUInt32(Regex.Match(text, @"\*\*Account index:\*\* `0x([0-9a-f]+)`").Groups[1].Value, 16) - 0x80000000);
        var roles = new[] { (GovernanceKeyRole.DRep, RoleType.DRep), (GovernanceKeyRole.CommitteeCold, RoleType.CommitteeCold), (GovernanceKeyRole.CommitteeHot, RoleType.CommitteeHot) };
        return (mnemonic, account, roles.Select((r, i) => new RoleVector(r.Item1, r.Item2,
            Enumerable.Range(i * 11, 11).Select(j => new Entry(hexes[j], bech32s[j])).ToArray())).ToArray());
    }

    [Fact]
    public void Cip1852GovernanceRolesAreThreeFourAndFive()
    {
        Assert.Equal(3, (int)RoleType.DRep);
        Assert.Equal(4, (int)RoleType.CommitteeCold);
        Assert.Equal(5, (int)RoleType.CommitteeHot);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 256)]
    [InlineData(3, 0)]
    [InlineData(4, 256)]
    public void Cip105VectorKeysDeriveAndEncode(int number, int expectedAccount)
    {
        var (mnemonic, account, roles) = Cip105Vector(number);
        Assert.Equal(expectedAccount, account);
        var root = new MnemonicService().Restore(mnemonic).GetRootKey();

        foreach (var vector in roles)
        {
            var node = root.Derive().Derive(PurposeType.Shelley).Derive(CoinType.Ada).Derive(account).Derive(vector.Path).Derive(0);
            var (fromPath, _) = root.GetKeyPairFromPath($"m/1852'/1815'/{account}'/{(int)vector.Path}/0");
            var key = node.PrivateKey;
            var pub = node.PublicKey;

            Assert.Equal(fromPath.ToBytes(), key.ToBytes());
            Assert.Equal(vector.SigningKey.Hex, key.Key.ToStringHex());
            Assert.Equal(vector.VerificationKey.Hex, pub.Key.ToStringHex());
            Assert.Equal(vector.ExtendedSigningKey.Hex, key.ToBytes().ToStringHex());
            Assert.Equal(vector.ExtendedVerificationKey.Hex, pub.Key.Concat(pub.Chaincode).ToArray().ToStringHex());
            Assert.Equal(vector.KeyHash.Hex, pub.GetKeyHash().ToStringHex());
            Assert.Equal(vector.LegacyKeyHash.Hex, vector.KeyHash.Hex);

            Assert.Equal(vector.SigningKey.Bech32, GovernanceKeyBech32.SigningKey(key, vector.Role));
            Assert.Equal(vector.ExtendedSigningKey.Bech32, GovernanceKeyBech32.ExtendedSigningKey(key, vector.Role));
            Assert.Equal(vector.VerificationKey.Bech32, GovernanceKeyBech32.VerificationKey(pub, vector.Role));
            Assert.Equal(vector.ExtendedVerificationKey.Bech32, GovernanceKeyBech32.ExtendedVerificationKey(pub, vector.Role));
            Assert.Equal(vector.KeyHash.Bech32, GovernanceKeyBech32.VerificationKeyHash(pub, vector.Role));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Cip105VectorKeyBech32Decodes(int number)
    {
        foreach (var vector in Cip105Vector(number).Roles)
        {
            var forms = new[]
            {
                (vector.SigningKey, GovernanceKeyForm.SigningKey), (vector.ExtendedSigningKey, GovernanceKeyForm.ExtendedSigningKey),
                (vector.VerificationKey, GovernanceKeyForm.VerificationKey), (vector.ExtendedVerificationKey, GovernanceKeyForm.ExtendedVerificationKey),
                (vector.KeyHash, GovernanceKeyForm.VerificationKeyHash)
            };
            foreach (var (entry, form) in forms)
            {
                var decoded = GovernanceKeyBech32.Decode(entry.Bech32);
                Assert.Equal(vector.Role, decoded.Role);
                Assert.Equal(form, decoded.Form);
                Assert.Equal(entry.Hex, decoded.Bytes.ToStringHex());
            }
            Assert.Equal(vector.ExtendedSigningKey.Hex, GovernanceKeyBech32.Decode(vector.ExtendedSigningKey.Bech32).ToPrivateKey().ToBytes().ToStringHex());
            var xvk = GovernanceKeyBech32.Decode(vector.ExtendedVerificationKey.Bech32).ToPublicKey();
            Assert.Equal(vector.KeyHash.Hex, xvk.GetKeyHash().ToStringHex());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Cip105VectorIdentifiersEmitCip129AndReadLegacy(int number)
    {
        foreach (var vector in Cip105Vector(number).Roles)
        {
            var key = new GovernanceCredentialId(vector.Role, new Bytes(vector.KeyHash.Hex.HexToByteArray()), isScript: false);
            Assert.Equal(vector.Cip129KeyHash.Hex, key.ToCip129Hex());
            Assert.Equal(vector.Cip129KeyHash.Bech32, key.ToCip129Bech32());
            Assert.Equal(key, GovernanceCredentialId.FromCip129Bech32(vector.Cip129KeyHash.Bech32));
            Assert.Equal(key, GovernanceCredentialId.FromBech32(vector.Cip129KeyHash.Bech32));
            Assert.Equal(key, GovernanceCredentialId.FromLegacyBech32(vector.LegacyKeyHash.Bech32));
            Assert.Equal(key, GovernanceCredentialId.FromBech32(vector.LegacyKeyHash.Bech32));

            for (var i = 0; i < 2; i++)
            {
                var legacy = vector.LegacyScripts[i];
                var cip129 = vector.Cip129Scripts[i];
                var script = new GovernanceCredentialId(vector.Role, new Bytes(legacy.Hex.HexToByteArray()), isScript: true);
                Assert.Equal(cip129.Hex, script.ToCip129Hex());
                Assert.Equal(cip129.Bech32, script.ToCip129Bech32());
                Assert.Equal(script, GovernanceCredentialId.FromBech32(cip129.Bech32));
                Assert.Equal(script, GovernanceCredentialId.FromBech32(legacy.Bech32));
                Assert.NotEqual(key, script);
            }
        }
    }

    [Theory]
    [InlineData("cc_hot1qgqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqvcdjk7", GovernanceKeyRole.CommitteeHot, false, "02")]
    [InlineData("cc_hot1qvqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqv2arke", GovernanceKeyRole.CommitteeHot, true, "03")]
    [InlineData("cc_cold1zgqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq6yewvh", GovernanceKeyRole.CommitteeCold, false, "12")]
    [InlineData("cc_cold1zvqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq6kflvs", GovernanceKeyRole.CommitteeCold, true, "13")]
    [InlineData("drep1ygqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq7vlc9n", GovernanceKeyRole.DRep, false, "22")]
    [InlineData("drep1yvqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq770f95", GovernanceKeyRole.DRep, true, "23")]
    public void Cip129DecodesCardanoApiCredentialSamples(string bech32, GovernanceKeyRole role, bool isScript, string header)
    {
        var expected = new GovernanceCredentialId(role, new Bytes(new byte[28]), isScript);

        var decoded = GovernanceCredentialId.FromCip129Bech32(bech32);

        Assert.Equal(expected, decoded);
        Assert.Equal(header + new string('0', 56), decoded.ToCip129Hex());
        Assert.Equal(bech32, expected.ToCip129Bech32());
        Assert.Equal(expected, GovernanceCredentialId.FromCip129Hex(header + new string('0', 56)));
    }

    [Theory]
    [InlineData("gov_action1qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqpzklpgpf", 0x00, 17u, "0011")]
    [InlineData("gov_action1zyg3zyg3zyg3zyg3zyg3zyg3zyg3zyg3zyg3zyg3zyg3zyg3zygsq6dmejn", 0x11, 0u, "0000")]
    public void Cip129DecodesCardanoApiActionSamplesAndWritesTwoByteIndexes(string bech32, byte txFill, uint index, string indexHex)
    {
        var expected = new GovernanceActionId(TxId(txFill), index);

        var decoded = GovernanceActionId.FromCip129Bech32(bech32);

        Assert.Equal(expected, decoded);
        Assert.Equal(new string(txFill == 0 ? '0' : '1', 64) + indexHex, decoded.ToCip129Hex());
        Assert.NotEqual(bech32, decoded.ToCip129Bech32());
        Assert.Equal(expected, GovernanceActionId.FromCip129Bech32(decoded.ToCip129Bech32()));
    }

    [Theory]
    [InlineData(0u, "0000")]
    [InlineData(1u, "0001")]
    [InlineData(255u, "00ff")]
    [InlineData(256u, "0100")]
    [InlineData(65535u, "ffff")]
    public void Cip129ActionIndexBoundariesRoundTrip(uint index, string indexHex)
    {
        var id = new GovernanceActionId(TxId(0xab), index);

        Assert.Equal(string.Concat(Enumerable.Repeat("ab", 32)) + indexHex, id.ToCip129Hex());
        Assert.Equal(id, GovernanceActionId.FromCip129Bech32(id.ToCip129Bech32()));
        Assert.Equal(id, GovernanceActionId.FromCip129Hex(id.ToCip129Hex()));
        Assert.Equal(index, GovernanceActionId.FromCip129Bytes(id.ToCip129Bytes()).Index);
    }

    [Theory]
    [InlineData("11", 17u)]
    [InlineData("00", 0u)]
    [InlineData("ff", 255u)]
    [InlineData("0011", 17u)]
    [InlineData("0000", 0u)]
    [InlineData("00ff", 255u)]
    public void Cip129ActionIndexReadsOneAndTwoByteForms(string indexHex, uint index)
    {
        var decoded = GovernanceActionId.FromCip129Hex(string.Concat(Enumerable.Repeat("ab", 32)) + indexHex);

        Assert.Equal(new GovernanceActionId(TxId(0xab), index), decoded);
    }

    [Theory]
    [InlineData(65536u)]
    [InlineData(uint.MaxValue)]
    public void Cip129ActionIndexOverflowIsRejected(uint index)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GovernanceActionId(TxId(0), index));
    }

    [Theory]
    [InlineData("")]
    [InlineData("010000")]
    [InlineData("00010000")]
    public void Cip129ActionIndexOfWrongWidthIsRejected(string indexHex)
    {
        var hex = string.Concat(Enumerable.Repeat("ab", 32)) + indexHex;

        Assert.Throws<FormatException>(() => GovernanceActionId.FromCip129Hex(hex));
        Assert.Throws<FormatException>(() => GovernanceActionId.FromCip129Bech32(Wallet.Encoding.Bech32.Encode(hex.HexToByteArray(), "gov_action")));
    }

    [Fact]
    public void Cip129ActionIdRejectsOtherPrefixesAndTransactionIdLengths()
    {
        var bytes = new GovernanceActionId(TxId(1), 1).ToCip129Bytes();

        Assert.Throws<FormatException>(() => GovernanceActionId.FromCip129Bech32(Wallet.Encoding.Bech32.Encode(bytes, "drep")));
        Assert.Throws<ArgumentException>(() => new GovernanceActionId(new Bytes(new byte[31]), 0));
    }

    [Theory]
    [InlineData("00")]
    [InlineData("01")]
    [InlineData("04")]
    [InlineData("24")]
    [InlineData("32")]
    [InlineData("f2")]
    public void Cip129CredentialRejectsUnknownHeaders(string header)
    {
        var hex = header + new string('0', 56);

        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromCip129Hex(hex));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromBech32(Wallet.Encoding.Bech32.Encode(hex.HexToByteArray(), "drep")));
    }

    [Theory]
    [InlineData("22", "cc_hot")]
    [InlineData("02", "drep")]
    [InlineData("12", "cc_hot")]
    public void Cip129CredentialRejectsAHeaderUnderAnotherRolesPrefix(string header, string prefix)
    {
        var bech32 = Wallet.Encoding.Bech32.Encode((header + new string('0', 56)).HexToByteArray(), prefix);

        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromCip129Bech32(bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromBech32(bech32));
    }

    [Theory]
    [InlineData(27)]
    [InlineData(30)]
    public void GovernanceCredentialIdsOfOtherLengthsAreRejected(int length)
    {
        var bech32 = Wallet.Encoding.Bech32.Encode(Enumerable.Repeat((byte)0x22, length).ToArray(), "drep");

        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromBech32(bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromCip129Bech32(bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromLegacyBech32(bech32));
    }

    [Fact]
    public void LegacyAndCip129DispatchIsExplicit()
    {
        var (_, _, roles) = Cip105Vector(1);
        var drep = roles[0];

        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromCip129Bech32(drep.LegacyKeyHash.Bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromLegacyBech32(drep.Cip129KeyHash.Bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromLegacyBech32(drep.KeyHash.Bech32));
        Assert.Throws<FormatException>(() => GovernanceCredentialId.FromBech32(Wallet.Encoding.Bech32.Encode(drep.Cip129KeyHash.Hex.HexToByteArray(), "drep_script")));
    }

    [Theory]
    [InlineData("drep_vk1qqqq")]
    [InlineData("stake1uyevw2xnsc0pvn9t9r9c7qryfqfeerchgrlm3ea2nefr9hqxdekzz")]
    public void GovernanceKeyBech32RejectsOtherPrefixesAndBadStrings(string bech32)
    {
        Assert.Throws<FormatException>(() => GovernanceKeyBech32.Decode(bech32));
    }

    [Fact]
    public void GovernanceKeyBech32RejectsWrongLengthForPrefix()
    {
        var bech32 = Wallet.Encoding.Bech32.Encode(new byte[33], "drep_vk");

        Assert.Throws<FormatException>(() => GovernanceKeyBech32.Decode(bech32));
    }

    [Theory]
    [InlineData(63, 33)]
    [InlineData(65, 31)]
    [InlineData(96, 0)]
    [InlineData(32, 64)]
    public void ExtendedSigningKeyRejectsMisSplitKeyAndChainCode(int keyLength, int chaincodeLength)
    {
        var key = new PrivateKey(new byte[keyLength], new byte[chaincodeLength]);

        Assert.Throws<ArgumentException>(() => GovernanceKeyBech32.ExtendedSigningKey(key, GovernanceKeyRole.DRep));
    }

    [Theory]
    [InlineData(31, 33)]
    [InlineData(33, 31)]
    [InlineData(64, 0)]
    [InlineData(0, 64)]
    public void ExtendedVerificationKeyRejectsMisSplitKeyAndChainCode(int keyLength, int chaincodeLength)
    {
        var key = new PublicKey(new byte[keyLength], new byte[chaincodeLength]);

        Assert.Throws<ArgumentException>(() => GovernanceKeyBech32.ExtendedVerificationKey(key, GovernanceKeyRole.DRep));
    }

    [Fact]
    public void SigningKeyRejectsAKeyWithAChainCodeOfTheWrongLength()
    {
        Assert.Throws<ArgumentException>(() => GovernanceKeyBech32.SigningKey(new PrivateKey(new byte[64], new byte[31]), GovernanceKeyRole.DRep));
    }

    [Fact]
    public void GovernanceKeyHashUsesExactly32PublicKeyBytes()
    {
        var (mnemonic, account, roles) = Cip105Vector(1);
        var key = new MnemonicService().Restore(mnemonic).GetRootKey().Derive($"m/1852'/1815'/{account}'/3/0");

        var withZeroByte = key.GetPublicKey(withZeroByte: true);

        Assert.Throws<ArgumentException>(() => GovernanceKeyBech32.VerificationKeyHash(withZeroByte, GovernanceKeyRole.DRep));
        Assert.Throws<ArgumentException>(() => GovernanceKeyBech32.VerificationKey(withZeroByte, GovernanceKeyRole.DRep));
        Assert.Equal(roles[0].KeyHash.Bech32, GovernanceKeyBech32.VerificationKeyHash(key.GetPublicKey(false), GovernanceKeyRole.DRep));
    }
}
