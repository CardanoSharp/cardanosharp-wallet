using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using System.Text.Json;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public class ScriptCodecTests
{
    private static JsonElement Scripts(string section) => PlutusDataCodecTests.Manifest("scripts").GetProperty(section);
    private static string Hex(byte[] bytes) => bytes.ToStringHex();

    [Fact]
    public void V3ReferenceAndWitnessKeepLanguage()
    {
        var expected = Scripts("plutusScripts")[2];
        var script = PlutusScript.FromCborBytes(Language.PlutusV3, expected.GetProperty("cbor").GetString().HexToByteArray());
        Assert.Equal(2, (int)script.Language);
        Assert.Equal(expected.GetProperty("hash").GetString(), script.Hash().ToString());

        var witnessSet = new TransactionWitnessSet { PlutusScripts = new[] { script } };
        Assert.Equal(expected.GetProperty("witnessSet").GetString(), Hex(witnessSet.ToBytes()));
        Assert.Equal(new ulong[] { 7 }, MapKeys(witnessSet.ToBytes()));
        var decodedWitness = Assert.Single(TransactionWitnessSet.FromBytes(witnessSet.ToBytes()).Value.PlutusScripts);
        Assert.Equal(Language.PlutusV3, decodedWitness.Language);
        Assert.Equal(script, decodedWitness);

        var reference = new ScriptRef(script);
        Assert.Equal(expected.GetProperty("refBytes").GetString(), Hex(reference.ToBytes()));
        var decodedReference = ScriptRef.FromBytes(reference.ToBytes());
        var plutus = Assert.IsType<PlutusScript>(decodedReference.Script);
        Assert.Equal(Language.PlutusV3, plutus.Language);
        Assert.Equal(script.Hash(), decodedReference.Script.Hash());
    }

    [Theory]
    [InlineData("pubkey", typeof(ScriptPubkey))]
    [InlineData("all", typeof(ScriptAll))]
    [InlineData("any", typeof(ScriptAny))]
    [InlineData("nOfK", typeof(ScriptNOfK))]
    [InlineData("timelockStart", typeof(TimelockStart))]
    [InlineData("timelockExpiry", typeof(TimelockExpiry))]
    [InlineData("nested", typeof(ScriptAll))]
    [InlineData("emptyAll", typeof(ScriptAll))]
    [InlineData("nOfKMax", typeof(ScriptNOfK))]
    [InlineData("slotMax", typeof(TimelockStart))]
    public void NativeScriptsMatchCslBytesHashesAndReferences(string name, Type variant)
    {
        var expected = Scripts("native").GetProperty(name);
        var bytes = expected.GetProperty("bytes").GetString();
        var decoded = NativeScript.FromBytes(bytes.HexToByteArray());
        Assert.IsType(variant, decoded);
        var fresh = Fresh(decoded);
        Assert.Equal(decoded, fresh);
        Assert.Equal(decoded.GetHashCode(), fresh.GetHashCode());
        Assert.Equal(bytes, Hex(fresh.ToBytes()));
        Assert.Equal(expected.GetProperty("hash").GetString(), fresh.Hash().ToString());
        Assert.Equal(expected.GetProperty("refBytes").GetString(), Hex(new ScriptRef(fresh).ToBytes()));
    }

    [Fact]
    public void NativeScriptsRoundtripSourcePort()
    {
        var expected = Scripts("native").GetProperty("native_scripts_roundtrip").GetProperty("bytes").GetString();
        Assert.StartsWith("818200581c", expected);
        var script = new ScriptPubkey(new Bytes(expected.Substring(10).HexToByteArray()));
        Assert.Equal(expected.Substring(2), Hex(script.ToBytes()));
        var set = new TransactionWitnessSet { NativeScripts = new NativeScript[] { script } };
        Assert.Equal("a101d90102" + expected, Hex(set.ToBytes()));
        Assert.Equal(set, TransactionWitnessSet.FromBytes(set.ToBytes()).Value);
    }

    [Theory]
    [InlineData("pubkeyIndefinite", true)]
    [InlineData("allIndefiniteList", true)]
    [InlineData("startUInt32", true)]
    [InlineData("startNonMinimal", true)]
    [InlineData("allTaggedList", false)]
    [InlineData("pubkeyThreeItems", false)]
    [InlineData("nOfKAboveInt64", false)]
    [InlineData("nOfKBelowInt64", false)]
    [InlineData("pubkeyShortHash", false)]
    [InlineData("unknownType", false)]
    [InlineData("startNegative", false)]
    [InlineData("notArray", false)]
    public void NativeScriptsKeepTheirBytesAndHashThemLikeTheLedger(string name, bool accepted)
    {
        var expected = Scripts("nativeVariants").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        if (!accepted)
        {
            Assert.Throws<FormatException>(() => NativeScript.FromBytes(input.HexToByteArray()));
            return;
        }
        var decoded = NativeScript.FromBytes(input.HexToByteArray());
        Assert.Equal(input, Hex(decoded.ToBytes()));
        Assert.Equal(expected.GetProperty("csl").GetString(), Hex(Fresh(decoded).ToBytes()));
        Assert.Equal(expected.GetProperty("hash").GetString(), Fresh(decoded).Hash().ToString());
        var originalHash = new Bytes(Utilities.HashUtility.Blake2b224(new byte[] { 0 }.Concat(input.HexToByteArray()).ToArray()));
        Assert.Equal(originalHash, decoded.Hash());
        Assert.Equal(input == expected.GetProperty("csl").GetString(), decoded.Hash() == Fresh(decoded).Hash());
    }

    [Fact]
    public void CslAcceptsNativeShapesOutsideTheLedgerGrammar()
    {
        var variants = Scripts("nativeVariants");
        Assert.NotEqual("rejected", variants.GetProperty("allTaggedList").GetProperty("csl").GetString());
        Assert.NotEqual("rejected", variants.GetProperty("pubkeyThreeItems").GetProperty("csl").GetString());
    }

    [Theory]
    [InlineData("nOfKAboveUInt32", 4294967296L)]
    [InlineData("nOfKNegative", -1L)]
    [InlineData("nOfKInt64Max", long.MaxValue)]
    [InlineData("nOfKInt64Min", long.MinValue)]
    public void ThresholdsCoverTheLedgerInt64RangeThatCslRejects(string name, long n)
    {
        var expected = Scripts("nativeVariants").GetProperty(name);
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        var input = expected.GetProperty("input").GetString();
        var decoded = Assert.IsType<ScriptNOfK>(NativeScript.FromBytes(input.HexToByteArray()));
        Assert.Equal(n, decoded.N);
        Assert.Empty(decoded.Scripts);
        Assert.Equal(input, Hex(decoded.ToBytes()));
        Assert.Equal(input, Hex(new ScriptNOfK(n, Array.Empty<NativeScript>()).ToBytes()));
    }

    [Fact]
    public void PlutusScriptsNeedALanguageAndHashUnderItsNamespace()
    {
        var all = Scripts("plutusScripts").EnumerateArray().ToArray();
        foreach (var language in new[] { Language.PlutusV1, Language.PlutusV2, Language.PlutusV3 })
        {
            var expected = all[(int)language];
            Assert.Equal((int)language, expected.GetProperty("language").GetInt32());
            var raw = PlutusScript.FromRawBytes(language, expected.GetProperty("bytes").GetString().HexToByteArray());
            var wrapped = PlutusScript.FromCborBytes(language, expected.GetProperty("cbor").GetString().HexToByteArray());
            Assert.Equal(raw, wrapped);
            Assert.Equal(expected.GetProperty("cbor").GetString(), Hex(raw.ToCborBytes()));
            Assert.Equal(expected.GetProperty("hash").GetString(), raw.Hash().ToString());
            Assert.Equal(expected.GetProperty("refBytes").GetString(), Hex(new ScriptRef(raw).ToBytes()));
            Assert.Equal(expected.GetProperty("witnessSet").GetString(), Hex(new TransactionWitnessSet { PlutusScripts = new[] { raw } }.ToBytes()));
        }
        Assert.NotEqual(PlutusScript.FromRawBytes(Language.PlutusV1, new byte[] { 1 }), PlutusScript.FromRawBytes(Language.PlutusV2, new byte[] { 1 }));
        Assert.Throws<ArgumentException>(() => PlutusScript.FromRawBytes((Language)3, new byte[] { 1 }));
        Assert.Throws<ArgumentException>(() => PlutusScript.FromCborBytes((Language)(-1), "4101".HexToByteArray()));
        Assert.Throws<ArgumentNullException>(() => PlutusScript.FromRawBytes(Language.PlutusV1, null!));
        foreach (var malformed in new[] { "", "01", "4101" + "00", "6161" })
            Assert.Throws<FormatException>(() => PlutusScript.FromCborBytes(Language.PlutusV1, malformed.HexToByteArray()));
    }

    [Fact]
    public void PlutusScriptVersionAndHashSourcePorts()
    {
        var version = Scripts("sourcePorts").GetProperty("test_plutus_script_version");
        var languages = new[] { Language.PlutusV1, Language.PlutusV2, Language.PlutusV3 };
        for (var i = 0; i < 3; i++)
        {
            var script = PlutusScript.FromCborBytes(languages[i], version.GetProperty("input").GetString().HexToByteArray());
            Assert.Equal(version.GetProperty("versions")[i].GetString(), script.Bytes.ToString());
            Assert.Equal(languages[i], script.Language);
        }

        var hash = Scripts("sourcePorts").GetProperty("test_plutus_script_hash");
        var cbor = hash.GetProperty("cbor").GetString().HexToByteArray();
        Assert.Equal(hash.GetProperty("addressHash").GetString(), PlutusScript.FromCborBytes(Language.PlutusV1, cbor).Hash().ToString());
        Assert.Equal(hash.GetProperty("v2Hash").GetString(), PlutusScript.FromCborBytes(Language.PlutusV2, cbor).Hash().ToString());
    }

    [Fact]
    public void ScriptRefRoundtripSourcePort()
    {
        var expected = Scripts("sourcePorts").GetProperty("test_script_ref_roundtrip");
        var native = new ScriptRef(new TimelockStart(123456));
        Assert.Equal(expected.GetProperty("timelockStart").GetString(), Hex(native.ToBytes()));
        Assert.Equal(native, ScriptRef.FromBytes(native.ToBytes()));
        var languages = new[] { Language.PlutusV1, Language.PlutusV2, Language.PlutusV3 };
        for (var i = 0; i < 3; i++)
        {
            var reference = new ScriptRef(PlutusScript.FromCborBytes(languages[i], "4e4d01000033222220051200120011".HexToByteArray()));
            Assert.Equal(expected.GetProperty("plutus")[i].GetString(), Hex(reference.ToBytes()));
            Assert.Equal(reference, ScriptRef.FromBytes(reference.ToBytes()));
        }
    }

    [Theory]
    [InlineData("tx_output_deser_post_alonzo_with_plutus_script_and_datum")]
    [InlineData("tx_output_deser_post_alonzo_with_native_script_and_data_hash")]
    public void OutputsWithScriptReferencesSourcePorts(string name)
    {
        var expected = Scripts("sourcePorts").GetProperty(name);
        var withRef = expected.GetProperty("withRef").GetString();
        var decoded = ImportOutput(withRef);
        Assert.Equal(withRef, Hex(decoded.ToBytes()));
        var value = decoded.Value;
        var fresh = new TransactionOutput(value.Address, value.Amount, value.DatumHash,
            value.InlineDatum == null ? null : Rebuild(value.InlineDatum), new ScriptRef(FreshScript(value.ScriptRef!.Script)));
        Assert.Equal(withRef, Hex(fresh.ToRaw().ToBytes()));
        Assert.Equal(expected.GetProperty("address").GetString(), value.Address.ToString());
    }

    [Fact]
    public void UtxoJsonRoundTripKeepsAV3ReferenceScriptSourcePort()
    {
        var expected = Scripts("sourcePorts").GetProperty("utxo_json_round_trip_keeps_a_v3_reference_script");
        var output = ImportOutput(expected.GetProperty("output").GetString());
        var script = Assert.IsType<PlutusScript>(output.Value.ScriptRef!.Script);
        Assert.Equal(2, expected.GetProperty("language").GetInt32());
        Assert.Equal(Language.PlutusV3, script.Language);
        Assert.Equal(expected.GetProperty("hash").GetString(), script.Hash().ToString());
        Assert.Equal(expected.GetProperty("hash").GetString(), output.Value.ScriptRef.Hash().ToString());
    }

    [Theory]
    [InlineData("nativeIndefinite", true)]
    [InlineData("v3Indefinite", true)]
    [InlineData("v1Canonical", true)]
    [InlineData("trailing", false)]
    [InlineData("plutusType4", false)]
    [InlineData("threeItems", false)]
    [InlineData("oneItem", false)]
    [InlineData("plutusNotBytes", false)]
    [InlineData("nativeAsBytes", false)]
    [InlineData("notTag24", false)]
    public void ScriptReferencesKeepTheirBytesVerbatim(string name, bool accepted)
    {
        var expected = Scripts("scriptRefs").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        if (!accepted)
        {
            Assert.Throws<FormatException>(() => ScriptRef.FromBytes(input.HexToByteArray()));
            return;
        }
        var reference = ScriptRef.FromBytes(input.HexToByteArray());
        Assert.Equal(input, Hex(reference.ToBytes()));
        Assert.Equal(expected.GetProperty("csl").GetString(), Hex(new ScriptRef(FreshScript(reference.Script)).ToBytes()));
        Assert.Equal(expected.GetProperty("native").GetBoolean(), reference.Script is NativeScript);
        if (reference.Script is PlutusScript plutus) Assert.Equal(expected.GetProperty("language").GetInt32(), (int)plutus.Language);
    }

    [Fact]
    public void CslTruncatesTrailingBytesInsideAScriptReference()
    {
        var trailing = Scripts("scriptRefs").GetProperty("trailing");
        Assert.Equal(Scripts("plutusScripts")[2].GetProperty("refBytes").GetString(), trailing.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => ImportOutput("a200581d60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc011a001e848003" + trailing.GetProperty("input").GetString()));
    }

    [Fact]
    public void WitnessScriptsSplitByLanguageInCslKeyOrder()
    {
        var expected = Scripts("witnessScripts");
        var v1 = PlutusScript.FromCborBytes(Language.PlutusV1, "4e4d01000033222220051200120011".HexToByteArray());
        var set = new TransactionWitnessSet
        {
            NativeScripts = new NativeScript[] { new ScriptPubkey(new Bytes(Scripts("native").GetProperty("pubkey").GetProperty("bytes").GetString().Substring(8).HexToByteArray())), new TimelockStart(10) },
            PlutusScripts = new[] { Language.PlutusV3, Language.PlutusV1, Language.PlutusV2 }.Select(x => PlutusScript.FromRawBytes(x, v1.Bytes.ToArray())).ToArray()
        };
        Assert.Equal(expected.GetString(), Hex(set.ToBytes()));
        Assert.Equal(new ulong[] { 1, 3, 6, 7 }, MapKeys(set.ToBytes()));
        var decoded = TransactionWitnessSet.FromBytes(set.ToBytes());
        Assert.Equal(new[] { Language.PlutusV1, Language.PlutusV2, Language.PlutusV3 }, decoded.Value.PlutusScripts!.Select(x => x.Language));
    }

    [Fact]
    public void ConstructedPlutusScriptsAreOrderedByLanguageLikeDecodedOnes()
    {
        var v1 = PlutusScript.FromRawBytes(Language.PlutusV1, new byte[] { 1 });
        var v3 = PlutusScript.FromRawBytes(Language.PlutusV3, new byte[] { 2 });
        var v1Again = PlutusScript.FromRawBytes(Language.PlutusV1, new byte[] { 3 });
        var built = new TransactionWitnessSet { PlutusScripts = new[] { v3, v1, v1Again } };
        Assert.Equal(new[] { v1, v1Again, v3 }, built.PlutusScripts);
        var decoded = TransactionWitnessSet.FromBytes(built.ToBytes());
        Assert.Equal(built.ToBytes(), decoded.ToBytes());
        Assert.Equal(built, decoded.Value);
        Assert.Equal(built.GetHashCode(), decoded.Value.GetHashCode());
    }

    [Theory]
    [InlineData("nativeUntagged", 2, true)]
    [InlineData("nativeEmptyTagged", 0, true)]
    [InlineData("nativeEmptyUntagged", 0, true)]
    [InlineData("nativeDuplicate", 2, false)]
    [InlineData("v1Untagged", 2, true)]
    [InlineData("v1EmptyTagged", 0, true)]
    [InlineData("v2Duplicate", 2, false)]
    [InlineData("v3Indefinite", 1, true)]
    [InlineData("v3ThenV1", 2, true)]
    public void WitnessScriptFieldsAcceptAnyListAndDropLaterDuplicates(string name, int count, bool cslMatches)
    {
        var expected = Scripts("witnessFields").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = TransactionWitnessSet.FromBytes(input.HexToByteArray());
        Assert.Equal(input, Hex(decoded.ToBytes()));
        Assert.Equal(count, (decoded.Value.NativeScripts?.Count ?? 0) + (decoded.Value.PlutusScripts?.Count ?? 0));
        Assert.Equal(cslMatches, expected.GetProperty("csl").GetString() == Hex(decoded.Value.ToBytes()));
    }

    [Theory]
    [InlineData("datumsUntagged", new[] { "01", "9f02ff" })]
    [InlineData("datumsEmptyTagged", new string[0])]
    [InlineData("datumsEmptyUntagged", new string[0])]
    [InlineData("datumsDuplicate", new[] { "01", "02" })]
    [InlineData("datumsSameValueOtherEncoding", new[] { "01", "1801" })]
    public void WitnessDatumsKeepTheirFieldBytesAndDropLaterDuplicates(string name, string[] datums)
    {
        var expected = Scripts("witnessFields").GetProperty(name);
        var input = expected.GetProperty("input").GetString();
        var decoded = TransactionWitnessSet.FromBytes(input.HexToByteArray());
        Assert.Equal(datums, decoded.Value.PlutusData!.Select(x => Hex(x.ToBytes())));
        Assert.Equal(input, Hex(decoded.Value.ToBytes()));
        Assert.Equal(input, Hex((decoded.Value with { VKeyWitnesses = null }).ToBytes()));

        var replaced = decoded.Value with { PlutusData = decoded.Value.PlutusData };
        var fresh = datums.Length == 0 ? "a0" : "a104d901029f" + string.Concat(datums) + "ff";
        Assert.Equal(fresh, Hex(replaced.ToBytes()));
    }

    [Fact]
    public void WitnessDatumsUseCslListEncodingWhenFresh()
    {
        var lists = PlutusDataCodecTests.Manifest("plutusData").GetProperty("lists");
        var one = new TransactionWitnessSet { PlutusData = new[] { PlutusData.Integer(1) } };
        Assert.Equal(lists.GetProperty("cliWitnessSet").GetString(), Hex(one.ToBytes()));

        var datum = PlutusData.FromBytes(lists.GetProperty("cliDatum").GetProperty("input").GetString().HexToByteArray());
        var cli = new TransactionWitnessSet { PlutusData = new[] { datum } };
        Assert.Equal(lists.GetProperty("cliDatumWitnessSet").GetString(), Hex(cli.ToBytes()));
        var decoded = TransactionWitnessSet.FromBytes(cli.ToBytes());
        Assert.Equal(datum, Assert.Single(decoded.Value.PlutusData!));
        Assert.Equal(lists.GetProperty("cliDatum").GetProperty("hash").GetString(), decoded.Value.PlutusData![0].Hash().ToString());
    }

    [Theory]
    [InlineData("nativeTag259")]
    [InlineData("v3Tag259")]
    [InlineData("v3NotBytes")]
    [InlineData("datumsTag259")]
    public void WitnessFieldsWithOtherTagsOrItemsAreRejectedLikeCsl(string name)
    {
        var expected = Scripts("witnessFields").GetProperty(name);
        Assert.Equal("rejected", expected.GetProperty("csl").GetString());
        Assert.Throws<FormatException>(() => TransactionWitnessSet.FromBytes(expected.GetProperty("input").GetString().HexToByteArray()));
    }

    private static KeepRaw<TransactionOutput> ImportOutput(string hex) =>
        TransactionBody.FromBytes(("a300800181" + hex + "0200").HexToByteArray()).Value.Outputs[0];

    private static PlutusData Rebuild(PlutusData data) => PlutusDataCodecTests.Rebuild(data);

    private static Script FreshScript(Script script) => script is NativeScript native ? Fresh(native) : script;

    internal static NativeScript Fresh(NativeScript script) => script switch
    {
        ScriptPubkey x => new ScriptPubkey(x.KeyHash),
        ScriptAll x => new ScriptAll(x.Scripts.Select(Fresh)),
        ScriptAny x => new ScriptAny(x.Scripts.Select(Fresh)),
        ScriptNOfK x => new ScriptNOfK(x.N, x.Scripts.Select(Fresh)),
        TimelockStart x => new TimelockStart(x.Slot),
        TimelockExpiry x => new TimelockExpiry(x.Slot),
        _ => throw new ArgumentException("Unknown native script.")
    };

    internal static ulong[] MapKeys(byte[] map)
    {
        var reader = new CborReader(map, CborConformanceMode.Lax);
        var keys = new List<ulong>();
        reader.ReadStartMap();
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            keys.Add(reader.ReadUInt64());
            reader.SkipValue();
        }
        return keys.ToArray();
    }
}
