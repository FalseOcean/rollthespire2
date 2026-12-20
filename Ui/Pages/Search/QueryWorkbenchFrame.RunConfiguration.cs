using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private bool _showRunConfiguration;
    private PanelContainer? _runConfigurationPanel;
    private ScrollContainer? _runModifierScroll;
    private Button? _readSearchLobbyButton;
    private Label? _runConfigurationStatus;

    private void RefreshRunConfiguration()
    {
        var current = ActiveCustomRun;
        bool dread = DreadSearchRules.IsDread(current);
        if (GetNodeOrNull<OptionButton>("SearchAscension") is { } ascension)
        {
            // An imported draft keeps its recorded level until the player
            // explicitly resolves a mismatch. New Dread games start at A10.
            int level = _multiplayer ? _partyAscension : _soloAscension;
            ascension.Select(ascension.GetItemIndex(level));
            ascension.Disabled = _runBlocked.ContainsKey(ascension) || dread && level == DreadSearchRules.Ascension;
            for (int index = 0; index < ascension.ItemCount; index++)
                ascension.SetItemDisabled(index, dread && ascension.GetItemId(index) != DreadSearchRules.Ascension);
        }
        if (_runConfigurationStatus is not null && GodotObject.IsInstanceValid(_runConfigurationStatus))
            _runConfigurationStatus.Text = _followLobby && _lobbyReadIssue is not null ? _text.Get("query.context.manual_inputs") :
                dread ? _text.Get("query.context.base_mode.Dread") :
                current is { ChangesRules: true } ? _text.Format("query.context.custom_active", current.Modifiers.Length) : "";
        int scroll = 0;
        if (_runConfigurationPanel is not null && GodotObject.IsInstanceValid(_runConfigurationPanel))
        {
            scroll = _runModifierScroll?.ScrollVertical ?? 0;
            RemoveChild(_runConfigurationPanel);
            _runConfigurationPanel.QueueFree();
            _runConfigurationPanel = null;
            _runModifierScroll = null;
        }
        _readSearchLobbyButton = null;
        if (OrdinarySearchUnavailable || !_showRunConfiguration || _persistence.Runtime.Receiving) return;

        var panel = new PanelContainer { Name = "SearchRunConfiguration", ZIndex = 1 };
        var background = _p.Box(_p.Canvas, _p.Line, 1);
        background.ContentMarginLeft = background.ContentMarginRight = 12;
        background.ContentMarginTop = background.ContentMarginBottom = 12;
        panel.AddThemeStyleboxOverride("panel", background);
        _runConfigurationPanel = panel;
        Place(panel, RightRailLeft, 0, RightRailWidth, DockTop - ColumnInset);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 8);
        panel.AddChild(body);
        var header = new HBoxContainer();
        body.AddChild(header);
        var title = _p.Label(_text.Get("query.context.read_configure"), 18, heading: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = _p.CompactButton(_text.Get("query.context.close_configure"), 28, 15);
        close.Name = "CloseSearchRunConfiguration";
        close.CustomMinimumSize = new(64, 28);
        close.Pressed += () => { _showRunConfiguration = false; RefreshRunConfiguration(); };
        header.AddChild(close);

        if (!_multiplayer)
        {
            var read = _p.CompactButton(_text.Get("query.context.read_again"), 32, 15);
            read.Name = "PartyReadLobby";
            _readSearchLobbyButton = read;
            read.Disabled = !SearchLobbyAvailable();
            read.Pressed += ReadSearchLobbyAgain;
            body.AddChild(read);
        }
        var readStatus = _p.Label(_text.Get(!_followLobby ? "query.context.manual_inputs" :
            _lobbyReadIssue ?? "query.context.following_lobby"), 14, secondary: true);
        readStatus.Name = "SearchLobbyStatus";
        readStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddChild(readStatus);

        var enabled = new CheckButton
        {
            Name = "SearchCustomRunEnabled",
            Text = _text.Get("query.context.custom_run"),
            ButtonPressed = current is not null && (!_followLobby || current.ChangesRules)
        };
        enabled.AddThemeFontSizeOverride("font_size", 16);
        enabled.Toggled += custom => ChangeSearchConfiguration(custom ? new("Standard", []) : null);
        body.AddChild(enabled);
        if (current is null || !enabled.ButtonPressed) return;

        var mode = new OptionButton { Name = "SearchCustomBaseMode", FitToLongestItem = false };
        var modes = Enum.GetNames<GameMode>().Where(name => name is "Standard" or "Dread").ToList();
        if (current.BaseMode != "Blitz" && !modes.Contains(current.BaseMode))
            modes.Add(current.BaseMode);
        foreach (var name in modes)
            mode.AddItem(name is "Standard" or "Dread" ? _text.Get("query.context.base_mode." + name) : name);
        mode.Select(modes.IndexOf(current.BaseMode));
        if (mode.Selected == -1) mode.Text = _text.Get("query.context.base_mode.Blitz");
        mode.ItemSelected += index => ChangeSearchConfiguration(current with { BaseMode = modes[(int)index] });
        body.AddChild(mode);
        if (dread)
        {
            var progress = DreadSearchText.Progress(_text, _multiplayer ? _partyUnlockSources.Take(_playerCount).ToArray()
                : SoloFullUnlocks && _soloLobbyUnlocks == null ? ["AssumedFullyUnlocked"] : []);
            var scope = _p.Label(_text.Get("query.dread.scope") + progress, 14, secondary: true);
            scope.Name = "DreadSearchScope";
            scope.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            body.AddChild(scope);
        }

        var modifierList = new ScrollContainer
        {
            Name = "SearchCustomModifiers",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _runModifierScroll = modifierList;
        body.AddChild(modifierList);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        modifierList.AddChild(rows);

        var options = (CompatibleSearch ? NativeSearchModifierOptions() : VanillaModifierOptions()).Select(model =>
        {
            var modifier = LobbyUnlockReadout.SearchModifier(model);
            return (Modifier: modifier, Title: model.Title.GetFormattedText());
        }).ToArray();
        var order = options.Select((option, index) => (option.Modifier, index))
            .ToDictionary(pair => pair.Modifier, pair => pair.index);
        foreach (var (modifier, titleText) in options.Concat(current.Modifiers.Where(m => !order.ContainsKey(m))
            .Select(m => (m, m.Character is null ? m.Id : $"{m.Id} · {m.Character}"))))
        {
            var checkbox = new CheckBox
            {
                Name = "SearchModifier_" + modifier.Id + (modifier.Character is null ? "" : "_" + modifier.Character),
                Text = titleText,
                ClipText = true,
                ButtonPressed = current.Modifiers.Contains(modifier)
            };
            checkbox.AddThemeFontSizeOverride("font_size", 16);
            checkbox.Toggled += selected => SetSearchModifier(current, modifier, selected, order);
            rows.AddChild(checkbox);
        }
        if (scroll != 0) modifierList.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scroll);
    }

    private void ChangeSearchConfiguration(CustomRunSearchConfig? config)
    {
        if (OrdinarySearchUnavailable || _persistence.Runtime.Receiving) return;
        if (DreadSearchRules.IsDread(config) && !DreadSearchRules.IsDread(ActiveCustomRun))
        {
            if (_multiplayer) _partyAscension = DreadSearchRules.Ascension;
            else _soloAscension = DreadSearchRules.Ascension;
        }
        MarkSearchContextManual();
        StoreCustomRun(config, _multiplayer);
        RefreshRunConfiguration();
        RefreshEditorContexts();
        UpdateDomainCounts();
        UpdateDraftStatus();
    }

    // Vanilla lobby order. Only look up the models for their translated titles.
    // Neither installed modifier lists nor installed character pools supply options here.
    private IEnumerable<ModifierModel> VanillaModifierOptions()
    {
        yield return ModelDb.Modifier<Draft>();
        yield return ModelDb.Modifier<SealedDeck>();
        yield return ModelDb.Modifier<Hoarder>();
        yield return ModelDb.Modifier<Specialized>();
        yield return ModelDb.Modifier<Insanity>();
        yield return ModelDb.Modifier<AllStar>();
        yield return ModelDb.Modifier<Flight>();
        yield return ModelDb.Modifier<Vintage>();
        foreach (var character in _characters)
        {
            var cards = (CharacterCards)ModelDb.Modifier<CharacterCards>().ToMutable();
            cards.CharacterModel = new("CHARACTER", character.Entry);
            yield return cards;
        }
        yield return ModelDb.Modifier<DeadlyEvents>();
        yield return ModelDb.Modifier<CursedRun>();
        yield return ModelDb.Modifier<BigGameHunter>();
        yield return ModelDb.Modifier<Midas>();
        yield return ModelDb.Modifier<Murderous>();
        yield return ModelDb.Modifier<NightTerrors>();
        yield return ModelDb.Modifier<Terminal>();
    }

    internal static IEnumerable<ModifierModel> NativeSearchModifierOptions()
    {
        foreach (var model in ModelDb.GoodModifiers.Concat(ModelDb.BadModifiers))
        {
            if (model is not CharacterCards)
            {
                yield return model;
                continue;
            }
            foreach (var character in ModelDb.AllCharacters)
            {
                var cards = (CharacterCards)model.ToMutable();
                cards.CharacterModel = character.Id;
                yield return cards;
            }
        }
    }

    private void SetSearchModifier(CustomRunSearchConfig config, CustomRunModifier chosen, bool selected,
        IReadOnlyDictionary<CustomRunModifier, int> order)
    {
        var modifiers = config.Modifiers.Where(modifier => modifier != chosen);
        if (selected)
        {
            // Vanilla unchecks other modifier types in the same exclusive group.
            // Different character parameters of CharacterCards can coexist.
            if (CompatibleSearch)
            {
                var exclusive = ModelDb.MutuallyExclusiveModifiers.FirstOrDefault(set => set.Any(model => model.Id.Entry == chosen.Id));
                if (exclusive is not null)
                    modifiers = modifiers.Where(modifier => modifier.Id == chosen.Id || !exclusive.Any(model => modifier.Id == model.Id.Entry));
            }
            else if (chosen.Id is "DRAFT" or "SEALED_DECK" or "INSANITY")
                modifiers = modifiers.Where(modifier => modifier.Id is not ("DRAFT" or "SEALED_DECK" or "INSANITY"));
            modifiers = modifiers.Append(chosen);
        }
        ChangeSearchConfiguration(config with
        { Modifiers = modifiers.OrderBy(modifier => order.GetValueOrDefault(modifier, int.MaxValue)).ToArray() });
    }
}
