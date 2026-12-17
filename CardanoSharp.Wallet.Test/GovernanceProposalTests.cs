using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class GovernanceProposalTests
{
    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Governance", name));
    internal static JsonElement Manifest(string section)
    {
        using var document = JsonDocument.Parse(Fixture("execution.json"));
        return document.RootElement.GetProperty(section).Clone();
    }
    internal static Bytes HexBytes(string hex) => new(hex.HexToByteArray());
    internal static Bytes FakeBytes32(byte x) => new(new byte[] { x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4 });
    internal static Bytes Hash28(byte x) => new(FakeBytes32(x).ToArray().Take(28).ToArray());
    internal static Bytes Reward(byte header, byte x) => new(new[] { header }.Concat(Hash28(x).ToArray()).ToArray());
    internal static Anchor FakeAnchor() => new("https://iohk.io", FakeBytes32(1));

    [Fact]
    public void TreasuryProposalRebuildRetainsRewardAccount()
    {
        var expected = Manifest("bodies").GetProperty("treasuryProposal");
        var body = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray());
        AssertProposals(expected.GetProperty("proposals"), body.Value);

        var builder = body.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        var edited = builder.Build();

        AssertProposals(expected.GetProperty("proposals"), edited.Value);
        Assert.Equal(expected.GetProperty("editedBody").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());

        var action = new TreasuryWithdrawalsAction(new Dictionary<Bytes, ulong>
        {
            [Reward(0xe1, 1)] = 4294967301,
            [Reward(0xf0, 2)] = 2
        }, Hash28(3));
        var fresh = new ProposalProcedure(100000000000, HexBytes("e0ca914b18ad2d555f71014e8ad447165b8f48cfcdd87dccb040783afe"), action, FakeAnchor());
        Assert.Equal(expected.GetProperty("proposals")[0].GetProperty("hex").GetString(), fresh.ToBytes().ToStringHex());
        Assert.Equal(fresh, body.Value.ProposalProcedures![0].Value);
    }

    [Fact]
    public void GovernanceArtifactsAndGeneratorMatchManifestDigests()
    {
        using var manifest = JsonDocument.Parse(Fixture("execution.json"));
        using var sha = System.Security.Cryptography.SHA256.Create();
        var artifacts = manifest.RootElement.GetProperty("artifacts").EnumerateObject().ToList();
        Assert.Equal(14, artifacts.Count);
        foreach (var artifact in artifacts)
            Assert.Equal(artifact.Value.GetString(), sha.ComputeHash(Fixture(artifact.Name)).ToStringHex());
        Assert.Equal(manifest.RootElement.GetProperty("generatorSha256").GetString(), sha.ComputeHash(Fixture("regenerate.cjs")).ToStringHex());
    }

    internal static GovernanceActionId ActionId(byte tx, uint index) => new(new Bytes(Enumerable.Repeat(tx, 32).ToArray()), index);
    internal static Credential Key(byte x) => new Credential.KeyHash(Hash28(x));
    internal static Credential Script(byte x) => new Credential.ScriptHash(Hash28(x));
    internal static Constitution SourceConstitution(Bytes? hash = null) => new(FakeAnchor(), hash);
    internal static UpdateCommitteeAction Committee(GovernanceActionId? id, Credential[] remove, (Credential, ulong)[] members, UnitInterval quorum) =>
        new(remove, members.Select(x => new KeyValuePair<Credential, ulong>(x.Item1, x.Item2)), quorum, id);
    internal static Dictionary<Bytes, ulong> Treasury(params (Bytes, ulong)[] entries) => entries.ToDictionary(x => x.Item1, x => x.Item2);
    internal static Bytes FakeRewardAddress(int index) => HexBytes(Manifest("fakeRewardAddresses").GetProperty(index.ToString()).GetString());

    internal static readonly long[] FakeCostModelV1 =
    {
        197209, 0, 1, 1, 396231, 621, 0, 1, 150000, 1000, 0, 1, 150000, 32, 2477736, 29175, 4,
        29773, 100, 29773, 100, 29773, 100, 29773, 100, 29773, 100, 29773, 100, 100, 100,
        29773, 100, 150000, 32, 150000, 32, 150000, 32, 150000, 1000, 0, 1, 150000, 32, 150000,
        1000, 0, 8, 148000, 425507, 118, 0, 1, 1, 150000, 1000, 0, 8, 150000, 112536, 247, 1,
        150000, 10000, 1, 136542, 1326, 1, 1000, 150000, 1000, 1, 150000, 32, 150000, 32,
        150000, 32, 1, 1, 150000, 1, 150000, 4, 103599, 248, 1, 103599, 248, 1, 145276, 1366,
        1, 179690, 497, 1, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000,
        32, 148000, 425507, 118, 0, 1, 1, 61516, 11218, 0, 1, 150000, 32, 148000, 425507, 118,
        0, 1, 1, 148000, 425507, 118, 0, 1, 1, 2477736, 29175, 4, 0, 82363, 4, 150000, 5000, 0,
        1, 150000, 32, 197209, 0, 1, 1, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000,
        32, 150000, 32, 150000, 32, 3345831, 1, 1
    };

    internal static UnitInterval U(ulong n, ulong d) => new(n, d);
    internal static PoolVotingThresholds FakePoolThresholds() =>
        new(U(44401, 44402), U(44403, 44404), U(44405, 44406), U(44406, 44407), U(44408, 44409));
    internal static DRepVotingThresholds FakeDRepThresholds() =>
        new(U(44401, 44402), U(44403, 44404), U(44405, 44406), U(44406, 44407), U(44408, 44409),
            U(44410, 44411), U(44412, 44412), U(44414, 44415), U(44416, 44417), U(44418, 44419));

    internal static ProtocolParamUpdate FakeFullConwayUpdate(ushort x = 44444) => new()
    {
        MinFeeA = x, MinFeeB = x, MaxBlockBodySize = x, MaxTxSize = x, MaxBlockHeaderSize = x, KeyDeposit = x, PoolDeposit = x,
        MaxEpoch = x, NOpt = x, PoolPledgeInfluence = new NonnegativeInterval(x, x), ExpansionRate = U(x, x), TreasuryGrowthRate = U(x, x),
        MinPoolCost = x, AdaPerUtxoByte = x,
        CostModels = new CostModels(new Dictionary<byte, long[]> { [0] = FakeCostModelV1 }),
        ExecutionCosts = new ExUnitPrices(new NonnegativeInterval(577, 10000), new NonnegativeInterval(721, 10000000)),
        MaxTxExUnits = new ExUnits(842996, 246100241), MaxBlockExUnits = new ExUnits(842996, 246100241),
        MaxValueSize = x, CollateralPercentage = x, MaxCollateralInputs = x,
        PoolVotingThresholds = FakePoolThresholds(), DRepVotingThresholds = FakeDRepThresholds(),
        MinCommitteeSize = x, CommitteeTermLimit = x, GovernanceActionValidityPeriod = x, GovernanceActionDeposit = x,
        DRepDeposit = x, DRepInactivityPeriod = x, RefScriptCoinsPerByte = new NonnegativeInterval(x, x)
    };

    private static readonly Dictionary<string, Func<GovernanceAction>> SourceActions = new()
    {
        ["hard_fork_initiation_action_ser_round_trip"] = () => new HardForkInitiationAction(new ProtocolVersion(1, 2)),
        ["hard_fork_initiation_action_with_action_id_ser_round_trip"] = () => new HardForkInitiationAction(new ProtocolVersion(1, 2), ActionId(1, 0)),
        ["new_committee_action_ser_round_trip"] = () => Committee(null, new[] { Key(1), Script(2) }, new[] { (Key(1), 1UL), (Script(2), 2UL) }, U(1, 2)),
        ["new_committee_action_with_action_id_ser_round_trip"] = () => Committee(ActionId(1, 0), new[] { Key(1), Script(2) }, new[] { (Key(1), 1UL), (Script(2), 2UL) }, U(1, 2)),
        ["new_committee_action_with_empty_ser_round_trip"] = () => Committee(null, Array.Empty<Credential>(), Array.Empty<(Credential, ulong)>(), U(1, 2)),
        ["new_committee_action_setters_getters_test"] = () => Committee(ActionId(1, 1), new[] { Key(1), Key(2) }, Array.Empty<(Credential, ulong)>(), U(1, 2)),
        ["new_constitution_action_ser_round_trip"] = () => new NewConstitutionAction(SourceConstitution()),
        ["new_constitution_action_with_action_id_ser_round_trip"] = () => new NewConstitutionAction(SourceConstitution(), ActionId(1, 0)),
        ["constitution_with_script_hash_ser_round_trip"] = () => new NewConstitutionAction(SourceConstitution(Hash28(1))),
        ["no_confidence_action_ser_round_trip"] = () => new NoConfidenceAction(),
        ["no_confidence_action_with_action_id_ser_round_trip"] = () => new NoConfidenceAction(ActionId(1, 0)),
        ["treasury_withdrawals_action_ser_round_trip"] = () => new TreasuryWithdrawalsAction(Treasury((Reward(0xe1, 1), 1), (Reward(0xe0, 2), 2))),
        ["treasury_withdrawals_action_with_script_hash_ser_round_trip"] = () => new TreasuryWithdrawalsAction(Treasury((Reward(0xe1, 1), 1), (Reward(0xe0, 2), 2)), Hash28(1)),
        ["treasury_withdrawals_setters_getters_test"] = () => new TreasuryWithdrawalsAction(Treasury((Reward(0xe1, 1), 100), (Reward(0xe1, 2), 200))),
        ["info_action"] = () => new InfoAction(),
        ["parameter_change_action_ser_round_trip"] = () => new ParameterChangeAction(FakeFullConwayUpdate()),
        ["parameter_change_action_with_action_id_ser_round_trip"] = () => new ParameterChangeAction(FakeFullConwayUpdate(), ActionId(1, 0)),
        ["parameter_change_action_with_script_hash"] = () => new ParameterChangeAction(FakeFullConwayUpdate(), policyHash: Hash28(1))
    };

    public static IEnumerable<object[]> SourceActionNames() => SourceActions.Keys.Select(x => new object[] { x });

    [Theory]
    [MemberData(nameof(SourceActionNames))]
    public void ActionSourcePortsMatchCslBytesAndFields(string name)
    {
        var expected = Manifest("actions").GetProperty(name);
        var bytes = expected.GetProperty("hex").GetString();
        var decoded = GovernanceAction.FromBytes(bytes.HexToByteArray());
        AssertAction(expected.GetProperty("fields"), decoded.Value);
        Assert.Equal(bytes, decoded.ToBytes().ToStringHex());
        Assert.Equal(bytes, decoded.Value.ToBytes().ToStringHex());
        var fresh = SourceActions[name]();
        Assert.Equal(decoded.Value, fresh);
        Assert.Equal(decoded.Value.GetHashCode(), fresh.GetHashCode());
        Assert.Equal(bytes, fresh.ToBytes().ToStringHex());
    }

    [Fact]
    public void SourceTreasuryWithReservedNetworkBitsIsRejected()
    {
        Assert.Throws<FormatException>(() => GovernanceAction.FromBytes(Manifest("unadaptedTreasury").GetProperty("hex").GetString().HexToByteArray()));
        Assert.Throws<ArgumentException>(() => new TreasuryWithdrawalsAction(Treasury((Reward(0xe2, 2), 2))));
    }

    private static string BodyWithProposals(string set) => "a4008001800200" + "14" + set;
    private static string CslBodyWithProposals(string set) => "a400d901028001800200" + "14" + set;

    private static ProposalProcedure[] SourceProposals() => new[]
    {
        new ProposalProcedure(100, FakeRewardAddress(1), SourceActions["treasury_withdrawals_action_ser_round_trip"](), FakeAnchor()),
        new ProposalProcedure(200, FakeRewardAddress(2), new NoConfidenceAction(), FakeAnchor()),
        new ProposalProcedure(300, FakeRewardAddress(3), new InfoAction(), FakeAnchor())
    };

    [Fact]
    public void VotingProposalsSerRoundTripSourcePort()
    {
        var expected = Manifest("proposals").GetProperty("voting_proposals_ser_round_trip");
        var bytes = BodyWithProposals(expected.GetProperty("hex").GetString());
        var body = TransactionBody.FromBytes(bytes.HexToByteArray());
        AssertProposals(expected.GetProperty("items"), body.Value);
        Assert.Equal(bytes, body.ToBytes().ToStringHex());
        Assert.Equal(CslBodyWithProposals(expected.GetProperty("hex").GetString()), body.Value.ToBytes().ToStringHex());

        var fresh = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            ProposalProcedures = SourceProposals().Select(x => x.ToRaw()).ToList()
        };
        Assert.Equal(CslBodyWithProposals(expected.GetProperty("hex").GetString()), fresh.ToBytes().ToStringHex());
        Assert.Equal(body.Value, fresh);
    }

    [Fact]
    public void VotingProposalRoundTripTestSourcePort()
    {
        var expected = Manifest("proposals").GetProperty("voting_proposal_round_trip_test");
        var decoded = ProposalProcedure.FromBytes(expected.GetProperty("hex").GetString().HexToByteArray());
        AssertProposal(expected.GetProperty("fields"), decoded.Value);
        Assert.Equal(SourceProposals()[0], decoded.Value);
        Assert.Equal(expected.GetProperty("hex").GetString(), SourceProposals()[0].ToBytes().ToStringHex());
    }

    [Fact]
    public void VotingProposalsSetAlwaysShouldBeWithTagSourcePort()
    {
        var expected = Manifest("proposals").GetProperty("voting_proposals_set_always_should_be_with_tag");
        var untagged = BodyWithProposals(expected.GetProperty("untagged").GetString());
        var body = TransactionBody.FromBytes(untagged.HexToByteArray());
        Assert.Equal(untagged, body.ToBytes().ToStringHex());
        Assert.Equal(CslBodyWithProposals(expected.GetProperty("untaggedReencoded").GetString()), body.Value.ToBytes().ToStringHex());
    }

    [Fact]
    public void VotingProposalsDeduplicationTestSourcePort()
    {
        var expected = Manifest("proposals").GetProperty("voting_proposals_deduplication_test");
        Assert.Equal(new[] { true, true, false }, expected.GetProperty("adds").EnumerateArray().Select(x => x.GetBoolean()));
        var first = new ProposalProcedure(100, FakeRewardAddress(1), new NoConfidenceAction(), FakeAnchor());
        var second = new ProposalProcedure(100, FakeRewardAddress(2), new ParameterChangeAction(FakeFullConwayUpdate()), FakeAnchor());
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            ProposalProcedures = new[] { first.ToRaw(), second.ToRaw(), first.ToRaw() }
        };
        Assert.Equal(new[] { first, second }, body.ProposalProcedures!.Select(x => x.Value));
        Assert.Equal(CslBodyWithProposals(expected.GetProperty("hex").GetString()), body.ToBytes().ToStringHex());
        AssertProposals(expected.GetProperty("items"), TransactionBody.FromBytes(body.ToBytes()).Value);
    }

    [Theory]
    [InlineData("tx_with_voting_proposal_deser_test", "1000000", GovernanceActionKind.NewConstitution)]
    [InlineData("tx_with_info_proposal_deser_test", "0", GovernanceActionKind.Info)]
    public void LiteralTransactionsWithProposalsSourcePorts(string name, string deposit, GovernanceActionKind kind)
    {
        var expected = Manifest("proposals").GetProperty(name);
        var bytes = expected.GetProperty("transaction").GetString().HexToByteArray();
        var tx = Transaction.FromBytes(bytes);
        Assert.Equal(bytes, tx.ToBytes());
        var body = tx.Value.Body;
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), body.GetHash().ToString());
        AssertProposals(expected.GetProperty("proposals"), body.Value);
        Assert.Equal(deposit, body.Value.ProposalProcedures![0].Value.Deposit.ToString());
        Assert.Equal(kind, body.Value.ProposalProcedures[0].Value.Action.Kind);
    }

    [Fact]
    public void SortLikeCslMatchesVotingProposalBuilderOrder()
    {
        var expected = Manifest("ordering");
        var inserted = expected.GetProperty("insertion").EnumerateArray().Select(x => ProposalProcedure.FromBytes(x.GetString().HexToByteArray()).Value).ToList();
        var built = expected.GetProperty("built").EnumerateArray().Select(x => x.GetString()).ToList();
        var sorted = ProposalProcedure.SortLikeCsl(inserted.Concat(new[] { inserted[0] }));
        Assert.Equal(built, sorted.Select(x => x.ToBytes().ToStringHex()));
        Assert.Equal(built, ProposalProcedure.SortLikeCsl(Enumerable.Reverse(inserted)).Select(x => x.ToBytes().ToStringHex()));
        var body = new TransactionBody(Array.Empty<KeepRaw<TransactionInput>>(), Array.Empty<KeepRaw<TransactionOutput>>(), 0)
        {
            ProposalProcedures = sorted.Select(x => x.ToRaw()).ToList()
        };
        Assert.Equal(CslBodyWithProposals(expected.GetProperty("builtSet").GetString()), body.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("tagged")]
    [InlineData("untagged")]
    [InlineData("indefiniteUntagged")]
    [InlineData("indefiniteTagged")]
    [InlineData("emptyTagged")]
    [InlineData("emptyUntagged")]
    [InlineData("duplicateTagged")]
    [InlineData("duplicateUntagged")]
    public void ProposalSetsDecodeLikeCslAndKeepOriginalBytes(string form)
    {
        var expected = Manifest("sets").GetProperty(form);
        var input = expected.GetProperty("input").GetString();
        var decoded = TransactionBody.FromBytes(input.HexToByteArray());
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("inputHash").GetString(), decoded.GetHash().ToString());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
        AssertProposals(expected.GetProperty("proposals"), decoded.Value);
        var builder = decoded.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        Assert.Equal(expected.GetProperty("editedBody").GetString(), builder.Build().ToBytes().ToStringHex());
    }

    [Fact]
    public void ProposalSetWithTag259IsRejectedLikeCsl()
    {
        var expected = Manifest("sets").GetProperty("tag259");
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    [Theory]
    [InlineData("parameterChangeWithoutPolicySlot")]
    [InlineData("treasuryWithoutPolicySlot")]
    [InlineData("treasuryEmpty")]
    [InlineData("indefiniteNoConfidence")]
    [InlineData("hardForkMajor12")]
    [InlineData("actionIdIndexMax")]
    [InlineData("treasuryWireOrder")]
    [InlineData("committeeWireOrder")]
    [InlineData("removeDuplicate")]
    [InlineData("removeUntagged")]
    [InlineData("anchorUrl128")]
    [InlineData("anchorChunkedValid")]
    [InlineData("anchorReplacementCharacter")]
    [InlineData("constitutionUrl128")]
    [InlineData("depositMax")]
    public void ActionVariantsCslAcceptsDecodeToCslValues(string name)
    {
        var expected = Manifest("actionVariants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = ProposalProcedure.FromBytes(input.HexToByteArray());
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
        AssertProposal(expected.GetProperty("fields"), decoded.Value);
    }

    [Theory]
    [InlineData("unknownAction", false)]
    [InlineData("infoExtraItem", false)]
    [InlineData("noConfidenceMissingId", false)]
    [InlineData("hardForkMinorAboveUInt32", false)]
    [InlineData("actionIdShortTx", false)]
    [InlineData("treasuryDuplicate", false)]
    [InlineData("treasuryEnterpriseKey", false)]
    [InlineData("treasuryShortPolicy", false)]
    [InlineData("committeeDuplicateMember", false)]
    [InlineData("removeTag259", false)]
    [InlineData("removeCredentialKind2", false)]
    [InlineData("quorumTag31", false)]
    [InlineData("constitutionOneItem", false)]
    [InlineData("anchorUrl129", false)]
    [InlineData("anchorMalformedUtf8", false)]
    [InlineData("anchorChunkedMalformedUtf8", false)]
    [InlineData("anchorLoneSurrogate", false)]
    [InlineData("constitutionUrl129", false)]
    [InlineData("constitutionMalformedUtf8", false)]
    [InlineData("anchorShortHash", false)]
    [InlineData("rewardAccountEnterprise", false)]
    [InlineData("depositNegative", false)]
    [InlineData("proposalThreeItems", false)]
    [InlineData("hardForkMajor13", true)]
    [InlineData("actionIdIndexAboveUInt16", true)]
    [InlineData("treasuryReservedNetwork", true)]
    [InlineData("quorumAboveOne", true)]
    [InlineData("quorumZeroDenominator", true)]
    [InlineData("rewardAccountReservedNetwork", true)]
    public void ActionVariantsOutsideTheDomainAreRejected(string name, bool cslAccepts)
    {
        var expected = Manifest("actionVariants").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        Assert.Throws<FormatException>(() => ProposalProcedure.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    [Fact]
    public void LedgerFormsCslRejectsDecodeAndRebuildCanonically()
    {
        var epoch = Manifest("actionVariants").GetProperty("committeeEpochAboveUInt32");
        Assert.Equal("rejected", epoch.GetProperty("csl").GetString());
        var committee = (UpdateCommitteeAction)ProposalProcedure.FromBytes(epoch.GetProperty("input").GetString().HexToByteArray()).Value.Action;
        Assert.Equal(4294967296UL, committee.Members[Key(1)]);
        Assert.Equal(committee, GovernanceAction.FromBytes(committee.ToBytes()).Value);

        var untagged = Manifest("actionVariants").GetProperty("quorumUntagged");
        Assert.Equal("rejected", untagged.GetProperty("csl").GetString());
        var input = untagged.GetProperty("input").GetString();
        var decoded = ProposalProcedure.FromBytes(input.HexToByteArray());
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(U(1, 2), ((UpdateCommitteeAction)decoded.Value.Action).Quorum);
        Assert.Equal(input.Replace("a0820102", "a0d81e820102"), decoded.Value.ToBytes().ToStringHex());
    }

    [Fact]
    public void ConstructionEnforcesTheProposalDomains()
    {
        var account = FakeRewardAddress(1);
        Assert.Throws<ArgumentException>(() => new Anchor(new string('a', 129), FakeBytes32(1)));
        Assert.Equal(128, new Anchor(new string('a', 128), FakeBytes32(1)).Url.Length);
        Assert.Throws<ArgumentException>(() => new Anchor(new string('\u00e9', 65), FakeBytes32(1)));
        Assert.Throws<ArgumentException>(() => new Anchor("", Hash28(1)));
        Assert.Throws<ArgumentException>(() => new Anchor("a\ud800", FakeBytes32(1)));
        Assert.Equal("a\ufffd", new Anchor("a\ufffd", FakeBytes32(1)).Url);
        Assert.Throws<ArgumentOutOfRangeException>(() => new HardForkInitiationAction(new ProtocolVersion(13, 0)));
        Assert.Equal(12U, new HardForkInitiationAction(new ProtocolVersion(12, uint.MaxValue)).ProtocolVersion.Major);
        Assert.Throws<ArgumentException>(() => new ProposalProcedure(1, Reward(0x60, 1), new InfoAction(), FakeAnchor()));
        Assert.Throws<ArgumentException>(() => new ProposalProcedure(1, Reward(0xe2, 1), new InfoAction(), FakeAnchor()));
        Assert.Throws<ArgumentException>(() => new Constitution(FakeAnchor(), FakeBytes32(1)));
        Assert.Throws<ArgumentException>(() => new ParameterChangeAction(new ProtocolParamUpdate(), policyHash: FakeBytes32(1)));
        Assert.Throws<ArgumentException>(() => new TreasuryWithdrawalsAction(Treasury((Reward(0x60, 1), 1))));
        Assert.Throws<ArgumentException>(() => new Credential.KeyHash(FakeBytes32(1)));
        Assert.Throws<ArgumentException>(() => new Credential.ScriptHash(FakeBytes32(1)));
        Assert.NotEqual<Credential>(Key(1), new Credential.ScriptHash(Hash28(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => U(3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => U(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NonnegativeInterval(1, 0));
        Assert.Equal(3UL, new NonnegativeInterval(3, 2).Numerator);
        Assert.Throws<ArgumentOutOfRangeException>(() => ActionId(1, 65536));

        var committee = Committee(null, new[] { Key(1), Key(1), Script(2) }, new[] { (Key(3), 1UL), (Script(4), 2UL), (Key(3), 5UL) }, U(1, 2));
        Assert.Equal(new[] { Key(1), Script(2) }, committee.MembersToRemove);
        Assert.Equal(new[] { (Script(4), 2UL), (Key(3), 5UL) }, committee.Members.Select(x => (x.Key, x.Value)));
        var treasury = new TreasuryWithdrawalsAction(new[]
        {
            new KeyValuePair<Bytes, ulong>(Reward(0xe1, 1), 1), new KeyValuePair<Bytes, ulong>(Reward(0xe1, 1), 3)
        });
        Assert.Equal(3UL, treasury.Withdrawals[Reward(0xe1, 1)]);
    }

    [Fact]
    public void CredentialKindsAreClosedToOtherAssemblies()
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var abstractMembers = typeof(Credential).GetProperties(flags).Select(x => x.GetMethod!).Where(x => x.IsAbstract).ToList();
        Assert.NotEmpty(abstractMembers);
        Assert.All(abstractMembers, x => Assert.True(x.IsAssembly || x.IsFamilyAndAssembly));
        Assert.Equal(
            new[] { typeof(Credential.KeyHash), typeof(Credential.ScriptHash) },
            typeof(Credential).Assembly.GetTypes().Where(x => x.IsSubclassOf(typeof(Credential))).OrderBy(x => x.Name));
        Assert.True(typeof(Credential.KeyHash).IsSealed && typeof(Credential.ScriptHash).IsSealed);
    }

    internal static void AssertProposals(JsonElement expected, TransactionBody body)
    {
        if (expected.ValueKind == JsonValueKind.Null)
        {
            Assert.Null(body.ProposalProcedures);
            return;
        }
        Assert.Equal(expected.GetArrayLength(), body.ProposalProcedures!.Count);
        for (var i = 0; i < expected.GetArrayLength(); i++)
        {
            Assert.Equal(expected[i].GetProperty("hex").GetString(), body.ProposalProcedures[i].Value.ToBytes().ToStringHex());
            AssertProposal(expected[i].GetProperty("fields"), body.ProposalProcedures[i].Value);
        }
    }

    internal static void AssertProposal(JsonElement fields, ProposalProcedure proposal)
    {
        Assert.Equal(fields.GetProperty("deposit").GetString(), proposal.Deposit.ToString());
        Assert.Equal(fields.GetProperty("rewardAccount").GetString(), proposal.RewardAccount.ToString());
        AssertAnchor(fields.GetProperty("anchor"), proposal.Anchor);
        AssertAction(fields.GetProperty("action"), proposal.Action);
    }

    internal static void AssertAnchor(JsonElement fields, Anchor anchor)
    {
        Assert.Equal(fields.GetProperty("url").GetString(), anchor.Url);
        Assert.Equal(fields.GetProperty("dataHash").GetString(), anchor.DataHash.ToString());
    }

    internal static string? Text(JsonElement fields, string name) =>
        fields.GetProperty(name).ValueKind == JsonValueKind.Null ? null : fields.GetProperty(name).ToString();

    internal static string? IdText(GovernanceActionId? id) => id == null ? null : id.TransactionId + "#" + id.Index;

    internal static string CredentialText(Credential credential) => (credential is Credential.ScriptHash ? "script:" : "key:") + credential.Hash;

    internal static void AssertAction(JsonElement fields, GovernanceAction action)
    {
        Assert.Equal(fields.GetProperty("kind").GetInt32(), (int)action.Kind);
        switch (action)
        {
            case ParameterChangeAction a:
                Assert.Equal(Text(fields, "previous"), IdText(a.PreviousActionId));
                Assert.Equal(Text(fields, "update"), a.Update.ToBytes().ToStringHex());
                Assert.Equal(Text(fields, "policyHash"), a.PolicyHash?.ToString());
                break;
            case HardForkInitiationAction a:
                Assert.Equal(Text(fields, "previous"), IdText(a.PreviousActionId));
                Assert.Equal(fields.GetProperty("major").GetUInt32(), a.ProtocolVersion.Major);
                Assert.Equal(fields.GetProperty("minor").GetUInt32(), a.ProtocolVersion.Minor);
                break;
            case TreasuryWithdrawalsAction a:
                Assert.Equal(fields.GetProperty("withdrawals").EnumerateArray().Select(x => (x[0].GetString(), x[1].GetString())),
                    a.Withdrawals.Select(x => (x.Key.ToString(), x.Value.ToString())));
                Assert.Equal(Text(fields, "policyHash"), a.PolicyHash?.ToString());
                break;
            case NoConfidenceAction a:
                Assert.Equal(Text(fields, "previous"), IdText(a.PreviousActionId));
                break;
            case UpdateCommitteeAction a:
                Assert.Equal(Text(fields, "previous"), IdText(a.PreviousActionId));
                Assert.Equal(fields.GetProperty("membersToRemove").EnumerateArray().Select(x => x.GetString()), a.MembersToRemove.Select(CredentialText));
                Assert.Equal(fields.GetProperty("members").EnumerateArray().Select(x => (x[0].GetString(), x[1].GetString())),
                    a.Members.Select(x => (CredentialText(x.Key), x.Value.ToString())));
                Assert.Equal(fields.GetProperty("quorum")[0].GetString(), a.Quorum.Numerator.ToString());
                Assert.Equal(fields.GetProperty("quorum")[1].GetString(), a.Quorum.Denominator.ToString());
                break;
            case NewConstitutionAction a:
                Assert.Equal(Text(fields, "previous"), IdText(a.PreviousActionId));
                AssertAnchor(fields.GetProperty("anchor"), a.Constitution.Anchor);
                Assert.Equal(Text(fields, "scriptHash"), a.Constitution.ScriptHash?.ToString());
                break;
            case InfoAction:
                break;
            default:
                throw new InvalidOperationException("Unknown action " + action.GetType());
        }
    }
}
