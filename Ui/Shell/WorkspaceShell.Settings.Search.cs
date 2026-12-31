using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private CheckButton _persistentSearch = null!, _lowerSearchFps = null!, _showBlocked = null!;
    private OptionButton _searchMode = null!, _searchBatch = null!;
    private SpinBox _workerBudget = null!;
    private Button _workerAuto = null!;
    private LineEdit _originSeed = null!;
    private Button _applyOrigin = null!, _randomOrigin = null!;
    private Label _originStatus = null!;
    private bool _originEdited;

    private void BuildSearchPreferences(VBoxContainer section)
    {
        var store = _persistence!;
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 48);
        section.AddChild(columns);
        VBoxContainer Column()
        {
            var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 12);
            columns.AddChild(column);
            return column;
        }
        var behavior = Column();
        _persistentSearch = Toggle(behavior, "SettingsPersistentSearch", "settings.persistent_search.short",
            "settings.persistent_search.help", enabled =>
            {
                store.SetPersistentSearch(enabled);
                InRunPredictionLauncher.ApplyPreference(GetTree(), enabled || store.Preferences.ShowInRunPredictionEntry);
            });
        _lowerSearchFps = Toggle(behavior, "RunLowerFrameRate", "settings.search_fps.title",
            "settings.search_fps.help", store.SetLowerSearchFrameRate);
        _showBlocked = Toggle(behavior, "RunShowBlockedSeeds", "settings.seed_range.show_blocked",
            null, store.SetShowBlockedSeeds);

        var performance = Column();
        OptionButton Choice(string name, string title)
        {
            var field = new OptionButton { Name = name, CustomMinimumSize = new(310, 44),
                FitToLongestItem = false, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            StyleSettingChoice(field);
            SettingsRow(performance, title).AddChild(field);
            return field;
        }
        _searchMode = Choice("RunComputeMode", "workflow.compute_mode");
        _searchMode.AddItem("");
        _searchMode.AddItem("");
        _searchMode.ItemSelected += index =>
        {
            store.SetWorkbenchSearchMode(index == 1 ? "CPU" : "Auto");
            RefreshSearchPreferences();
        };
        _searchBatch = Choice("RunGpuBatch", "settings.gpu_root_batch.title");
        foreach (int size in GpuRootBatchSizes.Supported) _searchBatch.AddItem("", size);
        _searchBatch.ItemSelected += index => store.SetGpuRootBatchSize(_searchBatch.GetItemId((int)index));
        var workers = SettingsRow(performance, "settings.workers.title");
        _workerBudget = new SpinBox { Name = "RunWorkerBudget", MinValue = 1, MaxValue = 64, Step = 1,
            CustomMinimumSize = new(126, 44), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        StyleSettingsInput(_workerBudget.GetLineEdit());
        workers.AddChild(_workerBudget);
        _workerBudget.ValueChanged += value =>
        {
            store.SetSearchWorkerBudget((int)value);
            RefreshSearchPreferences();
        };
        _workerAuto = SettingsButton("workflow.plan.auto", () =>
        {
            store.SetSearchWorkerBudget(null);
            RefreshSearchPreferences();
        });
        _workerAuto.Name = "RunWorkerAuto";
        _workerAuto.ToggleMode = true;
        _workerAuto.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        workers.AddChild(_workerAuto);
        BuildSearchOrigin(section);
    }

    private void BuildSearchOrigin(VBoxContainer section)
    {
        var row = SettingsRow(section, "settings.origin.title");
        row.Name = "SearchOriginFields";
        _originStatus = _palette.Label("", 16, true);
        _originStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.GetChild<VBoxContainer>(0).AddChild(_originStatus);
        _originSeed = new LineEdit { Name = "RunOrigin", MaxLength = Beta110Profile.Instance.SeedLength,
            PlaceholderText = "000000000000", CustomMinimumSize = new(240, 44),
            SizeFlagsVertical = SizeFlags.ShrinkCenter };
        StyleSettingsInput(_originSeed);
        row.AddChild(_originSeed);
        _applyOrigin = SettingsButton("settings.origin.apply", () => ChangeOrigin(false));
        _randomOrigin = SettingsButton("settings.origin.random", () => ChangeOrigin(true));
        _applyOrigin.Name = "RunOriginApply";
        _randomOrigin.Name = "RunOriginRandom";
        foreach (var button in new[] { _applyOrigin, _randomOrigin })
        {
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            button.ClipText = false;
            row.AddChild(button);
        }
        _originSeed.TextChanged += _ => { _originEdited = true; RefreshSearchOrigin(); };
        _originSeed.TextSubmitted += _ => ChangeOrigin(false);
        row.VisibilityChanged += () => { if (!row.IsVisibleInTree()) _originEdited = false; };
    }

    private void ChangeOrigin(bool random)
    {
        var store = _persistence!;
        if (store.Runtime.HasSearchInFlight) return;
        if (random) store.RandomizePersistentOrigin();
        else if (_applyOrigin.Disabled || !store.TrySetPersistentOrigin(_originSeed.Text, out _, out _)) return;
        _originEdited = false;
        RefreshSearchOrigin();
    }

    private void RefreshSearchOrigin()
    {
        var store = _persistence!;
        var text = _settingsText!;
        bool busy = store.Runtime.HasSearchInFlight;
        bool manual = !store.AllowMappedCandidates && store.Cursor.Initialized;
        if (!_originEdited)
        {
            string current = manual ? store.CurrentNextCursorSeed : "";
            if (_originSeed.Text != current) _originSeed.Text = current;
        }
        bool valid = _originEdited && Beta110Profile.Instance.TryCanonicalizeSeed(_originSeed.Text, out _, out _);
        _originSeed.Editable = !busy;
        _applyOrigin.Disabled = busy || !valid;
        _randomOrigin.Disabled = busy;
        _originStatus.Text = busy ? text.Get("settings.origin.busy")
            : _originEdited ? text.Get(valid ? "settings.origin.pending" : "settings.origin.invalid")
            : manual ? text.Format("workflow.next_search_seed", store.CurrentNextCursorSeed)
            : text.Get("settings.origin.auto");
    }

    private void LocalizeSearchPreferences(IUiTextProvider text)
    {
        _searchMode.SetItemText(0, text.Get("workflow.plan.auto"));
        _searchMode.SetItemText(1, text.Get("workflow.plan.cpu"));
        for (int i = 0; i < _searchBatch.ItemCount; i++)
        {
            int size = _searchBatch.GetItemId(i);
            _searchBatch.SetItemText(i, text.Get(size == 0 ? "workflow.plan.auto" : $"settings.gpu_root_batch.limit_{size}"));
        }
    }

    private void RefreshSearchPreferences()
    {
        var store = _persistence!;
        var prefs = store.Preferences;
        _persistentSearch.SetPressedNoSignal(prefs.PersistentSearch);
        _lowerSearchFps.SetPressedNoSignal(prefs.LowerSearchFrameRate);
        _showBlocked.SetPressedNoSignal(prefs.ShowBlockedSeeds);
        _searchMode.Select(prefs.SearchMode == "CPU" ? 1 : 0);
        _searchBatch.Disabled = prefs.SearchMode == "CPU";
        _searchBatch.Select(_searchBatch.GetItemIndex(prefs.GpuRootBatchSize));
        if (_workerBudget.Value != store.SearchWorkers) _workerBudget.SetValueNoSignal(store.SearchWorkers);
        _workerAuto.SetPressedNoSignal(prefs.SearchWorkerBudget is null);
        RefreshSearchOrigin();
    }
}
