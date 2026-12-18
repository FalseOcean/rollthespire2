using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Profiles;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Tests.FastSearch;

internal static class CompatibilityReferenceChecks
{
    // Preserve the distinct archived-profile identity/uncertainty fixture from R1;
    // current profile/version selection vectors remain in tests/seed-vectors.
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string issue) { checks++; if (!value) throw new Exception(issue); }
        var character = CharacterIdentity.FromKey(BaseGameModelKeys.Characters.Silent);
        var authority = RuntimeContextAuthorityCapture.CaptureAuditedVanillaAllUnlocks(character, 10, "0.107.1", RuntimeProfileId.Stable107);
        var detection = new GameVersionDetection("v0.107.1", "0.107.1", "v0.107.1", "CompatibilityReference", true, "");
        Check(SeedPredictionRequest.TryCreate(" H0T0Z0S23C ", character, 10, 1, 0, authority, true, out var request, out var error), error.ToString());
        var facts = Stable107PredictionProfile.Instance.Observe(request!, detection);
        var document = SeedPredictionDocument.FromFacts(facts);
        var choices = document.Sections.SelectMany(s => s.NeowChoices).ToArray();
        Check(RuntimeProfileRegistry.Select(detection).ProfileId == RuntimeProfileId.Unsupported, "Archived profile became Production selectable");
        Check(document.ProfileId == RuntimeProfileId.Stable107 && document.PredictorId == "Stable107AnalysisProfile", "Version binding");
        Check(choices.Select(c => c.RelicKey).SequenceEqual(new[] { BaseGameModelKeys.Relics.SmallCapsule, BaseGameModelKeys.Relics.WingedBoots, BaseGameModelKeys.Relics.NeowsBones }), "Stable107 golden identity/order");
        Check(choices.All(c => c.IdentityPrecision == PredictionPrecision.Exact), "Identity precision");
        Check(choices[0].EffectPrecision == PredictionPrecision.Unknown && choices[2].EffectPrecision == PredictionPrecision.Unknown, "Missing effect authority became exact");
        Check(choices[1].EffectPrecision == PredictionPrecision.Partial, "Future route precision");
        Check(document.Context.ProfileId == RuntimeProfileId.Stable107 && document.Context.CharacterKey == character.CharacterKey && document.Context.Ascension == 10, "Immutable context");
        var options = RolltheSpire2.Infrastructure.Snapshots.ProductionSearchReplay.JsonOptions;
        var serialized = System.Text.Json.JsonSerializer.SerializeToElement(document, options);
        Check(serialized.GetProperty("AnalyzerId").GetString() == "Stable107AnalysisProfile", "Historical predictor wire identity");
        Check(!serialized.TryGetProperty("PredictorId", out _), "Internal rename leaked into document schema");
        var candidate = new RolltheSpire2.Search.Contracts.SearchCandidate(
            document.CanonicalSeed, document.ProfileId, character.CharacterKey, 10, "fixture", authority,
            RolltheSpire2.Search.Contracts.SearchQueryEvaluation.Match()) { Facts = facts };
        var candidateJson = System.Text.Json.JsonSerializer.SerializeToElement(candidate, options);
        Check(candidateJson.TryGetProperty("Evaluation", out _) && !candidateJson.TryGetProperty("AnalysisRequest", out _), "Candidate carries final evaluation independently of analysis request");
        Check(!candidateJson.TryGetProperty("PredictionRequest", out _), "Internal rename leaked into candidate schema");
        CheckModernPatchPrediction(Check);
        CheckOrdinaryPools(Check);
        Console.WriteLine($"CompatibilityReference checks={checks};PASS");
        return 0;
    }

    private static void CheckOrdinaryVariant(RuntimeContextAuthoritySnapshot capture, Action<bool, string> check)
    {
        string resource = $"RolltheSpire2.OrdinarySearch.{capture.GameVersion}-{OrdinarySearchData.VariantFile(capture.Character.CharacterKey, false)}.br";
        using var stream = typeof(OrdinarySearchData).Assembly.GetManifestResourceStream(resource)!;
        var variants = OrdinarySearchData.Read<OrdinarySearchData.Variants>(stream);
        var expected = JsonObject.Create(variants.Template)!;
        var changes = variants.Changes[OrdinarySearchData.VariantKey(1, 0, capture.Ascension)];
        check(changes.Length > 0, "Ordinary reference exercises changed members");
        foreach (var change in changes)
        {
            JsonNode parent = expected;
            foreach (string member in change.Path[..^1]) parent = parent[member]!;
            parent[change.Path[^1]] = JsonNode.Parse(change.Value.GetRawText());
        }
        var options = ProductionSearchReplay.JsonOptions;
        var reference = expected.Deserialize<RuntimeContextAuthoritySnapshot>(options);
        check(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(reference, options),
            JsonSerializer.SerializeToElement(capture, options)), "Ordinary seat matches the complete template with its native changes");
    }

    private static void CheckOrdinaryPools(Action<bool, string> check)
    {
        const string version = "0.115.0";
        var role = BaseGameModelKeys.Characters.Ironclad;
        if (!OrdinarySearchData.TryGet(version, out var data) || !OrdinarySearchData.TryGet("0.114.0", out var older))
            throw new InvalidOperationException("Missing ordinary pool fixtures");
        var first = data.Solo(role, 0);
        var next = data.Solo(role, 9);
        var effects = first.EffectAuthority!;
        var party = data.Party([role, role], 9);
        var left = party.Players[0].EffectAuthority!;
        var right = party.Players[1].EffectAuthority!;
        check(ReferenceEquals(first.CaptureOrigin, first) && ReferenceEquals(next.CaptureOrigin, next),
            "Restored pools must belong to the original capture");
        check(ReferenceEquals(effects.CharacterRewardPool, next.EffectAuthority!.TransformPool) &&
            ReferenceEquals(effects.ColorlessRewardPool, next.EffectAuthority.MerchantColorlessOrderedPool) &&
            ReferenceEquals(left.OtherCharacterPools, right.OtherCharacterPools), "Native ordered pools should be reused");
        check(!ReferenceEquals(left.CharacterRewardPool, effects.CharacterRewardPool) &&
            !ReferenceEquals(older.Solo(role, 0).EffectAuthority!.CharacterRewardPool, effects.CharacterRewardPool),
            "Keep separate sources for multiplayer and older versions");
        check(!OrdinarySearchData.TryGet("0.115.1-unknown", out _), "No nearest-version substitution");
        CheckOrdinaryVariant(next, check);

        // A new native source can change a single projection in its template or one
        // seat's delta. Preserve the exact positions, missing lists and progress.
        Stream Open(string file) => typeof(OrdinarySearchData).Assembly.GetManifestResourceStream(
            $"RolltheSpire2.OrdinarySearch.{version}-{file}.br")!;
        using var header = Open("header");
        var isolated = new OrdinarySearchData(OrdinarySearchData.Read<OrdinarySearchData.Header>(header), name =>
        {
            using var original = Open(name);
            var packet = OrdinarySearchData.Read<OrdinarySearchData.Variants>(original);
            var template = JsonObject.Create(packet.Template)!;
            var shop = template["EffectAuthority"]!["MerchantColorlessOrderedPool"]!.AsArray();
            var firstKey = shop[0]!["CardKey"]!.GetValue<string>();
            shop[0]!["CardKey"] = shop[1]!["CardKey"]!.GetValue<string>();
            shop[1]!["CardKey"] = firstKey;
            string key = OrdinarySearchData.VariantKey(2, 1, 9);
            var unlock = template["SupportEvidence"]!["Unlock"]!["RevealedEpochs"]!.AsArray();
            packet.Changes[key] = [.. packet.Changes[key],
                new(["EffectAuthority", "TransformPool"], JsonSerializer.SerializeToElement<object?>(null)),
                new(["SupportEvidence", "Unlock", "RevealedEpochs"], JsonSerializer.SerializeToElement(unlock.Skip(1)))];
            var bytes = new MemoryStream();
            using (var stream = new System.IO.Compression.BrotliStream(bytes, System.IO.Compression.CompressionLevel.Fastest, true))
                JsonSerializer.Serialize(stream, packet with { Template = JsonSerializer.SerializeToElement(template) });
            bytes.Position = 0;
            return bytes;
        });
        var changed = isolated.Party([role, role], 9).Players;
        var changedEffects = changed[0].EffectAuthority!;
        check(changedEffects.MerchantColorlessOrderedPool![0].CardKey == left.MerchantColorlessOrderedPool![1].CardKey &&
            changedEffects.ColorlessRewardPool![0].CardKey == left.ColorlessRewardPool![0].CardKey,
            "Same-size shop reorder was hidden by a reward pool");
        check(changed[1].EffectAuthority!.TransformPool is null && changedEffects.TransformPool is not null &&
            changed[1].SupportEvidence.Unlock.RevealedEpochs.Length + 1 == changed[0].SupportEvidence.Unlock.RevealedEpochs.Length,
            "Personal change borrowed an unavailable pool or another seat's progress");
    }

    private static void CheckModernPatchPrediction(Action<bool, string> check)
    {
        const string seed = "000000000001"; // Native 0.113.0 opening includes Phial Holster.
        if (!OrdinarySearchData.TryGet("0.113.0", out var ordinary))
            throw new InvalidOperationException("Missing ordinary search data for the reference game version");
        var captured = ordinary.Solo(BaseGameModelKeys.Characters.Ironclad, 10);
        CheckOrdinaryVariant(captured, check);
        // Hold the item pools fixed so the combined Neow and reward report exercises both evidence sources.
        var world = captured.WorldAuthority!;
        SearchContext Context(string version)
        {
            var authority = Beta110FastSearchFixtureAuthority.CreateBeta111(captured.Character.CharacterKey, 10, 0, 1, version)
                .WithEffectAuthority(captured.EffectAuthority).WithWorldAuthority(world);
            var detection = new GameVersionDetection(version, version, "beta", "CompatibilityReference", true, "");
            return new SearchContext(RuntimeProfileId.Beta111, captured.Character.CharacterKey, 10, authority, detection,
                SearchEvaluationAssumptions.BroadDefault);
        }
        SeedPredictionFacts Observe(string version)
        {
            var context = Context(version);
            var authority = context.Authority;
            if (!SeedPredictionRequest.TryCreate(seed, authority.Character, 10, 1, 0, authority, null,
                SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards, true, out var request, out var error))
                throw new InvalidOperationException(error.ToString());
            return RuntimeProfileRegistry.Observe(context.Detection, request!);
        }

        var reference = Observe("0.113.0");
        var patch = Observe("0.113.1");
        var offers = patch.Neow?.Choices.Select(choice => choice.RelicKey).ToArray() ?? [];
        check(patch.Neow?.IdentityPrecision == PredictionPrecision.Exact && offers.Length == 3 &&
            offers.Contains(BaseGameModelKeys.Relics.PhialHolster) &&
            reference.Neow is { } opening && offers.SequenceEqual(opening.Choices.Select(choice => choice.RelicKey)),
            "The accepted patch preserves the Modern113 opening and its ordered choices");
        check(patch.Warnings.All(w => w.Code != PredictionWarningCode.UnverifiedVersionFallback) &&
            Observe("0.113.9").Warnings.Any(w => w.Code == PredictionWarningCode.UnverifiedVersionFallback),
            "Only the unknown later patch warns about provisional reuse");
        check(patch.Diagnostics.Single(d => d.Code == PredictionDiagnosticCodes.RuntimeAuditFingerprint).Value ==
            RuntimeVersionCompatibility.Resolve("0.113.1").EvidenceCode,
            "The accepted patch records its own version evidence under the shared adapter");
        check(patch.Diagnostics.Single(d => d.Code == "reward-adapter-audit-fingerprint").Value ==
            RuntimeProfilePolicies.Beta111AuditFingerprint, "The combined report identifies the reward adapter's separate audit");

        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
        var absent = new[] { BaseGameModelKeys.Relics.NewLeaf, BaseGameModelKeys.Relics.LargeCapsule,
            BaseGameModelKeys.Relics.NeowsBones, BaseGameModelKeys.Relics.SmallCapsule }.First(key => !offers.Contains(key));
        foreach (string version in new[] { RuntimeVersionCompatibility.SupportedBetaVersion, "0.114.0", "1.0.0" })
        foreach (var (target, expected) in new[] { (BaseGameModelKeys.Relics.PhialHolster, SearchDisposition.Match), (absent, SearchDisposition.NoMatch) })
        {
            var query = SearchQuery.Empty with { LegacyNeow = LegacyNeowSemanticConstraints.Empty with { NeowRelics = new([target], [], []) } };
            var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, Context(version)), new(seed, 1, 1, 1));
            check(prepared.Success, $"Production search admission on {version}: {prepared.Issue}");
            var result = ProductionExactSearchEvaluator.Evaluate(prepared.Plan!.Model, input);
            check(result.Evaluation.Disposition == expected, $"Exact opening on {version} for {target} should be {expected}");
        }
    }
}
