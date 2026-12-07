namespace RolltheSpire2.Compatibility;

/// <summary>
/// Identifies the RNG implementation shared by compatible game versions.
/// </summary>
public enum RngSemanticProfileId
{
    Unsupported = 0,
    Stable107Legacy = 1,
    Modern109 = 2,
    Modern110 = 3,
    Modern113 = 4
}

public static partial class RuntimeProfilePolicies
{
    public static bool UsesChildStreamShuffle(RngSemanticProfileId semanticProfile) =>
        semanticProfile == RngSemanticProfileId.Modern113;
}
