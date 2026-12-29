using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunOperations;

internal sealed partial class TreasureDecisionTip : Control
{
    private static TreasureDecisionTip? _active;
    private NTreasureRoomRelicHolder _holder = null!;
    private TreasureRoomRelicSynchronizer _sync = null!;
    private CancellationTokenSource? _cancel;
    private Task<int>? _task;
    private TreasureDecision? _input;
    private Control? _faces;
    private bool _inspectPickup = true;
    private bool _contest;
    private bool _dirty = true;
    private NHoverTipSet? _native;
    private Vector2 _nativePosition;
    private Vector2 _nativeScale;
    private Vector2? _textPosition;
    private Vector2 _reserve = new(500, 108);
    private const MouseFilterEnum Ignore = MouseFilterEnum.Ignore;

    private static bool Enabled => InRunFeaturePreferences.OperationPredictionEnabled;

    // The synchronizer uses two rounds in Blitz. In a single round the
    // observed row and votes suffice, regardless of how the relics got here.
    // Repeating the same votes after a host reload uses the saved treasure stream.
    internal static bool CanPreviewContest(GameMode mode, int seats) =>
        seats is >= 2 and <= 8 && mode.ToString() != "Blitz";

    internal static void Focus(NTreasureRoomRelicHolder holder)
    {
        try
        {
            _active?.Close();
            if (!Enabled || RunManager.Instance.DebugOnlyGetState() is not
                { CurrentRoom: TreasureRoom } run ||
                NGame.Instance?.HoverTipsContainer is not { } layer) return;
            bool contest = CanPreviewContest(run.GameMode, run.Players.Count);
            if (!contest && holder.Relic.Model.Id.Entry is not ("WHETSTONE" or "WAR_PAINT")) return;
            var tip = new TreasureDecisionTip { Name = "Rt2TreasureDecision", _holder = holder, _contest = contest,
                _sync = RunManager.Instance.TreasureRoomRelicSynchronizer, MouseFilter = Ignore, Visible = false, ZIndex = 100 };
            layer.AddChild(tip);
            _active = tip;
            tip._sync.VotesChanged += tip.Invalidate;
        }
        catch (Exception ex) { RuntimeLog.Fault("operationUiFailed=true;stage=chestFocus", ex); }
    }

    internal static void Leave(NTreasureRoomRelicHolder holder)
    {
        if (_active?._holder == holder) _active.Close();
    }

    private void Invalidate() => _dirty = true;

    private void CancelPreview()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
        _task = null;
        _input = null;
    }

    private void ClearFaces()
    {
        if (_faces is { } row && IsInstanceValid(row))
        {
            row.Hide();
            row.Name = "RetiredChestUpgrades" + row.GetInstanceId();
            row.QueueFree();
        }
        _faces = null;
    }

    private void PreviewPickup(RunState run, RelicModel relic)
    {
        if (relic.Id.Entry is not ("WHETSTONE" or "WAR_PAINT")) return;
        try
        {
            var mode = InRunFeaturePreferences.GetOperationMode("relic:" + relic.Id.Entry);
            if (!OperationPredictionPolicy.Wants(mode, RandomForeseerCompatibility.Capture().Features.Pickup(relic), false)) return;
            var cards = PredictorLiveRunCapture.TreasureUpgrades(run, LocalContext.GetMe(run)!, relic,
                ModRuntime.Snapshot.Detection.NormalizedVersion);
            if (cards.Length == 0) return;
            _faces = new Control { Name = "Rt2ChestUpgrades", MouseFilter = Ignore, ZIndex = ZIndex, Visible = false };
            GetParent().AddChild(_faces);
            float scale = OperationNativeCardDisplay.ScaleForViewport(GetViewportRect().Size);
            foreach (var card in cards)
            {
                var tile = OperationNativeCardDisplay.Create(card, scale);
                tile.Position = new(_faces.Size.X == 0 ? 0 : _faces.Size.X + 8, 0);
                _faces.AddChild(tile);
                _faces.Size = tile.Position + tile.Size;
            }
            if (!_contest) PositionPickup();
            _faces.Show();
        }
        catch (Exception ex)
        {
            ClearFaces();
            RuntimeLog.Fault("operationUiFailed=true;stage=chestPickup", ex);
        }
    }

    private void Close()
    {
        if (_active != this) return;
        _active = null;
        _sync.VotesChanged -= Invalidate;
        RestoreNative();
        Hide();
        CancelPreview();
        ClearFaces();
        Name = "RetiredTreasureDecision" + GetInstanceId();
        QueueFree();
    }

    public override void _ExitTree()
    {
        RestoreNative();
        ClearFaces();
        if (_active == this)
        {
            _active = null;
            _sync.VotesChanged -= Invalidate;
            CancelPreview();
        }
    }

    // A vote is editable until allocation. Only teammates constrain the hypothetical pick.
    private TreasureDecision? Capture(RunState run, IReadOnlyList<RelicModel> offers)
    {
        var me = LocalContext.GetMe(run);
        if (me == null || offers.Count != run.Players.Count) return null;
        int self = run.GetPlayerSlotIndex(me);
        var votes = new int[offers.Count];
        for (int i = 0; i < votes.Length; i++)
        {
            var vote = _sync.GetPlayerVote(run.Players[i]);
            if (vote.voteReceived && vote.index == null) return null;
            votes[i] = vote.voteReceived ? vote.index!.Value : TreasureDecision.Pending;
        }
        var r = PredictorOperationCapture.Read<MegaCrit.Sts2.Core.Random.Rng>(_sync, "_rng").ToSerializable();
        return new(self, _holder.Index, votes, offers.Select(r => r.Id.Entry).ToArray(),
            new(r.state0,r.state1,r.state2,r.state3,r.counter),
            RuntimeVersionCompatibility.Resolve(ModRuntime.Snapshot.Detection.NormalizedVersion).SemanticProfileId);
    }

    public override void _Process(double delta)
    {
        if (_active != this) return;
        try
        {
            if (!Enabled || !IsInstanceValid(_holder) || !_holder.IsVisibleInTree() || !_holder.IsEnabled ||
                NMapScreen.Instance?.IsOpen == true || RunManager.Instance.DebugOnlyGetState() is not
                    { CurrentRoom: TreasureRoom } run || RunManager.Instance.TreasureRoomRelicSynchronizer != _sync ||
                _sync.CurrentRelics is not { } offers || _holder.Index < 0 || _holder.Index >= offers.Count ||
                _holder.Relic.Model != offers[_holder.Index] || LocalContext.GetMe(run) == null)
            { Close(); return; }

            if (_inspectPickup)
            {
                _inspectPickup = false;
                PreviewPickup(run, offers[_holder.Index]);
                if (!_contest && _faces == null) { Close(); return; }
            }
            if (!_contest) return;
            if (_dirty)
            {
                _dirty = false;
                if (Capture(run,offers) is not { } captured)
                {
                    CancelPreview(); Hide(); RestoreNative();
                    PositionPickup();
                    return;
                }
                if (_input?.SameScenario(captured) != true)
                {
                    CancelPreview();
                    _input = captured;
                    _cancel = new();
                    var token = _cancel.Token;
                    _task = Task.Run(() => captured.Outcomes(token), token);
                    if (!_task.IsCompleted) Present(null, offers);
                }
            }
            if (_task is { IsCompleted: true } task)
            {
                _task = null;
                int mask = task.GetAwaiter().GetResult();
                if (Capture(run,offers) is not { } fresh || !_input!.SameScenario(fresh))
                { CancelPreview(); Invalidate(); return; }
                Present(mask, offers);
            }
            if (Visible) PositionContest();
        }
        catch (Exception ex)
        {
            Close();
            RuntimeLog.Fault("operationUiFailed=true;stage=chestDecision", ex);
        }
    }

    private void Present(int? result, IReadOnlyList<RelicModel> offers)
    {
        foreach (Node child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        string T(string id) => text.Get("operation.chest." + id);
        var tray = NativeNightSurface.Backdrop();
        AddChild(tray);
        var first = new HBoxContainer { MouseFilter = Ignore };
        first.AddThemeConstantOverride("separation",16);
        AddChild(first);
        int target = 1 << _holder.Index;
        int mask = result ?? 0;
        bool canWin = (mask & target) != 0;
        bool sure = mask == target || mask == 0;
        AddLabel(first,T(result == null ? "updating" : mask == 0 ? "alone" : sure ? "win" : canWin ? "open" : "loss"),23,
            new Color(result == null ? "c0d0e0" : sure ? "9aefac" : canWin ? "f3d38a" : "ff998d"));
        AddLabel(first,T("premise"),17,new Color("c0d0e0"));
        first.Position = new(16,10);
        first.ResetSize();
        float width = first.Size.X;
        float height = first.Size.Y + 20;
        if (!sure)
        {
            var row = new HBoxContainer { MouseFilter = Ignore };
            row.AddThemeConstantOverride("separation",5);
            AddChild(row);
            int other = mask & ~target;
            bool one = (other & (other-1)) == 0;
            AddLabel(row, T(canWin ? (one ? "ifOne" : "ifMany") : (one ? "one" : "many")),19,Colors.White);
            for (int i = 0; i < offers.Count; i++)
                if ((other & (1 << i)) != 0)
                    row.AddChild(new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        Texture = offers[i].Icon, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        CustomMinimumSize = new(37,37), MouseFilter = Ignore });
            row.Position = new(16, height-6);
            row.ResetSize();
            width = Math.Max(width,row.Size.X);
            height += row.Size.Y + 6;
        }
        Size = tray.Size = new(width+32,height);
        Show();
    }

    private static void AddLabel(Control row, string value, int size, Color color)
    {
        var label = new Label { Text = value, MouseFilter = Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", size >= 20 ? MainPanelTheme.Medium : MainPanelTheme.Regular);
        label.AddThemeFontSizeOverride("font_size",size);
        label.AddThemeColorOverride("font_color",color);
        row.AddChild(label);
    }

    private void PositionPickup()
    {
        if (_faces == null) return;
        _faces.Scale = Vector2.One;
        var holder = _holder.GetGlobalRect();
        var area = GetViewportRect().Grow(-12);
        var occupied = _holder.GetParent().GetChildren().OfType<NTreasureRoomRelicHolder>()
            .Where(h => h.IsVisibleInTree()).Select(h => h.GetGlobalRect().Grow(10)).ToList();
        var native = GetParent().GetChildren().OfType<NHoverTipSet>()
            .FirstOrDefault(t => ReferenceEquals(PredictorOperationCapture.ReadNullable(t,"_owner"),_holder));
        var tip = native?.GetNodeOrNull<Control>("textHoverTipContainer")?.GetGlobalRect() ?? holder;
        occupied.Add(tip.Grow(4));
        if (native?.GetNodeOrNull<Control>("cardHoverTipContainer") is { } cards && cards.IsVisibleInTree())
            occupied.Add(cards.GetGlobalRect().Grow(4));
        var reserve = _faces.Size.Max(new Vector2(470, 0));
        float y = holder.GetCenter().Y - reserve.Y / 2;
        var sides = new[] { tip.Position.X - reserve.X - 12, tip.End.X + 12,
            occupied.Min(r => r.Position.X) - reserve.X - 8, occupied.Max(r => r.End.X) + 8,
            area.Position.X, area.End.X - reserve.X };
        var slots = sides.Select(left => new Vector2(left, y).Clamp(area.Position, area.End - reserve));
        var anchor = slots.OrderBy(p => occupied.Count(r => r.Intersects(new Rect2(p, reserve))))
            .ThenBy(p => Math.Abs(p.X + reserve.X / 2 - holder.GetCenter().X)).First();
        _faces.GlobalPosition = anchor + Vector2.Right * ((reserve.X - _faces.Size.X) / 2);
    }

    private void RestoreNative()
    {
        var set = _native;
        _native = null;
        if (!IsInstanceValid(set) || set.IsQueuedForDeletion()) return;
        set.Position = _nativePosition;
        set.Scale = _nativeScale;
        // SetAlignmentForRelic writes global child coordinates. If it ran while
        // shifted, undoing just our parent offset would displace the surviving tips.
        if (_textPosition != set.GetNodeOrNull<Control>("textHoverTipContainer")?.Position &&
            set.IsVisibleInTree() && IsInstanceValid(_holder) && _holder.IsInsideTree() &&
            IsInstanceValid(_holder.Relic) && IsInstanceValid(NGame.Instance))
            set.SetAlignmentForRelic(_holder.Relic);
    }

    // The native set can arrive or be replaced after focus. Keep its own flow,
    // extra explanations and card tips together, independent of vote updates.
    private Rect2 NativeBounds()
    {
        if (!IsInstanceValid(_native) || _native.IsQueuedForDeletion() || !_native.IsVisibleInTree())
        {
            RestoreNative();
            var layer = GetParent();
            for (int i = layer.GetChildCount() - 1; i >= 0; i--)
                if (layer.GetChild(i) is NHoverTipSet set && !set.IsQueuedForDeletion() && set.IsVisibleInTree() &&
                    ReferenceEquals(PredictorOperationCapture.ReadNullable(set, "_owner"), _holder))
                {
                    _native = set;
                    _nativePosition = set.Position;
                    _nativeScale = set.Scale;
                    _textPosition = set.GetNodeOrNull<Control>("textHoverTipContainer")?.Position;
                    break;
                }
        }
        Rect2 bounds = default;
        if (_native == null) return bounds;
        for (int i = 0; i < _native.GetChildCount(); i++)
        {
            if (_native.GetChild(i) is not Control { Visible: true } part || part.IsQueuedForDeletion()) continue;
            Include(part.GetRect());
            if (part is not VFlowContainer flow) continue;
            // A second column or a late explanation can extend past the flow's own rect.
            for (int j = 0; j < flow.GetChildCount(); j++)
                if (flow.GetChild(j) is Control { Visible: true } child && !child.IsQueuedForDeletion())
                    Include(flow.GetTransform() * child.GetRect());
        }
        return bounds;

        void Include(Rect2 rect)
        {
            if (rect.HasArea()) bounds = bounds.HasArea() ? bounds.Merge(rect) : rect;
        }
    }

    private void PositionContest()
    {
        var native = NativeBounds();
        var area = GetViewportRect().Grow(-12);
        var holder = _holder.GetGlobalRect();
        var row = holder;
        var parent = _holder.GetParent();
        for (int i = 0; i < parent.GetChildCount(); i++)
            if (parent.GetChild(i) is NTreasureRoomRelicHolder other && other.IsVisibleInTree())
                row = row.Merge(other.GetGlobalRect());
        row = row.Grow(12);

        // Reserve both vote rows even during "updating". Prefer a whole side
        // of the row. For long tips protect the focused relic before its peers.
        _reserve = _reserve.Max(Size);
        float titleScale = Math.Min(1, area.Size.X / _reserve.X);
        Scale = Vector2.One * titleScale;
        var faces = _faces?.Size ?? Vector2.Zero;
        var text = native.Size * _nativeScale;
        float gap = faces.X > 0 && text.X > 0 ? 12 : 0;
        var body = new Vector2(text.X + gap + faces.X, Math.Max(text.Y, faces.Y));
        float header = _reserve.Y * titleScale + 8;
        var slot = area;
        float scale = 0;
        TrySlot(new(area.Position.X, row.End.Y, area.Size.X, area.End.Y - row.End.Y));
        TrySlot(new(area.Position.X, area.Position.Y, area.Size.X, row.Position.Y - area.Position.Y));
        TrySides(row);
        if (scale < .75f) TrySides(holder.Grow(12));
        if (scale < .75f) TrySlot(area);

        void TrySides(Rect2 avoid)
        {
            TrySlot(new(area.Position.X, area.Position.Y, avoid.Position.X - area.Position.X, area.Size.Y));
            TrySlot(new(avoid.End.X, area.Position.Y, area.End.X - avoid.End.X, area.Size.Y));
        }

        void TrySlot(Rect2 space)
        {
            if (space.Size.X < Math.Min(_reserve.X, area.Size.X) || space.Size.Y < header) return;
            float fit = Math.Min(1, Math.Min(space.Size.X / Math.Max(1, body.X),
                (space.Size.Y - header) / Math.Max(1, body.Y)));
            if (fit > scale) { scale = fit; slot = space; }
        }

        var size = new Vector2(Math.Max(_reserve.X * titleScale, body.X * scale), header + body.Y * scale);
        var origin = (holder.GetCenter() - size / 2).Clamp(slot.Position, (slot.End - size).Max(slot.Position));
        float center = origin.X + size.X / 2;
        GlobalPosition = new(center - Size.X * titleScale / 2, origin.Y);
        var start = new Vector2(center - body.X * scale / 2, origin.Y + Size.Y * titleScale + 8);
        if (_native != null && native.HasArea())
        {
            _native.Scale = _nativeScale * scale;
            _native.GlobalPosition += start - (_native.GetGlobalTransform() * native).Position;
        }
        if (_faces != null)
        {
            _faces.Scale = Vector2.One * scale;
            _faces.GlobalPosition = start + Vector2.Right * ((text.X + gap) * scale);
        }
    }
}
