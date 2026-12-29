using System.Text.Json;
using Godot;
using HarmonyLib;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Pages.Search.Relic;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Exercise the workbench while its execution contract deliberately has no value.
// Click controls on the live scene tree. Read individual drafts to check ownership.
internal static class WorkbenchDraftChecks
{
    public static async Task<int> RunAsync()
    {
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("WorkbenchDraft", "0.115.0");
        var version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Missing ordinary data");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        using var temporaryProfile = new TestProfile();
        string directory = temporaryProfile.Folder;
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetWorkbenchSearchMode("CPU");
        store.SetSearchWorkerBudget(1);
        store.SetSkipExactValidation(false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
        store.SetProfessionalInterface(true);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        var frame = (QueryWorkbenchFrame)AccessTools.Field(typeof(WorkspaceShell), "_references").GetValue(shell)!;
        var iron = BaseGameModelKeys.Characters.Ironclad;
        ModelKey original = new("CARD", "BLUDGEON"), replacement = new("CARD", "DISMANTLE");
        // Earlier builds only have the shop-exclusive sequence, not the ordinary shelf.
        bool ordinaryShelf = RuntimeVersionCompatibility.Resolve(runtime.Detection.DisplayVersion).SemanticProfileId == RngSemanticProfileId.Modern113;
        string[] shops = ["BAG_OF_MARBLES", "VENERABLE_TEA_SET", "PANTOGRAPH", "BLOOD_VIAL"];
        if (!ordinaryShelf)
        {
            var empty = new WorkbenchSearchDraft(iron, 0, SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault)
                { Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true };
            empty.Compile(runtime, out var authority);
            shops = RelicSequenceSearchUiCatalog.FromAuthority(runtime.Profile.ProfileId, authority.WorldAuthority)
                .LaneCandidates[RelicSequenceKind.Shop].Select(key => key.Entry).Distinct().Take(4).ToArray();
        }
        const string pandora = "TransformationSourceToggle_A_PANDORAS_BOX";
        var names = RuntimeGameContentNameResolver.Create("en");
        var failures = new List<string>();
        int checks = 0;

        void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
            checks++;
        }

        async Task Case(string title, Func<Task> run)
        {
            try { await run(); Console.WriteLine($"PASS {title}"); }
            catch (Exception ex) { failures.Add(title); Console.WriteLine($"FAIL {title} {ex}"); }
        }

        async Task Settle()
        {
            for (int i = 0; i < 3; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        T Visible<T>(string name) where T : Control => shell.FindChildren(name, owned: false).OfType<T>()
            .FirstOrDefault(c => c.IsVisibleInTree()) ?? throw new InvalidOperationException("Hidden or missing: " + name);
        async Task Press(Button button)
        {
            Check(button.IsVisibleInTree() && !button.Disabled, "Cannot press " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
        }
        Task Click(string name) => Press(Visible<Button>(name));

        async Task Preview(string code)
        {
            await Press((Button)AccessTools.Field(typeof(WorkspaceShell), "_seeds").GetValue(shell)!);
            var library = (SeedLibraryCanvas)AccessTools.Field(typeof(WorkspaceShell), "_seedLibrary").GetValue(shell)!;
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            library.PreviewSharedPreset(code);
            await Settle();
            for (int i = 0; i < 60 && !library.IsPresentationReady; i++) await Settle();
            Check(!Visible<Button>("UseLibraryPreset").Disabled, "preview has apply action");
        }

        async Task Resize(int count)
        {
            var list = Visible<OptionButton>("PartyPlayerCount");
            Check(!list.Disabled, "player count locked");
            int index = list.GetItemIndex(count);
            list.Select(index);
            list.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            await Settle();
        }

        async Task Pick(Button open, ModelKey goal)
        {
            await Press(open);
            var picker = Visible<Control>("WorkbenchObjectPicker");
            string label = names.Resolve(goal, goal.Category == "CARD" ? GameContentKind.Card : GameContentKind.Relic);
            var tile = picker.FindChildren("*", "Button", owned: false).OfType<Button>()
                .SingleOrDefault(b => b.AccessibilityName == label) ?? throw new InvalidOperationException("Missing " + goal);
            await Press(tile);
        }
        Task AddCard(ModelKey card) => Pick(Visible<Control>("TransformationAddTarget").GetChild<Button>(0), card);

        WorkbenchSearchDraft Table(int count, int giftSeat = -1)
        {
            const TransformationAggregatePredicate named = TransformationAggregatePredicate.ContainsMultiset;
            SearchQuery Personal(int seat)
            {
                ModelKey target = new("RELIC", shops[seat]);
                var shop = ordinaryShelf
                    ? SearchQuery.Empty with { MerchantRelicConditions = [new(1, 1, target)] }
                    : SearchQuery.Empty with { RelicShopSequenceConditions = [new(1, CombatRewardSequenceOrderMode.Ordered, [target])] };
                if (seat != giftSeat) return shop;
                return shop with
                {
                    AncientBranches = [new(3, new("EVENT", "DARV"), [new("RELIC", "PANDORAS_BOX")], [])],
                    TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any, false,
                        false, false, named, 0, [original])
                    {
                        AncientAct = 3, AncientSource = TransformationAncientSource.PandorasBox, PandoraAutomaticCount = 9,
                        ResultRequirements = [new(["A.PANDORAS_BOX"], named, 0, [original])]
                    }
                };
            }
            var query = SearchQuery.Empty with
            {
                StandardMaps = [new(1, StandardMapMetric.GuaranteedRest, StandardMapComparison.AtLeast, 2)],
                Players = Enumerable.Range(0, count).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                    { Conditions = Personal(slot) }).ToArray()
            };
            return new(iron, 0, query, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId, Mode = WorldGameMode.Multiplayer,
                Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
                Players = Enumerable.Range(0, count).Select(slot =>
                    new WorkbenchPlayerDraft(slot, iron, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
            };
        }
        async Task Apply(WorkbenchSearchDraft draft)
        {
            frame.ApplyPreset(QueryHistoryEntry.SavedConditions("draft", "draft", draft, DateTimeOffset.UnixEpoch));
            await Settle();
        }

        var shop = frame.GetChildren().OfType<ShopSearchEditor>().Single();
        var ancient = frame.GetChildren().OfType<AncientSearchEditor>().Single();
        var map = frame.GetChildren().OfType<ActInformationSearchEditor>().Single();
        string? ShopTarget(SearchQuery query) => ordinaryShelf
            ? query.MerchantRelicConditions.SingleOrDefault()?.TargetRelicKey.Entry
            : query.RelicShopSequenceConditions.SingleOrDefault()?.Slots[0]?.Entry;
        string? Relic(int slot) => ShopTarget(shop.ExportPartyQuery(slot, SearchQuery.Empty));
        TransformationEditorStateSnapshot? Combination(int slot) => ancient.ExportPartyEditorState(slot).PartyCombination;
        void Observe(string label, int count)
        {
            Console.WriteLine("DRAFT " + JsonSerializer.Serialize(new
            {
                label, count, Map = map.ExportQuery(SearchQuery.Empty).StandardMaps,
                Seats = Enumerable.Range(0, count).Select(slot => new
                {
                    slot, Shop = Relic(slot), Combination = Combination(slot),
                    Local = ancient.ExportPartyEditorState(slot).Transformations
                }), Undo = frame.FindChild("UndoClearConditions", owned: false) != null,
                Blocked = Visible<Button>("StartSearch").Disabled
            }));
        }
        void Reject()
        {
            try { _ = frame.CaptureDraft(); }
            catch (InvalidOperationException e) when (e.Message == "integration.transform.capacity")
            {
                Check(!frame.HasActiveSearch, "unfinished inputs cannot start work");
                return;
            }
            throw new InvalidOperationException("Expected missing/over-capacity target");
        }
        async Task TakeOver(int slot)
        {
            await Click("SearchPlayer" + slot);
            await Click("SearchCategory_transform");
            await Click(pandora);
            await Click("TransformationObjective1");
            Check(Combination(slot) is { Objective: 1, TakenOver: ["A.PANDORAS_BOX"], Cards.Count: 0 }, "empty named takeover");
            Reject();
        }
        async Task ClearShop(int count)
        {
            await Click("SearchPlayer0");
            await Click("SearchCategory_shop");
            Observe("before", count);
            await Click("ClearCategoryConditions");
            Observe("cleared", count);
            Check(Relic(0) is null, "P1 clear");
            await Click("UndoClearConditions");
            Observe("undo", count);
            Check(Enumerable.Range(0, count).All(i => Relic(i) == shops[i]), "personal shelf IDs");
            Check(map.ExportQuery(SearchQuery.Empty).StandardMaps.SequenceEqual(Table(count).Query.StandardMaps), "shared map");
        }

        async Task RepeatShare(WorkbenchSearchDraft source, string seed)
        {
            const int count = 32;
            PreparedSearch Plan(WorkbenchSearchDraft draft)
            {
                var compiled = draft.ForNewSearch().Compile(runtime, out _);
                var result = SearchPreparationCompiler.Compile(compiled, new(seed, count, count, 1));
                return result.Plan ?? throw new InvalidOperationException(result.Issue);
            }
            var before = Plan(source);
            var code = SearchPresetShare.WithSeed(seed, source);
            Check(SearchPresetShare.ReadClipboard(code, "en").Seed == seed, "shared seed line");
            await Apply(Table(2));
            await Preview(code);
            await Click("UseLibraryPreset");
            var after = Plan(frame.CaptureDraft());
            Check(before.Model.CompiledSearch.SemanticFingerprint == after.Model.CompiledSearch.SemanticFingerprint,
                "shared search changed conditions or seats");

            // Compare what the recipient actually receives with every root of the sender's request.
            Check(VisibleSeedCandidateCodec.TryParseOrdinal(runtime.Profile, seed, out var start, out _, out _), "share start");
            var expected = new HashSet<string>();
            for (ulong i = 0; i < count; i++)
            {
                var key = VisibleSeedCandidateCodec.FormatOrdinal(runtime.Profile, start + i);
                var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, key);
                var truth = ProductionExactSearchEvaluator.Evaluate(before.Model, input);
                Check(truth.Evaluation.Disposition is SearchDisposition.Match or SearchDisposition.NoMatch, "undecided " + key);
                if (truth.IsMatch) expected.Add(key);
            }
            Check(expected.Contains(seed) && expected.Count < count, "share needs a positive and a negative");
            await using var search = await FamilyExecutionCoordinator.StartVerifiedAsync(after, CancellationToken.None,
                failOnPhysicalRecovery: true, gpuAvailable: false);
            await search.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            var hits = new List<string>();
            while (search.TryReadCandidate(out var candidate))
            {
                Check(candidate!.ValidationDisposition == SearchDisposition.Match, "unverified shared result");
                hits.Add(candidate.Seed);
                search.AcknowledgeCandidate(candidate.Seed);
            }
            Check(search.GetProgress() is { State: SearchRunState.Completed, ScannedCount: count, PendingCandidateCount: 0 }
                && hits.Count == expected.Count && expected.SetEquals(hits), "recipient did not reproduce the sender's seeds");
            Console.WriteLine($"SHARED_SEARCH roots={count} hits={string.Join(',', hits)}");
        }

        try
        {
            await Press((Button)AccessTools.Field(typeof(WorkspaceShell), "_search").GetValue(shell)!);
            await Case("share a four-player seed and repeat the search", () => RepeatShare(
                Table(4) with { Ascension = 10, Query = CombinationRegressionChecks.FourIronclads() },
                CombinationRegressionChecks.PartySeed));
            foreach (int count in new[] { 2, 4 })
            {
                int last = count - 1;
                await Case($"empty-P{count}", async () =>
                {
                    await Apply(Table(count, last));
                    await TakeOver(last);
                    await ClearShop(count);
                    Reject();
                    await Click("SearchPlayer" + last);
                    await Click("SearchCategory_transform");
                    await AddCard(replacement);
                    await ClearShop(count);
                    var submitted = frame.CaptureDraft().ForNewSearch().Compile(runtime, out _).NormalizedQuery;
                    Check(submitted.Players[last].Conditions.TransformationAggregate?.TargetMultiset.SequenceEqual([replacement]) == true &&
                        submitted.Players.Take(last).All(p => p.Conditions.TransformationAggregate is null), "only owner submitted");
                    await Click("SearchPlayer" + last);
                    await Click("SearchCategory_transform");
                    await Click(pandora);
                    Check(frame.CaptureDraft().Query.Players[last].Conditions.TransformationAggregate?.TargetMultiset.SequenceEqual([original]) == true,
                        "release returns to original gift target");
                });
            }
            foreach (bool viaSolo in new[] { false, true })
                await Case($"replace-from-{(viaSolo ? "solo" : "party")}", async () =>
                {
                    await Apply(Table(3, 2));
                    await TakeOver(2);
                    await AddCard(replacement);
                    await Resize(2);
                    Check(frame.CaptureDraft().ForNewSearch().Compile(runtime, out _).NormalizedQuery.Players.Count == 2, "only active seats");
                    await ClearShop(2);
                    await Resize(3);
                    Observe("same table", 3);
                    Check(Relic(2) == shops[2] && Combination(2)?.Cards.SequenceEqual([replacement]) == true, "P3 resumes both drafts");
                    await Resize(2);
                    if (viaSolo) await Click("SearchMode0");
                    await Apply(Table(2));
                    await Resize(3);
                    Observe("replacement", 3);
                    Check(Relic(2) is null && Combination(2) is null, "replacement cannot inherit P3");
                });

            await Case("over-capacity", async () =>
            {
                await Apply(Table(2, 1));
                await TakeOver(1);
                await Click("TransformationObjective0");
                Visible<MapQuantityInput>("TransformationRareCount").Value = 10;
                Reject();
                await ClearShop(2);
                Check(Combination(1)?.RareCount == 10 && Visible<Button>("StartSearch").Disabled, "10 > 9 stays blocked");
                Reject();
                await Click("ClearAllConditions");
                Check(frame.CaptureDraft().Query.Players.All(p => p.Conditions.TransformationAggregate is null), "full clear");
                await Click("SearchPlayer1");
                await Click("UndoClearConditions");
                Check(Combination(1)?.RareCount == 10 && Relic(0) == shops[0], "full undo");
                Reject();
            });
            await Case("same-count", async () =>
            {
                await Apply(Table(2, 1));
                await TakeOver(1);
                await AddCard(original);
                await Click("SearchPlayer0");
                await Click("SearchCategory_shop");
                await Click("ClearCategoryConditions");
                Check(Visible<Button>("UndoClearConditions") is { Disabled: false }, "receipt before edit");
                await Click("SearchPlayer1");
                await Click("SearchCategory_transform");
                var tile = Visible<Control>("PartyTransformationEditor").FindChildren("*", "Button", owned: false)
                    .OfType<Button>().Single(b => b.AccessibilityName == names.Resolve(original, GameContentKind.Card));
                await Pick(tile, replacement);
                await Click("SearchPlayer0");
                await Click("SearchCategory_shop");
                frame.UndoClearConditions();
                Observe("same-count edit", 2);
                Check(Relic(0) is null && Combination(1)?.Cards.SequenceEqual([replacement]) == true, "old undo expired");
            });
            await Case("identical replacement", async () =>
            {
                await Apply(Table(2));
                await Click("SearchCategory_shop");
                await Click("ClearCategoryConditions");
                var afterClear = frame.CaptureDraft();
                await Apply(afterClear);
                frame.UndoClearConditions();
                Check(Relic(0) is null && Relic(1) == shops[1], "new table with identical values owns no old undo");
            });
            await Case("mode opening preferences", async () =>
            {
                var combat = SearchQuery.Empty with
                {
                    CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", "ANGER")])
                };
                bool chosen = !store.Preferences.AllowAnyCombatRewardOpening;
                var solo = new WorkbenchSearchDraft(iron, 0, combat with { AllowAnyCombatRewardOpening = !chosen },
                    AncientOptionConditionProfile.BroadDefault) { Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true };
                var party = Table(2);
                party = party with { Query = party.Query with { Players = [party.Query.Players[0],
                    party.Query.Players[1] with { Conditions = combat }] } };
                async Task Choose()
                {
                    await Click("SearchCategory_combat");
                    var option = Visible<CheckButton>("SettingsAnyCombatRewardOpening");
                    Check(!option.Disabled, "opening adjustable");
                    option.ButtonPressed = chosen;
                    await Settle();
                }
                await Apply(solo);
                await Choose();
                Check(frame.CaptureDraft().Query.AllowAnyCombatRewardOpening == chosen, "solo chosen");
                await Apply(party);
                await Click("SearchMode0");
                bool soloKept = frame.CaptureDraft().Query.AllowAnyCombatRewardOpening == chosen;
                await Click("SearchMode1");
                await Click("SearchPlayer1");
                await Choose();
                Check(frame.CaptureDraft().Query.Players[1].Conditions.AllowAnyCombatRewardOpening == chosen, "P2 chosen");
                await Apply(solo);
                await Click("SearchMode1");
                bool partyKept = frame.CaptureDraft().Query.Players[1].Conditions.AllowAnyCombatRewardOpening == chosen;
                Console.WriteLine($"MODE chosen={chosen} soloKept={soloKept} partyKept={partyKept}");
                Check(soloKept && partyKept, "loading one mode keeps the other mode's opening");
            });
            await Case("solo empty and release", async () =>
            {
                var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
                var solo = new WorkbenchSearchDraft(iron, 0, SearchQuery.Empty with
                {
                    OpeningRoute = new(leafy),
                    StructuredOpeningEffects = [new(leafy, NeowStructuredConditionKind.ExactUnorderedPair,
                        NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [original], AllowDuplicateOutputs: true)]
                }, AncientOptionConditionProfile.BroadDefault) { Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true };
                await Apply(solo);
                await Click("SearchCategory_transform");
                const string toggle = "TransformationSourceToggle_N_LeafyPoultice";
                await Click(toggle);
                await Click("TransformationObjective1");
                Reject();
                await Click("ClearAllConditions");
                await Click("UndoClearConditions");
                Reject();
                await AddCard(replacement);
                var filled = frame.CaptureDraft().Query;
                Check(filled.TransformationAggregate?.TargetMultiset.SequenceEqual([replacement]) == true &&
                    filled.StructuredOpeningEffects.Count == 0, "original suspended");
                await Click("SearchCategory_neow");
                async Task Leafy()
                {
                    string label = names.Resolve(leafy, GameContentKind.Relic);
                    var tile = Visible<Control>("NeowSources").FindChildren("*", "Button", owned: false).OfType<Button>()
                        .Single(b => b.AccessibilityName == label || b.GetChildren().OfType<Label>().Any(l => l.Text == label));
                    await Press(tile);
                }
                await Leafy();
                var suspended = frame.CaptureDraft();
                Check(suspended.Query.OpeningRoute is null && suspended.Query.TransformationAggregate is null &&
                    suspended.TransformationEditor?.Cards.SequenceEqual([replacement]) == true, "source removal only suspends");
                await Leafy();
                Check(frame.CaptureDraft().Query.TransformationAggregate?.TargetMultiset.SequenceEqual([replacement]) == true,
                    "returning source resumes authored card");
                await Click("SearchCategory_transform");
                await Click(toggle);
                var released = frame.CaptureDraft().Query;
                Check(released.TransformationAggregate is null && released.StructuredOpeningEffects.Single().OutputKeys.SequenceEqual([original]),
                    "original reinstated");
            });
            await Case("shared clear and parked seat", async () =>
            {
                await Apply(Table(3, 2));
                await TakeOver(2);
                await Click("SearchCategory_map");
                await Click("ClearCategoryConditions");
                Check(map.ExportQuery(SearchQuery.Empty).StandardMaps.Count == 0 && Relic(2) == shops[2], "clear shared only");
                await Click("UndoClearConditions");
                Check(map.ExportQuery(SearchQuery.Empty).StandardMaps.SequenceEqual(Table(3).Query.StandardMaps), "restore shared");
                Reject();
                await Resize(2);
                Check(frame.CaptureDraft().Query.Players.Count == 2, "departed unfinished seat is out of scope");
                await Click("ClearAllConditions");
                Check(frame.CaptureDraft().Query.Players.All(p => ShopTarget(p.Conditions) is null), "clear active table");
                await Resize(3);
                frame.UndoClearConditions();
                Check(Relic(0) is null && Relic(1) is null && Relic(2) == shops[2] &&
                    Combination(2) is { Cards.Count: 0 }, "old undo expired and departed seat still owns unfinished input");
                Observe("shared source cleared while away", 3);
                Check(frame.CaptureDraft().Query.Players[2].Conditions.TransformationAggregate is null &&
                    ancient.ExportPartyEditorState(2).Transformations?.Single().Cards.SequenceEqual([original]) == true,
                    "cleared shared identity suspends the combination and original together");
            });
            await Case("preview, apply from solo, history", async () =>
            {
                var preset = QueryHistoryEntry.SavedConditions("pair", "Two", Table(2), DateTimeOffset.UnixEpoch);
                var code = SearchPresetShare.Encode(preset);
                await Apply(Table(3, 2));
                await TakeOver(2);
                await AddCard(replacement);
                await Resize(2);
                await Preview(code);
                await Press((Button)AccessTools.Field(typeof(WorkspaceShell), "_search").GetValue(shell)!);
                await Resize(3);
                Check(Relic(2) == shops[2] && Combination(2)?.Cards.SequenceEqual([replacement]) == true, "preview keeps P3");
                await Resize(2);
                await Click("SearchMode0");
                await Preview(code);
                await Click("UseLibraryPreset");
                Check(frame.IsVisibleInTree() && frame.CaptureDraft().Players.Count == 2, "apply pair from library");
                await Resize(3);
                Check(Relic(2) is null && Combination(2) is null, "applied from solo discards former P3");

                await Apply(Table(3, 2));
                await Resize(2);
                var history = new QueryHistoryEntry { Id = "old", Draft = Table(2).WithoutEditorSnapshots() };
                string old = JsonSerializer.Serialize(history);
                frame.LoadQueryHistory(history, "Two");
                await Settle();
                await Resize(3);
                Check(Relic(0) == shops[0] && Relic(1) == shops[1] && Relic(2) is null &&
                    JsonSerializer.Serialize(history) == old, "snapshot-free history replaces without modifying history");
            });
            if (ordinaryShelf) await Case("snapshot-free fixed companion history", async () =>
            {
                var bones = BaseGameModelKeys.Relics.NeowsBones;
                var tablet = BaseGameModelKeys.Relics.HeftyTablet;
                var query = SearchQuery.Empty with
                {
                    OpeningRoute = new(bones),
                    OpeningRouteRelicRequirement = new(bones, [BaseGameModelKeys.Relics.LeafyPoultice, tablet]),
                    TransformationAggregate = new(TransformationOpening.BonesLeafyOther, TransformationPickupOrder.Any,
                        false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [original]) { CompanionRelic = tablet },
                    CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new(CombatPotionSlotRequirement.NoDrop, null)])
                };
                var saved = new WorkbenchSearchDraft(iron, 10, query, AncientOptionConditionProfile.BroadDefault)
                    { Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true, GameVersion = version, Profile = runtime.Profile.ProfileId };
                frame.LoadQueryHistory(new QueryHistoryEntry { Id = "fixed", Draft = saved }, "Fixed companion");
                await Settle();
                var restored = frame.CaptureDraft();
                Check(QueryHistoryIdentity.Key(restored) == QueryHistoryIdentity.Key(saved) &&
                    restored.Query.TransformationAggregate?.CompanionRelic == tablet,
                    "the same cards on the opening page would resume a different search");
                await RepeatShare(restored, "000000001VBA");
            });
            await Case("legacy P2 offer", async () =>
            {
                var row = Table(2);
                var golden = BaseGameModelKeys.Relics.GoldenPearl;
                row = row with { Query = row.Query with { Players = [row.Query.Players[0],
                    row.Query.Players[1] with { Offers = new([], [golden], []) }] } };
                var history = new QueryHistoryEntry { Id = "offer", Draft = row };
                frame.LoadQueryHistory(history, "Old offer");
                await Settle();
                var loaded = frame.CaptureDraft().Query.Players;
                Check(loaded[1].Offers.All.SequenceEqual([golden]) && loaded[0].Offers.IsEmpty &&
                    loaded.All(p => p.Conditions.LegacyNeow.NeowRelics.IsEmpty) &&
                    ancient.NeowOfferConditions(1).LegacyNeow.NeowRelics.All.SequenceEqual([golden]),
                    "legacy P2 offer stays editable with its original query identity");
                await Click("ClearAllConditions");
                Check(frame.CaptureDraft().Query.Players.All(p => p.Offers.IsEmpty), "legacy offer cleared");
                await Click("UndoClearConditions");
                Check(frame.CaptureDraft().Query.Players[1].Offers.All.SequenceEqual([golden]), "legacy offer restored");
            });
            await Case("daily, drawing, density, environments and disk", async () =>
            {
                const string seed = "000000000001";
                async Task Verify(bool drawing)
                {
                    var draft = frame.CaptureDraft();
                    Check(draft.MapEditor!.Acts[0] is { Daily.Minimum: 99, Nodes: [{ Room: StandardMapRoomType.Monster }] } act &&
                        act.DrawingMode == drawing, "both map drafts");
                    var request = draft.ForExecution();
                    var verdict = (await frame.CheckSavedSeeds(request, QueryHistoryIdentity.Key(request), [seed], CancellationToken.None))[seed];
                    Console.WriteLine($"MAP seed={seed} drawing={drawing} verdict={verdict.ValidationDisposition} issue={verdict.ValidationIssue}");
                    Check(verdict.ValidationDisposition == (drawing ? SearchDisposition.Match : SearchDisposition.NoMatch), "active route alone decides");
                }
                var solo = new WorkbenchSearchDraft(iron, 0, SearchQuery.Empty with
                {
                    StandardMaps = [new(1, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 99, true)]
                }, AncientOptionConditionProfile.BroadDefault)
                {
                    Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
                    MapEditor = new(1, [new(1, false, new(StandardMapMetric.ReachableMaxElite, 99),
                        [new(1, StandardMapRoomType.Monster, 0, 1)])])
                };
                if (!frame.IsVisibleInTree()) await Press((Button)AccessTools.Field(typeof(WorkspaceShell), "_search").GetValue(shell)!);
                frame.RestoreDraft(solo, render: false);
                frame.RefreshInterface();
                await Settle();
                await Click("SearchCategory_map");
                await Click("MapScope1");
                await Verify(false);
                await Click("MapDrawingMode");
                await Verify(true);
                await Click("FilterSimple");
                await Verify(true);
                await Click("FilterPro");
                await Verify(true);
                store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                await Settle();
                await Apply(Table(2));
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                await Settle();
                await Verify(true);
                frame.CloseSearch();
                store.FlushAll();
                var saved = new SearchWorkspace(directory, initializeSearchCursor: false);
                var disk = saved.LoadWorkbench(SeedSearchEnvironment.Ordinary)!;
                Check(saved.LoadWorkbench(SeedSearchEnvironment.Compatible) is { Players.Count: 2 }, "separate compatible table");
                frame.RestoreDraft(disk, render: false);
                frame.RefreshInterface();
                await Settle();
                await Verify(true);
                await Click("SearchCategory_map");
                await Click("MapDailyMode");
                await Verify(false);
                Console.WriteLine($"DISK directory={directory}");
            });
            await Case("environment retains inactive roster and away seats", async () =>
            {
                await Apply(Table(3, 2));
                await Resize(2);
                await Click("SearchMode0");
                store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                await Settle();
                if (frame.CaptureDraft().Players.Count == 0) await Click("SearchMode1");
                await Click("SearchPlayer0");
                await Click("SearchCategory_shop");
                await Click("ClearCategoryConditions");
                var profile = Visible<OptionButton>("SearchPartyProfileSeat");
                profile.Select(2);
                profile.EmitSignal(OptionButton.SignalName.ItemSelected, 2);
                await Settle();
                await Click("SearchMode0");
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                await Settle();
                await Click("SearchMode1");
                Check(Relic(0) == shops[0], "compatible clear cannot modify ordinary P1");
                await Resize(3);
                Check(Relic(2) == shops[2] && frame.CaptureDraft().Query.Players[2].Conditions.TransformationAggregate != null,
                    "P3 survives a trip through the other source");
                store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                await Settle();
                await Click("SearchMode1");
                Check(Relic(0) == null && frame.CaptureDraft().Players[1].UnlockSource == "CapturedLocalProfile",
                    "compatible P2 profile and P1 edit survive");
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                await Settle();
            });
            await Case("unfinished group protects other seats on disk", async () =>
            {
                await Apply(Table(2, 1));
                await TakeOver(1);
                await Click("SearchPlayer0");
                await Click("SearchCategory_shop");
                await Click("ClearCategoryConditions");
                store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                await Settle();
                Check(store.SearchEnvironment == SeedSearchEnvironment.Compatible, "source changed");
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                await Settle();
                Reject();
                Check(Relic(0) == null && Relic(1) == shops[1], "P1 clear retained with unfinished P2");
                var disk = new SearchWorkspace(directory, false).LoadWorkbench(SeedSearchEnvironment.Ordinary)!;
                Check(disk.UnfinishedTransformation == "integration.transform.capacity", "stored as editor-only");
                try { disk.Compile(runtime, out _); throw new Exception("Incomplete draft compiled"); }
                catch (InvalidOperationException ex) when (ex.Message == disk.UnfinishedTransformation) { }
                frame.RestoreDraft(disk, render: false);
                frame.RefreshInterface();
                await Settle();
                Reject();
                Check(Relic(0) == null && Relic(1) == shops[1] && Combination(1) is { Objective: 1, Cards.Count: 0 },
                    "restored both edits, no aggregate invented");
            });
            await Case("legacy sparse shop range", async () =>
            {
                ModelKey mirror = new("RELIC", "DOLLYS_MIRROR");
                var query = SearchQuery.Empty with { RelicShopSequenceConditions =
                    [new(3, CombatRewardSequenceOrderMode.Unordered, [null, null, mirror])] };
                frame.RestoreDraft(new(iron, 10, query, AncientOptionConditionProfile.BroadDefault)
                    { Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true }, render: false);
                frame.RefreshInterface();
                await Settle();
                await Click("SearchCategory_shop");
                await Press(Visible<Button>("ShopOrderRelic"));
                await Press(Visible<Button>("ShopDecreaseRelic"));
                Check(shop.BuildRelicConditions().Single() is { Count: 3, Slots: [null, null, var last] } && last == mirror,
                    "ordered cannot discard the third shop");
                await Press(Visible<Button>("ShopOrderRelic"));
                Check(shop.BuildRelicConditions().Single().Slots[2] == mirror, "toggle alone preserves legacy position");
                await Press(Visible<Button>("ShopDecreaseRelic"));
                Check(shop.BuildRelicConditions().Single() is { Count: 2, Slots: [var first, null] } && first == mirror,
                    "explicit unordered shrink preserves the relic");
            });
            await Case("submit active seats", async () =>
            {
                await Apply(Table(2, 1));
                await TakeOver(1);
                await ClearShop(2);
                Check(Visible<Button>("StartSearch").Disabled && store.ResultBatch?.Start is null, "no incomplete submission");
                await Click("SearchPlayer1");
                await Click("SearchCategory_transform");
                await AddCard(replacement);
                await Click("SearchPlayer0");
                await Click("SearchCategory_shop");
                await Click("StartSearch");
                for (int i = 0; i < 240 && store.ResultBatch?.Start is null && store.Runtime.Receiving; i++) await Settle();
                var start = store.ResultBatch?.Start ?? throw new InvalidOperationException("missing submitted batch");
                store.Runtime.Cancel();
                var query = start.Plan.Model.CompiledSearch.NormalizedQuery;
                var submitted = query.Players.Select(p => new
                {
                    p.Slot, Relic = ShopTarget(p.Conditions),
                    Cards = p.Conditions.TransformationAggregate?.TargetMultiset.Select(card => card.Entry).ToArray()
                }).ToArray();
                Console.WriteLine("SUBMITTED " + JsonSerializer.Serialize(new
                    { start.Plan.WorkerCount, start.Plan.RunOptions.SkipExactValidation, submitted, query.StandardMaps }));
                Check(start.Plan.WorkerCount == 1 && !start.Plan.RunOptions.SkipExactValidation &&
                    submitted.Length == 2 && submitted[0].Cards is null && submitted[1].Cards?.SequenceEqual([replacement.Entry]) == true &&
                    submitted.Select(p => p.Relic).SequenceEqual(shops.Take(2)) &&
                    query.StandardMaps.SequenceEqual(Table(2).Query.StandardMaps), "actual search has both shops and P2's active target");
                for (int i = 0; i < 120 && store.Runtime.Receiving; i++) await Settle();
                Check(!store.Runtime.Receiving, "focused submission stopped");
            });
        }
        finally { store.Runtime.Cancel(); shell.CleanupForTopLevelClose(); scene.Free(); }
        Console.WriteLine($"WORKBENCH_DRAFT checks={checks} game={version} failures={string.Join(",", failures)}");
        return failures.Count > 0 ? 1 : 0;
    }
}
