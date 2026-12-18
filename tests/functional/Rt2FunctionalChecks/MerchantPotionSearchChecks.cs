using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Workspace;

internal static class MerchantPotionSearchChecks
{
    private const string Seed = "000000000001";
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("MERCHANT_POTION " + why);
    }

    internal static void Run(ModRuntimeSnapshot runtime, OrdinarySearchData data, Action<RunState> bind)
    {
        var version = runtime.Detection.NormalizedVersion;
        var role = BaseGameModelKeys.Characters.Ironclad;
        var authority = data.Solo(role, 0);
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, Seed);
        var shops = NormalMerchantPotionProjector.Project(input.RootHash, authority).Merchants;
        var first = shops[0].Slots;
        var later = shops[1].Slots.First(s => !first.Any(f => f.Key == s.Key));
        var chosen = first[2];
        var draft = new WorkbenchSearchDraft(role, 0, SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault)
            { UseFullUnlocks = true, Environment = SeedSearchEnvironment.Ordinary };
        WorkbenchSearchDraft With(params MerchantPotionCondition[] rows) =>
            draft with { Query = draft.Query with { MerchantPotionConditions = rows } };
        PreparedSearch Prepare(WorkbenchSearchDraft d)
        {
            var result = SearchPreparationCompiler.Compile(d.Compile(runtime, out _), new(Seed, 1, 1, 1));
            return result.Plan ?? throw new InvalidOperationException("MERCHANT_POTION admission: " + result.Issue);
        }
        SearchQueryEvaluation Evaluate(WorkbenchSearchDraft d) =>
            ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(d).Model, input).Evaluation;
        var single = With(new MerchantPotionCondition(1, 1, chosen.Key));
        var positive = With(new(1, 1, chosen.Key), new(1, 2, later.Key), new(2, 2, later.Key));
        var negative = With(new MerchantPotionCondition(1, 1, later.Key));
        var miss = Evaluate(negative);
        Check(miss.Disposition == SearchDisposition.NoMatch, "Visit 2 cannot satisfy visit 1: " + miss.FailureCode);
        Check(Evaluate(single).Disposition == SearchDisposition.Match, "Third bottle");
        Check(Evaluate(positive).Disposition == SearchDisposition.Match, "Multiple inclusive windows");
        Check(Evaluate(With(first.Select(s => new MerchantPotionCondition(1, 1, s.Key)).ToArray())).Disposition ==
            SearchDisposition.Match, "All three in one shop");
        Check(SearchFeasibilityAnalyzer.Analyze(With(first.Select(s => new MerchantPotionCondition(1, 1, s.Key))
            .Append(new(1, 1, later.Key)).ToArray()).Compile(runtime, out _)).IsImpossible, "Only three per shop");
        var missTarget = new ModelKey("POTION", "MISSING_FROM_FULL_POOL");
        Check(SearchFeasibilityAnalyzer.Analyze(With(new MerchantPotionCondition(1, 1, missTarget)).Compile(runtime, out _)).IsImpossible,
            "Complete pool proves missing bottle");
        var read = authority.EffectAuthority!;
        var noStock = authority.WithEffectAuthority(read with { MerchantPotionStock = null, ObservedMerchantPotionStock = null,
            PotionPool = null, PotionPoolExact = false });
        var original = single.Compile(runtime, out _);
        SearchContext Context(RuntimeContextAuthoritySnapshot seat) => original.Context with { Authority = seat };
        var unknown = SearchCompiler.Compile(With(new MerchantPotionCondition(1, 1, missTarget)).Query, Context(noStock));
        Check(!SearchFeasibilityAnalyzer.Analyze(unknown).IsImpossible &&
            MerchantPotionQueryEvaluator.Evaluate(unknown.NormalizedQuery.MerchantPotionConditions!, unknown.Context, input.RootHash).Disposition ==
                SearchDisposition.Unknown, "Unknown pool does not prove absence");
        var ordered = NormalMerchantPotionProjector.Stock(authority)!;
        var cardsMissing = authority.WithEffectAuthority(read with { MerchantPotionStock = null,
            MerchantInitialInventoryShapeExact = false, ObservedMerchantPotionStock = ordered });
        SearchDisposition Partial(params MerchantPotionCondition[] rows) =>
            MerchantPotionQueryEvaluator.Evaluate(rows, Context(cardsMissing), input.RootHash).Disposition;
        bool modern = authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        // Only a proven full, ordered shelf can reject in the fast stage.
        Func<ulong, bool>? Fast(WorkbenchSearchDraft request, RuntimeContextAuthoritySnapshot captured)
        {
            var plan = Prepare(request);
            var model = plan.Model with { CompiledSearch = SearchCompiler.Compile(request.Query, Context(captured)) };
            return MerchantPotionFilter.TryPrepare(model, FilterExecutionPreferences.From(plan.RunOptions))?.SmallTailCpuMatcher;
        }
        var duplicate = authority.WithEffectAuthority(read with { MerchantPotionStock = [.. ordered, ordered[0]] });
        Check(Fast(single, noStock) == null && Fast(single, duplicate) == null && Fast(positive, cardsMissing) == null &&
            (Fast(single, cardsMissing) != null) == modern, "Partial merchant authority must preserve Exact's unknowns");
        Check(Fast(positive, authority)?.Invoke(input.RootHash) == true && Fast(negative, authority)?.Invoke(input.RootHash) == false,
            "Overlapping shop windows and the third bottle");
        var wide = With(new(1, 4, chosen.Key), new(2, 5, later.Key));
        var fast = Fast(wide, authority)!;
        int survivors = 0;
        for (ulong root = 0; root < 1024; root++)
        {
            bool pass = fast(root);
            var outcome = MerchantPotionQueryEvaluator.Evaluate(wide.Query.MerchantPotionConditions!, original.Context, root);
            Check(pass == (outcome.Disposition != SearchDisposition.NoMatch), "Five shelves vs Exact at root " + root);
            if (pass) survivors++;
        }
        Check(survivors is > 0 and < 1024, "Five shelves must exercise both outcomes");
        Check(NormalMerchantPotionProjector.Project(input.RootHash, cardsMissing).Merchants.All(m => m.SaleSlot is null) &&
            NormalMerchantPotionProjector.Project(input.RootHash, authority, cardStockKnown: false).Merchants.All(m => m.SaleSlot is null),
            "Knowing the first three potions does not prove the sale when cards may fail");
        Check(Partial(new MerchantPotionCondition(1, 5, chosen.Key)) == (modern ? SearchDisposition.Match : SearchDisposition.Unknown) &&
            Partial(new MerchantPotionCondition(2, 5, later.Key)) == SearchDisposition.Unknown &&
            Partial(new(2, 5, later.Key), new(1, 1, later.Key)) == (modern ? SearchDisposition.NoMatch : SearchDisposition.Unknown),
            "Only 0.113+ knows the first bottles without cards");
        CheckIdentity(runtime, draft, positive, negative);
        CheckStock(ordered, authority);
        CheckOdds(ordered, chosen, original);
        Deliver(Prepare(positive), Seed);
        var restored = Share(positive, runtime, data);
        Check(QueryHistoryIdentity.Key(positive) == QueryHistoryIdentity.Key(restored) &&
            Evaluate(restored).Disposition == SearchDisposition.Match, "Solo share and history");
        CheckEditor(runtime, authority, data, positive);
        if (modern)
        {
            var custom = positive with { Environment = SeedSearchEnvironment.Compatible, Query = positive.Query with
                { CustomRun = new("Standard", [new("CHARACTER_CARDS", "DEFECT"), new("HOARDER")]) } };
            Check(Evaluate(custom.ForNewSearch()).Disposition == SearchDisposition.Match, "Extra character cards preserve potion draws");
        }
        CheckParty(runtime, data, bind);
        if (version == "0.115.0") CheckPreview(runtime, data, bind);
        Console.WriteLine($"MERCHANT_POTION_SEARCH_PASS {version} before discounts, windows, Exact, editor, share, history, continuation and party");
    }

    private static void CheckIdentity(ModRuntimeSnapshot runtime, WorkbenchSearchDraft draft,
        WorkbenchSearchDraft positive, WorkbenchSearchDraft negative)
    {
        var empty = draft with { Query = draft.Query with { MerchantPotionConditions = [] } };
        var before = draft.Compile(runtime, out _);
        var after = empty.Compile(runtime, out _);
        Check(JsonSerializer.Serialize(empty.Query) == JsonSerializer.Serialize(SearchQuery.Empty) &&
            !JsonSerializer.Serialize(empty.Query).Contains("MerchantPotion") &&
            before.SemanticFingerprint == after.SemanticFingerprint &&
            SearchContinuationIdentity.For(before) == SearchContinuationIdentity.For(after) &&
            QueryHistoryIdentity.Key(draft) == QueryHistoryIdentity.Key(empty), "Zero conditions keep legacy identities");
        var reordered = positive with { Query = positive.Query with { MerchantPotionConditions = positive.Query.MerchantPotionConditions!.Reverse().ToArray() } };
        Check(QueryHistoryIdentity.Key(positive) == QueryHistoryIdentity.Key(reordered) &&
            SearchContinuationIdentity.For(positive.Compile(runtime, out _)) == SearchContinuationIdentity.For(reordered.Compile(runtime, out _)) &&
            SearchContinuationIdentity.For(positive.Compile(runtime, out _)) != SearchContinuationIdentity.For(negative.Compile(runtime, out _)),
            "Stable order, distinct windows and histories");
        foreach (var bad in new MerchantPotionCondition[] { new(2, 1, new("POTION", "TEST")), new(1, 6, new("POTION", "TEST")),
            new(1, 1, new("CARD", "TEST")), null! })
        {
            bool rejected = false;
            try { _ = (draft with { Query = draft.Query with { MerchantPotionConditions = [bad] } }).Compile(runtime, out _); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "Invalid row must not disappear");
        }
    }

    private static void CheckStock(IReadOnlyList<NeowEffectPotionSnapshot> stock, RuntimeContextAuthoritySnapshot authority)
    {
        var common = stock.Where(p => p.Rarity == EffectPotionRarity.Common).Take(2).ToArray();
        NeowEffectPotionSnapshot[] repeated = [common[0], common[1], common[0]];
        var models = repeated.Select(p => ModelDb.GetById<PotionModel>(new(p.PotionKey.Category, p.PotionKey.Entry))).ToArray();
        var nativeDraw = typeof(PotionFactory).GetMethod("CreateRandomPotions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        int compared = 0;
        for (ulong root = 0; root < 32; root++)
        {
            var rng = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "shops"));
            var slots = new NormalMerchantPotionSlot[3];
            if (NormalMerchantPotionProjector.Draw(repeated, rng, 1, slots) != null) continue;
            var native = (IEnumerable<PotionModel>)nativeDraw.Invoke(null, [models, 3, new MegaCrit.Sts2.Core.Random.Rng(root, "shops")])!;
            Check(native.Select(p => p.Id.Entry).SequenceEqual(slots.Select(s => s.Key.Entry)),
                "One canonical copy removed at a time");
            compared++;
        }
        Check(compared > 0, "Repeated stock control");
        var sparse = stock.Where(p => p.Rarity != EffectPotionRarity.Common).Concat(common).ToArray();
        var partial = authority.WithEffectAuthority(authority.EffectAuthority! with
            { MerchantInitialInventoryShapeExact = false, MerchantPotionStock = sparse });
        if (authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113)
            Check(Enumerable.Range(0, 32).Select(root => NormalMerchantPotionProjector.Project((ulong)root, partial))
                .Any(p => p.Merchants.Count is > 0 and < 5 && p.IssueCode.StartsWith("MerchantPotionStockExhausted")),
                "A later stock failure retains earlier complete inventories");
    }

    private static void CheckOdds(IReadOnlyList<NeowEffectPotionSnapshot> pool, NormalMerchantPotionSlot chosen, CompiledSearch original)
    {
        var n = pool.Count(p => p.Rarity == chosen.Rarity);
        var chance = chosen.Rarity switch { EffectPotionRarity.Rare => .1, EffectPotionRarity.Uncommon => .25, _ => .65 };
        double p = 3 * chance / n;
        var odds = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(original));
        var other = pool.First(item => item.Rarity == chosen.Rarity && item.PotionKey != chosen.Key).PotionKey;
        double Solve(params MerchantPotionCondition[] rows) => MerchantPotionProbability.Solve(pool, rows) ?? -1;
        Check(Math.Abs((odds.Probability ?? -1) - p) < 1e-10 &&
            Math.Abs(Solve(new MerchantPotionCondition(5, 5, chosen.Key)) - p) < 1e-10 &&
            Math.Abs(Solve(new MerchantPotionCondition(1, 5, chosen.Key)) - (1 - Math.Pow(1 - p, 5))) < 1e-10 &&
            Math.Abs(Solve(new(1, 1, chosen.Key), new(2, 2, chosen.Key)) - p * p) < 1e-10 &&
            Math.Abs(Solve(new(1, 1, chosen.Key), new(1, 1, other)) - 6 * chance * chance / n / (n - 1)) < 1e-10,
            "Same rarity without replacement and fresh pools across visits: " + odds.EvidenceCode);
    }

    internal static WorkbenchSearchDraft Share(WorkbenchSearchDraft draft, ModRuntimeSnapshot runtime, OrdinarySearchData data)
    {
        var now = DateTimeOffset.UnixEpoch;
        string code = SearchPresetShare.Encode(new("test", SearchPresetSource.Temporary, "test", "", draft.Character, 0,
            draft, SearchQueryProjection.CountConditions(draft.Query), [], SearchPresetProbabilitySnapshot.Unavailable(now),
            SearchPresetProvenance.Unknown(runtime.Detection.NormalizedVersion, now), now));
        return (SearchPresetShare.Decode(code).Workbench! with { Environment = draft.Environment })
            .BindPresetIntent(runtime, _ => (data.FullUnlocks(), "AssumedFullyUnlocked"));
    }

    internal static void Deliver(PreparedSearch plan, string seed)
    {
        var first = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
        SearchContinuationSnapshot checkpoint;
        try
        {
            first.Completion.GetAwaiter().GetResult();
            Check(first.TryReadCandidate(out var hit) && hit?.Evaluation.Disposition == SearchDisposition.Match &&
                hit.Seed == seed && !hit.IsUnfiltered, "Confirmed delivery: " + first.GetProgress().FailureCode);
            checkpoint = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(first.CaptureContinuation()))!;
        }
        finally { first.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var resume = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false, continuation: checkpoint);
        try
        {
            resume.Completion.GetAwaiter().GetResult();
            Check(resume.TryReadCandidate(out var duplicate) && duplicate!.Seed == seed && !resume.TryReadCandidate(out _),
                "Checkpoint restores the one unacknowledged candidate");
        }
        finally { resume.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    private static void CheckEditor(ModRuntimeSnapshot runtime, RuntimeContextAuthoritySnapshot seat, OrdinarySearchData data,
        WorkbenchSearchDraft draft)
    {
        var panel = new ObjectPickerPanel();
        var editor = new ShopSearchEditor(runtime, panel) { Size = new(936, 604) };
        try
        {
            void Refresh() => editor.Refresh("en", JsonUiTextProvider.CreateUi13("en"), draft.Character, 0, 1, 0, data.FullUnlocks(),
                sharedContext: new("ordinary", data.FullUnlocks(), seat));
            Refresh();
            Check(editor.FindChild("AddShopPotion", true, false) is null, "No new potion targets");
            editor.ImportQuery(draft.Query);
            Refresh();
            Check(editor.AuthoredConditionCount() == 3 && editor.ExportQuery(SearchQuery.Empty).MerchantPotionConditions!
                .SequenceEqual(draft.Query.MerchantPotionConditions!), "Shop editor retained each imported window");
            Check(editor.FindChild("AddShopPotion", true, false) is null &&
                editor.FindChild("PotionShelfIncrease", true, false) is null, "Saved potion targets have no editor");
            var undo = editor.ClearConditions(false);
            Check(!editor.HasConditions(false), "Clear shop");
            undo();
            Check(editor.AuthoredConditionCount() == 3, "Undo clear");
            Refresh();
            var tiles = editor.FindChildren("*", "", true, false).OfType<RolltheSpire2.Ui.Shell.WorkspaceResultTile>().ToArray();
            Check(tiles.Length == 3, "All three stored potion targets are visible");
            tiles[0].FindChildren("*", "Button", true, false).OfType<Godot.Button>().Single().EmitSignal(Godot.BaseButton.SignalName.Pressed);
            Check(editor.ExportQuery(SearchQuery.Empty).MerchantPotionConditions!.SequenceEqual(draft.Query.MerchantPotionConditions!.Skip(1)),
                "Deleting a saved potion leaves the other visit ranges unchanged");
        }
        finally { editor.Free(); panel.Free(); }
    }

    private static void CheckParty(ModRuntimeSnapshot runtime, OrdinarySearchData data, Action<RunState> bind)
    {
        var roster = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, Seed);
        foreach (bool partial in new[] { false, true })
        {
            var states = new[] { UnlockState.all, partial ? UnlockState.none : UnlockState.all };
            var local = roster.Select((role, i) => Player.CreateForNewRun(
                ModelDb.GetById<CharacterModel>(new(role.Category, role.Entry)), states[i], (ulong)i + 1)).ToArray();
            var native = PredictorShopChecks.CreateNativeRun(Seed, local);
            bind(native);
            native.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(UnlockState.all), native.Rng.UpFront);
            foreach (var player in local) player.PopulateRelicGrabBagIfNecessary(native.Rng.UpFront);
            var draft = new WorkbenchSearchDraft(roster[0], 0, SearchQuery.Empty with
            {
                Players = roster.Select((_, i) => new PlayerOfferQuery(i, ModelKeySetFilter.Empty)).ToArray()
            }, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, Mode = WorldGameMode.Multiplayer, Profile = runtime.Profile.ProfileId,
                GameVersion = runtime.Detection.NormalizedVersion, UseFullUnlocks = !partial,
                Environment = partial ? SeedSearchEnvironment.Compatible : SeedSearchEnvironment.Ordinary,
                Players = roster.Select((role, i) => new WorkbenchPlayerDraft(i, role, partial ? states[i].ToSerializable() : data.FullUnlocks(),
                    partial ? "CurrentContext" : "AssumedFullyUnlocked")).ToArray()
            };
            var party = draft.Compile(runtime, out _).Context.Party!;
            var rows = new MerchantPotionCondition[2];
            var bad = new MerchantPotionCondition[2];
            for (int seat = 0; seat < 2; seat++)
            {
                var authority = party.Players[seat];
                var stock = NormalMerchantPotionProjector.Stock(authority)!;
                var player = local[seat];
                Check(stock.Select(p => p.PotionKey).SequenceEqual(PotionFactory.GetPotionOptions(player).Select(p =>
                    new ModelKey(p.Id.Category, p.Id.Entry))), $"personal pool P{seat + 1}, partial={partial}");
                var sequence = NormalMerchantPotionProjector.Project(input.RootHash, authority);
                Check(sequence.Merchants.Count == 5, "Party potion projection: " + sequence.IssueCode);
                for (int visit = 0; visit < 5; visit++)
                {
                    var now = LiveMerchantStock.ProjectPotions(native, authority);
                    var inventory = MerchantInventory.CreateForNormalMerchant(player);
                    string label = $"P{seat + 1}, partial={partial}, visit {visit + 1}";
                    PredictorShopChecks.ComparePotions(sequence.Merchants[visit], inventory, "seed " + label);
                    PredictorShopChecks.ComparePotions(now.Merchants[0], inventory, "live " + label);
                }
                var shop = sequence.Merchants[0];
                Console.WriteLine($"MERCHANT_POTION_PARTY P{seat + 1} partial={partial} pool={stock.Count} " +
                    string.Join(" ", shop.Slots.Select(p => p.Key.Entry + "=" + p.Cost)));
                rows[seat] = new(1, 1, shop.Slots[seat == 1 ? 1 : 2].Key);
                bad[seat] = new(1, 1, stock.First(p => !shop.Slots.Any(s => s.Key == p.PotionKey)).PotionKey);
            }
            WorkbenchSearchDraft Query(int fail = -1) => draft with { Query = draft.Query with
            {
                Players = draft.Query.Players.Select(p => p with { Conditions = p.Conditions with
                    { MerchantPotionConditions = [p.Slot == fail ? bad[p.Slot] : rows[p.Slot]] } }).ToArray()
            }};
            PreparedSearch Prepare(WorkbenchSearchDraft request) =>
                SearchPreparationCompiler.Compile(request.Compile(runtime, out _, capturedParty: party), new(Seed, 1, 1, 1)).Plan!;
            var plan = Prepare(Query());
            var result = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, input);
            Check(result.IsMatch && result.Evaluation.Evidence.Count(e => e.Code.EndsWith("MerchantPotion.Offered")) == 2,
                "Both seats must be proven: " + result.FailureCode);
            var probability = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(plan.Model.CompiledSearch));
            Check(probability.Probability > 0 && probability.KnownComponents.Count(c => c.Id.EndsWith("/MerchantPotion")) == 2,
                "Separate probability per seat " + probability.EvidenceCode);
            for (int seat = 0; seat < 2; seat++)
                Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(Query(seat)).Model, input).Evaluation.Disposition ==
                    SearchDisposition.NoMatch, $"P{seat + 1} contradiction");
            if (!partial)
            {
                var shared = Share(Query(), runtime, data);
                Check(Prepare(shared).Model.CompiledSearch.SemanticFingerprint == plan.Model.CompiledSearch.SemanticFingerprint,
                    "Party share rebinds the same seats and bottles");
                Deliver(plan, Seed);
            }
        }
    }

    private static void CheckPreview(ModRuntimeSnapshot runtime, OrdinarySearchData data, Action<RunState> bind)
    {
        var icons = new ReflectionGameIconResolver("shop-potions");
        using var characters = new NativeCharacterPoolIconProvider(icons);
        var tooltip = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(), new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());
        var page = new AnalysisPage(runtime, icons, characters, [BaseGameModelKeys.Characters.Ironclad], tooltip);
        ((Godot.SceneTree)Godot.Engine.GetMainLoop()).Root.AddChild(page);
        page.Size = new(1536, 772);
        try
        {
            var text = JsonUiTextProvider.CreatePredictorUi13("zh");
            page.ApplyLocalization(text, RuntimeGameContentNameResolver.Create("zh"));
            // The standalone PCK host has no native NCard scripts. Exercise
            // the independent potion view with colorless identities absent.
            var initial = data.Solo(BaseGameModelKeys.Characters.Ironclad, 0);
            var authority = initial.WithEffectAuthority(initial.EffectAuthority! with
                { MerchantColorlessOrderedPool = null, MerchantColorlessOrderedPoolExact = false, ColorlessRewardPool = null });
            Check(SeedPredictionRequest.TryCreate(Seed, authority.Character, 0, 1, 0, authority,
                AncientOptionConditionProfile.BroadDefault, SeedPredictionDomainSelection.All,
                SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false, out var request, out var issue), issue.ToString());
            page.ShowFacts(request!, RuntimeProfileRegistry.Observe(runtime.Detection, request!), data.FullUnlocks());
            T Find<T>(string name) where T : Godot.Node => page.FindChild(name, true, false) as T ?? throw new Exception(name);
            Find<Godot.HBoxContainer>("PredictorPages").GetChild<Godot.Button>(3).EmitSignal(Godot.BaseButton.SignalName.Pressed);
            var shelves = Find<Godot.GridContainer>("ShopPreviews");
            Check(shelves.GetChildCount() == 6, "Two rows of three shops");
            MerchantSaleSlot[] expected = [MerchantSaleSlot.FirstAttack, MerchantSaleSlot.SecondAttack,
                MerchantSaleSlot.FirstAttack, MerchantSaleSlot.FirstAttack, MerchantSaleSlot.Power];
            string? Sale(int index) => (Find<Godot.GridContainer>("ShopPreviews").GetChild(index)
                .FindChild("ShopSaleSlot", true, false) as Godot.Label)?.Text;
            for (int i = 0; i < expected.Length; i++)
                Check(text.TryGet("predictor.shop_sale." + expected[i], out string label) && Sale(i) == label,
                    $"Half-price slot in shop {i + 1}");
            Check(shelves.GetChildren().OfType<Godot.Control>().Count(c => c.Visible) == 3, "Default three shops");
            Find<Godot.Button>("ShopMore").EmitSignal(Godot.BaseButton.SignalName.Pressed);
            var projected = NormalMerchantPotionProjector.Project(runtime.Profile.ComputeRootSeed(Seed), page.LastRequest!.Authority, 6);
            Check(projected.Merchants.Count == 6 && shelves.GetChildren().OfType<Godot.Control>().Count(c => c.Visible) == 6, "Six shops expanded");
            for (int i = 0; i < 6; i++)
            {
                var labels = shelves.GetChild(i).FindChild("ShopPotions", true, false).FindChildren("*", "Label", true, false).Cast<Godot.Label>();
                Check(labels.Where(l => !string.IsNullOrEmpty(l.AccessibilityName)).Select(l => l.AccessibilityName)
                    .SequenceEqual(projected.Merchants[i].Slots.Select(s => text.Format("predictor.shop_relics.gold", s.Cost))),
                    $"Three prices in column {i + 1}");
            }
            Find<Godot.Button>("ShopMore").EmitSignal(Godot.BaseButton.SignalName.Pressed);
            Check(shelves.GetChildren().OfType<Godot.Control>().Count(c => c.Visible) == 3, "Return to first three shops");
            var player = Player.CreateForNewRun<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(UnlockState.all, 1);
            var native = PredictorShopChecks.CreateNativeRun(Seed, [player]);
            bind(native);
            native.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(UnlockState.all), native.Rng.UpFront);
            player.PopulateRelicGrabBagIfNecessary(native.Rng.UpFront);
            page.SetLiveRunPredictionPremises(LiveRunPredictionPremises.Capture(native));
            page.SyncLiveRoute(native);
            Check(Sale(0) == text.Get("predictor.shop_sale.FirstAttack") && Sale(5) != null, "Six upcoming shops");
            MerchantInventory.CreateForNormalMerchant(player);
            page.SyncLiveRoute(native);
            Check(Sale(0) == text.Get("predictor.shop_sale.SecondAttack"), "Next shop after visiting without buying");
            page.SetLiveRunPredictionPremises(new("Blitz", false, false, []));
            Find<Godot.Button>("FullRelicQueueTab").EmitSignal(Godot.BaseButton.SignalName.Pressed);
            Find<Godot.Button>("ShopPreviewTab").EmitSignal(Godot.BaseButton.SignalName.Pressed);
            Check(Sale(0) is null, "No normal half-price slot in Blitz");
            page.SetLiveRunPredictionPremises(null);
            Check(Sale(0) == text.Get("predictor.shop_sale.FirstAttack"), "Return to pristine seed preview");
        }
        finally { page.Free(); tooltip.Free(); }
    }
}
