using Godot;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private string[]? _manualFamilyOrder;
    private IReadOnlyList<string> _automaticFamilyOrder = [];
    private IReadOnlyList<string> _plannedFamilyOrder = [];
    private IReadOnlySet<string> _denseFirstOrderUnits = new HashSet<string>();
    private bool _executionOrderPending = true;
    private string _executionOrderIssue = "";
    private OptionButton? _executionOrderMode;
    private Label? _executionOrderSummary, _executionOrderError;
    private VBoxContainer? _executionOrderRows;

    private string OrderText(string key) => _text.Get("workflow.execution_order." + key);

    private void BuildExecutionOrder(VBoxContainer sidebar)
    {
        var section = new VBoxContainer { Name = "SearchExecutionOrder", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        section.AddThemeConstantOverride("separation", 5); sidebar.AddChild(section);
        var heading = new HBoxContainer(); heading.AddThemeConstantOverride("separation", 8); section.AddChild(heading);
        var title = _p.Label(_text.Get("workflow.execution_order"), 15, true);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill; heading.AddChild(title);
        _executionOrderMode = ContextOptions(0, 0, 132); _executionOrderMode.Reparent(heading, false);
        _executionOrderMode.Name = "ExecutionOrderMode";
        _executionOrderMode.CustomMinimumSize = new(132, 36);
        _executionOrderMode.AddItem(OrderText("auto")); _executionOrderMode.AddItem(OrderText("manual"));
        _executionOrderMode.ItemSelected += index =>
        {
            if (_showResults || _persistence.Runtime.Receiving) return;
            _manualFamilyOrder = index == 0 ? null : (_plannedFamilyOrder.Count > 0 ? _plannedFamilyOrder : _automaticFamilyOrder).ToArray();
            _executionOrderIssue = "";
            InvalidateProbabilityPreview(); RenderExecutionOrder();
        };
        _executionOrderSummary = _p.Label("", 15, true);
        _executionOrderSummary.Name = "AutomaticExecutionOrder";
        _executionOrderSummary.AutowrapMode = TextServer.AutowrapMode.WordSmart; section.AddChild(_executionOrderSummary);
        _executionOrderRows = new VBoxContainer { Name = "ManualExecutionOrder", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _executionOrderRows.AddThemeConstantOverride("separation", 3); section.AddChild(_executionOrderRows);
        _executionOrderError = _p.Label("", 14, true);
        _executionOrderError.Name = "ExecutionOrderIssue";
        _executionOrderError.AutowrapMode = TextServer.AutowrapMode.WordSmart; section.AddChild(_executionOrderError);
        RenderExecutionOrder();
    }

    private void ApplyExecutionOrderPreview(WorkbenchProbabilityPreview preview)
    {
        _executionOrderPending = false;
        _automaticFamilyOrder = preview.AutomaticFamilyOrder;
        _plannedFamilyOrder = preview.FamilyOrder;
        _denseFirstOrderUnits = preview.DenseFirstOrderUnits;
        _executionOrderIssue = preview.OrderIssue;
        // The core reconciles removed/new conditions without running automatic
        // ordering over the player's surviving units or combining them anew.
        if (Professional && _manualFamilyOrder is not null && preview.OrderIssue.Length == 0)
            _manualFamilyOrder = preview.FamilyOrder.ToArray();
        RenderExecutionOrder();
    }

    private void PresentExecutionOrderFailure(string issue)
    {
        _executionOrderPending = false;
        _executionOrderIssue = issue;
        _automaticFamilyOrder = []; _plannedFamilyOrder = [];
        RenderExecutionOrder();
    }

    private string OrderUnitTitle(string key) => string.Join(" + ", key.Split('+').Select(id =>
    {
        if (id is FishingRodDrawResearch.Id or MerchantRelicCondition.Domain or MerchantPotionCondition.Domain or
            RolltheSpire2.Search.FamilyExecution.CustomOpeningCardFilter.Id) return FamilyTitle(id);
        string shortId = id.Split('.')[0];
        string? category = shortId switch { "N" => "neow", "A" => "ancients", "C" => "combat_rewards",
            "E" => "events", "R" => "relics", "S" => "shop", "T" => "transform", _ => null };
        return shortId.Length == 1 && "NACERTMVWS".Contains(shortId, StringComparison.Ordinal)
            ? shortId + " · " + (category is null ? FamilyTitle(shortId) : _text.Get("query.domain." + category)) : id;
    }));

    private bool OrderControlsDisabled => _showResults || _persistence.Runtime.Receiving;

    private void UpdateExecutionOrderAvailability()
    {
        if (_executionOrderMode is { } mode && GodotObject.IsInstanceValid(mode) &&
            (mode.Disabled != OrderControlsDisabled || mode.Visible != !_showResults))
            RenderExecutionOrder();
    }

    private void RenderExecutionOrder()
    {
        if (_executionOrderMode is null || !GodotObject.IsInstanceValid(_executionOrderMode) || _executionOrderRows is null) return;
        bool manual = _manualFamilyOrder is not null, running = _persistence.Runtime.Receiving;
        _executionOrderMode.Disabled = OrderControlsDisabled;
        _executionOrderMode.Visible = !_showResults;
        if (_showResults)
        {
            // This batch already has a plan. Never write its order into the next draft.
            _executionOrderPending = false;
            var plan = _persistence.ResultBatch?.Start is null ? null : _runEta?.Plan;
            _executionOrderRows.Hide();
            _executionOrderError!.Hide();
            _executionOrderSummary!.Show();
            _executionOrderSummary.Text = plan is null ? "—" : plan.ExecutionOrderUnits.Count == 0
                ? OrderText("empty")
                : string.Join(" → ", plan.ExecutionOrderUnits.Select(unit => OrderUnitTitle(FamilyExecutionCoordinator.FamilyOrderKey(unit))));
            return;
        }
        _executionOrderMode.Select(manual ? 1 : 0);
        var order = manual ? _manualFamilyOrder! : _automaticFamilyOrder;
        _executionOrderSummary!.Visible = !manual || order.Count == 0;
        _executionOrderSummary.Text = _executionOrderPending ? OrderText("pending") :
            order.Count == 0 ? OrderText("empty") : string.Join(" → ", order.Select(OrderUnitTitle));
        _executionOrderRows.Visible = manual && order.Count > 0;
        foreach (var child in _executionOrderRows.GetChildren()) { _executionOrderRows.RemoveChild(child); child.QueueFree(); }
        for (int index = 0; index < order.Count && manual; index++)
        {
            int position = index;
            var row = new HBoxContainer { Name = "ExecutionOrderUnit" + index, SizeFlagsHorizontal = SizeFlags.ExpandFill }; row.AddThemeConstantOverride("separation", 4);
            _executionOrderRows.AddChild(row);
            bool firstOnly = _denseFirstOrderUnits.Contains(order[index]);
            var title = _p.Label((index + 1) + ". " + OrderUnitTitle(order[index]) + (firstOnly ? " · " + OrderText("first") : ""), 15);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill; title.CustomMinimumSize = new(0, 30);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.AutowrapMode = TextServer.AutowrapMode.WordSmart; row.AddChild(title);
            var up = _p.CompactButton("↑", 30, 16); up.Name = "MoveOrderUp" + index; up.CustomMinimumSize = new(36, 30);
            up.TooltipText = ""; up.AccessibilityName = OrderText("up");
            up.Disabled = running || index == 0 || _denseFirstOrderUnits.Contains(order[index - 1]);
            up.Pressed += () => MoveExecutionOrder(position, -1); row.AddChild(up);
            var down = _p.CompactButton("↓", 30, 16); down.Name = "MoveOrderDown" + index; down.CustomMinimumSize = new(36, 30);
            down.TooltipText = ""; down.AccessibilityName = OrderText("down");
            down.Disabled = running || firstOnly || index == order.Count - 1;
            down.Pressed += () => MoveExecutionOrder(position, 1); row.AddChild(down);
        }
        _executionOrderError!.Visible = _executionOrderIssue.Length > 0;
        _executionOrderError.Text = _executionOrderIssue.Contains("DenseOnlyUnitMustBeFirst", StringComparison.Ordinal)
            ? OrderText("dense_first") : _text.Get("issues.estimate_failed");
    }

    private void MoveExecutionOrder(int index, int offset)
    {
        if (_persistence.Runtime.Receiving || _manualFamilyOrder is not { } current ||
            index < 0 || index >= current.Length || index + offset < 0 || index + offset >= current.Length) return;
        var reordered = current.ToArray();
        (reordered[index], reordered[index + offset]) = (reordered[index + offset], reordered[index]);
        _manualFamilyOrder = reordered; _plannedFamilyOrder = reordered;
        _executionOrderIssue = "";
        InvalidateProbabilityPreview(); RenderExecutionOrder();
    }
}
