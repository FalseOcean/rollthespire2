using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Pages.Search.Relic;
using RolltheSpire2.Ui.Workspace;
using static RolltheSpire2.Core.Identity.BaseGameModelKeys.Characters;

internal static class MerchantPartyShelfChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("MERCHANT_SHELF " + why);
    }

    internal static void Run(ModRuntimeSnapshot runtime, OrdinarySearchData data, Action<RunState> bind)
    {
        var cases = new (string Seed, ModelKey[] Roles, int NewPlayer)[]
        {
            ("000000000111", [Silent, Ironclad], -1),
            ("000000000111", [Ironclad, Ironclad], -1),
            ("000000000002", [Ironclad, Defect], -1),
            ("000000000111", [Silent, Ironclad], 1),
            ("000000000000", [Silent, Ironclad], -1),
            ("000000000000", [Silent, Ironclad], 1),
            ("P7QQ83J42QLZ", [Ironclad, Defect, Silent, Ironclad], 0)
        };
        foreach (var (seed, roster, newcomer) in cases)
        {
            var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed);
            var states = roster.Select((_, i) => i == newcomer ? UnlockState.none : UnlockState.all).ToArray();
            var draft = new WorkbenchSearchDraft(roster[0], 0, SearchQuery.Empty with
            {
                Players = roster.Select((_, i) => new PlayerOfferQuery(i, ModelKeySetFilter.Empty)).ToArray()
            }, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, Mode = WorldGameMode.Multiplayer, Profile = runtime.Profile.ProfileId,
                GameVersion = runtime.Detection.NormalizedVersion, UseFullUnlocks = newcomer < 0,
                Environment = newcomer < 0 ? SeedSearchEnvironment.Ordinary : SeedSearchEnvironment.Compatible,
                Players = roster.Select((role, i) => new WorkbenchPlayerDraft(i, role,
                    newcomer < 0 ? data.FullUnlocks() : states[i].ToSerializable(),
                    newcomer < 0 ? "AssumedFullyUnlocked" : "CurrentContext")).ToArray()
            };
            var party = draft.Compile(runtime, out _).Context.Party!;
            if (party.Players[0].VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113)
            {
                var legacy = Relics(draft, 1, new MerchantRelicCondition(1, 1, new("RELIC", "ANCHOR")));
                try { _ = legacy.Compile(runtime, out _); throw new InvalidOperationException("Legacy shelf was accepted"); }
                catch (ArgumentException e) when (e.Message == MerchantRelicCondition.UnsupportedCode) { }
                Console.WriteLine("MERCHANT_SHELF legacy version preserved");
                return;
            }

            // Mirror RunManager.InitializeNewRun. The shared bag uses the union of
            // unlocks. Every personal bag is then populated in seat order.
            var players = roster.Select((role, i) => Player.CreateForNewRun(
                ModelDb.GetById<CharacterModel>(new(role.Category, role.Entry)), states[i], (ulong)i + 1)).ToArray();
            var native = PredictorShopChecks.CreateNativeRun(seed, players);
            bind(native);
            native.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(native.UnlockState), native.Rng.UpFront);
            foreach (var player in players) player.PopulateRelicGrabBagIfNecessary(native.Rng.UpFront);
            var shelves = new ModelKey[players.Length][][];
            var potions = new ModelKey[players.Length];
            for (int seat = 0; seat < players.Length; seat++)
            {
                var authority = party.Players[seat];
                var bags = RelicSequencePredictor.Predict(runtime.Profile, seed, authority.WorldAuthority);
                var shops = NormalMerchantRelicProjector.Project(input.RootHash, authority, bags, 3);
                shelves[seat] = new ModelKey[3][];
                for (int visit = 0; visit < 3; visit++)
                {
                    var inventory = MerchantInventory.CreateForNormalMerchant(players[seat]);
                    if (visit == 0)
                    {
                        var bottle = inventory.PotionEntries.Last().Model!;
                        potions[seat] = new(bottle.Id.Category, bottle.Id.Entry);
                    }
                    var actual = inventory.RelicEntries.Take(2).Select(r => new ModelKey(r.Model!.Id.Category, r.Model!.Id.Entry)).ToArray();
                    shelves[seat][visit] = actual;
                    Check(shops.Merchants.Count > visit && shops.Merchants[visit].Left.RelicKey == actual[0] &&
                        shops.Merchants[visit].Middle.RelicKey == actual[1],
                        $"{seed}/P{seat + 1}/shop {visit + 1}: {string.Join(",", actual)} vs {shops.Merchants.ElementAtOrDefault(visit)} {shops.IssueCode}");
                }
                Console.WriteLine($"MERCHANT_SHELF {seed} P{seat + 1} {roster[seat].Entry} new={newcomer} " +
                    string.Join(" ", shelves[seat].Select(row => string.Join("/", row.Select(k => k.Entry)))));
            }
            CheckQueries(runtime, data, draft, party, input, shelves, potions);
        }
    }

    private static WorkbenchSearchDraft ForSeat(WorkbenchSearchDraft draft, int seat, Func<SearchQuery, SearchQuery> edit) =>
        draft with { Query = draft.Query with { Players = draft.Query.Players.Select(p =>
            p.Slot == seat ? p with { Conditions = edit(p.Conditions) } : p).ToArray() } };

    private static WorkbenchSearchDraft Relics(WorkbenchSearchDraft draft, int seat, params MerchantRelicCondition[] rows) =>
        ForSeat(draft, seat, q => q with { MerchantRelicConditions = rows });

    private static void CheckQueries(ModRuntimeSnapshot runtime, OrdinarySearchData data, WorkbenchSearchDraft draft,
        OrderedPartyAuthority party, TrustedRootHashInput input, ModelKey[][][] shelves, ModelKey[] potions)
    {
        string seed = input.CanonicalSeed;
        PreparedSearch Prepare(WorkbenchSearchDraft request, OrderedPartyAuthority? context = null)
        {
            var prepared = SearchPreparationCompiler.Compile(request.Compile(runtime, out _, capturedParty: context ?? party),
                new(seed, 1, 1, 1));
            return prepared.Plan ?? throw new InvalidOperationException("SHELF compile " + prepared);
        }
        ProductionExactSearchResult Exact(PreparedSearch plan) => ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, input);
        JointSelectivityResult Odds(PreparedSearch plan) =>
            JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(plan.Model.CompiledSearch));
        var selected = draft;
        foreach (var p in draft.Query.Players)
        {
            int seat = p.Slot;
            var shops = shelves[seat];
            var first = Relics(draft, seat, new MerchantRelicCondition(1, 1, shops[0][1]));
            var firstPlan = Prepare(first);
            var answer = Exact(firstPlan);
            Check(answer.IsMatch && answer.Evaluation.Evidence.Any(e => e.Code == $"P{seat + 1}.MerchantRelic.Offered" &&
                e.Ordinal == 1 && e.OutcomeId == "Middle"), $"{seed} P{seat + 1} middle: {answer.FailureCode}");
            var miss = Relics(draft, seat, new MerchantRelicCondition(1, 1, shops[1][0]));
            Check(Exact(Prepare(miss)).Evaluation.Disposition == SearchDisposition.NoMatch, $"P{seat + 1} first excludes second");
            selected = ForSeat(selected, seat, q => q with
            {
                MerchantRelicConditions = [new(1, 1, shops[0][0]), new(1, 2, shops[1][0]), new(1, 3, shops[2][1])],
                MerchantPotionConditions = [new(1, 1, potions[seat])]
            });
        }
        var plan = Prepare(selected);
        if (seed == "000000000000" && runtime.Detection.NormalizedVersion == "0.115.0")
        {
            // A first-run Ironclad excludes Lasting Candy for both players,
            // even though P1's personal unlocks and ordered pool are unchanged.
            var candy = StandardOpeningRelicEligibility.LastingCandy;
            bool eligible = draft.Environment == SeedSearchEnvironment.Ordinary;
            var catalog = RelicSequenceSearchUiCatalog.FromAuthority(runtime.Profile.ProfileId, party.Players[0].WorldAuthority);
            var request = Prepare(Relics(draft, 0, new MerchantRelicCondition(1, 3, candy)));
            var odds = Odds(request);
            Check((shelves[0][2][0] == candy) == eligible && catalog.OrdinaryShopCandidates.Contains(candy) == eligible &&
                Exact(request).Evaluation.Disposition == (eligible ? SearchDisposition.Match : SearchDisposition.NoMatch) &&
                (odds.Probability > 0) == eligible && odds.ExactlyImpossible != eligible,
                "P2's first run controls P1's Lasting Candy eligibility");
        }
        var hit = Exact(plan);
        Check(hit.IsMatch && hit.Evaluation.Evidence.Count(e => e.Code.EndsWith(".MerchantRelic.Offered")) == 3 * shelves.Length &&
            hit.Evaluation.Evidence.Count(e => e.Code.EndsWith(".MerchantPotion.Offered")) == shelves.Length,
            $"{seed} full confirmation: {hit.FailureCode}");
        var probability = Odds(plan);
        Check(probability.Probability > 0 && probability.KnownComponents.Count(c => c.Id.EndsWith("/MerchantRelic")) == shelves.Length &&
            probability.KnownComponents.Count(c => c.Id.EndsWith("/MerchantPotion")) == shelves.Length,
            $"Separate shelf and potion odds for each seat: {probability.EvidenceCode} {string.Join(",", probability.UnknownComponents)}");
        var physical = FamilyExecutionCoordinator.Plan(plan, gpuAvailable: false);
        var shelf = physical.OrderedFamilies.SingleOrDefault(f => f.FamilyId == MerchantRelicCondition.Domain);
        var bottles = physical.OrderedFamilies.SingleOrDefault(f => f.FamilyId == MerchantPotionCondition.Domain);
        Check(shelf is { UsesGpu: false } && shelf.PhysicalBodies.Count == shelves.Length &&
            bottles is { UsesGpu: false } && bottles.PhysicalBodies.Count == shelves.Length &&
            bottles.PhysicalBodies.All(body => body.SmallTailCpuMatcher!(input.RootHash)) &&
            shelf.PhysicalBodies.All(body => body.SmallTailCpuMatcher!(input.RootHash)) &&
            draft.Query.Players.All(p => shelf.Preparation.EffectiveObligations.Contains(new(MerchantRelicCondition.Domain, p.Slot)) &&
                bottles.Preparation.EffectiveObligations.Contains(new(MerchantPotionCondition.Domain, p.Slot)) &&
                !physical.FilterRemainders.Contains($"MerchantPotion:slot={p.Slot}:ProductionExactOnly")),
            "Each seat owns its CPU check and its independent potion obligation: " + string.Join(",", physical.FilterRemainders));
        if (draft.Environment == SeedSearchEnvironment.Ordinary)
        {
            var restored = MerchantPotionSearchChecks.Share(selected, runtime, data);
            Check(Prepare(restored).Model.CompiledSearch.SemanticFingerprint == plan.Model.CompiledSearch.SemanticFingerprint &&
                QueryHistoryIdentity.Key(selected) == QueryHistoryIdentity.Key(restored), "Party shelf history/share");
        }
        if (seed != "000000000111" || draft.Character != Silent || draft.Environment != SeedSearchEnvironment.Ordinary) return;
        var p2 = Relics(draft, 1, new MerchantRelicCondition(1, 1, shelves[1][0][0]));
        var p1 = Relics(draft, 0, new MerchantRelicCondition(1, 1, shelves[1][0][0]));
        var onlyP2 = Prepare(p2);
        var onlyP1 = Prepare(p1);
        Check(Exact(onlyP2).IsMatch && Exact(onlyP1).Evaluation.Disposition == SearchDisposition.NoMatch &&
            QueryHistoryIdentity.Key(p2) != QueryHistoryIdentity.Key(p1) &&
            SearchContinuationIdentity.For(onlyP2) != SearchContinuationIdentity.For(onlyP1), "Changing seat changes search and identity");
        MerchantPotionSearchChecks.Deliver(onlyP2, seed);
        MerchantPotionSearchChecks.Deliver(plan, seed);
        CheckEditor(runtime, data, party, selected);
        if (runtime.Detection.NormalizedVersion != "0.115.0") return;

        // This seed distinguishes the two Darv menus. Preserve both personal
        // shop predicates while choosing one real opening for the second seat.
        var mixed = ForSeat(selected, 1, q => q with {
            OpeningRoute = new(new("RELIC", "NUTRITIOUS_OYSTER")),
            AncientBranches = [new(2, new("EVENT", "DARV"), [new("RELIC", "ASTROLABE")], [])]
        });
        var roundtrip = MerchantPotionSearchChecks.Share(mixed, runtime, data);
        var combined = Exact(Prepare(roundtrip));
        Check(combined.IsMatch && combined.Evaluation.Evidence.Any(e => e.Code == "P2.MerchantRelic.Offered"),
            "Darv + Neow + relics + potions: " + combined.FailureCode);
        // A shared chest and pristine shops are two projections. Even when
        // both show a Pendulum, no purchase or vote has yet been asserted.
        var bundled = ForSeat(mixed, 1, q => q with
        {
            CombatCardExclusion = new(1, [new("CARD", "SPITE")]) { Mode = CombatCardCollectionMode.AnyOffered },
            TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any, false, false, false,
                TransformationAggregatePredicate.ContainsMultiset, 0, [new("CARD", "TREMBLE")])
                { AncientSource = TransformationAncientSource.Astrolabe, AncientAct = 2 }
        });
        WorkbenchSearchDraft WithChest(string target) => bundled with { Query = bundled.Query with
            { TreasureRelics = new(1, 1, TreasureRelicOrderMode.Ordered, [new("RELIC", target), null]) } };
        var chestAndShop = MerchantPotionSearchChecks.Share(WithChest("PENDULUM"), runtime, data);
        var joint = Prepare(chestAndShop);
        var jointHit = Exact(joint);
        Check(jointHit.IsMatch && chestAndShop.Query.Players[1].Conditions.CombatCardExclusion?.Mode ==
            CombatCardCollectionMode.AnyOffered, "shared chest + shops + combat + Astrolabe: " + jointHit.FailureCode);
        MerchantPotionSearchChecks.Deliver(joint, seed);
        Check(Exact(Prepare(WithChest("SHURIKEN"))).Evaluation.Disposition == SearchDisposition.NoMatch,
            "known first chest miss despite matching personal conditions");
        var wrongTransform = ForSeat(chestAndShop, 1, q => q with
            { TransformationAggregate = q.TransformationAggregate! with { TargetMultiset = [new("CARD", "DEMONIC_SHIELD")] } });
        Check(Exact(Prepare(wrongTransform)).Evaluation.Disposition == SearchDisposition.NoMatch,
            "owning the right menu, shops and chest cannot satisfy a different transform");
        var wrongMenu = ForSeat(mixed, 0, q => q with { AncientBranches = mixed.Query.Players[1].Conditions.AncientBranches });
        Check(Exact(Prepare(wrongMenu)).Evaluation.Disposition == SearchDisposition.NoMatch, "P1 has no Astrolabe");
        var wrongShelf = Relics(mixed, 1, new MerchantRelicCondition(1, 1, shelves[1][1][0]));
        Check(Exact(Prepare(wrongShelf)).Evaluation.Disposition == SearchDisposition.NoMatch, "P2 Strike Dummy is only in shop 2");

        // A personal allocation is distinct from the initial shared chest.
        WorkbenchSearchDraft Allocation(WorkbenchSearchDraft source) => ForSeat(source, 0, q => q with
            { TreasureRelics = new(1, 1, TreasureRelicOrderMode.Ordered, [new ModelKey("RELIC", "PENDULUM"), null]) });
        var chest = Prepare(Allocation(p2));
        var chestOdds = Odds(chest);
        Check(Exact(chest).Evaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported &&
            chestOdds.Probability is null && chestOdds.KnownComponents.Any(c => c.Id == "party:player:1/MerchantRelic") &&
            Exact(Prepare(Allocation(p1))).Evaluation.Disposition == SearchDisposition.NoMatch,
            "An unknown award leaves the shelf term available but cannot certify a whole result");

        // An unresolved earlier seat must not short-circuit a later rejection.
        var owner = party.Players[0];
        var blind = owner.WithEffectAuthority(owner.EffectAuthority! with {
            MerchantPotionStock = null, ObservedMerchantPotionStock = null, PotionPool = null, PotionPoolExact = false });
        var incomplete = new OrderedPartyAuthority([blind, party.Players[1]], party.UnlockProvenance, party.World, party.UnlockSources);
        var unavailable = selected with { Environment = SeedSearchEnvironment.Compatible };
        Check(Exact(Prepare(unavailable, incomplete)).Evaluation.Disposition == SearchDisposition.Unknown &&
            Exact(Prepare(Relics(unavailable, 1, new MerchantRelicCondition(1, 1, shelves[1][1][0])), incomplete))
                .Evaluation.Disposition == SearchDisposition.NoMatch, "P1 potion uncertainty cannot mask P2's first-shop miss");
        var wrongBag = new OrderedPartyAuthority([owner, party.Players[1].WithWorldAuthority(party.World)],
            party.UnlockProvenance, party.World, party.UnlockSources);
        var uncertain = Prepare(p2 with { Environment = SeedSearchEnvironment.Compatible }, wrongBag);
        Check(Exact(uncertain).Evaluation.Disposition == SearchDisposition.Unknown && Odds(uncertain).Probability is null &&
            FamilyExecutionCoordinator.Plan(uncertain, gpuAvailable: false).FilterRemainders
                .Contains("MerchantRelic:slot=1:ProductionExactOnly"), "P2 must not borrow P1's bag");

        var custom = p2 with { Environment = SeedSearchEnvironment.Compatible, Query = p2.Query with {
            CustomRun = new("Standard", [new("DEADLY_EVENTS")]) } };
        var removed = Relics(custom, 1, new MerchantRelicCondition(1, 2, new("RELIC", "JUZU_BRACELET")));
        Check(Exact(Prepare(custom)).IsMatch && SearchPreparationCompiler.Compile(removed.Compile(runtime, out _, capturedParty: party),
            new(seed, 1, 1, 1)) is { Success: false, Disposition: SearchDisposition.NoMatch, Issue: "CustomRun.RemovedBagRelic" },
            "Custom removal affects the selected personal bag");
        Console.WriteLine("MERCHANT_SHELF_MIXED Darv, opening, bottles, chest, unknown seat, custom removal");
    }

    private static void CheckEditor(ModRuntimeSnapshot runtime, OrdinarySearchData data, OrderedPartyAuthority party,
        WorkbenchSearchDraft draft)
    {
        var panel = new ObjectPickerPanel();
        var editor = new ShopSearchEditor(runtime, panel) { Size = new(936, 604) };
        try
        {
            void Refresh(int seat) => editor.Refresh("zh", JsonUiTextProvider.CreateUi13("zh"), draft.Players[seat].Character,
                0, 2, seat, data.FullUnlocks(), sharedContext: new($"P{seat + 1}", data.FullUnlocks(), party.Players[seat]));
            for (int i = 0; i < 2; i++)
            {
                Refresh(i);
                Check(editor.FindChild("AddOrdinaryShopRelic", true, false) is Godot.Button { Disabled: false }, $"P{i + 1} picker");
                editor.ImportQuery(draft.Query.Players[i].Conditions);
                Refresh(i);
            }
            ((Godot.Button)editor.FindChild("OrdinaryShelfIncrease", true, false)).EmitSignal(Godot.BaseButton.SignalName.Pressed);
            var changed = editor.ExportPartyQuery(1, SearchQuery.Empty);
            Check(changed.MerchantRelicConditions[0].LastMerchant == 2 &&
                changed.MerchantRelicConditions.Skip(1).SequenceEqual(draft.Query.Players[1].Conditions.MerchantRelicConditions.Skip(1)) &&
                editor.ExportPartyQuery(0, SearchQuery.Empty).MerchantRelicConditions.SequenceEqual(draft.Query.Players[0].Conditions.MerchantRelicConditions),
                "Only P2's main window changes");
            var undo = editor.ClearConditions(true, 1);
            Check(editor.ExportPartyQuery(1, SearchQuery.Empty).MerchantRelicConditions.Count == 0 && editor.HasConditions(true),
                "Clearing P2 keeps P1");
            undo();
            Check(editor.ExportPartyQuery(1, SearchQuery.Empty).MerchantRelicConditions.SequenceEqual(changed.MerchantRelicConditions),
                "Undo recovers P2");
        }
        finally { editor.Free(); panel.Free(); }
    }
}
