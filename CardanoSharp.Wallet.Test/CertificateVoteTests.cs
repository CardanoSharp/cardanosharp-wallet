using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;
using static CardanoSharp.Wallet.Test.GovernanceProposalTests;

namespace CardanoSharp.Wallet.Test;

public class CertificateVoteTests
{
    private static TransactionBody Empty => new(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 1);

    private static KeepRaw<TransactionBody> Body(params Certificate[] entries) =>
        (Empty with { Certificates = entries.Select(x => x.ToKeepRaw()).ToList() }).ToBuilder().Build();

    [Fact]
    public void ScriptCredentialRegistrationRetainsExplicitZeroCoin()
    {
        var script = new Credential.ScriptHash(Hash28(1));
        var body = Body(new Certificate.Registration(script, 0), new Certificate.StakeRegistration(script));
        Assert.EndsWith($"04d901028283078201581c{script.Hash}0082008201581c{script.Hash}", body.ToBytes().ToStringHex());
        var decoded = TransactionBody.FromBytes(body.ToBytes());
        Assert.Equal(body.Value, decoded.Value);
        Assert.Equal(0UL, Assert.IsType<Certificate.Registration>(decoded.Value.Certificates![0].Value).Deposit);
    }

    private static Credential Key(byte x) => new Credential.KeyHash(Hash28(x));

    [Fact]
    public void StakingDelegationsKeepAllTargetsAndFirstOccurrence()
    {
        var k = Key(1);
        var d = new DRep.KeyHash(Hash28(3));
        var certs = new Certificate[] {
            new Certificate.StakeRegistration(k), new Certificate.StakeDeregistration(k),
            new Certificate.StakeDelegation(k, Hash28(2)), new Certificate.Registration(k, 100),
            new Certificate.Deregistration(k, 100), new Certificate.VoteDelegation(k, d),
            new Certificate.StakeVoteDelegation(k, Hash28(2), d),
            new Certificate.StakeRegistrationDelegation(k, Hash28(2), 100),
            new Certificate.VoteRegistrationDelegation(k, d, 100),
            new Certificate.StakeVoteRegistrationDelegation(k, Hash28(2), d, 100),
            new Certificate.VoteDelegation(k, new DRep.ScriptHash(Hash28(3))),
            new Certificate.VoteDelegation(k, new DRep.AlwaysAbstain()),
            new Certificate.VoteDelegation(k, new DRep.AlwaysNoConfidence())
        };
        var body = Body(certs.Append(certs[0]).ToArray());
        Check("stake", body);
        Assert.Equal(certs, TransactionBody.FromBytes(body.ToBytes()).Value.Certificates!.Select(x => x.Value));
    }

    [Fact]
    public void DrepUpdateWithAnchorSurvivesBodyEdit()
    {
        var cert = new Certificate.DRepUpdate(Key(1), new Anchor("https://iohk.io", FakeBytes32(255)));
        var builder = TransactionBody.FromBytes(Body(cert).ToBytes()).ToBuilder();
        builder.Fee = 2;
        var edited = builder.Build();
        Assert.Equal(cert, Assert.Single(TransactionBody.FromBytes(edited.ToBytes()).Value.Certificates!).Value);
        Assert.Contains("04d90102818312", edited.ToBytes().ToStringHex());
    }

    private static Certificate Pool(params Relay[] relays) => new Certificate.PoolRegistration(
        new PoolParameters(Hash28(1), FakeBytes32(2), 100, 200, new UnitInterval(110, 220),
            Reward(0xe0, 1), new[] { Hash28(2), Hash28(3), Hash28(2) }, relays,
            new PoolMetadata("https://iohk.io", FakeBytes32(5))));

    [Fact]
    public void PoolIpv6WordsRemainLittleEndian()
    {
        var words = new uint[] { 0x20010db8, 0x11223344, 0x55667788, 1 };
        var bytes = new byte[16];
        for (int i = 0; i < 4; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        var pool = Pool(new Relay.SingleHostAddr(null, null, new Ipv6(new Bytes(bytes))));
        var body = Body(pool, pool);
        Assert.Contains("8400f6f650b80d0120443322118877665501000000", body.ToBytes().ToStringHex());
        Assert.Equal(pool, Assert.Single(TransactionBody.FromBytes(body.ToBytes()).Value.Certificates!).Value);
    }

    private static GovernanceActionId ActionId(byte x, uint index) => new(new Bytes(Enumerable.Repeat(x, 32).ToArray()), index);

    [Fact]
    public void RepeatedVoterActionReplacesVote()
    {
        var voter = new Voter.DRepKey(Hash28(1));
        var action = ActionId(1, 42);
        var first = new VotingProcedures(new VotingProcedure(voter, action, Vote.No, FakeAnchor()));
        var last = new VotingProcedure(voter, action, Vote.Yes);
        var votes = first.Insert(last);
        var body = (Empty with { VotingProcedures = votes }).ToBuilder().Build();
        Assert.Equal(last, Assert.Single(TransactionBody.FromBytes(body.ToBytes()).Value.VotingProcedures!.Entries));
        Assert.EndsWith("182a8201f6", body.ToBytes().ToStringHex());
        Assert.Equal(Vote.No, first.Entries[0].Vote);
    }

    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Certificates", file));
    private static JsonElement Data(string section)
    {
        using var manifest = JsonDocument.Parse(Read("execution.json"));
        return manifest.RootElement.GetProperty(section).Clone();
    }

    private static void Check(string name, KeepRaw<TransactionBody> fresh)
    {
        var control = Data("bodies").GetProperty(name);
        var bytes = control.GetProperty("body").GetString().HexToByteArray();
        Assert.Equal(bytes, fresh.ToBytes());
        var original = TransactionBody.FromBytes(bytes);
        Assert.Equal(fresh.Value, original.Value);
        Assert.Equal(bytes, original.ToBytes());
        Assert.Equal(control.GetProperty("hash").GetString(), original.GetHash().ToString());
        var builder = original.ToBuilder();
        builder.Fee = 2;
        var edited = builder.Build();
        Assert.Equal(control.GetProperty("edited").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(control.GetProperty("editedHash").GetString(), edited.GetHash().ToString());
    }

    [Fact]
    public void CertificateSetsAndGovernanceVariantsMatchCsl()
    {
        var k = Key(1);
        var anchor = new Anchor("https://iohk.io", FakeBytes32(255));
        Check("collection", Body(new Certificate.StakeRegistration(k), new Certificate.StakeDeregistration(Key(2)),
            new Certificate.StakeDelegation(Key(3), Hash28(4))));
        Check("duplicate", Body(new Certificate.StakeRegistration(k), new Certificate.StakeRegistration(Key(2)),
            new Certificate.StakeRegistration(Key(1))));
        Check("committee", Body(new Certificate.CommitteeColdResign(k),
            new Certificate.CommitteeColdResign(new Credential.ScriptHash(Hash28(1))),
            new Certificate.CommitteeColdResign(k, FakeAnchor()), new Certificate.CommitteeHotAuth(k, Key(2)),
            new Certificate.DRepRegistration(k, 100), new Certificate.DRepRegistration(k, 100, anchor),
            new Certificate.DRepDeregistration(k, 100), new Certificate.DRepUpdate(k), new Certificate.DRepUpdate(k, anchor)));
        Check("pool", Body(Pool(new Relay.SingleHostAddr(123, new Ipv4(HexBytes("7f000001")),
                new Ipv6(HexBytes("7f010101010101010101010101010101"))),
            new Relay.MultiHostName("hi there"), new Relay.SingleHostName(123, "hi there")),
            new Certificate.PoolRetirement(Hash28(1), 100)));
    }

    [Fact]
    public void VoterAndActionOrderingMatchesCsl()
    {
        KeepRaw<TransactionBody> With(VotingProcedures entries) => (Empty with { VotingProcedures = entries }).ToBuilder().Build();
        var hash = Hash28(1);
        var hot = new Voter.CommitteeHotKey(hash);
        var rep = new Voter.DRepKey(hash);
        var single = new VotingProcedures(new VotingProcedure(hot, ActionId(1, 42), Vote.Yes));
        Check("single", With(single));
        Check("multiple", With(single.Insert(new VotingProcedure(new Voter.CommitteeHotKey(Hash28(3)), ActionId(3, 44), Vote.Abstain))
            .Insert(new VotingProcedure(new Voter.CommitteeHotKey(Hash28(2)), ActionId(2, 43), Vote.No))));
        Voter[] voters = { new Voter.StakePool(hash), rep, new Voter.DRepScript(hash), hot, new Voter.CommitteeHotScript(hash) };
        var mixed = new VotingProcedures(voters.Select(v => new VotingProcedure(v, ActionId(1, 42), Vote.Yes)).ToArray());
        Check("mixed", With(mixed.Insert(new VotingProcedure(rep, ActionId(2, 0), Vote.Abstain))
            .Insert(new VotingProcedure(rep, ActionId(1, 1), Vote.No))
            .Insert(new VotingProcedure(rep, ActionId(1, 42), Vote.No, FakeAnchor()))));
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public void SourceFilesAndGeneratorMatchManifest()
    {
        using var manifest = JsonDocument.Parse(Read("execution.json"));
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), Digest(Read("regenerate.cjs")));
        foreach (var item in Data("artifacts").EnumerateObject())
            Assert.Equal(item.Value.GetString(), Digest(Read(item.Name)));
    }

    [Theory]
    [InlineData("mary2.tx")]
    [InlineData("vote.hex")]
    [InlineData("ReferenceSources/committee-vote.json")]
    [InlineData("ReferenceSources/drep-vote.json")]
    [InlineData("ReferenceSources/babbage-registration-delegation.json")]
    [InlineData("ReferenceSources/vote-delegation.json")]
    public void OriginalEnvelopeAndFeeEdit(string file)
    {
        var source = Read(file);
        var hex = System.Text.Encoding.ASCII.GetString(source).Trim();
        if (file.EndsWith(".json"))
        {
            using var json = JsonDocument.Parse(source);
            hex = json.RootElement.GetProperty("cbor").GetString();
        }
        var bytes = hex.HexToByteArray();
        var expected = Data("envelopes").GetProperty(file);
        Assert.Equal(expected.GetProperty("sha256").GetString(), Digest(bytes));
        var tx = Transaction.FromBytes(bytes);
        Assert.Equal(bytes, tx.ToBytes());
        var body = tx.Value.Body;
        Assert.Equal(bytes[expected.GetProperty("bodyStart").GetInt32()..expected.GetProperty("bodyEndExclusive").GetInt32()], body.ToBytes());
        Assert.Equal(expected.GetProperty("hash").GetString(), tx.Value.Id.ToString());
        var builder = body.ToBuilder();
        builder.Fee++;
        var edited = TransactionBody.FromBytes(builder.Build().ToBytes());
        Assert.Equal(builder.Fee, edited.Value.Fee);
        Assert.Equal(expected.GetProperty("edited").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedHash").GetString(), edited.GetHash().ToString());
        for (int i = 0; i < builder.Outputs.Count; i++)
            builder.Outputs[i] = builder.Outputs[i].Replace(builder.Outputs[i].Value);
        builder.Certificates = builder.Certificates?.Select(x => x.Value.ToKeepRaw()).ToList();
        Assert.Equal(expected.GetProperty("rebuilt").GetString(), builder.Build().ToBytes().ToStringHex());
        Assert.Equal(body.Value.VotingProcedures, edited.Value.VotingProcedures);
        Assert.Equal(body.Value.Certificates?.Select(x => x.Value), edited.Value.Certificates?.Select(x => x.Value));
        var stake = new Credential.KeyHash(HexBytes("c12c4696521903891c6e418c5610b4d6f34a4fee8fa8873bd52c3f60"));
        var rep = HexBytes("9cee97009c0b41084bd88ac7465bf4cff0b6263b92c469d36316a2cd");
        switch (file)
        {
            case "mary2.tx":
                var pool = Assert.IsType<Certificate.PoolRegistration>(edited.Value.Certificates![0].Value);
                var relay = Assert.IsType<Relay.SingleHostAddr>(Assert.Single(pool.Parameters.Relays));
                Assert.Equal((ushort)3001, relay.Port);
                Assert.Equal("c22614bb", relay.Ipv4!.Value.ToString());
                Assert.Null(relay.Ipv6);
                break;
            case "ReferenceSources/babbage-registration-delegation.json":
                Assert.Equal(new Certificate.StakeRegistration(stake), edited.Value.Certificates![0].Value);
                Assert.Equal(new Certificate.StakeDelegation(stake, HexBytes("3ed0c5c6d486e8c9c2ab073d502df1d2dcf22f233704a14b02f80658")), edited.Value.Certificates[1].Value);
                break;
            case "ReferenceSources/vote-delegation.json":
                Assert.Equal(new Certificate.VoteDelegation(stake, new DRep.KeyHash(rep)), Assert.Single(edited.Value.Certificates!).Value);
                break;
            default:
                var entry = Assert.Single(edited.Value.VotingProcedures!.Entries);
                var (voter, id, vote) = file switch
                {
                    "vote.hex" => ((Voter)new Voter.DRepKey(HexBytes("1033bbc7db733c057fed63fa085113dfb570566eb708d548d2f7cce8")),
                        "787142668a73c7c3ca6003571f429393f2d6dad8886bbcd0a9ba7aca07cc895e", Vote.Yes),
                    "ReferenceSources/committee-vote.json" => (new Voter.CommitteeHotKey(HexBytes("21f39fb376b5029105b805c3689c96e2e7230d3ee4d595410f813f4c")),
                        "6b40978780eb15f44786329b39c947f5ff37162464ec4947dcffb55d9139adc7", Vote.No),
                    _ => (new Voter.DRepKey(rep), "0d9a034453e6629bec902c7415452bdd65425d1fb33196dbda1d26b28bfa7955", Vote.Yes)
                };
                Assert.Equal(voter, entry.Voter);
                Assert.Equal(new GovernanceActionId(HexBytes(id), 0), entry.Action);
                Assert.Equal(vote, entry.Vote);
                Assert.Equal(file == "vote.hex", entry.Anchor == null);
                break;
        }
    }

    private static KeepRaw<TransactionBody> Parse(string fields) =>
        TransactionBody.FromBytes(("a4008001800201" + fields).HexToByteArray());

    [Fact]
    public void CertificateSetDecodingRetainsFirstRepresentation()
    {
        var cred = "8200581c" + Hash28(1);
        var original = "04829f00" + cred + "ff8200" + cred;
        var body = Parse(original);
        Assert.EndsWith(original, body.ToBytes().ToStringHex());
        Assert.Single(body.Value.Certificates!);
        Assert.EndsWith("04d90102819f00" + cred + "ff", body.ToBuilder().Build().ToBytes().ToStringHex());
        Assert.Empty(Parse("04d9010280").Value.Certificates!);
        Assert.Equal(Empty.ToBytes(), Parse("0480").ToBuilder().Build().ToBytes());
        Assert.Equal(Empty.ToBytes(), Body().ToBytes());
    }

    [Theory]
    [InlineData("04d9010380")]
    [InlineData("04818105")]
    [InlineData("04818106")]
    [InlineData("04818113")]
    [InlineData("04818200820240")]
    [InlineData("04818200820040")]
    [InlineData("13a0")]
    public void IllegalBodyFieldsFail(string field) => Assert.Throws<FormatException>(() => Parse(field));

    [Fact]
    public void MalformedCertificatePayloadsFail()
    {
        var cred = "8200581c" + Hash28(1);
        foreach (var certificate in new[] {
            "8207" + cred, "8300" + cred + "00", "8309" + cred + "8104", "8309" + cred + "8202f6",
            "8309" + cred + "8100", "830e" + cred + "f6", "8312" + cred + "80",
            "8312" + cred + "826040", "8312" + cred + "8261ff5820" + FakeBytes32(1),
            "830f" + cred + "827881" + new string('6', 258) + "5820" + FakeBytes32(1),
            "8410" + cred + "20f6", "8304581c" + Hash28(1) + "1b0000000100000000" })
            Assert.Throws<FormatException>(() => Parse("0481" + certificate));
        Assert.Throws<ArgumentException>(() => new Certificate.StakeDelegation(Key(1), default));
        Assert.Throws<ArgumentNullException>(() => new Certificate.VoteDelegation(Key(1), null!));
        Assert.Throws<ArgumentException>(() => new DRep.ScriptHash(default));
    }

    [Fact]
    public void ScriptGovernanceCertificatesKeepAnchorsAndExplicitCoin()
    {
        var script = new Credential.ScriptHash(Hash28(1));
        var body = Body(new Certificate.CommitteeHotAuth(script, script), new Certificate.CommitteeColdResign(script, FakeAnchor()),
            new Certificate.DRepRegistration(script, 0), new Certificate.DRepDeregistration(script, ulong.MaxValue),
            new Certificate.DRepUpdate(script, FakeAnchor()));
        Assert.Equal(body.Value, TransactionBody.FromBytes(body.ToBytes()).Value);
    }

    [Fact]
    public void WireMapsRejectDuplicateKeysAndInvalidValues()
    {
        var voter = "8202581c" + Hash28(1);
        var action = "825820" + FakeBytes32(1) + "00";
        var pair = action + "8201f6";
        var one = voter + "a1" + pair;
        foreach (var map in new[] { "a2" + one + one, "a1" + voter + "a2" + pair + pair,
            "a1" + voter + "a0", "a1" + one.Replace("8202581c", "8205581c"),
            "a1" + voter + "a1f68201f6", "a1" + voter + "a18240008201f6",
            "a1" + voter + "a1825820" + FakeBytes32(1) + "1a000100008201f6",
            "a1" + voter + "a1" + action + "8203f6", "a1" + voter + "a1" + action + "820080" })
            Assert.Throws<FormatException>(() => Parse("13" + map));
        Assert.Throws<ArgumentException>(() => new VotingProcedures());
        Assert.Throws<ArgumentException>(() => new Voter.StakePool(default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VotingProcedure(new Voter.StakePool(Hash28(1)), ActionId(1, 1), (Vote)3));
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(128)]
    [InlineData(129)]
    public void PoolTextLimitsCountUtf8Bytes(int length)
    {
        var text = new string('a', length - 2) + "\u00e9";
        if (length > 128)
        {
            Assert.Throws<ArgumentException>(() => new Relay.SingleHostName(null, text));
            Assert.Throws<ArgumentException>(() => new Relay.MultiHostName(text));
            Assert.Throws<ArgumentException>(() => new PoolMetadata(text, FakeBytes32(1)));
            return;
        }
        var p = new PoolParameters(Hash28(1), FakeBytes32(2), 0, 0, new UnitInterval(1, 1), Reward(0xf1, 1),
            Array.Empty<Bytes>(), new Relay[] { new Relay.SingleHostName(null, text), new Relay.MultiHostName(text),
                new Relay.SingleHostAddr(ushort.MaxValue, null, null) }, new PoolMetadata(text, FakeBytes32(1)));
        var body = Body(new Certificate.PoolRegistration(p));
        Assert.Equal(body.Value, TransactionBody.FromBytes(body.ToBytes()).Value);
    }

    [Fact]
    public void HistoricalPaddingBelongsOnlyToOriginalCertificate()
    {
        var ipv4 = "c22614bb";
        var ipv6 = "b80d0120000000000000000001000000";
        var pool = new PoolParameters(Hash28(1), FakeBytes32(1), 0, 0, new UnitInterval(0, 1), Reward(0xe1, 1),
            Array.Empty<Bytes>(), new[] { new Relay.SingleHostAddr(0, new Ipv4(HexBytes(ipv4)), new Ipv6(HexBytes(ipv6))) });
        var fresh = Body(new Certificate.PoolRegistration(pool)).ToBytes().ToStringHex();
        var padded = fresh.Replace("44" + ipv4 + "50" + ipv6, "45" + ipv4 + "ff51" + ipv6 + "ff");
        Assert.NotEqual(fresh, padded);
        var builder = TransactionBody.FromBytes(padded.HexToByteArray()).ToBuilder();
        builder.Fee = 2;
        Assert.Contains("45" + ipv4 + "ff51" + ipv6 + "ff", builder.Build().ToBytes().ToStringHex());
        var decoded = Assert.Single(builder.Certificates!).Value;
        Assert.Equal(fresh, Body(decoded).ToBytes().ToStringHex());
        Assert.Throws<ArgumentException>(() => new Ipv4(HexBytes(ipv4 + "ff")));
        Assert.Throws<ArgumentException>(() => new Ipv6(HexBytes(ipv6 + "ff")));
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(fresh.Replace("44" + ipv4, "43000000").HexToByteArray()));
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(fresh.Replace("84000044", "84001a0001000044").HexToByteArray()));
    }
}
