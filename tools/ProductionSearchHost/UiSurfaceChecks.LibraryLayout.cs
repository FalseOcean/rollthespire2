using System.Reflection;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    // Uses the initialized preset host and actual shell/library navigation.
    private static async Task RunLibraryLayoutAsync(Node host, WorkspaceShell shell, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(object value, string name) => (T)value.GetType().GetField(name, flags)!.GetValue(value)!;
        int checks = 0;
        void Check(bool ok, string reason)
        { checks++; if (!ok) throw new InvalidOperationException("LIBRARY_LAYOUT " + reason); }
        async Task Frames(int count = 4)
        { for (int i = 0; i < count; i++) await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Press(Button button)
        {
            Check(button.IsVisibleInTree() && !button.Disabled, "available action " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        var persistence = Field<SearchWorkspace>(shell, "_persistence");
        var frame = Field<QueryWorkbenchFrame>(shell, "_references");
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10,
            SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault);
        var capture = frame.CapturePreset(draft);
        string longTitle = string.Concat(Enumerable.Repeat("长名称保留全部原文 Long authored preset title / ", 60)) + "TITLE-END";
        var preset = persistence.Presets.SaveUserPreset(longTitle, "Layout fixture", [], capture);
        for (int i = 0; i < 18; i++)
            persistence.Presets.SaveUserPreset($"关联预设 {i:D2} / Associated preset {i:D2} with its complete authored name", "", [], capture);
        var query = persistence.EnsureQuery(draft, null);
        query.RunCount = 1; query.LastUsedAtUtc = DateTimeOffset.UtcNow;
        SearchContinuationSnapshot Pending(string seed, string premises, DateTimeOffset failedAt) =>
            new("fixture-query", premises, 2,
                [new(1, seed, "PublishCandidate", "FixtureFailure", "Pending fixture", "fixture-query", premises, failedAt)], []);
        query.RetainedContinuations.Add(Pending("0123", "fixture-old-settings", DateTimeOffset.UtcNow.AddDays(-2)));
        query.RetainedContinuations.Add(Pending("5678", "fixture-other-settings", DateTimeOffset.UtcNow.AddDays(-1)));

        Press(Field<Button>(shell, "_seeds"));
        var library = Field<SeedLibraryCanvas>(shell, "_seedLibrary");
        var seedStore = Field<SeedLibraryStore>(library, "_store");
        var context = SeedLibraryContextCapture.ForSearch(draft, Field<ModRuntimeSnapshot>(shell, "_runtime"));
        var favorite = seedStore.Save("000000000111", context, "Layout fixture");
        async Task Ready()
        {
            for (int i = 0; i < 1200 && (!library.IsVisibleInTree() || !library.IsPresentationReady); i++) await Frames(1);
            Check(library.IsVisibleInTree() && library.IsPresentationReady && !library.HasPresentationFailure,
                "real library entry finishes presentation");
            await Frames();
        }
        Button Action(string name) => (Button)library.FindChild(name, true, false);
        async Task Select(string id)
        {
            await Ready();
            var row = library.FindChildren("LibraryItem*", "Button", true, false).OfType<Button>()
                .Single(button => button.GetMeta("entry_id").AsString() == id);
            if (!row.GetMeta("selected").AsBool()) Press(row);
            await Ready();
        }
        void Fits(Control control, string reason)
        {
            Rect2 rect = control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);
            Check(control.IsVisibleInTree() && rect.Size.X > 0 && rect.Size.Y > 0 &&
                host.GetViewport().GetVisibleRect().Grow(1).Encloses(rect), reason + "; rect=" + rect);
        }
        async Task ActionsFit(params string[] names)
        {
            var scroll = Field<ScrollContainer>(library, "_detailScroll");
            foreach (string name in names)
            {
                var button = Action(name);
                if (scroll.IsAncestorOf(button)) { scroll.EnsureControlVisible(button); await Frames(); }
                Fits(button, "action stays reachable inside window " + name);
            }
            Check(scroll.Size.Y >= 96, "title and notices leave space for multiple detail lines; height=" + scroll.Size.Y);
            Fits(scroll, "detail viewport stays inside window");
            Fits((Control)library.FindChild("SeedLibraryTabs", true, false), "tabs stay reachable");
        }
        async Task FullTitle(string expected)
        {
            var heading = (Label)library.FindChild("LibraryDetailTitle", true, false);
            var full = (Label)library.FindChild("LibraryFullTitle", true, false);
            Check(heading.Text == expected && heading.MaxLinesVisible == 2 && heading.GetLineCount() > 2 &&
                heading.Size.Y >= heading.GetLineHeight() * 2 - 1 &&
                heading.Size.Y <= heading.GetLineHeight() * 2 + Math.Max(0, heading.GetThemeConstant("line_spacing")) + 1,
                "only the fixed header is bounded; original title is retained");
            Fits(heading, "bounded title remains visible in the fixed header");
            Check(full.IsVisibleInTree() && full.Text == expected && full.MaxLinesVisible == -1,
                "complete unmodified title lives in scrolling details");
            var scroll = Field<ScrollContainer>(library, "_detailScroll");
            scroll.ScrollVertical = Math.Max(0, (int)Math.Ceiling(full.GetRect().End.Y - scroll.Size.Y));
            await Frames();
            RenderingServer.ForceDraw();
            host.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, "library-title-tail-latest.png"));
            Check(full.GetGlobalRect().End.Y <= scroll.GetGlobalRect().End.Y + 2 &&
                full.GetGlobalRect().End.Y > scroll.GetGlobalRect().Position.Y,
                "the full title's final line is reachable by its actual scroll container; title=" + full.GetGlobalRect() +
                "; local=" + full.GetRect() + "; viewport=" + scroll.GetGlobalRect() + "; offset=" + scroll.ScrollVertical +
                "; range=" + scroll.GetVScrollBar().MaxValue + "; page=" + scroll.GetVScrollBar().Page);
        }
        var collectionStore = Field<CardCollectionStore>(library, "_cardCollections");
        string collectionDirectory = Field<string>(collectionStore, "_directory");
        Check(Path.GetFullPath(collectionDirectory).StartsWith(Path.GetFullPath(output) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase), "corrupt-file fixtures are isolated from player data");
        Directory.CreateDirectory(collectionDirectory);
        for (int i = 0; i < 4; i++) File.WriteAllText(Path.Combine(collectionDirectory, $"broken-layout-{i}.json"),
            "{\"SchemaVersion\":999,\"Reason\":\"" + new string('x', 2000) + "\"}");
        var healthy = collectionStore.Save(null, "Healthy layout fixture", [new ModelKey("CARD", "STRIKE_IRONCLAD")]);
        var canvas = shell.GetParent<Control>();
        var cases = new[] { (Language: "zh", Font: "game-serif", Size: new Vector2I(1600, 900)),
            (Language: "zh", Font: "game-sans", Size: new Vector2I(800, 600)),
            (Language: "en", Font: "game-serif", Size: new Vector2I(800, 600)),
            (Language: "en", Font: "game-sans", Size: new Vector2I(1280, 720)) };
        var screenshots = new List<string>();
        foreach (var scenario in cases)
        {
            persistence.SetLanguageOverride(scenario.Language);
            persistence.SetFontChoice(scenario.Font); MainPanelTheme.SelectFont(scenario.Font); MainPanelTheme.RefreshFonts(shell);
            host.GetWindow().Size = scenario.Size; canvas.Size = scenario.Size;
            await Frames(); library.Refresh(scenario.Language); await Ready();
            Press(Action("SeedLibraryFavorites"));
            ShowAllLibraryRecords(library);
            await Select(favorite.Id);
            Check(!Field<Label>(library, "_receipt").IsVisibleInTree() &&
                !Field<Label>(library, "_loadNotice").IsVisibleInTree() &&
                !Action("PredictFavorite").Disabled, "manual favorite remains usable with no warning");
            Press(Action("CopyFavorite"));
            string clipboardSeed = "";
            for (int attempt = 0; attempt < 3 && clipboardSeed != favorite.Seed; attempt++)
            {
                await host.ToSignal(host.GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
                clipboardSeed = DisplayServer.ClipboardGet();
            }
            Check(clipboardSeed == favorite.Seed, "favorite copy uses the selected seed");
            Press(Action("SeedLibraryPresets")); await Select(preset.Id);
            await FullTitle(longTitle);
            await ActionsFit("UseLibraryPreset", "ViewPresetHistory", "EditLibraryPreset", "DeleteLibraryPreset", "LibraryOriginalRecord");
            Check(library.FindChild("UpdatePresetEnvironment", true, false) is null, "preset update starts folded");
            Check(!Field<Label>(library, "_receipt").IsVisibleInTree() &&
                !Field<Label>(library, "_loadNotice").IsVisibleInTree() &&
                library.FindChild("LibraryCheckStatus", true, false) is null, "healthy Library shows no general notice or check counter");
            library.PreviewSharedPreset("invalid share fixture");
            Check(Field<Label>(library, "_receipt").Text.Contains(scenario.Language == "zh" ? "分享码" : "share code", StringComparison.OrdinalIgnoreCase) &&
                !Field<Label>(library, "_loadNotice").IsVisibleInTree(), "invalid share code gets an actionable receipt beside the preset controls");
            Press(Action("CopySharedPreset"));
            await host.ToSignal(host.GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            Press(Action("ImportSharedPreset")); await Ready();
            Check(Action("SaveSharedPreset").IsVisibleInTree() && !Field<Label>(library, "_receipt").IsVisibleInTree(),
                "a valid clipboard import opens the preview and clears the previous error");
            await Select(preset.Id);
            Press(Action("LibraryOriginalRecord")); await Ready();
            await ActionsFit("UpdatePresetEnvironment");
            Press(Action("LibraryOriginalRecord")); await Ready();
            Press(Action("ViewPresetHistory")); await Ready();
            Check(Action("RecordDisplayRange").IsVisibleInTree(), "History exposes its display range");
            ShowAllLibraryRecords(library); await Ready();
            string associatedTitle = string.Join(" / ", persistence.PresetsForQuery(query.QueryKey).Select(p => p.TitleFor(scenario.Language)));
            Check(persistence.PresetsForQuery(query.QueryKey).Count == 19, "history includes every associated preset");
            await FullTitle(associatedTitle); await ActionsFit("ReloadHistory", "LibraryOriginalRecord");
            Check(library.FindChild("LibraryConditionSummary", true, false) is not null &&
                library.FindChild("HistoryConditions", true, false) is null && library.FindChild("HistoryResults", true, false) is null,
                "history conditions share the details area with results and need no view tabs");
            string prefix = $"library-layout-{scenario.Language}-{scenario.Font}-{scenario.Size.X}";
            RenderingServer.ForceDraw();
            Check(host.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, prefix + "-history.png")) == Error.Ok, "history screenshot");
            screenshots.Add(prefix + "-history.png");
            Check(library.FindChild("HistoryPendingSeeds", true, false) is null, "old retries start folded");
            var filter = (LineEdit)library.FindChild("LibraryFilter", true, false);
            filter.Text = "0123";
            filter.EmitSignal(LineEdit.SignalName.TextChanged, filter.Text);
            await Select(query.Id);
            Press(Action("LibraryOriginalRecord")); await Ready();
            var pending = (Control)library.FindChild("HistoryPendingSeeds", true, false);
            Check(pending.GetChildren().OfType<Label>().Count(label => label.Text is "0123" or "5678") == 2 &&
                pending.GetChildren().OfType<Label>().Count(label => label.Text.StartsWith(
                    scenario.Language == "zh" ? "首次失败" : "First failure", StringComparison.Ordinal)) == 2,
                "history can be found by a retained seed and lists both original attempts with their retry prerequisites");
            var detailScroll = Field<ScrollContainer>(library, "_detailScroll");
            detailScroll.EnsureControlVisible(pending); await Frames();
            RenderingServer.ForceDraw();
            Check(host.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, prefix + "-pending.png")) == Error.Ok,
                "old retry screenshot");
            screenshots.Add(prefix + "-pending.png");
            Press(Action("SeedLibraryCardCollections")); await Ready();
            Check(collectionStore.LoadIssues.Count == 4, "all four real file failures remain recorded");
            Check(RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Snapshot()
                .Count(issue => issue.Code == "CardCollectionPersistenceFailed" &&
                    issue.MessageKey == "issues.collection_load_failed" && issue.CorrelationId.Contains("broken-layout-")) == 4,
                "run notices identify all four failures as collection reads");
            var receipt = Field<Label>(library, "_receipt");
            var summary = Field<Label>(library, "_loadNotice");
            Check(!receipt.IsVisibleInTree() && summary.IsVisibleInTree() && summary.Size.Y + 1 >= summary.GetLineHeight() &&
                collectionStore.LoadIssues.All(issue => !summary.Text.Contains(issue, StringComparison.Ordinal)),
                "read failures show one local summary without taking over action receipts");
            Fits(summary, "read summary stays inside window");
            Press(Action("LibraryLoadIssueCopy"));
            string expectedEvidence = Field<string>(library, "_loadEvidence").Replace("\r\n", "\n");
            string copied = "";
            for (int attempt = 0; attempt < 3 && copied != expectedEvidence; attempt++)
            {
                await host.ToSignal(host.GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
                copied = DisplayServer.ClipboardGet().Replace("\r\n", "\n");
            }
            Check(copied == expectedEvidence &&
                collectionStore.LoadIssues.All(issue => copied.Contains(issue.Replace("\r\n", "\n"), StringComparison.Ordinal)),
                "copy retains every original error cause through the native clipboard");
            string healthyFile = Path.Combine(collectionDirectory, healthy.Id["collection:".Length..] + ".json");
            string original = File.ReadAllText(healthyFile);
            var delete = Action("DeleteCardCollection");
            detailScroll.EnsureControlVisible(delete); await Frames();
            Press(delete);
            File.AppendAllText(healthyFile, "\n");
            var confirmation = Field<SearchConfirmationTransactionOverlay>(library, "_confirmation");
            Press(Field<Button>(confirmation, "_confirm"));
            await Ready();
            Check(receipt.IsVisibleInTree() && receipt.Text.Contains(scenario.Language == "zh" ? "未能删除" : "Could not delete") &&
                summary.IsVisibleInTree() && File.ReadAllText(healthyFile) == original + "\n",
                "a delete failure remains visible after the list refresh and the changed file survives");
            File.WriteAllText(healthyFile, original);
            await ActionsFit("NewCardCollection", "EditCardCollection", "DuplicateCardCollection", "DeleteCardCollection");
            Fits(summary, "read summary remains visible with an action receipt");
            Check(persistence.Presets.GetAll().Single(p => p.Id == preset.Id).Title == longTitle &&
                collectionStore.TryGet(healthy.Id, out _), "display bounds preserve saved user content");
            RenderingServer.ForceDraw();
            Check(host.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, prefix + "-errors.png")) == Error.Ok, "error screenshot");
            screenshots.Add(prefix + "-errors.png");
        }
        File.WriteAllText(Path.Combine(output, "library-layout-checks.json"), JsonSerializer.Serialize(
            new { passed = true, checks, screenshots, seedScans = 0, nativeGameMutation = false }, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"LIBRARY_LAYOUT checks={checks};failures=0;screenshots={screenshots.Count};seedScans=0");
    }
}
