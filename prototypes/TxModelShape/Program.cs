using System.Text.Json;
using TxModelShape;

// PROTOTYPE for "Core transaction model shape" (#158, map #150).
// Question: does the candidate v6 model (immutable records, CSL names, KeepRaw on hashed items,
// typed certs and governance, keyed redeemers, Plutus V3) represent real Conway transactions,
// round-trip them byte-exact, and still read like the v5 builder API?
// Run: dotnet run --project prototypes/TxModelShape

var dir = Path.Combine(AppContext.BaseDirectory, "vectors");
var vectors = Directory.GetFiles(dir, "*.json").OrderBy(f => f).ToList();
var decoded = new Dictionary<string, (Transaction Tx, byte[] Cbor)>();

foreach (var file in vectors)
{
    var json = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
    var name = Path.GetFileNameWithoutExtension(file);
    var cbor = Convert.FromHexString(json.GetProperty("cbor").GetString()!);
    var expectedHash = json.GetProperty("tx_hash").GetString()!;

    Section($"{name}  ({cbor.Length} B)");
    var tx = Decoder.Transaction(cbor);
    decoded[name] = (tx, cbor);
    var reencoded = Encoder.EncodeTransaction(tx);
    Line("round-trip bytes", reencoded.AsSpan().SequenceEqual(cbor) ? "IDENTICAL" : "DIFFERENT");
    Line("tx hash", tx.Id.ToString() == expectedHash ? $"{tx.Id} MATCH" : $"{tx.Id} expected {expectedHash}");
    PrintTx(tx);
}

Section("ToBuilder: add a witness to a decoded tx");
{
    var (tx, cbor) = decoded["drep-vote"];
    var signed = tx with
    {
        WitnessSet = tx.WitnessSet.Value.ToBuilder()
            .AddVKeyWitness(new Bytes(new byte[32]), new Bytes(new byte[64]))
            .Build(),
    };
    var bytes = Encoder.EncodeTransaction(signed);
    Line("body bytes", signed.Body.IsDecoded ? "kept (original)" : "re-encoded");
    Line("witness set", signed.WitnessSet.IsDecoded ? "kept (original)" : "re-encoded, CSL style");
    Line("tx hash unchanged", (signed.Id == tx.Id).ToString());
    Line("size", $"{cbor.Length} B -> {bytes.Length} B");
}

Section("ToBuilder: edit the body of a decoded tx");
{
    var (tx, _) = decoded["drep-vote"];
    var edited = tx with { Body = tx.Body.Value.ToBuilder().SetFee(tx.Body.Value.Fee + 1).Build() };
    Line("body original bytes", edited.Body.IsDecoded ? "kept (WRONG)" : "dropped, body must be re-encoded");
    Line("datums/redeemers in witness set", edited.WitnessSet.IsDecoded ? "untouched, still original bytes" : "?");
    try { _ = edited.Id; } catch (NotImplementedException e) { Line("tx hash", e.Message); }
}

Section("New governance tx built with the v5-style fluent builder");
{
    var body = TransactionBodyBuilder.Create
        .AddInput("4222dfd7517bda398d635fcc5d4a5a9a1e1647991583123212d3ccae65e2cc7b", 0)
        .AddOutput(Bytes.FromHex("01" + new string('0', 112)), 5_000_000)
        .SetFee(180_000)
        .AddCertificate(new Certificate.VoteDelegation(
            new Credential.KeyHash(Bytes.FromHex(new string('a', 56))), new DRep.AlwaysAbstain()))
        .AddVote(new Voter.DRepKey(Bytes.FromHex(new string('b', 56))),
            new GovActionId(Bytes.FromHex("0d9a034453e6629bec902c7415452bdd65425d1fb33196dbda1d26b28bfa7955"), 0), Vote.Yes)
        .Build();
    PrintBody(body);
}

Section("KEEPRAW VARIANT A vs B on the proposal vector: edit the fee with `with`");
{
    var (tx, cbor) = decoded["proposal-treasury-withdrawal"];
    // A: wrapper owns the bytes. Editing the inner value yields a T, re-wrapped as new.
    KeepRaw<TransactionBody> a = tx.Body.Value with { Fee = 1 };
    Line("A  tx.Body.Value with {Fee=1}", a.IsDecoded ? "still claims original bytes (STALE)" : "no original bytes -> re-encode (correct)");

    var (b1, b2) = VariantB.DecodeBody(cbor);
    var b1Edited = b1 with { Fee = 1 };
    Line("B1 body with {Fee=1}", b1Edited.Id == b1.Id ? $"hash still {b1Edited.Id} -> STALE, wrong tx id signed" : "re-encode");
    var b2Edited = b2 with { Fee = 1 };
    Line("B2 (guarded copy ctor)", b2Edited.NeedsReencode ? "no original bytes -> re-encode (correct, but every field copied by hand)" : "STALE");
    Line("A  access", $"tx.Body.Value.Fee = {tx.Body.Value.Fee}   or   TransactionBody b = tx.Body; b.Fee");
    Line("B  access", $"tx.Body.Fee = {b1.Fee}");
}

Section("CERTIFICATE VARIANT A vs B on the vote-delegation vector");
{
    var cert = decoded["vote-delegation"].Tx.Body.Value.Certificates![0];
    Line("A  record", cert.ToString());
    Line("A  usage", cert switch
    {
        Certificate.VoteDelegation { DRep: DRep.KeyHash k } => $"delegates votes to {k.Hash}",
        Certificate.VoteDelegation { DRep: var d } => $"delegates votes to {d}",
        _ => "other",
    });
    var flat = FlatCertificate.From(cert);
    Line("B  flat", flat.ToString());
    Line("B  usage", flat.Kind == CertificateKind.VoteDelegation ? $"delegates votes to {flat.DRep} (DRep nullable, Kind decides)" : "other");
    Line("B  hazard", "new FlatCertificate { Kind = VoteDelegation, PoolKeyHash = x } compiles; the missing DRep is found at encode time");
}

static void Section(string title) => Console.WriteLine($"\n=== {title} ===");
static void Line(string label, string value) => Console.WriteLine($"  {label,-34} {value}");

static void PrintTx(Transaction tx)
{
    PrintBody(tx.Body.Value);
    var w = tx.WitnessSet.Value;
    Line("witnesses",
        $"vkeys={w.VKeyWitnesses?.Count ?? 0} native={w.NativeScripts?.Count ?? 0} bootstrap={w.BootstrapWitnesses?.Count ?? 0} " +
        $"v1={w.PlutusV1Scripts?.Count ?? 0} v2={w.PlutusV2Scripts?.Count ?? 0} v3={w.PlutusV3Scripts?.Count ?? 0} data={w.PlutusData?.Count ?? 0}");
    if (w.Redeemers is { } rd)
    {
        Line("redeemers", rd.ToString());
        foreach (var (k, v) in rd.Value.Entries) Line($"  {k.Tag}[{k.Index}]", $"{v.ExUnits}  data={Trim(v.Data.Value.ToString())}");
    }
    if (tx.AuxiliaryData is { } aux) Line("auxiliary data", $"{aux.Value.WireForm}, labels {string.Join(",", aux.Value.Metadata?.Keys ?? [])}");
}

static void PrintBody(TransactionBody b)
{
    Line("inputs", string.Join(", ", b.Inputs));
    foreach (var o in b.Outputs) Line("output", $"{o.Amount.Coin} lovelace{(o.Amount.Assets is null ? "" : " + " + Trim(o.Amount.Assets.ToString()))}{(o.Datum is null ? "" : " datum")}{(o.ScriptRef is null ? "" : " scriptRef " + o.ScriptRef.Value)}");
    Line("fee / ttl", $"{b.Fee} / {b.Ttl?.ToString() ?? "none"}");
    foreach (var c in b.Certificates ?? []) Line("certificate", c.ToString());
    foreach (var (acct, amt) in b.Withdrawals ?? new Dictionary<RewardAccount, ulong>()) Line("withdrawal", $"{acct} {amt}");
    if (b.ReferenceInputs is { } ri) Line("reference inputs", string.Join(", ", ri));
    if (b.Collateral is { } col) Line("collateral", string.Join(", ", col));
    if (b.RequiredSigners is { } rs) Line("required signers", string.Join(", ", rs));
    if (b.ScriptDataHash is { } sdh) Line("script data hash", sdh.ToString());
    foreach (var (voter, action, proc) in b.VotingProcedures?.All ?? []) Line("vote", $"{voter.GetType().Name} {voter.Hash} -> {action}: {proc.Vote}{(proc.Anchor is null ? "" : " (anchor)")}");
    foreach (var p in b.ProposalProcedures ?? []) Line("proposal", $"deposit {p.Deposit}, return {p.ReturnAccount}\n{"",37}{Trim(p.Action.ToString(), 200)}\n{"",37}{p.Anchor.Url}");
    if (b.Donation is { } d) Line("donation", d.ToString());
    if (b.CurrentTreasuryValue is { } t) Line("current treasury", t.ToString());
}

static string Trim(string s, int max = 110) => s.Length <= max ? s : s[..max] + "...";
