using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

// Use the live map including changes made by other effects. Never register quests.
internal sealed record FurCoatPreview(FurCoat Offer, HashSet<MapCoord> Marked, int Elites, int Maximum)
{
    internal string Stamp => $"{Marked.Count}/{Elites}/{Maximum}";

    internal OperationPreview Summary(ModelKey source)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        return new(source, [], [], false, [], [])
        {
            NoticesAreLocalized = true,
            Notices = [text.Format("operation.coat.rooms", Marked.Count - Elites, Elites),
                text.Format("operation.coat.route", Maximum)]
        };
    }

    internal static FurCoatPreview? Read(RunState run, string version)
    {
        if (run.CurrentRoom is not EventRoom { LocalMutableEvent: AncientEventModel { IsFinished: false } ev } ||
            run.Map is not { } map || LocalContext.GetMe(run) is not { } me || ev.Owner != me ||
            PredictorOperationCapture.ReadNullable(ev, "_currentOptions") is not IReadOnlyList<EventOption> choices ||
            choices.FirstOrDefault(o => !o.IsLocked && !o.WasChosen && o.Relic is FurCoat)?.Relic is not FurCoat coat)
            return null;
        var candidates = map.GetAllMapPoints().Where(p =>
            p.PointType is MapPointType.Monster or MapPointType.Elite && !p.Quests.Any(q => q is FurCoat)).ToList();
        PredictorRun.ShuffleFurCoat(candidates, run.Rng.Seed, run.GetPlayerSlotIndex(me),
            RuntimeVersionCompatibility.Resolve(version).SemanticProfileId);
        var marked = candidates.Take(coat.DynamicVars["Combats"].IntValue).Select(p => p.coord).ToHashSet();
        bool Elite(MapPoint p) => p.PointType == MapPointType.Elite && marked.Contains(p.coord);
        var scores = new Dictionary<MapCoord,int>();
        int Best(MapPoint p)
        {
            if (scores.TryGetValue(p.coord, out int value)) return value;
            scores[p.coord] = 0;
            int next = 0;
            foreach (var child in p.Children) next = Math.Max(next, Best(child));
            return scores[p.coord] = next + (Elite(p) ? 1 : 0);
        }
        return new(coat, marked, candidates.Count(Elite), map.startMapPoints.Select(Best).DefaultIfEmpty().Max());
    }

    private static readonly List<TextureRect> Icons = new();
    internal static void Clear()
    {
        foreach (var icon in Icons)
            if (GodotObject.IsInstanceValid(icon)) { icon.Hide(); icon.QueueFree(); }
        Icons.Clear();
    }

    internal static void Refresh(NMapScreen screen)
    {
        Clear();
        if (!screen.IsOpen || !InRunFeaturePreferences.OperationPredictionEnabled ||
            RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is not EventRoom { LocalMutableEvent: AncientEventModel }) return;
        // Let the map finish arranging its nodes and other map mods publish their icons first.
        Callable.From(() => Draw(screen)).CallDeferred();
    }

    private static void Draw(NMapScreen screen)
    {
        if (!GodotObject.IsInstanceValid(screen) || !screen.IsOpen || screen != NMapScreen.Instance ||
            Icons.Count != 0 || !InRunFeaturePreferences.OperationPredictionEnabled) return;
        try
        {
            var prefs = InRunFeaturePreferences.CaptureOperationModes();
            if (prefs.FairOnly || prefs.Get("relic:FUR_COAT") == OperationPredictionMode.Off ||
                RunManager.Instance.DebugOnlyGetState() is not RunState run ||
                Read(run, ModRuntime.Snapshot.Detection.NormalizedVersion) is not { } result) return;
            var nodes = PredictorOperationCapture.Read<Dictionary<MapCoord, NMapPoint>>(screen, "_mapPointDictionary");
            foreach (var coord in result.Marked)
            {
                if (nodes.GetValueOrDefault(coord) is not NNormalMapPoint node ||
                    node.GetNodeOrNull<TextureRect>("%Icon") is not { } icon)
                    continue;
                if (PredictorOperationCapture.Nodes<TextureRect>(node).Any(other =>
                    other.IsVisibleInTree() && !other.IsQueuedForDeletion() && other.Texture == result.Offer.Icon))
                    continue;
                var size = new Vector2(36,36);
                var badge = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Name = "Rt2CoatMark", Texture = result.Offer.Icon,
                    Size = size, Position = (icon.Size - size) / 2 + new Vector2(-29, 24),
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ZIndex = 1
                };
                var outline = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Texture = result.Offer.IconOutline, Size = size,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    ShowBehindParent = true, SelfModulate = new Color("332b23"),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                badge.AddChild(outline);
                icon.AddChild(badge);
                Icons.Add(badge);
            }
        }
        catch (Exception ex)
        {
            Clear();
            RuntimeLog.Fault("operationUiFailed=true;stage=coatMap", ex);
        }
    }
}
