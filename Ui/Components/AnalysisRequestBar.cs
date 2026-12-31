using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Components;

/// <summary>
/// Single-line Predictor context toolbar. Seed text is committed reactively only
/// when the current runtime profile recognizes a complete legal seed. Intermediate
/// edit states remain local and do not invoke prediction.
/// </summary>
internal sealed partial class AnalysisRequestBar : PanelContainer
{
    private const int CharacterOverflowThreshold = 7;
    private readonly IRuntimeProfile _seedProfile;
    private readonly bool _showPartyPickupOrder;
    private readonly Label _seedLabel;
    private readonly LineEdit _seedInput;
    private readonly Button _copySeed;
    private readonly Button _randomSeed;
    private readonly Label _characterLabel;
    private readonly CharacterPoolIconSelector _characterPicker;
    private readonly ICharacterPoolIconProvider _characterIcons;
    private readonly Label _ascensionLabel;
    private readonly AscensionStepper _ascension;
    private readonly Label _unlockLabel;
    private readonly UnlockSummary _unlockSummary;
    private readonly Label _partySummary;
    private IUiTextProvider? _uiText;
    private bool? _allCharacterCardPoolsUnlocked;
    private string _committedSeed;
    private int _playersCount = SeedPredictionInputLimits.MinimumPlayers;
    private int _playerSlotIndex;
    private bool _suppressSeedSignals;
    private OptionButton? _railCharacter;
    private ModelKey[] _railKeys = [];
    private Label? _railTitle;
    internal readonly OptionButton EnvironmentPicker = new()
    {
        Name = "PredictorEnvironment", FitToLongestItem = false, ClipText = true,
        CustomMinimumSize = new Vector2(0, 38), SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    internal void SetCharacters(ModelKey[] keys, IGameContentNameResolver? names)
    {
        if (_railKeys.SequenceEqual(keys)) return;
        _railKeys = keys;
        _characterPicker.SetKeys(keys);
        if (_uiText is not null && names is not null)
            ApplyLocalization(_uiText, names, _uiText.Get(Ui1TextKey.MissingIconTooltip));
    }
    private Button? _railSolo, _railMulti;
    private OptionButton? _partyPlayer;
    private Button? _partyConfig;
    private int _capturedRunPlayerCount;
    private bool _busy;
    internal void SetCapturedRunParty(int count)
    {
        _capturedRunPlayerCount = count;
        bool captured = count > 0;
        if (_railSolo is not null) _railSolo.Disabled = captured;
        if (_railMulti is not null) _railMulti.Disabled = captured;
        if (_partyConfig is not null) _partyConfig.Disabled = captured;
        if (_railCharacter is not null) _railCharacter.Disabled = captured;
        _ascension.SetEnabled(!captured);
        SetBusy(_busy);
    }
    internal event Action<int>? PartyPlayerSelected;
    internal event Action<bool>? PartyModeSelected;
    internal event Action? PartyConfigurationRequested;
    internal void ConfigureParty(int count)
    {
        if (_partyPlayer is null) return;
        _partyPlayer.Clear(); _partyPlayer.Visible = count > 1;
        if (_partyConfig is not null) _partyConfig.Visible = count > 1;
        for (int slot = 0; slot < count; slot++) _partyPlayer.AddItem($"P{slot + 1}");
        _partyPlayer.Select(Math.Clamp(_playerSlotIndex, 0, Math.Max(0, count - 1)));
    }

    internal void SetPartyOpeningChoices(IReadOnlyDictionary<int, string> names)
    {
        if (_partyPlayer is null) return;
        for (int slot = 0; slot < _partyPlayer.ItemCount; slot++)
            _partyPlayer.SetItemText(slot, names.TryGetValue(slot, out var name) ? $"P{slot + 1} · {name}" : $"P{slot + 1}");
    }

    internal void SetCurrentPartyOpeningChoice(string name)
    {
        if (_partyPlayer is null || _playersCount <= 1) return;
        _partyPlayer.SetItemText(_playerSlotIndex, $"P{_playerSlotIndex + 1} · {name}");
        for (int slot = _playerSlotIndex + 1; slot < _partyPlayer.ItemCount; slot++)
            _partyPlayer.SetItemText(slot, $"P{slot + 1}");
    }

    internal void UseRail(IReadOnlyList<ModelKey> keys)
    {
        var old = GetChild<Control>(0); old.Hide();
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 12); AddChild(column);
        var palette = WorkspacePalette.MainPanel;
        _railTitle = palette.Label("", 15, true, heading: true); column.AddChild(_railTitle);
        EnvironmentPicker.AddThemeFontSizeOverride("font_size", 16);
        column.AddChild(EnvironmentPicker);
        var mode = new HBoxContainer { Name = "PredictorModeTabs" };
        mode.AddThemeConstantOverride("separation", 8); column.AddChild(mode);
        _railSolo = palette.Button(""); _railMulti = palette.Button("");
        foreach (var tab in new[] { _railSolo, _railMulti })
        {
            tab.CustomMinimumSize = new Vector2(0, 38);
            tab.AddThemeFontSizeOverride("font_size", 16);
            tab.ClipText = true;
            tab.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }
        _railSolo.SizeFlagsHorizontal = _railMulti.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _railSolo.Pressed += () => PartyModeSelected?.Invoke(false);
        _railMulti.Pressed += () => PartyModeSelected?.Invoke(true);
        palette.SetActive(_railSolo, true, horizontalPadding: 6);
        palette.SetActive(_railMulti, false, horizontalPadding: 6);
        mode.AddChild(_railSolo); mode.AddChild(_railMulti);
        _partyConfig = palette.Button(""); _partyConfig.Name = "PredictorPartyConfiguration";
        _partyConfig.CustomMinimumSize = new Vector2(0, 38);
        _partyConfig.AddThemeFontSizeOverride("font_size", 16);
        _partyConfig.ClipText = true;
        _partyConfig.Visible = false;
        _partyConfig.Pressed += () => PartyConfigurationRequested?.Invoke();
        column.AddChild(_partyConfig);
        _partyPlayer = new OptionButton { Name = "PredictorPlayer", Visible = false, FitToLongestItem = false,
            ClipText = true, CustomMinimumSize = new Vector2(0, 38) };
        _partyPlayer.ItemSelected += index => PartyPlayerSelected?.Invoke((int)index);
        column.AddChild(_partyPlayer);
        void Move(Control c, Node target) { c.GetParent().RemoveChild(c); target.AddChild(c); c.SizeFlagsHorizontal = SizeFlags.ExpandFill; }
        Move(_seedLabel, column); Move(_seedInput, column);
        _seedInput.CustomMinimumSize = new Vector2(0, 40); _seedInput.ExpandToTextLength = false;
        column.AddChild(BuildResultNavigation(palette));
        var actions = new HBoxContainer(); column.AddChild(actions);
        actions.AddThemeConstantOverride("separation", 8);
        Move(_copySeed, actions); Move(_randomSeed, actions);
        foreach (var action in new[] { _copySeed, _randomSeed })
        {
            action.CustomMinimumSize = new Vector2(0, 36);
            action.AddThemeFontSizeOverride("font_size", 16);
            action.ClipText = true;
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
            {
                var style = (StyleBox)action.GetThemeStylebox(state).Duplicate();
                style.ContentMarginLeft = style.ContentMarginRight = 6;
                action.AddThemeStyleboxOverride(state, style);
            }
        }
        column.AddChild(BuildMismatchEntry(palette));
        Move(_characterLabel, column);
        _railKeys = keys.ToArray(); _railCharacter = new OptionButton { Name = "PredictorCharacter", CustomMinimumSize = new Vector2(0, 40), FitToLongestItem = false };
        CharacterDropdownVisuals.Apply(_railCharacter);
        _railCharacter.ExpandIcon = true;
        _railCharacter.ClipText = true;
        _railCharacter.AddThemeConstantOverride("icon_max_width", 28);
        column.AddChild(_railCharacter);
        _railCharacter.ItemSelected += i =>
        {
            if ((ulong)i >= (ulong)_railKeys.Length) return;
            var key = _railKeys[(int)i];
            CharacterDropdownVisuals.SelectCurrent(_railCharacter, _railKeys, key);
            _characterPicker.Select(key, notify: true);
        };
        Move(_ascensionLabel, column); Move(_ascension, column);
        Move(_unlockLabel, column); Move(_unlockSummary, column); Move(_partySummary, column);
    }

    public AnalysisRequestBar(
        string initialSeed,
        IRuntimeProfile seedProfile,
        ICharacterPoolIconProvider characterPoolIcons,
        IReadOnlyList<ModelKey> characterKeys,
        bool showPartyPickupOrder)
    {
        _seedProfile = seedProfile ?? throw new ArgumentNullException(nameof(seedProfile));
        _showPartyPickupOrder = showPartyPickupOrder;
        _characterIcons = characterPoolIcons;
        _committedSeed = initialSeed.Trim();
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        MainPanelTheme.ApplyPanel(this, Ui1SurfaceRole.Card, 4f, 1, 9f);

        var toolbar = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        toolbar.AddThemeConstantOverride("separation", 9);

        _seedLabel = MainPanelTheme.Label(string.Empty, Ui1TextRole.Meta);
        _seedInput = new LineEdit
        {
            Text = initialSeed,
            CustomMinimumSize = new Vector2(270, 38),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin
        };
        MainPanelTheme.ApplyLineEdit(_seedInput);
        _copySeed = new Button
        {
            CustomMinimumSize = new Vector2(76, 38),
            Disabled = string.IsNullOrWhiteSpace(initialSeed)
        };
        MainPanelTheme.ApplyButton(_copySeed, Ui1ButtonRole.Secondary);
        _randomSeed = new Button { CustomMinimumSize = new Vector2(76, 38) };
        MainPanelTheme.ApplyButton(_randomSeed, Ui1ButtonRole.Secondary);

        _characterLabel = MainPanelTheme.Label(string.Empty, Ui1TextRole.Meta);
        _characterPicker = new CharacterPoolIconSelector(characterKeys, characterPoolIcons);
        Control characterHost;
        if (_characterPicker.RequiresHorizontalOverflow(CharacterOverflowThreshold))
        {
            var characterScroll = new ScrollContainer
            {
                CustomMinimumSize = new Vector2(
                    _characterPicker.PreferredViewportWidth(CharacterOverflowThreshold),
                    48),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
                VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            characterScroll.AddChild(_characterPicker);
            characterHost = characterScroll;
        }
        else
        {
            characterHost = _characterPicker;
        }

        _ascensionLabel = MainPanelTheme.Label(string.Empty, Ui1TextRole.Meta);
        _ascension = new AscensionStepper();
        _ascension.Configure(
            SeedPredictionInputLimits.MinimumAscension,
            SeedPredictionInputLimits.MaximumAscension,
            SeedPredictionInputLimits.MaximumAscension);
        _unlockLabel = MainPanelTheme.Label(string.Empty, Ui1TextRole.Meta);
        _unlockSummary = new UnlockSummary();
        _partySummary = MainPanelTheme.Label(string.Empty, Ui1TextRole.Muted);
        _partySummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _partySummary.Visible = false;

        toolbar.AddChild(_seedLabel);
        toolbar.AddChild(_seedInput);
        toolbar.AddChild(_copySeed);
        toolbar.AddChild(_randomSeed);
        toolbar.AddChild(NewGroupGap());
        toolbar.AddChild(_characterLabel);
        toolbar.AddChild(characterHost);
        toolbar.AddChild(NewGroupGap());
        toolbar.AddChild(_ascensionLabel);
        toolbar.AddChild(_ascension);
        toolbar.AddChild(NewGroupGap());
        toolbar.AddChild(_unlockLabel);
        toolbar.AddChild(_unlockSummary);
        toolbar.AddChild(_partySummary);
        toolbar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        AddChild(toolbar);

        _seedInput.TextChanged += HandleSeedTextChanged;
        _copySeed.Pressed += () => CopySeedRequested?.Invoke(_seedInput.Text?.Trim() ?? string.Empty);
        _randomSeed.Pressed += () => RandomSeedRequested?.Invoke();
        _characterPicker.SelectionChanged += _ => ContextChanged?.Invoke(CurrentReactiveDraft);
        _ascension.ValueChanged += _ => ContextChanged?.Invoke(CurrentReactiveDraft);
        _characterPicker.Select(default, notify: false);
    }

    public event Action<AnalysisRequestDraft>? SubmitRequested;
    public event Action<AnalysisRequestDraft>? ContextChanged;
    public event Action<string>? CopySeedRequested;
    public event Action? RandomSeedRequested;
    public event Action<string>? InvalidSeedEdited;
    public event Action? CommittedSeedRestored;

    public AnalysisRequestDraft CurrentDraft => BuildDraft(_committedSeed);
    public AnalysisRequestDraft CurrentReactiveDraft => BuildDraft(_committedSeed);
    public string CommittedSeed => _committedSeed;
    internal bool HasValidVisibleSeed => ProfileSeedRules.TryCanonicalizePredictionSeed(_seedProfile, _seedInput.Text, out var canonical, out _) && canonical == _committedSeed;
    public bool? AllCharacterCardPoolsUnlocked => _allCharacterCardPoolsUnlocked;

    public void ApplyLocalization(
        IUiTextProvider uiText,
        IGameContentNameResolver contentNames,
        string missingIconTooltip)
    {
        _uiText = uiText;
        _seedLabel.Text = uiText.Get(Ui1TextKey.Seed);
        _seedInput.PlaceholderText = uiText.Get(UiTextKey.SeedPlaceholder);
        _copySeed.Text = uiText.Get(Ui1TextKey.CopySeed);
        _randomSeed.Text = uiText.Get(Ui1TextKey.RandomSeed);
        _previousSearchSeed.AccessibilityName = uiText.Get("predictor.search_seed.previous");
        _nextSearchSeed.AccessibilityName = uiText.Get("predictor.search_seed.next");
        _reportMismatch.Text = uiText.Get("predictor.search_seed.report_mismatch");
        _characterLabel.Text = uiText.Get(Ui1TextKey.Character);
        _ascensionLabel.Text = uiText.Get(Ui1TextKey.Ascension);
        _unlockLabel.Text = uiText.Get(Ui1TextKey.UnlockContext);
        UpdateUnlockSummary();
        UpdatePartySummary();
        _characterPicker.Build(_characterPicker.SelectedKey, contentNames, missingIconTooltip);
        if (_railCharacter is not null)
        {
            _railTitle!.Text = uiText.Get("predictor.context");
            _railSolo!.Text = uiText.Get("predictor.solo"); _railMulti!.Text = uiText.Get("predictor.multiplayer");
            _partyConfig!.Text = uiText.Get("predictor.party.configure");
            _railCharacter.Clear();
            foreach (var key in _railKeys) _railCharacter.AddIconItem(_characterIcons.Resolve(key).Texture, contentNames.Resolve(key, GameContentKind.Character));
            CharacterDropdownVisuals.SelectCurrent(_railCharacter, _railKeys, _characterPicker.SelectedKey);
        }
    }

    public void SetUnlockState(bool? allCharacterCardPoolsUnlocked)
    {
        _allCharacterCardPoolsUnlocked = allCharacterCardPoolsUnlocked;
        UpdateUnlockSummary();
    }

    public void SetSeedText(string seed, bool commit)
    {
        string value = seed ?? string.Empty;
        if (commit && ProfileSeedRules.TryCanonicalizePredictionSeed(_seedProfile, value, out string canonical, out _))
        {
            value = canonical;
            _committedSeed = canonical;
        }
        else if (commit)
        {
            _committedSeed = value.Trim();
        }
        SetSeedInputWithoutSignal(value);
        _copySeed.Disabled = string.IsNullOrWhiteSpace(value);
    }

    public void CommitSeed(string seed)
    {
        string value = seed?.Trim() ?? string.Empty;
        if (ProfileSeedRules.TryCanonicalizePredictionSeed(_seedProfile, value, out string canonical, out _))
        {
            value = canonical;
        }
        _committedSeed = value;
        SetSeedInputWithoutSignal(value);
        _copySeed.Disabled = string.IsNullOrWhiteSpace(value);
    }

    public void SetContext(
        ModelKey characterKey,
        int ascension,
        int playersCount,
        int playerSlotIndex,
        bool notify)
    {
        if (_capturedRunPlayerCount > 0)
        {
            if (playersCount != _capturedRunPlayerCount || playerSlotIndex < 0 || playerSlotIndex >= playersCount)
                throw new InvalidOperationException("RunPredictionPlayerContextMismatch");
            _playersCount = playersCount;
            _playerSlotIndex = playerSlotIndex;
        }
        else
        {
            _playersCount = Math.Clamp(playersCount, SeedPredictionInputLimits.MinimumPlayers, SeedPredictionInputLimits.MaximumPlayers);
            _playerSlotIndex = Math.Clamp(playerSlotIndex, 0, Math.Max(0, _playersCount - 1));
        }
        if (_partyPlayer is { ItemCount: > 0 }) _partyPlayer.Select(Math.Min(_playerSlotIndex, _partyPlayer.ItemCount - 1));
        _characterPicker.Select(characterKey, notify: false);
        if (_railCharacter is { ItemCount: > 0 })
            CharacterDropdownVisuals.SelectCurrent(_railCharacter, _railKeys, _characterPicker.SelectedKey);
        _ascension.SetValue(ascension, notify: false);
        UpdatePartySummary();
        if (notify)
        {
            ContextChanged?.Invoke(CurrentReactiveDraft);
        }
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _copySeed.Disabled = string.IsNullOrWhiteSpace(_seedInput.Text);
        _randomSeed.Disabled = busy || _capturedRunPlayerCount > 0;
        _seedInput.Editable = !busy && _capturedRunPlayerCount == 0;
        RefreshResultNavigation();
    }

    private void HandleSeedTextChanged(string text)
    {
        if (_suppressSeedSignals)
        {
            return;
        }
        _copySeed.Disabled = string.IsNullOrWhiteSpace(text);
        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(_seedProfile, text, out string canonical, out _))
        {
            InvalidSeedEdited?.Invoke(text);
            return;
        }
        if (string.Equals(canonical, _committedSeed, StringComparison.Ordinal))
        {
            CommittedSeedRestored?.Invoke();
            return;
        }

        _committedSeed = canonical;
        if (!string.Equals(text, canonical, StringComparison.Ordinal))
        {
            SetSeedInputWithoutSignal(canonical);
        }
        SubmitRequested?.Invoke(BuildDraft(canonical));
    }

    private void SetSeedInputWithoutSignal(string value)
    {
        _suppressSeedSignals = true;
        try
        {
            _seedInput.Text = value;
            _seedInput.CaretColumn = value.Length;
        }
        finally
        {
            _suppressSeedSignals = false;
        }
    }

    private AnalysisRequestDraft BuildDraft(string seed) => new(
        seed,
        _characterPicker.SelectedKey,
        _ascension.Value,
        _playersCount,
        _playerSlotIndex);

    private void UpdateUnlockSummary()
    {
        if (_uiText is null)
        {
            return;
        }

        string text = _allCharacterCardPoolsUnlocked switch
        {
            true => _uiText.Get(Ui1TextKey.UnlockFull),
            false => _uiText.Get(Ui1TextKey.UnlockPartial),
            null => _uiText.Get(Ui1TextKey.UnlockUnknown)
        };
        _unlockSummary.Bind(text, _uiText.Get(Ui1TextKey.UnlockTooltip), _allCharacterCardPoolsUnlocked);
    }

    private void UpdatePartySummary()
    {
        if (_railSolo is not null)
        {
            var palette = WorkspacePalette.MainPanel;
            palette.SetActive(_railSolo, _playersCount == 1, horizontalPadding: 6);
            palette.SetActive(_railMulti!, _playersCount > 1, horizontalPadding: 6);
        }
        if (_playersCount <= 1)
        {
            _partySummary.Visible = false;
            _partySummary.Text = string.Empty;
            return;
        }
        _partySummary.Visible = true;
        _partySummary.Text = _uiText is null
            ? $"P{_playerSlotIndex + 1}/{_playersCount}"
            : _uiText.Format(Ui1TextKey.AnalysisPlayerContext, _playerSlotIndex + 1, _playersCount);
        if (_showPartyPickupOrder && _uiText is not null)
            _partySummary.Text += "\n" + _uiText.Format("predictor.party.order", _playersCount);
    }

    private static Control NewGroupGap() => new()
    {
        CustomMinimumSize = new Vector2(10f, 0f),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
}
