namespace CardanoSharp.Wallet.Models.Governance
{
    public enum GovernanceKeyRole
    {
        CommitteeHot = 0,
        CommitteeCold = 1,
        DRep = 2
    }

    public enum GovernanceKeyForm
    {
        SigningKey,
        ExtendedSigningKey,
        VerificationKey,
        ExtendedVerificationKey,
        VerificationKeyHash
    }

    internal static class GovernancePrefixes
    {
        public static string Of(GovernanceKeyRole role) => role switch
        {
            GovernanceKeyRole.CommitteeHot => "cc_hot",
            GovernanceKeyRole.CommitteeCold => "cc_cold",
            GovernanceKeyRole.DRep => "drep",
            _ => throw new System.ArgumentOutOfRangeException(nameof(role), role, "Unknown governance key role.")
        };

        public static readonly GovernanceKeyRole[] Roles = { GovernanceKeyRole.CommitteeHot, GovernanceKeyRole.CommitteeCold, GovernanceKeyRole.DRep };
    }
}
