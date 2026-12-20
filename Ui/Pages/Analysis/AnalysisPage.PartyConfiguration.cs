using RolltheSpire2.Ui.Workspace;
using Godot;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private ModelKey[] _partyCharacters;
    private PopupPanel? _partyConfigurationPopup;

    internal void SetPartyOpeningChoices(IReadOnlyDictionary<int, ModelKey> choices) =>
        _requestBar.SetPartyOpeningChoices(choices.ToDictionary(p => p.Key,
            p => _contentNames?.Resolve(p.Value, GameContentKind.Relic) ?? p.Value.Entry));

    internal bool ClosePartyConfiguration()
    {
        if (_partyConfigurationPopup is not { } popup || !GodotObject.IsInstanceValid(popup)) return false;
        popup.Hide();
        return true;
    }

    internal void OpenPartyConfiguration(WorkbenchSearchDraft current, Action<WorkbenchSearchDraft> apply)
    {
        ClosePartyConfiguration();
        var ordinary = OrdinaryData;
        var rules = current.Query.CustomRun;
        if (UsesOrdinaryEnvironment && ordinary is null) return;
        SerializableUnlockState Full() => ordinary?.FullUnlocks() ?? UnlockState.all.ToSerializable();
        string T(string suffix) => _uiText!.Get("predictor.party." + suffix);
        var staged = Enumerable.Range(0, 4).Select(slot => slot < current.Players.Count
            ? current.Players[slot] with { Unlocks = LobbyUnlockReadout.Copy(current.Players[slot].RequireUnlocks()) }
            : new WorkbenchPlayerDraft(slot, current.Character, Full(), "AssumedFullyUnlocked")).ToArray();
        var popup = new PopupPanel { Name = "PredictorPartyConfigDialog", Exclusive = true };
        _partyConfigurationPopup = popup;
        AddChild(popup);
        popup.PopupHide += () =>
        {
            if (_partyConfigurationPopup == popup) _partyConfigurationPopup = null;
            popup.QueueFree();
        };
        var panel = new PanelContainer();
        Ui1Theme.ApplyPanel(panel, Ui1SurfaceRole.Card, 8f, 1, 24f);
        popup.AddChild(panel); panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 10); scroll.AddChild(column);
        column.AddChild(_palette.Label(T("title"), 26));
        var help = _palette.Label(T(_runtime.Compatibility.UsesLegacyPartyPickupOrder ? "help_legacy" : "help"), 18, true);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(help);
        var context = new HBoxContainer(); context.AddThemeConstantOverride("separation", 16); column.AddChild(context);
        context.AddChild(_palette.Label(T("count"), 20));
        var count = new OptionButton { Name = "PartyCount", CustomMinimumSize = new Vector2(96, 40) };
        for (int n = 2; n <= 4; n++) count.AddItem(n.ToString(), n);
        count.Select(current.Players.Count - 2); context.AddChild(count);
        context.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        context.AddChild(_palette.Label(T("ascension"), 20));
        var ascension = new SpinBox { Name = "PartyAscension", MinValue = 0, MaxValue = 10,
            Value = current.Ascension, CustomMinimumSize = new Vector2(112, 40) };
        context.AddChild(ascension);
        var rows = new HBoxContainer[4]; var pickers = new OptionButton[4]; var sources = new OptionButton[4];
        var capturedProgress = staged.Select(p =>
            p.UnlockSource is "CapturedLocalProfile" or "AssumedFullyUnlocked" or LobbyUnlockReadout.AssumedUnreadSlot ? null : p).ToArray();
        var message = _palette.Label(T(ordinary is null ? "snapshot" : "ordinary"), 18, true);
        using var icons = new NativeCharacterPoolIconProvider(_icons);
        for (int slot = 0; slot < 4; slot++)
        {
            int seat = slot;
            var row = rows[slot] = new HBoxContainer(); row.AddThemeConstantOverride("separation", 16); column.AddChild(row);
            var label = _palette.Label($"P{slot + 1}", 20); label.CustomMinimumSize = new Vector2(48, 0); row.AddChild(label);
            var picker = pickers[slot] = new OptionButton { Name = $"PartyCharacter{slot + 1}", FitToLongestItem = false,
                ExpandIcon = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(240, 40) };
            picker.AddThemeConstantOverride("icon_max_width", 28);
            foreach (var key in _partyCharacters)
                picker.AddIconItem(icons.Resolve(key).Texture, _contentNames!.Resolve(key, GameContentKind.Character));
            CharacterDropdownVisuals.Apply(picker);
            row.AddChild(picker);
            var source = sources[slot] = new OptionButton { Name = $"PartyProgress{seat + 1}", FitToLongestItem = false,
                CustomMinimumSize = new Vector2(210, 40) };
            source.AddThemeFontSizeOverride("font_size", 16);
            source.AddItem(_uiText!.Get("query.context.assumed_full"));
            source.AddItem(_uiText.Get("query.context.local_progress"));
            source.AddItem(T("captured"));
            row.AddChild(source);
            source.Disabled = ordinary is not null;
            source.ItemSelected += index =>
            {
                if (ordinary is not null) return;
                if (index == 1)
                {
                    var local = LobbyUnlockReadout.ReadLocalProfile(nameof(AnalysisPage), seat);
                    if (local is null)
                    {
                        message.Text = _uiText.Get("query.context.local_read_failed");
                        Refresh();
                        return;
                    }
                    for (int other = 0; other < staged.Length; other++)
                        if (other != seat && staged[other].UnlockSource == "CapturedLocalProfile")
                            UseSnapshot(other, capturedProgress[other] is not null);
                    staged[seat] = staged[seat] with { Unlocks = local, UnlockSource = "CapturedLocalProfile" };
                }
                else UseSnapshot(seat, index == 2);
                message.Text = T("snapshot");
                Refresh();
            };
            picker.ItemSelected += index =>
            {
                if ((ulong)index >= (ulong)_partyCharacters.Length) return;
                staged[seat] = staged[seat] with { Character = _partyCharacters[(int)index] };
                CharacterDropdownVisuals.SelectCurrent(picker, _partyCharacters, staged[seat].Character);
            };
        }
        void UseSnapshot(int slot, bool fromLobby)
        {
            if (fromLobby)
            {
                if (capturedProgress[slot] is { } captured)
                    staged[slot] = staged[slot] with { Unlocks = captured.Unlocks, UnlockSource = captured.UnlockSource };
                return;
            }
            staged[slot] = staged[slot] with { Unlocks = Full(), UnlockSource = "AssumedFullyUnlocked" };
        }
        void Refresh()
        {
            for (int slot = 0; slot < 4; slot++)
            {
                rows[slot].Visible = slot < count.GetSelectedId();
                CharacterDropdownVisuals.SelectCurrent(pickers[slot], _partyCharacters, staged[slot].Character);
                sources[slot].SetItemDisabled(2, capturedProgress[slot] is null);
                sources[slot].Select(staged[slot].UnlockSource switch
                {
                    "AssumedFullyUnlocked" or LobbyUnlockReadout.AssumedUnreadSlot => 0,
                    "CapturedLocalProfile" => 1,
                    _ => 2
                });
            }
        }
        count.ItemSelected += _ => Refresh();
        column.AddChild(new HSeparator());
        var actions = new HBoxContainer(); actions.AddThemeConstantOverride("separation", 12); column.AddChild(actions);
        var read = _palette.Button(T("read")); read.Name = "ReadPartyLobby"; read.SizeFlagsHorizontal = SizeFlags.ExpandFill; actions.AddChild(read);
        var full = _palette.Button(T("use_full")); full.Name = "PartyFullUnlocks"; full.SizeFlagsHorizontal = SizeFlags.ExpandFill; actions.AddChild(full);
        full.Visible = ordinary is null;
        message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        message.CustomMinimumSize = new Vector2(0, 60); column.AddChild(message);
        full.Pressed += () =>
        {
            for (int slot = 0; slot < 4; slot++) staged[slot] = staged[slot] with
                { Unlocks = Full(), UnlockSource = "AssumedFullyUnlocked" };
            message.Text = T("full_message"); Refresh();
        };
        read.Pressed += () =>
        {
            try
            {
                var lobby = LobbyUnlockReadout.Find(GetTree().Root);
                if (lobby is null) { message.Text = T("no_lobby"); return; }
                var members = LobbyUnlockReadout.ReadSearchPartyPlayers(lobby, staged.Length)
                    ?? throw new InvalidOperationException("Party.LobbySlots");
                var captured = members.Select((p, slot) =>
                {
                    var key = new ModelKey(BaseGameModelKeys.Categories.Character, p.character.Id.Entry);
                    if (!_partyCharacters.Contains(key)) throw new InvalidOperationException("Party.CharacterUnavailable");
                    return ordinary is not null
                        ? new WorkbenchPlayerDraft(slot, key, ordinary.FullUnlocks(), "AssumedFullyUnlocked")
                        : new WorkbenchPlayerDraft(slot, key, LobbyUnlockReadout.Copy(p.unlockState), "CapturedLobbySlot");
                }).ToArray();
                rules = LobbyUnlockReadout.SearchConfiguration(lobby);
                for (int slot = 0; slot < captured.Length; slot++)
                {
                    staged[slot] = captured[slot];
                    if (ordinary is null) capturedProgress[slot] = captured[slot];
                }
                count.Select(captured.Length - 2); ascension.Value = DreadSearchRules.IsDread(rules) ? DreadSearchRules.Ascension : lobby.Ascension;
                message.Text = T(ordinary is null ? "read_ok" : "ordinary"); Refresh();
            }
            catch (Exception ex)
            {
                Bootstrap.RuntimeLog.Warn("predictorPartyLobbyReadFailed=" + ex.Message);
                message.Text = T("read_failed");
            }
        };
        var footer = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End }; column.AddChild(footer);
        var cancel = _palette.Button(_uiText!.Get("common.cancel")); footer.AddChild(cancel); cancel.Pressed += () => popup.Hide();
        var confirm = _palette.Button(_uiText.Get("common.apply"), primary: true); confirm.Name = "ApplyPartyConfig"; footer.AddChild(confirm);
        confirm.Pressed += () =>
        {
            if (_partyConfigurationPopup != popup || !popup.Visible) return;
            int n = count.GetSelectedId();
            var players = staged.Take(n).ToArray();
            var query = current.Query with { CustomRun = rules, Players = Enumerable.Range(0, n).Select(slot =>
                slot < current.Query.Players.Count ? current.Query.Players[slot]
                    : new PlayerOfferQuery(slot, ModelKeySetFilter.Empty) { AncientPremises = AncientOptionConditionProfile.BroadDefault }).ToArray() };
            popup.Hide();
            apply(current with { Character = players[0].Character, Players = players, Ascension = (int)ascension.Value,
                UseFullUnlocks = players.All(p => p.UnlockSource == "AssumedFullyUnlocked"), Query = query });
        };
        Refresh(); popup.PopupCentered(new Vector2I(700, Math.Min(660, (int)GetViewport().GetVisibleRect().Size.Y - 48)));
        count.GrabFocus();
    }
}
