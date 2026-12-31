using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Components;

internal sealed class SearchMissNote
{
    private readonly Label _label;
    private SearchMissEstimate? _last;
    private string? _language;
    private double _time;

    internal SearchMissNote(Label label, Container parent)
    {
        _label = label;
        label.Name = "SearchMissEstimate";
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.Visible = false;
        parent.AddChild(label);
    }

    internal void Update(SearchWorkspaceRuntime runtime, IUiTextProvider text, bool empty)
    {
        if (!empty || runtime.CurrentMissEstimate() is not { } estimate || runtime.SessionProgress is not { } progress)
        {
            if (_label.Visible) _label.Hide();
            return;
        }

        // Withdraw obsolete text immediately, but avoid laying out a changing
        // count every frame. Always publish the final confirmed prefix.
        if (_label.Visible && _language == text.LanguageCode && _last is { } last &&
            (last == estimate || (estimate.Count > last.Count && progress.State == SearchRunState.Running &&
             progress.ElapsedSeconds >= _time && progress.ElapsedSeconds < _time + .5))) return;
        _label.Text = estimate.Describe(text, runtime.Snapshot.Eta?.EquivalentScanFactor ?? 1d);
        _label.Show();
        _time = progress.ElapsedSeconds;
        _language = text.LanguageCode;
        _last = estimate;
    }
}
