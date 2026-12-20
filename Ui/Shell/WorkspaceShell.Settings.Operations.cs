using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private readonly Dictionary<(bool Multiplayer, OperationTier Tier), Button> _operationTiers = [];
    private Label _soloOperationExplanation = null!, _partyOperationExplanation = null!;

    private void BuildOperationPredictionSettings(VBoxContainer features)
    {
        _soloOperationExplanation = BuildOperationRow(features, multiplayer: false);
        _partyOperationExplanation = BuildOperationRow(features, multiplayer: true);
    }

    private Label BuildOperationRow(VBoxContainer features, bool multiplayer)
    {
        var row = SettingsRow(features, multiplayer ? "settings.operation.party" : "settings.operation.solo");
        var options = new HBoxContainer { Name = multiplayer ? "PartyOperationTiers" : "OperationTiers",
            SizeFlagsVertical = SizeFlags.ShrinkCenter };
        options.AddThemeConstantOverride("separation", 4);
        row.AddChild(options);
        foreach (var tier in Enum.GetValues<OperationTier>())
        {
            var button = SettingsButton("settings.tier." + tier, () =>
            {
                _persistence!.SetOperationTier(tier, multiplayer);
                RefreshSettings();
            });
            button.Name = (multiplayer ? "SettingsPartyOperation" : "SettingsOperation") + tier;
            button.CustomMinimumSize = new(98, 44);
            button.ToggleMode = true;
            options.AddChild(button);
            _operationTiers.Add((multiplayer, tier), button);
        }
        var explanation = _palette.Label("", 17, true);
        explanation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.GetChild<VBoxContainer>(0).AddChild(explanation);
        return explanation;
    }

    private void RefreshOperationTiers(IUiTextProvider text)
    {
        var prefs = _persistence!.Preferences;
        var solo = prefs.OperationTier;
        var party = prefs.MultiplayerOperationTier;
        foreach (var (choice, button) in _operationTiers)
        {
            bool active = choice.Tier == (choice.Multiplayer ? party : solo);
            button.SetPressedNoSignal(active);
            _palette.SetActive(button, active, horizontalPadding: 10);
        }
        _soloOperationExplanation.Text = text.Get(solo == OperationTier.Full && prefs.OperationPredictionModes.Entries.Count > 0
            ? "settings.tier.legacy" : "settings.tier.help." + solo);
        _partyOperationExplanation.Text = text.Get(party == OperationTier.Fair
            ? "settings.tier.help.partyFair" : "settings.tier.help." + party);
    }
}
