using CIP8Models = CardanoSharp.Wallet.CIPs.CIP8.Models;
using PeterO.Cbor2;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.CIPs.CIP8;
using CardanoSharp.Wallet.CIPs.CIP30.Extensions.Models;
using CardanoSharp.Wallet.CIPs.CIP30.Models;
using CardanoSharp.Wallet.Models.Addresses;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class SigningTests
{
    private sealed class CustomSigner : ICoseSigner
    {
        public byte[] Received { get; private set; }

        public CIP8Models.CoseSign1 BuildCoseSign1(byte[] payload, PrivateKey signingKey,
            byte[] externalAad = null, byte[] address = null, bool hashed = false)
        {
            Received = payload;
            return new EdDsaCoseSigner().BuildCoseSign1(payload, signingKey, externalAad, address, hashed);
        }

        public bool VerifyCoseSign1(CIP8Models.CoseSign1 message, PublicKey key,
            byte[] externalAad = null, byte[] address = null) =>
            new EdDsaCoseSigner().VerifyCoseSign1(message, key, externalAad, address);
    }

    [Fact]
    public void UtilitySuppliesPreparedDigestToCustomSigner()
    {
        var signer = new CustomSigner();
        var key = PrivateKey.FromBytes(new byte[32]);
        var pub = key.GetPublicKey(false);
        var data = SignDataUtility.SignData(signer, "Hello Cardano!", pub, key, hash: true);
        var digest = Convert.FromHexString("842b2efe1443bf2e703f9492f758e217f12da1a26f7028c5094fd3e8");
        Assert.Equal(digest, signer.Received);
        Assert.Equal(digest, data.GetCoseSign1().Payload);
        Assert.True(data.Verify(AddressUtility.GetBaseAddress(pub, pub, NetworkType.Mainnet),
            System.Text.Encoding.UTF8.GetBytes("Hello Cardano!"), hashed: true));
    }

    [Fact]
    public void DirectSignerLeavesPreparedDigestIntact()
    {
        var digest = Convert.FromHexString("842b2efe1443bf2e703f9492f758e217f12da1a26f7028c5094fd3e8");
        var key = PrivateKey.FromBytes(new byte[32]);
        var signer = new EdDsaCoseSigner();
        var message = signer.BuildCoseSign1(digest.ToArray(), key, hashed: true);
        Assert.Equal(digest, message.Payload);
        Assert.True(signer.VerifyCoseSign1(message, key.GetPublicKey(false)));
    }

    [Fact]
    public void ByronComparerFindsSameAndEquivalentAddress()
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var row = vectors["byron"][0];
        var address = Address.FromBase58((string)row["base58"]);
        var other = Address.FromBytes(Convert.FromHexString((string)row["bytes"]));
        var set = new HashSet<Address>(address) { address };
        address.GetBytes()[1] ^= 1;
        Assert.True(set.TryGetValue(address, out var same));
        Assert.True(set.TryGetValue(other, out var equivalent));
        Assert.Same(address, same);
        Assert.Same(address, equivalent);
        Assert.False(set.Add(other));
        Assert.False(new HashSet<Address> { address }.Add(other));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void InsertBeforeExistingWitnessFieldsMatchesCsl(int index)
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var row = vectors["insertions"][index];
        var tx = Transaction.FromBytes(Convert.FromHexString((string)row["input"])).Value;
        var signed = tx.Sign(PrivateKey.FromBytes(new byte[32]));
        if (index == 1)
            signed = signed.SignBootstrap(PrivateKey.FromHex((string)vectors["keys"][0]),
                Address.FromBase58((string)vectors["byron"][0]["base58"]));
        Assert.Equal(Convert.FromHexString((string)row["witnesses"]), signed.WitnessSet.ToBytes());
        Assert.Equal(tx.Id, signed.Id);
    }

    [Fact]
    public void SigningRetainsNonminimalNativeScriptKeyAndValue()
    {
        var tx = Transaction.FromBytes(Convert.FromHexString("84a3008001800201a118018182041800f5f6")).Value;
        var signed = tx.Sign(PrivateKey.FromBytes(new byte[32]));
        Assert.Contains("18018182041800", Convert.ToHexString(signed.WitnessSet.ToBytes()));
        Assert.Equal(tx.Id, signed.Id);
    }

    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Foundation", name + ".tx.cbor"));

    [Fact]
    public void SignImportedNonstandardBodyKeepsId()
    {
        var bytes = Fixture("round_trip_nonstandart_body");
        var tx = Transaction.FromBytes(bytes).Value;
        var key = PrivateKey.FromBytes(new byte[32]);
        var signed = Transaction.FromBytes(tx.Sign(key).ToBytes()).Value;
        Assert.Equal(tx.Id, signed.Id);
        Assert.Equal(tx.Body.ToBytes(), signed.Body.ToBytes());
        Assert.Equal(tx.AuxiliaryData?.ToBytes(), signed.AuxiliaryData?.ToBytes());
        Assert.NotEqual(SHA256.HashData(bytes), SHA256.HashData(signed.ToBytes()));
        Assert.True(key.GetPublicKey(false).Verify(tx.Id.ToArray(), signed.WitnessSet.Value.VKeyWitnesses.Last().Signature.ToArray()));
    }

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Signing");

    [Fact]
    public void SigningArtifactsMatchExecution()
    {
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "execution.json")));
        foreach (var item in ((JObject)manifest["hashes"]).Properties())
            Assert.Equal((string)item.Value, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Folder, item.Name)))).ToLowerInvariant());
    }

    [Theory]
    [InlineData("fixed_tx_add_signature")]
    [InlineData("fixed_tx_add_daedalus_boostrap_signature")]
    [InlineData("fixed_tx_add_icarus_boostrap_signature")]
    [InlineData("fixed_transaction_with_plutus_witnesses")]
    [InlineData("add_witnesses_to_tagged_tx")]
    [InlineData("add_witnesses_to_untagged_tx")]
    public void FixedTransactionMatchesCsl(string name)
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var row = vectors["cases"].Single(x => (string)x["name"] == name);
        var tx = Transaction.FromBytes(Convert.FromHexString((string)row["input"])).Value;
        var signed = tx;
        foreach (var k in vectors["keys"].Take((int)row["count"]))
        {
            var key = PrivateKey.FromHex((string)k);
            if (row["base58"] == null || name.StartsWith("add_witnesses")) signed = signed.Sign(key);
            if (row["base58"] != null)
            {
                var address = Address.FromBase58((string)row["base58"]);
                Assert.Equal((string)row["byron"], address.ToStringHex());
                signed = signed.SignBootstrap(key, address);
            }
        }
        var decoded = Transaction.FromBytes(signed.ToBytes()).Value;
        Assert.Equal((string)row["id"], decoded.Id.ToString());
        Assert.Equal(tx.Body.ToBytes(), decoded.Body.ToBytes());
        Assert.Equal(tx.AuxiliaryData?.ToBytes(), decoded.AuxiliaryData?.ToBytes());
        Assert.Equal(tx.IsValid, decoded.IsValid);
        Assert.Equal((int)row["vkeys"], decoded.WitnessSet.Value.VKeyWitnesses?.Count ?? 0);
        Assert.Equal((int)row["bootstraps"], decoded.WitnessSet.Value.BootstrapWitnesses?.Count ?? 0);
        Assert.Equal(Convert.FromHexString((string)row["witnesses"]), decoded.WitnessSet.ToBytes());
    }

    private const string LucidKey = "a4010103272006215820fc4f2524d3787e252ae4b602a09a1aef6a49f95fc16974a1096cb22cefb6dfc4";
    private const string LucidSign1 = "845846a20127676164647265737358390183b612d7014a6fa718c252b578709adc8f78fb0c7c24d1bd1fa811ac5a30b33efe0365979f90ba3300b233ca81324c103904ea905546a9a7a166686173686564f4582430323730386462342d666364342d343864352d623232382d353264643637613064666438584043688accfc0488f661164b2124f5d061920a9e4aff84c8b25cce796bf15d6a6039035425ce296b00830c9c71e3cdc44e925db1304de46953424c5cf97b37820a";

    [Fact]
    public void CoseRejectsAlteredSignedBytes()
    {
        var data = new DataSignature { Key = LucidKey, Signature = LucidSign1 };
        var address = Address.FromBytes(Convert.FromHexString(LucidSign1).Skip(16).Take(57).ToArray());
        var payload = System.Text.Encoding.UTF8.GetBytes("02708db4-fcd4-48d5-b228-52dd67a0dfd8");
        Assert.True(data.Verify(address, payload));
        foreach (var index in new[] { 85, 18, 125 })
        {
            var bytes = Convert.FromHexString(LucidSign1);
            bytes[index] ^= 1;
            data.Signature = Convert.ToHexString(bytes);
            Assert.False(data.Verify(address, payload));
            Assert.False(data.Verify());
        }
    }

    [Fact]
    public void ShelleySigningKeepsBodyAndExistingWitness()
    {
        var bytes = Fixture("chain-h14");
        var tx = Transaction.FromBytes(bytes).Value;
        var key = PrivateKey.FromBytes(new byte[32]);
        var signed = tx.Sign(key).Sign(key);
        var decoded = Transaction.FromBytes(signed.ToBytes()).Value;
        Assert.Equal("1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8", decoded.Id.ToString());
        Assert.Equal(tx.Body.ToBytes(), decoded.Body.ToBytes());
        Assert.Equal(tx.WitnessSet.Value.VKeyWitnesses.Count + 1, decoded.WitnessSet.Value.VKeyWitnesses.Count);
        Assert.Equal(tx.WitnessSet.Value.VKeyWitnesses.First(), decoded.WitnessSet.Value.VKeyWitnesses.First());
        Assert.Equal(0x84, signed.ToBytes()[0]);
    }

    [Fact]
    public void Cip8HashFlagUsesBlake2b224()
    {
        var key = PrivateKey.FromBytes(new byte[32]);
        var address = AddressUtility.GetStakeAddress(key.GetPublicKey(false), NetworkType.Mainnet);
        var payload = System.Text.Encoding.UTF8.GetBytes("Hello Cardano!");
        var signed = SignDataUtility.SignCip8(address, payload, key, hashed: true);
        Assert.True(signed.GetCoseSign1().Hashed);
        Assert.Equal(Convert.FromHexString("842b2efe1443bf2e703f9492f758e217f12da1a26f7028c5094fd3e8"), signed.GetCoseSign1().Payload);
        Assert.True(signed.Verify(address, payload, hashed: true));
        Assert.False(signed.Verify(address, payload));
        Assert.False(signed.Verify(address, new byte[2], hashed: true));
    }

    [Theory]
    [InlineData("00ff0100")]
    [InlineData("")]
    public void SignDataBindsRewardCredentialAndOriginalPayload(string hex)
    {
        var key = PrivateKey.FromBytes(new byte[32]);
        var pub = key.GetPublicKey(false);
        var address = AddressUtility.GetStakeAddress(pub, NetworkType.Mainnet);
        var payload = Convert.FromHexString(hex);
        var signed = SignDataUtility.SignData(address, payload, key);
        Assert.False(signed.GetCoseSign1().Hashed);
        Assert.Equal(payload, signed.GetCoseSign1().Payload);
        Assert.True(signed.Verify(address, payload));
        Assert.False(signed.Verify(AddressUtility.GetStakeAddress(pub, NetworkType.Testnet), payload));
        Assert.False(signed.Verify(Address.FromBytes(new byte[57]), payload));
        var script = address.GetBytes().ToArray();
        script[0] = 0xf1;
        Assert.Throws<ArgumentException>(() => SignDataUtility.SignData(Address.FromBytes(script), payload, key));
        var signer = new EdDsaCoseSigner();
        var forgedClaim = signer.BuildCoseSign1(payload, key, address: script);
        Assert.False(signer.VerifyCoseSign1(forgedClaim, pub, address: script));
        var wrongKey = signer.BuildCoseSign1(payload, key, address: new byte[57]);
        Assert.False(signer.VerifyCoseSign1(wrongKey, pub, address: new byte[57]));
    }

    [Fact]
    public void Ed25519KeyHeadersAndLucidPayloadMatch()
    {
        var zero = new CIP8Models.CoseKey(CIP8Models.KeyType.Okp, CIP8Models.AlgorithmId.EdDsa,
            CIP8Models.CurveType.Ed25519, verificationKey: new byte[32]);
        Assert.Equal(Convert.FromHexString("a4010103272006215820" + new string('0', 64)), zero.GetCbor().EncodeToBytes());
        var data = new DataSignature { Key = LucidKey, Signature = LucidSign1 };
        var msg = data.GetCoseSign1();
        var headers = CBORObject.DecodeFromBytes(msg.Headers);
        Assert.Equal(-8, headers[1].AsInt32());
        Assert.False(msg.Hashed);
        var address = Address.FromBytes(headers["address"].GetByteString());
        var pub = new PublicKey(data.GetCoseKey().Key, null);
        Assert.Equal(HashUtility.Blake2b224(pub.Key), address.GetBytes().Skip(1).Take(28));
        Assert.Equal("02708db4-fcd4-48d5-b228-52dd67a0dfd8", System.Text.Encoding.UTF8.GetString(msg.Payload));
        Assert.True(pub.Verify(Convert.FromHexString("846a5369676e6174757265315846")
            .Concat(msg.Headers).Concat(new byte[] { 0x40, 0x58, 0x24 }).Concat(msg.Payload).ToArray(), msg.Signature));
        var other = address.GetBytes().ToArray();
        other[1] ^= 1;
        Assert.False(data.Verify(Address.FromBytes(other), msg.Payload));
        other[1] ^= 1;
        other[^1] ^= 1;
        Assert.False(data.Verify(Address.FromBytes(other), msg.Payload));
    }

    [Fact]
    public void SignatureCoversOriginalHeaderEncoding()
    {
        var key = PrivateKey.FromBytes(new byte[32]);
        var address = AddressUtility.GetStakeAddress(key.GetPublicKey(false), NetworkType.Mainnet);
        var data = SignDataUtility.SignData(address, new byte[] { 7 }, key);
        var msg = data.GetCoseSign1();
        var original = new byte[] { 0xbf }.Concat(msg.Headers.Skip(1)).Append((byte)0xff).ToArray();
        var signature = key.Sign(Convert.FromHexString("846a5369676e617475726531582b")
            .Concat(original).Concat(new byte[] { 0x40, 0x41, 7 }).ToArray());
        var wire = CBORObject.DecodeFromBytes(Convert.FromHexString(data.Signature));
        wire[0] = CBORObject.FromObject(original);
        wire[3] = CBORObject.FromObject(signature);
        data.Signature = Convert.ToHexString(wire.EncodeToBytes());
        Assert.True(data.Verify(address, msg.Payload));
        wire[0] = CBORObject.FromObject(msg.Headers);
        data.Signature = Convert.ToHexString(wire.EncodeToBytes());
        Assert.False(data.Verify(address, msg.Payload));
    }

    [Theory]
    [InlineData("a4010103272006217820")]
    [InlineData("a4010103272007215820")]
    [InlineData("a4010103262006215820")]
    [InlineData("a4010203272006215820")]
    [InlineData("zz")]
    public void MalformedCoseKeysFailVerification(string prefix)
    {
        var data = new DataSignature { Key = prefix + LucidKey.Substring(20), Signature = LucidSign1 };
        Assert.False(data.Verify());
    }

    [Fact]
    public void FreshRequiredSignerMatchesCsl()
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var fresh = vectors["fresh"];
        var key = PrivateKey.FromHex((string)vectors["keys"][0]);
        var owner = new Bytes(HashUtility.Blake2b224(key.GetPublicKey(false).Key));
        Assert.Equal((string)fresh["owner"], owner.ToString());
        var input = new TransactionInput(new Bytes(new byte[32]), 0);
        var output = new TransactionOutput(new Bytes(Convert.FromHexString((string)fresh["address"])), 2000000);
        var body = new TransactionBody(new[] { input.ToRaw() }, new[] { output.ToRaw() }, 200000)
        {
            RequiredSigners = new[] { owner }
        };
        var tx = new Transaction(body.ToRaw(), new TransactionWitnessSet().ToRaw());
        Assert.Equal(Convert.FromHexString((string)fresh["signed"]), tx.Sign(key).ToBytes());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void ByronBootstrapCopiesPathOrProtocolMagic(int index, int network)
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var key = PrivateKey.FromHex((string)vectors["keys"][0]);
        var row = vectors["byron"][index];
        var address = Address.FromBytes(Convert.FromHexString((string)row["bytes"]));
        Assert.Equal(network, address.NetworkId);
        Assert.Equal((string)row["base58"], address.ToString());
        Assert.Equal(address, Address.FromBase58(address.ToString()));
        var tx = Transaction.FromBytes(Fixture("chain-h14")).Value;
        var signed = tx.SignBootstrap(key, address).SignBootstrap(key, address);
        var witness = Assert.Single(signed.WitnessSet.Value.BootstrapWitnesses);
        Assert.Equal((string)row["attributes"], witness.Attributes.ToString());
        Assert.True(key.GetPublicKey(false).Verify(tx.Id.ToArray(), witness.Signature.ToArray()));
    }

    [Fact]
    public void SigningPreservesIndefiniteWitnessChildrenAndAuxiliaryData()
    {
        const string raw = "019f9f041800ffff039f5f4101ffff049f1801ff059fff069f4102ff079f4103ff";
        var bytes = Convert.FromHexString("84a3008001800201a6" + raw + "f4bf011801ff");
        var tx = Transaction.FromBytes(bytes).Value;
        var first = tx.Sign(PrivateKey.FromBytes(new byte[32]));
        var second = first.Sign(PrivateKey.FromBytes(Enumerable.Repeat((byte)1, 32).ToArray()));
        var witnesses = Convert.ToHexString(second.WitnessSet.ToBytes()).ToLowerInvariant();
        Assert.StartsWith("a70082", witnesses);
        Assert.EndsWith("019f9f041800ffff039f5f4101ffff069f4102ff079f4103ff049f1801ff059fff", witnesses);
        Assert.EndsWith("F4BF011801FF", Convert.ToHexString(second.ToBytes()));
        Assert.Equal(tx.Id, second.Id);
    }

    [Fact]
    public void Key11SurvivesBodyRebuild()
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var row = vectors["cases"].Single(x => (string)x["name"] == "fixed_transaction_with_plutus_witnesses");
        var body = Transaction.FromBytes(Convert.FromHexString((string)row["input"])).Value.Body;
        Assert.Equal(32, body.Value.ScriptDataHash.Value.Length);
        var rebuilt = TransactionBody.FromBytes(body.ToBuilder().Build().ToBytes());
        Assert.Equal(body.Value.ScriptDataHash, rebuilt.Value.ScriptDataHash);
        Assert.Throws<ArgumentException>(() => body.Value with { ScriptDataHash = new Bytes(new byte[31]) });
    }

    [Fact]
    public void CoseKeyRequiresByteStringAndBooleanHashFlag()
    {
        var data = new DataSignature { Key = "a4010103272006217840"
            + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(LucidKey.Substring(20))), Signature = LucidSign1 };
        Assert.False(data.Verify());
        data.Key = LucidKey;
        data.Signature = LucidSign1.Replace("686173686564f4", "68617368656400");
        Assert.False(data.Verify());
    }

    [Fact]
    public void AddingSignaturesKeepsExistingNonstandardKeyAndBootstrapBytes()
    {
        var vectors = JObject.Parse(File.ReadAllText(Path.Combine(Folder, "vectors.json")));
        var keys = vectors["keys"].Select(x => PrivateKey.FromHex((string)x)).ToArray();
        var address = Address.FromBase58((string)vectors["byron"][0]["base58"]);
        var first = Transaction.FromBytes(Fixture("chain-h14")).Value.SignBootstrap(keys[0], address);
        var raw = Convert.ToHexString(first.WitnessSet.ToBytes()).Replace("0281845820", "029F9F5820") + "FFFF";
        var tx = first with { WitnessSet = TransactionWitnessSet.FromBytes(Convert.FromHexString(raw)) };
        var signed = tx.Sign(keys[1]).SignBootstrap(keys[1], address);
        Assert.Contains(raw[raw.LastIndexOf("029F9F5820", StringComparison.Ordinal)..^2],
            Convert.ToHexString(signed.WitnessSet.ToBytes()));
        Assert.Equal(2, signed.WitnessSet.Value.BootstrapWitnesses.Count);
        Assert.Equal(tx.Id, signed.Id);
    }
}
