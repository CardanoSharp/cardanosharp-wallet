using System.Numerics;

namespace TxModelShape;

// PROTOTYPE of the v6 model. Shape follows CSL (names from the Conway CDDL), immutability and
// KeepRaw placement follow ADR 0001 / Pallas. Everything is an immutable record; collections
// are IReadOnlyList / IReadOnlyDictionary; editing goes through ToBuilder().

public sealed record Transaction(
    KeepRaw<TransactionBody> Body,
    KeepRaw<TransactionWitnessSet> WitnessSet,
    bool IsValid,
    KeepRaw<AuxiliaryData>? AuxiliaryData)
{
    // The tx id is the hash of the body's original bytes when it was decoded.
    public Bytes Id => Hash.Blake2b256(Body.GetBytes(Encoder.EncodeBody).Span);
}

// transaction_body keys 0..22 (6 = update is pre-Conway only, kept so older eras still decode).
public sealed record TransactionBody
{
    public IReadOnlyList<TransactionInput> Inputs { get; init; } = [];                 // 0
    public IReadOnlyList<TransactionOutput> Outputs { get; init; } = [];               // 1
    public ulong Fee { get; init; }                                                    // 2
    public ulong? Ttl { get; init; }                                                   // 3 (optional; v5 throws when absent)
    public IReadOnlyList<Certificate>? Certificates { get; init; }                     // 4 (list of typed certs; v5 had one)
    public IReadOnlyDictionary<RewardAccount, ulong>? Withdrawals { get; init; }       // 5 (ulong; v5 had uint and never wrote it)
    public Bytes? Update { get; init; }                                                // 6 pre-Conway, opaque
    public Bytes? AuxiliaryDataHash { get; init; }                                     // 7
    public ulong? ValidityIntervalStart { get; init; }                                 // 8
    public MultiAsset<long>? Mint { get; init; }                                       // 9
    public Bytes? ScriptDataHash { get; init; }                                        // 11
    public IReadOnlyList<TransactionInput>? Collateral { get; init; }                  // 13
    public IReadOnlyList<Bytes>? RequiredSigners { get; init; }                        // 14
    public byte? NetworkId { get; init; }                                              // 15
    public TransactionOutput? CollateralReturn { get; init; }                          // 16
    public ulong? TotalCollateral { get; init; }                                       // 17
    public IReadOnlyList<TransactionInput>? ReferenceInputs { get; init; }             // 18
    public VotingProcedures? VotingProcedures { get; init; }                           // 19
    public IReadOnlyList<ProposalProcedure>? ProposalProcedures { get; init; }         // 20
    public ulong? CurrentTreasuryValue { get; init; }                                  // 21
    public ulong? Donation { get; init; }                                              // 22

    public TransactionBodyBuilder ToBuilder() => new(this);
}

public sealed record TransactionInput(Bytes TransactionId, uint Index)
{
    public override string ToString() => $"{TransactionId}#{Index}";
}

public sealed record TransactionOutput(Bytes Address, Value Amount)
{
    public DatumOption? Datum { get; init; }
    public KeepRaw<Script>? ScriptRef { get; init; }
}

public sealed record Value(ulong Coin, MultiAsset<ulong>? Assets = null);

// policy_id => { asset_name => quantity }. Mint uses long (non-zero, may be negative).
public sealed class MultiAsset<TQty>(IReadOnlyDictionary<Bytes, IReadOnlyDictionary<Bytes, TQty>> policies)
{
    public IReadOnlyDictionary<Bytes, IReadOnlyDictionary<Bytes, TQty>> Policies { get; } = policies;
    public override string ToString() => string.Join(", ", Policies.SelectMany(p => p.Value.Select(a => $"{p.Key}.{a.Key}={a.Value}")));
}

public abstract record DatumOption
{
    public sealed record Hash(Bytes DatumHash) : DatumOption;
    public sealed record Inline(KeepRaw<PlutusData> Data) : DatumOption;
}

public abstract record Script
{
    public sealed record Native(KeepRaw<NativeScript> Script) : Script;
    public sealed record Plutus(PlutusLanguage Language, Bytes Bytes) : Script
    {
        public override string ToString() => $"{Language} ({Bytes.Length} B)";
    }
}

public enum PlutusLanguage { V1 = 0, V2 = 1, V3 = 2 }

// ---- Governance (body keys 19, 20) ------------------------------------------------------------

public abstract record Voter(Bytes Hash)
{
    public sealed record CommitteeHotKey(Bytes Hash) : Voter(Hash);       // 0
    public sealed record CommitteeHotScript(Bytes Hash) : Voter(Hash);    // 1
    public sealed record DRepKey(Bytes Hash) : Voter(Hash);               // 2
    public sealed record DRepScript(Bytes Hash) : Voter(Hash);            // 3
    public sealed record StakePool(Bytes Hash) : Voter(Hash);             // 4
}

public enum Vote { No = 0, Yes = 1, Abstain = 2 }

public sealed record GovActionId(Bytes TransactionId, uint Index)
{
    public override string ToString() => $"{TransactionId}#{Index}";
}

public sealed record VotingProcedure(Vote Vote, Anchor? Anchor);

// voter => { gov_action_id => voting_procedure }. A wrapper keeps the nested dictionary readable.
public sealed class VotingProcedures(IReadOnlyDictionary<Voter, IReadOnlyDictionary<GovActionId, VotingProcedure>> votes)
{
    public IReadOnlyDictionary<Voter, IReadOnlyDictionary<GovActionId, VotingProcedure>> Votes { get; } = votes;
    public IEnumerable<(Voter Voter, GovActionId Action, VotingProcedure Procedure)> All =>
        Votes.SelectMany(v => v.Value.Select(a => (v.Key, a.Key, a.Value)));
}

public sealed record ProposalProcedure(ulong Deposit, RewardAccount ReturnAccount, GovAction Action, Anchor Anchor);

public abstract record GovAction
{
    public sealed record ParameterChange(GovActionId? PreviousAction, Bytes ProtocolParamUpdate, Bytes? PolicyHash) : GovAction;   // 0 (update kept opaque in the prototype)
    public sealed record HardForkInitiation(GovActionId? PreviousAction, uint Major, uint Minor) : GovAction;                       // 1
    public sealed record TreasuryWithdrawals(IReadOnlyDictionary<RewardAccount, ulong> Withdrawals, Bytes? PolicyHash) : GovAction // 2
    {
        public override string ToString() => $"TreasuryWithdrawals {{ {string.Join(", ", Withdrawals.Select(w => $"{w.Key} => {w.Value}"))}, PolicyHash = {PolicyHash} }}";
    }
    public sealed record NoConfidence(GovActionId? PreviousAction) : GovAction;                                                    // 3
    public sealed record UpdateCommittee(GovActionId? PreviousAction, IReadOnlyList<Credential> Remove,
        IReadOnlyDictionary<Credential, ulong> Add, UnitInterval Quorum) : GovAction;                                              // 4
    public sealed record NewConstitution(GovActionId? PreviousAction, Anchor Anchor, Bytes? ScriptHash) : GovAction;               // 5
    public sealed record Info : GovAction;                                                                                         // 6
}

// ---- Witness set ---------------------------------------------------------------------------

public sealed record TransactionWitnessSet
{
    public IReadOnlyList<VKeyWitness>? VKeyWitnesses { get; init; }                      // 0
    public IReadOnlyList<KeepRaw<NativeScript>>? NativeScripts { get; init; }            // 1
    public IReadOnlyList<BootstrapWitness>? BootstrapWitnesses { get; init; }            // 2
    public IReadOnlyList<Bytes>? PlutusV1Scripts { get; init; }                          // 3
    public IReadOnlyList<KeepRaw<PlutusData>>? PlutusData { get; init; }                 // 4
    public KeepRaw<Redeemers>? Redeemers { get; init; }                                  // 5
    public IReadOnlyList<Bytes>? PlutusV2Scripts { get; init; }                          // 6
    public IReadOnlyList<Bytes>? PlutusV3Scripts { get; init; }                          // 7

    public TransactionWitnessSetBuilder ToBuilder() => new(this);
}

public sealed record VKeyWitness(Bytes VKey, Bytes Signature);
public sealed record BootstrapWitness(Bytes PublicKey, Bytes Signature, Bytes ChainCode, Bytes Attributes);

public enum RedeemerTag { Spend = 0, Mint = 1, Cert = 2, Reward = 3, Vote = 4, Propose = 5 }
public sealed record RedeemerKey(RedeemerTag Tag, uint Index);
public sealed record RedeemerValue(KeepRaw<PlutusData> Data, ExUnits ExUnits);

// Always keyed, whichever wire form (legacy array or Conway map) it came from; the original
// bytes keep the wire form so the script data hash stays the same.
public sealed class Redeemers(IReadOnlyDictionary<RedeemerKey, RedeemerValue> entries, bool decodedFromArray = false)
{
    public IReadOnlyDictionary<RedeemerKey, RedeemerValue> Entries { get; } = entries;
    public bool DecodedFromArray { get; } = decodedFromArray;
    public override string ToString() => $"{Entries.Count} redeemer(s), wire form {(DecodedFromArray ? "array" : "map")}";
}

// ---- Plutus data / native scripts ------------------------------------------------------------

public abstract record PlutusData
{
    public sealed record Constr(ulong Alternative, IReadOnlyList<PlutusData> Fields) : PlutusData
    { public override string ToString() => $"Constr{Alternative}[{string.Join(", ", Fields)}]"; }
    public sealed record Map(IReadOnlyList<KeyValuePair<PlutusData, PlutusData>> Entries) : PlutusData
    { public override string ToString() => $"{{{string.Join(", ", Entries.Select(e => $"{e.Key}: {e.Value}"))}}}"; }
    public sealed record List(IReadOnlyList<PlutusData> Items) : PlutusData
    { public override string ToString() => $"[{string.Join(", ", Items)}]"; }
    public sealed record Integer(BigInteger Value) : PlutusData { public override string ToString() => Value.ToString(); }
    public sealed record ByteString(Bytes Value) : PlutusData { public override string ToString() => $"h'{Value}'"; }
}

public abstract record NativeScript
{
    public sealed record PubKey(Bytes KeyHash) : NativeScript;
    public sealed record All(IReadOnlyList<NativeScript> Scripts) : NativeScript;
    public sealed record Any(IReadOnlyList<NativeScript> Scripts) : NativeScript;
    public sealed record NOfK(uint N, IReadOnlyList<NativeScript> Scripts) : NativeScript;
    public sealed record InvalidBefore(ulong Slot) : NativeScript;
    public sealed record InvalidHereafter(ulong Slot) : NativeScript;
}

// ---- Auxiliary data (Shelley map / Allegra array / Alonzo+ tag 259) -----------------------------

public sealed record AuxiliaryData(
    IReadOnlyDictionary<ulong, Bytes>? Metadata,     // metadatum values kept opaque in the prototype
    IReadOnlyList<KeepRaw<NativeScript>>? NativeScripts,
    IReadOnlyList<Bytes>? PlutusV1Scripts,
    IReadOnlyList<Bytes>? PlutusV2Scripts,
    IReadOnlyList<Bytes>? PlutusV3Scripts,
    string WireForm);
