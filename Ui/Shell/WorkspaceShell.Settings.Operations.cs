using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private readonly Dictionary<OperationTier, Button> _operationTiers = [];
    private Label _operationExplanation = null!;

    private void BuildOperationPredictionSettings(VBoxContainer features)
    {
        var row = SettingsRow(features, "settings.operation.title");
        var options = new HBoxContainer { Name = "OperationTiers", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        options.AddThemeConstantOverride("separation", 4);
        row.AddChild(options);
        foreach (var tier in Enum.GetValues<OperationTier>())
        {
            var button = SettingsButton("settings.tier." + tier, () =>
            {
                _persistence!.SetOperationTier(tier);
                RefreshSettings();
            });
            button.Name = "SettingsOperation" + tier;
            button.CustomMinimumSize = new(98, 44);
            button.ToggleMode = true;
            options.AddChild(button);
            _operationTiers.Add(tier, button);
        }
        _operationExplanation = _palette.Label("", 17, true);
        _operationExplanation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.GetChild<VBoxContainer>(0).AddChild(_operationExplanation);
    }

    private void RefreshOperationTier(IUiTextProvider text, OperationTier selected)
    {
        foreach (var (tier, button) in _operationTiers)
        {
            button.SetPressedNoSignal(tier == selected);
            _palette.SetActive(button, tier == selected, horizontalPadding: 10);
        }
        _operationExplanation.Text = text.Get(selected == OperationTier.Full &&
            _persistence!.Preferences.OperationPredictionModes.Entries.Count > 0
                ? "settings.tier.legacy" : "settings.tier.help." + selected);
    }
}
