using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Potions;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

internal sealed partial class FrondPotionBelt : Node
{
    private readonly Dictionary<NPotionHolder, (ModelKey Key, TextureRect Ghost)> _ghosts = [];
    private double _remaining;
    private string? _lastError;

    public override void _Process(double delta)
    {
        _remaining -= delta;
        if (_remaining > 0) return;
        _remaining = .25;
        try { Refresh(); }
        catch (Exception error) { ClearGhosts(); Report(error); }
    }

    private void Refresh()
    {
        var belt = (NPotionContainer)GetParent();
        if (!belt.IsVisibleInTree() || belt != NRun.Instance?.GlobalUi?.TopBar?.PotionContainer ||
            !InRunFeaturePreferences.OperationPredictionEnabled ||
            InRunFeaturePreferences.GetOperationMode("extra:frond-belt") == OperationPredictionMode.Off ||
            InRunFeaturePreferences.GetOperationMode("relic:DELICATE_FROND") == OperationPredictionMode.Off ||
            OperationSurfaceHoverCapture.CurrentRun() is not { } run || LocalContext.GetMe(run) is not { } player ||
            player.Relics.FirstOrDefault(r => r is DelicateFrond && !r.IsMelted) is not { } frond)
        {
            ClearGhosts();
            return;
        }

        var forecast = FrondPotionForecast.Capture(run, player, includeDiscards: false);
        int ordinal = 0;
        // The public Holders getter was added after 0.111. Its ordered
        // backing list belongs to the belt in all supported builds.
        var holders = PredictorOperationCapture.Read<IReadOnlyList<NPotionHolder>>(belt, "_holders");
        for (int i = 0; i < holders.Count; i++)
        {
            var holder = holders[i];
            if (i >= player.PotionSlots.Count || player.PotionSlots[i] != null || ordinal >= forecast.Bottles.Length)
            {
                RemoveGhost(holder);
                continue;
            }
            var key = forecast.Bottles[ordinal++];
            if (holder.HasPotion) { RemoveGhost(holder); continue; }
            if (_ghosts.TryGetValue(holder, out var previous) && previous.Key == key) continue;
            RemoveGhost(holder);
            var bottle = ModelDb.GetById<PotionModel>(new(key.Category, key.Entry));
            var ghost = Icon(bottle.Image);
            ghost.Name = "Rt2FrondGhost";
            ghost.SelfModulate = new Color(1, 1, 1, .46f);
            holder.AddChild(ghost);
            _ghosts.Add(holder, (key, ghost));
            ghost.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var outline = Icon(frond.IconOutline);
            outline.SelfModulate = new Color(.12f, .16f, .11f);
            ghost.AddChild(outline);
            outline.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
            outline.OffsetTop = -25;
            outline.OffsetRight = 25;
            var badge = Icon(frond.Icon);
            outline.AddChild(badge);
            badge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if (forecast.Error != null) Report(forecast.Error);
        else _lastError = null;
    }

    private static TextureRect Icon(Texture2D texture) => new()
    {
        Texture = texture, MouseFilter = Control.MouseFilterEnum.Ignore,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
    };

    private void RemoveGhost(NPotionHolder holder)
    {
        if (!_ghosts.Remove(holder, out var entry) || !IsInstanceValid(entry.Ghost)) return;
        holder.RemoveChild(entry.Ghost);
        entry.Ghost.QueueFree();
    }

    private void ClearGhosts()
    {
        if (_ghosts.Count == 0) return;
        foreach (var holder in _ghosts.Keys.ToArray()) RemoveGhost(holder);
    }

    private void Report(Exception error)
    {
        if (_lastError == error.ToString()) return;
        _lastError = error.ToString();
        RuntimeLog.Fault("operationPredictionFailed=true;stage=frondBelt;source=DELICATE_FROND", error);
    }

    public override void _ExitTree() => ClearGhosts();
}
