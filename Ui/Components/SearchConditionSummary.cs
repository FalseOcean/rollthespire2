using RolltheSpire2.Ui.Workspace;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

// Shared condition presentation for presets and history. No query mutation or capture.
internal sealed partial class SearchConditionSummary : VBoxContainer
{
    private IUiTextProvider? _text;
    private ConditionText? _conditionText;
    private IGameContentNameResolver? _names;
    private VBoxContainer _summary => this;
    public void Bind(SearchPresetDefinition preset, string language, IGameContentNameResolver names)
    {
        foreach (bool _ in BindPresentation(preset, language, names)) { }
    }

    // The calling page owns enumeration/cancellation and the main-thread budget.
    // Keeping the iterator here preserves the shared condition text and structure.
    internal IEnumerable<bool> BindPresentation(SearchPresetDefinition preset, string language, IGameContentNameResolver names)
    {
        foreach (bool step in ClearPresentation()) yield return step;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 12);
        _text = JsonUiTextProvider.CreatePredictorUi13(language);
        _conditionText = new(_text, JsonUiTextProvider.CreateUi13(language), names);
        _names = names;
        foreach (bool step in BuildSemanticSummary(preset)) yield return step;
    }

    internal IEnumerable<bool> ClearPresentation() => ReleaseChildren(this);

    private static IEnumerable<bool> ReleaseChildren(Node parent)
    {
        while (parent.GetChildCount() > 0)
        {
            Node child = parent.GetChild(0);
            foreach (bool step in ReleaseChildren(child)) yield return step;
            parent.RemoveChild(child); child.QueueFree();
            yield return true;
        }
    }
    private string Local(string zh, string en) => _text?.LanguageCode.StartsWith("zh") == true ? zh : en;
    private IEnumerable<bool> BuildSemanticSummary(SearchPresetDefinition preset)
    {
        if (_text is null || _names is null) yield break;
        if (preset.Workbench is { } workbench)
        {
            foreach (bool step in BuildWorkbenchSummary(workbench)) yield return step;
            yield break;
        }
        _summary.AddChild(MainPanelTheme.Label(_text.Get("ui1.preset.intent_unresolved"), Ui1TextRole.Warning, true));
        yield return true;
        if (preset.UnresolvedAsset is { } unresolved)
        {
            var copy = new Button { Text = JsonUiTextProvider.CreateUi13(_text.LanguageCode).Get("issues.copy"),
                SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            MainPanelTheme.ApplyButton(copy);
            copy.Pressed += () => DisplayServer.ClipboardSet(unresolved.Issue);
            _summary.AddChild(copy);
            yield return true;
        }
    }

    private IEnumerable<bool> BuildWorkbenchSummary(WorkbenchSearchDraft draft)
    {
        if (draft.Players.Count == 0)
        {
            foreach (bool step in AddQuerySummary(draft.Query, Local("单人条件", "Solo conditions"), collection: draft.CombatRewardEditor?.ExcludedCollection)) yield return step;
        }
        else
        {
            foreach (bool step in AddQuerySummary(draft.Query, Local("整桌共享条件", "Shared party conditions"))) yield return step;
            foreach (WorkbenchPlayerDraft player in draft.Players)
            {
                string source = player.UnlockSource switch
                {
                    "AssumedFullyUnlocked" => Local("假定全解锁", "Assumed fully unlocked"),
                    "CapturedLocalProfile" => Local("本机进度", "Local progress"),
                    "CapturedLobbySlot" or "CurrentContext" => Local("读取当前上下文", "Read current context"),
                    _ => player.UnlockSource
                };
                string title = $"P{player.Slot + 1} · {_names!.Resolve(player.Character, GameContentKind.Character)} · {source}";
                PlayerOfferQuery? personal = draft.Query.Players.FirstOrDefault(p => p.Slot == player.Slot);
                if (personal is null)
                {
                    var text = JsonUiTextProvider.CreateUi13(_text?.LanguageCode ?? "en");
                    foreach (bool step in AddSummaryCard(title, [text.Get("issues.slot_conditions_unreadable")])) yield return step;
                    continue;
                }
                foreach (bool step in AddQuerySummary(personal.Conditions, title,
                    _conditionText!.OfferLines(personal), player.CombatRewardEditor?.ExcludedCollection)) yield return step;
            }
        }
    }

    private IEnumerable<bool> AddQuerySummary(SearchQuery query, string title, IEnumerable<string>? extra = null, CardCollectionSnapshot? collection = null)
    {
        foreach (bool step in AddSummaryCard(title, _conditionText!.QueryLines(query, extra, collection))) yield return step;
    }

    internal static IEnumerable<string> DescribeTransformation(TransformationAggregateCondition transform,
        IUiTextProvider text, IGameContentNameResolver names, bool compact = false)
    {
        var sourceCounts = transform.SourceCounts();
        bool scoped = transform.ResultRequirements.Count > 0;
        var requirements = scoped ? transform.ResultRequirements :
            [new(sourceCounts.Keys.ToArray(), transform.Predicate, transform.MinimumRareCount, transform.TargetMultiset)];
        foreach (var requirement in requirements)
        {
            var parts = new List<string>();
            if (scoped || transform.UsesAncient)
                parts.Add(JoinTargets(requirement.Sources, " + ", id =>
                {
                    var source = TransformationSearchEditor.RetainedSource(id);
                    var name = names.Resolve(source.Identity, id.StartsWith("E.", StringComparison.Ordinal) ? GameContentKind.Event : GameContentKind.Relic);
                    return source.IsAncient ? text.Format("query.ancient.act", transform.AncientAct) + " " + name : name;
                }, compact));
            if (requirement.TargetMultiset.Count > 0)
                parts.Add(JoinTargets(requirement.TargetMultiset, " + ", key => names.Resolve(key, GameContentKind.Card), compact));
            if (requirement.MinimumRareCount > 0)
                parts.Add(text.Format("query.transform.summary.rare_count", requirement.MinimumRareCount));
            if (requirement.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare)
            {
                long capacity = requirement.Sources.Sum(id => (long)sourceCounts.GetValueOrDefault(id));
                parts.Add(text.Format("query.transform.remaining_rare", capacity - requirement.TargetMultiset.Count));
            }
            yield return string.Join(" · ", parts);
        }
    }

    private IEnumerable<bool> AddSummaryCard(string title, IEnumerable<string> lines)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        MainPanelTheme.ApplyPanel(card, Ui1SurfaceRole.Input, 3f, 1, 8f);
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 3);
        column.AddChild(MainPanelTheme.Label(title, Ui1TextRole.Meta, true));
        card.AddChild(column); _summary.AddChild(card);
        yield return true;
        bool any = false;
        foreach (string line in lines)
        {
            any = true; column.AddChild(MainPanelTheme.Label(line, Ui1TextRole.Body, true));
            yield return true;
        }
        if (!any)
        {
            column.AddChild(MainPanelTheme.Label(_text!.Get(Ui1TextKey.SearchPresetSummaryEmpty), Ui1TextRole.Body, true));
            yield return true;
        }
    }

}
