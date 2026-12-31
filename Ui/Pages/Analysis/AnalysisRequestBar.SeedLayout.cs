using Godot;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class AnalysisRequestBar
{
    private int _seedFontSize;

    internal void BindSeedLayout()
    {
        _seedFontSize = _seedInput.GetThemeFontSize("font_size");
        _seedInput.Resized += FitSeedText;
        _seedInput.TextChanged += _ => FitSeedText();
    }

    // Keep the usual size for ordinary strings. The same number of wide
    // capitals can otherwise scroll the first characters out of view.
    internal void FitSeedText()
    {
        if (_seedInput.Size.X <= 0) return;
        int size = _seedFontSize;
        string seed = _seedInput.Text;
        if (seed.Length is >= 12 and <= 14)
        {
            float width = _seedInput.Size.X - _seedInput.GetThemeStylebox("normal").GetMinimumSize().X - 2;
            var font = _seedInput.GetThemeFont("font");
            while (size > 12 && font.GetStringSize(seed, fontSize: size).X > width) size--;
        }
        if (_seedInput.GetThemeFontSize("font_size") != size)
            _seedInput.AddThemeFontSizeOverride("font_size", size);
    }
}
