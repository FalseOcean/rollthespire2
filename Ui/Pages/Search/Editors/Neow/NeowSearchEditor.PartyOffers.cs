
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class NeowSearchEditor
{
    internal static string PartyUnsupportedText(ModelKey option, bool zh)
    {
        string? key = Core.Effects.PartyNeowAdmission.UnsupportedReason(option) switch
        {
            "Party.N.DeferredToT" => "issues.party_neow_transform_unsupported",
            "Party.N.NestedTransactionAndBagPropagationUnclosed" => "issues.party_neow_relic_effect_unconfirmed",
            "Party.N.MultiplayerOnlyCombinedPoolNotCaptured" => "issues.party_neow_combined_pool_unconfirmed",
            "Party.N.ConcreteDeckChoiceOrLaterParticipantHooksUnclosed" => "issues.party_neow_later_players_unconfirmed",
            _ => null
        };
        return key is null ? "" : JsonUiTextProvider.CreateUi13(zh ? "zh" : "en").Get(key);
    }
    private readonly Dictionary<int, HashSet<ModelKey>> _partyOffers = [];
    private readonly Dictionary<int, int> _partyModes = [];
    private readonly Dictionary<int, IReadOnlyList<Core.Effects.PartyNeowChoice>> _partyChoices = [];
    private int PartyMode => _partyModes.GetValueOrDefault(_activeSeat);
    internal global::RolltheSpire2.Search.Semantics.PlayerOfferQuery ExportPartyQuery(int slot)
    {
        if (_partyModes.GetValueOrDefault(slot) == 0) return new(slot, ExportPartyOffers(slot));
        var old = _draft;
        try
        {
            _draft = _partyCatalogDrafts[slot];
            var q = ExportQuery();
            int mode = _partyModes.GetValueOrDefault(slot);
            return new(slot, ExportPartyOffers(slot))
            {
                SelectedOption = mode == 0 || q.OpeningRoute is null ? null : new(q.OpeningRoute.RouteRelicKey,
                    mode == 2 ? Core.Effects.PartyNeowIntent.PremiseOnly : Core.Effects.PartyNeowIntent.ResultTarget,
                    _partyChoices.GetValueOrDefault(slot, [])),
                Results = mode == 1 ? q.StructuredOpeningEffects : []
            };
        }
        finally { _draft = old; }
    }
    internal void ImportPartyQuery(global::RolltheSpire2.Search.Semantics.PlayerOfferQuery player)
    {
        var old = _draft;
        try
        {
            _draft = _partyCatalogDrafts[player.Slot];
            ImportQuery(global::RolltheSpire2.Search.Semantics.SearchQuery.Empty with { OpeningRoute = player.SelectedOption is { } plan ? new(plan.Option) : null, StructuredOpeningEffects = player.Results });
            _partyModes[player.Slot] = player.SelectedOption is null ? 0 : player.SelectedOption.Intent == Core.Effects.PartyNeowIntent.PremiseOnly ? 2 : 1;
            _partyChoices[player.Slot] = player.SelectedOption?.Choices ?? [];
        }
        finally { _draft = old; }
    }
    internal ModelKeySetFilter ExportPartyOffers(int slot) => new([], _partyOffers.GetValueOrDefault(slot, []).OrderBy(k => k.Serialized).ToArray(), []);
    internal void ImportPartyOffers(int slot, ModelKeySetFilter condition)
    {
        if (condition.Any.Count != 0 || condition.Ban.Count != 0) throw new InvalidOperationException("Party.OfferEditorSupportsContainsAll");
        _partyOffers[slot] = condition.All.ToHashSet();
    }
    private void RenderPartyOffers()
    {
        _presentation.Begin();
        SearchEditorViewport.ClearPage(_body, keepViewports: PartyMode > 0); _body.Size = Size;
        var header = new VBoxContainer { Size = new(Size.X - 20, 0) };
        _body.AddChild(header);
        var modes = new HBoxContainer(); header.AddChild(modes);
        string[] labels = _language == "zh" ? new[] { "初始选项", "选择并筛选结果", "仅作为领取前提" } : new[] { "Initial offers", "Selected result", "Premise only" };
        for (int i = 0; i < labels.Length; i++)
        {
            int mode = i;
            var b = _p.Button(labels[i]); b.ToggleMode = true; b.ButtonPressed = PartyMode == i;
            _p.SetModeActive(b, PartyMode == i);
            b.Pressed += () => { _partyModes[_activeSeat] = mode; OpeningChanged?.Invoke(); RenderPartyOffers(); };
            modes.AddChild(b);
        }
        if (PartyMode > 0)
        {
            if (_runtime.Compatibility.UsesLegacyPartyPickupOrder)
                header.AddChild(_p.Label(_language == "zh" ? "参与玩家按 P1 → Pn 完整领取；其他玩家等待。" : "Participants complete pickups in slot order; others wait.", 16));
            if (_source is { } selectedOption)
            foreach (var domain in Core.Effects.PartyNeowAdmission.ChoiceDomains(selectedOption))
            {
                var picker = new OptionButton(); header.AddChild(picker);
                picker.AddItem(_language == "zh" ? "自动寻找共同选择" : "Find a joint choice", 0);
                if (domain.Skip) picker.AddItem(_language == "zh" ? "跳过" : "Skip", 1);
                for (int i = 0; i < domain.Count; i++) picker.AddItem((_language == "zh" ? "领取第 " : "Take #") + (i + 1), i + 2);
                var choice = _partyChoices.GetValueOrDefault(_activeSeat, []).SingleOrDefault(c => c.GroupId == domain.Id);
                picker.Select(picker.GetItemIndex(choice is null ? 0 : choice.Index + 2));
                SearchTooltip.Set(picker, domain.Id);
                picker.ItemSelected += index =>
                {
                    var choices = _partyChoices.GetValueOrDefault(_activeSeat, []).Where(c => c.GroupId != domain.Id).ToList();
                    int id = picker.GetItemId((int)index);
                    if (id != 0) choices.Add(new(domain.Id, id - 2));
                    _partyChoices[_activeSeat] = choices;
                    OpeningChanged?.Invoke();
                };
            }
            Source(_body, Size.X - 20, header);
            _presentation.Finish();
            return;
        }

        Text(_body, _language == "zh" ? $"P{_activeSeat + 1} · 初始 Neow 选项包含" : $"P{_activeSeat + 1} · Initial Neow offers contain", 0, 80, Size.X, 22, true);
        Text(_body, _language == "zh" ? "仅观察领取前选项；不选择或领取遗物。" : "Before pickup; no choice or acquisition is performed.", 0, 116, Size.X, 17);
        if (_catalog is null) { Text(_body, _problem, 0, 160, Size.X, 17); return; }
        if (!_partyOffers.TryGetValue(_activeSeat, out var selected)) _partyOffers[_activeSeat] = selected = [];
        var keys = _catalog.RouteRelics.Distinct().ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            var button = Button(_body, NameOf(key), (i % 3) * 224, 160 + (i / 3) * 48, 216,
                () => { if (!selected.Add(key)) selected.Remove(key); OpeningChanged?.Invoke(); RenderPartyOffers(); }, selected.Contains(key), 42);
            button.Disabled = !IdentityAllowed(key);
        }
    }
}
