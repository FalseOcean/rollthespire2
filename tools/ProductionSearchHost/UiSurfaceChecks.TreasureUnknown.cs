using System.Reflection;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    // A bounded product-control scenario: no seed search or performance suite.
    private static async Task RunTreasureUnknownChecks(Node root, string output, ModRuntimeSnapshot runtime)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        T Field<T>(object value, string name) => (T)value.GetType().GetField(name, flags)!.GetValue(value)!;
        void Set(object value, string name, object data) => value.GetType().GetField(name, flags)!.SetValue(value, data);
        object? Call(object value, string name, params object?[] args) => value.GetType().GetMethod(name, flags)!.Invoke(value, args);
        int checks = 0;
        void Check(bool value, string description)
        { checks++; if (!value) throw new InvalidOperationException("TreasureUnknownUi:" + description); }
        async Task Frames(int count = 3)
        { for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame); }
        IEnumerable<Node> Nodes(Node node)
        {
            yield return node;
            foreach (Node child in node.GetChildren()) foreach (Node nested in Nodes(child)) yield return nested;
        }
        T Find<T>(Node node, string name) where T : Node => (T)node.FindChild(name, true, false);
        void Choose(Node editor, string name, int index)
        {
            var option = Find<OptionButton>(editor, name);
            option.Select(index); option.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
        }
        void HorizontalFit(Control editor, params string[] names)
        {
            Rect2 outer = editor.GetGlobalRect();
            foreach (string name in names)
            {
                Control control = Find<Control>(editor, name);
                Rect2 rect = control.GetGlobalRect();
                Check(rect.Position.X >= outer.Position.X - 1 && rect.End.X <= outer.End.X + 1,
                    name + " stays inside editor width");
            }
        }
        var host = new Control { Size = new(1600, 900) }; root.AddChild(host);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, Path.Combine(output, "treasure-unknown-state", Guid.NewGuid().ToString("N")));
        host.AddChild(shell);
        var frame = Field<QueryWorkbenchFrame>(shell, "_references");
        var store = Field<SearchWorkspace>(shell, "_persistence");
        store.SetProfessionalInterface(true);
        var relics = Field<RelicSequenceSearchEditor>(frame, "_relicEditor");
        var events = Field<EventSearchEditor>(frame, "_eventEditor");
        ModelKey first = new("RELIC", "WHETSTONE"), second = new("RELIC", "WAR_PAINT");
        var empty = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10,
            SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault);
        var screenshots = new List<string>();
        async Task Screenshot(string name)
        {
            await Frames(); RenderingServer.ForceDraw();
            string path = Path.Combine(output, name + ".png");
            root.GetViewport().GetTexture().GetImage().SavePng(path); screenshots.Add(path);
        }
        try
        {
            shell.Open(); await Frames(8);
            foreach (string locale in new[] { "zh", "en" })
            foreach (Vector2I size in new[] { new Vector2I(1600, 900), new Vector2I(1280, 720) })
            {
                MegaCrit.Sts2.Core.Localization.LocManager.Instance.SetLanguage(locale == "zh" ? "zhs" : "eng");
                store.SetLanguageOverride(locale); Set(shell, "_languageCode", ""); Call(shell, "RefreshLanguage");
                root.GetWindow().Size = size; host.Size = size; await Frames();
                var text = JsonUiTextProvider.CreateUi13(locale);
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with
                {
                    TreasureRelics = new(1, 2, TreasureRelicOrderMode.Ordered, [first, second]),
                    FirstActUnknownEventPrefixCount = 3
                } }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "relics"); await Frames();
                var treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(treasure.StartOrdinal == 1 && treasure.Count == 2 && treasure.Slots.SequenceEqual(new ModelKey?[] { first, second }),
                    "two-slot import/capture");
                Check(relics.FindChild("TreasureTargetSlot3", true, false) is null, "exactly two target slots");
                Check(Find<Button>(relics, "TreasureRelicTab").GetGlobalRect().End.X <=
                    Find<Button>(relics, "RelicSequenceTab").GetGlobalRect().Position.X, "chests first");
                HorizontalFit(relics, "RelicSequenceTab", "TreasureRelicTab", "TreasureOrderMode",
                    "TreasureChooseTarget1", "TreasureChooseTarget2", "TreasureClearTarget2");
                Check(Find<Button>(relics, "TreasureChooseTarget1").GetGlobalRect().End.X <=
                    Find<Button>(relics, "TreasureChooseTarget2").GetGlobalRect().Position.X, "two independent positions");
                Check(Find<Button>(relics, "TreasureChooseTarget1").TooltipText.Length == 0 && Find<Button>(relics, "TreasureOrderMode").TooltipText.Length == 0,
                    "new treasure controls add no tooltips;choose=" + Find<Button>(relics, "TreasureChooseTarget1").TooltipText +
                    ";mode=" + Find<Button>(relics, "TreasureOrderMode").TooltipText);
                await Screenshot($"treasure-{locale}-{size.X}x{size.Y}");
                Find<Button>(relics, "TreasureClearTarget1").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(treasure.OrderMode == TreasureRelicOrderMode.Ordered && treasure.Slots[0] is null && treasure.Slots[1] == second,
                    "clearing an ordered position leaves its unrestricted gap");
                Check(Find<Button>(relics, "TreasureChooseTarget1").Text == text.Get("query.treasure.add_target"), "empty position uses shop-style add target");
                Find<Button>(relics, "TreasureOrderMode").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check(Find<Button>(relics, "TreasureChooseTarget2").GetGlobalRect().Position.X > Find<Button>(relics, "TreasureChooseTarget1").GetGlobalRect().Position.X,
                    "unordered leaves the second target in place");
                treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(treasure.Slots[0] is null && treasure.Slots[1] == second, "unordered preserves source slots");
                Call(frame, "UpdateDraftStatus");
                for (int i = 0; i < 300 && Field<bool>(frame, "_probabilityPending"); i++) await Frames(1);
                Check(Find<Button>(frame, "ChangeCondition_Treasure").Text ==
                    text.Get("query.treasure.window.both") + " · " + text.Get("query.treasure.unordered") + " · " +
                    Find<Button>(relics, "TreasureChooseTarget2").AccessibilityName, "estimate shows only the either-chest target");
                await Screenshot($"treasure-unordered-{locale}-{size.X}x{size.Y}");
                string secondName = Find<Button>(relics, "TreasureChooseTarget2").AccessibilityName;
                Find<Button>(relics, "TreasureChooseTarget1").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                var picker = Field<ObjectPickerPanel>(relics, "_picker");
                Check(picker.Visible, "add target opens the actual relic picker");
                Check(!Nodes(picker).OfType<Button>().Any(button => button.GetChildren().OfType<Label>().Any(label => label.Text == secondName)),
                    "picker excludes the relic already assigned to the other chest");
                string firstName = RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(locale)
                    .Resolve(first, RolltheSpire2.Presentation.ContentNames.GameContentKind.Relic);
                Nodes(picker).OfType<Button>().Single(button => button.GetChildren().OfType<Label>().Any(label => label.Text == firstName))
                    .EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(!picker.Visible && treasure.Slots.SequenceEqual(new ModelKey?[] { first, second }),
                    "picker assigns a distinct relic without modifying the other slot");
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with
                { TreasureRelics = new(1, 2, TreasureRelicOrderMode.Unordered, [second, second]) } }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "relics"); await Frames();
                Find<Button>(relics, "TreasureOrderMode").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check(frame.CaptureDraft().Query.TreasureRelics!.Slots.SequenceEqual(new ModelKey?[] { second, second }) &&
                    relics.FindChild("TreasureDuplicateTargets", true, false) is not null,
                    "existing duplicate stays authored with an explicit warning");
                Find<Button>(relics, "TreasureClearTarget2").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(treasure.Slots[0] == second && treasure.Slots[1] is null && relics.FindChild("TreasureRetainedTargets", true, false) is null,
                    "explicitly clearing a duplicate after returning to both chests preserves the other relic");
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with
                {
                    TreasureRelics = new(1, 2, TreasureRelicOrderMode.Ordered, [first, second]),
                    FirstActUnknownEventPrefixCount = 3
                } }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "relics"); await Frames();
                Find<Button>(relics, "RelicSequenceTab").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check(relics.FindChild("RelicConditionBuilder", true, false) is not null, "existing sequence entry remains available");
                Check(frame.CaptureDraft().Query.TreasureRelics!.Slots[1] == second, "tab switch preserves treasure targets");
                store.SetProfessionalInterface(false);
                frame.RestoreDraft(empty, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "relics"); await Frames();
                Check(relics.TreasurePage && !relics.Professional, "empty simple editor opens on chests");
                await Screenshot($"treasure-empty-{locale}-{size.X}x{size.Y}");
                Find<Button>(relics, "TreasureChooseTarget2").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Nodes(picker).OfType<Button>().Single(button => button.GetChildren().OfType<Label>().Any(label => label.Text == secondName))
                    .EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                treasure = frame.CaptureDraft().Query.TreasureRelics!;
                Check(treasure.Count == 2 && treasure.Slots[0] is null && treasure.Slots[1] == second &&
                    treasure.OrderMode == TreasureRelicOrderMode.Ordered, "right-only requires second chest");
                Find<Button>(relics, "TreasureOrderMode").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check(frame.CaptureDraft().Query.TreasureRelics!.OrderMode == TreasureRelicOrderMode.Unordered, "simple either chest");
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with
                { TreasureRelics = new(2, 1, TreasureRelicOrderMode.Unordered, [second, first]) } }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "relics"); await Frames();
                Check(Find<Button>(relics, "TreasureChooseTarget2").AccessibilityName == secondName &&
                    !Find<Button>(relics, "TreasureOrderMode").ButtonPressed &&
                    frame.CaptureDraft().Query.TreasureRelics!.StartOrdinal == 2, "legacy second-only stays on right");
                Find<Button>(relics, "TreasureRestore").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check(frame.CaptureDraft().Query.TreasureRelics!.Slots.SequenceEqual(new ModelKey?[] { first, second }),
                    "explicit restore keeps active relic on right");
                store.SetProfessionalInterface(true);
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with
                { TreasureRelics = new(1, 2, TreasureRelicOrderMode.Ordered, [first, second]), FirstActUnknownEventPrefixCount = 3 } }, render: false);
                frame.Refresh(locale, text);
                Call(frame, "SelectDomain", "events"); await Frames();
                Check(Find<OptionButton>(events, "FirstActUnknownEventPrefix").ItemCount == 7,
                    "prefix offers disabled and three lengths for each event/monster category");
                for (int prefix = 0; prefix <= 3; prefix++)
                {
                    Choose(events, "FirstActUnknownEventPrefix", prefix); await Frames();
                    Check(frame.CaptureDraft().Query.FirstActUnknownEventPrefixCount == prefix, "prefix choice exports " + prefix);
                }
                HorizontalFit(events, "FirstActUnknownEventPrefix");
                Check(events.FindChild("EventConditionBuilder", true, false) is not null, "existing event queue remains available");
                await Screenshot($"unknown-{locale}-{size.X}x{size.Y}");
                var combinedQuery = frame.CaptureDraft().Query;
                frame.RestoreDraft(empty with { Query = SearchQuery.Empty with { FirstActUnknownEventPrefixCount = 3 } }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "events");
                var prefixView = SearchProbabilityPresentationBuilder.Build(frame.CaptureDraft().Compile(runtime, out _));
                var prefixRows = prefixView.Rows.Where(row => row.Kind == SearchProbabilityRowKind.FirstActUnknownEventPrefix).ToArray();
                Check(prefixRows.Length == 1 && prefixRows[0].Probability is { } prefixQ && Math.Abs(prefixQ - .32725) < .00001 &&
                    prefixView.TotalProbability is { } totalQ && Math.Abs(totalQ - prefixQ) < .00001,
                    "prefix-only semantic q is counted once with the conditional no-adjacent-shop estimate");
                object? variantEntry = null;
                var previewWait = System.Diagnostics.Stopwatch.StartNew();
                while (previewWait.Elapsed < TimeSpan.FromSeconds(15))
                {
                    await Frames(1);
                    variantEntry = Field<System.Collections.IEnumerable>(frame, "_familyEntries").Cast<object>().FirstOrDefault(entry =>
                        (string)entry.GetType().GetProperty("Id")!.GetValue(entry)! == "V");
                    if (variantEntry is not null && !Field<bool>(frame, "_probabilityPending")) break;
                }
                string conditionText = Field<string>(frame, "_conditionText");
                Check(conditionText.Contains(text.Get("query.event.unknown.option_3"), StringComparison.Ordinal) &&
                    conditionText.Contains(QueryWorkbenchFrame.Rarity(prefixRows[0].Probability), StringComparison.Ordinal) &&
                    conditionText.Contains(text.Get("query.event.unknown.probability_assumption"), StringComparison.Ordinal),
                    "prefix-only semantic explanation renders q and its explicit no-adjacent-shop premise");
                var eta = Field<FamilySearchEtaProjectionV1?>(frame, "_previewEta");
                var variantStage = eta is null ? null : FamilySearchEtaProjectorV1.EstimationStages(eta.Plan)
                    .SingleOrDefault(stage => stage.Family.FamilyId == VariantOpeningFamily.Id);
                double? survival = variantStage?.Survival;
                string pass = survival is { } value && double.IsFinite(value) && value is >= 0 and <= 1
                    ? (value > 0 && value < .0001 ? (value * 100).ToString("0.###E+0", System.Globalization.CultureInfo.InvariantCulture) + "%" :
                        value.ToString("0.##%", System.Globalization.CultureInfo.InvariantCulture)) : "";
                string variantSource = variantEntry is null ? "" : (string)variantEntry.GetType().GetProperty("Source")!.GetValue(variantEntry)!;
                Check(variantEntry is not null && !Field<bool>(frame, "_probabilityPending") && pass.Length > 0 &&
                    variantEntry.GetType().GetProperty("Probability")!.GetValue(variantEntry) is null &&
                    (bool)variantEntry.GetType().GetProperty("JointlyAttributed")!.GetValue(variantEntry)! &&
                    variantSource.Contains(text.Get("workflow.source.unknown"), StringComparison.Ordinal) &&
                    variantSource.Contains(text.Format("workflow.variant.survival", pass), StringComparison.Ordinal),
                    "prefix-only V dashboard shows actual execution survival and source without another q factor;compile=" +
                    Field<string>(frame, "_draftCompileIssue") + ";pending=" + Field<bool>(frame, "_probabilityPending") +
                    ";entry=" + JsonSerializer.Serialize(variantEntry));
                await Screenshot($"unknown-probability-{locale}-{size.X}x{size.Y}");
                frame.RestoreDraft(empty with { Query = combinedQuery }, render: false);
                frame.Refresh(locale, text); Call(frame, "SelectDomain", "events"); await Frames();
                string authored = JsonSerializer.Serialize(frame.CaptureDraft().Query);
                frame.ClearAllConditions(); await Frames();
                Check(frame.CaptureDraft().Query.TreasureRelics is null && frame.CaptureDraft().Query.FirstActUnknownEventPrefixCount == 0,
                    "clear removes both conditions");
                frame.UndoClearConditions(); await Frames();
                Check(JsonSerializer.Serialize(frame.CaptureDraft().Query) == authored, "undo restores treasure and prefix");
                Check(JsonSerializer.Serialize(store.LoadWorkbench()!.Query) == authored, "restored authoring persisted");
                // The synthetic receipt has no captured runtime environment.
                var previousRange = store.GetDisplayRange(RecordDisplayPage.Results);
                store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
                var restoreRows = InstallResultFixture(store, frame.CaptureDraft(), [new PersistedSearchResult
                {
                    Seed = "000000000001", CharacterKey = empty.Character.Serialized, Ascension = 10,
                    ValidationDisposition = SearchDisposition.Match,
                    TreasureSources = [new(first.Serialized, 1, null, true), new(second.Serialized, 2, 2, false)]
                }]);
                Set(frame, "_showResults", true); frame.Refresh(locale, text); Call(frame, "RenderResults"); await Frames();
                var seedRow = Nodes(Field<Control>(frame, "_resultRows")).OfType<Label>().Single(label =>
                    label.Name == "ResultSeed" && label.IsVisibleInTree() && label.Text.StartsWith("000000000001", StringComparison.Ordinal)).GetParent();
                var more = seedRow.GetNode<Button>("ResultMore");
                var details = seedRow.GetParent().GetNode<Control>("ResultDetails");
                Check(more.IsVisibleInTree() && !more.Disabled && !details.Visible, "origins start folded under the matching seed");
                more.ButtonPressed = true;
                await Frames();
                Check(details.IsVisibleInTree(), "expanding the seed reveals its own details");
                string[] rendered = Nodes(details).OfType<Label>().Where(label => label.IsVisibleInTree()).Select(label => label.Text).ToArray();
                Check(rendered.Any(value => value.Contains(text.Get("query.treasure.source.opening"))) &&
                    rendered.Any(value => value.Contains(text.Format("query.treasure.encounter", 2))), "truthful opening and actual chest origins rendered");
                Check(!rendered.Any(value => value.Contains(text.Format("query.treasure.encounter", 1))), "opening acquisition is not labeled chest one");
                await Screenshot($"treasure-sources-{locale}-{size.X}x{size.Y}");
                Set(frame, "_showResults", false); restoreRows();
                store.SetDisplayRange(RecordDisplayPage.Results, previousRange);
            }
            File.WriteAllText(Path.Combine(output, "treasure-unknown-ui-checks.json"), JsonSerializer.Serialize(new
            { checks, screenshots, scope = "two-slot+legacy+order+dormant+empty+unordered+duplicate-picker+prefix+clear+undo+persistence+sources+en+zh+1600+1280" },
                new JsonSerializerOptions { WriteIndented = true }));
            GD.Print($"TREASURE_UNKNOWN_UI_PASS checks={checks};screenshots={screenshots.Count}");
        }
        finally { shell.QueueFree(); host.QueueFree(); await Frames(); }
    }
}
