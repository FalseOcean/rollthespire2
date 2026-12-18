using Godot;

namespace RolltheSpire2.Ui.Theme;

/// <summary>Keep workbench rules on whole pixels through both canvas and window scaling.</summary>
internal sealed partial class WorkspaceDivider : Control
{
    public Color Color { get; init; } = WorkspacePalette.MainPanel.Color(WorkspacePalette.MainPanel.Line);

    public WorkspaceDivider()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetNotifyTransform(true);
    }

    public override void _EnterTree() => GetViewport().SizeChanged += QueueRedraw;
    public override void _ExitTree() => GetViewport().SizeChanged -= QueueRedraw;

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged) QueueRedraw();
    }

    public override void _Draw()
    {
        // A one-unit rectangle can miss every pixel center under fractional stretch.
        // Snap only the drawing, leaving layout, clipping and hit testing unchanged.
        var transform = GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas();
        Rect2 pixels = transform * new Rect2(Vector2.Zero, Size);
        pixels.Position = pixels.Position.Round();
        pixels.Size = pixels.Size.Round().Max(Vector2.One);
        DrawRect(transform.AffineInverse() * pixels, Color);
    }
}
