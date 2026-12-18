using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Ui.Persistence;

// Ordered from narrowest to broadest. These ranges control visibility only.
internal enum RecordDisplayRange { Current, SameRules, All }
internal enum RecordDisplayPage { Results, Favorites, History }
internal enum SavedSeedCheckWindow { Recent, Older, Newer, VersionUnknown }

internal static class RecordDisplayEnvironment
{
    internal static Version? ParseVersion(string? value) =>
        Version.TryParse(GameVersionIdentity.From(value).ExactVersion, out var parsed) ? parsed : null;

    internal static SavedSeedCheckWindow CheckWindow(Version? saved, Version? current)
    {
        if (saved is null || current is null) return SavedSeedCheckWindow.VersionUnknown;
        if (saved.Major == current.Major && current.Minor - saved.Minor is 0 or 1) return SavedSeedCheckWindow.Recent;
        return saved > current ? SavedSeedCheckWindow.Newer : SavedSeedCheckWindow.Older;
    }

    internal static bool Includes(RecordDisplayRange range, SearchEnvironmentSignature current,
        SearchEnvironmentSignature? saved, string? fallbackVersion)
    {
        if (range == RecordDisplayRange.All) return true;
        var before = GameVersionIdentity.From(saved?.GameVersionIdentity);
        if (!before.IsExact) before = GameVersionIdentity.From(fallbackVersion);
        var now = GameVersionIdentity.From(current.GameVersionIdentity);
        if (!before.IsExact || !now.IsExact) return false;

        if (before != now)
            return range == RecordDisplayRange.SameRules && RuleGroup(before) is { } group && group == RuleGroup(now);
        if (saved is { IdentityVersion: SearchEnvironmentIdentity.CurrentVersion } &&
            current.IdentityVersion == saved.IdentityVersion &&
            SearchEnvironmentIdentity.RngRulesDiffer(saved.RngRuleIdentity, current.RngRuleIdentity))
            return false;
        if (range == RecordDisplayRange.SameRules) return true;
        if (saved is null) return false;
        if (VanillaClass(saved) is { } wasVanilla && VanillaClass(current) is { } isVanilla)
            return wasVanilla == isVanilla;
        if (HaveSameDomains(saved, current)) return true;

        // A comparable old stamp can still prove equality, even without a vanilla label.
        return SearchEnvironmentIdentity.IsComparable(current) && SearchEnvironmentIdentity.IsComparable(saved) &&
            (saved.Fingerprint == current.Fingerprint ||
             !string.IsNullOrEmpty(saved.RuntimeContentFingerprint) && saved.RuntimeContentFingerprint == current.RuntimeContentFingerprint);
    }

    private static int? RuleGroup(GameVersionIdentity id)
    {
        var rules = RuntimeVersionCompatibility.Resolve(id.ExactVersion);
        // A confirmed adaptation joins its rule source. Provisional execution alone does not establish an archive group.
        string source = rules.IsAcceptedCompatible ? rules.ReferenceVersion : id.ExactVersion;
        if (!Version.TryParse(source, out var version) || version.Major != 0) return null;
        return version.Minor switch
        {
            107 or 108 => 107,
            109 or 110 => 109,
            111 when version.Build <= 1 => 109,
            113 or 114 => 113,
            _ => null
        };
    }

    // Legacy true proved equality with the entire verified baseline. Legacy false could
    // also be caused by a different unlock universe and does not establish modded content.
    internal static bool? VanillaClass(SearchEnvironmentSignature? stamp) =>
        stamp?.SemanticSchemaVersion > 0 || stamp?.VanillaData == true ? stamp.VanillaData : null;

    private static (int Schema, IReadOnlyDictionary<string, string>? Domains) Evidence(SearchEnvironmentSignature? stamp)
    {
        if (stamp is null) return default;
        if (stamp.SemanticSchemaVersion > 0) return (stamp.SemanticSchemaVersion, stamp.SemanticDomains);
        if (stamp.VanillaData != true) return default;
        var baseline = VerifiedVanillaBaselineRegistry.GetAll().FirstOrDefault(item =>
            item.GameVersion == GameVersionIdentity.From(stamp.GameVersionIdentity).ExactVersion);
        return baseline is null ? default : (baseline.FingerprintSchemaVersion, baseline.DomainHashes);
    }

    private static IReadOnlyList<RuntimeAuthorityDomainComparison> CompareDomains(SearchEnvironmentSignature? saved,
        SearchEnvironmentSignature current)
    {
        var before = Evidence(saved);
        var now = Evidence(current);
        return before.Domains is not null && now.Domains is not null && before.Schema == now.Schema
            ? RuntimeAuthorityInterpreter.CompareContentDomains(now.Domains, before.Domains) : [];
    }

    internal static bool HaveSameDomains(SearchEnvironmentSignature? saved, SearchEnvironmentSignature current)
    {
        var comparisons = CompareDomains(saved, current);
        return comparisons.Count > 0 && comparisons.All(item => item.Status == RuntimeAuthorityDomainComparisonStatus.Match);
    }

    internal static IReadOnlyList<string> ChangedDomains(SearchEnvironmentSignature? saved, SearchEnvironmentSignature current) =>
        CompareDomains(saved, current).Where(item => item.Status == RuntimeAuthorityDomainComparisonStatus.Mismatch)
            .Select(item => item.Domain).ToArray();

    internal static string ChangeLabel(SearchEnvironmentSignature? saved, SearchEnvironmentSignature current, string language)
    {
        var changed = ChangedDomains(saved, current);
        if (changed.Count == 0) return string.Empty;
        var labels = JsonUiTextProvider.CreateUi13(language);
        var text = JsonUiTextProvider.Create(language);
        return labels.Format("records.content_changed", string.Join(labels.Get("common.list_separator"),
            changed.Select(domain => text.Get("ui1.save_status.domain." + domain.ToLowerInvariant()))));
    }

    internal static bool SameContentSchema(SearchEnvironmentSignature? saved, SearchEnvironmentSignature current) =>
        Evidence(saved).Schema == Evidence(current).Schema;

    internal static bool HasAllDomains(SearchEnvironmentSignature? stamp)
    {
        var (_, domains) = Evidence(stamp);
        return domains is not null && RuntimeAuthorityDomains.Schema1SemanticDomains.All(domain =>
            !string.IsNullOrWhiteSpace(domains.GetValueOrDefault(domain)));
    }
}
