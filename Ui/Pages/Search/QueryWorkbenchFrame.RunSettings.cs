using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private Button? _sidebarSettingsEntry;
    private VBoxContainer? _idleSearchSettings;
    private OptionButton? _seedRange;

    private static void FitSettingOptions(OptionButton selector, float width, bool canGrow = false)
    {
        var font = selector.GetThemeFont("font");
        float available = width - selector.GetThemeStylebox("normal").GetMinimumSize().X
            - selector.GetThemeIcon("arrow").GetWidth() - selector.GetThemeConstant("h_separation");
        int original = selector.GetThemeFontSize("font_size"), size = original;
        for (int i = 0; i < selector.ItemCount; i++)
        {
            string text = selector.GetItemText(i);
            while (size > 14 && font.GetStringSize(text, fontSize: size).X > available) size--;
        }
        if (size != original) selector.AddThemeFontSizeOverride("font_size", size);
        if (canGrow && size == 14)
        {
            float longest = Enumerable.Range(0, selector.ItemCount)
                .Max(i => font.GetStringSize(selector.GetItemText(i), fontSize: size).X);
            if (longest > available)
                selector.CustomMinimumSize = new(MathF.Ceiling(width + longest - available), selector.CustomMinimumSize.Y);
        }
    }

    private void BuildSearchFields(VBoxContainer settings)
    {
        var fields = new VBoxContainer { Name = "SearchSettingsFields" };
        fields.AddThemeConstantOverride("separation", 10);
        settings.AddChild(fields);
        _idleSearchSettings = fields;
        bool candidatesOnly = _persistence.Preferences.SkipExactValidation;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        fields.AddChild(row);
        var caption = _p.Label(_text.Get(candidatesOnly ? "workflow.candidate_target" : "workflow.confirmed_target"), 16, true);
        caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(caption);
        _targetCount = new SpinBox { Name = "RunTargetCount", MinValue = 1, MaxValue = 1000, Value = _persistence.EffectiveSearchTarget,
            CustomMinimumSize = new(106, 38), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _targetCount.AddThemeFontSizeOverride("font_size", 17);
        string targetHint = _text.Get(candidatesOnly ? "workflow.candidate_target_hint" : "workflow.result_target_hint");
        UiTooltip.Set(_targetCount, targetHint);
        UiTooltip.Set(_targetCount.GetLineEdit(), targetHint);
        _targetCount.ValueChanged += v => { _persistence.SetProfessionalSearchTarget((int)v); _checkEditedPreview = true; };
        row.AddChild(_targetCount);

        var range = ContextOptions(0, 0, 144);
        _seedRange = range;
        range.Reparent(fields, false);
        range.Name = "RunSeedRange";
        range.AccessibilityName = _text.Get("settings.seed_range.title");
        range.CustomMinimumSize = new(0, 38);
        range.AddItem(_text.Get("settings.seed_range.natural"), (int)SearchSeedRange.Natural);
        range.AddItem(_text.Get("settings.seed_range.extended"), (int)SearchSeedRange.Extended);
        range.Select(range.GetItemIndex((int)_persistence.Preferences.SeedRange));
        range.ItemSelected += index =>
        {
            _persistence.SetSeedRange((SearchSeedRange)range.GetItemId((int)index));
            _checkEditedPreview = true;
        };
        // A collapsed drawer starts at zero width. Reserve its padding and
        // scrollbar instead of shrinking text to that initial measurement.
        void FitRange() => FitSettingOptions(range, RightRailWidth - 2 * ColumnInset - 44);
        if (fields.IsNodeReady()) FitRange();
        else fields.Ready += FitRange;
    }
}
