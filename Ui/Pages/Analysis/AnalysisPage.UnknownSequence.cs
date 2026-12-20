using Godot;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Icons;
using GamePointType = MegaCrit.Sts2.Core.Map.MapPointType;

namespace RolltheSpire2.Ui.Pages.Analysis;

// All seats use one room sequence. The search premise counts only an
// explicitly requested Juzu, including one obtained by a teammate.
internal sealed record UnknownSearchGoal(int Events, int Monsters, bool Juzu, SearchDisposition Verdict)
{
    internal static UnknownSearchGoal? From(SearchQuery query, SearchDisposition verdict)
    {
        int events = UnknownRoomPrefixRequirements.EventCount(query);
        int monsters = UnknownRoomPrefixRequirements.MonsterCount(query);
        if (events is < 0 or > 3 || monsters is < 0 or > 3 || events + monsters == 0) return null;
        return new(events, monsters, ExplicitOpeningRelicFacts.HasDeclaredJuzuForUnknownRooms(query), verdict);
    }
}

internal sealed partial class AnalysisPage
{
    private bool? _unknownJuzuOverride;
    private bool _revealUnknownGoal, _unknownSequenceExpanded;

    // An ordinal belongs to an Act. Shortening a hypothetical route hides its
    // later marks; expanding it restores them without moving them to another Act.
    private string _unknownSequenceSeed = "";
    private readonly HashSet<int>[] _unknownShopMarks = [[], [], []];
    private readonly int?[] _unknownChosenCounts = new int?[3];
    private readonly int?[] _unknownMaximums = new int?[3];
    private VBoxContainer? _unknownSequenceRows;

    private int _previewActCount;
    private bool _inlineUnknownRooms, _showingRoomDetails;

    private void BuildUnknownSequenceCard(int currentAct)
    {
        string seed = LastFacts!.CanonicalSeed;
        if (seed != _unknownSequenceSeed)
        {
            _unknownSequenceSeed = seed;
            _unknownSequenceExpanded = false;
            foreach (var marks in _unknownShopMarks) marks.Clear();
            Array.Clear(_unknownChosenCounts);
        }

        var card = ReportSection("UnknownSequenceCard");
        var header = new HBoxContainer();
        card.AddChild(header);
        var heading = WLabel("", true);
        heading.AutowrapMode = TextServer.AutowrapMode.Off;
        header.AddChild(heading);
        var toggle = WAction("predictor.design.show_all");
        toggle.Name = "UnknownSequenceToggle";
        header.AddChild(toggle);
        var section = WColumn();
        card.AddChild(section);
        if (_liveRunPremises is null && _searchGoals.Unknown is { } goal)
        {
            var criteria = new List<string> { Text(goal.Verdict switch
            {
                SearchDisposition.Match => "predictor.unknown_series.request",
                SearchDisposition.NoMatch => "predictor.unknown_series.rejected",
                _ => "predictor.unknown_series.unverified"
            }) };
            if (goal.Events > 0) criteria.Add(Text("query.event.unknown.option_" + goal.Events));
            if (goal.Monsters > 0) criteria.Add(Text("query.unknown.monster.option_" + goal.Monsters));
            criteria.Add(Text(goal.Juzu ? "predictor.unknown_series.with_juzu" : "predictor.unknown_series.without_juzu"));
            var comparison = WNote(string.Join(" · ", criteria));
            comparison.Name = "UnknownSearchScope";
            section.AddChild(comparison);
        }
        var cursor = UnknownCursor(_liveUnknownRooms?.Act ?? 1, 0);
        if (cursor.DeadlyEvents) card.AddChild(WNote(Text("predictor.unknown_series.deadly")));
        if (cursor.TutorialRemaining > 0) card.AddChild(WNote(Text("predictor.unknown_series.tutorial")));
        var teaching = Teaching("hint.analysis.unknown");
        section.AddChild(teaching);
        var rules = WNote(Text("predictor.unknown_series.premise") + "\n" + Text("predictor.design.map_ordinary"));
        rules.Hide();
        section.AddChild(rules);
        var help = WAction("editor.guide.help");
        header.AddChild(help);
        help.Pressed += () =>
        {
            rules.Visible = !rules.Visible;
            teaching.SetRelevant(!rules.Visible);
            help.Text = Text(rules.Visible ? "editor.guide.hide_help" : "editor.guide.help");
        };
        _juzuToggle = new CheckButton { Name = "UnknownJuzuToggle", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        section.AddChild(_juzuToggle);
        SetJuzuControlState();
        _juzuToggle.Toggled += enabled =>
        {
            if (_liveRunPremises is not null) _liveJuzuPreview = enabled == (_liveJuzu == JuzuStatus.Active) ? null : enabled;
            else if (_searchGoals.Unknown is not null) _unknownJuzuOverride = enabled;
            else _offlineJuzuPreviewSeed = enabled ? LastFacts?.CanonicalSeed : null;
            RefreshUnknownRoomPreview();
        };
        var legend = new HFlowContainer();
        legend.AddThemeConstantOverride("h_separation", 16);
        section.AddChild(legend);
        foreach (var room in Enum.GetValues<UnknownRoomCategory>())
        {
            if (room == UnknownRoomCategory.Elite && !cursor.DeadlyEvents && cursor.Odds?.Elite is not >= 0 &&
                _liveUnknownRooms?.Visited.Any(act => act.Contains(MegaCrit.Sts2.Core.Rooms.RoomType.Elite)) != true)
                continue;
            if (UnknownResultIcon(room) is not { } icon) continue;
            var item = new HBoxContainer();
            legend.AddChild(item);
            item.AddChild(new TextureRect
            {
                Texture = icon, CustomMinimumSize = new(24, 24),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
            });
            item.AddChild(_palette.Label(UnknownRoomName(room), 14, secondary: true));
        }
        var scroll = new ScrollContainer
        {
            Name = "UnknownSequenceScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        // Show only the prefix needed to explain this Act. A switch to details
        // owns a fresh rows node so late results cannot repaint the old layout.
        void Display(bool open)
        {
            help.Visible = section.Visible = open;
            _showingRoomDetails = open;
            _inlineUnknownRooms = currentAct == 1 && !open;
            _previewActCount = open ? 3 : currentAct;
            heading.Text = Text(open ? "predictor.unknown_series.title" : "predictor.unknown_series.preview");
            heading.CustomMinimumSize = new(_inlineUnknownRooms ? 118 : 0, 0);
            heading.SizeFlagsHorizontal = _inlineUnknownRooms ? SizeFlags.ShrinkBegin : SizeFlags.ExpandFill;
            toggle.Text = Text(open ? "predictor.collapse" : "predictor.unknown_series.details");
            var parent = _inlineUnknownRooms ? (Container)header : card;
            if (scroll.GetParent() is null) parent.AddChild(scroll);
            else if (scroll.GetParent() != parent) scroll.Reparent(parent);
            if (_inlineUnknownRooms) header.MoveChild(scroll, toggle.GetIndex());
            scroll.CustomMinimumSize = new(0, open ? 0 : currentAct == 1 ? 38 : currentAct * 64 - 14);
            WClear(scroll);
            var rows = WColumn();
            scroll.AddChild(rows);
            _unknownSequenceRows = rows;
            var token = (_overviewLifetime ??= new CancellationTokenSource()).Token;
            LoadUnknownSequenceLengths(rows, seed, token);
        }
        Display(_unknownSequenceExpanded || _searchGoals.Unknown is not null || _liveRunPremises is not null);
        toggle.Pressed += () => Display(_unknownSequenceExpanded = !section.Visible);
        if (_revealUnknownGoal && _wbPage == 0 && _liveRunPremises is null)
        {
            _revealUnknownGoal = false;
            RevealReportRow(card);
        }
    }

    private string UnknownRoomName(UnknownRoomCategory room) =>
        Text(room == UnknownRoomCategory.Elite ? "ui1.map.type.Elite" : "ui1.map.room." + room);

    private static Texture2D? UnknownResultIcon(UnknownRoomCategory room)
    {
        var point = room == UnknownRoomCategory.Event ? GamePointType.Unknown : Enum.Parse<GamePointType>(room.ToString());
        return NativeMapRoomIcons.ResolveHistoryIcon(point, Enum.Parse<MegaCrit.Sts2.Core.Rooms.RoomType>(room.ToString()));
    }

    private async void LoadUnknownSequenceLengths(VBoxContainer rows, string seed, CancellationToken token)
    {
        bool showedPending = false;
        for (int act = 1; act <= _previewActCount; act++)
        {
            if (!IsCurrentUnknownSequence(rows, token)) return;
            if (_unknownMaximums[act - 1].HasValue) continue;
            var key = OverviewActKey(act);
            try
            {
                if (!key.IsValid || key.Entry == "THINGS_JOURNEY" || !SupportsOverviewMap(act, key) ||
                    SeenMap(act)?.HasForwardEdgesOnly() == false)
                    _unknownMaximums[act - 1] = -1;
                else
                {
                    var pending = GetOverviewMap(act, key, token);
                    // A return visit usually has all three maps. Build the
                    // interim rows only if there is actually a wait.
                    if (!pending.IsCompleted && !showedPending)
                    {
                        RefreshUnknownSequenceRows();
                        showedPending = true;
                    }
                    var map = await pending;
                    if (!IsCurrentUnknownSequence(rows, token)) return;
                    RestoreDrawnRoute(map);
                    _unknownMaximums[act - 1] = new MapRouteSet(map, MapPointType.Unknown).Value;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (!IsCurrentUnknownSequence(rows, token)) return;
                _unknownMaximums[act - 1] = -1;
                RuntimeIssueLedger.Current.Record(ex, "UnknownSequenceMapFailed", nameof(AnalysisPage),
                    "UnknownSequenceMap", "issues.capture_failed", correlationId: $"seed={seed};act={act}");
            }
        }
        if (IsCurrentUnknownSequence(rows, token)) RefreshUnknownSequenceRows();
    }

    private bool IsCurrentUnknownSequence(Control rows, CancellationToken token) =>
        !token.IsCancellationRequested && ReferenceEquals(rows, _unknownSequenceRows) &&
        IsInstanceValid(rows) && rows.IsInsideTree();

    private void RefreshUnknownSequenceRows()
    {
        var rows = _unknownSequenceRows;
        if (rows is null || !IsInstanceValid(rows) || !rows.IsInsideTree()) return;
        WClear(rows);
        int? priorDraws = 0;
        for (int index = 0; index < _previewActCount; index++)
        {
            int act = index + 1;
            bool completed = _liveUnknownRooms is { } live && act < live.Act;
            var visitedRooms = _liveUnknownRooms?.Visited.ElementAtOrDefault(index) ?? [];
            if (act == _liveUnknownRooms?.Act) priorDraws = 0;
            var row = new HBoxContainer { Name = $"UnknownAct{act}" };
            row.AddThemeConstantOverride("separation", 8);
            rows.AddChild(row);
            var title = WLabel(Text(PageKeys[index]), fontSize: 16);
            title.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            title.AutowrapMode = TextServer.AutowrapMode.Off;
            title.Visible = !_inlineUnknownRooms;
            if (act == _wbPage + 1) title.AddThemeColorOverride("font_color", _palette.Color(_palette.Selected));
            row.AddChild(title);
            if (completed && index >= _liveUnknownRooms!.Visited.Length)
            {
                row.AddChild(WNote(Text("predictor.unknown_series.missing_history")));
                continue;
            }
            int maximum = _unknownMaximums[index] ?? -1;
            // The live stream and odds survive a failed route calculation.
            // This prefix is conditional on entering more ? rooms. It must
            // never stand in for a reachable count or advance another act.
            bool livePrefix = _unknownMaximums[index] < 0 && act == _liveUnknownRooms?.Act;
            if (maximum < 0 && !completed && !livePrefix && visitedRooms.Length == 0)
            {
                row.AddChild(WNote(Text(_unknownMaximums[index].HasValue ? "ui1.map.unavailable" : "predictor.unknown_series.loading")));
                priorDraws = null;
                continue;
            }

            var route = _overviewRoutes.GetValueOrDefault(act);
            maximum = Math.Max(maximum, visitedRooms.Length);
            int autoCount = route is null ? maximum : OrdinaryUnknownRoomPredictor.CountVisits(route);
            if (route is not null && IsCurrentObservedAct(act))
            {
                int walked = MapRouteSet.WalkedPrefixLength(route.Coordinates, SeenMap(act)?.Walked ?? []);
                if (walked >= 0) autoCount = visitedRooms.Length + OrdinaryUnknownRoomPredictor.CountVisits(route, walked);
            }
            autoCount = completed ? visitedRooms.Length : Math.Max(autoCount, visitedRooms.Length);
            maximum = Math.Max(maximum, autoCount);
            // A single-act glance follows the map. Retain manual counts for the multi-act projection.
            const int previewLength = 3;
            int count = livePrefix ? visitedRooms.Length + previewLength : completed || _inlineUnknownRooms ? autoCount :
                Math.Clamp(_unknownChosenCounts[index] ?? autoCount, visitedRooms.Length, maximum);
            if (livePrefix)
                row.AddChild(WLabel(_uiText!.Format("predictor.unknown_series.next", previewLength), fontSize: 15));
            else if (!_inlineUnknownRooms)
            {
                var picker = new OptionButton { Name = $"UnknownCount{act}" };
                picker.AddThemeFontSizeOverride("font_size", 15);
                picker.AddItem(_uiText!.Format(completed ? "predictor.map.visits" :
                    route is null ? "predictor.unknown_series.maximum" : "predictor.unknown_series.route", autoCount));
                for (int n = visitedRooms.Length; n <= maximum; n++)
                    picker.AddItem(_uiText.Format("predictor.unknown_series.count", n), n + 1);
                picker.Disabled = completed;
                picker.Select(!completed && _unknownChosenCounts[index].HasValue ? picker.GetItemIndex(count + 1) : 0);
                picker.ItemSelected += item =>
                {
                    _unknownChosenCounts[act - 1] = item == 0 ? null : picker.GetItemId((int)item) - 1;
                    RefreshUnknownSequenceRows();
                };
                row.AddChild(picker);
                picker.CustomMinimumSize = new(115, 0);
            }
            if (!_inlineUnknownRooms && !_showingRoomDetails)
                row.CustomMinimumSize = new(0, 50);
            if (priorDraws is null && !completed)
            {
                row.AddChild(WNote(Text("predictor.unknown_series.missing_prior")));
                continue;
            }
            if (!_showingRoomDetails && UsesJuzuInPreview && index == 0)
                row.AddChild(WNote(Text("predictor.unknown_series.juzu_preview")));
            var marks = _unknownShopMarks[index];
            var cursor = UnknownCursor(act, priorDraws ?? 0);
            var buttons = new List<Button>();
            for (int ordinal = 1; ordinal <= count; ordinal++)
            {
                int position = ordinal;
                var button = _palette.CompactButton("", 34, 15);
                button.ClipText = false;
                button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
                button.Name = $"Unknown{act}_{position}";
                button.ToggleMode = true;
                button.AddThemeConstantOverride("icon_max_width", 30);
                button.CustomMinimumSize = new(60, 38);
                var mark = new ColorRect
                {
                    Name = "ShopMark", Color = _palette.Confirmed, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore
                };
                button.AddChild(mark);
                mark.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
                mark.OffsetLeft = 6;
                mark.OffsetRight = -6;
                mark.OffsetTop = -4;
                mark.OffsetBottom = -2;
                row.AddChild(button);
                buttons.Add(button);
                if (position <= visitedRooms.Length)
                {
                    ShowVisitedRoom(button, position, visitedRooms[position - 1]);
                    continue;
                }
                button.Pressed += () =>
                {
                    if (!marks.Add(position)) marks.Remove(position);
                    ShowResults();
                };
            }
            void ShowResults()
            {
                if (count == visitedRooms.Length) return;
                var steps = OrdinaryUnknownRoomPredictor.Preview(_unknownSequenceSeed, cursor, visitedRooms.Length,
                    count - visitedRooms.Length, marks, PreviewJuzuRule).Steps;
                foreach (var step in steps)
                {
                    var button = buttons[step.Ordinal - 1];
                    string room = UnknownRoomName(step.Room);
                    button.Icon = UnknownResultIcon(step.Room);
                    button.Text = button.Icon is null ? $"{step.Ordinal} {room}" : step.Ordinal.ToString();
                    button.AccessibilityName = $"{step.Ordinal} {room}" +
                        (step.ShopBlacklisted ? " · " + Text("predictor.unknown_series.blocked") : "");
                    button.GetNode<ColorRect>("ShopMark").Visible = step.ShopBlacklisted;
                    button.SetPressedNoSignal(step.ShopBlacklisted);
                    _palette.SetModeActive(button, step.ShopBlacklisted, horizontalPadding: 8);
                }
            }
            ShowResults();
            priorDraws += count - visitedRooms.Length;
            if (!completed && _unknownMaximums[index] is not >= 0)
            {
                if (!livePrefix)
                    row.AddChild(WNote(Text(_unknownMaximums[index].HasValue ? "ui1.map.unavailable" : "predictor.unknown_series.loading")));
                priorDraws = null;
            }
        }
    }

    private void ShowVisitedRoom(Button button, int ordinal, MegaCrit.Sts2.Core.Rooms.RoomType? observed)
    {
        string room = Text("predictor.unknown_series.unrecorded");
        if (Enum.TryParse<UnknownRoomCategory>(observed?.ToString(), out var ordinary))
        {
            room = UnknownRoomName(ordinary);
            button.Icon = UnknownResultIcon(ordinary);
        }
        else if (observed.HasValue && Enum.TryParse<GamePointType>(observed.ToString(), out var point) && point != GamePointType.Unassigned)
        {
            room = Text("ui1.map.type." + point);
            button.Icon = NativeMapRoomIcons.ResolveHistoryIcon(point, observed.Value);
        }
        button.Text = button.Icon is null ? $"{ordinal} {room}" : ordinal.ToString();
        button.AccessibilityName = _uiText!.Format("predictor.unknown_series.visited", ordinal, room);
        button.Disabled = true;
    }
}
