using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.PredictorRuntime;

internal sealed record ActivateOpeningModifier(int ModifierOrdinal) : PredictorInput;
internal sealed record SelectOpeningModifierCards(ImmutableArray<long> CardIds) : PredictorInput;

// One native activation either presents one group or generates one independent award.
// Number of groups, picks and copies are distinct (Specialized draws once).
internal sealed record OpeningCardAction(PredictorRewardPlan Recipe, int Groups, int Picks, int Copies)
{
    internal bool OffersSelection => Picks > 0;
    internal static OpeningCardAction? For(string source) => source switch
    {
        "DRAFT" => new(new(PredictorRewardKind.Card, CardCount: 3, NoUpgradeRoll: true), 10, 1, 1),
        "SEALED_DECK" => new(new(PredictorRewardKind.Card, CardCount: 30, NoUpgradeRoll: true,
            ForceRarityOddsChange: true), 1, 10, 1),
        "SPECIALIZED" or "INSANITY" or "ALL_STAR" => new(new(PredictorRewardKind.Card, CardCount: 1,
            Odds: PredictorCardOdds.Uniform, Colorless: source == "ALL_STAR", NoUpgradeRoll: true,
            NoCardPoolModifications: source == "ALL_STAR", NoRarityModification: true),
            source == "INSANITY" ? 30 : source == "ALL_STAR" ? 5 : 1, 0, source == "SPECIALIZED" ? 5 : 1),
        _ => null
    };
}

internal sealed partial class PredictorRun
{
    private int _openingModifierOrdinal;
    private int _draftPicks;
    internal ImmutableArray<PredictorCard> OpeningModifierCards { get; private set; } = [];
    internal int OpeningModifierCardsRequired { get; private set; }
    internal int? OpeningModifierOrdinal => Phase is PredictorPhase.OpeningModifier or PredictorPhase.OpeningModifierCards ? _openingModifierOrdinal : null;
    private static bool HasOpeningAction(PredictorRunModifier m) => OpeningCardAction.For(m.Key.Entry) is not null;

    private void BeginModifierOpening()
    {
        _openingModifierOrdinal = -1;
        ContinueModifierOpening();
    }

    private void ContinueModifierOpening()
    {
        OpeningModifierCards = []; OpeningModifierCardsRequired = 0;
        do { _openingModifierOrdinal++; }
        while (_openingModifierOrdinal < Context.Modifiers.Length && !HasOpeningAction(Context.Modifiers[_openingModifierOrdinal]));
        if (_openingModifierOrdinal == Context.Modifiers.Length)
        {
            if (_pendingFirstActHooks) { _pendingFirstActHooks = false; AfterRuntimeActEntered(); }
            Working = Working with { OpeningCompleted = true };
            CompleteNode();
        }
        else { Phase = PredictorPhase.OpeningModifier; _requestId++; }
    }

    private PredictorInputResult SubmitModifierOpening(PredictorInput input)
    {
        string source = Context.Modifiers[_openingModifierOrdinal].Key.Entry;
        var actionSpec = OpeningCardAction.For(source)!;
        if (Phase == PredictorPhase.OpeningModifierCards)
        {
            if (input is not SelectOpeningModifierCards select || select.CardIds.IsDefault ||
                select.CardIds.Length != OpeningModifierCardsRequired || select.CardIds.Distinct().Count() != select.CardIds.Length ||
                select.CardIds.Any(id => !OpeningModifierCards.Any(c => c.Id == id))) return PredictorInputResult.Invalid;
            foreach (long id in select.CardIds)
            {
                var card = OpeningModifierCards.Single(c => c.Id == id);
                Working = Working with { Cards = Working.Cards.Add(card) };
                Working = PredictorObtainSources.AddExistingCard(Context, Working, card);
            }
            Accept(new("OpeningModifierSelect:" + source, _openingModifierOrdinal, select.CardIds, null, null));
            if (source == "DRAFT" && ++_draftPicks < actionSpec.Groups) GenerateModifierGrid(actionSpec);
            else { RemovePandorasBoxFromBags(); ContinueModifierOpening(); }
            return PredictorInputResult.Accepted;
        }
        if (input is not ActivateOpeningModifier action || action.ModifierOrdinal != _openingModifierOrdinal) return PredictorInputResult.Invalid;
        Accept(new("OpeningModifier:" + source, _openingModifierOrdinal, [], null, null));
        if (actionSpec.OffersSelection)
        { _draftPicks = 0; GenerateModifierGrid(actionSpec); return PredictorInputResult.Accepted; }
        var state = Working;
        for (int i = 0; i < actionSpec.Groups; i++)
        {
            var cards = PredictorRewardGeneration.GenerateCards(Context, ref state, actionSpec.Recipe, isCardReward: false);
            if (source == "SPECIALIZED")
                for (int copy = 0; copy < actionSpec.Copies; copy++) state = PredictorObtainSources.CloneCardToDeck(Context, state, cards[0] with { FloorAdded = state.Position.Floor });
            else state = PredictorObtainSources.AddCard(Context, state, cards[0]);
        }
        Working = state;
        if (source == "INSANITY") RemovePandorasBoxFromBags();
        ContinueModifierOpening();
        return PredictorInputResult.Accepted;
    }

    private void GenerateModifierGrid(OpeningCardAction action)
    {
        var state = Working;
        var cards = PredictorRewardGeneration.GenerateCards(Context, ref state, action.Recipe, isCardReward: true);
        long nextId = state.NextInstanceId;
        OpeningModifierCards = cards.Select(c => c with { Id = nextId++, FloorAdded = state.Position.Floor }).ToImmutableArray();
        state = state with { NextInstanceId = nextId };
        Working = state;
        OpeningModifierCardsRequired = action.Picks;
        Phase = PredictorPhase.OpeningModifierCards; _requestId++;
    }

    private void RemovePandorasBoxFromBags()
    {
        var key = new ModelKey("RELIC", "PANDORAS_BOX");
        Working = Working with { PersonalBag = Working.PersonalBag.Remove(key), SharedBag = Working.SharedBag.Remove(key) };
    }

    private void AfterRuntimeActEntered()
    {
        foreach (var modifier in Context.Modifiers)
        {
            if (modifier.Key.Entry != "CURSED_RUN") continue;
            var pool = Context.Catalog!.ModifierCurseCards;
            if (pool.IsDefaultOrEmpty) throw new InvalidOperationException("PredictorModifierCursePoolMissing");
            (int selected, var state) = Working.Draw(PredictorStream.Niche, 0, pool.Length);
            Working = PredictorObtainSources.AddCard(Context, state, pool[selected]);
            Accept(new("CursedRunActEntered", Working.Deck[^1], [], null, null));
        }
    }
}
