using System.Text.Json;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class CustomRunSearchChecks
{
    internal static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("CustomRunSearch", "0.114.0");
        const string seed = "4CP88N3L2EHD";
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed);
        var query = SearchQuery.Empty with {
            CustomRun = new("Standard", [new("VINTAGE"), new("BIG_GAME_HUNTER")]),
            StandardMaps = [new(1, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 1)]
        };
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Silent, 0, query,
            AncientOptionConditionProfile.BroadDefault) { UseFullUnlocks = true };
        PreparedSearch Prepare(WorkbenchSearchDraft source)
        {
            var result = SearchPreparationCompiler.Compile(source.Compile(runtime, out _), new(seed, 1, 1, 1));
            return result.Plan ?? throw new InvalidOperationException("custom search admission: " + result.Issue);
        }
        WorkbenchSearchDraft Potion(CombatPotionSlotRequirement requirement) => draft with { Query = query with {
            CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new(requirement, null)])
        } };
        var positive = Potion(CombatPotionSlotRequirement.DropAny);
        var negative = Potion(CombatPotionSlotRequirement.NoDrop);
        var a = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(positive).Model, input);
        var b = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(negative).Model, input);
        if (b.IsMatch) (a, b, positive) = (b, a, negative);
        Check(a.IsMatch && b.Evaluation.Disposition == SearchDisposition.NoMatch,
            $"complementary potion targets: {a.Evaluation.Disposition} {a.FailureCode} / {b.Evaluation.Disposition} {b.FailureCode}");
        var first = a.Evaluation.Evidence.Single(e => e.Code == "CustomRun.CombatReward" && e.Ordinal == 1);
        var relic = first.OrderedOptionKeys!.Single(k => k.Category == "RELIC");
        var combined = positive with { Query = positive.Query with {
            CombatRelicRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [relic])
        } };
        var json = SearchPresetStore.CreateJsonOptions();
        var restored = JsonSerializer.Deserialize<WorkbenchSearchDraft>(JsonSerializer.Serialize(combined, json), json)!;
        var plan = Prepare(restored);
        var active = restored.ForNewSearch();
        var mapOnly = Prepare(active);
        var mapHit = ProductionExactSearchEvaluator.EvaluateCandidate(mapOnly.Model, input);
        Check(mapHit.IsMatch && mapHit.Evaluation.Evidence.Any(e => e.Code.StartsWith("StandardActMap.")) &&
            mapHit.Evaluation.Evidence.All(e => e.Code != "CustomRun.CombatReward") &&
            active.Query.CombatRelicRewards is null && active.Query.CombatPotionRewards is null &&
            mapOnly.Model.CompiledSearch.SemanticFingerprint != plan.Model.CompiledSearch.SemanticFingerprint,
            "new hunter search evaluates the modified map while the archived reward request keeps a separate identity");
        var eventAndRewards = restored with { Query = restored.Query with {
            FirstActUnknownEventPrefixCount = 1, CombatCardExclusion = new(3, [new("CARD", "ACROBATICS")]) } };
        var eventOnly = eventAndRewards.ForNewSearch();
        var eventReference = draft with { Query = query with { FirstActUnknownEventPrefixCount = 1 } };
        Check(eventOnly.Query.CombatCardExclusion == null && Prepare(eventOnly).Model.CompiledSearch.SemanticFingerprint ==
            Prepare(eventReference).Model.CompiledSearch.SemanticFingerprint,
            "the first question-mark event and map use the same plan as authoring both without any reward filters");
        Check(plan.Model.CompiledSearch.SemanticFingerprint == Prepare(combined).Model.CompiledSearch.SemanticFingerprint,
            "saved query restored the same map, relic, potion and configuration");
        Check(a.Evaluation.Evidence.Any(e => e.Code.StartsWith("StandardActMap.")), "map evidence retained with battle evidence");
        var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
        SearchContinuationSnapshot checkpoint;
        try
        {
            session.Completion.GetAwaiter().GetResult();
            Check(session.TryReadCandidate(out var hit) && hit?.Evaluation.Disposition == SearchDisposition.Match &&
                hit.Seed == seed, "player search delivery: " + session.GetProgress().FailureCode);
            checkpoint = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(session.CaptureContinuation()))!;
        }
        finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var changed = Prepare(restored with { Query = restored.Query with { CustomRun = new("Standard", [new("VINTAGE")]) } });
        bool UsesStandardMap(PreparedSearch prepared) => FamilyExecutionCoordinator.CreateRegisteredFamilies(prepared, gpuAvailable: false)
            .Any(f => f.FamilyId == StandardMapFamily.Id);
        Check(!UsesStandardMap(plan) && UsesStandardMap(changed), "map fast filter requires ordinary map generation");
        var flight = Prepare(restored with { Query = restored.Query with { CustomRun = new("Standard", [new("VINTAGE"), new("FLIGHT")]) } });
        Check(!UsesStandardMap(flight), "ordinary route filter cannot reject a legal flight across printed paths");
        Check(SearchContinuationIdentity.For(changed) != checkpoint.ContinuationFingerprint, "mode changes separate cursor histories");
        var resume = FamilyExecutionCoordinator.Start(Prepare(restored), gpuAvailable: false, continuation: checkpoint);
        try
        {
            resume.Completion.GetAwaiter().GetResult();
            Check(resume.TryReadCandidate(out var again) && again!.Seed == seed && !resume.TryReadCandidate(out _),
                "saved custom query delivers the unacknowledged result once");
            resume.AcknowledgeCandidate(seed);
            Check(resume.CaptureContinuation()!.UnreceivedOrdinals!.Count == 0, "receipt clears the delivery obligation");
        }
        finally { resume.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        // These opening and first-battle cards were read from native RewardsSet for this seed.
        var roster = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
        ModelKey[] opening = [new("CARD", "FIGHT_ME"), new("CARD", "SNAKEBITE")];
        ModelKey[] rewards = [new("CARD", "BREAKTHROUGH"), new("CARD", "ACROBATICS")];
        var both = draft with { Character = roster[0], Mode = RolltheSpire2.Core.World.Snapshots.WorldGameMode.Multiplayer,
            Version = 4, GameVersion = runtime.Detection.NormalizedVersion, Profile = runtime.Profile.ProfileId,
            Players = roster.Select((role, i) => new WorkbenchPlayerDraft(i, role,
                MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")).ToArray(),
            Query = query with { CustomRun = new("Standard", [new("DRAFT"), new("SPECIALIZED"), new("ALL_STAR"),
                new("CHARACTER_CARDS", "DEFECT"), new("HOARDER"), new("BIG_GAME_HUNTER")]),
                Players = roster.Select((role, i) => new PlayerOfferQuery(i, ModelKeySetFilter.Empty) {
                    Conditions = SearchQuery.Empty with { CustomOpeningCardGoals = [new("SPECIALIZED", false, [new(opening[i], 15)])],
                        CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[i]]) }
                }).ToArray() } };
        var joint = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(both).Model, input);
        var shelf = SearchQuery.Empty with { RelicShopSequenceConditions =
            [new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("RELIC", "BELT_BUCKLE")])] };
        var partyShelf = both with { Query = SearchQuery.Empty with { Players = roster.Select((_, i) =>
            new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = shelf }).ToArray() } };
        foreach (var source in new[] { draft with { Query = shelf }, partyShelf })
        {
            var ordinary = Prepare(source);
            var emptyLobby = Prepare(source with { Query = source.Query with { CustomRun = new("Standard", []) } });
            foreach (bool gpu in new[] { false, true })
            {
                string[] Filters(PreparedSearch request) => FamilyExecutionCoordinator.CreateRegisteredFamilies(request, gpu, true)
                    .Select(body => body.ConditionPerformance.PhysicalImplementationRevision).ToArray();
                var baseline = Filters(ordinary);
                Check(baseline.Length > 0 && baseline.SequenceEqual(Filters(emptyLobby)),
                    "empty Standard lobby retains the ordinary solo and party shelf filters");
            }
            Check(emptyLobby.Model.CompiledSearch.Context.Authority.WorldAuthority?.Beta109Generation?.CustomRunSkipsDiscovery == true,
                "an ordinary filter uses the observed lobby's boss discovery rules");
        }
        var prefix = shelf with { FirstActUnknownEventPrefixCount = 1, CustomRun = new("Standard", []) };
        var prefixBase = Prepare(draft with { Query = prefix }).Model.CompiledSearch.Context;
        foreach (int? runs in new int?[] { null, 0, 1 })
        {
            var world = prefixBase.Authority.WorldAuthority! with { EncounterNumberOfRuns = runs };
            var compiled = SearchCompiler.Compile(prefix, prefixBase with { Authority = prefixBase.Authority.WithWorldAuthority(world) });
            var request = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1)).Plan!;
            Check((InitialRoomsPlan.TryCompileUnknown(request.Model) != null) == (runs > 0) &&
                FamilyExecutionCoordinator.CreateRegisteredFamilies(request, false).Any(f => f.FamilyId == RelicFamily.Id),
                "first-run uncertainty affects only the ordinary question-room prefilter");
        }
        var activeParty = both.ForNewSearch();
        var legacy = both with { Query = both.Query with { Players = both.Query.Players.Select(p => p with
            { Conditions = p.Conditions with { CustomOpeningCardGoals = [..p.Conditions.CustomOpeningCardGoals!,
                new(null, false, [new(opening[p.Slot], 1000)])] } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(legacy).Model, input).Evaluation.Disposition == SearchDisposition.NoMatch &&
            Prepare(legacy.ForNewSearch()).Model.CompiledSearch.SemanticFingerprint == Prepare(activeParty).Model.CompiledSearch.SemanticFingerprint,
            "archived combined targets still reject a mismatch; a new search uses only the two source-specific requests");
        Check(activeParty.Query.Players.All(p => p.Conditions.CombatCardRewards == null &&
                p.Conditions.CustomOpeningCardGoals is { Length: 1 }) &&
            ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(activeParty).Model, input).IsMatch &&
            both.Query.Players.All(p => p.Conditions.CombatCardRewards != null),
            "new hunter party search retains both seat-specific opening goals and the shared map");
        Check(joint.IsMatch, "two seats with different opening and battle cards, one shared map: " + joint.FailureCode);
        var shared = SharedSearchConditions.From(both).ToDraft().BindPresetIntent(runtime, _ =>
            (MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable(), "AssumedFullyUnlocked"));
        var sharedPlan = Prepare(shared);
        Check(sharedPlan.Model.CompiledSearch.SemanticFingerprint == Prepare(both).Model.CompiledSearch.SemanticFingerprint &&
            ProductionExactSearchEvaluator.EvaluateCandidate(sharedPlan.Model, input).IsMatch, "shared preset reproduces opening, map and battle");
        var partySession = FamilyExecutionCoordinator.Start(sharedPlan, gpuAvailable: false);
        try
        {
            partySession.Completion.GetAwaiter().GetResult();
            if (!partySession.TryReadCandidate(out var hit) || hit is null) throw new InvalidOperationException("missing party result");
            var row = SearchResultProjection.FromCandidate(hit, "custom-opening");
            var bookmark = SeedLibraryResultProvenance.From(row, null);
            var saved = JsonSerializer.Deserialize<SeedLibraryResultProvenance>(JsonSerializer.Serialize(bookmark, json), json)!;
            var awards = saved.CustomOpening ?? throw new InvalidOperationException("lost opening choices");
            foreach (int seat in new[] { 1, 2 })
            {
                var rounds = awards.Where(group => group.Seat == seat && group.Source == "DRAFT").ToArray();
                Check(rounds.Length == 10 && rounds.All(group => group.Offered is { Length: 3 } &&
                    group.Taken.Length == 3 && group.Taken.Distinct().Count() == 1 && group.Offered.Contains(group.Taken[0])),
                    "one legal choice, tripled by Hoarder, in every saved Draft round");
                Check(awards.Single(group => group.Seat == seat && group.Source == "SPECIALIZED").Taken
                    .SequenceEqual(Enumerable.Repeat(opening[seat - 1].Entry, 15)), "both saved seat-specific Specialized awards");
            }
            var detail = new Godot.VBoxContainer();
            try
            {
                var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13("en");
                RolltheSpire2.Ui.Components.SearchResultValidationDisplay.AddReason(detail, saved, RolltheSpire2.Ui.Theme.WorkspacePalette.MainPanel, text);
                var button = detail.GetChildren().OfType<Godot.Button>().Single(b => b.Text == text.Get("query.custom.opening_result"));
                button.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                Check(detail.GetChildren().OfType<Godot.Label>().Any(l => l.Visible && l.Text.Contains("Round 10") &&
                    l.Text.Contains("P2") && l.Text.Contains("×15")), "the collapsed per-seat opening can be read from the saved favorite");
            }
            finally { detail.Free(); }
        }
        finally { partySession.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var wrong = both with { Query = both.Query with { Players = both.Query.Players.Select(p => p.Slot == 0 ? p :
            p with { Conditions = p.Conditions with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[0]]) } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(wrong).Model, input).Evaluation.Disposition == SearchDisposition.NoMatch,
            "P1's card cannot satisfy P2");
        var stale = SearchPreparationCompiler.Compile((combined with { Query = combined.Query with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[0]]) } }).Compile(runtime, out _), new(seed, 1, 1, 1));
        Check(!stale.Success && stale.Issue.Contains("VintageReplacesCards"), "stale positive card requirement rejected before scanning");
        Console.WriteLine($"CUSTOM_RUN_SEARCH_PASS seed={seed}; firstRelic={relic}; potion={positive.Query.CombatPotionRewards!.Slots[0].Requirement}; map=Act1ReachableElite; party={opening[0]}+{rewards[0]}/{opening[1]}+{rewards[1]}; sharedPreset=true");
        return 0;
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }
}
