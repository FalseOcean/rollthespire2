using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunOperations;

internal enum NextRoomSlot { Monster, Elite, Unknown, Chest, Shop }

internal sealed partial class NextRoomBar : Control
{
    private const string NodeName = "Rt2NextRooms";
    private const float FullWidth = 320;
    private static readonly string[] Assets = ["monster", "elite", "unknown", "chest", "shop"];
    private readonly Texture2D[] _icons = new Texture2D[5];
    private readonly Control[] _hits = new Control[5];
    private Control _left = null!, _right = null!;
    private Control? _overlappingSave;
    private EncounterPortraitProvider _portraits = null!;
    private NextRoomForecast _forecast = null!;
    private string _language = "";
    private NextRoomSlot? _hovered;
    private Control? _tip;
    private Task<Texture2D?>? _portrait;
    private Task? _pendingTip;
    private Task? _eliteDrops;
    private bool _eliteDrawn;
    private bool _warmed;
    private NextRoomTables? _warmTables;
    private MainPanelFontPreparation? _glyphs;
    private ModelKey? _portraitKey;
    private bool _portraitReady;
    private float _step;
    private double _delay;
    private string? _lastError;

    internal static void EnsureAttached(NTopBar bar, IRunState state, string version)
    {
        if (state is not RunState run || LocalContext.GetMe(run) is not { } player ||
            bar.GetNodeOrNull<NextRoomBar>(NodeName) != null) return;
        var strip = new NextRoomBar
        {
            Name = NodeName, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            _left = bar.GetNodeOrNull<Control>("LeftAlignedStuff") ?? bar.GetNode<Control>("%BossIcon").GetParent<Control>(),
            _right = bar.GetNodeOrNull<Control>("RightAlignedStuff") ?? bar.GetNode<Control>("%Map").GetParent<Control>(),
            _forecast = new(run, player, version),
            _language = UiLanguagePreferences.LanguageCode
        };
        bar.AddChild(strip);
    }

    public override void _Ready()
    {
        _portraits = new EncounterPortraitProvider { SingleMonster = true };
        AddChild(_portraits);
        foreach (var slot in Enum.GetValues<NextRoomSlot>())
        {
            int i = (int)slot;
            var atlas = GD.Load<AtlasTexture>($"res://images/atlases/ui_atlas.sprites/map/icons/map_{Assets[i]}.tres");
            _icons[i] = new AtlasTexture { Atlas = atlas.Atlas, Region = atlas.Region, FilterClip = true };
            var hit = _hits[i] = new Control { Name = slot.ToString(), MouseFilter = MouseFilterEnum.Pass };
            hit.MouseEntered += () => { _hovered = slot; UpdateTip(); };
            hit.MouseExited += () => { if (_hovered == slot) Leave(); };
            AddChild(hit);
        }
    }

    public override void _Process(double delta)
    {
        try
        {
            if (_overlappingSave != null && GodotObject.IsInstanceValid(_overlappingSave))
                FadeOwnIcons();
            if (!_portraitReady && _portrait is { IsCompleted: true }) { _portraitReady = true; QueueRedraw(); }
            if (!_eliteDrawn && _eliteDrops is { IsCompleted: true } drops)
            {
                _eliteDrawn = true;
                if (drops.Exception is { } error) Report(error.GetBaseException());
                QueueRedraw();
            }
            if (_pendingTip is { IsCompleted: true }) UpdateTip();
            if (_warmTables != null || _glyphs != null) PrepareText();
            _delay -= delta;
            if (_delay > 0 && !(Visible && (_forecast.TreasureReady || _forecast.UnknownReady || _forecast.CombatPhaseChanged))) return;
            _delay = .25;
            if (!_left.IsVisibleInTree() || !_right.IsVisibleInTree() ||
                !InRunFeaturePreferences.OperationPredictionEnabled ||
                InRunFeaturePreferences.GetOperationMode("extra:next-rooms") == OperationPredictionMode.Off ||
                !LayoutStrip())
            {
                if (Visible) { Hide(); Leave(); }
                return;
            }
            bool language = _language != UiLanguagePreferences.LanguageCode;
            if (language) _language = UiLanguagePreferences.LanguageCode;
            if (RefreshForecast() || !Visible || language)
            {
                Show();
                if (_hovered != null) UpdateTip();
                QueueRedraw();
            }
            else if (_eliteDrops == null && _forecast.Elite != null && !_forecast.Combat.Waiting)
            {
                // Let rapidly changing combat facts settle before capturing a
                // new table. Only the first warm-up also opens the other jobs.
                try
                {
                    var tables = _forecast.Details();
                    _eliteDrops = tables.Elite;
                    if (!_warmed && !_forecast.IsBlitz) { _warmed = true; _warmTables = tables; }
                }
                catch (Exception ex) { _eliteDrops = Task.CompletedTask; Report(ex); }
            }
        }
        catch (Exception ex) { Hide(); Leave(); Report(ex); }
    }

    // The first Chinese shop can otherwise render dozens of new MSDF
    // glyphs inside one mouse event. Use the same bounded work as the map.
    private void PrepareText()
    {
        try
        {
            if (_warmTables is { } tables)
            {
                if (!tables.Shop.IsCompleted || !tables.Monster.IsCompleted || !tables.Elite.IsCompleted) return;
                _warmTables = null;
                _glyphs = new MainPanelFontPreparation(NextRoomTip.InitialNames(_forecast, tables));
            }
            if (_glyphs?.Advance(TimeSpan.FromMilliseconds(2)) == false) return;
        }
        catch (Exception ex) { RuntimeLog.WarnException("nextRoomFontPreparationFailed=true", ex); }
        _glyphs?.Dispose();
        _glyphs = null;
    }

    public override void _ExitTree()
    {
        _glyphs?.Dispose();
        _glyphs = null;
        _warmTables = null;
    }

    private bool RefreshForecast()
    {
        bool changed = _forecast.Refresh(Report);
        if (changed) { _eliteDrops = null; _eliteDrawn = false; }
        if (_portraitKey == _forecast.Elite) return changed;
        _portraitKey = _forecast.Elite;
        _portraitReady = false;
        _portrait = _portraitKey is { } encounter ? _portraits.Get(encounter) : null;
        return true;
    }

    private bool LayoutStrip()
    {
        // Read native container edges in top-bar coordinates. Potion extensions,
        // the timer, modifier icons and the deck button keep their own hit areas.
        var inverse = GetParent<Control>().GetGlobalTransform().AffineInverse();
        // The HBoxes themselves overlap even with an empty belt. Only their
        // visible contents occupy pixels. SaveIndicator fades without hiding.
        float left = 0, right = GetParent<Control>().Size.X;
        foreach (var child in _left.GetChildren().OfType<Control>())
        {
            if (!child.Visible || child.Modulate.A <= .01f) continue;
            if (child.Name == "BlitzMap")
            {
                if (_forecast.IsBlitz)
                    foreach (var point in child.GetChildren().OfType<Control>().Where(c => c.Visible))
                        left = Math.Max(left, (inverse * point.GetGlobalRect()).End.X);
                continue;
            }
            left = Math.Max(left, (inverse * child.GetGlobalRect()).End.X);
        }
        Control? save = null;
        foreach (var child in _right.GetChildren().OfType<Control>())
        {
            if (!child.Visible || child.Name == "Padding") continue;
            if (child.Name == "SaveIndicator") { save = child; continue; }
            if (child.Modulate.A > .01f) right = Math.Min(right, (inverse * child.GetGlobalRect()).Position.X);
        }
        left += 8;
        right -= 12;
        const float minimumWidth = 145;
        _overlappingSave = null;
        if (save != null)
        {
            float start = (inverse * save.GetGlobalRect()).Position.X - 12;
            if (start - left >= minimumWidth) right = Math.Min(right, start);
            else if (start < right) _overlappingSave = save;
        }
        float width = Math.Min(FullWidth, right - left);
        if (width < minimumWidth) return false;
        Position = new(Mathf.Round(right - width - Math.Min(22, (right - left - width) / 2)), 0);
        FadeOwnIcons();
        if (Size.X != width)
        {
            Size = new(width, 76);
            _step = width / _hits.Length;
            for (int i = 0; i < _hits.Length; i++)
            {
                _hits[i].Position = new(i * _step, 7);
                _hits[i].Size = new(_step, 62);
            }
            QueueRedraw();
        }
        if (_tip != null) PositionTip();
        return true;
    }

    // At extreme belt widths the native save text needs the same pixels.
    // Read its opacity only. SelfModulate affects our drawing, never the
    // game's indicator, the stationary hit regions or the open tooltip.
    private void FadeOwnIcons()
    {
        float alpha = 1 - (_overlappingSave?.Modulate.A ?? 0);
        if (SelfModulate.A != alpha) SelfModulate = new Color(1, 1, 1, alpha);
    }

    private void Leave()
    {
        _hovered = null;
        ClearTip();
        QueueRedraw();
    }

    private void ClearTip()
    {
        _pendingTip = null;
        if (_tip == null) return;
        _tip.Hide();
        RemoveChild(_tip);
        _tip.QueueFree();
        _tip = null;
    }

    private void Report(Exception ex)
    {
        if (_lastError == ex.ToString()) return;
        _lastError = ex.ToString();
        RuntimeLog.Fault("operationPredictionFailed=true;stage=nextRooms", ex);
    }

    private void UpdateTip()
    {
        if (_hovered is not { } slot) return;
        ClearTip();
        QueueRedraw();
        try
        {
            RefreshForecast();
            _tip = NextRoomTip.Create(slot, _icons, _forecast, Report, task => _pendingTip = task);
            AddChild(_tip);
            _tip.ResetSize();
            PositionTip();
        }
        catch (Exception ex) { Report(ex); }
    }

    private void PositionTip()
    {
        if (_tip == null || _hovered == null) return;
        var rect = GetGlobalTransformWithCanvas().AffineInverse() * GetViewportRect();
        float scale = Math.Min(1, Math.Min((rect.Size.X - 16) / Math.Max(1, _tip.Size.X),
            (rect.End.Y - 94) / Math.Max(1, _tip.Size.Y)));
        _tip.Scale = Vector2.One * scale;
        float w = _tip.Size.X * scale;
        float x = ((int)_hovered + .5f) * _step - w / 2;
        _tip.Position = new(Mathf.Round(Mathf.Clamp(x, rect.Position.X + 8, rect.End.X - w - 8)), 83);
    }

    public override void _Draw()
    {
        if (_step <= 0) return;
        float scale = Size.X / FullWidth;
        const float y = 38;
        for (int i = 0; i < _icons.Length; i++)
        {
            float x = (i + .5f) * _step;
            bool hot = _hovered == (NextRoomSlot)i;
            float shade = hot ? 1.56f : 1.23f;
            float badgeScale = Math.Min(Math.Max(scale, .7f), _step / 59);
            // Keep both elite badges inside their slot even on a wide belt.
            float inset = Math.Min(17 * scale, _step / 2 - 14 * badgeScale);
            var size = new Vector2(i is 1 or 3 ? 51 : 44, 45) * scale * (hot ? 1.10f : 1);
            DrawTextureRect(_icons[i], Fit(_icons[i], new(x, y), size), false, new Color(shade, shade, shade));
            if (i == 1 && _portraitKey is { } encounter)
            {
                var origin = new Vector2(x - inset, y + 15 * badgeScale);
                if (_forecast.EliteRelic is { } relic)
                    DrawItem(relic, new(x + inset, origin.Y), badgeScale);
                if (_portrait is { IsCompletedSuccessfully: true, Result: { } face })
                {
                    var box = Fit(face, origin, Vector2.One * (30 * badgeScale));
                    foreach (var offset in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
                        DrawTextureRect(face, new Rect2(box.Position + offset * 1.5f, box.Size), false, new Color(.04f,.06f,.09f));
                    DrawTextureRect(face, box, false, new Color(1.25f, 1.25f, 1.25f));
                }
                else if (_portraitReady)
                {
                    string label = NextRoomTip.EncounterName(encounter);
                    if (label.Length == 0) continue;
                    string glyph = System.Globalization.StringInfo.GetNextTextElement(label);
                    var font = MainPanelTheme.Medium;
                    int fontSize = (int)(24 * badgeScale);
                    var pos = origin + new Vector2(-font.GetStringSize(glyph, fontSize: fontSize).X / 2, fontSize * .35f);
                    DrawStringOutline(font, pos, glyph, fontSize: fontSize, size: 5, modulate: new Color("111e2b"));
                    DrawString(font, pos, glyph, fontSize: fontSize, modulate: new Color("f7d794"));
                }
            }
            else if (i == (int)NextRoomSlot.Unknown && _forecast.BlockedShop == null &&
                _forecast.UnknownRooms.FirstOrDefault() is { } next)
            {
                var center = new Vector2(x - inset, y + 15 * badgeScale);
                if (next.Step.Room != UnknownRoomCategory.Event)
                {
                    var icon = _icons[(int)NextRoomTip.Slot(next.Step.Room)];
                    DrawTextureRect(icon, Fit(icon, center, Vector2.One * 28 * badgeScale), false, new Color(1.55f, 1.55f, 1.55f));
                }
                else if (next.Item is { } item) DrawItem(item, center, badgeScale);
            }
            else if (i is 3 or 4 && (i == 3 ? _forecast.Treasure.FirstOrDefault() : _forecast.ShopRelic) is { IsValid: true } key)
                DrawItem(key, new(x - inset, y + 15 * badgeScale), badgeScale);
        }
    }

    private void DrawItem(ModelKey key, Vector2 center, float scale)
    {
        try { DrawItemIcon(key, center, scale); }
        catch (Exception ex) { Report(ex); }
    }

    private void DrawItemIcon(ModelKey key, Vector2 center, float scale)
    {
        if (key.Category == "POTION")
        {
            var image = ModelDb.GetById<PotionModel>(new(key.Category, key.Entry)).Image;
            DrawTextureRect(image, Fit(image, center, Vector2.One * 30 * scale), false);
            return;
        }
        var relic = ModelDb.GetById<RelicModel>(new(key.Category, key.Entry));
        var box = Fit(relic.Icon, center, Vector2.One * 27 * scale);
        if (relic.IconOutline is { } outline)
            DrawTextureRect(outline, box, false, new Color(.07f,.11f,.14f));
        DrawTextureRect(relic.Icon, box, false);
    }

    private static Rect2 Fit(Texture2D texture, Vector2 center, Vector2 limit)
    {
        var size = texture.GetSize();
        size *= Math.Min(limit.X / size.X, limit.Y / size.Y);
        return new(center - size / 2, size);
    }
}
