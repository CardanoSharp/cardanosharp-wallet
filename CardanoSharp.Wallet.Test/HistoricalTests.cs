using System;
using System.Linq;
using CardanoSharp.Wallet.Extensions.Models;
using System.Security.Cryptography;
using System.Text.Json;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class HistoricalTests
{
    [Fact]
    public void HistoricalKey15ZeroSurvivesFeeEdit()
    {
        var bytes = Convert.FromHexString("a40080018002010682a1581c" + new string('0', 56) + "a10f0001");
        var body = TransactionBody.FromBytes(bytes, LedgerEra.Mary);
        var editor = body.Value.ToBuilder();
        editor.Fee = 2;
        var edited = TransactionBody.FromBytes(editor.Build().ToBytes(), LedgerEra.Mary);
        Assert.Equal(2UL, edited.Value.Fee);
        Assert.Equal(0UL, edited.Value.Update!.Value.Proposals.Single().Value.Value.MinUtxoValue);
    }

    [Theory]
    [InlineData(LedgerEra.Shelley, "a10f1879", true)]
    [InlineData(LedgerEra.Mary, "a11101", false)]
    [InlineData(LedgerEra.Alonzo, "a10f00", false)]
    [InlineData(LedgerEra.Alonzo, "a10d8100", true)]
    [InlineData(LedgerEra.Babbage, "a10d8100", false)]
    [InlineData(LedgerEra.Babbage, "a11101", true)]
    [InlineData(LedgerEra.Conway, "a0", false)]
    public void EraBoundaries(LedgerEra era, string hex, bool legal)
    {
        var bytes = Convert.FromHexString(hex);
        if (legal) Assert.Equal(bytes, HistoricalProtocolParameterUpdate.FromBytes(bytes, era).Value.ToBytes(era));
        else Assert.Throws<FormatException>(() => HistoricalProtocolParameterUpdate.FromBytes(bytes, era));
    }

    private static byte[] Fixture(string path) => System.IO.File.ReadAllBytes(System.IO.Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "Historical", path));

    private static JsonElement Cases(string name)
    {
        using var json = JsonDocument.Parse(Fixture("execution.json"));
        return json.RootElement.GetProperty(name).Clone();
    }

    [Fact]
    public void HistoricalSourcesMatchManifest()
    {
        foreach (var file in Cases("artifacts").EnumerateObject())
            Assert.Equal(file.Value.GetString(), new Bytes(SHA256.HashData(Fixture(file.Name))).ToString());
    }

    [Fact]
    public void CslPerEraSplitsSurviveParameterEdit()
    {
        foreach (var row in Cases("splits").EnumerateArray())
        {
            var era = Enum.Parse<LedgerEra>(row.GetProperty("era").GetString()!);
            var bytes = Convert.FromHexString(row.GetProperty("hex").GetString()!);
            var update = HistoricalProtocolParameterUpdate.FromBytes(bytes, era).Value;
            Assert.Equal(bytes, update.ToBytes(era));
            Assert.Equal(new ProtocolVersion(1, 2), update.ProtocolVersion);
            Assert.Equal(era != LedgerEra.Babbage, update.ExtraEntropy != null);
            Assert.Equal(era >= LedgerEra.Alonzo, update.UtxoCost.HasValue);
            var edited = update with { MinFeeA = 0 };
            Assert.Equal(row.GetProperty("edited").GetString(), new Bytes(edited.ToBytes(era)).ToString());
        }
    }

    [Fact]
    public void ShelleyGoldenSerializePParamsUpdateAll()
    {
        var expected = Convert.FromHexString("b100000101020203030404050506060707080809d81e8201060ad81e8201060bd81e8201070cd81e8201090d81000e8200010f1879101903db");
        var update = new HistoricalProtocolParameterUpdate
        {
            MinFeeA = 0, MinFeeB = 1, MaxBlockBodySize = 2, MaxTxSize = 3, MaxBlockHeaderSize = 4,
            KeyDeposit = 5, PoolDeposit = 6, MaxEpoch = 7, NOpt = 8, PoolPledgeInfluence = new(1, 6),
            ExpansionRate = new(1, 6), TreasuryGrowthRate = new(1, 7), Decentralization = new(1, 9),
            ExtraEntropy = new(), ProtocolVersion = new(0, 1), MinUtxoValue = 121, MinPoolCost = 987
        };
        Assert.Equal(expected, update.ToBytes(LedgerEra.Shelley));
        Assert.Equal(update, HistoricalProtocolParameterUpdate.FromBytes(expected, LedgerEra.Shelley).Value);
    }

    [Fact]
    public void MainnetUpdatesKeepBodyAndIdThroughSigning()
    {
        foreach (var row in Cases("chain").EnumerateArray())
        {
            var bytes = Fixture(row.GetProperty("file").GetString()!);
            var era = Enum.Parse<LedgerEra>(row.GetProperty("era").GetString()!);
            Assert.Equal(row.GetProperty("sha256").GetString(), new Bytes(SHA256.HashData(bytes)).ToString());
            var raw = Transaction.FromBytes(bytes, era);
            var tx = raw.Value;
            Assert.Equal(bytes, raw.ToBytes());
            Assert.Equal(row.GetProperty("id").GetString(), tx.Id.ToString());
            Assert.Equal(row.GetProperty("feeSize").GetInt32(), tx.FeeSize());
            var range = row.GetProperty("transactionBodyRange");
            Assert.Equal(bytes[range[0].GetInt32()..range[1].GetInt32()], tx.Body.ToBytes());
            var update = tx.Body.Value.Update!.Value;
            Assert.Equal(row.GetProperty("epoch").GetUInt32(), update.Epoch);
            Assert.Equal(7, update.Proposals.Count);
            foreach (var item in update.Proposals.Values)
            {
                if (era == LedgerEra.Allegra) Assert.Equal(new UnitInterval(7, 25), item.Value.Decentralization);
                if (era == LedgerEra.Mary) Assert.Equal("d982e06fd33e7440b43cefad529b7ecafbaa255e38178ad4189a37e4ce9bf1fa", item.Value.ExtraEntropy!.Hash.ToString());
                if (era == LedgerEra.Shelley) Assert.Equal(new ProtocolVersion(3, 0), item.Value.ProtocolVersion);
            }
            var fresh = new HistoricalUpdate(update.Proposals.ToDictionary(x => x.Key, x => x.Value.Value.ToRaw()), update.Epoch);
            Assert.Equal(row.GetProperty("update").GetString(), new Bytes(fresh.ToRaw().ToBytes()).ToString());
            var body = tx.Body.Value with { Fee = 42 };
            Assert.Equal(update, TransactionBody.FromBytes(body.ToBytes(era), era).Value.Update!.Value);
            var signed = Transaction.FromBytes(tx.Sign(PrivateKey.FromBytes(new byte[32])).ToBytes(), era).Value;
            Assert.Equal(tx.Body.ToBytes(), signed.Body.ToBytes());
            Assert.Equal(tx.Id, signed.Id);
            Assert.Equal(row.GetProperty("signedWitnessSha256").GetString(),
                new Bytes(SHA256.HashData(signed.WitnessSet.ToBytes())).ToString());
            Assert.Equal(tx.WitnessSet.Value.VKeyWitnesses!.Count + 1, signed.WitnessSet.Value.VKeyWitnesses!.Count);
            Assert.Throws<FormatException>(() => Transaction.FromBytes(bytes, LedgerEra.Conway));
        }
    }

    [Fact]
    public void CslHistoricalCertificates()
    {
        foreach (var row in Cases("certificates").EnumerateArray())
        {
            var bytes = Convert.FromHexString("a40080018002000481" + row.GetString());
            var body = TransactionBody.FromBytes(bytes, LedgerEra.Alonzo).Value;
            Assert.Equal(row.GetString(), new Bytes(body.Certificates!.Single().Value.ToKeepRaw().ToBytes()).ToString());
            Assert.Throws<FormatException>(() => TransactionBody.FromBytes(bytes, LedgerEra.Conway));
            Assert.Throws<FormatException>(() => body.ToBytes(LedgerEra.Conway));
        }
    }

    [Theory]
    [InlineData("a10f20")]
    [InlineData("a20f000f01")]
    [InlineData("a10e81820100")]
    [InlineData("a10e83010000")]
    [InlineData("a10d8101")]
    [InlineData("a10d82014100")]
    [InlineData("a10d8102")]
    [InlineData("a10cd81e820201")]
    [InlineData("a1181900")]
    [InlineData("a20f001100")]
    public void RejectsMalformedUpdates(string input) =>
        Assert.Throws<FormatException>(() => HistoricalProtocolParameterUpdate.FromBytes(Convert.FromHexString(input), LedgerEra.Mary));

    [Fact]
    public void IndefiniteKey15KeepsFullCoinRange()
    {
        var bytes = Convert.FromHexString("bf0f1bffffffffffffffffff");
        var update = HistoricalProtocolParameterUpdate.FromBytes(bytes, LedgerEra.Mary);
        Assert.Equal(bytes, update.ToBytes());
        Assert.Equal(ulong.MaxValue, update.Value.MinUtxoValue);
        Assert.Equal("a10f1bffffffffffffffff", new Bytes(update.Value.ToBytes(LedgerEra.Mary)).ToString());
        Assert.Throws<FormatException>(() => update.Value.ToBytes(LedgerEra.Alonzo));
    }

    [Fact]
    public void SignedRewardDeltasAndPotTransfers()
    {
        var key = "8201581c" + new string('a', 56);
        var prefix = "a40080018002000481820682";
        var delta = "01a1" + key + "3bffffffffffffffff";
        var body = TransactionBody.FromBytes(Convert.FromHexString(prefix + delta), LedgerEra.Babbage).Value;
        var mir = Assert.IsType<Certificate.MoveInstantaneousRewards>(body.Certificates!.Single().Value);
        Assert.Equal(RewardPot.Treasury, mir.Pot);
        Assert.Equal(-System.Numerics.BigInteger.One - ulong.MaxValue, mir.Rewards!.Single().Value);
        Assert.Equal("820682" + delta, new Bytes(mir.ToKeepRaw().ToBytes()).ToString());
        foreach (var bad in new[] { "0200", "0020", "00a2" + key + "01" + key + "02" })
            Assert.Throws<FormatException>(() => TransactionBody.FromBytes(Convert.FromHexString(prefix + bad)));
    }

    [Fact]
    public void UtxoCostKeepsItsNumberAndTakesItsUnitFromTheEra()
    {
        var bytes = Convert.FromHexString("a1111910d6");
        var update = HistoricalProtocolParameterUpdate.FromBytes(bytes, LedgerEra.Alonzo).Value;
        Assert.Equal((4310UL, UtxoCostUnit.Word), update.GetUtxoCost(LedgerEra.Alonzo)!.Value);
        Assert.Equal((4310UL, UtxoCostUnit.Byte), update.GetUtxoCost(LedgerEra.Babbage)!.Value);
        Assert.Equal(bytes, update.ToBytes(LedgerEra.Babbage));
        Assert.Throws<FormatException>(() => update.GetUtxoCost(LedgerEra.Mary));
    }

    [Fact]
    public void HistoricalCertificateConstructionMatchesCsl()
    {
        var vectors = Cases("certificates");
        Bytes Fake(string prefix, string tail = "") =>
            new(Convert.FromHexString(prefix + "efb5788e8713c844dfd32b2e91de1e309fefffd555f827cc9ee164" + tail));
        var key = new Credential.KeyHash(Fake("02"));
        var deltas = new System.Collections.Generic.Dictionary<Credential, System.Numerics.BigInteger> { [key] = 1200 };
        var certificates = new Certificate[]
        {
            new Certificate.GenesisKeyDelegation(Fake("01"), Fake("02"), Fake("03", "01020304")),
            new Certificate.MoveInstantaneousRewards(RewardPot.Reserves, 100),
            new Certificate.MoveInstantaneousRewards(RewardPot.Treasury, deltas)
        };
        deltas.Clear();
        for (var i = 0; i < certificates.Length; i++)
        {
            var raw = certificates[i].ToKeepRaw();
            Assert.Equal(vectors[i].GetString(), new Bytes(raw.ToBytes()).ToString());
            var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 2)
                { Certificates = new[] { raw } };
            var decoded = TransactionBody.FromBytes(body.ToBytes(LedgerEra.Alonzo), LedgerEra.Alonzo).Value;
            Assert.Equal(certificates[i], decoded.Certificates!.Single().Value);
        }
    }

    [Fact]
    public void VersionLimitsAndEnvelopeChecksAreEraSpecific()
    {
        var update = new HistoricalProtocolParameterUpdate(new ProtocolVersion(4, 0));
        Assert.Throws<FormatException>(() => update.ToBytes(LedgerEra.Shelley));
        Assert.Equal("a10e820400", new Bytes(update.ToBytes(LedgerEra.Allegra)).ToString());
        const string prefix = "a400800180020106";
        var key = "581c" + new string('0', 56);
        foreach (var payload in new[] { "82a14100a000", "82a2" + key + "a0" + key + "a000", "82a020", "83a00001" })
            Assert.Throws<FormatException>(() => TransactionBody.FromBytes(Convert.FromHexString(prefix + payload), LedgerEra.Shelley));
    }

    [Fact]
    public void BabbageFeeEditPreservesBothTransfersInBodyAndTransaction()
    {
        const string original = "a4008001800200048282068200018206820001";
        const string edited = "a400d901028001800201048282068200018206820001";
        var bytes = Convert.FromHexString(original);
        var body = TransactionBody.FromBytes(bytes, LedgerEra.Babbage);
        Assert.Equal(2, body.Value.Certificates!.Count);
        Assert.Equal(bytes, body.ToBytes());
        var builder = body.ToBuilder();
        builder.Fee = 1;
        Assert.Equal(Convert.FromHexString(edited), builder.Build().ToBytes());
        Assert.Equal(Convert.FromHexString(edited), (body.Value with { Fee = 1 }).ToBytes(LedgerEra.Babbage));
        var tx = Transaction.FromBytes(Convert.FromHexString("84" + original + "a0f5f6"), LedgerEra.Babbage).Value;
        Assert.Equal(2, tx.Body.Value.Certificates!.Count);
        var changed = tx with { Body = tx.Body.Replace(tx.Body.Value with { Fee = 1 }) };
        Assert.Equal(Convert.FromHexString("84" + edited + "a0f5f6"), changed.ToBytes(LedgerEra.Babbage));
        Assert.Equal(2, TransactionBody.FromBytes(bytes).ToBuilder().Build().Value.Certificates!.Count);
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(bytes, LedgerEra.Conway));
    }

    [Theory]
    [InlineData(LedgerEra.Shelley)]
    [InlineData(LedgerEra.Allegra)]
    [InlineData(LedgerEra.Mary)]
    [InlineData(LedgerEra.Alonzo)]
    [InlineData(LedgerEra.Babbage)]
    public void OnlyConwayTreatsSharedCertificateFormsAsASet(LedgerEra era)
    {
        var credential = "8200581c" + new string('0', 56);
        var register = "8200" + credential;
        var deregister = "8201" + credential;
        var list = "0483" + register + deregister + "9f00" + credential + "ff";
        var bytes = Convert.FromHexString("a4008001800200" + list);
        var historical = TransactionBody.FromBytes(bytes, era);
        var builder = historical.ToBuilder();
        builder.Fee = 1;
        Assert.Equal(3, builder.Certificates!.Count);
        Assert.Equal(Convert.FromHexString("a400d901028001800201" + list), builder.Build().ToBytes());
        var conway = TransactionBody.FromBytes(bytes, LedgerEra.Conway);
        Assert.Equal(2, conway.Value.Certificates!.Count);
        Assert.Equal(Convert.FromHexString("a400d90102800180020004d9010282" + register + deregister), conway.ToBuilder().Build().ToBytes());
    }

    [Fact]
    public void FreshHistoricalListsKeepSharedCertificatesAndEmptyLists()
    {
        var registration = new Certificate.StakeRegistration(new Credential.KeyHash(new Bytes(new byte[28]))).ToKeepRaw();
        var entries = new[] { registration, registration };
        var body = new TransactionBody(LedgerEra.Mary, Array.Empty<KeepRaw<TransactionInput>>(),
            Array.Empty<KeepRaw<TransactionOutput>>(), 0) { Certificates = entries };
        Assert.Equal(2, TransactionBody.FromBytes(body.ToBytes(), LedgerEra.Mary).Value.Certificates!.Count);
        Assert.Throws<FormatException>(() => body.ToBytes(LedgerEra.Conway));
        var empty = body with { Certificates = Array.Empty<KeepRaw<Certificate>>() };
        Assert.Empty(TransactionBody.FromBytes(empty.ToBuilder().Build().ToBytes(), LedgerEra.Mary).Value.Certificates!);
        var cleared = body with { Certificates = null };
        Assert.Null(cleared.Certificates);
    }

    [Theory]
    [InlineData(null, LedgerEra.Babbage)]
    [InlineData(null, LedgerEra.Conway)]
    [InlineData(LedgerEra.Babbage, LedgerEra.Babbage)]
    [InlineData(LedgerEra.Babbage, LedgerEra.Conway)]
    [InlineData(LedgerEra.Conway, LedgerEra.Babbage)]
    [InlineData(LedgerEra.Conway, LedgerEra.Conway)]
    public void SignedFeeEditKeepsBodyAcrossEraExports(LedgerEra? source, LedgerEra target)
    {
        var input = Convert.FromHexString("84a4008001800200048182008200581c" + new string('0', 56) + "a0f5f6");
        var raw = source.HasValue ? Transaction.FromBytes(input, source.Value) : Transaction.FromBytes(input);
        var tx = raw.Value;
        var edited = tx with { Body = tx.Body.Replace(tx.Body.Value with { Fee = 1 }) };
        var key = PrivateKey.FromBytes(new byte[32]);
        var signed = edited.Sign(key);
        var bytes = signed.ToBytes(target);
        var form = source == LedgerEra.Babbage ? "list" : "set";
        Assert.Equal(Cases("signedExports").GetProperty(form).GetString(), new Bytes(bytes).ToString());
        Assert.Equal(edited.ToBytes(), edited.ToBytes(target));
        Assert.Equal(bytes, Transaction.FromBytes(input, target).Replace(signed).ToBytes());
        var exported = Transaction.FromBytes(bytes, target).Value;
        var witness = Assert.Single(exported.WitnessSet.Value.VKeyWitnesses!);
        Assert.Equal(signed.Id, exported.Id);
        Assert.Equal(signed.Body.ToBytes(), exported.Body.ToBytes());
        Assert.Equal(signed.WitnessSet.ToBytes(), exported.WitnessSet.ToBytes());
        Assert.True(key.GetPublicKey(false).Verify(exported.Id.ToArray(), witness.Signature.ToArray()));
    }
}
