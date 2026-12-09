using Godot;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class SearchEditorViewport : ScrollContainer
{
    // Edits replace the controls inside the page. The native scrollbar owns its
    // position and clamps it if the new content becomes shorter.
    internal static void ClearPage(Control page, bool keepViewports = true)
    {
        foreach (Node child in page.GetChildren())
        {
            if (keepViewports && child is SearchEditorViewport) continue;
            page.RemoveChild(child);
            child.QueueFree();
        }
    }

    internal static Control Rebuild(Control page, Control guide, string name, float x,
        float viewportWidth, float contentWidth, float gap = 10)
    {
        var scroll = page.GetNodeOrNull<SearchEditorViewport>(name);
        if (scroll is null)
        {
            scroll = new SearchEditorViewport { Name = name, HorizontalScrollMode = ScrollMode.Disabled };
            page.AddChild(scroll);
        }
        ClearPage(scroll, keepViewports: false);
        void Layout()
        {
            float top = guide.Size.Y + gap;
            scroll.Position = new(x, top);
            scroll.Size = new(viewportWidth, Math.Max(0, page.Size.Y - top));
        }
        guide.Resized += Layout;
        Layout();
        var content = new Control { CustomMinimumSize = new(contentWidth, 1) };
        scroll.AddChild(content);
        return content;
    }
}
