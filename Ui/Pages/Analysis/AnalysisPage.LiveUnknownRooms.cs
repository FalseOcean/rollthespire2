using Godot;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.World;
using GamePointType = MegaCrit.Sts2.Core.Map.MapPointType;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private sealed record LiveUnknownRooms(int Act, RoomType?[][] Visited, UnknownRoomCursor Cursor, bool PreviousWasShop)
    {
        internal static UnknownRoomCursor ReadCursor(IRunState run)
            => Infrastructure.Snapshots.NextRoomForecast.UnknownCursor(run);

        internal static LiveUnknownRooms Capture(IRunState run, UnknownRoomCursor cursor) =>
            new(run.CurrentActIndex + 1, run.MapPointHistory.Select(history => history
                    .Where(entry => entry.MapPointType == GamePointType.Unknown)
                    .Select(entry => entry.Rooms.FirstOrDefault()?.RoomType).ToArray()).ToArray(),
                cursor, run.CurrentMapPointHistoryEntry?.HasRoomOfType(RoomType.Shop) == true);
    }

    private LiveUnknownRooms? _liveUnknownRooms;
    private int? _unknownRunCount;
    private enum JuzuStatus { Absent, Inactive, Active }
    private JuzuStatus? _liveJuzu;
    private bool? _liveJuzuPreview;
    private string? _offlineJuzuPreviewSeed;
    private CheckButton? _juzuToggle;
    private Action? _refreshUnknownRoute;

    private bool UsesJuzuInPreview => _liveRunPremises is not null
        ? _liveJuzuPreview ?? (_liveJuzu == JuzuStatus.Active)
        : _unknownJuzuOverride ?? _searchGoals.Unknown?.Juzu ?? (LastFacts is { } facts && _offlineJuzuPreviewSeed == facts.CanonicalSeed);

    private JuzuRoomRule PreviewJuzuRule => OrdinaryUnknownRoomPredictor.JuzuRule(
        UsesJuzuInPreview, LastRequest!.Authority.VersionResolution.SemanticProfileId);

    private UnknownRoomCursor UnknownCursor(int act, int priorVisits) =>
        _liveUnknownRooms is { } live && act >= live.Act
            ? live.Cursor with { PriorVisits = priorVisits, Odds = act == live.Act ? live.Cursor.Odds : null }
            : new(priorVisits, DeadlyEvents: AppliesMapModifier("DEADLY_EVENTS"),
                TutorialRemaining: _searchRunConfiguration is not null && _unknownRunCount == 0
                    ? OrdinaryUnknownRoomPredictor.TutorialCount : 0);

    private bool ReadJuzu(IRunState run, bool newRun)
    {
        var status = PartyJuzuStatus(run);
        if (!newRun && _liveJuzu == status) return false;
        _liveJuzu = status;
        _liveJuzuPreview = null;
        return true;
    }

    private static JuzuStatus PartyJuzuStatus(IRunState run)
    {
        var status = JuzuStatus.Absent;
        foreach (var player in run.Players)
        foreach (var relic in player.Relics)
        {
            if (relic is not JuzuBracelet || relic.HasBeenRemovedFromState) continue;
            if (player.IsActiveForHooks && !relic.IsMelted) return JuzuStatus.Active;
            status = JuzuStatus.Inactive;
        }
        return status;
    }

    private void SetJuzuControlState()
    {
        if (_juzuToggle is not { } control || !IsInstanceValid(control)) return;
        control.Visible = _liveRunPremises is null || _liveJuzu.HasValue;
        control.Text = Text(_liveRunPremises is null ? "predictor.unknown_series.juzu_preview" : _liveJuzu switch
        {
            JuzuStatus.Active => "predictor.unknown_series.juzu_owned",
            JuzuStatus.Inactive => "predictor.unknown_series.juzu_inactive",
            _ => "predictor.unknown_series.juzu_absent"
        });
        control.SetPressedNoSignal(UsesJuzuInPreview);
    }

    private void RefreshUnknownRoomPreview()
    {
        SetJuzuControlState();
        if (_refreshUnknownRoute is { } route) route();
        else RefreshUnknownSequenceRows();
    }
}
