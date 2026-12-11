using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task RunFamilyProbabilityUi(Node root, string output, WorkspaceShell shell, QueryWorkbenchFrame frame)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo Field(string name) => typeof(QueryWorkbenchFrame).GetField(name, flags)!;
        void Call(string name) => typeof(QueryWorkbenchFrame).GetMethod(name, flags)!.Invoke(frame, null);
        var args = OS.GetCmdlineUserArgs();
        string? Argument(string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 ? args[index + 1] : null;
        }
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(Argument("--context") ??
            ProjectSettings.GlobalizePath("res://Corpus/v1/context.json")).Context;
        var query = Argument("--workload") is { } path ? ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(path).Query :
            SearchQuery.Empty with
            {
                RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Unordered, [null, null, new("RELIC", "DOLLYS_MIRROR")])],
                EventResultConditions = [
                    new(EventResultConditionKind.TrashHeapGrabCard, new("CARD", "ENTRENCH")),
                    new(EventResultConditionKind.CrystalSphereRewards, new("EVENT", "CRYSTAL_SPHERE"))
                    { CrystalDivinations = 3, CrystalTargetCards = [new("CARD", "OFFERING")] }]
            };
        var compiled = SearchCompiler.Compile(query, context);
        var preview = WorkbenchProbabilityPreview.Compute(compiled, 1, 1, cpuOnly: true);
        var priced = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query with { EventResultConditions = [] }, context));
        var expectedRelic = priced.Rows.Single(r => r.Kind == SearchProbabilityRowKind.Relic).Probability;
        var knownQuery = query with { EventResultConditions = query.EventResultConditions
            .Where(c => c.Kind != EventResultConditionKind.CrystalSphereRewards).ToArray() };
        double? expectedKnown = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(knownQuery, context)).TotalProbability;
        var checks = new Dictionary<string, bool>();
        var observations = new List<object>();
        shell.Open(); await AwaitPageReady(root, shell);
        if (shell.FindChild("ConfirmSearchEnvironment", true, false) is Button confirm) confirm.EmitSignal(Button.SignalName.Pressed);
        frame.SetProcess(false); Call("SuspendProbabilityPreview");
        void ReadDashboard(string mode, IReadOnlyList<string> familyOrder)
        {
            var rows = ((VBoxContainer)Field("_familyRows").GetValue(frame)!).GetChildren()
                .Where(n => n.Name.ToString().StartsWith("ConditionEstimate_", StringComparison.Ordinal))
                .ToDictionary(n => n.Name.ToString()["ConditionEstimate_".Length..],
                    n => ((Label)n.FindChild("FamilyRarity", true, false)).Text);
            var eventRow = frame.FindChild("ConditionEstimate_E", true, false);
            string reason = (eventRow?.FindChild("FamilyProbabilityNote", true, false) as Label)?.Text ?? "";
            var total = ((Label)frame.FindChild("SearchEstimateValue0", true, false)).Text;
            var order = familyOrder.SelectMany(unit => unit.Split('+')).Select(id => id.Split('.')[0]).Where(rows.ContainsKey).ToArray();
            string note = ((Label)Field("_expectationNote").GetValue(frame)!).Text;
            observations.Add(new { mode, familyOrder, rows, total, reason, note, preview.Joint.UnknownComponents, expectedRelic });
            checks[mode + " independent relic"] = expectedRelic > 0 && rows["R"] == QueryWorkbenchFrame.Rarity(expectedRelic);
            var crystal = preview.Events.Where(p => p.Key.Kind == EventResultConditionKind.CrystalSphereRewards).ToArray();
            if (preview.Joint.Probability is { } complete)
            {
                checks[mode + " complete modeled total"] = total == QueryWorkbenchFrame.Rarity(complete) &&
                    crystal.Length == 1 && crystal[0].Value.Estimate.Probability is { } rate &&
                    expectedKnown is { } known && Math.Abs(complete - known * rate) < 1e-12 &&
                    reason.Contains(QueryWorkbenchFrame.Rarity(rate));
            }
            else
            {
                checks[mode + " known conditions and unknown suffix"] = expectedKnown > 0 &&
                    total == QueryWorkbenchFrame.Rarity(expectedKnown) + " + " + rows["E"] && note.Length > 0 &&
                    reason.Contains(QueryWorkbenchFrame.Rarity(preview.Events.First(p => p.Key.Kind == EventResultConditionKind.TrashHeapGrabCard).Value.Estimate.Probability));
            }
            checks[mode + " planned row order"] = order.Length >= 2 && rows.Keys.Where(order.Contains).SequenceEqual(order);
        }
        void Present(string mode, WorkbenchProbabilityPreview result)
        {
            frame.DescribeProbability(compiled, result);
            Call("RenderFamilyDashboard");
            ReadDashboard(mode, result.FamilyOrder);
        }
        Present("automatic", preview);
        bool eventBeforeRelic = Array.FindIndex(preview.FamilyOrder.ToArray(), u => u.Contains("E.EventResult")) <
            Array.FindIndex(preview.FamilyOrder.ToArray(), u => u.Contains("R.Relic"));
        var reorder = preview.FamilyOrder.OrderBy(unit => preview.DenseFirstOrderUnits.Contains(unit) ? -2 :
            unit.Contains("E.EventResult") ? (eventBeforeRelic ? 1 : -1) : 0).ToArray();
        var manual = WorkbenchProbabilityPreview.Compute(compiled, 1, 1, cpuOnly: true, manualFamilyOrder: reorder);
        Present("manual", manual);
        checks["event moved across relic"] = manual.FamilyOrder.SequenceEqual(reorder) && !reorder.SequenceEqual(preview.FamilyOrder);
        var editable = frame.CaptureDraft() with { Query = SearchQuery.Empty with { RelicShopSequenceConditions = query.RelicShopSequenceConditions } };
        frame.RestoreDraft(editable, render: false);
        Call("InvalidateProbabilityPreview");
        Call("UpdateDraftStatus");
        var queue = (WorkbenchProbabilityPreviewQueue)Field("_probabilityPreview").GetValue(frame)!;
        var running = typeof(WorkbenchProbabilityPreviewQueue).GetField("_running", flags)!;
        WorkbenchProbabilityPreviewQueue.Request CurrentRequest() =>
            (WorkbenchProbabilityPreviewQueue.Request)typeof(WorkbenchProbabilityPreviewQueue).GetField("_latest", flags)!.GetValue(queue)!;
        var editorRequest = CurrentRequest();
        double? editorRelic = SearchProbabilityPresentationBuilder.Build(editorRequest.Compiled).Rows.Single(r => r.Kind == SearchProbabilityRowKind.Relic).Probability;
        async Task PollCompletedWork()
        {
            // One existing worker plus at most one replacement.
            for (int i = 0; i < 3; i++)
            {
                if (running.GetValue(queue) is Task task) await task;
                Call("PollProbabilityPreview");
            }
        }
        checks["editor estimate was pending"] = (bool)Field("_probabilityPending").GetValue(frame)! && editorRequest.Key.Length > 0;
        frame.ShowCurrentSessionResults();
        await PollCompletedWork();
        checks["history leaves editor completion available"] = running.GetValue(queue) is Task { IsCompleted: true };
        ((Button)frame.FindChild("SearchCategory_relics", true, false)).EmitSignal(Button.SignalName.Pressed);
        await PollCompletedWork();
        string? returnedRelic = (frame.FindChild("ConditionEstimate_R", true, false)?.FindChild("FamilyRarity", true, false) as Label)?.Text;
        var returned = CurrentRequest();
        bool pending = (bool)Field("_probabilityPending").GetValue(frame)!;
        observations.Add(new { navigation = "history to editor", pending, returnedRelic, editorRelic,
            sameQuery = editorRequest.Compiled.SemanticFingerprint == returned.Compiled.SemanticFingerprint });
        checks["return from results completes current request"] = !pending && returnedRelic == QueryWorkbenchFrame.Rarity(editorRelic) &&
            editorRequest.Compiled.SemanticFingerprint == returned.Compiled.SemanticFingerprint;

        var preparation = SearchPreparationCompiler.Compile(compiled, new("000000000000", 32, 32, 1, ManualFamilyOrder: reorder));
        var prepared = preparation.Plan ?? throw new InvalidOperationException("FamilyProbabilityUi: " + preparation.Issue);
        var store = (SearchWorkspace)Field("_persistence").GetValue(frame)!;
        var draft = editable with { Character = context.CharacterKey, Ascension = context.Ascension, Query = query, ManualFamilyOrder = reorder };
        var batch = store.PrepareSearchStart(draft, prepared, null);
        var plan = batch.Batch.Start!.Plan;
        var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
        store.Runtime.InstallStartedSession(session, compiled.SemanticFingerprint, batch, root.GetTree());
        frame.ShowCurrentSessionResults();
        do
        {
            await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
            typeof(QueryWorkbenchFrame).GetMethod("PollProduction", flags)!.Invoke(frame, [0.8d]);
        } while (store.Runtime.Receiving);
        await PollCompletedWork();
        checks["result uses completed 32-seed search"] = store.Runtime.Snapshot.Progress?.ScannedCount == 32 &&
            ((Control)Field("_estimateContent").GetValue(frame)!).IsVisibleInTree();
        ReadDashboard("result", store.Runtime.Snapshot.Eta!.Plan.ExecutionOrderUnits.Select(FamilyExecutionCoordinator.FamilyOrderKey).ToArray());
        var assembly = typeof(QueryWorkbenchFrame).Assembly;
        string pathOnDisk = string.IsNullOrEmpty(assembly.Location)
            ? ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/RolltheSpire2.dll") : assembly.Location;
        using var binary = File.OpenRead(pathOnDisk);
        using var pe = new PEReader(binary, PEStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        Guid module = assembly.ManifestModule.ModuleVersionId;
        checks["receipt matches the loaded module"] = metadata.GetGuid(metadata.GetModuleDefinition().Mvid) == module;
        binary.Position = 0;
        string sha256 = Convert.ToHexString(SHA256.HashData(binary));
        File.WriteAllText(Path.Combine(output, "family-probability.json"), JsonSerializer.Serialize(new { module, sha256, checks, observations }, new JsonSerializerOptions { WriteIndented = true }));
        if (checks.ContainsValue(false)) throw new InvalidOperationException("FamilyProbabilityUi: " + string.Join(", ", checks.Where(c => !c.Value).Select(c => c.Key)));
        GD.Print("FAMILY_PROBABILITY_UI_PASS");
    }
}
