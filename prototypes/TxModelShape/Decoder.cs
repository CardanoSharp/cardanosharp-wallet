using System.Formats.Cbor;
using System.Numerics;

namespace TxModelShape;

// Rough decoder over System.Formats.Cbor (ADR 0002). Lax mode so non-canonical chain bytes
// still read; KeepRaw captures each hashed item's exact bytes with ReadEncodedValue.
public static class Decoder
{
    static CborReader Sub(ReadOnlyMemory<byte> raw) => new(raw, CborConformanceMode.Lax, allowMultipleRootLevelValues: false);

    static KeepRaw<T> Raw<T>(CborReader r, Func<CborReader, T> read)
    {
        var raw = r.ReadEncodedValue();
        return new KeepRaw<T>(read(Sub(raw)), raw);
    }

    static void SkipSetTag(CborReader r)
    {
        if (r.PeekState() == CborReaderState.Tag && r.PeekTag() == (CborTag)258) r.ReadTag();
    }

    static List<T> Array<T>(CborReader r, Func<CborReader, T> item)
    {
        SkipSetTag(r);
        var list = new List<T>();
        r.ReadStartArray();
        while (r.PeekState() != CborReaderState.EndArray) list.Add(item(r));
        r.ReadEndArray();
        return list;
    }

    static Dictionary<K, V> Map<K, V>(CborReader r, Func<CborReader, K> key, Func<CborReader, V> value) where K : notnull
    {
        var map = new Dictionary<K, V>();
        r.ReadStartMap();
        while (r.PeekState() != CborReaderState.EndMap) { var k = key(r); map.Add(k, value(r)); }
        r.ReadEndMap();
        return map;
    }

    static Bytes B(CborReader r) => new(r.ReadByteString());
    static uint U32(CborReader r) => checked((uint)r.ReadUInt64());
    static bool Null(CborReader r) { if (r.PeekState() == CborReaderState.Null) { r.ReadNull(); return true; } return false; }
    static T? Nullable<T>(CborReader r, Func<CborReader, T> read) where T : class => Null(r) ? null : read(r);
    static Bytes? NullableBytes(CborReader r) => Null(r) ? null : B(r);

    public static Transaction Transaction(ReadOnlyMemory<byte> cbor)
    {
        var r = Sub(cbor);
        r.ReadStartArray();
        var body = Raw(r, Body);
        var wits = Raw(r, WitnessSet);
        bool isValid = true;
        if (r.PeekState() == CborReaderState.Boolean) isValid = r.ReadBoolean();   // Alonzo+; Mary-era txs have 3 items
        var aux = Null(r) ? null : Raw(r, Aux);
        r.ReadEndArray();
        return new Transaction(body, wits, isValid, aux);
    }

    public static TransactionBody Body(CborReader r)
    {
        var b = new TransactionBody();
        r.ReadStartMap();
        while (r.PeekState() != CborReaderState.EndMap)
        {
            var key = r.ReadUInt64();
            b = key switch
            {
                0 => b with { Inputs = Array(r, Input) },
                1 => b with { Outputs = Array(r, Output) },
                2 => b with { Fee = r.ReadUInt64() },
                3 => b with { Ttl = r.ReadUInt64() },
                4 => b with { Certificates = Array(r, Certificate) },
                5 => b with { Withdrawals = Map(r, x => new RewardAccount(B(x)), x => x.ReadUInt64()) },
                6 => b with { Update = new Bytes(r.ReadEncodedValue().Span) },
                7 => b with { AuxiliaryDataHash = B(r) },
                8 => b with { ValidityIntervalStart = r.ReadUInt64() },
                9 => b with { Mint = MultiAsset(r, x => x.ReadInt64()) },
                11 => b with { ScriptDataHash = B(r) },
                13 => b with { Collateral = Array(r, Input) },
                14 => b with { RequiredSigners = Array(r, B) },
                15 => b with { NetworkId = (byte)r.ReadUInt64() },
                16 => b with { CollateralReturn = Output(r) },
                17 => b with { TotalCollateral = r.ReadUInt64() },
                18 => b with { ReferenceInputs = Array(r, Input) },
                19 => b with { VotingProcedures = VotingProcedures(r) },
                20 => b with { ProposalProcedures = Array(r, Proposal) },
                21 => b with { CurrentTreasuryValue = r.ReadUInt64() },
                22 => b with { Donation = r.ReadUInt64() },
                _ => throw new NotSupportedException($"body key {key}"),
            };
        }
        r.ReadEndMap();
        return b;
    }

    static TransactionInput Input(CborReader r)
    {
        r.ReadStartArray(); var id = B(r); var ix = U32(r); r.ReadEndArray();
        return new(id, ix);
    }

    static TransactionOutput Output(CborReader r)
    {
        if (r.PeekState() == CborReaderState.StartArray)   // legacy [address, value, ? datum_hash]
        {
            r.ReadStartArray();
            var addr = B(r); var val = ReadValue(r);
            DatumOption? d = r.PeekState() == CborReaderState.EndArray ? null : new DatumOption.Hash(B(r));
            r.ReadEndArray();
            return new(addr, val) { Datum = d };
        }
        Bytes a = default; Value v = new(0); DatumOption? datum = null; KeepRaw<Script>? sref = null;
        r.ReadStartMap();
        while (r.PeekState() != CborReaderState.EndMap)
        {
            switch (r.ReadUInt64())
            {
                case 0: a = B(r); break;
                case 1: v = ReadValue(r); break;
                case 2:
                    r.ReadStartArray();
                    datum = r.ReadUInt64() == 0 ? new DatumOption.Hash(B(r)) : new DatumOption.Inline(InlineDatum(r));
                    r.ReadEndArray(); break;
                case 3:
                    r.ReadTag();   // #6.24
                    var inner = r.ReadByteString();
                    sref = new KeepRaw<Script>(ScriptRefBody(Sub(inner)), inner); break;
            }
        }
        r.ReadEndMap();
        return new(a, v) { Datum = datum, ScriptRef = sref };
    }

    static KeepRaw<PlutusData> InlineDatum(CborReader r)
    {
        r.ReadTag();   // #6.24 bytes .cbor plutus_data
        var inner = r.ReadByteString();
        return new KeepRaw<PlutusData>(PlutusData(Sub(inner)), inner);
    }

    static Script ScriptRefBody(CborReader r)
    {
        r.ReadStartArray();
        var kind = r.ReadUInt64();
        Script s = kind == 0 ? new Script.Native(Raw(r, NativeScript)) : new Script.Plutus((PlutusLanguage)(kind - 1), B(r));
        r.ReadEndArray();
        return s;
    }

    static Value ReadValue(CborReader r)
    {
        if (r.PeekState() == CborReaderState.UnsignedInteger) return new(r.ReadUInt64());
        r.ReadStartArray(); var coin = r.ReadUInt64(); var ma = MultiAsset(r, x => x.ReadUInt64()); r.ReadEndArray();
        return new(coin, ma);
    }

    static MultiAsset<T> MultiAsset<T>(CborReader r, Func<CborReader, T> qty) =>
        new(Map(r, B, x => (IReadOnlyDictionary<Bytes, T>)Map(x, B, qty)));

    static Credential Credential(CborReader r)
    {
        r.ReadStartArray(); var t = r.ReadUInt64(); var h = B(r); r.ReadEndArray();
        return t == 0 ? new Credential.KeyHash(h) : new Credential.ScriptHash(h);
    }

    static DRep DRep(CborReader r)
    {
        r.ReadStartArray();
        DRep d = r.ReadUInt64() switch
        {
            0 => new DRep.KeyHash(B(r)),
            1 => new DRep.ScriptHash(B(r)),
            2 => new DRep.AlwaysAbstain(),
            3 => new DRep.AlwaysNoConfidence(),
            var t => throw new NotSupportedException($"drep {t}"),
        };
        r.ReadEndArray();
        return d;
    }

    static Anchor Anchor(CborReader r)
    {
        r.ReadStartArray(); var url = r.ReadTextString(); var h = B(r); r.ReadEndArray();
        return new(url, h);
    }

    static UnitInterval Interval(CborReader r)
    {
        r.ReadTag(); r.ReadStartArray(); var n = r.ReadUInt64(); var d = r.ReadUInt64(); r.ReadEndArray();
        return new(n, d);
    }

    static Certificate Certificate(CborReader r)
    {
        r.ReadStartArray();
        var tag = r.ReadUInt64();
        Certificate c = tag switch
        {
            0 => new Certificate.StakeRegistration(Credential(r)),
            1 => new Certificate.StakeDeregistration(Credential(r)),
            2 => new Certificate.StakeDelegation(Credential(r), B(r)),
            3 => new Certificate.PoolRegistration(PoolParams(r)),
            4 => new Certificate.PoolRetirement(B(r), r.ReadUInt64()),
            7 => new Certificate.RegCert(Credential(r), r.ReadUInt64()),
            8 => new Certificate.UnregCert(Credential(r), r.ReadUInt64()),
            9 => new Certificate.VoteDelegation(Credential(r), DRep(r)),
            10 => new Certificate.StakeVoteDelegation(Credential(r), B(r), DRep(r)),
            11 => new Certificate.StakeRegDelegation(Credential(r), B(r), r.ReadUInt64()),
            12 => new Certificate.VoteRegDelegation(Credential(r), DRep(r), r.ReadUInt64()),
            13 => new Certificate.StakeVoteRegDelegation(Credential(r), B(r), DRep(r), r.ReadUInt64()),
            14 => new Certificate.AuthCommitteeHot(Credential(r), Credential(r)),
            15 => new Certificate.ResignCommitteeCold(Credential(r), Nullable(r, Anchor)),
            16 => new Certificate.RegDRep(Credential(r), r.ReadUInt64(), Nullable(r, Anchor)),
            17 => new Certificate.UnregDRep(Credential(r), r.ReadUInt64()),
            18 => new Certificate.UpdateDRep(Credential(r), Nullable(r, Anchor)),
            _ => throw new NotSupportedException($"certificate tag {tag} (5 genesis / 6 MIR are rejected in Conway)"),
        };
        r.ReadEndArray();
        return c;
    }

    static PoolParams PoolParams(CborReader r) => new(
        B(r), B(r), r.ReadUInt64(), r.ReadUInt64(), Interval(r), new RewardAccount(B(r)),
        Array(r, B), new Bytes(r.ReadEncodedValue().Span), Nullable(r, Anchor));

    static VotingProcedures VotingProcedures(CborReader r) => new(Map(r, Voter,
        x => (IReadOnlyDictionary<GovActionId, VotingProcedure>)Map(x, GovActionId, VotingProcedure)));

    static Voter Voter(CborReader r)
    {
        r.ReadStartArray();
        var t = r.ReadUInt64(); var h = B(r);
        r.ReadEndArray();
        return t switch
        {
            0 => new Voter.CommitteeHotKey(h), 1 => new Voter.CommitteeHotScript(h),
            2 => new Voter.DRepKey(h), 3 => new Voter.DRepScript(h), 4 => new Voter.StakePool(h),
            _ => throw new NotSupportedException($"voter {t}"),
        };
    }

    static GovActionId GovActionId(CborReader r)
    {
        r.ReadStartArray(); var id = B(r); var ix = U32(r); r.ReadEndArray();
        return new(id, ix);
    }

    static GovActionId? PrevId(CborReader r) => Null(r) ? null : GovActionId(r);

    static VotingProcedure VotingProcedure(CborReader r)
    {
        r.ReadStartArray(); var v = (Vote)r.ReadUInt64(); var a = Nullable(r, Anchor); r.ReadEndArray();
        return new(v, a);
    }

    static ProposalProcedure Proposal(CborReader r)
    {
        r.ReadStartArray();
        var p = new ProposalProcedure(r.ReadUInt64(), new RewardAccount(B(r)), GovAction(r), Anchor(r));
        r.ReadEndArray();
        return p;
    }

    static GovAction GovAction(CborReader r)
    {
        r.ReadStartArray();
        var t = r.ReadUInt64();
        GovAction a = t switch
        {
            0 => new GovAction.ParameterChange(PrevId(r), new Bytes(r.ReadEncodedValue().Span), NullableBytes(r)),
            1 => HardFork(r),
            2 => new GovAction.TreasuryWithdrawals(Map(r, x => new RewardAccount(B(x)), x => x.ReadUInt64()), NullableBytes(r)),
            3 => new GovAction.NoConfidence(PrevId(r)),
            4 => new GovAction.UpdateCommittee(PrevId(r), Array(r, Credential), Map(r, Credential, x => x.ReadUInt64()), Interval(r)),
            5 => Constitution(r),
            6 => new GovAction.Info(),
            _ => throw new NotSupportedException($"gov action {t}"),
        };
        r.ReadEndArray();
        return a;
    }

    static GovAction HardFork(CborReader r)
    {
        var prev = PrevId(r);
        r.ReadStartArray(); var maj = U32(r); var min = U32(r); r.ReadEndArray();
        return new GovAction.HardForkInitiation(prev, maj, min);
    }

    static GovAction Constitution(CborReader r)
    {
        var prev = PrevId(r);
        r.ReadStartArray(); var anchor = Anchor(r); var sh = NullableBytes(r); r.ReadEndArray();
        return new GovAction.NewConstitution(prev, anchor, sh);
    }

    public static TransactionWitnessSet WitnessSet(CborReader r)
    {
        var w = new TransactionWitnessSet();
        r.ReadStartMap();
        while (r.PeekState() != CborReaderState.EndMap)
        {
            var key = r.ReadUInt64();
            w = key switch
            {
                0 => w with { VKeyWitnesses = Array(r, x => { x.ReadStartArray(); var v = new VKeyWitness(B(x), B(x)); x.ReadEndArray(); return v; }) },
                1 => w with { NativeScripts = Array(r, x => Raw(x, NativeScript)) },
                2 => w with { BootstrapWitnesses = Array(r, x => { x.ReadStartArray(); var v = new BootstrapWitness(B(x), B(x), B(x), B(x)); x.ReadEndArray(); return v; }) },
                3 => w with { PlutusV1Scripts = Array(r, B) },
                4 => w with { PlutusData = Array(r, x => Raw(x, PlutusData)) },
                5 => w with { Redeemers = Raw(r, Redeemers) },
                6 => w with { PlutusV2Scripts = Array(r, B) },
                7 => w with { PlutusV3Scripts = Array(r, B) },
                _ => throw new NotSupportedException($"witness key {key}"),
            };
        }
        r.ReadEndMap();
        return w;
    }

    static Redeemers Redeemers(CborReader r)
    {
        var entries = new Dictionary<RedeemerKey, RedeemerValue>();
        if (r.PeekState() == CborReaderState.StartArray)   // legacy [ [tag, index, data, ex_units] ]
        {
            r.ReadStartArray();
            while (r.PeekState() != CborReaderState.EndArray)
            {
                r.ReadStartArray();
                var key = new RedeemerKey((RedeemerTag)r.ReadUInt64(), U32(r));
                entries.Add(key, new RedeemerValue(Raw(r, PlutusData), ExUnits(r)));
                r.ReadEndArray();
            }
            r.ReadEndArray();
            return new(entries, decodedFromArray: true);
        }
        r.ReadStartMap();   // Conway { [tag, index] => [data, ex_units] }
        while (r.PeekState() != CborReaderState.EndMap)
        {
            r.ReadStartArray(); var key = new RedeemerKey((RedeemerTag)r.ReadUInt64(), U32(r)); r.ReadEndArray();
            r.ReadStartArray(); var val = new RedeemerValue(Raw(r, PlutusData), ExUnits(r)); r.ReadEndArray();
            entries.Add(key, val);
        }
        r.ReadEndMap();
        return new(entries);
    }

    static ExUnits ExUnits(CborReader r)
    {
        r.ReadStartArray(); var e = new ExUnits(r.ReadUInt64(), r.ReadUInt64()); r.ReadEndArray();
        return e;
    }

    public static PlutusData PlutusData(CborReader r)
    {
        switch (r.PeekState())
        {
            case CborReaderState.Tag:
                var tag = (ulong)r.PeekTag();
                if (tag is 2 or 3) return new PlutusData.Integer(r.ReadBigInteger());
                r.ReadTag();
                if (tag is >= 121 and <= 127) return new PlutusData.Constr(tag - 121, Array(r, PlutusData));
                if (tag is >= 1280 and <= 1400) return new PlutusData.Constr(tag - 1280 + 7, Array(r, PlutusData));
                if (tag == 102)
                {
                    r.ReadStartArray(); var alt = r.ReadUInt64(); var fields = Array(r, PlutusData); r.ReadEndArray();
                    return new PlutusData.Constr(alt, fields);
                }
                throw new NotSupportedException($"plutus data tag {tag}");
            case CborReaderState.StartMap:
                var entries = new List<KeyValuePair<PlutusData, PlutusData>>();
                r.ReadStartMap();
                while (r.PeekState() != CborReaderState.EndMap) entries.Add(new(PlutusData(r), PlutusData(r)));
                r.ReadEndMap();
                return new PlutusData.Map(entries);
            case CborReaderState.StartArray:
                return new PlutusData.List(Array(r, PlutusData));
            case CborReaderState.UnsignedInteger:
                return new PlutusData.Integer(new BigInteger(r.ReadUInt64()));
            case CborReaderState.NegativeInteger:
                return new PlutusData.Integer(-1 - new BigInteger(r.ReadCborNegativeIntegerRepresentation()));
            default:
                return new PlutusData.ByteString(B(r));   // handles definite and chunked
        }
    }

    public static NativeScript NativeScript(CborReader r)
    {
        r.ReadStartArray();
        var t = r.ReadUInt64();
        NativeScript s = t switch
        {
            0 => new NativeScript.PubKey(B(r)),
            1 => new NativeScript.All(Array(r, NativeScript)),
            2 => new NativeScript.Any(Array(r, NativeScript)),
            3 => new NativeScript.NOfK(U32(r), Array(r, NativeScript)),
            4 => new NativeScript.InvalidBefore(r.ReadUInt64()),
            5 => new NativeScript.InvalidHereafter(r.ReadUInt64()),
            _ => throw new NotSupportedException($"native script {t}"),
        };
        r.ReadEndArray();
        return s;
    }

    static AuxiliaryData Aux(CborReader r)
    {
        static Dictionary<ulong, Bytes> Meta(CborReader x) => Map(x, y => y.ReadUInt64(), y => new Bytes(y.ReadEncodedValue().Span));
        switch (r.PeekState())
        {
            case CborReaderState.StartMap:
                return new(Meta(r), null, null, null, null, "shelley map");
            case CborReaderState.StartArray:
                r.ReadStartArray();
                var md = Meta(r); var ns = Array(r, x => Raw(x, NativeScript));
                r.ReadEndArray();
                return new(md, ns, null, null, null, "allegra array");
            default:
                r.ReadTag();   // #6.259
                Dictionary<ulong, Bytes>? m = null; List<KeepRaw<NativeScript>>? n = null; List<Bytes>? v1 = null, v2 = null, v3 = null;
                r.ReadStartMap();
                while (r.PeekState() != CborReaderState.EndMap)
                {
                    switch (r.ReadUInt64())
                    {
                        case 0: m = Meta(r); break;
                        case 1: n = Array(r, x => Raw(x, NativeScript)); break;
                        case 2: v1 = Array(r, B); break;
                        case 3: v2 = Array(r, B); break;
                        case 4: v3 = Array(r, B); break;
                    }
                }
                r.ReadEndMap();
                return new(m, n, v1, v2, v3, "alonzo #6.259 map");
        }
    }
}
