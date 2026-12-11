using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Core.Authority.Runtime;

/// <summary>
/// Owner-verified gameplay-semantic baselines. A baseline means the captured facts were
/// produced on a machine/environment the Owner independently confirmed as a clean,
/// trustworthy vanilla semantic environment. It does not prove absence of arbitrary UI,
/// localization, Harmony, or other non-fingerprinted modifications in another process.
/// </summary>
internal sealed record VerifiedVanillaBaseline(
    string GameVersion,
    int FingerprintSchemaVersion,
    IReadOnlyDictionary<string, string> DomainHashes,
    string UnlockUniverseHash,
    string OverallSemanticHash,
    IReadOnlyDictionary<string, IReadOnlyList<string>> VanillaUnlockUniverse,
    string VerificationEvidence);

internal static class VerifiedVanillaBaselineRegistry
{
    // First trust anchor: Owner-confirmed Beta111 / 0.111.0 gameplay-semantic environment,
    // captured with Fingerprint Schema 1 on 2026-08-20. The baseline proves equality only
    // for Schema 1 observed RT2-relevant facts; it is not a generic process/mod detector.
    private static readonly IReadOnlyList<VerifiedVanillaBaseline> Entries = new[]
    {
        VerifiedVanillaBaselineBeta111Schema1.Value,
        VerifiedVanillaBaselineBeta111Schema1.Value with
        {
            GameVersion = "0.111.1",
            VerificationEvidence = "Stable111Schema1:2026-11-20:captured-seven-domains-and-unlock-universe-match-0.111.0"
        },
        VerifiedVanillaBaselineBeta113Schema1.Value,
        VerifiedVanillaBaselineBeta114Schema1.Value,
        VerifiedVanillaBaselineBeta114Schema1.Value with
        {
            GameVersion = "0.115.0",
            DomainHashes = new Dictionary<string, string>(VerifiedVanillaBaselineBeta114Schema1.Value.DomainHashes, StringComparer.Ordinal)
            {
                [RuntimeAuthorityDomains.Cards] = "e346baaba4a40cb73a330964b32602a5c73271316bf058d4c0d33f2833ae9c46"
            },
            OverallSemanticHash = "1e06b71df17c6808e7856a93248e27bab152efc1244ab1de918fc9947a0ec321",
            VerificationEvidence = "Vanilla115Schema1:5b7e59a8:2026-12-11:candidate-sha256=62e399e7fd6c80464b38b8182b40582c3b141fb7f851bff990fc4ace7b1cf78a"
        }
    };

    public static IReadOnlyList<VerifiedVanillaBaseline> GetAll() => Entries;
}

internal static class RuntimeAuthorityInterpreter
{
    public static SemanticEnvironmentStatus InterpretHistoricalFingerprint(
        string gameVersion,
        int fingerprintSchemaVersion,
        string overallSemanticHash,
        out string matchedBaselineGameVersion)
    {
        matchedBaselineGameVersion = string.Empty;
        if (fingerprintSchemaVersion <= 0 || string.IsNullOrWhiteSpace(overallSemanticHash))
            return SemanticEnvironmentStatus.Unknown;

        VerifiedVanillaBaseline[] schemaBaselines = VerifiedVanillaBaselineRegistry.GetAll()
            .Where(item => item.FingerprintSchemaVersion == fingerprintSchemaVersion)
            .ToArray();
        if (schemaBaselines.Length == 0) return SemanticEnvironmentStatus.Unverified;

        VerifiedVanillaBaseline? exact = FindFingerprintMatch(schemaBaselines, gameVersion, overallSemanticHash);
        if (exact is not null)
        {
            matchedBaselineGameVersion = exact.GameVersion;
            return string.Equals(exact.GameVersion, gameVersion, StringComparison.OrdinalIgnoreCase)
                ? SemanticEnvironmentStatus.VerifiedVanillaMatch
                : SemanticEnvironmentStatus.KnownBaselineMatchButGameVersionUnverified;
        }

        return SemanticEnvironmentStatus.SemanticMismatch;
    }

    public static RuntimeAuthorityInterpretation Interpret(RuntimeAuthoritySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var content = InterpretVanillaContent(snapshot.GameVersion, snapshot.FingerprintSchemaVersion,
            snapshot.Fingerprint.DomainHashes);

        // Vanilla unlock coverage uses an Owner-verified baseline universe, never the
        // current runtime all-unlocks universe. This prevents mod-added unlockables from
        // changing the meaning of "vanilla full unlock".
        (VanillaUnlockOverallStatus overallUnlock, IReadOnlyList<VanillaUnlockDomainCoverage> coverage) =
            BuildVanillaUnlockCoverage(snapshot, content.Baseline);

        string baselineVersion = content.Baseline?.GameVersion ?? string.Empty;
        return new RuntimeAuthorityInterpretation(
            content.Status,
            content.Status is SemanticEnvironmentStatus.VerifiedVanillaMatch or
                SemanticEnvironmentStatus.KnownBaselineMatchButGameVersionUnverified ? baselineVersion : string.Empty,
            baselineVersion,
            content.Reason,
            overallUnlock,
            coverage,
            content.Domains,
            content.BaselineSchemaCompatible,
            content.SameGameVersionBaselineKnown,
            content.DiffersFromKnownBaselines);
    }

    public static RuntimeVanillaContentComparison InterpretVanillaContent(string gameVersion,
        int schemaVersion, IReadOnlyDictionary<string, string> domainHashes)
    {
        var baselines = VerifiedVanillaBaselineRegistry.GetAll()
            .Where(item => item.FingerprintSchemaVersion == schemaVersion)
            .Select(baseline => (Baseline: baseline, Domains: CompareContentDomains(domainHashes, baseline.DomainHashes)))
            .ToArray();
        if (baselines.Length == 0)
            return new(SemanticEnvironmentStatus.Unverified, null, "NoVerifiedBaselineForFingerprintSchema", [],
                false, false, false);

        static bool HasMismatch(IReadOnlyList<RuntimeAuthorityDomainComparison> domains) =>
            domains.Any(domain => domain.Status == RuntimeAuthorityDomainComparisonStatus.Mismatch);
        static bool AllMatch(IReadOnlyList<RuntimeAuthorityDomainComparison> domains) =>
            domains.All(domain => domain.Status == RuntimeAuthorityDomainComparisonStatus.Match);

        bool differsFromAll = baselines.All(item => HasMismatch(item.Domains));
        string actualVersion = GameVersionIdentity.From(gameVersion).ExactVersion;
        var sameVersion = baselines.FirstOrDefault(item => item.Baseline.GameVersion == actualVersion);
        if (sameVersion.Baseline is not null)
        {
            var (status, reason) = HasMismatch(sameVersion.Domains)
                ? (SemanticEnvironmentStatus.SemanticMismatch, "RuntimeContentDiffersFromVerifiedSameVersionBaseline")
                : AllMatch(sameVersion.Domains)
                    ? (SemanticEnvironmentStatus.VerifiedVanillaMatch, "RuntimeContentMatchesVerifiedSameVersionBaseline")
                    : (SemanticEnvironmentStatus.Unverified, "RuntimeContentIncomplete");
            return new(status, sameVersion.Baseline, reason, sameVersion.Domains, true, true, differsFromAll);
        }

        var match = baselines.FirstOrDefault(item => AllMatch(item.Domains));
        if (match.Baseline is not null)
            return new(SemanticEnvironmentStatus.KnownBaselineMatchButGameVersionUnverified, match.Baseline,
                "RuntimeContentMatchesVerifiedDifferentVersionBaseline", match.Domains, true, false, false);
        if (!differsFromAll)
            return new(SemanticEnvironmentStatus.Unverified, null, "RuntimeContentIncomplete", [], true, false, false);

        // A mixture can rule out every known version without any one domain
        // differing from every version. Report only independently proven differences.
        var differences = baselines[0].Domains.Where((_, index) => baselines.All(item =>
            item.Domains[index].Status == RuntimeAuthorityDomainComparisonStatus.Mismatch))
            .Select(domain => domain with { BaselineHash = string.Empty }).ToArray();
        return new(SemanticEnvironmentStatus.SemanticMismatch, null,
            "RuntimeContentDiffersFromAllKnownVerifiedBaselines", differences, true, false, true);
    }

    // Several patches can have the same observed content. Prefer the player's exact patch.
    private static VerifiedVanillaBaseline? FindFingerprintMatch(IEnumerable<VerifiedVanillaBaseline> baselines,
        string gameVersion, string hash)
    {
        var matches = baselines.Where(item => string.Equals(item.OverallSemanticHash, hash, StringComparison.OrdinalIgnoreCase));
        return matches.FirstOrDefault(item => string.Equals(item.GameVersion, gameVersion, StringComparison.OrdinalIgnoreCase))
            ?? matches.FirstOrDefault();
    }

    // Callers supply hashes from the same schema. Unlock and build metadata are
    // deliberately outside the seven-domain comparison.
    public static IReadOnlyList<RuntimeAuthorityDomainComparison> CompareContentDomains(
        IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string> reference)
    {
        return RuntimeAuthorityDomains.Schema1SemanticDomains.Select(domain =>
        {
            string runtimeHash = current.GetValueOrDefault(domain) ?? string.Empty;
            string baselineHash = reference.GetValueOrDefault(domain) ?? string.Empty;
            RuntimeAuthorityDomainComparisonStatus status =
                string.IsNullOrWhiteSpace(runtimeHash) || string.IsNullOrWhiteSpace(baselineHash)
                    ? RuntimeAuthorityDomainComparisonStatus.Unavailable
                    : string.Equals(runtimeHash, baselineHash, StringComparison.OrdinalIgnoreCase)
                        ? RuntimeAuthorityDomainComparisonStatus.Match
                        : RuntimeAuthorityDomainComparisonStatus.Mismatch;
            return new RuntimeAuthorityDomainComparison(domain, status, runtimeHash, baselineHash);
        }).ToArray();
    }

    private static (VanillaUnlockOverallStatus, IReadOnlyList<VanillaUnlockDomainCoverage>) BuildVanillaUnlockCoverage(
        RuntimeAuthoritySnapshot snapshot,
        VerifiedVanillaBaseline? baseline)
    {
        if (baseline is null || baseline.VanillaUnlockUniverse.Count == 0)
            return (VanillaUnlockOverallStatus.Unknown, Array.Empty<VanillaUnlockDomainCoverage>());

        var output = new List<VanillaUnlockDomainCoverage>();
        bool allComplete = true;
        bool allFull = true;
        foreach ((string domain, IReadOnlyList<string> vanillaUniverse) in baseline.VanillaUnlockUniverse
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            RuntimeCurrentUnlockDomainSnapshot? current = snapshot.FindCurrentUnlockDomain(domain);
            if (current is null || !current.StateComplete)
            {
                output.Add(new VanillaUnlockDomainCoverage(domain, 0, vanillaUniverse.Count, false));
                allComplete = false;
                allFull = false;
                continue;
            }

            var currentSet = new HashSet<string>(current.CurrentUnlocked, StringComparer.Ordinal);
            int unlocked = vanillaUniverse.Count(currentSet.Contains);
            bool complete = true;
            output.Add(new VanillaUnlockDomainCoverage(domain, unlocked, vanillaUniverse.Count, complete));
            allFull &= unlocked == vanillaUniverse.Count;
        }

        if (!allComplete) return (VanillaUnlockOverallStatus.Unknown, output);
        return (allFull ? VanillaUnlockOverallStatus.Full : VanillaUnlockOverallStatus.Partial, output);
    }
}
