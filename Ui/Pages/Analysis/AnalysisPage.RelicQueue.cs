using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Theme;

using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    // Each report owns its rows. Filtering changes visibility, never bag positions.
    private sealed partial class RelicQueueResults : VBoxContainer
    {
        private const int MaxColumns = 4;
        private const int TileHeight = 48;

        // A slot is stable across filtering even when its content is built later.
        private sealed class Tile(Lane lane, Control slot, RelicSequenceEntryViewModel entry)
        {
            internal readonly Lane Lane = lane;
            internal readonly Control Slot = slot;
            internal readonly RelicSequenceEntryViewModel Entry = entry;
            internal Control? Face;
            internal bool Interactive;
            internal bool Bound;
        }

        private sealed record Lane(Control Panel, HBoxContainer Heading, Label Title, Label Count,
            string Source, RelicSequenceLaneViewModel Model, List<Tile> Tiles)
        {
            public void Filter(RelicQueueResults queue, string query)
            {
                int matches = 0;
                foreach (var tile in Tiles)
                {
                    bool show = tile.Entry.RelicDisplay.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase);
                    tile.Slot.Visible = show;
                    if (show) matches++;
                    queue.SetActionable(tile, show && query.Length > 0);
                }
                Count.Text = query.Length == 0 ? Tiles.Count.ToString() : $"{matches} / {Tiles.Count}";
                Panel.Visible = query.Length == 0 || matches > 0;
            }
        }

        private readonly AnalysisPage _page;
        private readonly List<(Control Group, Lane[] Lanes)> _groups = [];
        private readonly List<Tile> _pending = [];
        private readonly LineEdit _search;
        private readonly RolltheSpire2.Ui.Components.WorkbenchHint _locateHint;
        private Tile? _pressed;
        private (Tile Hit, Button Back, int Scroll)? _location;
        private int _revision;
        private Label _empty = null!;
        private bool _refreshQueued;
        private MainPanelFontPreparation? _glyphs;

        internal RelicQueueResults(AnalysisPage page, LineEdit search, RolltheSpire2.Ui.Components.WorkbenchHint locateHint)
        {
            _page = page;
            _search = search;
            _locateHint = locateHint;
            Name = "RelicQueueResults";
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            AddThemeConstantOverride("separation", 14);
            SortChildren += QueueRefresh;
            VisibilityChanged += () =>
            {
                if (!IsVisibleInTree())
                {
                    _pressed = null;
                    _revision++;
                    if (_location is not null) Filter(_page._relicQuery);
                }
                bool active = IsVisibleInTree() && _pending.Count > 0;
                SetProcess(active && string.IsNullOrWhiteSpace(_page._relicQuery));
                if (active) QueueRefresh();
            };
        }

        public override void _EnterTree() => _page._reportScroll.GetVScrollBar().ValueChanged += OnScroll;

        public override void _ExitTree()
        {
            _page._reportScroll.GetVScrollBar().ValueChanged -= OnScroll;
            StopPreparation();
        }

        internal void Populate()
        {
            var previous = _location;
            _location = null;
            StopPreparation();
            _groups.Clear();
            _pending.Clear();
            WClear(this);
            var model = _page._viewModel!;
            AddGroup("predictor.player_relic_bag", _page.PlayerRelicLanes().Where(l => l.Kind != RelicSequenceKind.Shop));
            if (_page.LastRequest?.PlayersCount == 1)
                AddGroup("predictor.chest_shared_bag", model.TreasureRoomRelicSequenceDomain.Items);
            AddGroup("predictor.shops", model.RelicSequenceDomain.Items.Where(l => l.Kind == RelicSequenceKind.Shop));
            _empty = _page.WNote("");
            AddChild(_empty);
            Filter(_page._relicQuery);
            // Switching between names and icons rebuilds cells in the same report.
            // Do not carry a position to another report, bag or relic.
            if (previous is not { } selected) return;
            var prior = selected.Hit;
            var lane = _groups.SelectMany(g => g.Lanes).FirstOrDefault(l =>
                l.Source == prior.Lane.Source && l.Model.Kind == prior.Lane.Model.Kind);
            var tile = lane?.Tiles.FirstOrDefault(t => t.Entry.Position == prior.Entry.Position &&
                t.Entry.RelicDisplay.ModelKey == prior.Entry.RelicDisplay.ModelKey);
            if (tile is not null) Locate(tile, selected.Scroll);
            else _search.Text = _page._relicQuery;
        }

        private void AddGroup(string title, IEnumerable<RelicSequenceLaneViewModel> lanes)
        {
            var group = WColumn();
            _page.WTitle(group, title);
            AddChild(group);
            _groups.Add((group, lanes.Select(lane => AddLane(group, title, lane)).ToArray()));
        }

        private Lane AddLane(VBoxContainer group, string source, RelicSequenceLaneViewModel lane)
        {
            var section = _page.WCard(group, "");
            var heading = new HBoxContainer();
            section.AddChild(heading);
            var rarity = _page.WLabel(lane.Title, true, 17);
            rarity.Modulate = _page.WRelicRarityColor(lane.Kind);
            heading.AddChild(rarity);
            var count = _page._palette.Label("", 14, true);
            heading.AddChild(count);
            Container items;
            if (_page._relicNames)
            {
                items = WResponsiveGrid(section, "RelicQueueItems", 240, MaxColumns);
                items.SortChildren += QueueRefresh;
            }
            else
            {
                items = new HFlowContainer { Name = "RelicQueueItems", SizeFlagsHorizontal = SizeFlags.ExpandFill };
                items.AddThemeConstantOverride("h_separation", 6);
                items.AddThemeConstantOverride("v_separation", 6);
                section.AddChild(items);
            }
            var result = new Lane(section.GetParent<Control>(), heading, rarity, count, source, lane, []);
            foreach (var entry in lane.FullEntries.OrderBy(e => e.Position))
            {
                Control slot = _page._relicNames ? ReserveTile(entry) : _page.WSequenceIcon(entry);
                var tile = new Tile(result, slot, entry);
                items.AddChild(slot);
                result.Tiles.Add(tile);
                if (_page._relicNames) _pending.Add(tile);
                else tile.Face = slot;
            }
            if (lane.IssueCode == "MissingModernRelicShopEligibilityAuthority")
                section.AddChild(_page.WNote(_page.Text("predictor.analysis.shop_eligibility")));
            else if (result.Tiles.Count == 0)
                section.AddChild(_page.WNote(_page.Text(lane.Precision == PredictionPrecision.Exact
                    ? "predictor.analysis.bag_empty" : "predictor.unavailable")));
            return result;
        }

        internal void Filter(string value)
        {
            _revision++;
            _pressed = null;
            if (_location is { } selected)
            {
                _location = null;
                var lane = selected.Hit.Lane;
                lane.Heading.RemoveChild(selected.Back);
                selected.Back.QueueFree();
                lane.Title.Text = lane.Model.Title;
                Mark(selected.Hit, false);
                if (_search.Text != value) _search.Text = value;
            }
            string query = value.Trim();
            bool any = false;
            foreach (var (group, lanes) in _groups)
            {
                foreach (var lane in lanes) lane.Filter(this, query);
                group.Visible = lanes.Any(lane => lane.Panel.Visible);
                any |= group.Visible;
            }
            _locateHint.SetRelevant(any && query.Length > 0);
            _empty.Visible = !any;
            if (!any) _empty.Text = _page.Text(query.Length == 0 ? "predictor.unavailable" : "predictor.design.no_matches");
            QueueRefresh();
            SetProcess(query.Length == 0 && _pending.Count > 0 && IsVisibleInTree());
        }

        private void SetActionable(Tile tile, bool enabled)
        {
            // Avoid creating input handlers or touching native controls for hundreds
            // of entries the player never selects or searches for.
            if (tile.Interactive == enabled || tile.Face is not { } face) return;
            tile.Interactive = enabled;
            face.MouseDefaultCursorShape = enabled ? CursorShape.PointingHand : CursorShape.Arrow;
            face.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
            if (tile.Bound) return;
            tile.Bound = true;
            face.GuiInput += input => OnTileInput(tile, input);
        }

        private void OnTileInput(Tile tile, InputEvent input)
        {
            if (!tile.Interactive || tile.Face is not { } face) return;
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
            {
                if (mouse.Pressed) { _pressed = tile; return; }
                bool activate = _pressed == tile && new Rect2(Vector2.Zero, face.Size).HasPoint(mouse.Position);
                _pressed = null;
                if (!activate) return;
            }
            else if (!input.IsActionPressed("ui_accept")) return;
            face.AcceptEvent();
            UiTooltip.Dismiss(face);
            if (_location is null) Locate(tile, _page._reportScroll.ScrollVertical);
            else ReturnToMatches();
            // Expanding disables the other hits. Keep keyboard activation on this occurrence.
            if (input is not InputEventMouseButton) face.GrabFocus();
        }

        private void Locate(Tile tile, int scroll)
        {
            // Expand the existing controls. The clicked occurrence, not its name or
            // relic ID, identifies both the bag and its original position.
            var lane = tile.Lane;
            Filter("");
            _search.Text = "";
            var back = _page.WAction("predictor.design.relic_return");
            back.Name = "RelicQueueReturn";
            back.Pressed += ReturnToMatches;
            lane.Heading.AddChild(back);
            lane.Title.Text = $"{_page.Text(lane.Source)} · {lane.Model.Title}    {tile.Entry.Position:D2} · {tile.Entry.RelicDisplay.DisplayName}";
            _location = (tile, back, scroll);
            if (tile.Face is null) Fill(_pending.IndexOf(tile));
            Mark(tile, true);
            SetActionable(tile, true);
            Reveal(tile, null);
        }

        private void ReturnToMatches()
        {
            if (_location is not { } selected) return;
            Filter(_page._relicQuery);
            Reveal(selected.Hit, selected.Scroll);
        }

        private void Mark(Tile tile, bool active)
        {
            var box = (StyleBoxFlat)tile.Face!.GetThemeStylebox("panel");
            box.BorderColor = _page._palette.Color(active ? _page._palette.Selected : _page._palette.Line);
            box.SetBorderWidthAll(active ? 2 : 0);
        }

        private async void Reveal(Tile tile, int? restore)
        {
            var tree = GetTree();
            int revision = _revision;
            // The grid and its parent scroll range are updated in separate layout passes.
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || revision != _revision || !IsVisibleInTree()) return;
            var scroll = _page._reportScroll;
            var toScroll = scroll.GetGlobalTransform().AffineInverse();
            float Top(Control control) => (toScroll * control.GetGlobalTransform()).Origin.Y + scroll.ScrollVertical;
            float top = Top(tile.Slot);
            float bottom = top + tile.Slot.Size.Y;
            float height = scroll.Size.Y;
            // Keep the bag heading and the return action visible whenever they fit.
            float desired = restore ?? Math.Max(Top(tile.Lane.Panel) - 8, bottom + TileHeight - height);
            // A result can be clicked when it is only partly in view. Preserve that
            // exact scroll position unless switching display modes moved it offscreen.
            scroll.ScrollVertical = restore is int offset && top < offset + height && bottom > offset
                ? offset
                : Mathf.RoundToInt(Math.Clamp(desired, Math.Min(top, bottom - height), top));
            QueueRefresh();
        }

        // Reserve the normal 40px row plus the tile's vertical padding before the
        // first draw, so the scrollbar can reach even a never-visited last item.
        private Control ReserveTile(RelicSequenceEntryViewModel entry)
        {
            var slot = new MarginContainer
            {
                CustomMinimumSize = new Vector2(0, TileHeight),
                AccessibilityName = $"{entry.Position:D2} · {entry.RelicDisplay.DisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore
            };
            return slot;
        }

        private void OnScroll(double value)
        {
            if (IsVisibleInTree()) QueueRefresh();
        }

        private void QueueRefresh()
        {
            if (_pending.Count == 0 || _refreshQueued) return;
            _refreshQueued = true;
            // ValueChanged precedes the scroll container's content translation.
            Callable.From(FillVisibleRows).CallDeferred();
        }

        private void FillVisibleRows()
        {
            _refreshQueued = false;
            if (!IsInsideTree() || !IsVisibleInTree()) return;
            var viewport = _page._reportScroll.GetGlobalRect().Grow(TileHeight);
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var slot = _pending[i].Slot;
                if (slot.IsVisibleInTree() && viewport.Intersects(slot.GetGlobalRect())) Fill(i);
            }
        }

        private void Fill(int index)
        {
            var tile = _pending[index];
            _pending.RemoveAt(index);
            tile.Face = _page.WRelicPreviewTile(tile.Entry);
            tile.Slot.AddChild(tile.Face);
            SetActionable(tile, tile.Slot.Visible && _location is null && !string.IsNullOrWhiteSpace(_page._relicQuery));
        }

        // Prepare offscreen names while the player reads. A cold Chinese glyph
        // can take several milliseconds, so warm the font before building rows.
        public override void _Process(double delta)
        {
            if (!IsVisibleInTree()) return;
            if (_pending.Count == 0) { StopPreparation(); return; }
            if (_glyphs?.IsCompleted == true)
            {
                // Limit layout work to one row per frame. Jumps and searches
                // still fill the entire viewport immediately in FillVisibleRows.
                for (int i = 0; i < MaxColumns && _pending.Count > 0; i++) Fill(0);
                return;
            }
            try
            {
                _glyphs ??= new MainPanelFontPreparation(_pending.Select(item =>
                    (MainPanelTheme.Regular, item.Entry.RelicDisplay.DisplayName)));
                _glyphs.Advance(TimeSpan.FromMilliseconds(5));
            }
            catch (Exception ex)
            {
                StopPreparation();
                RuntimeLog.Warn("relicQueueFontPreparationFailed=true;detail=" + ex);
            }
        }

        private void StopPreparation()
        {
            SetProcess(false);
            _glyphs?.Dispose();
            _glyphs = null;
        }
    }
}
