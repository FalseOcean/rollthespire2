using Godot;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Components;

internal static class RecordDisplayControls
{
    internal static HBoxContainer Create(RecordDisplayRange range, string language, Action<RecordDisplayRange> changed)
    {
        bool english = language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var row = new HBoxContainer { Name = "RecordDisplayRangeControl" };
        row.AddChild(new Label { Text = english ? "Show" : "显示范围" });
        var options = new OptionButton { Name = "RecordDisplayRange" };
        options.AddItem(english ? "Current rules" : "当前规则", (int)RecordDisplayRange.SameRules);
        options.AddItem(english ? "Current environment only" : "仅当前环境", (int)RecordDisplayRange.Current);
        options.AddItem(english ? "All records" : "全部记录", (int)RecordDisplayRange.All);
        options.Select(options.GetItemIndex((int)range));
        options.ItemSelected += index => changed((RecordDisplayRange)options.GetItemId((int)index));
        row.AddChild(options);
        return row;
    }
}
