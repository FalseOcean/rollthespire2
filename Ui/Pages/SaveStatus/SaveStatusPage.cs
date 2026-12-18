using Godot;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Pages;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Pages.SaveStatus;

/// <summary>
/// Current game/save/environment inspector with an explicit compute-device probe. It consumes the RT2-owned
/// immutable RuntimeAuthorityEnvironment snapshot captured on the Godot main thread.
/// Fingerprint/baseline state is diagnostic/provenance evidence and never a Search gate.
/// </summary>
internal sealed partial class SaveStatusPage : MarginContainer, IAppPage
{
    private readonly ModRuntimeSnapshot _runtime;
    private readonly Label _pageTitle;
    internal readonly Button RecordsButton = WorkspacePalette.MainPanel.Button("");
    private readonly VBoxContainer _gameRows;
    private readonly Label _semanticSummary;
    private readonly Label _semanticMessage;
    private readonly VBoxContainer _semanticRows;
    private readonly Label _unlockSummary;
    private readonly Label _unlockMessage;
    private readonly VBoxContainer _unlockRows;
    internal bool Professional { get; set; }
    private readonly HSeparator _semanticDivider, _unlockDivider;
    private readonly VBoxContainer _deviceRows;
    private readonly List<(Button Header, Control Body, string Key)> _sections = new();
    private AssemblyFileComparison? _assemblyFileCheck;

    public SaveStatusPage(ModRuntimeSnapshot runtime)
    {
        _runtime = runtime ?? ModRuntimeSnapshot.NotInitialized;
        PageKey = AppPageKey.SaveStatus;
        Theme = MainPanelTheme.Create();
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        var root = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 12);
        _pageTitle = WorkspacePalette.MainPanel.Label(string.Empty, 28, heading: true);
        var heading = new HBoxContainer();
        root.AddChild(heading);
        _pageTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        heading.AddChild(_pageTitle);
        RecordsButton.Name = "SettingsRuntimeRecords";
        RecordsButton.Visible = false;
        RecordsButton.CustomMinimumSize = new(0, 38);
        heading.AddChild(RecordsButton);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        scroll.Name = "RuntimeStatusScroll";
        scroll.FollowFocus = true;
        var columns = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 16);
        WorkspacePalette.AddScrollContent(scroll, columns);
        VBoxContainer Column()
        {
            var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 12);
            columns.AddChild(column);
            return column;
        }
        var environment = Column();
        var comparison = Column();
        _gameRows = CreateSection(environment, Ui1TextKey.SaveStatusGameModelTitle);
        _deviceRows = CreateSection(environment, "ui1.devices.title");
        _semanticRows = CreateComparison(comparison, Ui1TextKey.SaveStatusSemanticTitle,
            out _semanticSummary, out _semanticMessage, out _semanticDivider);
        _unlockRows = CreateComparison(comparison, Ui1TextKey.SaveStatusUnlockTitle,
            out _unlockSummary, out _unlockMessage, out _unlockDivider);

        root.AddChild(scroll);
        AddChild(root);
    }

    public AppPageKey PageKey { get; }
    public Control View => this;
    internal Func<bool> SearchBusy { get; set; } = () => false;

    public void ApplyLocalization(IUiTextProvider uiText, IGameContentNameResolver contentNames)
    {
        _ = contentNames;
        _pageTitle.Text = uiText.Get(Ui1TextKey.SaveStatusTitle);

        RuntimeAuthorityEnvironmentSnapshot environment = RuntimeAuthorityEnvironment.Current;
        RuntimeAuthoritySnapshot authority = environment.Authority;
        RuntimeAuthorityInterpretation interpretation = environment.Interpretation;

        RebuildGameRows(uiText);
        RebuildDeviceRows(uiText);
        RebuildSemanticRows(uiText, authority, interpretation);
        RebuildUnlockRows(uiText, authority, interpretation);
        foreach (var section in _sections)
        {
            section.Header.Text = (section.Header.ButtonPressed ? "▾ " : "▸ ") + uiText.Get(section.Key);
            if (section.Key == Ui1TextKey.SaveStatusSemanticTitle)
                SetComparisonMode(section.Header, _semanticSummary, _semanticDivider, _semanticRows);
            if (section.Key == Ui1TextKey.SaveStatusUnlockTitle)
                SetComparisonMode(section.Header, _unlockSummary, _unlockDivider, _unlockRows);
        }
    }

    private static void SetComparisonMode(Button header, Label title, HSeparator divider, VBoxContainer rows)
    {
        bool hasDetails = rows.GetChildCount() > 0;
        header.Visible = divider.Visible = hasDetails;
        title.Visible = !hasDetails;
        rows.GetParent<Control>().Visible = hasDetails && header.ButtonPressed;
    }

    public void ApplyDisplayMode(AppDisplayMode mode) => _ = mode;

    private void RebuildDeviceRows(IUiTextProvider text)
    {
        ClearRows(_deviceRows);
        var identity = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        if (Professional)
        {
            AddKeyValue(_deviceRows, "CPU", identity.CpuIdentity);
            AddKeyValue(_deviceRows, text.Get("ui1.devices.cpu_usage"), text.Get("ui1.devices.cpu_available"));
            var cpu = CpuCostCalibration.DisplaySummary();
            if (cpu.Length == 0)
                AddKeyValue(_deviceRows, text.Get("ui1.devices.relative"), text.Get("ui1.devices.reference_default"));
            foreach (var row in cpu)
                AddKeyValue(_deviceRows, text.Format("ui1.devices.cpu_workers", row.Workers),
                    text.Format("ui1.devices.factor", 1 / row.Ratio, row.Samples));
        }
        AddKeyValue(_deviceRows, "GPU", identity.HasKnownGpu ? identity.GpuIdentity : text.Get("ui1.devices.unidentified"));
        _deviceRows.AddChild(new RolltheSpire2.Ui.Components.GpuInitializationPanel(text.LanguageCode, () => SearchBusy()));
        if (!Professional) return;
        var gpu = GpuCostCalibration.DisplaySummary();
        AddKeyValue(_deviceRows, text.Get("ui1.devices.relative"), gpu.Comparable > 0
            ? text.Format("ui1.devices.factor", 1 / gpu.Ratio, gpu.Comparable)
            : text.Get("ui1.devices.reference_default"));
        AddKeyValue(_deviceRows, text.Get("ui1.devices.recorded"), gpu.Recorded.ToString());
        AddKeyValue(_deviceRows, text.Get("ui1.devices.backend"), string.IsNullOrEmpty(identity.RenderingBackend) ? "—" : identity.RenderingBackend);
        var help = WorkspacePalette.MainPanel.Label(text.Get("ui1.devices.help"), 15, secondary: true);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _deviceRows.AddChild(help);
    }

    private void RebuildGameRows(IUiTextProvider uiText)
    {
        ClearRows(_gameRows);
        GameVersionDetection detection = _runtime.Detection;
        RuntimeVersionResolution compatibility = _runtime.Compatibility;
        AddKeyValue(_gameRows, uiText.Get(Ui1TextKey.SaveStatusGameVersion),
            detection.IsExact ? detection.DisplayVersion : uiText.Get(Ui1TextKey.SaveStatusGameVersionUnknown));
        AddKeyValue(_gameRows, uiText.Get(Ui1TextKey.SaveStatusTargetVersions),
            uiText.Format(Ui1TextKey.StableAndBetaGameVersions,
                RuntimeVersionCompatibility.SupportedStableVersion, RuntimeVersionCompatibility.SupportedBetaVersion));
        AddKeyValue(_gameRows, uiText.Get(Ui1TextKey.SaveStatusRulesVersion), RulesVersionText(uiText, compatibility),
            compatibility.IsReleaseSupported ? null : MainPanelTheme.Palette.Warning);

        var assembly = _runtime.AssemblyEvidence;
        string build = assembly.Build.Length > 0 ? assembly.Build : uiText.Get("ui1.save_status.rt2_build_unknown");
        AddKeyValue(_gameRows, uiText.Get("ui1.save_status.rt2_build"), build.Split('+', 2)[0]);
        if (!Professional) return;

        var compare = WorkspacePalette.MainPanel.Button(uiText.Get("ui1.save_status.rt2_check"), inset: true);
        compare.Name = "CheckRt2DiskBuild";
        compare.AddThemeFontSizeOverride("font_size", 16);
        compare.CustomMinimumSize = new(0, 36);
        compare.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _gameRows.AddChild(compare);
        var receipt = WorkspacePalette.MainPanel.Label(string.Empty, 15, secondary: true);
        receipt.Name = "Rt2DiskBuildReceipt";
        receipt.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _gameRows.AddChild(receipt);
        RefreshComparison();
        compare.Pressed += () =>
        {
            _assemblyFileCheck = assembly.CompareCurrentFile();
            RefreshComparison();
        };

        void RefreshComparison()
        {
            receipt.Visible = _assemblyFileCheck.HasValue;
            receipt.Text = _assemblyFileCheck switch
            {
                { Relation: AssemblyFileRelation.SameModule } => uiText.Get("ui1.save_status.rt2_check_same"),
                { Relation: AssemblyFileRelation.DifferentModule } =>
                    uiText.Get("ui1.save_status.rt2_check_different"),
                _ => uiText.Get("ui1.save_status.rt2_check_unknown")
            };
        }
    }

    private static string RulesVersionText(IUiTextProvider uiText, RuntimeVersionResolution compatibility)
    {
        string adaptedThrough = compatibility.RulesAdaptedThroughVersion;
        if (string.IsNullOrEmpty(adaptedThrough))
            return uiText.Get(Ui1TextKey.SaveStatusRulesUnavailable);

        string key = compatibility switch
        {
            { IsReleaseSupported: true } when compatibility.DetectedVersion == adaptedThrough => Ui1TextKey.SaveStatusRulesAdapted,
            { SupportKind: RuntimeVersionSupportKind.LatestKnownFallback } => Ui1TextKey.SaveStatusRulesFallback,
            { RuntimeAccepted: true } => Ui1TextKey.SaveStatusRulesOlder,
            _ => Ui1TextKey.SaveStatusRulesUnverified
        };
        return uiText.Format(key, adaptedThrough);
    }

    private void RebuildSemanticRows(
        IUiTextProvider uiText,
        RuntimeAuthoritySnapshot authority,
        RuntimeAuthorityInterpretation interpretation)
    {
        ClearRows(_semanticRows);
        _semanticSummary.Text = uiText.Get(Ui1TextKey.SaveStatusSemanticTitle);
        string differentDomains = string.Join(JsonUiTextProvider.CreateUi13(uiText.LanguageCode).Get("common.list_separator"),
            interpretation.DomainComparisons
                .Where(domain => domain.Status == RuntimeAuthorityDomainComparisonStatus.Mismatch)
                .Select(domain => LocalizeDomain(uiText, domain.Domain)));
        (_semanticMessage.Text, Color color) = interpretation.EnvironmentStatus switch
        {
            SemanticEnvironmentStatus.VerifiedVanillaMatch =>
                (uiText.Format(Ui1TextKey.SaveStatusSemanticVerified, interpretation.MatchedBaselineGameVersion), MainPanelTheme.Palette.Success),
            SemanticEnvironmentStatus.KnownBaselineMatchButGameVersionUnverified =>
                (uiText.Format(Ui1TextKey.SaveStatusSemanticCrossVersionMatch, interpretation.MatchedBaselineGameVersion), MainPanelTheme.Palette.Partial),
            SemanticEnvironmentStatus.SemanticMismatch when interpretation.SameGameVersionBaselineKnown =>
                (uiText.Format(Ui1TextKey.SaveStatusSemanticMismatchSameVersion, interpretation.ComparisonBaselineGameVersion,
                    differentDomains), MainPanelTheme.Palette.Warning),
            SemanticEnvironmentStatus.SemanticMismatch when differentDomains.Length > 0 =>
                (uiText.Format(Ui1TextKey.SaveStatusSemanticMismatchAllBaselines, differentDomains), MainPanelTheme.Palette.Warning),
            SemanticEnvironmentStatus.SemanticMismatch =>
                (uiText.Get(Ui1TextKey.SaveStatusSemanticMismatchUnknownVersion), MainPanelTheme.Palette.Warning),
            _ when !authority.Fingerprint.HasCompleteContent() =>
                (uiText.Get(Ui1TextKey.SaveStatusSemanticFingerprintIncomplete), MainPanelTheme.Palette.Unknown),
            _ =>
                (uiText.Get(Ui1TextKey.SaveStatusSemanticAwaitingBaseline), MainPanelTheme.Palette.Unknown)
        };
        _semanticMessage.AddThemeColorOverride("font_color", color);

        if (!Professional) return;
        foreach (string domain in RuntimeAuthorityDomains.Schema1SemanticDomains)
        {
            string label = LocalizeDomain(uiText, domain);
            string hash = authority.Fingerprint.GetDomainHash(domain);
            if (authority.FindSemanticDomain(domain) is not { AuthorityComplete: true } captured || string.IsNullOrWhiteSpace(hash))
            {
                AddKeyValue(_semanticRows, label, uiText.Get(Ui1TextKey.SaveStatusDomainUnavailable));
                continue;
            }

            var status = interpretation.DomainComparisons.FirstOrDefault(item => item.Domain == domain)?.Status;
            string state = uiText.Get(status switch
            {
                RuntimeAuthorityDomainComparisonStatus.Match => Ui1TextKey.SaveStatusDomainMatch,
                RuntimeAuthorityDomainComparisonStatus.Mismatch => Ui1TextKey.SaveStatusDomainMismatch,
                _ => Ui1TextKey.SaveStatusDomainCaptured
            });
            AddKeyValue(_semanticRows, label, uiText.Format(Ui1TextKey.SaveStatusDomainValue, state, captured.Count),
                status == RuntimeAuthorityDomainComparisonStatus.Mismatch ? MainPanelTheme.Palette.Warning : null);
        }
    }

    private void RebuildUnlockRows(
        IUiTextProvider uiText,
        RuntimeAuthoritySnapshot authority,
        RuntimeAuthorityInterpretation interpretation)
    {
        ClearRows(_unlockRows);
        _unlockSummary.Text = uiText.Get(Ui1TextKey.SaveStatusUnlockTitle);
        (_unlockMessage.Text, Color color) = interpretation.VanillaUnlockStatus switch
        {
            VanillaUnlockOverallStatus.Full => (uiText.Get(Ui1TextKey.SaveStatusUnlockFull), MainPanelTheme.Palette.Success),
            VanillaUnlockOverallStatus.Partial => (uiText.Get(Ui1TextKey.SaveStatusUnlockPartial), MainPanelTheme.Palette.Partial),
            _ => (uiText.Get(Ui1TextKey.SaveStatusUnlockUnknown), MainPanelTheme.Palette.Unknown)
        };
        _unlockMessage.AddThemeColorOverride("font_color", color);

        if (!Professional && interpretation.VanillaUnlockStatus != VanillaUnlockOverallStatus.Partial) return;
        if (interpretation.VanillaUnlockCoverage.Count > 0)
        {
            foreach (VanillaUnlockDomainCoverage coverage in interpretation.VanillaUnlockCoverage)
            {
                if (!Professional && coverage.IsFull) continue;
                string value = coverage.Complete
                    ? uiText.Format(Ui1TextKey.SaveStatusUnlockCoverage, coverage.Unlocked, coverage.VanillaUniverse)
                    : uiText.Get(Ui1TextKey.SaveStatusDomainUnavailable);
                AddKeyValue(_unlockRows, LocalizeDomain(uiText, coverage.Domain), value,
                    coverage.Complete && !coverage.IsFull ? MainPanelTheme.Palette.Partial : null);
            }
            return;
        }

        // Before the first Owner-verified baseline exists we do not call the runtime
        // all-unlocks universe "vanilla". Show source availability only, without turning
        // current mod-added unlockables into the definition of vanilla completion.
        foreach (RuntimeUnlockAuthorityDomainSnapshot domain in authority.UnlockAuthority)
        {
            RuntimeCurrentUnlockDomainSnapshot? current = authority.FindCurrentUnlockDomain(domain.Domain);
            string value = current is not null && current.StateComplete && domain.AuthorityComplete
                ? uiText.Format(Ui1TextKey.SaveStatusRuntimeUnlockCaptured, current.Count, domain.Count)
                : uiText.Get(Ui1TextKey.SaveStatusDomainUnavailable);
            AddKeyValue(_unlockRows, LocalizeDomain(uiText, domain.Domain), value);
        }
    }

    private static string LocalizeDomain(IUiTextProvider uiText, string domain) => domain switch
    {
        RuntimeAuthorityDomains.Characters => uiText.Get(Ui1TextKey.SaveStatusDomainCharacters),
        RuntimeAuthorityDomains.Cards => uiText.Get(Ui1TextKey.SaveStatusDomainCards),
        RuntimeAuthorityDomains.Relics => uiText.Get(Ui1TextKey.SaveStatusDomainRelics),
        RuntimeAuthorityDomains.Ancients => uiText.Get(Ui1TextKey.SaveStatusDomainAncients),
        RuntimeAuthorityDomains.Potions => uiText.Get(Ui1TextKey.SaveStatusDomainPotions),
        RuntimeAuthorityDomains.Events => uiText.Get(Ui1TextKey.SaveStatusDomainEvents),
        RuntimeAuthorityDomains.Bosses => uiText.Get(Ui1TextKey.SaveStatusDomainBosses),
        _ => domain
    };

    private VBoxContainer CreateSection(VBoxContainer parent, string key, Control? summary = null)
    {
        var panel = WorkspacePalette.MainPanel.InformationPanel(vertical: 10);
        parent.AddChild(panel);
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 8);
        panel.AddChild(section);
        var header = WorkspacePalette.MainPanel.CompactButton("", 36, 19);
        header.ToggleMode = true;
        header.ButtonPressed = true;
        header.Alignment = HorizontalAlignment.Left;
        WorkspacePalette.MainPanel.SetModeActive(header, false, horizontalPadding: 0);
        header.AddThemeStyleboxOverride("hover_pressed", header.GetThemeStylebox("hover"));
        section.AddChild(header);
        if (summary is not null) section.AddChild(summary);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 6);
        section.AddChild(body);
        header.Toggled += expanded =>
        {
            body.Visible = expanded;
            header.Text = (expanded ? "▾ " : "▸ ") + header.Text[2..];
        };
        _sections.Add((header, body, key));
        return body;
    }

    private VBoxContainer CreateComparison(VBoxContainer parent, string key, out Label title,
        out Label message, out HSeparator separator)
    {
        // The verdict remains readable when the player folds the domain counts.
        var summary = new VBoxContainer();
        summary.AddThemeConstantOverride("separation", 8);
        title = WorkspacePalette.MainPanel.Label("", 19, heading: true);
        message = WorkspacePalette.MainPanel.Label("", 17);
        message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        summary.AddChild(title);
        summary.AddChild(message);
        var details = CreateSection(parent, key, summary);
        separator = new HSeparator();
        MainPanelTheme.ApplySeparator(separator);
        details.AddChild(separator);
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 6);
        details.AddChild(rows);
        return rows;
    }

    private static void AddKeyValue(VBoxContainer rows, string key, string value, Color? valueColor = null)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 16);
        var keyLabel = WorkspacePalette.MainPanel.Label(key, 16, secondary: true);
        keyLabel.VerticalAlignment = VerticalAlignment.Top;
        keyLabel.CustomMinimumSize = new Vector2(184f, 0f);
        keyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var valueLabel = WorkspacePalette.MainPanel.Label(value, 16);
        valueLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        valueLabel.VerticalAlignment = VerticalAlignment.Top;
        valueLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (valueColor.HasValue) valueLabel.AddThemeColorOverride("font_color", valueColor.Value);
        row.AddChild(keyLabel);
        row.AddChild(valueLabel);
        rows.AddChild(row);
    }

    private static void ClearRows(VBoxContainer rows)
    {
        foreach (Node child in rows.GetChildren())
        {
            rows.RemoveChild(child);
            child.QueueFree();
        }
    }
}
