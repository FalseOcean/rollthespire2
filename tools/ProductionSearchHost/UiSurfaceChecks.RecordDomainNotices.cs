using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckRecordDomainNotices(Node root, string output, ModRuntimeSnapshot runtime,
        WorkbenchSearchDraft draft, SeedLibraryContext context, SearchEnvironmentSignature captured)
    {
        static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        var semantic = RuntimeAuthorityEnvironment.Current.Authority.Fingerprint;
        if (!semantic.Complete || semantic.DomainHashes.Count != 7)
            throw new InvalidDataException("Seven native authority domain hashes required for record UI fixture");
        var modified = new Dictionary<string, string>(semantic.DomainHashes)
        {
            [RuntimeAuthorityDomains.Potions] = Hash("modified potion catalogue in both environments")
        };
        SearchEnvironmentSignature Stamp(string scenario, bool current)
        {
            var stamp = captured.Snapshot();
            var domains = new Dictionary<string, string>(modified);
            stamp.VanillaData = false;
            string modVersion = !current && scenario == "module" ? "1" : "2";
            stamp.RuntimeModuleDiagnostics = JsonSerializer.Serialize(new { Mods = new[] { new { id = "FixtureMod", version = modVersion } } });
            if (!current && scenario == "unlocks") stamp.UnlockFingerprint = Hash("previous unlock state");
            if (!current && scenario is "two-domains" or "legacy")
            {
                domains[RuntimeAuthorityDomains.Cards] = Hash("previous card data");
                domains[RuntimeAuthorityDomains.Relics] = Hash("previous relic data");
                stamp.CardCatalogFingerprint = Hash("previous card inputs");
                stamp.RelicCatalogFingerprint = Hash("previous relic inputs");
            }
            stamp.RuntimeContentFingerprint = Hash(string.Join(",", domains.OrderBy(pair => pair.Key).Select(pair => pair.Value)));
            stamp.CatalogFingerprint = Hash(stamp.RuntimeContentFingerprint);
            stamp.Fingerprint = Hash(stamp.CatalogFingerprint + stamp.UnlockFingerprint);
            // Exercise the persisted representation. Older records genuinely lack both properties.
            var json = JsonSerializer.SerializeToNode(stamp)!.AsObject();
            if (!current && scenario == "legacy")
            {
                json.Remove("SemanticDomains");
                json.Remove("SemanticOverallHash");
                json.Remove("SemanticSchemaVersion");
            }
            else
            {
                json["SemanticDomains"] = JsonSerializer.SerializeToNode(domains);
                json["SemanticOverallHash"] = Hash(string.Join(",", domains.Values));
                json["SemanticSchemaVersion"] = semantic.SchemaVersion;
            }
            return json.Deserialize<SearchEnvironmentSignature>()!;
        }

        var failures = new List<string>();
        var capturedJson = JsonSerializer.SerializeToNode(captured);
        var capturedDomains = capturedJson?["SemanticDomains"]?.Deserialize<Dictionary<string, string>>();
        if (capturedJson?["SemanticSchemaVersion"]?.GetValue<int>() != semantic.SchemaVersion ||
            capturedDomains?.Count != 7 || !semantic.DomainHashes.All(pair =>
                capturedDomains.TryGetValue(pair.Key, out string? recordedHash) && recordedHash == pair.Value))
            failures.Add("native search environment did not retain its seven domain hashes");
        var observations = new List<object>();
        foreach (string scenario in new[] { "module", "unlocks", "two-domains", "legacy" })
        {
            var path = Path.Combine(output, "domain-notices", scenario);
            var store = new SearchWorkspace(path, false);
            store.EnsureEnvironment(Stamp(scenario, current: true));
            var recorded = Stamp(scenario, current: false);
            var history = SearchQueryProjection.Create(draft, context, recorded, "domain-" + scenario, []);
            history.LastUsedAtUtc = DateTimeOffset.UtcNow;
            history.RunCount = 1;
            const string seed = "000000000003";
            history.Results.Add(new() { Seed = seed, ValidationDisposition = SearchDisposition.Match, Context = context });
            store.Workspace.QueryHistory.Add(history);
            store.PruneAndFlushQueryHistory();
            store.ActivateQueryResults(draft);
            if (scenario == "legacy")
                foreach (var page in Enum.GetValues<RecordDisplayPage>())
                    store.SetDisplayRange(page, RecordDisplayRange.All);
            var bookmarks = new SeedLibraryStore(path, []);
            var saved = bookmarks.Save(seed, context, "", manualSaveEnvironment: recorded);
            var surface = new Control { Size = new Vector2(1500, 800) };
            root.AddChild(surface);
            try
            {
                var frame = new QueryWorkbenchFrame(runtime, store);
                surface.AddChild(frame);
                frame.Refresh("zh", JsonUiTextProvider.CreateUi13("zh"));
                frame.ShowCurrentSessionResults();
                var source = frame.FindChildren("*", "Label", true, false).OfType<Label>()
                    .Single(label => label.IsVisibleInTree() && (label.Text.Contains($"查询记录 · {recorded.GameVersionIdentity}") ||
                        label.Text.Contains($"搜索记录 · {recorded.GameVersionIdentity}")));
                Observe("results", [source], showsDiagnostic: true);
                frame.Hide();

                var library = new SeedLibraryCanvas(bookmarks, store, "zh");
                surface.AddChild(library);
                library.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                async Task Ready()
                {
                    for (int i = 0; i < 600 && !library.IsPresentationReady; i++)
                        await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (!library.IsPresentationReady || library.HasPresentationFailure)
                        throw new InvalidDataException("Record domain notice presentation failed: " + scenario);
                }
                async Task InspectSection(string section, string id)
                {
                    await Ready();
                    var entry = library.FindChildren("*", "Button", true, false).OfType<Button>().Single(button =>
                        button.IsVisibleInTree() && button.HasMeta("entry_id") && button.GetMeta("entry_id").AsString() == id);
                    entry.EmitSignal(BaseButton.SignalName.Pressed);
                    await Ready();
                    IEnumerable<Label> VisibleLabels(Node node) => node.FindChildren("*", "Label", true, false)
                        .OfType<Label>().Where(label => label.IsVisibleInTree());
                    var detail = library.FindChild("LibraryDetailPanel", true, false);
                    Observe(section + "/list", VisibleLabels(entry), showsDiagnostic: false);
                    Observe(section + "/default", VisibleLabels(detail), showsDiagnostic: false);
                    var heading = detail.FindChild("LibraryHeadingInformation", true, false);
                    if (!VisibleLabels(heading).Any(label => label.Text.Contains(recorded.GameVersionIdentity, StringComparison.Ordinal)) ||
                        string.IsNullOrWhiteSpace(recorded.GameVersionIdentity))
                        throw new InvalidDataException(section + " does not show the saved game version in its default header");
                    var original = (Button)library.FindChild("LibraryOriginalRecord", true, false);
                    original.EmitSignal(BaseButton.SignalName.Pressed);
                    await Ready();
                    Observe(section + "/original", VisibleLabels(detail), showsDiagnostic: true);
                }
                await InspectSection("favorites", saved.Id);
                ((Button)library.FindChild("SeedLibraryHistory", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                await InspectSection("history", history.Id);
            }
            finally { surface.Free(); }

            void Observe(string page, IEnumerable<Label> visible, bool showsDiagnostic)
            {
                var labels = visible.ToArray();
                // A clipped list subtitle counts only if the change names fit. The selected detail can supply the full notice.
                bool Whole(Label label) => !label.ClipText || label.AutowrapMode != TextServer.AutowrapMode.Off ||
                    label.GetThemeFont("font").GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X <= label.Size.X + 1;
                const string changed = "内容变化 · 卡牌、遗物";
                bool namedChange = labels.Any(label => label.Text.Contains("内容变化") || label.Text.Contains("数据或解锁已变化"));
                bool guessedDetail = labels.Any(label => label.Text.Contains("与当前游戏环境不同") &&
                    (label.Text.Contains("游戏内容") || label.Text.Contains("卡牌属性") || label.Text.Contains("遗物属性")));
                if (showsDiagnostic && scenario == "two-domains"
                    ? !labels.Any(label => Whole(label) && label.Text.Contains(changed) && !label.Text.Contains(changed + "、"))
                    : namedChange || guessedDetail)
                    failures.Add(page + "/" + scenario);
                observations.Add(new { scenario, page, labels = labels.Select(label => new { label.Text, whole = Whole(label) }).ToArray() });
            }
        }
        File.WriteAllText(Path.Combine(output, "record-domain-notices.json"), JsonSerializer.Serialize(new { observations, failures },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        if (failures.Count > 0) throw new InvalidDataException("Record domain UI notices: " + string.Join(", ", failures));
        Console.WriteLine("RECORD_DOMAIN_NOTICES_PASS results/list/default/original scenarios=4 checks=28");
    }
}
