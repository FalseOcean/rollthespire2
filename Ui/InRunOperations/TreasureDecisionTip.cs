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
    private Vector2? _anchor;
    private Vector2 _pivot;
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

    private void Invalidate()
    {
        Hide();
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
        _task = null;
        _dirty = true;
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
            PositionPanel();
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
        Invalidate();
        ClearFaces();
        Name = "RetiredTreasureDecision" + GetInstanceId();
        QueueFree();
    }

    public override void _ExitTree()
    {
        ClearFaces();
        if (_active == this)
        {
            _active = null;
            _sync.VotesChanged -= Invalidate;
            Invalidate();
        }
    }

    // Capture only allocation inputs. GetPlayerVote includes the local vote
    // awaiting acknowledgement, which must dismiss the prediction immediately.
    private TreasureDecision? Capture(RunState run, IReadOnlyList<RelicModel> offers)
    {
        var me = LocalContext.GetMe(run);
        if (me == null || offers.Count != run.Players.Count) return null;
        int self = run.GetPlayerSlotIndex(me);
        var votes = new int[offers.Count];
        for (int i = 0; i < votes.Length; i++)
        {
            var vote = _sync.GetPlayerVote(run.Players[i]);
            if (vote.voteReceived && (i == self || vote.index == null)) return null;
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
                _holder.Relic.Model != offers[_holder.Index] || LocalContext.GetMe(run) is not { } me ||
                _sync.GetPlayerVote(me).voteReceived)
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
                if (Capture(run,offers) is not { } captured) return;
                _input = captured;
                _cancel = new();
                var token = _cancel.Token;
                _task = Task.Run(() => captured.Outcomes(token), token);
            }
            if (_task is not { IsCompleted: true } task) return;
            _task = null;
            int mask = task.GetAwaiter().GetResult();
            if (Capture(run,offers) is not { } fresh) return;
            if (fresh.Cursor != _input!.Cursor || fresh.Target != _input.Target || fresh.Self != _input.Self ||
                !fresh.Votes.SequenceEqual(_input.Votes) || !fresh.Keys.SequenceEqual(_input.Keys))
            { Invalidate(); return; }
            // No possible fight. Keep listening for a changed ballot.
            if (mask != 0) Present(mask, offers);
        }
        catch (Exception ex)
        {
            Close();
            RuntimeLog.Fault("operationUiFailed=true;stage=chestDecision", ex);
        }
    }

    private void Present(int mask, IReadOnlyList<RelicModel> offers)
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
        bool canWin = (mask & target) != 0;
        bool sure = mask == target;
        AddLabel(first,T(sure ? "win" : canWin ? "open" : "loss"),23,
            new Color(sure ? "9aefac" : canWin ? "f3d38a" : "ff998d"));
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
        PositionPanel();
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

    private void PositionPanel()
    {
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
        // Keep the same origin across votes. Leave space for the longest row
        // so a newly certain result cannot push the explanation across the relics.
        var reserve = Size.Max(new Vector2(470,108));
        if (_faces != null)
        {
            float header = _contest ? reserve.Y + 10 : 0;
            reserve = new(Math.Max(reserve.X, _faces.Size.X), header + _faces.Size.Y);
            float y = holder.GetCenter().Y - reserve.Y / 2;
            var sides = new[] { tip.Position.X - reserve.X - 12, tip.End.X + 12,
                occupied.Min(r => r.Position.X) - reserve.X - 8, occupied.Max(r => r.End.X) + 8,
                area.Position.X, area.End.X - reserve.X };
            var slots = sides.Select(left => new Vector2(left, y).Clamp(area.Position, area.End - reserve));
            if (_anchor == null || !Fits(_anchor.Value))
                _anchor = slots.OrderBy(p => occupied.Count(r => r.Intersects(new Rect2(p, reserve))))
                    .ThenBy(p => Math.Abs(p.X + reserve.X / 2 - holder.GetCenter().X)).First();
            var center = _anchor.Value + new Vector2(reserve.X / 2, header);
            _faces.GlobalPosition = center - new Vector2(_faces.Size.X / 2, 0);
            GlobalPosition = center - new Vector2(Size.X / 2, Size.Y + 10);
            return;
        }
        var x = holder.GetCenter().X - reserve.X/2;
        var choices = new Vector2[] { new(tip.End.X+9,tip.Position.Y), new(tip.Position.X-reserve.X-9,tip.Position.Y),
            new(tip.Position.X,tip.End.Y+9), new(x,holder.Position.Y-reserve.Y-16),
            new(x,occupied.Max(r=>r.End.Y)+10),new(x,occupied.Min(r=>r.Position.Y)-reserve.Y-10) };
        Vector2 Clamp(Vector2 p) => p.Clamp(area.Position,area.End-reserve);
        bool Fits(Vector2 p) => !occupied.Any(r => r.Intersects(new Rect2(p,reserve)));
        if (_anchor == null || !Fits(_anchor.Value))
        {
            int index = Array.FindIndex(choices,p => Fits(Clamp(p)));
            if (index < 0) index = choices.Length-1;
            _anchor = Clamp(choices[index]);
            _pivot = index switch
            {
                1 => Vector2.Right,
                3 or 5 => new Vector2(.5f,1),
                4 => new Vector2(.5f,0),
                _ => Vector2.Zero
            };
        }
        GlobalPosition = _anchor.Value + (reserve - Size) * _pivot;
    }
}
