using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using static RolltheSpire2.Search.Selectivity.CombatCardOpeningSupport;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class CombatRewardSearchEditor
{
    private void RefreshCardSupport(int ascension, int players, int seat, RuntimeContextAuthoritySnapshot? authority)
    {
        _draft.Ascension = ascension;
        var profiles = CardOpeningProfiles.Unknown;
        try
        {
            // Only this seat's authored opening affects the card support model.
            // Event, Shop, potion and unrelated relic-queue targets never enter it.
            SearchQuery opening = _authoredOpening(players, seat);
            if (_catalog?.CardSupportModelAvailable == true)
                profiles = ResolveCardOpenings(_runtime.Profile.ProfileId, opening, authority);
        }
        catch (InvalidOperationException)
        {
            // The N editor can be awaiting its captured pool during restoration.
            // Missing authority leaves C editable and does not imply impossibility.
        }
        _draft.CardOpenings = profiles;
        _draft.SupportContext = $"{_draft.Context}/{ascension}/{(int)profiles}/{_catalog?.CardSupportProofAvailable}";
    }

    internal IReadOnlyList<ModelKey> ResidualCandidates(int index)
    {
        if (index < 0 || index >= _draft.BattleRange || _catalog is null) return [];
        // A best-effort Mod model can inform the player, but cannot prove that a
        // candidate is impossible. Do not interpret unknown probability as zero.
        if (!_draft.CardSupportKnown || !_catalog.CardSupportProofAvailable) return _catalog.CardCandidates;
        EnsureCardSupportCache();
        if (_draft.CandidateResults.TryGetValue(index, out var cached)) return cached;

        ModelKey?[] slots = _draft.Slots.Take(_draft.BattleRange).ToArray();
        slots[index] = null;
        var siblings = slots.Where(k => k.HasValue).Select(k => k!.Value).ToHashSet(ModelKeyComparer.Instance);
        var categories = new Dictionary<(EffectCardRarity Rarity, EffectCardType Type, ModelKey? Sibling), bool>();
        var candidates = new List<ModelKey>();
        foreach (ModelKey key in _catalog.CardCandidates)
        {
            if (!_catalog.CardPickerMetadata.TryGetValue(key, out var metadata))
            { candidates.Add(key); continue; }
            // Unselected identities of the same rarity/type are exchangeable in
            // this support DP. Evaluate each category once, not every card.
            var category = (metadata.Rarity, metadata.CardType, siblings.Contains(key) ? (ModelKey?)key : null);
            if (!categories.TryGetValue(category, out bool possible))
            {
                slots[index] = key;
                categories[category] = possible = CheckCardTargets(slots) != CardSupport.Impossible;
            }
            if (possible) candidates.Add(key);
        }
        return _draft.CandidateResults[index] = candidates.ToArray();
    }

    private enum CardSupport { Unknown, Impossible, Standard, Wheel, Candy, Either, Both }

    private CardSupport SelectedCardSupport => CheckCardTargets(_draft.Slots.Take(_draft.BattleRange).ToArray());
    internal bool HasImpossibleCardSelection => SelectedCardSupport == CardSupport.Impossible;

    internal string CardFeasibilityNotice
    {
        get
        {
            if (_catalog is null) return string.Empty;
            var support = SelectedCardSupport;
            if (support == CardSupport.Unknown)
                return _text.Get("issues.opening_card_availability_unconfirmed");
            if (_catalog.CardSupportProofAvailable && ((_draft.CardOpenings & CardOpeningProfiles.Standard) != 0 ||
                support == CardSupport.Both && _draft.CardOpenings != CardOpeningProfiles.WheelAndCandy) &&
                support is CardSupport.Wheel or CardSupport.Candy or CardSupport.Either or CardSupport.Both)
            {
                string wheel = _names.Resolve(PrayerWheel, GameContentKind.Relic);
                string candy = _names.Resolve(StandardOpeningRelicEligibility.LastingCandy, GameContentKind.Relic);
                return support switch
                {
                    CardSupport.Either => _text.Format("issues.opening_card_either", wheel, candy),
                    CardSupport.Both => _text.Format("issues.opening_card_both", wheel, candy),
                    _ => _text.Format("issues.opening_card_one", support == CardSupport.Wheel ? wheel : candy)
                };
            }
            if (support == CardSupport.Impossible)
                return _catalog.CardSupportProofAvailable
                    ? _text.Get("editor.rewards.impossible")
                    : _text.Get("editor.rewards.mod_estimate");
            return _catalog.CardSupportProofAvailable ? string.Empty
                : _text.Get("editor.rewards.mod_unverified");
        }
    }

    private void EnsureCardSupportCache()
    {
        string context = $"{_draft.SupportContext}/{_draft.BattleRange}/{_draft.Unordered}/" +
            string.Join(",", _draft.Slots.Take(_draft.BattleRange).Select(k => k?.Serialized ?? "-"));
        if (_draft.CandidateContext == context) return;
        _draft.CandidateContext = context;
        _draft.SupportResults.Clear();
        _draft.CandidateResults.Clear();
    }

    private CardSupport CheckCardTargets(IReadOnlyList<ModelKey?> slots)
    {
        if (!_draft.CardSupportKnown || _catalog is null) return CardSupport.Unknown;
        EnsureCardSupportCache();
        string key = string.Join(",", slots.Select(k => k?.Serialized ?? "-"));
        if (_draft.SupportResults.TryGetValue(key, out var support)) return support;
        var pool = _catalog.CardCandidates.Where(_catalog.CardPickerMetadata.ContainsKey)
            .Select(k => (k, _catalog.CardPickerMetadata[k].Rarity, _catalog.CardPickerMetadata[k].CardType)).ToArray();
        // This finite support traversal reuses generation and distinct-battle
        // assignment. It never consumes a query probability estimate or changes
        // Search/Exact semantics, and never erases authored conditions.
        // A single opening must support the entire assignment, including
        // repeats and any earlier rarity reset. Never union individual slots.
        bool Supports(bool wheel, bool candy) =>
            (_draft.CardOpenings & Profile(wheel, candy)) != 0 &&
            CombatRewardProbabilityEstimator.CanAuthorCards(_draft.Ascension, pool, slots, _draft.Unordered, wheel, candy);
        if (Supports(false, false)) return _draft.SupportResults[key] = CardSupport.Standard;
        return _draft.SupportResults[key] = (Supports(true, false), Supports(false, true)) switch
        {
            (true, true) => CardSupport.Either,
            (true, false) => CardSupport.Wheel,
            (false, true) => CardSupport.Candy,
            _ => Supports(true, true) ? CardSupport.Both : CardSupport.Impossible
        };
    }
}
