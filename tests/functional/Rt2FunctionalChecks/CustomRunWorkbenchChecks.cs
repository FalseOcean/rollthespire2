using System.Text.Json;
using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;
using HarmonyLib;

namespace RolltheSpire2.Tests.FastSearch;

internal static class CustomRunWorkbenchChecks
{
    internal static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("CustomRunWorkbench", "0.114.0");
        string evidence = Path.Combine(Path.GetTempPath(), "rt2-custom-workbench", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        var store = new SearchWorkspace(evidence, false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        // This synchronous editor check reads the installed batch immediately after Start.
        // CPU avoids the asynchronous device probe without skipping Production Exact.
        store.Preferences.SearchMode = "CPU";
        // This scenario operates the advanced Ancient matching modes.
        store.SetProfessionalInterface(true);
        var panel = new Control { Size = new(1600, 900), Theme = MainPanelTheme.Create() };
        var frame = new QueryWorkbenchFrame(runtime, store) { Size = new(1536, 772) };
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(panel);
        panel.AddChild(frame);
        frame.AttachOverlay(panel);
        int checks = 0;
        var text = JsonUiTextProvider.CreateUi13("en");

        void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
            Console.WriteLine("CUSTOM_RUN_WORKBENCH_CHECK " + message);
            checks++;
        }

        T? Find<T>(Node root, string name) where T : Node => root.FindChild(name, owned: false) as T;
        T Named<T>(string name) where T : Node => Find<T>(frame, name)
            ?? throw new InvalidOperationException("Missing control " + name);
        void Press(BaseButton button)
        {
            if (button.Disabled || !button.IsVisibleInTree()) throw new InvalidOperationException("Inactive control " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        void Click(string name) => Press(Named<Button>(name));
        void Toggle(string name, bool enabled)
        {
            var button = Named<BaseButton>(name);
            if (button.Disabled || !button.IsVisibleInTree()) throw new InvalidOperationException("Inactive toggle " + name);
            button.SetPressedNoSignal(enabled);
            button.EmitSignal(BaseButton.SignalName.Toggled, enabled);
        }
        static IEnumerable<T> Descend<T>(Node node) where T : Node
        {
            foreach (var child in node.GetChildren())
            {
                if (child is T target) yield return target;
                foreach (var descendant in Descend<T>(child)) yield return descendant;
            }
        }
        static Button Caption(Node parent, string text) =>
            Descend<Button>(parent).Single(b => b.IsVisibleInTree() && b.Text == text);
        void PickFirst()
        {
            var picker = Find<Control>(panel, "WorkbenchObjectPicker")!;
            Check(picker.IsVisibleInTree(), "picker opens from the visible editor");
            Press(Descend<GridContainer>(picker).SelectMany(grid => grid.GetChildren().OfType<Button>()).First());
        }
        void OpenConfiguration()
        {
            if (Find<Control>(frame, "SearchRunConfiguration") is null) Click("SearchRunConfigurationEntry");
        }
        SearchQuery Solo() => frame.CaptureDraft().Query;

        try
        {
            frame.Refresh("en", text);
            OpenConfiguration();
            Toggle("SearchCustomRunEnabled", true);
            Check(Solo().CustomRun is { BaseMode: "Standard", Modifiers.Length: 0 } &&
                Find<Control>(frame, "CustomOpeningGoals")?.IsVisibleInTree() != true,
                "zero modifiers retain custom identity and use the ordinary opening editor");
            string[] sources = ["DRAFT", "SEALED_DECK", "INSANITY", "ALL_STAR", "SPECIALIZED"];
            foreach (var source in sources)
            {
                Toggle("SearchModifier_" + source, true);
                Click("SearchCategory_map");
                Check(Find<Control>(frame, "CustomOpeningGoals")?.IsVisibleInTree() != true &&
                    Named<Control>("SearchRunConfiguration").IsVisibleInTree(),
                    source + " switching out of opening keeps the configuration nonmodal");
                Click("SearchCategory_neow");
                var editor = Named<Control>("CustomOpeningGoals");
                Control Targets() => Find<Control>(editor, "OpeningSource_" + source)!;
                Check(Targets().IsVisibleInTree() && sources.Count(id => Find<Control>(editor, "OpeningSource_" + id) != null) == 1,
                    source + " has its own section and disabled sources have no panels");
                bool offered = source is "DRAFT" or "SEALED_DECK";
                if (offered) Press(Find<Button>(Targets(), "OpeningOfferToggle")!);
                Control Group() => Find<Control>(Targets(), offered ? "OfferedTargets" : "TakeTargets")!;
                void AddFirst()
                {
                    Press(Find<Button>(Group(), "CustomOpeningAddCard")!);
                    PickFirst();
                }
                AddFirst();
                AddFirst();
                var tiles = Find<HFlowContainer>(Group(), "OpeningCardTiles")!;
                Check(tiles.GetChildCount() == 3 && tiles.GetChild(2).Name == "CustomOpeningAddCard" && tiles.GetChild(0).GetChild<Button>(0).AccessibilityName ==
                    tiles.GetChild(1).GetChild<Button>(0).AccessibilityName && !Descend<SpinBox>(Group()).Any(),
                    source + " displays two occupied tiles for two requested copies");
                Check(Find<Button>(Group(), "CustomOpeningAddRare") is null, source + " has no separate rare-card entry");
                var goal = Solo().CustomOpeningCardGoals!.Single(g => g.Source == source);
                Check(goal.Cards is [{ Minimum: 2 }] && goal.MinimumRare == 0 && goal.CandidatesOnly == offered,
                    source + " repeated tile selection adds one required copy; the original target scope is preserved");
                Toggle("SearchModifier_" + source, false);
                Check(Solo().CustomOpeningCardGoals!.Any(g => g.Source == source) &&
                    frame.CaptureDraft().ForNewSearch().Query.CustomOpeningCardGoals == null &&
                    Find<Control>(frame, "CustomOpeningGoals")?.IsVisibleInTree() != true,
                    source + " is retained in the draft and omitted from normal opening and current search");
            }

            Toggle("SearchModifier_VINTAGE", true);
            Click("SearchCategory_combat");
            var relicMode = Named<Control>("CombatRelicSpecificMode");
            Check(relicMode.IsVisibleInTree() && Find<Control>(frame, "CombatCardSpecificMode") is null,
                "Vintage replaces the normal battle card target with the relic target controls");
            var relicAdd = relicMode.GetParent().GetChildren().OfType<Button>()
                .First(button => button.Text == "+" && !button.Disabled && button.AccessibilityName == text.Get("picker.any_choose_result"));
            Press(relicAdd);
            PickFirst();
            Check(Solo().CombatRelicRewards is { } rewards && rewards.Slots.Count(k => k.HasValue) == 1,
                "a relic chosen from the actual Vintage picker is exported into the search draft");
            string relicTarget = JsonSerializer.Serialize(Solo().CombatRelicRewards);
            Toggle("SearchModifier_BIG_GAME_HUNTER", true);
            frame._Process(0);
            Check(Named<Label>("CombatRewardsPaused").IsVisibleInTree() && Find<Control>(frame, "CombatRelicSpecificMode") is null &&
                Named<Button>("ClearCategoryConditions").Disabled &&
                Descend<Label>(Named<Button>("SearchCategory_combat")).Any(l => l.Visible && l.Text == "Paused"),
                "Big Game Hunter pauses the whole reward editor, including Vintage and the category count");
            Click("SearchCategory_events");
            Click("SearchCategory_map");
            Click("SearchCategory_combat");
            var paused = frame.CaptureDraft();
            store.SaveWorkbench(paused);
            Check(store.LoadWorkbench() is { Query.CustomRun: null, Query.CombatRelicRewards: not null } &&
                frame.CapturePreset().Workbench is { Query.CombatRelicRewards: null, Query.CustomRun: not null },
                "autosave retains dormant targets while the new preset captures its actual modifiers and active conditions");
            OpenConfiguration();
            Toggle("SearchModifier_BIG_GAME_HUNTER", false);
            Check(Named<Control>("CombatRelicSpecificMode").IsVisibleInTree() &&
                JsonSerializer.Serialize(Solo().CombatRelicRewards) == relicTarget,
                "removing Big Game Hunter restores the same Vintage relic in this editing session");
            Toggle("SearchModifier_VINTAGE", false);
            Check(Named<Control>("CombatCardSpecificMode").IsVisibleInTree() && Solo().CombatRelicRewards is not null &&
                Descend<Label>(frame).Any(label => label.IsVisibleInTree() && label.Text == "Relic targets require Vintage"),
                "turning off Vintage restores ordinary controls and keeps incompatible targets visibly authored");
            Toggle("SearchModifier_VINTAGE", true);

            Toggle("SearchModifier_DRAFT", true);
            var archived = frame.CaptureDraft();
            archived = archived with { AncientPremises = archived.AncientPremises with { DarvAllowPandorasBoxRelicSet = false } };
            store.SaveWorkbench(archived);
            var stored = store.LoadWorkbench()!;
            string autosave = store.PrepareWorkbenchRead().Path;
            Check(!File.ReadAllText(autosave).Contains("VINTAGE", StringComparison.Ordinal),
                "the automatic editor file does not store the last modifier list");
            File.WriteAllText(autosave, JsonSerializer.Serialize(archived, RolltheSpire2.Ui.Persistence.SearchPresetStore.CreateJsonOptions()));
            Check(store.LoadWorkbench() is { Query.CustomRun: null, Query.CustomOpeningCardGoals.Length: > 0 },
                "reading an older editor file ignores its custom mode and retains its opening goals");
            frame.RestoreDraft(stored);
            frame.Refresh("en", text);
            Check(Solo().CustomRun is null &&
                JsonSerializer.Serialize(Solo().CustomOpeningCardGoals) == JsonSerializer.Serialize(archived.Query.CustomOpeningCardGoals) &&
                JsonSerializer.Serialize(Solo().CombatRelicRewards) == JsonSerializer.Serialize(archived.Query.CombatRelicRewards),
                "solo editor keeps opening and reward targets across restarts without restoring custom mode");
            Click("SearchCategory_neow");
            frame.ClearCategoryConditions();
            Check(JsonSerializer.Serialize(Solo().CustomOpeningCardGoals) == JsonSerializer.Serialize(archived.Query.CustomOpeningCardGoals),
                "clearing the ordinary Neow page leaves saved modifier targets intact");
            frame.RestoreDraft(archived);
            frame.Refresh("en", text);

            Click("SearchCategory_ancient");
            var settings = Named<Control>("AncientMatchingSettings");
            var eligibility = Caption(settings, text.Get("query.ancient.eligibility.edit"));
            Check(eligibility.Position.Y < Named<Control>("AncientModeBasic").Position.Y,
                "eligibility controls precede matching mode selection");
            Press(eligibility);
            settings = Named<Control>("AncientMatchingSettings");
            Check(settings.GetChildren().OfType<Button>().Count(button => button.Position.Y == 44) == 7 &&
                frame.CaptureDraft().AncientPremises.DarvAllowPandorasBoxRelicSet,
                "vanilla eligibility omits Touch and ignores the retired Pandora checkbox in an old draft");
            var ancient = Descend<AncientSearchEditor>(frame).Single();
            var pandoraAvailable = (Func<bool>)AccessTools.Property(typeof(AncientSearchEditor), "PandoraAvailable").GetValue(ancient)!;
            Check(!pandoraAvailable(), "Pandora runtime eligibility follows the enabled deck-clearing modifier");
            Toggle("SearchModifier_DRAFT", false);
            Check(pandoraAvailable(), "ordinary starter deck restores Pandora eligibility without a separate toggle");

            frame.SetSearchMode(true);
            OpenConfiguration();
            Toggle("SearchCustomRunEnabled", true);
            Toggle("SearchModifier_ALL_STAR", true);
            Click("SearchCategory_neow");
            for (int i = 0; i < 2; i++)
            {
                Press(Find<Button>(Named<Control>("OpeningSource_ALL_STAR"), "CustomOpeningAddCard")!);
                PickFirst();
            }
            Click("SearchPlayer1");
            Press(Find<Button>(Named<Control>("OpeningSource_ALL_STAR"), "CustomOpeningAddCard")!);
            PickFirst();
            var party = frame.CaptureDraft();
            Check(party is { Query.CustomRun.Modifiers.Length: 1, Players.Count: 2 } &&
                party.Query.Players[0].Conditions.CustomOpeningCardGoals is [{ Cards: [{ Minimum: 2 }], MinimumRare: 0 }] &&
                party.Query.Players[1].Conditions.CustomOpeningCardGoals is [{ Cards.Length: 1, MinimumRare: 0 }],
                "two party seats author separate custom conditions against one shared configuration");
            store.SaveWorkbench(party);
            frame.RestoreDraft(store.LoadWorkbench()!);
            frame.Refresh("en", text);
            Click("SearchCategory_neow");
            Check(JsonSerializer.Serialize(frame.CaptureDraft().Query) == JsonSerializer.Serialize(party.Query with { CustomRun = null }),
                "automatic party restore retains both seat conditions without a stale shared configuration");
            OpenConfiguration();
            Toggle("SearchCustomRunEnabled", true);
            Toggle("SearchModifier_BIG_GAME_HUNTER", true);
            Click("SearchCategory_combat");
            Check(Named<Label>("CombatRewardsPaused").IsVisibleInTree(), "the party reward editor pauses for P2");
            Click("SearchPlayer0");
            Check(Named<Label>("CombatRewardsPaused").IsVisibleInTree(), "the same lobby configuration pauses P1");
            Toggle("SearchModifier_BIG_GAME_HUNTER", false);
            Check(Named<Control>("CombatCardSpecificMode").IsVisibleInTree(), "ordinary party reward editing resumes");
            var onlyReward = paused.WithoutEditorSnapshots() with { UseFullUnlocks = true, Query = SearchQuery.Empty with
                { CustomRun = paused.Query.CustomRun, CombatRelicRewards = paused.Query.CombatRelicRewards } };
            var legacyOnly = onlyReward with { Query = SearchQuery.Empty with {
                CustomRun = new("Standard", [new("SPECIALIZED")]), CustomOpeningCardGoals = [new(null, false, [], MinimumRare: 1)] } };
            var combination = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
                true, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [new("CARD","RAMPAGE")])
                { AncientSource = TransformationAncientSource.Astrolabe, AncientAct = 2 };
            var transforms = new EventResultSearchCondition[]
            {
                new(EventResultConditionKind.MorphicGroveGroupInitialBasicsContains, new("CARD","RAMPAGE")),
                new(EventResultConditionKind.TrialNondescriptInitialBasicsContains, new("CARD","BARRICADE"))
            };
            var mixed = legacyOnly with { Query = SearchQuery.Empty with {
                AncientBranches = [new(2, new("EVENT","DARV"), [new("RELIC","ASTROLABE")], [])],
                EventSequenceConstraints = [new(1, null, SearchSequenceRangeMode.FirstN, 3,
                    new([new("EVENT","MORPHIC_GROVE")], [], []))], EventResultConditions = transforms,
                TransformationAggregate = combination } };
            foreach (string modifier in new[] { "DRAFT", "SEALED_DECK", "INSANITY", "SPECIALIZED", "ALL_STAR" })
            {
                var configured = mixed with { Query = mixed.Query with { CustomRun = new("Standard", [new(modifier)]) } };
                var effective = configured.ForNewSearch().Query;
                bool replaced = modifier is "DRAFT" or "SEALED_DECK" or "INSANITY";
                Check(effective.AncientBranches.Single().OptionAny.Single().Entry == "ASTROLABE" &&
                    effective.EventSequenceConstraints.Count == 1 && (replaced
                    ? effective.TransformationAggregate == null && effective.EventResultConditions is
                        [{ Kind: EventResultConditionKind.TrialCase, TrialCase: TrialCaseTarget.Nondescript }]
                    : effective.TransformationAggregate == combination && effective.EventResultConditions.SequenceEqual(transforms)) &&
                    configured.Query.EventResultConditions.Count == 2 && configured.Query.TransformationAggregate == combination,
                    modifier + " preserves event and Astrolabe offers, projects only starter-dependent outcomes");
            }
            var dual = party with { Query = party.Query with { CustomRun = new("Standard", [new("INSANITY")]),
                Players = party.Query.Players.Select(p => p with { Conditions = p.Conditions with
                    { EventResultConditions = [transforms[p.Slot]] } }).ToArray() } };
            var dualEffective = dual.ForNewSearch().Query.Players;
            Check(dualEffective[0].Conditions.EventResultConditions.Count == 0 &&
                dualEffective[1].Conditions.EventResultConditions is
                    [{ Kind: EventResultConditionKind.TrialCase, TrialCase: TrialCaseTarget.Nondescript }] &&
                dual.Query.Players.All(p => p.Conditions.EventResultConditions.Count == 1),
                "party seats retain their separate authored card targets and only the applicable Trial branch remains active");
            var transformOnly = mixed with { Query = SearchQuery.Empty with { CustomRun = new("Standard", [new("DRAFT")]),
                EventResultConditions = [transforms[0]] } };
            try
            {
                store.Runtime.StartAsync(transformOnly, runtime, 1, 1, null).GetAwaiter().GetResult();
                throw new InvalidOperationException("A paused transform started an empty search");
            }
            catch (InvalidOperationException e) when (e.Message == "query.custom.paused_only")
            { Check(!store.Runtime.Receiving, "a paused starter-only outcome cannot start an empty search"); }
            frame.RestoreDraft(transformOnly with { EventEditor = null, TransformationEditor = null });
            frame.Refresh("en", text);
            Click("SearchCategory_events");
            var events = Descend<EventSearchEditor>(frame).Single();
            events.FocusEvent(new("EVENT","MORPHIC_GROVE"));
            Check(Descend<Label>(events).Any(l => l.IsVisibleInTree() && l.Text == text.Get("query.custom.starter_targets_paused")) &&
                !Descend<Label>(Named<Button>("SearchCategory_events")).Any(l => l.Visible && l.Text == "1"),
                "an event-only transform shows its pause and no active result count");
            Click("SearchCategory_transform");
            Check(Descend<Label>(Named<Button>("SearchCategory_transform")).Any(l => l.Visible && l.Text == "Paused") &&
                Named<Button>("ClearCategoryConditions").Disabled, "paused combinations retain their previous targets");
            Click("StartSearch");
            Check(!store.Runtime.Receiving && Descend<Label>(frame).Any(l => l.Text == text.Get("query.custom.paused_only")),
                "Start explains why the stored transformation has no active filters");
            Click("SearchCategory_events");
            OpenConfiguration();
            Toggle("SearchModifier_DRAFT", false);
            Check(frame.CaptureDraft().ForNewSearch().Query.EventResultConditions is
                [{ Kind: EventResultConditionKind.MorphicGroveGroupInitialBasicsContains, TargetKey.Entry: "RAMPAGE" }],
                "removing the deck replacement restores the selected transformation card");
            var retainedRare = legacyOnly with { Query = legacyOnly.Query with
                { CustomOpeningCardGoals = [new("SPECIALIZED", false, [], MinimumRare: 1)] } };
            frame.RestoreDraft(retainedRare);
            frame.Refresh("en", text);
            Click("SearchCategory_neow");
            Check(frame.CaptureDraft().ForNewSearch().Query.CustomOpeningCardGoals is [{ MinimumRare: 1 }] &&
                Descend<Label>(Named<Control>("CustomOpeningGoals")).Any(l => l.Text == text.Get("query.custom.saved_rare")),
                "an existing named-source rare minimum stays visible and active after restoring the draft");
            frame.RestoreDraft(legacyOnly);
            frame.Refresh("en", text);
            Click("SearchCategory_neow");
            var legacyNotice = text.Get("query.custom.legacy_combined_paused");
            Check(Descend<Label>(Named<Control>("CustomOpeningGoals")).Any(l => l.Text == legacyNotice) &&
                frame.CaptureDraft().ForNewSearch().Query.CustomOpeningCardGoals == null,
                "an old combined-only draft explains why its target is paused");
            Click("StartSearch");
            Check(!store.Runtime.Receiving, "a paused combined-only draft cannot start an unfiltered search");
            frame.RestoreDraft(onlyReward);
            frame.Refresh("en", text);
            Click("StartSearch");
            Check(!store.Runtime.Receiving && Descend<Label>(frame).Any(l => l.Text == text.Get("query.combat.paused_only")),
                "starting with only a paused reward explains which condition to change");
            var withMap = onlyReward with { Query = onlyReward.Query with
                { StandardMaps = [new(1, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 1)] } };
            frame.RestoreDraft(withMap);
            frame.Refresh("en", text);
            Click("StartSearch");
            Check(store.ResultBatch?.Start?.Draft.Query is { CombatRelicRewards: null, StandardMaps.Count: 1 } &&
                store.LoadWorkbench()?.Query.CombatRelicRewards is not null,
                "Start saves only the active map in the result batch and keeps the editable reward on disk");
            File.WriteAllText(Path.Combine(evidence, "custom-run-workbench.json"), JsonSerializer.Serialize(
                new { passed = true, checks, startingCardSources = sources, solo = archived, party }));
            Console.WriteLine($"CUSTOM_RUN_WORKBENCH_PASS checks={checks};evidence={evidence}");
            return 0;
        }
        finally { store.Runtime.Cancel(); panel.Free(); }
    }
}
