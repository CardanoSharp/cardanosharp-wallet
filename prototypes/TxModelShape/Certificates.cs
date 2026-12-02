namespace TxModelShape;

// ---- CERTIFICATE VARIANT A: closed record hierarchy, one type per CDDL tag ------------------
// Each cert carries exactly its own fields; callers pattern-match. Mirrors CSL's
// Certificate enum + per-kind structs, and Pallas's Certificate enum.

public abstract record Certificate
{
    private protected Certificate() { }   // closed: only the types below

    public sealed record StakeRegistration(Credential Stake) : Certificate;                                  // 0
    public sealed record StakeDeregistration(Credential Stake) : Certificate;                                // 1
    public sealed record StakeDelegation(Credential Stake, Bytes PoolKeyHash) : Certificate;                 // 2
    public sealed record PoolRegistration(PoolParams Params) : Certificate;                                  // 3
    public sealed record PoolRetirement(Bytes PoolKeyHash, ulong Epoch) : Certificate;                       // 4
    public sealed record RegCert(Credential Stake, ulong Deposit) : Certificate;                             // 7
    public sealed record UnregCert(Credential Stake, ulong Deposit) : Certificate;                           // 8
    public sealed record VoteDelegation(Credential Stake, DRep DRep) : Certificate;                          // 9
    public sealed record StakeVoteDelegation(Credential Stake, Bytes PoolKeyHash, DRep DRep) : Certificate;  // 10
    public sealed record StakeRegDelegation(Credential Stake, Bytes PoolKeyHash, ulong Deposit) : Certificate; // 11
    public sealed record VoteRegDelegation(Credential Stake, DRep DRep, ulong Deposit) : Certificate;        // 12
    public sealed record StakeVoteRegDelegation(Credential Stake, Bytes PoolKeyHash, DRep DRep, ulong Deposit) : Certificate; // 13
    public sealed record AuthCommitteeHot(Credential ColdCredential, Credential HotCredential) : Certificate; // 14
    public sealed record ResignCommitteeCold(Credential ColdCredential, Anchor? Anchor) : Certificate;       // 15
    public sealed record RegDRep(Credential DRepCredential, ulong Deposit, Anchor? Anchor) : Certificate;    // 16
    public sealed record UnregDRep(Credential DRepCredential, ulong Deposit) : Certificate;                  // 17
    public sealed record UpdateDRep(Credential DRepCredential, Anchor? Anchor) : Certificate;                // 18
}

public sealed record PoolParams(
    Bytes Operator, Bytes VrfKeyHash, ulong Pledge, ulong Cost, UnitInterval Margin,
    RewardAccount RewardAccount, IReadOnlyList<Bytes> Owners, Bytes Relays, Anchor? Metadata);

// ---- CERTIFICATE VARIANT B: one class, a Kind enum, nullable fields ------------------------
// Closest to v5's single Certificate class. Which fields are set depends on Kind.

public enum CertificateKind
{
    StakeRegistration = 0, StakeDeregistration = 1, StakeDelegation = 2, PoolRegistration = 3, PoolRetirement = 4,
    RegCert = 7, UnregCert = 8, VoteDelegation = 9, StakeVoteDelegation = 10, StakeRegDelegation = 11,
    VoteRegDelegation = 12, StakeVoteRegDelegation = 13, AuthCommitteeHot = 14, ResignCommitteeCold = 15,
    RegDRep = 16, UnregDRep = 17, UpdateDRep = 18,
}

public sealed class FlatCertificate
{
    public CertificateKind Kind { get; init; }
    public Credential? Credential { get; init; }     // stake, cold, or DRep credential depending on Kind
    public Credential? HotCredential { get; init; }
    public Bytes? PoolKeyHash { get; init; }
    public DRep? DRep { get; init; }
    public ulong? Deposit { get; init; }
    public Anchor? Anchor { get; init; }
    public ulong? Epoch { get; init; }
    public PoolParams? PoolParams { get; init; }

    public override string ToString() =>
        $"FlatCertificate {{ Kind = {Kind}, Credential = {Credential?.ToString() ?? "null"}, HotCredential = {HotCredential?.ToString() ?? "null"}, " +
        $"PoolKeyHash = {PoolKeyHash?.ToString() ?? "null"}, DRep = {DRep?.ToString() ?? "null"}, Deposit = {Deposit?.ToString() ?? "null"}, " +
        $"Anchor = {Anchor?.ToString() ?? "null"}, Epoch = {Epoch?.ToString() ?? "null"}, PoolParams = {(PoolParams is null ? "null" : "...")} }}";

    public static FlatCertificate From(Certificate c) => c switch
    {
        Certificate.StakeRegistration x => new() { Kind = CertificateKind.StakeRegistration, Credential = x.Stake },
        Certificate.StakeDeregistration x => new() { Kind = CertificateKind.StakeDeregistration, Credential = x.Stake },
        Certificate.StakeDelegation x => new() { Kind = CertificateKind.StakeDelegation, Credential = x.Stake, PoolKeyHash = x.PoolKeyHash },
        Certificate.PoolRegistration x => new() { Kind = CertificateKind.PoolRegistration, PoolParams = x.Params },
        Certificate.PoolRetirement x => new() { Kind = CertificateKind.PoolRetirement, PoolKeyHash = x.PoolKeyHash, Epoch = x.Epoch },
        Certificate.RegCert x => new() { Kind = CertificateKind.RegCert, Credential = x.Stake, Deposit = x.Deposit },
        Certificate.UnregCert x => new() { Kind = CertificateKind.UnregCert, Credential = x.Stake, Deposit = x.Deposit },
        Certificate.VoteDelegation x => new() { Kind = CertificateKind.VoteDelegation, Credential = x.Stake, DRep = x.DRep },
        Certificate.StakeVoteDelegation x => new() { Kind = CertificateKind.StakeVoteDelegation, Credential = x.Stake, PoolKeyHash = x.PoolKeyHash, DRep = x.DRep },
        Certificate.StakeRegDelegation x => new() { Kind = CertificateKind.StakeRegDelegation, Credential = x.Stake, PoolKeyHash = x.PoolKeyHash, Deposit = x.Deposit },
        Certificate.VoteRegDelegation x => new() { Kind = CertificateKind.VoteRegDelegation, Credential = x.Stake, DRep = x.DRep, Deposit = x.Deposit },
        Certificate.StakeVoteRegDelegation x => new() { Kind = CertificateKind.StakeVoteRegDelegation, Credential = x.Stake, PoolKeyHash = x.PoolKeyHash, DRep = x.DRep, Deposit = x.Deposit },
        Certificate.AuthCommitteeHot x => new() { Kind = CertificateKind.AuthCommitteeHot, Credential = x.ColdCredential, HotCredential = x.HotCredential },
        Certificate.ResignCommitteeCold x => new() { Kind = CertificateKind.ResignCommitteeCold, Credential = x.ColdCredential, Anchor = x.Anchor },
        Certificate.RegDRep x => new() { Kind = CertificateKind.RegDRep, Credential = x.DRepCredential, Deposit = x.Deposit, Anchor = x.Anchor },
        Certificate.UnregDRep x => new() { Kind = CertificateKind.UnregDRep, Credential = x.DRepCredential, Deposit = x.Deposit },
        Certificate.UpdateDRep x => new() { Kind = CertificateKind.UpdateDRep, Credential = x.DRepCredential, Anchor = x.Anchor },
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };
}
