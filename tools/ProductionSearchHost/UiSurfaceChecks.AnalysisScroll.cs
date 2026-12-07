using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckAnalysisScroll(Node root, Control host, WorkspaceShell shell, ModRuntimeSnapshot runtime, string output)
    {
        async Task Frames(int count = 5)
        {
            for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await AwaitPageReady(root, shell);
        var page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).Assembly);
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(ProjectSettings.GlobalizePath("res://Corpus/v1/context.json")).Context;
        var authority = context.Authority.WithWorldAuthority(context.Authority.WorldAuthority! with { EncounterNumberOfRuns = 1 });
        if (!SeedPredictionRequest.TryCreate("0C0F777W17AK", authority.Character, 10, 1, 0, authority,
                context.EvaluationAssumptions.AncientEligibilityAssumptions, SeedPredictionDomainSelection.All,
                SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false, out var request, out var issue))
            throw new InvalidOperationException(issue.ToString());
        page.ShowFacts(request!, RuntimeProfileRegistry.Observe(runtime.Detection, request!), null);
        if (OS.GetCmdlineUserArgs().Contains("--analysis-transform-fault-only"))
        {
            CheckAnalysisTransformFault(page, output);
            return;
        }
        foreach (var size in new[] { new Vector2I(1600, 900), new Vector2I(1280, 720) })
        {
            root.GetWindow().Size = size;
            host.Size = size;
            if (size.X == 1280)
            {
                shell.Hide();
                var players = new[] { Player.CreateForNewRun<Ironclad>(UnlockState.all, 1), Player.CreateForNewRun<Ironclad>(UnlockState.all, 2) };
                var run = RunState.CreateForTest(players, seed: "0C0F777W17AK");
                run.ExtraFields.StartedWithNeow = true;
                players[1].AddRelicInternal(ModelDb.Relic<JuzuBracelet>().ToMutable(), silent: true);
                var args = OS.GetCmdlineUserArgs();
                string pack = args[Array.IndexOf(args, "--game-pck") + 1];
                var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(pack)!, "release_info.json")]);
                if (!detection.IsExact) throw new Exception("Missing native version for live prediction");
                SearchWorkspace.Open(OS.GetUserDataDir()).SetLanguageOverride("zh");
                shell = new WorkspaceShell();
                shell.InitializeRunScene(runtime with { Detection = detection, Profile = RuntimeProfileRegistry.Select(detection) }, run);
                host.AddChild(shell);
                shell.Open(); await AwaitPageReady(root, shell); await Frames();
                page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
            }
            shell.Hide(); await Frames();
            shell.Open(); await Frames();
            var tabs = (HBoxContainer)page.FindChild("PredictorPages", true, false);
            var scroll = (ScrollContainer)page.FindChild("PredictorMainScroll", true, false);
            var bar = scroll.GetVScrollBar();
            foreach (int tab in new[] { 3, 1 })
            {
                tabs.GetChild<Button>(tab).EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(16);
            }
            if (size.X == 1280 && page.FindChild("UnknownJuzuToggle", true, false) is not CheckButton { Visible: true, ButtonPressed: true })
                throw new Exception("Reopened run prediction did not detect the remote player's bracelet");
            await DragToBottom("overview");
            // A mod can supply an unbroken result name wider than the report column.
            var rows = (VBoxContainer)page.FindChild("UnknownSequenceCard", true, false).GetParent().GetParent();
            var wide = new Label { Text = new string('W', 180) };
            rows.AddChild(wide); await Frames();
            await DragToBottom("wide result");
            rows.RemoveChild(wide); wide.Free(); await Frames();
            await DragToBottom("after removal");
            async Task DragToBottom(string stage)
            {
                scroll.ScrollVertical = 0; await Frames();
                Rect2 track = bar.GetGlobalRect();
                var aux = (Control)page.FindChild("PredictorAuxiliaryInset", true, false);
                if (track.End.X > aux.GetGlobalRect().Position.X || !shell.GetGlobalRect().Encloses(track))
                    throw new Exception($"Scroll track outside prediction column at {stage}: track={track}, map={aux.GetGlobalRect()}");
                if (!bar.IsVisibleInTree() || bar.MaxValue <= bar.Page + 1) throw new Exception("Missing vertical range: " + stage);
                var viewport = root.GetViewport();
                var grab = track.Position + new Vector2(track.Size.X / 2, 9 * shell.Scale.Y);
                var end = new Vector2(grab.X, track.End.Y - 1);
                viewport.PushInput(new InputEventMouseMotion { Position = grab });
                viewport.PushInput(new InputEventMouseButton { Position = grab, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
                viewport.PushInput(new InputEventMouseMotion { Position = end, Relative = end - grab, ButtonMask = MouseButtonMask.Left });
                viewport.PushInput(new InputEventMouseButton { Position = end, ButtonIndex = MouseButton.Left, Pressed = false });
                await Frames();
                var last = (Control)page.FindChild("UnknownSequenceCard", true, false).GetParent();
                if (bar.Value < bar.MaxValue - bar.Page - 1 || last.GetGlobalRect().End.Y > scroll.GetGlobalRect().End.Y + 1)
                    throw new Exception($"Drag failed at {stage}: value={bar.Value}/{bar.MaxValue - bar.Page}, last={last.GetGlobalRect()}, scroll={scroll.GetGlobalRect()}");
                GD.Print($"ANALYSIS_SCROLL_DRAG {size} {stage}: {bar.Value}/{bar.MaxValue - bar.Page} track={track}");
            }
        }
        await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        root.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, "prediction-bottom.png"));
        GD.Print("ANALYSIS_SCROLL_PASS");
    }

    private static ModelKey _analysisTransformFailure;
    private static int _analysisTransformFaultCount;
    private static void FailAnalysisTransform(ModelKey relic)
    {
        if (relic != _analysisTransformFailure) return;
        _analysisTransformFailure = default;
        _analysisTransformFaultCount++;
        throw new InvalidOperationException("FixtureAnalysisTransformProjectionFailure");
    }

    private static void CheckAnalysisTransformFault(AnalysisPage page, string output)
    {
        void Check(bool condition, string reason)
        { if (!condition) throw new InvalidOperationException("AnalysisTransformFault: " + reason); }
        var methods = BindingFlags.Instance | BindingFlags.NonPublic;
        var toggleFactory = typeof(AnalysisPage).GetMethod("AncientTransformToggle", methods)!;
        var initialFacts = page.LastFacts;
        var holder = new VBoxContainer();
        page.AddChild(holder);
        var astro = new ModelKey("RELIC", "ASTROLABE");
        var box = new ModelKey("RELIC", "PANDORAS_BOX");
        var text = JsonUiTextProvider.CreateUi13(RolltheSpire2.Ui.Settings.UiLanguagePreferences.LanguageCode);
        var projection = new Harmony("rt2.analysis-transform-failure.fixture");
        projection.Patch(AccessTools.Method(typeof(SeedAncientTransformPredictor), "Project"),
            prefix: new HarmonyMethod(typeof(UiSurfaceChecks), nameof(FailAnalysisTransform)));
        try
        {
            (VBoxContainer Results, Button Button) Add(ModelKey relic)
            {
                var results = new VBoxContainer();
                holder.AddChild(results);
                var button = (Button)toggleFactory.Invoke(page, [2, relic, relic.Entry, results])!;
                holder.AddChild(button);
                return (results, button);
            }
            bool Shows(Node parent, string key) => Descendants(parent).OfType<Label>().Any(label => label.Text == text.Get(key));
            Button Retry(Node parent) => Descendants(parent).OfType<Button>().Single(button => button.Name == "AncientTransformRetry");
            var astrolabe = Add(astro);
            var pandora = Add(box);

            _analysisTransformFaultCount = 0;
            _analysisTransformFailure = astro;
            astrolabe.Button.ButtonPressed = true;
            pandora.Button.ButtonPressed = true;
            bool astrolabeFailure = Shows(astrolabe.Results, "predictor.analysis.domain_failed");
            bool independentBox = pandora.Results.FindChild("PandoraCount", true, false) is MapQuantityInput;
            File.WriteAllText(Path.Combine(output, "analysis-transform-fault.json"),
                JsonSerializer.Serialize(new { astrolabeFailure, independentBox, attempts = _analysisTransformFaultCount }));
            Check(astrolabeFailure && independentBox && _analysisTransformFaultCount == 1,
                "Astrolabe shows its actual calculation failure; Pandora controls remain available");
            Retry(astrolabe.Results).EmitSignal(Button.SignalName.Pressed);
            Check(!Shows(astrolabe.Results, "predictor.analysis.domain_failed"),
                "retry reruns only the failing Astrolabe panel");

            var count = (MapQuantityInput)pandora.Results.FindChild("PandoraCount", true, false);
            count.Value = 0;
            Check(Shows(pandora.Results, "predictor.ancient.transform.empty") &&
                !Shows(pandora.Results, "predictor.analysis.domain_failed"), "explicit zero is a known empty result");
            _analysisTransformFailure = box;
            count.Value = 1;
            Check(Shows(pandora.Results, "predictor.analysis.domain_failed") &&
                !Shows(pandora.Results, "predictor.ancient.transform.empty") && _analysisTransformFaultCount == 2,
                "a later Pandora failure replaces the stale zero result without losing the quantity control");
            Retry(pandora.Results).EmitSignal(Button.SignalName.Pressed);
            Check(!Shows(pandora.Results, "predictor.analysis.domain_failed") && count.Value == 1 &&
                ReferenceEquals(page.LastFacts, initialFacts), "retry keeps current quantity and independent seeded facts");
            GD.Print("ANALYSIS_TRANSFORM_FAULT_PASS independent=true;retry=true;zero=true");
        }
        finally { _analysisTransformFailure = default; projection.UnpatchAll(projection.Id); holder.QueueFree(); }
    }

}
