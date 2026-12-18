using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Pages.Search.Editors;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private bool _refreshingEditorContexts;
    private readonly HashSet<string> _renderedEditorDomains = new(StringComparer.Ordinal);

    private void OpeningContextChanged()
    {
        if (_refreshingEditorContexts) return;
        using var observation = _editorInputs.Observe(_runtime);
        _renderedEditorDomains.Remove("combat");
        _renderedEditorDomains.Remove("relics");
        _renderedEditorDomains.Remove("transform");
        _renderedEditorDomains.Remove("ancient");
        RefreshCombatContext(render: _selectedDomain == "combat");
        if (!_multiplayer || _selectedDomain == "transform") RefreshTransformationContext(render: _selectedDomain == "transform");
    }

    private void EventQueueChanged()
    {
        if (!_refreshingEditorContexts)
        {
            _renderedEditorDomains.Remove("transform");
            _renderedEditorDomains.Remove("ancient");
            RefreshTransformationContext(render: _selectedDomain == "transform");
        }
    }

    private void AncientTransformationContextChanged()
    {
        if (_multiplayer || _refreshingEditorContexts) return;
        _renderedEditorDomains.Remove("transform");
        RefreshTransformationContext(render: _selectedDomain == "transform");
    }

    private bool RefreshEditorContexts(bool render = true)
    {
        if (OrdinarySearchUnavailable) return false;
        // A full refresh already owns the final C/T projections. Notifications
        // from intermediate Neow/party/event bindings must not render them again.
        using var observation = _editorInputs.Observe(_runtime);
        _refreshingEditorContexts = true;
        try
        {
            // Bind every semantic context now, but construct only the active
            // page's controls. Hidden-page layout is not an opening prerequisite.
            _renderedEditorDomains.Clear();
            if (RefreshAllEditorContexts(render: false))
            {
                if (render)
                {
                    RenderEditorDomain(_selectedDomain);
                    RefreshCustomConditionControls();
                }
                _boundEditorFreshness = _editorInputs.Freshness;
                return true;
            }
            return false;
        }
        finally { _refreshingEditorContexts = false; }
    }

    private void RenderEditorDomain(string domain)
    {
        if (OrdinarySearchUnavailable) return;
        if (domain == ResearchDomain)
        {
            if (_persistence.Preferences.ShowDeadSeedResearch) RenderEditorDomain(ResearchCacheKey);
            else BuildSavedResearchSummary();
            return;
        }
        // Offer constraints can change which openings supply combat cards.
        if (domain == ResearchNeowDomain) _renderedEditorDomains.Remove("combat");
        if (_renderedEditorDomains.Contains(domain)) return;
        using var observation = _editorInputs.Observe(_runtime);
        switch (domain)
        {
            case "neow":
                _neowEditor.Refresh(_language, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
                    _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
                    _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, sharedContext: ActiveEditorContext());
                break;
            case "combat": RefreshCombatContext(); break;
            case "shop": RefreshShopContext(); break;
            case "relics": RefreshRelicContext(); break;
            case "ancient":
                PositionDomainEditor(_ancientEditor, research: false);
                _ancientEditor.SetNeowResearchPage(false);
                RefreshAncientContext();
                _renderedEditorDomains.Remove(ResearchNeowDomain);
                break;
            case "events": RefreshEventContext(); break;
            case "transform": RefreshTransformationContext(); break;
            case "boss": case "map":
                RenderActInformationPage(domain == "map" ? ActInformationPage.Map : ActInformationPage.Boss, research: false);
                break;
            case ResearchNeowDomain:
                PositionDomainEditor(_ancientEditor, research: true);
                _ancientEditor.SetNeowResearchPage(true);
                RefreshAncientContext();
                _renderedEditorDomains.Remove("ancient");
                break;
            case ResearchEliteDomain: case ResearchEncounterDomain:
                RenderActInformationPage(domain == ResearchEliteDomain ? ActInformationPage.EliteResearch : ActInformationPage.EncounterResearch, research: true);
                break;
        }
        _renderedEditorDomains.Add(domain);
    }

    private void RenderActInformationPage(ActInformationPage page, bool research)
    {
        PositionDomainEditor(_actInformationEditor, research);
        _actInformationEditor.SetPage(page);
        _renderedEditorDomains.Remove("boss");
        _renderedEditorDomains.Remove("map");
        _renderedEditorDomains.Remove(ResearchEliteDomain);
        _renderedEditorDomains.Remove(ResearchEncounterDomain);
        if (!_multiplayer)
        {
            RefreshActInformationContext();
            return;
        }
        if (!TryEditorParty(out var party)) return;
        var union = _lobbyUnlocks.Take(_playerCount).All(u => u is not null)
            ? new MegaCrit.Sts2.Core.Unlocks.UnlockState(_lobbyUnlocks.Take(_playerCount)
                .Select(u => MegaCrit.Sts2.Core.Unlocks.UnlockState.FromSerializable(u!))).ToSerializable() : null;
        _actInformationEditor.Refresh(_language, _text, _seatCharacters[0], _partyAscension,
            _playerCount, 0, union, partyWorld: party?.World);
    }

    private bool RefreshAllEditorContexts(bool render)
    {
        // Never substitute a solo/partial capture after a failed party capture.
        if (!TryEditorParty(out var party)) return false;
        if (_multiplayer)
        {
            for (int seat = 0; seat < _playerCount; seat++)
            {
                _neowEditor.Refresh(_language, _seatCharacters[seat], _partyAscension, _playerCount, seat, _lobbyUnlocks[seat], render: false, sharedContext: EditorContextForSeat(seat));
            }
            _neowEditor.Refresh(_language, _seatCharacters[_seat], _partyAscension, _playerCount, _seat, _lobbyUnlocks[_seat], render: render, sharedContext: ActiveEditorContext());
            var union = _lobbyUnlocks.Take(_playerCount).All(u => u is not null)
                ? new MegaCrit.Sts2.Core.Unlocks.UnlockState(_lobbyUnlocks.Take(_playerCount).Select(u => MegaCrit.Sts2.Core.Unlocks.UnlockState.FromSerializable(u!))).ToSerializable() : null;
            _actInformationEditor.Refresh(_language, _text, _seatCharacters[0], _partyAscension, _playerCount, 0, union, render: render,
                partyWorld: party?.World);
            RefreshCombatContext(render);
            RefreshShopContext(render);
            RefreshRelicContext(render);
            RefreshAncientContext(render);
            RefreshEventContext(render);
            return true;
        }
        _neowEditor.Refresh(_language, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render, sharedContext: ActiveEditorContext());
        RefreshCombatContext(render);
        RefreshShopContext(render);
        RefreshRelicContext(render);
        RefreshAncientContext(render);
        RefreshEventContext(render);
        RefreshActInformationContext(render);
        RefreshTransformationContext(render: render);
        return true;
    }

    private void RefreshCombatContext(bool render = true)
    {
        _combatEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render, sharedContext: ActiveEditorContext());
    }

    private void RefreshShopContext(bool render = true)
    {
        _shopEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render, sharedContext: ActiveEditorContext());
    }

    private void RefreshRelicContext(bool render = true)
    {
        var opening = _multiplayer ? _neowEditor.ExportPartyConditions(_seat) : _neowEditor.ExportQuery();
        _relicEditor.HasDeclaredCapsuleContents = ExplicitOpeningRelicFacts.DeclaredCapsuleContents(opening).Length > 0;
        _relicEditor.Vintage = ActiveCustomRun?.Has("VINTAGE") == true;
        _relicEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render, sharedContext: ActiveEditorContext());
    }

    private void RefreshAncientContext(bool render = true)
    {
        if (!TryEditorParty(out var party)) return;
        _ancientEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render,
                partyAuthority: party?.Players[_seat], sharedContext: ActiveEditorContext());
    }

    private void RefreshEventContext(bool render = true)
    {
        if (!TryEditorParty(out var party)) return;
        _eventEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render,
                partyAuthority: party?.Players[_seat], sharedContext: ActiveEditorContext());
        _actInformationEditor.BindUnknownRoomPrefix(_eventEditor.UnknownRoomPrefix);
    }

    private void RefreshActInformationContext(bool render = true)
    {
        _actInformationEditor.Refresh(_language, _text, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
            _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
            _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null, render: render, sharedContext: ActiveEditorContext());
    }

    private void PickTransformationCards(IReadOnlyList<ModelKey> candidates, Action<ModelKey> selected)
    {
        int seat = _multiplayer ? _seat : 0;
        if (candidates.Count == 0 || !_neowEditor.TryTransformationPickerMetadata(seat, out var openingMetadata, out var openingMultiplayer)) return;
        var metadata = openingMetadata.ToDictionary(pair => pair.Key, pair => pair.Value, ModelKeyComparer.Instance);
        foreach (var pair in _eventEditor.TransformationCardPickerMetadata)
            metadata.TryAdd(pair.Key, pair.Value);
        var multiplayer = openingMultiplayer.Concat(_eventEditor.TransformationMultiplayerOnlyCards)
            .ToHashSet(ModelKeyComparer.Instance);
        var context = new CardPickerContext(candidates, metadata, true, "transformation-prototype");
        _objectPicker.Open(new(candidates, selected, RuntimeGameContentNameResolver.Create(_language), _text, _icons, _ => "Other",
            context, multiplayer, _multiplayer ? _playerCount : 1));
    }

    private PandoraRewardOpening PandoraOpeningForSeat(int seat)
    {
        if (_neowEditor.HasSelectedOpening(seat) || ActiveCustomRun?.ChangesRules == true) return default;
        var personal = _ancientEditor.NeowOfferConditions(seat) with
        {
            CombatCardRewards = _multiplayer ? _combatEditor.ExportPartyCondition(seat) : _combatEditor.ExportCondition(),
            CombatPotionRewards = _multiplayer ? _combatEditor.ExportPartyPotionCondition(seat) : _combatEditor.ExportPotionCondition(),
            CombatCardExclusion = _multiplayer ? _combatEditor.ExportPartyExclusionCondition(seat) : _combatEditor.ExportExclusionCondition()
        };
        if (!personal.HasCombatRewardConstraints) return default;
        return PandoraRewardOpening.For(WithRewardOpeningPreference(personal, _multiplayer ? seat : -1),
            EditorContextForSeat(seat)?.Authority, ActiveCustomRun);
    }

    private int? AutomaticPandoraCount(int seat, TransformationSearchSource source)
    {
        if (!_multiplayer) return _transformationEditor.GetAutomaticPandoraCount(source);
        var opening = OpeningTransformationContinuation.Initial(EditorParty()?.Players[seat].EffectAuthority);
        int prior = _eventEditor.TransformationSources(seat).Where(item =>
            item.HasIndependentResult && item.EventAct > 0 && item.EventAct < source.AncientAct).Sum(item => item.ResultCount);
        return TransformationSearchEditor.AutomaticPandoraCount(opening.BasicStrikeDefendCount,
            _neowEditor.ExplicitOpeningRelics(seat), prior);
    }

    private void RefreshTransformationContext(int? targetSeat = null, bool render = true)
    {
        int seat = targetSeat ?? (_multiplayer ? _seat : 0);
        if (_multiplayer)
        {
            _partyTransformations.Refresh(_language, _text, seat, _ancientEditor.TransformationSources().ToArray(),
                _neowEditor.AncientTransformationCardCandidates(seat), render,
                _ancientEditor.DeclaredTransformationSourceIds().ToHashSet(StringComparer.Ordinal));
            return;
        }
        var neow = _neowEditor.TransformationSources(seat);
        TransformationSearchSource[] sources = neow.Concat(_eventEditor.TransformationSources(seat))
            .Concat(_ancientEditor.TransformationSources()).ToArray();
        _transformationEditor.Refresh(_language, _text, seat, sources,
            _neowEditor.TransformationCardCandidates(seat).Concat(_eventEditor.TransformationCardCandidates).ToArray(), render,
            neow.Select(source => source.Id).Concat(_eventEditor.DeclaredTransformationSourceIds(seat))
                .Concat(_ancientEditor.DeclaredTransformationSourceIds()).ToHashSet(StringComparer.Ordinal),
            _editorInputs.StartingStrikeDefendCount(_soloCharacter), _neowEditor.ExplicitOpeningRelics(seat));
    }

    private void OpenTransformationSource(string sourceId)
    {
        if (_multiplayer && !TransformationSearchSource.IsAncientId(sourceId)) return;
        RefreshTransformationContext(render: false);
        CurrentTransformations.OpenSource(sourceId);
        SelectDomain("transform");
    }

}
