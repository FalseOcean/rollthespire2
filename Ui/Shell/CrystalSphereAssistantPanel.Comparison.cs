using Godot;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class CrystalSphereAssistantPanel
{
    private Button _compareEntries = null!, _switchEntry = null!, _pauseComparison = null!;
    private VBoxContainer _entryComparison = null!;
    private readonly Label[] _entryTitle = new Label[2], _entryOutcome = new Label[2];

    private void BuildEntryComparison(HBoxContainer heading, VBoxContainer center)
    {
        _compareEntries = Button(heading, "", ToggleEntryComparison);
        _compareEntries.Name = "CrystalCompareEntries";
        _entryComparison = new VBoxContainer { Name = "CrystalEntryComparison", Visible = false };
        center.AddChild(_entryComparison);
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 20);
        _entryComparison.AddChild(columns);
        Label Line(Container parent, int size)
        {
            var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            label.AddThemeFontSizeOverride("font_size", size);
            parent.AddChild(label);
            return label;
        }
        for (int i = 0; i < 2; i++)
        {
            var side = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            columns.AddChild(side);
            _entryTitle[i] = Line(side, 19);
            _entryOutcome[i] = Line(side, 17);
        }
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        _entryComparison.AddChild(actions);
        var scope = Line(actions, 15);
        _labels.Add((scope, "entry_scope"));
        scope.Text = T("entry_scope");
        MainPanelTheme.SetColor(scope, "font_color", WorkspacePalette.MainPanel.Secondary);
        _pauseComparison = Button(actions, "", PauseComparison);
        _switchEntry = Button(actions, "", SwitchEntryPreview);
        _switchEntry.Name = "CrystalSwitchEntry";
        _entryComparison.AddChild(new HSeparator());
    }

    private void ToggleEntryComparison()
    {
        if (Calculation.Comparison != null) Calculation.EndComparison();
        else
        {
            if (!Calculation.CanCompare || !EnsureCurrentScene()) return;
            Calculation.CompareEntries();
        }
        Render();
    }

    private void PauseComparison()
    {
        if (!EnsureCurrentScene() || Calculation.Comparison is not { } other) return;
        if (other.Fault != null) Calculation.CompareEntries(retry:true);
        else other.SetPaused(!other.Paused);
        Render();
    }

    private void SelectPaymentBranch()
    {
        if (Calculation.Comparison == null) { BeginBranch(); return; }
        if (_branch.Selected != Calculation.Branch) SwitchEntryPreview();
    }

    private void SwitchEntryPreview()
    {
        if (!EnsureCurrentScene() || !Calculation.SwitchComparedEntry(keepComparing: true))
        {
            if (Calculation.Snapshot != null) _branch.Select(Calculation.Branch);
            return;
        }
        _branch.Select(Calculation.Branch);
        _guideStartFailed = false;
        InvalidatePresentation();
        Render();
    }

    private void RenderEntryComparison()
    {
        _compareEntries.Visible = Calculation.CanCompare;
        _compareEntries.Text = T(Calculation.Comparison == null ? "entry_compare" : "entry_close");
        if (Calculation.Comparison is not { } other || Calculation.Snapshot is not { Entry: { } terms } live) return;
        for (int i = 0; i < 2; i++)
        {
            bool main = i == Calculation.Branch;
            string mode = live.Branches[i].Mode;
            _entryTitle[i].Text = main ? string.Format(T("entry_current"), T(mode)) : T(mode);
            var projection = main ? Calculation.Projection : other.Projection;
            bool failed = main ? Calculation.ErrorKey != null : other.Fault != null;
            bool paused = main ? !Calculation.Running : other.Paused;
            _entryOutcome[i].Text = !terms.Available(mode) ? T("entry_blocked")
                : EntryPrice(mode, terms) + "\n" + EntryOutcome(mode, terms, projection, failed, paused);
        }
        _pauseComparison.Visible = other.CanRun || other.Fault != null;
        _pauseComparison.Text = T(other.Fault != null ? "entry_retry" : other.Paused ? "entry_resume" : "entry_pause");
        _switchEntry.Text = string.Format(T("entry_switch"), T(live.Branches[other.Branch].Mode));
        _switchEntry.Visible = other.Available;
        _switchEntry.Disabled = other.Projection.SelectedPlan == null;
    }

    private string EntryPrice(string mode, CrystalEntryTerms terms)
    {
        if (mode == "Three") return terms.Price == terms.Paid
            ? string.Format(T("entry_paid"), terms.Paid) : string.Format(T("entry_clamped"), terms.Price, terms.Paid);
        string debt = string.Format(T("entry_debt"), terms.DebtCards);
        if (terms.DebtGold != 0) debt += string.Format(T("entry_extra_gold"), terms.DebtGold);
        if (terms.DebtMaxHp != 0) debt += string.Format(T("entry_max_hp"), terms.DebtMaxHp);
        return debt;
    }

    private string EntryOutcome(string mode, CrystalEntryTerms terms, CrystalOptionProjection result, bool failed, bool paused)
    {
        if (result.SelectedPlan is not { } plan)
            return T(failed ? "entry_failed" : result.GoldComplete ? "entry_impossible" : paused ? "entry_paused" : "entry_pending");
        var board = plan.BoardOutcome;
        int change = (mode == "Three" ? -terms.Paid : terms.DebtGold) + board.Collected;
        string status = T(failed ? "entry_verified_error" : result.GoldComplete ? "entry_optimal" :
            paused ? "entry_verified_paused" : "entry_verified");
        if (board.RevealedCurse) status += T("entry_board_curse");
        if (!plan.RerollRewardIndices.IsEmpty) status += string.Format(T("reroll_count"), plan.RerollRewardIndices.Length);
        int sacrifices = plan.RewardActions.Count(a => a.Kind == CrystalRewardActionKind.Sacrifice);
        if (sacrifices > 0) status += string.Format(T("entry_sacrifices"), sacrifices);
        return status + "\n" + string.Format(T("entry_income"), board.Offered, board.Collected, change);
    }
}
