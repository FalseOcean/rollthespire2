using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class PairedMapWorkbenchChecks
{
    public static async Task<int> RunAsync()
    {
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("PairedMap", "0.115.0");
        string version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Missing ordinary profile");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
        store.SetProfessionalInterface(true);
        store.SetWorkbenchSearchMode("CPU");
        store.SetSearchWorkerBudget(1);
        store.SetSkipExactValidation(false);
        store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        async Task Settle(int frames = 4)
        {
            for (int i = 0; i < frames; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        static void Check(bool passed, string why)
        {
            if (!passed) throw new InvalidOperationException("Paired map UI: " + why);
        }
        try
        {
            Field<Button>("_search").EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var frame = Field<QueryWorkbenchFrame>("_references");
            var roles = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
            // Multiplying a modeled condition into sampled map frequencies
            // cannot raise the confidence used to discuss long searches.
            const StandardMapRoomType shop = StandardMapRoomType.Shop;
            foreach (bool merchant in new[] { false, true })
            foreach (int prefix in new[] { 0, 1 })
            {
                var query = SearchQuery.Empty with
                {
                    StandardMapRoutes = [new(2, [new([shop, shop, shop])])],
                    MerchantRelicConditions = merchant ? [new(1, 1, new("RELIC", "BAG_OF_MARBLES"))] : [],
                    FirstActUnknownEventPrefixCount = prefix
                };
                var draft = new WorkbenchSearchDraft(roles[0], 0, query, AncientOptionConditionProfile.BroadDefault)
                {
                    Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
                    Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true, Mode = WorldGameMode.Singleplayer
                };
                var estimate = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(draft.ForExecution().Compile(runtime, out _)));
                Check(estimate.Probability > 0 && estimate.Confidence == SearchSelectivityConfidence.Low,
                    $"sample confidence retained with merchant={merchant}, prefix={prefix}");
            }
            async Task Display(string language, bool party, int? hits, StandardMapRouteCondition[] drawings,
                StandardMapSearchCondition[] conditions, int[]? expectedAfter = null, bool ruleImpossible = false)
            {
                var query = SearchQuery.Empty with { StandardMaps = conditions, StandardMapRoutes = drawings };
                if (party) query = query with { Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty)] };
                var draft = new WorkbenchSearchDraft(roles[0], 0, query, AncientOptionConditionProfile.BroadDefault)
                {
                    Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
                    Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
                    Mode = party ? WorldGameMode.Multiplayer : WorldGameMode.Singleplayer,
                    Players = party ? roles.Select((role, i) => new WorkbenchPlayerDraft(i, role,
                        data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray() : []
                };
                store.SetLanguageOverride(language);
                frame.RestoreDraft(draft);
                frame.Refresh(language, JsonUiTextProvider.CreateUi13(language));
                bool zh = language == "zh";
                string explanation = ruleImpossible ? (zh ? "固定房间和路线房间数" : "fixed rooms and route count bounds") :
                    hits is null ? (zh ? "序列与组合" : "sequences and combinations") :
                    hits == 0 ? (zh ? "仍可能有解" : "A match may still exist") : "";
                string expected = ruleImpossible ? QueryWorkbenchFrame.Rarity(0) :
                    hits is null or 0 ? (zh ? "未知" : "Unknown") : (zh ? "约 " : "≈ ") + QueryWorkbenchFrame.Rarity(hits.Value / 49152d, language);
                string observed = "";
                for (int i = 0; i < 180; i++)
                {
                    await Settle();
                    var row = frame.FindChild("ConditionEstimate_M", true, false);
                    if (row?.FindChild("FamilyRarity", true, false) is not Label rarity) continue;
                    var note = row.FindChild("FamilyProbabilityNote", true, false) as Label;
                    string message = note?.Text ?? "";
                    observed = rarity.Text + " " + message;
                    if (rarity.Text != expected || !message.Contains(explanation)) continue;
                    if (hits == 0 && drawings.Length > 0 && !message.Contains("固定小怪和火堆")) continue;
                    Check(!message.Contains("49,152") && !message.Contains("样本命中"), "no raw sample totals on the sidebar");
                    if (hits == 1996) Check(message.Contains("different paths"), "separate route maxima");
                    if (hits == 32172) Check(message.Contains("固定小怪和火堆"), "drawn rooms exclude fixed rooms");
                    if (hits == 5574) Check(note is null, "an ordinary estimate needs no extra row");
                    if (ruleImpossible) Check(message.Contains(zh ? "地图条件无解" : "No map can satisfy"), "explicit rule proof");
                    if (note is not null) Check(note.IsVisibleInTree() && note.Size.X > 0 &&
                        note.Size.X <= Named<ScrollContainer>("SearchInformationScroll").Size.X, "map note width");
                    var heading = (Label)row.FindChild("FamilyHeading", true, false)!;
                    var condition = (Control)(row.FindChild("ChangeCondition_M", true, false) ??
                        row.FindChild("FamilyCondition", true, false))!;
                    Check(heading.GetThemeFontSize("font_size") > condition.GetThemeFontSize("font_size"),
                        "the category leads its condition in either language");
                    var restored = frame.CaptureDraft().Query;
                    Check(restored.StandardMaps.Count == conditions.Length && restored.StandardMaps.ToHashSet().SetEquals(conditions) &&
                        restored.StandardMapRoutes.Select(r => r.Fingerprint).SequenceEqual(drawings.Select(r => r.Fingerprint)),
                        "retained properties and authored drawing groups");
                    var noteSize = note?.Size ?? Vector2.Zero;
                    if (expectedAfter is not null)
                    {
                        var toggle = (Button)row.FindChild("MapThresholdDetailsToggle", true, false)!;
                        var details = (VBoxContainer)row.FindChild("MapThresholdDetails", true, false)!;
                        var before = frame.CaptureDraft().Query;
                        Check(toggle.IsVisibleInTree() && !details.Visible && details.GetChildCount() == 0, "details are lazy");
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        toggle.ButtonPressed = true;
                        double openMs = watch.Elapsed.TotalMilliseconds;
                        AccessTools.Method(typeof(QueryWorkbenchFrame), "RenderFamilyDashboard").Invoke(frame, null);
                        await Settle();
                        row = frame.FindChild("ConditionEstimate_M", true, false)!;
                        toggle = (Button)row.FindChild("MapThresholdDetailsToggle", true, false)!;
                        details = (VBoxContainer)row.FindChild("MapThresholdDetails", true, false)!;
                        Check(toggle.ButtonPressed && details.Visible, "comparison survives same-query dashboard refresh");
                        var hint = details.GetChildren().OfType<WorkbenchHint>().Single();
                        var premise = hint.GetChildren().OfType<Label>().Single();
                        var lines = details.GetChildren().OfType<Label>().ToArray();
                        string expanded = string.Join(" | ", lines.Select(line => line.Text.Replace("\n", " ")));
                        Check(details.IsVisibleInTree() && lines.Append(premise).All(line => line.IsVisibleInTree() && line.Size.X > 0 &&
                            line.Size.X <= Named<ScrollContainer>("SearchInformationScroll").Size.X), "detail width");
                        Check(premise.Text.Contains(zh ? "每行只放宽一项" : "Each row relaxes one threshold") &&
                            premise.Text.Contains(zh ? "不同路线" : "different paths"), "one threshold and independent paths");
                        // The reminder can be dismissed. Drawn routes remain a binding condition.
                        int baselineRow = drawings.Length == 0 ? 0 : 1;
                        string scope = zh ? "保留绘线要求" : "Drawn routes still required";
                        Check(lines.Count(line => line.Text == scope) == baselineRow && (baselineRow == 0 || lines[0].Text == scope) &&
                            lines[baselineRow].Text.Contains(FormattableString.Invariant($"{hits:N0} / 49,152")),
                            "scope and denominator " + expanded);
                        ((Button)hint.FindChild("DismissHint", true, false)!).EmitSignal(BaseButton.SignalName.Pressed);
                        Check(!hint.Visible && lines.All(line => line.IsVisibleInTree()), "dismissal preserves scope and sample counts");
                        store.ShowHints(true, restore: true);
                        Check(hint.IsVisibleInTree(), "restoring hints brings back the comparison rule");
                        int[] improvements = expectedAfter.Where(after => after > hits!.Value).OrderDescending().ToArray();
                        bool hasNonImprovement = improvements.Length < expectedAfter.Length;
                        Check(lines.Length == baselineRow + 1 + improvements.Length + (hasNonImprovement ? 1 : 0),
                            "only explicit numeric changes have rows: " + expanded);
                        for (int j = 0; j < improvements.Length; j++)
                            Check(lines[baselineRow + 1 + j].Text.Contains(FormattableString.Invariant($"{improvements[j]:N0} / 49,152")),
                                "wrong relaxed row: " + expanded);
                        if (improvements.Length == 0)
                            Check(expanded.Contains(language == "zh" ? "都没有增加命中" : "No single one-step change"),
                                "no gain preserves observations");
                        if (hits == 0)
                            Check(((Label)row.FindChild("FamilyRarity", true, false)!).Text == "未知", "no empirical impossibility");
                        toggle.ButtonPressed = false;
                        Check(!details.Visible, "comparison closes");
                        toggle.ButtonPressed = true;
                        Check(details.Visible && details.GetChildCount() == lines.Length + 1 &&
                            details.GetChildren().OfType<Label>().SequenceEqual(lines) && hint.GetParent() == details,
                            "comparison reuses expanded result");
                        if (hits != 698) toggle.ButtonPressed = false; // Switch the next case while expanded.
                        var after = frame.CaptureDraft().Query;
                        Check(after.StandardMaps.SequenceEqual(before.StandardMaps) &&
                            after.StandardMapRoutes.Select(r => r.Fingerprint).SequenceEqual(before.StandardMapRoutes.Select(r => r.Fingerprint)),
                            "open/close did not edit either authored attributes or drawings");
                        Console.WriteLine($"MAP_THRESHOLD_UI {language} {expanded} openMs={openMs:F3}");
                    }
                    else if (conditions.Length == 0 || hits is null)
                        Check(row.FindChild("MapThresholdDetailsToggle", true, false) is null,
                            "drawing-only or unprojectable query does not provide relaxable bounds");
                    Console.WriteLine($"PAIRED_UI language={language} party={party} value={observed} size={noteSize}");
                    return;
                }
                throw new InvalidOperationException($"Expected {explanation} {expected}, observed {observed}");
            }

            const StandardMapComparison min = StandardMapComparison.AtLeast, max = StandardMapComparison.AtMost;
            const StandardMapMetric elite = StandardMapMetric.ReachableMaxElite, rest = StandardMapMetric.ReachableMaxRest;
            const StandardMapRoomType e = StandardMapRoomType.Elite, f = StandardMapRoomType.RestSite,
                s = StandardMapRoomType.Shop;
            var four = new StandardMapRouteCondition(2, [new([e, e]), new([e]), new([e])]);
            await Display("en", true, 706, [], [new(2, elite, min, 4)]);
            await Display("en", false, 1996, [], [new(1, elite, min, 4), new(1, rest, min, 3)]);
            await Display("en", true, 706, [four], []);
            await Display("en", false, 5574, [new(2, [new([s, s, s])])], []);
            await Display("en", false, null, [new(2, [new([s]), new([e])])], [new(3, rest, min, 3)]);
            await Display("zh", false, 32172, [new(2, [new([f, f, f])])], []);
            var threeRests = new StandardMapRouteCondition(2, [new([f, f, f])]);
            var mixedOtherAct = new StandardMapRouteCondition(1, [new([s]), new([e])]);
            var mixedSameAct = new StandardMapRouteCondition(2, [new([f, f]), new([s, f])]);
            var ceiling = new StandardMapSearchCondition(2, rest, max, 3);
            await Display("zh", false, null, [threeRests], [ceiling], ruleImpossible: true);
            await Display("zh", false, null, [mixedOtherAct, threeRests], [ceiling], ruleImpossible: true);
            await Display("zh", false, null, [mixedOtherAct, threeRests], [ceiling with { Value = 4 }]);
            await Display("en", false, null, [mixedSameAct], [ceiling], ruleImpossible: true);
            await Display("en", false, null, [mixedSameAct], [ceiling with { Value = 4 }]);
            await Display("zh", false, 688, [new(1, [new([s, s])]), four], [new(3, rest, min, 3)], [691]);
            await Display("en", false, 698, [new(2, [new([s, s])])], [new(2, elite, min, 4)], [20745]);
            await Display("zh", false, 782, [four], [new(2, elite, min, 4)], [782]);
            await Display("en", false, 540, [], [new(2, elite, min, 4), new(2, rest, min, 4)], [16051, 782]);
            await Display("zh", false, 540, [], [new(2, elite, min, 4), new(2, rest, min, 4)], [16051, 782]);
            await Display("zh", false, 33, [], [new(1, elite, min, 4), new(2, elite, min, 4), new(3, rest, min, 3)]);
            await Display("zh", false, 0, [], [new(1, StandardMapMetric.ForcedMonsterPrefix, min, 5),
                new(2, StandardMapMetric.ReachableMaxMonster, min, 11)], [0, 0]);

            const string seed = "00000000CT7Z";
            async Task<PersistedSearchResult> Search()
            {
                Check(store.TrySetPersistentOrigin(seed, out _, out _), "set the out-of-sample seed as origin");
                ((SpinBox)AccessTools.Field(typeof(QueryWorkbenchFrame), "_targetCount").GetValue(frame)!).Value = 1;
                var start = Named<Button>("StartSearch");
                Check(!start.Disabled && start.IsVisibleInTree(), "zero observations must leave Start available");
                start.EmitSignal(BaseButton.SignalName.Pressed);
                await Settle();
                for (int i = 0; i < 240 && store.Runtime.Receiving; i++) await Settle();
                await Settle();
                Check(!store.Runtime.Receiving, "CPU search completed");
                return store.DisplayResults.Single(r => r.Seed == seed && r.ValidationDisposition == SearchDisposition.Match);
            }
            var scalar = await Search();
            Check(scalar.MapRouteWitnesses.Count == 0, "scalar search must not create a drawing witness");
            var rows = (VBoxContainer)AccessTools.Field(typeof(QueryWorkbenchFrame), "_resultRows").GetValue(frame)!;
            string edit = JsonUiTextProvider.CreateUi13("zh").Get("integration.edit");
            rows.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.IsVisibleInTree() && b.Text == edit).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var five = new StandardMapRouteGroup(Enumerable.Repeat(StandardMapRoomType.Monster, 5).ToArray());
            await Display("zh", false, 0, [new(2, [five, five])],
                [new(1, StandardMapMetric.ForcedMonsterPrefix, min, 5)], [0]);
            var drawn = await Search();
            Check(scalar.QueryFingerprint != drawn.QueryFingerprint, "drawing remains distinct from its equivalent scalar");
            var witness = drawn.MapRouteWitnesses.Single();
            var groups = witness.OutcomeId.Split('|').Select(g => g.Trim('[', ']').Split('>')).ToArray();
            Check(witness.Act == 2 && groups.Length == 2 && groups.All(g => g.Length == 5), "two five-room groups");
            var hive = ModelDb.GetById<ActModel>(new("ACT", "HIVE"));
            var map = new StandardActMap(new MegaCrit.Sts2.Core.Random.Rng(Beta111Profile.Instance.ComputeRootSeed(seed),
                "act_2_map"), hive, isMultiplayer: false, shouldReplaceTreasureWithElites: false);
            static string Position(MapPoint node) => $"r{node.coord.row}:c{node.coord.col}";
            var current = map.StartingMapPoint;
            var paid = new List<string>();
            var path = witness.RouteId["act-2:".Length..].Split('>');
            Check(path[0] == Position(current), "native start");
            foreach (var coord in path.Skip(1))
            {
                current = current.Children.Single(c => Position(c) == coord);
                if (current.CanBeModified && current.PointType == MapPointType.Monster) paid.Add(coord);
            }
            Check(current == map.BossMapPoint && paid.Take(10).SequenceEqual(groups.SelectMany(g => g)),
                "native Act 2 walk pays both groups without the fixed first fight");
            Console.WriteLine($"DRAWN_WITNESS_PASS seed={seed} native={version} path={witness.RouteId} groups={witness.OutcomeId}");
            Console.WriteLine($"PAIRED_WORKBENCH_PASS game={version} sample=0/49152 start=true match={seed}");
            return 0;
        }
        finally
        {
            shell.CleanupForTopLevelClose();
            scene.QueueFree();
            for (int i = 0; i < 4; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }
}
