using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using HarmonyLib;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static string? _feedbackClipboard, _feedbackLink;
    private static bool CaptureFeedbackClipboard(string __0) { _feedbackClipboard = __0; return false; }
    private static bool CaptureFeedbackLink(string __0, ref bool __result)
    {
        _feedbackLink = __0;
        __result = true;
        return false;
    }

    private sealed class FeedbackStorage
    {
        public int Folders;
        public void ShowFolder() => Folders++;
        private readonly Dictionary<string, byte[]> _files = [];
        public byte[]? ReadBytes(string path) => _files.GetValueOrDefault(path);
        public bool Exists(string path) => _files.ContainsKey(path);
        public bool WriteBytes(string path, byte[] bytes) { _files[path] = bytes; return true; }
        public bool Delete(string path) => _files.Remove(path);
        public IReadOnlyList<string> List(string path) => _files.Keys.Where(k => k.StartsWith(path, StringComparison.Ordinal)).ToArray();
    }

    // Run alone under --headless. Keep the actual file, workspace and button paths,
    // substituting the account directory, folder launcher, links and clipboard.
    private static async Task RunFeedbackBundleChecks(Node root, string output, ModRuntimeSnapshot runtime)
    {
        if (DisplayServer.GetName() != "headless" || PlayerDataFiles.CanShowFolder)
            throw new InvalidOperationException("Feedback checks require a headless host with isolated storage.");
        var sandbox = Path.Combine(output, "feedback-" + Guid.NewGuid().ToString("N"));
        var account = AccessTools.Field(typeof(PlayerDataFiles), "_account");
        var getStorage = AccessTools.Field(typeof(PlayerDataFiles), "_getStorage");
        var api = typeof(MegaCrit.Sts2.Core.Modding.ModManager).Assembly.GetType("MegaCrit.Sts2.Core.Modding.ModStorage")
            ?.GetMethod("For", [typeof(string)]);
        var gameDirectory = AccessTools.Field(typeof(PlayerDataFiles), "_gameDirectory");
        var storage = api is null ? gameDirectory : AccessTools.Field(typeof(PlayerDataFiles), "_accountRoot");
        var isolated = new FeedbackStorage();
        string data = Path.Combine(sandbox, "data");
        object? previous = gameDirectory.GetValue(null);
        var harmony = new Harmony("rt2.host.feedback");
        var host = new Control { Size = new(1600, 900) };
        root.AddChild(host);
        var shell = new WorkspaceShell();
        T Read<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        void Press(string name) => Read<Button>(name).EmitSignal(Button.SignalName.Pressed);
        void Language(string language)
        {
            Read<SearchWorkspace>("_persistence").SetLanguageOverride(language);
            AccessTools.Method(typeof(WorkspaceShell), "RefreshLanguage").Invoke(shell, null);
        }
        var checks = new List<string>();
        void Check(bool condition, string why)
        {
            if (!condition) throw new InvalidOperationException("Feedback UI: " + why);
            checks.Add(why);
            GD.Print("Feedback UI: " + why);
        }
        async Task Frame() => await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        async Task Fit(string language, string action, int width)
        {
            root.GetWindow().Size = new(width, width * 9 / 16);
            host.Size = root.GetWindow().Size;
            for (int i = 0; i < 5; i++) await Frame();
            var export = Read<Button>("_feedbackExport");
            var second = Read<Button>(action);
            var logRow = (HBoxContainer)shell.FindChild("FeedbackLogRow", true, false);
            var logPath = logRow.GetChild<LineEdit>(1);
            Check(logRow.GetChild<Label>(0).GetLineCount() == 1 && logRow.Size.Y < 60 &&
                logPath.Size.X > 0 && logRow.GetGlobalRect().End.X <= host.GetGlobalRect().End.X + 1,
                $"log title stays on one line and the path fits the row at {width} {language}");
            bool OnScreen(Control c) => c.IsVisibleInTree() && host.GetGlobalRect().Encloses(c.GetGlobalRect());
            Check(OnScreen(export) && OnScreen(second) && !export.GetGlobalRect().Intersects(second.GetGlobalRect()) &&
                OnScreen(Read<Button>("_feedbackCopyIssue")), $"feedback actions fit {width} {language} {action}");
        }
        async Task Navigate(string page)
        {
            Press(page);
            for (int i = 0; i < 600 && !shell.IsCurrentPageReady; i++)
            {
                await Frame();
                // The dummy renderer has no draw loop. Exercise the page's
                // normal before/after draw callbacks without rendering pixels.
                RenderingServer.Singleton.EmitSignal(RenderingServer.SignalName.FramePreDraw);
                RenderingServer.Singleton.EmitSignal(RenderingServer.SignalName.FramePostDraw);
            }
            Check(shell.IsCurrentPageReady, "page ready " + page);
            await Frame();
        }
        async Task Wait()
        {
            bool Working() => Read<Task?>("_feedbackTask") is not null || Read<Task?>("_feedbackRecovery") is not null ||
                Read<object?>("_feedbackAttachmentAction") is not null;
            for (int i = 0; i < 600 && Working(); i++) await Frame();
            Check(!Working(), "ZIP worker finished");
        }
        bool NoSelection() => Read<FeedbackBundleResult?>("_feedbackResult") is null &&
            Read<RecoveredFeedbackBundle?>("_feedbackPrevious") is null &&
            !Read<Control>("_feedbackArtifact").Visible && Read<Button>("_feedbackCopy").Disabled &&
            Read<LineEdit>("_feedbackPath").Text == "" && Read<Label>("_feedbackFileName").Text == "" &&
            !Read<Label>("_feedbackWarnings").Visible;
        try
        {
            gameDirectory.SetValue(null, data);
            harmony.Patch(AccessTools.Method(typeof(DisplayServer), nameof(DisplayServer.ClipboardSet)),
                prefix: new HarmonyMethod(typeof(UiSurfaceChecks), nameof(CaptureFeedbackClipboard)));
            harmony.Patch(AccessTools.Method(typeof(GameModHelper), nameof(GameModHelper.TryOpenLink)),
                prefix: new HarmonyMethod(typeof(UiSurfaceChecks), nameof(CaptureFeedbackLink)));
            string pack = OS.GetCmdlineUserArgs()[Array.IndexOf(OS.GetCmdlineUserArgs(), "--game-pck") + 1];
            var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(pack)!, "release_info.json")]);
            runtime = runtime with { Detection = detection, Profile = RuntimeProfileRegistry.Select(detection) };
            RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
            if (api is not null)
            {
                storage.SetValue(null, data);
                account.SetValue(null, new AccountFileStore(isolated));
                getStorage.SetValue(null, api);
            }
            async Task Open()
            {
                string state = Path.Combine(sandbox, Guid.NewGuid().ToString("N"));
                SearchWorkspace.Open(state).SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                shell.InitializeWithPersistence(runtime, state);
                host.AddChild(shell);
                shell.Open();
                await Navigate("_feedback");
            }
            await Open();
            Language("zh");
            if (api is not null)
            {
                Press("_feedbackRecover");
                await Wait();
                Check(NoSelection() && Read<Label>("_feedbackExportReceipt").Text ==
                    JsonUiTextProvider.CreateUi13("zh").Get("feedback.previous.missing"), "no archive does not create a ZIP");
            }
            else Check(Read<Button?>("_feedbackRecover") is null, "legacy shared storage has no account recovery");
            Press("_feedbackCopyIssue");
            await Wait();
            var first = Read<FeedbackBundleResult>("_feedbackResult");
            Check(File.Exists(first.Path) && _feedbackClipboard == first.ChineseIssue.Body, "A has its own ZIP and report");
            byte[] original = SHA256.HashData(File.ReadAllBytes(first.Path));
            _feedbackClipboard = _feedbackLink = null;
            await Navigate("_search");
            var frame = Read<QueryWorkbenchFrame>("_references");
            frame.RestoreDraft(new(BaseGameModelKeys.Characters.Ironclad, 0, SearchQuery.Empty with
            {
                LegacyNeow = SearchQuery.Empty.LegacyNeow with { NeowRelics = new([BaseGameModelKeys.Relics.GoldenPearl], [], []) }
            }, AncientOptionConditionProfile.BroadDefault), render: true);
            await Frame();
            Check(shell.FindChild("SeedCheckInput", true, false) is null &&
                frame.CaptureDraft().Query.LegacyNeow.NeowRelics.Any.Contains(BaseGameModelKeys.Relics.GoldenPearl),
                "feedback B has a different active request without a separate manual check");
            await Navigate("_feedback");
            string blocked = Path.Combine(sandbox, "blocked");
            File.WriteAllText(blocked, "not a directory");
            storage.SetValue(null, blocked);
            Press("_feedbackExport");
            Check(NoSelection() && Read<Button>("_feedbackCopyIssue").Disabled && !Read<Label>("_feedbackSubmitReceipt").Visible,
                "A and its receipt disappear as B starts");
            await Navigate("_search");
            await Wait();
            await Navigate("_feedback");
            foreach (string language in new[] { "zh", "en" })
            {
                Language(language);
                var text = JsonUiTextProvider.CreateUi13(language);
                Check(NoSelection() && Read<Label>("_feedbackExportReceipt").Text == text.Get("feedback.failed"),
                    "B failure survives tab and language changes in " + language);
                if (api is not null) await Fit(language, "_feedbackRecover", 1280);
            }
            Press("_feedbackCopy");
            Press("_feedbackCopyIssue");
            await Wait();
            Check(NoSelection() && _feedbackClipboard is null, "failed copy retry never copies A's path or report");
            Press("_feedbackIssue");
            await Wait();
            Check(NoSelection() && _feedbackLink is null && (GameModHelper.CanOpenLink
                ? _feedbackClipboard is null && !Read<Label>("_feedbackSubmitReceipt").Visible
                : _feedbackClipboard == FeedbackIssueTemplate.NewIssueUrl && Read<Label>("_feedbackSubmitReceipt").Text ==
                    JsonUiTextProvider.CreateUi13("en").Get("feedback.issue_link_copied")),
                "failed GitHub retry never submits A, legacy can still copy a plain link");
            storage.SetValue(null, data);
            if (api is not null)
            {
                Press("_feedbackRecover");
                Check(Read<Button>("_feedbackCopyIssue").Disabled && !Read<Button>("_feedbackExport").Disabled,
                    "retrieval blocks submission but permits a new export");
                await Navigate("_search");
                await Navigate("_feedback");
                await Wait();
                Check(NoSelection(), "returning to the page discards a previous visit's delayed read");
                Press("_feedbackRecover");
                storage.SetValue(null, Path.Combine(sandbox, "another-account"));
                await Wait();
                Check(NoSelection() && Read<Label>("_feedbackExportReceipt").Text ==
                    JsonUiTextProvider.CreateUi13("en").Get("feedback.account_changed"), "a different account cannot inherit A");
                storage.SetValue(null, data);
                Press("_feedbackRecover");
                await Wait();
                var previousBundle = Read<RecoveredFeedbackBundle>("_feedbackPrevious");
                Check(previousBundle.Path == first.Path && Read<FeedbackBundleResult?>("_feedbackResult") is null &&
                    _feedbackClipboard is null && _feedbackLink is null && isolated.Folders == 0,
                    "only explicit selection recovers A without launching or copying");
                foreach (string language in new[] { "zh", "en" })
                {
                    Language(language);
                    await Fit(language, "_feedbackCopy", 1280);
                    await Fit(language, "_feedbackCopy", 1920);
                    var origin = Read<Label>("_feedbackOrigin");
                    var text = JsonUiTextProvider.CreateUi13(language);
                    string timestamp = previousBundle.ExportedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",
                        System.Globalization.CultureInfo.InvariantCulture);
                    Press("_feedbackCopy");
                    await Wait();
                    Check(_feedbackClipboard == first.Path && origin.IsVisibleInTree() &&
                        origin.Text == text.Format("feedback.previous.selected", timestamp), "A path and local export time " + language);
                    Press("_feedbackCopyIssue");
                    await Wait();
                    string body = language == "zh" ? first.ChineseIssue.Body : first.EnglishIssue.Body;
                    Check(_feedbackClipboard == body && origin.Visible, "A original body and source " + language);
                    Press("_feedbackIssue");
                    await Wait();
                    Check(_feedbackLink == FeedbackIssueTemplate.PrefillUrl(new(text.Get("feedback.previous.title"), body)),
                        "GitHub uses A without today's build " + language);
                }
                Press("_feedbackFolder");
                Check(isolated.Folders == 1, "A folder action uses the account API");
                Check(original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(first.Path))), "A ZIP was not rewritten with B");
                Press("_feedbackExport");
                Check(NoSelection(), "an explicit new export retires recovered A");
                await Wait();
            }
            Press("_feedbackCopyIssue");
            await Wait();
            var retry = Read<FeedbackBundleResult>("_feedbackResult");
            Check(retry.Path != first.Path && File.Exists(retry.Path) && _feedbackClipboard == retry.EnglishIssue.Body &&
                _feedbackClipboard.Contains(Path.GetFileName(retry.Path), StringComparison.Ordinal),
                "retry copies only the fresh English report and attachment name");
            if (api is not null)
            {
                shell.QueueFree();
                await Frame();
                shell = new();
                await Open();
                Check(NoSelection(), "a new workspace never auto-selects the previous ZIP");
                Language("en");
                using (File.Open(retry.Path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                {
                    Press("_feedbackRecover");
                    await Wait();
                    Check(NoSelection() && Read<Label>("_feedbackExportReceipt").Text ==
                        JsonUiTextProvider.CreateUi13("en").Get("feedback.previous.failed"),
                        "a locked latest ZIP never falls back to A");
                }
                Press("_feedbackRecover");
                await Wait();
                Check(Read<RecoveredFeedbackBundle>("_feedbackPrevious").Path == retry.Path,
                    "a new workspace recovers the most recent successful export");
                storage.SetValue(null, Path.Combine(sandbox, "another-account"));
                _feedbackClipboard = null;
                Press("_feedbackCopyIssue");
                Check(NoSelection() && _feedbackClipboard is null, "changing accounts withdraws an already selected report");
                storage.SetValue(null, data);
                Press("_feedbackRecover");
                Press("_feedbackExport");
                await Wait();
                Check(Read<RecoveredFeedbackBundle?>("_feedbackPrevious") is null &&
                    Read<FeedbackBundleResult>("_feedbackResult").Path != retry.Path, "a new export supersedes a pending read");
            }

            var selected = Read<FeedbackBundleResult>("_feedbackResult");
            File.Move(selected.Path, Path.Combine(sandbox, "moved-attachment.zip"));
            const string clipboardBefore = "clipboard-before-attachment-check";
            _feedbackClipboard = clipboardBefore;
            _feedbackLink = null;
            Press("_feedbackCopy");
            await Wait();
            void Unavailable(string language, string why)
            {
                string warning = JsonUiTextProvider.CreateUi13(language).Get("feedback.attachment_unavailable");
                Check(NoSelection() && _feedbackClipboard == clipboardBefore && _feedbackLink is null &&
                    !Read<Label>("_feedbackSubmitReceipt").Visible && Read<Label>("_feedbackExportReceipt").Text == warning, why);
            }
            Unavailable("en", "a moved newly exported ZIP never copies its obsolete path or selects an older ZIP");
            if (api is not null)
            {
                Check(Read<Button>("_feedbackRecover").Visible && File.Exists(retry.Path),
                    "an older real export remains available for explicit retrieval");
                Press("_feedbackRecover");
                await Wait();
                var recovered = Read<RecoveredFeedbackBundle>("_feedbackPrevious");
                Check(recovered.Path == retry.Path, "only explicit retrieval selects the earlier untouched export");
                Language("zh");
                File.Move(recovered.Path, Path.Combine(Path.GetDirectoryName(recovered.Path)!, "renamed-attachment.zip"));
                Press("_feedbackCopyIssue");
                await Wait();
                Unavailable("zh", "a renamed recovered ZIP never copies its cached issue body");
            }

            Language("en");
            Press("_feedbackExport");
            await Wait();
            string selectedPath = Read<FeedbackBundleResult>("_feedbackResult").Path;
            string replacement = Path.Combine(sandbox, "replacement.zip");
            File.Copy(first.Path, replacement);
            File.Move(replacement, selectedPath, overwrite: true);
            if (GameModHelper.CanOpenLink)
            {
                Press("_feedbackIssue");
            }
            else
            {
                Press("_feedbackIssue");
                Check(_feedbackClipboard == FeedbackIssueTemplate.NewIssueUrl && _feedbackLink is null,
                    "the plain GitHub link remains independent of the selected ZIP");
                _feedbackClipboard = clipboardBefore;
                Press("_feedbackCopyIssue");
            }
            await Wait();
            Unavailable("en", "a different ZIP at the same path never uses the selected export's issue");

            Press("_feedbackExport");
            await Wait();
            selectedPath = Read<FeedbackBundleResult>("_feedbackResult").Path;
            if (api is not null)
            {
                shell.QueueFree();
                await Frame();
                shell = new();
                await Open();
                Press("_feedbackRecover");
                await Wait();
                Check(Read<RecoveredFeedbackBundle>("_feedbackPrevious").Path == selectedPath,
                    "a reopened workspace selects the last valid ZIP for the fingerprint counterexample");
            }
            Language("en");
            var writeTime = File.GetLastWriteTimeUtc(selectedPath);
            byte[] changed = File.ReadAllBytes(selectedPath);
            changed[10] ^= 1; // The first local ZIP header's DOS timestamp, outside the entry bytes.
            File.WriteAllBytes(replacement, changed);
            File.Move(replacement, selectedPath, overwrite: true);
            File.SetLastWriteTimeUtc(selectedPath, writeTime);
            using (var replaced = System.IO.Compression.ZipFile.OpenRead(selectedPath))
                Check(replaced.GetEntry("manifest.json") is not null && File.GetLastWriteTimeUtc(selectedPath) == writeTime &&
                    new FileInfo(selectedPath).Length == changed.Length, "same-path replacement preserves ZIP structure, length and write time");
            Press("_feedbackCopy");
            await Wait();
            Unavailable("en", "the selected ZIP's fingerprint catches a same-size replacement with the original write time");

            Press("_feedbackCopyIssue");
            await Wait();
            var fresh = Read<FeedbackBundleResult>("_feedbackResult");
            Check(File.Exists(fresh.Path) && _feedbackClipboard == fresh.EnglishIssue.Body && fresh.Path != selectedPath,
                "another explicit action can export and copy a new valid report");
            File.WriteAllText(Path.Combine(output, "feedback-bundles-ui.json"), JsonSerializer.Serialize(new { checks }));
        }
        finally
        {
            host.QueueFree();
            await Frame();
            harmony.UnpatchAll(harmony.Id);
            storage.SetValue(null, null);
            gameDirectory.SetValue(null, previous);
            account.SetValue(null, null);
            getStorage.SetValue(null, null);
        }
    }
}
