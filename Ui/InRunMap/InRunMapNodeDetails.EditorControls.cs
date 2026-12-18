using Godot;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapNodeDetails
{
    private readonly record struct HoverScrollKey(string ControlName, string? SectionId, InRunMapDetailSection? Section);
    private sealed record HoverViewState(Dictionary<HoverScrollKey, Vector2I> ScrollPositions,
        string? Foldout = null, bool RestoreFocus = false);

    private readonly Dictionary<HoverScrollKey, ScrollContainer> _hoverViewports = [];
    private readonly Dictionary<string, (Button Toggle, Control? Content)> _hoverFoldouts = [];
    private HoverViewState? _pendingHoverView;

    private void TrackHoverViewport(ScrollContainer scroll, InRunMapDetailSection? section = null)
    {
        string? sectionId = section?.StableId;
        // Anonymous rows can keep their offsets while redisplaying the same
        // projection. Stable sections can also survive a new projection.
        _hoverViewports[new(scroll.Name.ToString(), sectionId, sectionId == null ? section : null)] = scroll;
    }

    private void TrackHoverFoldout(Button toggle, Control? content) =>
        _hoverFoldouts[toggle.Name.ToString()] = (toggle, content);

    private HoverViewState CaptureHoverView()
    {
        if (_pendingHoverView is { } pending) return pending;
        var positions = new Dictionary<HoverScrollKey, Vector2I>();
        foreach (var (key, scroll) in _hoverViewports)
            if (scroll.ScrollHorizontal != 0 || scroll.ScrollVertical != 0)
                positions[key] = new(scroll.ScrollHorizontal, scroll.ScrollVertical);
        return new(positions);
    }

    private void RebuildHoverFoldout(InRunMapNodeDetailData data, Button toggle)
    {
        var view = CaptureHoverView() with { Foldout = toggle.Name.ToString(), RestoreFocus = toggle.HasFocus() };
        BuildHover(data);
        LayoutHover();
        QueueHoverViewRestore(view);
    }

    private void QueueHoverViewRestore(HoverViewState? view)
    {
        _pendingHoverView = view;
        if (view == null) return;
        long generation = _hoverGeneration;
        // Parent layout can queue another sort for the nested scroll containers.
        // Restore after that work while allowing a newer projection to supersede it.
        Callable.From(() => Callable.From(Restore).CallDeferred()).CallDeferred();

        void Restore()
        {
            if (!IsInsideTree() || !HoverOpen || generation != _hoverGeneration) return;
            _pendingHoverView = null;
            bool restoringFoldout = _hoverFoldouts.TryGetValue(view.Foldout ?? "", out var foldout);
            foreach (var (key, scroll) in _hoverViewports)
            {
                bool hasOffset = view.ScrollPositions.TryGetValue(key, out var offset);
                if (restoringFoldout && ReferenceEquals(scroll, _hoverScroll) && scroll.IsAncestorOf(foldout.Toggle))
                    offset.Y = ScrollOffsetForFoldout(scroll, foldout.Toggle, foldout.Content, offset.Y);
                else if (!hasOffset) continue;
                scroll.ScrollHorizontal = offset.X;
                scroll.ScrollVertical = offset.Y;
            }
            if (view.RestoreFocus && restoringFoldout && GetViewport().GuiGetFocusOwner() == null)
                foldout.Toggle.GrabFocus();
        }
    }

    private static int ScrollOffsetForFoldout(ScrollContainer scroll, Button toggle, Control? content, int previous)
    {
        var inverse = scroll.GetGlobalTransform().AffineInverse();
        var heading = inverse * toggle.GetGlobalRect();
        float start = heading.Position.Y + scroll.ScrollVertical;
        float end = heading.End.Y + scroll.ScrollVertical;
        if (content != null)
        {
            // Show the beginning of the expanded group while keeping its toggle in view.
            const float expandedContentPeek = 82;
            float contentEnd = (inverse * content.GetGlobalRect()).End.Y + scroll.ScrollVertical;
            end = Math.Clamp(contentEnd, end, end + expandedContentPeek);
        }
        var horizontal = scroll.GetHScrollBar();
        float height = scroll.Size.Y - (horizontal.Visible ? horizontal.Size.Y : 0);
        float earliest = Math.Min(start, end - height);
        return (int)Math.Round(Math.Clamp(previous, earliest, start));
    }
}
