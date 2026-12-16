using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;
using static CardanoSharp.Wallet.Test.GovernanceProposalTests;

namespace CardanoSharp.Wallet.Test;

public class ProtocolParameterUpdateTests
{
    private const string EditCostModels = "a118ff8320001b7fffffffffffffff";

    private static TransactionBody ProposalBody(ProtocolParamUpdate update) =>
        new(new[] { new TransactionInput(new Bytes(Enumerable.Repeat((byte)1, 32).ToArray()), 0).ToRaw() }, Array.Empty<KeepRaw<TransactionOutput>>(), 170000)
        {
            ProposalProcedures = new[] { new ProposalProcedure(100000000000, FakeRewardAddress(1), new ParameterChangeAction(update), FakeAnchor()).ToRaw() }
        };

    private static ProtocolParamUpdate UpdateOf(KeepRaw<TransactionBody> body) =>
        ((ParameterChangeAction)body.Value.ProposalProcedures![0].Value.Action).Update;

    private static KeepRaw<TransactionBody> AssertBodyCase(JsonElement expected)
    {
        var body = TransactionBody.FromBytes(expected.GetProperty("body").GetString().HexToByteArray());
        Assert.Equal(expected.GetProperty("bodyHash").GetString(), body.GetHash().ToString());
        AssertProposals(expected.GetProperty("proposals"), body.Value);
        Assert.Equal(expected.GetProperty("body").GetString(), body.Value.ToBytes().ToStringHex());
        var builder = body.ToBuilder();
        builder.Fee = ulong.Parse(expected.GetProperty("editedFee").GetString());
        var edited = builder.Build();
        Assert.Equal(expected.GetProperty("editedBody").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("editedBodyHash").GetString(), edited.GetHash().ToString());
        Assert.Equal(UpdateOf(body), UpdateOf(TransactionBody.FromBytes(edited.ToBytes())));
        return body;
    }

    internal static void AssertUpdate(JsonElement expected, ProtocolParamUpdate update) =>
        Assert.Equal(JsonSerializer.Serialize(expected), UpdateFields(update));

    internal static string UpdateFields(ProtocolParamUpdate u)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            void Number(string name, ulong? value) { if (value is null) w.WriteNull(name); else w.WriteString(name, value.Value.ToString()); }
            void Pair(ulong n, ulong d) { w.WriteStartArray(); w.WriteStringValue(n.ToString()); w.WriteStringValue(d.ToString()); w.WriteEndArray(); }
            void Rational(string name, ulong? n, ulong? d) { if (n is null) { w.WriteNull(name); return; } w.WritePropertyName(name); Pair(n.Value, d!.Value); }
            void Units(string name, ExUnits? e) { if (e is null) { w.WriteNull(name); return; } w.WritePropertyName(name); Pair(e.Memory, e.Steps); }
            void Thresholds(string name, UnitInterval[]? t)
            {
                if (t is null) { w.WriteNull(name); return; }
                w.WritePropertyName(name);
                w.WriteStartArray();
                foreach (var x in t) Pair(x.Numerator, x.Denominator);
                w.WriteEndArray();
            }
            w.WriteStartObject();
            Number("MinFeeA", u.MinFeeA);
            Number("MinFeeB", u.MinFeeB);
            Number("MaxBlockBodySize", u.MaxBlockBodySize);
            Number("MaxTxSize", u.MaxTxSize);
            Number("MaxBlockHeaderSize", u.MaxBlockHeaderSize);
            Number("KeyDeposit", u.KeyDeposit);
            Number("PoolDeposit", u.PoolDeposit);
            Number("MaxEpoch", u.MaxEpoch);
            Number("NOpt", u.NOpt);
            Rational("PoolPledgeInfluence", u.PoolPledgeInfluence?.Numerator, u.PoolPledgeInfluence?.Denominator);
            Rational("ExpansionRate", u.ExpansionRate?.Numerator, u.ExpansionRate?.Denominator);
            Rational("TreasuryGrowthRate", u.TreasuryGrowthRate?.Numerator, u.TreasuryGrowthRate?.Denominator);
            Number("MinPoolCost", u.MinPoolCost);
            Number("AdaPerUtxoByte", u.AdaPerUtxoByte);
            if (u.CostModels is null) w.WriteNull("CostModels");
            else
            {
                w.WriteStartObject("CostModels");
                foreach (var model in u.CostModels)
                {
                    w.WriteStartArray(model.Key.ToString());
                    foreach (var value in model.Value) w.WriteStringValue(value.ToString());
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            if (u.ExecutionCosts is null) w.WriteNull("ExecutionCosts");
            else
            {
                w.WriteStartArray("ExecutionCosts");
                Pair(u.ExecutionCosts.MemoryPrice.Numerator, u.ExecutionCosts.MemoryPrice.Denominator);
                Pair(u.ExecutionCosts.StepPrice.Numerator, u.ExecutionCosts.StepPrice.Denominator);
                w.WriteEndArray();
            }
            Units("MaxTxExUnits", u.MaxTxExUnits);
            Units("MaxBlockExUnits", u.MaxBlockExUnits);
            Number("MaxValueSize", u.MaxValueSize);
            Number("CollateralPercentage", u.CollateralPercentage);
            Number("MaxCollateralInputs", u.MaxCollateralInputs);
            Thresholds("PoolVotingThresholds", u.PoolVotingThresholds?.ToArray());
            Thresholds("DRepVotingThresholds", u.DRepVotingThresholds?.ToArray());
            Number("MinCommitteeSize", u.MinCommitteeSize);
            Number("CommitteeTermLimit", u.CommitteeTermLimit);
            Number("GovernanceActionValidityPeriod", u.GovernanceActionValidityPeriod);
            Number("GovernanceActionDeposit", u.GovernanceActionDeposit);
            Number("DRepDeposit", u.DRepDeposit);
            Number("DRepInactivityPeriod", u.DRepInactivityPeriod);
            Rational("RefScriptCoinsPerByte", u.RefScriptCoinsPerByte?.Numerator, u.RefScriptCoinsPerByte?.Denominator);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static NonnegativeInterval N(ulong n, ulong d) => new(n, d);

    private static ProtocolParamUpdate SerRoundTripConway() => FakeFullConwayUpdate() with
    {
        MinFeeA = 1444, MinFeeB = 2444, MaxBlockBodySize = 3444, MaxTxSize = 4444, MaxBlockHeaderSize = 5444, KeyDeposit = 6444,
        PoolDeposit = 7444, MaxEpoch = 8444, NOpt = 9444, PoolPledgeInfluence = N(10444, 11444), ExpansionRate = U(12444, 13444),
        TreasuryGrowthRate = U(14444, 15444), MinPoolCost = 18444, AdaPerUtxoByte = 19444, MaxValueSize = 20444,
        CollateralPercentage = 21444, MaxCollateralInputs = 22444, MinCommitteeSize = 23444, CommitteeTermLimit = 24444,
        GovernanceActionValidityPeriod = 25444, GovernanceActionDeposit = 26444, DRepDeposit = 27444, DRepInactivityPeriod = 28444,
        RefScriptCoinsPerByte = N(29444, 30444)
    };

    [Fact]
    public void SparseMinFeeZeroIsNotAbsent()
    {
        var expected = Manifest("parameters").GetProperty("sparseMinFeeZero");
        var body = AssertBodyCase(expected);
        var update = UpdateOf(body);
        AssertUpdate(expected.GetProperty("update").GetProperty("fields"), update);
        Assert.Equal(0UL, update.MinFeeA);
        Assert.Null(update.MinFeeB);
        Assert.Equal(new ProtocolParamUpdate { MinFeeA = 0 }, update);
        Assert.NotEqual(new ProtocolParamUpdate(), update);
        Assert.Equal("a10000", update.ToBytes().ToStringHex());
        Assert.Equal("a0", new ProtocolParamUpdate().ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("update").GetProperty("hex").GetString(), new ProtocolParamUpdate { MinFeeA = 0 }.ToBytes().ToStringHex());
    }

    [Fact]
    public void ExplicitZeroForEveryConwayField()
    {
        var expected = Manifest("parameters").GetProperty("zeroes");
        var update = UpdateOf(AssertBodyCase(expected));
        AssertUpdate(expected.GetProperty("update").GetProperty("fields"), update);
        Assert.DoesNotContain("null", UpdateFields(update));
        var zero = N(0, 1);
        var fresh = new ProtocolParamUpdate
        {
            MinFeeA = 0, MinFeeB = 0, MaxBlockBodySize = 0, MaxTxSize = 0, MaxBlockHeaderSize = 0, KeyDeposit = 0, PoolDeposit = 0, MaxEpoch = 0, NOpt = 0,
            PoolPledgeInfluence = zero, ExpansionRate = U(0, 1), TreasuryGrowthRate = U(0, 1), MinPoolCost = 0, AdaPerUtxoByte = 0,
            CostModels = new CostModels(new Dictionary<byte, long[]>()), ExecutionCosts = new ExUnitPrices(zero, zero),
            MaxTxExUnits = new ExUnits(0, 0), MaxBlockExUnits = new ExUnits(0, 0), MaxValueSize = 0, CollateralPercentage = 0, MaxCollateralInputs = 0,
            PoolVotingThresholds = new PoolVotingThresholds(U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1)),
            DRepVotingThresholds = new DRepVotingThresholds(U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1), U(0, 1)),
            MinCommitteeSize = 0, CommitteeTermLimit = 0, GovernanceActionValidityPeriod = 0, GovernanceActionDeposit = 0, DRepDeposit = 0,
            DRepInactivityPeriod = 0, RefScriptCoinsPerByte = zero
        };
        Assert.Equal(update, fresh);
        Assert.Equal(expected.GetProperty("update").GetProperty("hex").GetString(), fresh.ToBytes().ToStringHex());
    }

    [Fact]
    public void ConwayParameterCoverageBindingsAreComplete()
    {
        var bindings = Manifest("coverage").EnumerateArray().ToList();
        var keys = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33 };
        Assert.Equal(keys, bindings.Select(b => b.GetProperty("key").GetInt32()));
        var tests = typeof(ProtocolParameterUpdateTests).GetMethods().Select(m => m.Name).ToHashSet();
        foreach (var binding in bindings)
        {
            var key = binding.GetProperty("key").GetInt32();
            Assert.Equal($"PPU-C-{key:00}", binding.GetProperty("id").GetString());
            Assert.Equal("none", binding.GetProperty("chainEvidence").GetString());
            var property = binding.GetProperty("property").GetString();
            Assert.NotNull(typeof(ProtocolParamUpdate).GetProperty(property));
            foreach (var form in new[] { "sparseAbsent", "explicitZero", "nonzero", "bodyEdit" })
            {
                var target = binding.GetProperty(form);
                Assert.Contains(target.GetProperty("test").GetString(), tests);
                var path = target.GetProperty("fixture").GetString().Split('.');
                var fixture = Manifest(path[0]).GetProperty(path[1]);
                var fields = fixture.TryGetProperty("fields", out var direct) ? direct : fixture.GetProperty("update").GetProperty("fields");
                Assert.Equal(form == "sparseAbsent" && key != 0 || form == "sparseAbsent" && path[1] == "thresholdOrder",
                    fields.GetProperty(property).ValueKind == JsonValueKind.Null);
            }
        }
    }

    [Fact]
    public void ProtocolParamUpdateSerRoundTripConwayPort()
    {
        var expected = Manifest("parameters").GetProperty("protocol_param_update_ser_round_trip");
        var hex = expected.GetProperty("hex").GetString();
        var decoded = ProtocolParamUpdate.FromBytes(hex.HexToByteArray());
        AssertUpdate(expected.GetProperty("fields"), decoded.Value);
        Assert.Equal(hex, decoded.Value.ToBytes().ToStringHex());
        Assert.Equal(SerRoundTripConway(), decoded.Value);
        Assert.Equal(hex, SerRoundTripConway().ToBytes().ToStringHex());
    }

    [Fact]
    public void FakeFullProtocolParamUpdateConwayPort()
    {
        var expected = Manifest("parameters").GetProperty("fake_full_protocol_param_update");
        var decoded = ProtocolParamUpdate.FromBytes(expected.GetProperty("hex").GetString().HexToByteArray());
        AssertUpdate(expected.GetProperty("fields"), decoded.Value);
        Assert.Equal(FakeFullConwayUpdate(), decoded.Value);
        Assert.Equal(expected.GetProperty("hex").GetString(), FakeFullConwayUpdate().ToBytes().ToStringHex());
    }

    [Fact]
    public void ThresholdOrderAndRationalBounds()
    {
        var expected = Manifest("parameters").GetProperty("thresholdOrder");
        var update = UpdateOf(AssertBodyCase(expected));
        AssertUpdate(expected.GetProperty("update").GetProperty("fields"), update);
        var pool = update.PoolVotingThresholds!;
        Assert.Equal(U(1, 11), pool.MotionNoConfidence);
        Assert.Equal(U(2, 12), pool.CommitteeNormal);
        Assert.Equal(U(3, 13), pool.CommitteeNoConfidence);
        Assert.Equal(U(4, 14), pool.HardForkInitiation);
        Assert.Equal(U(5, 15), pool.SecurityRelevantThreshold);
        var drep = update.DRepVotingThresholds!;
        Assert.Equal(new[] { U(1, 21), U(2, 22), U(3, 23), U(4, 24), U(5, 25), U(6, 26), U(7, 27), U(8, 28), U(9, 29), U(10, 30) },
            new[] { drep.MotionNoConfidence, drep.CommitteeNormal, drep.CommitteeNoConfidence, drep.UpdateConstitution, drep.HardForkInitiation,
                drep.PPNetworkGroup, drep.PPEconomicGroup, drep.PPTechnicalGroup, drep.PPGovernanceGroup, drep.TreasuryWithdrawal });
        var fresh = new ProtocolParamUpdate
        {
            PoolVotingThresholds = new PoolVotingThresholds(U(1, 11), U(2, 12), U(3, 13), U(4, 14), U(5, 15)),
            DRepVotingThresholds = new DRepVotingThresholds(U(1, 21), U(2, 22), U(3, 23), U(4, 24), U(5, 25), U(6, 26), U(7, 27), U(8, 28), U(9, 29), U(10, 30))
        };
        Assert.Equal(expected.GetProperty("update").GetProperty("hex").GetString(), fresh.ToBytes().ToStringHex());

        Assert.Throws<ArgumentOutOfRangeException>(() => U(3, 2));
        Assert.Equal(U(1, 1), U(1, 1));
        Assert.Equal(new UnitInterval(0, 1), new UnitInterval(0, 1));
        Assert.NotEqual(U(1, 2), U(2, 4));
    }

    [Theory]
    [InlineData("pool_voting_thresholds_ser_round_trip", "19")]
    [InlineData("drep_voting_thresholds_ser_round_trip", "1a")]
    public void VotingThresholdsSerRoundTripSourcePorts(string name, string key)
    {
        var hex = Manifest("parameters").GetProperty(name).GetString();
        var update = ProtocolParamUpdate.FromBytes(("a118" + key + hex).HexToByteArray()).Value;
        if (key == "19") Assert.Equal(FakePoolThresholds(), update.PoolVotingThresholds);
        else Assert.Equal(FakeDRepThresholds(), update.DRepVotingThresholds);
        Assert.Equal("a118" + key + hex, update.ToBytes().ToStringHex());
    }

    [Fact]
    public void ExecutionLimitsAndGovernanceFieldsRebuild()
    {
        var expected = Manifest("parameters").GetProperty("executionGovernance");
        var update = UpdateOf(AssertBodyCase(expected));
        AssertUpdate(expected.GetProperty("update").GetProperty("fields"), update);
        Assert.Equal(4310UL, update.AdaPerUtxoByte);
        Assert.Equal(new ExUnits(14000000, 10000000000), update.MaxTxExUnits);
        Assert.Equal(new ExUnitPrices(N(577, 10000), N(721, 10000000)), update.ExecutionCosts);
        Assert.Equal(N(15, 1), update.RefScriptCoinsPerByte);
        var fresh = new ProtocolParamUpdate
        {
            AdaPerUtxoByte = 4310, ExecutionCosts = new ExUnitPrices(N(577, 10000), N(721, 10000000)),
            MaxTxExUnits = new ExUnits(14000000, 10000000000), MaxBlockExUnits = new ExUnits(62000000, 20000000000),
            MaxValueSize = 5000, CollateralPercentage = 150, MaxCollateralInputs = 3, MinCommitteeSize = 7, CommitteeTermLimit = 146,
            GovernanceActionValidityPeriod = 6, GovernanceActionDeposit = 100000000000, DRepDeposit = 500000000, DRepInactivityPeriod = 20,
            RefScriptCoinsPerByte = N(15, 1)
        };
        Assert.Equal(update, fresh);
        Assert.Equal(expected.GetProperty("update").GetProperty("hex").GetString(), fresh.ToBytes().ToStringHex());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExUnits((ulong)long.MaxValue + 1, 0));
        Assert.Equal((ulong)long.MaxValue, new ExUnits(0, long.MaxValue).Steps);
    }

    [Fact]
    public void UnrelatedParameterEditRetainsCostModels()
    {
        var original = ProtocolParamUpdate.FromBytes(("a200182c12" + EditCostModels).HexToByteArray());
        var body = TransactionBody.FromBytes(ProposalBody(original.Value).ToBytes());
        var proposal = body.Value.ProposalProcedures![0].Value;
        var builder = body.ToBuilder();
        builder.ProposalProcedures![0] = new ProposalProcedure(proposal.Deposit, proposal.RewardAccount,
            new ParameterChangeAction(UpdateOf(body) with { MinFeeA = 45 }), proposal.Anchor).ToRaw();
        var rebuilt = UpdateOf(TransactionBody.FromBytes(builder.Build().ToBytes()));

        Assert.Equal(45UL, rebuilt.MinFeeA);
        Assert.Equal(new byte[] { 255 }, rebuilt.CostModels!.Keys);
        Assert.Equal(new[] { -1L, 0, long.MaxValue }, rebuilt.CostModels[255]);
        Assert.Empty(rebuilt.CostModels.KnownLanguages);
        Assert.Equal(original.Value with { MinFeeA = 45 }, rebuilt);
        Assert.Equal("a200182d12" + EditCostModels, rebuilt.ToBytes().ToStringHex());
        Assert.Equal(EditCostModels, Manifest("costModels").GetProperty("edit").GetProperty("hex").GetString());
    }

    private static CostModels Models(JsonElement models) => new(models.EnumerateObject()
        .Select(x => new KeyValuePair<byte, IEnumerable<long>>(byte.Parse(x.Name), x.Value.EnumerateArray().Select(v => long.Parse(v.GetString())).ToList())));

    public static IEnumerable<object[]> CostCases() => new[] { "valid", "short", "unknown" }
        .SelectMany(group => Enumerable.Range(0, Manifest("costModels").GetProperty(group).GetArrayLength()).Select(i => new object[] { group, i }));

    [Theory]
    [MemberData(nameof(CostCases))]
    public void CostModelCasesDecodeStandaloneAndInUpdateByProtocolVersion(string group, int index)
    {
        var expected = Manifest("costModels").GetProperty(group)[index];
        var bytes = expected.GetProperty("hex").GetString().HexToByteArray();
        var models = Models(expected.GetProperty("models"));
        var id = models.Keys.Single();

        var standalone = CostModels.FromBytes(bytes, 9);
        var update = ProtocolParamUpdate.FromBytes(expected.GetProperty("update").GetString().HexToByteArray()).Value;
        Assert.Equal(models, standalone);
        Assert.Equal(models, update.CostModels);
        Assert.Equal(bytes, standalone.ToBytes());
        Assert.Equal(group != "unknown", standalone.KnownLanguages.Count > 0);
        Assert.Equal(group == "unknown", standalone.UnknownLanguages.Count > 0);

        var legacy = group == "valid" && id <= CostModels.PlutusV2Id;
        if (legacy) Assert.Equal(models, CostModels.FromBytes(bytes, 8));
        else
        {
            Assert.Throws<FormatException>(() => CostModels.FromBytes(bytes, 8));
            Assert.Throws<FormatException>(() => update.CostModels!.CheckProtocolVersion(8));
        }

        var csl = expected.GetProperty("csl").GetString();
        Assert.Equal(id <= CostModels.PlutusV3Id, csl != "rejected");
        if (csl != "rejected") Assert.Equal(csl, standalone.ToBytes().ToStringHex());
    }

    [Fact]
    public void ActiveCostModelUpdateIsLeftBiasedUnion()
    {
        var expected = Manifest("costModels").GetProperty("update");
        var original = CostModels.FromBytes(expected.GetProperty("original").GetProperty("hex").GetString().HexToByteArray());
        var update = CostModels.FromBytes(expected.GetProperty("update").GetProperty("hex").GetString().HexToByteArray());
        var updated = original.Update(update);
        Assert.Equal(Models(expected.GetProperty("expected")), updated);
        Assert.Equal(original[0], updated[0]);
        Assert.Equal(update[1], updated[1]);
        Assert.Equal(update[201], updated[201]);
        Assert.Equal(original[200], updated[200]);
        Assert.Equal(4, updated[1].Count);
    }

    [Theory]
    [InlineData("i64", 4)]
    [InlineData("extended", 300)]
    public void UnknownCostModelRetainsValuesThroughRebuild(string name, int count)
    {
        var expected = Manifest("costModels").GetProperty(name);
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        var models = Models(expected.GetProperty("models"));
        var body = TransactionBody.FromBytes(ProposalBody(new ProtocolParamUpdate { MinFeeA = 44, CostModels = models }).ToBytes());
        var builder = body.ToBuilder();
        builder.Fee = 170001;
        var rebuilt = UpdateOf(TransactionBody.FromBytes(builder.Build().ToBytes())).CostModels!;
        Assert.Equal(count, rebuilt[255].Count);
        Assert.Equal(models[255], rebuilt[255]);
        Assert.Equal(expected.GetProperty("hex").GetString(), rebuilt.ToBytes().ToStringHex());
        if (name == "i64") Assert.Equal(new[] { long.MinValue, -1, 0, long.MaxValue }, rebuilt[255]);
        else Assert.Equal(Enumerable.Range(0, 300).Select(x => (long)x), rebuilt[255]);
    }

    [Theory]
    [InlineData("a118ff811b8000000000000000")]
    [InlineData("a118ff813b8000000000000000")]
    [InlineData("a1190100820102")]
    [InlineData("a218ff800018ff80")]
    [InlineData("a10001")]
    [InlineData("a1200180")]
    public void CostModelStorageBoundsAreEnforced(string hex)
    {
        Assert.Throws<FormatException>(() => CostModels.FromBytes(hex.HexToByteArray()));
        Assert.Throws<FormatException>(() => ProtocolParamUpdate.FromBytes(("a112" + hex).HexToByteArray()));
    }

    [Fact]
    public void TestCostModelSourcePort()
    {
        var expected = Manifest("costModels").GetProperty("test_cost_model");
        var decoded = CostModels.FromBytes(expected.GetProperty("hex").GetString().HexToByteArray());
        Assert.Equal(Models(expected.GetProperty("models")), decoded);
        Assert.Equal(FakeCostModelV1, decoded.PlutusV1);
        Assert.Equal(expected.GetProperty("hex").GetString(), new CostModels(new Dictionary<byte, long[]> { [0] = FakeCostModelV1 }).ToBytes().ToStringHex());
    }

    [Fact]
    public void TestCostModelRoundtripSourcePort()
    {
        var expected = Manifest("costModels").GetProperty("test_cost_model_roundtrip");
        var hex = expected.GetProperty("hex").GetString();
        var decoded = CostModels.FromBytes(hex.HexToByteArray());
        Assert.Equal(Models(expected.GetProperty("models")), decoded);
        Assert.Equal(new byte[] { 0, 1 }, decoded.Keys);
        Assert.Equal(hex, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("reencoded").GetString(), decoded.ToBytes().ToStringHex());
    }

    [Fact]
    public void TestLanguageRoundtripSourcePortWithLedgerLanguageSet()
    {
        var csl = Manifest("costModels").GetProperty("test_language_roundtrip").EnumerateArray()
            .Select(x => x.GetProperty("csl").ValueKind == JsonValueKind.Number).ToArray();
        Assert.Equal(new[] { true, true, true, false }, csl);
        var models = new CostModels(new Dictionary<byte, long[]> { [0] = new long[0], [1] = new long[0], [2] = new long[0], [3] = new long[0], [4] = new long[0] });
        Assert.Equal(new byte[] { 0, 1, 2, 3 }, models.KnownLanguages.Keys);
        Assert.Equal(new byte[] { 4 }, models.UnknownLanguages.Keys);
    }

    [Fact]
    public void AllThirtyFieldsRetainValuesAfterAnchorEdit()
    {
        var expected = Manifest("parameters").GetProperty("allThirty");
        var original = expected.GetProperty("original");
        var body = TransactionBody.FromBytes(original.GetProperty("body").GetString().HexToByteArray());
        Assert.Equal(original.GetProperty("bodyHash").GetString(), body.GetHash().ToString());
        var update = UpdateOf(body);
        AssertUpdate(expected.GetProperty("update").GetProperty("fields"), update);
        Assert.DoesNotContain("null", UpdateFields(update));
        Assert.Equal(0UL, update.MinFeeA);
        Assert.Equal(0UL, update.KeyDeposit);
        Assert.Equal(N(0, 1), update.RefScriptCoinsPerByte);

        var proposal = body.Value.ProposalProcedures![0].Value;
        var anchor = expected.GetProperty("editedAnchor");
        var builder = body.ToBuilder();
        builder.ProposalProcedures![0] = new ProposalProcedure(proposal.Deposit, proposal.RewardAccount, proposal.Action,
            new Anchor(anchor.GetProperty("url").GetString(), HexBytes(anchor.GetProperty("dataHash").GetString()))).ToRaw();
        var edited = builder.Build();
        var cslEdited = expected.GetProperty("edited");
        Assert.Equal(cslEdited.GetProperty("body").GetString(), edited.ToBytes().ToStringHex());
        Assert.Equal(cslEdited.GetProperty("bodyHash").GetString(), edited.GetHash().ToString());
        var reread = TransactionBody.FromBytes(edited.ToBytes());
        AssertProposals(cslEdited.GetProperty("proposals"), reread.Value);
        Assert.Equal(update, UpdateOf(reread));
        var action = (ParameterChangeAction)reread.Value.ProposalProcedures![0].Value.Action;
        Assert.Equal(ActionId(7, 3), action.PreviousActionId);
        Assert.Equal(Hash28(4), action.PolicyHash);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("indefiniteMap")]
    [InlineData("coinMax")]
    [InlineData("headerSizeU16Max")]
    [InlineData("txSizeU32Max")]
    [InlineData("pledgeAboveOne")]
    [InlineData("expansionUnreduced")]
    [InlineData("exUnitsInt64Max")]
    [InlineData("refScriptAboveOne")]
    [InlineData("adaPerUtxoByte")]
    public void UpdateVariantsCslAcceptsDecodeToCslValues(string name)
    {
        var expected = Manifest("updateVariants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = ProtocolParamUpdate.FromBytes(input.HexToByteArray());
        Assert.Equal(input, decoded.ToBytes().ToStringHex());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
        AssertUpdate(expected.GetProperty("fields"), decoded.Value);
    }

    [Fact]
    public void UntaggedRationalDecodesLikeTheLedgerAndRebuildsTagged()
    {
        var expected = Manifest("updateVariants").GetProperty("expansionUntagged");
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        var decoded = ProtocolParamUpdate.FromBytes(expected.GetProperty("input").GetString().HexToByteArray());
        Assert.Equal(U(1, 2), decoded.Value.ExpansionRate);
        Assert.Equal("a10ad81e820102", decoded.Value.ToBytes().ToStringHex());
    }

    [Theory]
    [InlineData("key12Decentralization", true)]
    [InlineData("key13ExtraEntropy", true)]
    [InlineData("key14ProtocolVersion", true)]
    [InlineData("key15MinUtxo", false)]
    [InlineData("key34Unknown", false)]
    [InlineData("duplicateKey", false)]
    [InlineData("coinNegative", false)]
    [InlineData("headerSizeAboveU16", true)]
    [InlineData("txSizeAboveU32", false)]
    [InlineData("nOptAboveU16", true)]
    [InlineData("epochAboveU32", false)]
    [InlineData("pledgeZeroDenominator", true)]
    [InlineData("expansionAboveOne", true)]
    [InlineData("expansionZeroDenominator", true)]
    [InlineData("expansionTag31", false)]
    [InlineData("expansionThreeItems", true)]
    [InlineData("pricesOneItem", false)]
    [InlineData("exUnitsAboveInt64", true)]
    [InlineData("exUnitsOneItem", false)]
    [InlineData("poolThresholdsFour", false)]
    [InlineData("poolThresholdsSix", false)]
    [InlineData("poolThresholdAboveOne", true)]
    [InlineData("drepThresholdsNine", false)]
    [InlineData("drepThresholdsEleven", false)]
    [InlineData("collateralAboveU16", true)]
    [InlineData("committeeSizeAboveU16", true)]
    public void UpdateVariantsOutsideTheConwayDomainAreRejected(string name, bool cslAccepts)
    {
        var expected = Manifest("updateVariants").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        Assert.Throws<FormatException>(() => ProtocolParamUpdate.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    [Theory]
    [InlineData("key12", true)]
    [InlineData("key13", true)]
    [InlineData("key14", true)]
    [InlineData("key15", false)]
    [InlineData("key34", false)]
    [InlineData("duplicate", false)]
    [InlineData("poolThresholdsFour", false)]
    [InlineData("drepThresholdsEleven", false)]
    [InlineData("pricesOneItem", false)]
    [InlineData("exUnitsOneItem", false)]
    public void ProposalBoundaryRejectsDisallowedUpdates(string name, bool cslAccepts)
    {
        var expected = Manifest("proposalUpdateVariants").GetProperty(name);
        Assert.Equal(cslAccepts, expected.GetProperty("csl").GetString() != "rejected");
        var bytes = expected.GetProperty("input").GetString().HexToByteArray();
        Assert.Throws<FormatException>(() => ProposalProcedure.FromBytes(bytes));
        Assert.Throws<FormatException>(() => TransactionBody.FromBytes(("a400800180020014d9010281" + expected.GetProperty("input").GetString()).HexToByteArray()));
    }

    [Fact]
    public void ProposalBoundaryKeepsSparseZero()
    {
        var expected = Manifest("proposalUpdateVariants").GetProperty("sparseZero");
        var decoded = ProposalProcedure.FromBytes(expected.GetProperty("input").GetString().HexToByteArray());
        Assert.Equal(expected.GetProperty("csl").GetString(), decoded.Value.ToBytes().ToStringHex());
        AssertProposal(expected.GetProperty("fields"), decoded.Value);
        Assert.Equal(new ProtocolParamUpdate { MinFeeA = 0 }, ((ParameterChangeAction)decoded.Value.Action).Update);
    }
}
