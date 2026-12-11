using RolltheSpire2.Ui.Workspace;
using System.Text.Json;
using System.Collections.Immutable;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Enumeration;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Neow;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

// Fixed managed cases. No game startup, GPU, candidate scan or player-data writes.
internal static class RuntimeVersionProfileChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
        void Refuses(Action action, string label)
        {
            try { action(); }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith(ProfileSeedGenerator.UnavailableCode, StringComparison.Ordinal))
            { Check(true, label); return; }
            throw new InvalidOperationException(label + " did not explicitly reject the profile");
        }
        CheckRequestSupportScope(Check);
        CheckEffectCatalogRules(Check);
        string directory = Path.Combine(Environment.CurrentDirectory, ".build-evidence", "runtime-version-profile", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "release_info.json");
        File.WriteAllText(file, "{\"version\":\"v0.110.1\",\"branch\":\"file-fixture\"}");
        var runtimeVersion = GameVersionDetector.Detect(() => ("v0.111.0", "runtime-fixture"), [file]);
        Check(runtimeVersion.IsExact && runtimeVersion.NormalizedVersion == "0.111.0" && runtimeVersion.Branch == "runtime-fixture" &&
            runtimeVersion.Evidence.StartsWith("runtime:"), "Runtime release identity takes precedence over a conflicting file");
        Check(typeof(GameVersionDetector).GetMethod(nameof(GameVersionDetector.Detect), Type.EmptyTypes) is not null,
            "File-only tools retain the parameterless detector entry point");
        var inaccessiblePaths = Enumerable.Repeat("fixture", 1).Select<string, string>(_ => throw new IOException("path-fixture-failure"));
        var withoutPaths = GameVersionDetector.Detect(() => ("v0.111.0", "runtime-fixture"), inaccessiblePaths);
        Check(withoutPaths.IsExact && withoutPaths.NormalizedVersion == "0.111.0",
            "A usable runtime version never enumerates fallback paths");
        var failedPaths = GameVersionDetector.Detect(() => throw new IOException("reader-fixture-failure"), inaccessiblePaths);
        Check(!failedPaths.IsExact && RuntimeProfileRegistry.Select(failedPaths) == UnsupportedProfile.Instance &&
            failedPaths.Evidence.Contains("reader-fixture-failure") && failedPaths.Evidence.Contains("path-fixture-failure"),
            "Runtime and fallback path failures retain both causes without aborting startup or inventing a profile");
        foreach (Func<(string Version, string Branch)?> reader in new Func<(string, string)?>[]
                 { () => null, () => ("UNKNOWN", "fixture"), () => throw new IOException("reader-fixture-failure") })
        {
            var fallback = GameVersionDetector.Detect(reader, [file]);
            Check(fallback.IsExact && fallback.NormalizedVersion == "0.110.1" && fallback.Branch == "file-fixture" &&
                fallback.Evidence.Contains("runtime-unavailable:") && fallback.Evidence.Contains("release_info.json:"),
                "Missing, invalid or throwing runtime reader uses the file and retains its failed-source evidence");
            var absent = GameVersionDetector.Detect(reader, [Path.Combine(directory, "missing.json")]);
            Check(!absent.IsExact && absent.FailureReason.Length > 0 && RuntimeProfileRegistry.Select(absent) == UnsupportedProfile.Instance,
                "Neither source available must retain Unsupported");
        }
        var unsupportedVersion = GameVersionDetector.Detect(() => ("v0.107.1", "runtime-fixture"), [file]);
        Check(unsupportedVersion.IsExact && RuntimeProfileRegistry.Select(unsupportedVersion) == UnsupportedProfile.Instance,
            "A detected unsupported runtime version must not be replaced by a supported file version");
        foreach (string content in new[] { "[]", "{\"version\":42}", "{\"version\":\"0..111.0\"}", "{" })
        {
            File.WriteAllText(file, content);
            Check(!GameVersionDetector.Detect(() => null, [file]).IsExact, "Malformed release metadata is not an exact version");
        }
        var newer = GameVersionDetector.Detect(() => ("v0.112.0-beta+fixture", "future-fixture"), []);
        var resolution = RuntimeProfileRegistry.Resolve(newer);
        Check(resolution.IsProvisional && resolution.AllowsProductionSearch && !resolution.RuntimeAccepted &&
              ProfileSeedGenerator.CreateProbeSeed(RuntimeProfileRegistry.Select(newer)) == "000000000000",
            "Existing provisional policy remains usable and unverified");
        var opening113 = RuntimeVersionCompatibility.Resolve("0.113.0");
        Check(opening113.IsProvisional && opening113.AllowsProductionSearch && !opening113.RuntimeAccepted &&
            opening113.SemanticProfileId == RngSemanticProfileId.Modern113 &&
            !opening113.IsReleaseSupported && opening113.RulesAdaptedThroughVersion == "0.115.0" &&
            opening113.SemanticProfileId != RuntimeVersionCompatibility.Resolve("0.111.0").SemanticProfileId,
            "0.113 uses its own opening rules while remaining provisional");
        foreach (var (target, origin, semantics) in new[]
        {
            ("0.111.1", "0.111.0", RngSemanticProfileId.Modern110),
            ("0.115.0", "0.113.0", RngSemanticProfileId.Modern113)
        })
        {
            var adapted = RuntimeVersionCompatibility.Resolve(target);
            Check(adapted.IsReleaseSupported && adapted.RuntimeAccepted && !adapted.RequiresCompatibilityWarning &&
                adapted.AllowsProductionSearch && adapted.DetectedVersion == target && adapted.ReferenceVersion == origin &&
                adapted.RulesAdaptedThroughVersion == target && adapted.SemanticProfileId == semantics,
                $"The release supports {target} and labels its inherited {origin} rules by the adapted patch");
        }
        var old111 = RuntimeVersionCompatibility.Resolve("0.111.0");
        Check(old111.RuntimeAccepted && !old111.IsReleaseSupported && old111.RulesAdaptedThroughVersion == "0.111.1",
            "An older accepted version retains its own status under the stable rule line");
        var old114 = RuntimeVersionCompatibility.Resolve("0.114.0");
        Check(old114.IsReleaseSupported && old114.RuntimeAccepted && old114.AllowsProductionSearch &&
            !old114.RequiresCompatibilityWarning && old114.GameVersionIdentity.ExactVersion == "0.114.0" &&
            old114.RulesAdaptedThroughVersion == "0.115.0" && old114.SemanticProfileId == RngSemanticProfileId.Modern113 &&
            old114.EvidenceCode == "release-adapted:0.114.0->rules:0.113.0:Modern113",
            "0.114 stays supported with its original audit evidence under the newer beta rule line");
        var old1131 = RuntimeVersionCompatibility.Resolve("0.113.1");
        Check(!old1131.IsReleaseSupported && old1131.RuntimeAccepted && !old1131.RequiresCompatibilityWarning &&
            old1131.ReferenceVersion == "0.113.0" && old1131.EvidenceCode == "previous-release-adapted:0.113.1->rules:0.113.0",
            "0.113.1 remains accepted under its previous release evidence");
        var adapted114Example = RuntimeVersionCompatibility.AdaptedRelease(opening113 with { RulesAdaptedThroughVersion = "0.114.0" });
        Check(adapted114Example.IsReleaseSupported && adapted114Example.DetectedVersion == "0.114.0" &&
            adapted114Example.RulesAdaptedThroughVersion == "0.114.0" && adapted114Example.ReferenceVersion == "0.113.0" &&
            adapted114Example.SemanticProfileId == RngSemanticProfileId.Modern113,
            "A future release can explicitly adapt the existing 113 implementation to 114 without relabeling its origin");
        Check(!RuntimeVersionCompatibility.Resolve("unknown").IsReleaseSupported &&
            RuntimeVersionCompatibility.Resolve("0.107.1").RulesAdaptedThroughVersion == string.Empty,
            "An undetected or archived version is never labeled as an active adapted rule set");
        foreach (string futureVersion in new[] { "0.113.9", "0.114.1", "0.115.1", "1.0.0" })
        {
            var future = RuntimeVersionCompatibility.Resolve(futureVersion);
            Check(future.IsProvisional && future.AllowsProductionSearch && !future.RuntimeAccepted &&
                future.SupportKind == RuntimeVersionSupportKind.LatestKnownFallback &&
                future.GameVersionIdentity.ExactVersion == futureVersion &&
                future.ReferenceVersion == RuntimeVersionCompatibility.LatestKnownProfileVersion &&
                !future.IsReleaseSupported && future.RulesAdaptedThroughVersion == "0.115.0" &&
                future.SemanticProfileId == opening113.SemanticProfileId &&
                RuntimeProfilePolicies.UsesChildStreamShuffle(future.SemanticProfileId),
                $"Unknown later version {futureVersion} inherits the latest known rules without claiming validation");
        }
        Check(resolution.SemanticProfileId == RngSemanticProfileId.Modern110 &&
            resolution.RulesAdaptedThroughVersion == "0.111.1" &&
            resolution.ReferenceVersion == RuntimeVersionCompatibility.Beta111Version,
            "An unknown version before the 0.113 rule change retains the earlier rules");
        Check(Base34SeedEnumerator.ZeroSeed(Beta111Profile.Instance) == "000000000000" &&
              new Base34SeedEnumerator(Beta111Profile.Instance, "000000000000").SeedAt(1) == "000000000001",
            "Supported seed enumeration is unchanged");

        var character = BaseGameModelKeys.Characters.Silent;
        var draft = new WorkbenchSearchDraft(character, 10, SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault);
        var unsupported = ModRuntimeSnapshot.NotInitialized;
        var signature = SearchEnvironmentSignatureBuilder.Capture(unsupported);
        Check(!signature.CaptureComplete && signature.Fingerprint.Length == 0 &&
            signature.CaptureIssue.StartsWith(ProfileSeedGenerator.UnavailableCode), "Environment capture explicitly reports unavailable profile");
        Refuses(() => WorkbenchQueryCompiler.CompileAuthoredQuery(SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault,
            unsupported, character, 10, out _), "Query compiler");
        Refuses(() => draft.Compile(unsupported, out _), "Workbench compile");
        Refuses(() => NeowSearchUiCatalog.CaptureForPicker(unsupported, character, 10, 1, 0, null!), "N picker before runtime capture");
        Refuses(() => CombatRewardSearchUiCatalog.CaptureForPicker(unsupported, character, 10, 1, 0, null!), "C picker before runtime capture");

        foreach (IRuntimeProfile profile in new IRuntimeProfile[] { UnsupportedProfile.Instance,
            new BrokenProfile(12, ""), new BrokenProfile(0, "01"), new BrokenProfile(-1, "01"),
            new BrokenProfile(int.MaxValue, "01"), new BrokenProfile(12, "00"), new BrokenProfile(12, "#0"),
            new BrokenProfile(12, "01", false), new BrokenProfile(12, "01", Id: (RuntimeProfileId)999) })
        {
            Check(!ProfileSeedGenerator.TryCreateProbeSeed(profile, out string seed, out string issue) && seed.Length == 0 &&
                issue.StartsWith(ProfileSeedGenerator.UnavailableCode), "Invalid metadata has an explicit reason and no seed");
            Refuses(() => Base34SeedEnumerator.ZeroSeed(profile), "Probe seed");
            Refuses(() => new Base34SeedEnumerator(profile, "000000000000"), "Enumerator construction");
            Check(!SearchEnvironmentSignatureBuilder.Capture(unsupported with { Profile = profile }).CaptureComplete,
                "Invalid metadata cannot produce an environment identity");
        }

        var store = new SearchWorkspace(directory, false);
        store.EnsureEnvironment(new() { CaptureComplete = true, Fingerprint = "valid-fixture" });
        store.SaveWorkbench(draft);
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace("fixture", draft));
        var now = DateTimeOffset.UtcNow;
        var capture = new SearchPresetCapture(character, 10, null!, 0, SearchPresetProbabilitySnapshot.Unavailable(now),
            SearchPresetProvenance.Unknown("fixture", now), now) { Workbench = draft };
        var preset = store.Presets.SaveUserPreset("Keep this preset", "fixture notes", [], capture);
        store.FlushAll();
        string savedDraft = JsonSerializer.Serialize(store.LoadWorkbench());
        var before = Directory.GetFiles(Path.Combine(directory, "RolltheSpire2"), "*.json", SearchOption.AllDirectories)
            // Current environment diagnostics may change; authored data must not.
            .Where(path => Path.GetFileName(path) != "search_environment.json")
            .ToDictionary(path => path, File.ReadAllText);
        store.EnsureEnvironment(signature);
        store.FlushAll();
        Check(!store.EnvironmentResetOccurred && JsonSerializer.Serialize(store.LoadWorkbench()) == savedDraft && store.RecentQueries.Count == 1 &&
            store.Presets.GetAll().Any(p => p.Id == preset.Id), "Unavailable profile preserves loaded draft, history and preset");
        Check(before.All(pair => File.ReadAllText(pair.Key) == pair.Value), "Failed environment capture does not overwrite authored/history JSON");
        var reopened = new SearchWorkspace(directory, false);
        reopened.EnsureEnvironment(signature);
        Check(reopened.LoadWorkbench() is not null && reopened.RecentQueries.Count == 1 &&
            reopened.Presets.GetAll().Any(p => p.Id == preset.Id), "Saved data remains readable after reopening and applying unavailable-profile environment capture");
        Console.WriteLine($"RUNTIME_VERSION_PROFILE PASS checks={checks};managedOnly=true;AndroidAcceptancePending=true");
        return 0;
    }

    private static void CheckRequestSupportScope(Action<bool, string> check)
    {
        var full = new RequestUnlockEvidence(RequestFactSource.ExplicitRequest, Vanilla111EpochBaseline.EpochIds,
            true, [new ModelKey("ENCOUNTER", "DECLARED")], 7, "ExplicitSeatFixture");
        var discovery = new RequestDiscoveryEvidence(RequestFactSource.ExplicitRequest,
            [new ModelKey("ACT", "OVERGROWTH")], true, "ExplicitDiscoveryFixture");
        var evidence = new RequestSupportEvidence(true, [], "LoadedModsFixture", full, discovery);
        RuntimeContextAuthoritySnapshot Context(RequestSupportEvidence? facts = null, string version = "0.111.0", int count = 1,
            ModelKey? character = null) => new(CharacterIdentity.FromKey(character ?? BaseGameModelKeys.Characters.Silent),
                10, 0, count, true, true, true, 4, 2, version, RuntimeProfileId.Beta111, true, null, "sts2",
                SourceAuthority.OfficialRuntimeExact, SnapshotCompleteness.Complete, IdentityResolutionStatus.Exact,
                predictionGameMode: count == 1 ? WorldGameMode.Singleplayer : WorldGameMode.Multiplayer,
                predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest, supportEvidence: facts);
        var baseline = Context(evidence);
        var serializedScope = JsonSerializer.Deserialize<RequestSupportAssessment>(JsonSerializer.Serialize(baseline.SupportScope))!;
        check(serializedScope.BaselineGameVersion == "0.111.0" && serializedScope.PlayerOperationCondition == "UnderDeclaredPlayerOperations",
            "Saved scope retains its own frozen baseline version and declared operations qualification");
        check(baseline.SupportScope.State == RequestSupportScopeState.WithinDeclaredBaseline,
            "Complete request evidence describes declared baseline membership conditional on player operations");
        check(Context().SupportScope.State == RequestSupportScopeState.Unknown,
            "Vanilla character, exact profile and character pool booleans cannot invent missing request environment evidence");
        check(Context(evidence with { LoadedModsInspected = false }).SupportScope.State == RequestSupportScopeState.Unknown,
            "Unavailable Mod inspection stays unknown despite exact model inputs");
        var modded = Context(evidence with { LoadedOtherMods = [new("OtherMod", "1.0")] });
        check(modded.SupportScope.State == RequestSupportScopeState.OutsideDeclaredBaseline && modded.CanUseCurrentModel,
            "Loaded other Mod remains outside commitment while existing model remains usable");
        check(Context(evidence, count: 2).SupportScope.State == RequestSupportScopeState.OutsideDeclaredBaseline,
            "Party request stays outside solo commitment even with explicit fully unlocked seats");
        var partial = full with { RevealedEpochs = full.RevealedEpochs.Remove("EVENT3_EPOCH") };
        check(Context(evidence with { Unlock = partial }).SupportScope.Reasons.Contains("RequestEpochNotUnlocked:EVENT3_EPOCH"),
            "Actual missing request Epoch wins over full account-like card pool booleans");
        var missing = full with { Complete = false };
        check(Context(evidence with { Unlock = missing }).SupportScope.State == RequestSupportScopeState.Unknown,
            "Missing actual request Epoch capture never defaults to full unlock");
        check(Context(evidence, version: "0.112.0").SupportScope.State == RequestSupportScopeState.OutsideDeclaredBaseline,
            "Future semantic profile reuse cannot extend the declared 0.111.0 commitment");
        check(Context(evidence, version: "unknown").SupportScope.State == RequestSupportScopeState.Unknown,
            "Unknown exact game version is unknown scope, not rejection");
        check(Context(evidence, character: new ModelKey("CHARACTER", "MODDED")).SupportScope.State == RequestSupportScopeState.OutsideDeclaredBaseline,
            "Modded character identity is outside commitment even if legacy IsVanilla field says true");
        check(Context(evidence with { Discovery = RequestDiscoveryEvidence.Unknown }).SupportScope.State == RequestSupportScopeState.WithinDeclaredBaseline,
            "Unknown discovery does not redefine full Epoch unlock or baseline scope; model owns required discovery facts");
        check(Context(evidence with { Discovery = discovery with { Acts = [] }, Unlock = full with { SeenEncounters = [] } }).SupportScope.State == RequestSupportScopeState.WithinDeclaredBaseline,
            "Partial discovered Acts and seen encounters are separate from full Epoch unlock");
        check(ReferenceEquals(baseline.WithEffectAuthority(null).SupportEvidence, evidence) &&
            ReferenceEquals(baseline.WithWorldAuthority(null).SupportEvidence, evidence) &&
            ReferenceEquals(baseline.WithEffectAuthority(null).SupportScope, baseline.SupportScope) &&
            ReferenceEquals(baseline.WithWorldAuthority(null).SupportScope, baseline.SupportScope),
            "Replacing simulation DTOs preserves the frozen request support evidence");
        check(baseline.SupportEvidence.Unlock.NumberOfRuns == 7 && baseline.SupportEvidence.Unlock.RevealedEpochs.SequenceEqual(Vanilla111EpochBaseline.EpochIds) &&
            baseline.SupportEvidence.Discovery.Source == RequestFactSource.ExplicitRequest,
            "Actual unlock/discovery primitives and source are retained without substituting account or all state");
    }

    private static void CheckEffectCatalogRules(Action<bool, string> check)
    {
        var modern = RuntimeProfilePolicies.EffectCatalogRules(RuntimeProfileId.Beta111);
        check(ReferenceEquals(modern, RuntimeProfilePolicies.EffectCatalogRules(RuntimeProfileId.Beta110)),
            "Audited compatible pool mechanisms share rules without sharing game-version evidence");
        var future = RuntimeVersionCompatibility.Resolve("0.112.0");
        var later = RuntimeVersionCompatibility.Resolve("0.115.1");
        check(RuntimeProfilePolicies.SupportsPredictorSeedInitialization(later) &&
              RuntimeProfilePolicies.UsesInheritedDrawingRules(later) &&
              later.GameVersionIdentity.ExactVersion == "0.115.1",
            "A later ordinary build can draw with 0.114 rules and retains its detected version");
        check(ReferenceEquals(modern, RuntimeProfilePolicies.EffectCatalogRules(future.ProfileId)) &&
              future.IsProvisional && !RuntimeProfilePolicies.SupportsPredictorSeedInitialization(future),
            "Shared future mechanism selection preserves uncertainty and the full-seed support boundary");
        check(modern.IsGeneratedCurseEligible(true) == true && modern.IsGeneratedCurseEligible(false) == false &&
              modern.IsGeneratedCurseEligible(null) is null,
            "Missing modifier eligibility is unknown, not an invented eligible or excluded fact");
        NeowEffectCardSnapshot Card(string entry, bool? eligible) =>
            new(entry, new("CARD", entry), 0, EffectCardRarity.Curse,
                EffectCardType.Curse, false, false, false, false, true,
                CanBeGeneratedByModifiers: eligible);
        var cards = new[] { Card("Z_CURSE", true), Card("A_CURSE", true), Card("NO", false) };
        var ordered = modern.BuildGeneratedCursePool(cards, true, out bool exact);
        check(exact && ordered!.Select(key => key.Entry).SequenceEqual(new[] { "A_CURSE", "Z_CURSE" }),
            "Generated curses preserve official ModelId ordering and modifier filtering");
        var partial = modern.BuildGeneratedCursePool(cards.Append(Card("UNKNOWN", null)).ToArray(), true, out exact);
        check(!exact && partial!.SequenceEqual(ordered!),
            "Unknown eligibility retains known independent curses but cannot establish pool completeness");
        check(modern.BuildGeneratedCursePool(null, true, out exact) is null && !exact,
            "A missing observed pool is not supplied by the selected mechanism");
    }

    private sealed record BrokenProfile(int SeedLength, string SeedAlphabet, bool SupportsSeedRng = true,
        RuntimeProfileId Id = RuntimeProfileId.Beta111) : IRuntimeProfile
    {
        public RuntimeProfileId ProfileId => Id;
        public RuntimeCapability Capability => RuntimeCapability.SeedAnalysisTypedNeowEffects;
        public bool TryCanonicalizeSeed(string rawSeed, out string canonicalSeed, out string issue) =>
            Beta111Profile.Instance.TryCanonicalizeSeed(rawSeed, out canonicalSeed, out issue);
        public ulong ComputeRootSeed(string seed) => throw new NotSupportedException();
        public ulong DeriveNamedStreamSeed(ulong root, string name) => throw new NotSupportedException();
        public ulong DeriveEventStreamSeed(ulong root, int slot, string entry) => throw new NotSupportedException();
    }
}
