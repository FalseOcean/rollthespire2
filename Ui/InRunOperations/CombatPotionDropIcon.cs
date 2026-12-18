using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

// Only the painted ghost area participates in mouse hover.
internal sealed partial class CombatPotionDropIcon : Node2D
{
    private const int GhostSpacing = 50;
    private const int SingleGhostWidth = 62;
    private Texture2D? _monsterBadge, _eliteBadge;
    private (Texture2D Bottle, Texture2D[] Badges)[] _groups = [];
    private CombatPotionDrops _drops;
    private RoomType? _roomType;
    private Control _hit = null!;
    private MarginContainer? _tip;
    private double _remaining;
    private string? _lastError;
    private MarginContainer? _margin;
    private int _baseMargin;
    private int _reserved;
    private bool _hadMarginOverride;

    public override void _Ready()
    {
        Visible = false;
        Name = "Rt2CombatPotionDrop";
        _hit = new Control { Name = "DropHover", Position = new(-27, -28), MouseFilter = Control.MouseFilterEnum.Pass };
        AddChild(_hit);
        _hit.MouseEntered += ShowTip;
        _hit.MouseExited += ClearTip;
        _margin = GetParent().GetParent() as MarginContainer;
        if (_margin != null)
        {
            _baseMargin = _margin.GetThemeConstant("margin_left");
            _hadMarginOverride = _margin.HasThemeConstantOverride("margin_left");
        }
    }

    public override void _Process(double delta)
    {
        _remaining -= delta;
        if (_remaining > 0) return;
        _remaining = .25;
        try
        {
            var belt = (NPotionContainer)GetParent();
            if (!belt.IsVisibleInTree() || belt != NRun.Instance?.GlobalUi?.TopBar?.PotionContainer ||
                !InRunFeaturePreferences.OperationPredictionEnabled ||
                InRunFeaturePreferences.GetOperationMode("extra:combat-potion-drop") == OperationPredictionMode.Off ||
                OperationSurfaceHoverCapture.CurrentRun() is not { } run || LocalContext.GetMe(run) is not { } player)
            { ShowMarker(0); return; }

            var room = run.CurrentRoom as CombatRoom;
            if (room != null && (room.IsPreFinished || NMapScreen.Instance?.IsOpen == true && !CombatManager.Instance.IsInProgress))
            {
                // The victory animation and map can precede GenerateForRoomEnd.
                // Switch to the next fight only when our reward set is offered.
                // Active Boss fights still have their own potion preview below.
                if (NextRoomCombat.Read(run, player).Waiting) { ShowMarker(0); return; }
                room = null;
            }
            if (room != null && (room.RoomType is not (RoomType.Monster or RoomType.Elite or RoomType.Boss) ||
                !(CombatManager.Instance.IsInProgress || CombatManager.Instance.IsStarting)))
            { ShowMarker(0); return; }

            var result = CombatPotionDropForecast.Capture(run, player, room);
            _monsterBadge ??= Badge("monster");
            _eliteBadge ??= Badge("elite");
            bool changed = _drops != result || _roomType != room?.RoomType;
            if (changed)
            {
                _drops = result;
                _roomType = room?.RoomType;
                _groups = new[] { (Potion: result.Monster, Badge: _monsterBadge), (Potion: result.Elite, Badge: _eliteBadge),
                        (Potion: result.Boss, Badge: _monsterBadge) }
                    .Where(source => source.Potion != null).GroupBy(source => source.Potion!)
                    .Select(group => (group.Key.Image, group.Select(source => source.Badge).Distinct().ToArray())).ToArray();
                QueueRedraw();
            }
            int extra = Math.Max(0, _groups.Length - 1) * GhostSpacing;
            bool hasBottle = _groups.Length > 0;
            Position = new(hasBottle ? -49 - extra : 0, belt.Size.Y * .5f);
            // With no drop, the native belt's left rim still opens the table without adding a placeholder.
            _hit.Position = new(hasBottle ? -27 : 0, -28);
            _hit.Size = new(hasBottle ? 54 + extra : 12, 54);
            ShowMarker(hasBottle ? SingleGhostWidth + extra : 0, hoverable: true);
            if (changed && _tip != null) ShowTip();
            _lastError = null;
        }
        catch (Exception error)
        {
            ShowMarker(0);
            if (_lastError == error.ToString()) return;
            _lastError = error.ToString();
            RuntimeLog.Fault("operationPredictionFailed=true;stage=combatPotionDrop", error);
        }
    }

    private static Texture2D Badge(string room)
    {
        var texture = GD.Load<AtlasTexture>($"res://images/atlases/ui_atlas.sprites/map/icons/map_{room}.tres");
        return new AtlasTexture { Atlas = texture.Atlas, Region = texture.Region };
    }

    private void ShowMarker(int width, bool hoverable = false)
    {
        if (_margin != null && width != _reserved)
        {
            if (width > 0) _margin.AddThemeConstantOverride("margin_left", _baseMargin + width);
            else if (_hadMarginOverride) _margin.AddThemeConstantOverride("margin_left", _baseMargin);
            else _margin.RemoveThemeConstantOverride("margin_left");
            _reserved = width;
        }
        if (!hoverable) ClearTip();
        Visible = hoverable;
    }

    private void ShowTip()
    {
        ClearTip();
        if (!IsVisibleInTree()) return;
        _tip = CombatPotionDropTip.Create(_drops, _roomType, _monsterBadge!, _eliteBadge!);
        AddChild(_tip);
        _tip.ResetSize();
        var bounds = GetGlobalTransformWithCanvas().AffineInverse() * GetViewportRect();
        float x = Math.Clamp(-27f, bounds.Position.X, Math.Max(bounds.Position.X, bounds.End.X - _tip.Size.X));
        _tip.Position = new(x, 34);
    }

    private void ClearTip()
    {
        if (_tip == null) return;
        _tip.Hide();
        _tip.QueueFree();
        _tip = null;
    }

    public override void _Draw()
    {
        for (int i = 0; i < _groups.Length; i++)
        {
            var (bottle, badges) = _groups[i];
            float x = i * GhostSpacing;
            DrawTextureRect(bottle, new Rect2(x - 27, -28, 54, 54), false, new Color(1, 1, 1, .58f));
            if (_drops.Statue is { } statue)
            {
                var rect = new Rect2(x - 27, 1, 25, 25);
                DrawTextureRect(statue.IconOutline, rect, false, new Color(.1f, .13f, .16f));
                DrawTextureRect(statue.Icon, rect, false);
                continue;
            }
            for (int j = 0; j < badges.Length; j++)
                DrawBadge(badges[j], x - 15 + 22 * j);
        }
    }

    private void DrawBadge(Texture2D texture, float x)
    {
        var size = texture.GetSize();
        size *= Math.Min(24f / size.X, 18f / size.Y);
        DrawTextureRect(texture, new Rect2(new Vector2(x, 13) - size / 2, size), false);
    }

    public override void _ExitTree() => ShowMarker(0);
}
