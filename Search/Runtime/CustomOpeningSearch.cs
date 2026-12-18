using RolltheSpire2.Core.Rewards;
using System.Collections.Immutable;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal sealed record CustomOpeningPreview(IReadOnlyList<OpeningCardGroup> Groups, string? Issue)
{
    internal CustomRewardStart? Rewards { get; init; }
}

internal sealed record CustomRewardStart(PredictorContext Context, PredictorState AfterOffers, TrustedRootHashInput Input);

internal static partial class CustomOpeningSearch
{
    internal static SearchQueryEvaluation Evaluate(SearchModel model, TrustedRootHashInput input, CancellationToken token)
    {
        var query = model.CompiledSearch.NormalizedQuery;
        var config = query.CustomRun!;
        var party = model.CompiledSearch.Context.Party;
        var players = party?.Players ?? [model.Authority];
        bool? hasNeow = HasNeow(players);
        if (party == null) return ForSeat(model.Authority, query, config, input, hasNeow, token);
        var evaluations = query.Players.Select(p =>
            ForSeat(players[p.Slot], p.Conditions, config, input, hasNeow, token)).ToArray();
        return evaluations.Length == 0 ? SearchQueryEvaluation.Match() :
            ProductionExactSearchEvaluator.CombineIndependentEvaluations(evaluations);
    }

    internal static bool? HasNeow(IEnumerable<RuntimeContextAuthoritySnapshot> players)
    {
        var unlocks = players.Select(p => p.SupportEvidence.Unlock).ToArray();
        return unlocks.Any(u => !u.RevealedEpochs.IsDefault && u.RevealedEpochs.Contains("NEOW_EPOCH")) ? true :
            unlocks.All(u => u.Source != RequestFactSource.Unknown && u.Complete && !u.RevealedEpochs.IsDefault) ? false : null;
    }

    private static bool KnownRules(CustomRunSearchConfig config) =>
        string.Equals(config.BaseMode, "STANDARD", StringComparison.OrdinalIgnoreCase) &&
        config.Modifiers.All(m => PredictorSeedState.KnownModifier(m.Id));

    private static bool KnownStartingRelics([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] NeowEffectAuthoritySnapshot? effects) =>
        effects?.StartingRelics is { } relics && relics.Distinct().Count() == relics.Count &&
        relics.All(key => key.Category == BaseGameModelKeys.Categories.Relic &&
            ((effects.CapturedProfileId == Compatibility.RuntimeProfileId.Beta111 && StartingCombatRewardRules.Applies(key)) || key.Entry is
            "BURNING_BLOOD" or "RING_OF_THE_SNAKE" or "CRACKED_CORE" or "DIVINE_RIGHT" or "BOUND_PHYLACTERY" or "SONG_BOW"));

    private static (string Id, OpeningCardAction Action)[] OpeningActions(CustomRunSearchConfig config) =>
        config.Modifiers.Select(m => (m.Id, Action: OpeningCardAction.For(m.Id)))
            .Where(p => p.Action != null).Select(p => (p.Id, p.Action!)).ToArray();

    // Use the same ordered pools and starting-relic premises as GenerateOffers. Stop
    // at the first unresolved action: every later offer shares this seat's Rewards RNG.
    internal static IEnumerable<(string Source, OpeningCardAction Action, NeowEffectCardSnapshot[] Pool)>
        PrepareFilterPools(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config)
    {
        var effects = authority.EffectAuthority;
        if (!KnownRules(config) || !KnownStartingRelics(effects)) yield break;
        var context = CreateContext(authority, effects, "", config);
        var state = CreateState(context, authority, effects, 0, config);
        foreach (var (source, action) in OpeningActions(config))
        {
            var recipe = action.Recipe;
            if (PoolIssue(context, effects, recipe.Colorless, action.OffersSelection) != null) yield break;
            var pool = PredictorRewardGeneration.ResolveCardPool(context, state, ref recipe, action.OffersSelection)
                .Where(c => action.OffersSelection
                    ? c.Rarity is EffectCardRarity.Common or EffectCardRarity.Uncommon or EffectCardRarity.Rare
                    : c.Rarity is not (EffectCardRarity.Basic or EffectCardRarity.Ancient)).ToArray();
            if (pool.Length < recipe.CardCount) yield break;
            yield return (source, action, pool);
        }
    }

    internal static CustomOpeningPreview Preview(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config,
        TrustedRootHashInput input, bool? hasNeow)
    {
        if (!KnownRules(config)) return new([], "CustomRun.OpeningRulesUnknown");
        var actions = OpeningActions(config);
        if (actions.Length > 0 && hasNeow == null) return new([], "CustomRun.NeowEpochNotCaptured");
        bool noAward = actions.Length > 0 && hasNeow == false;
        var effects = authority.EffectAuthority;
        if (!KnownStartingRelics(effects)) return new([], noAward ? "CustomRun.NoOpeningAward" : "CustomRun.StartingRelicEffectsUnknown");
        var context = CreateContext(authority, effects, input.SeedIdentity, config);
        var state = CreateState(context, authority, effects, input.RootHash, config);
        var groups = new List<OpeningCardGroup>();
        var issue = noAward ? null : GenerateOffers(actions, config, effects, context, ref state, groups, default);
        return new(groups, noAward ? "CustomRun.NoOpeningAward" : issue)
        {
            Rewards = issue is null ? new(context, state, input) : null
        };
    }

    internal static SearchQueryEvaluation ForSeat(RuntimeContextAuthoritySnapshot authority, SearchQuery query,
        CustomRunSearchConfig config, TrustedRootHashInput input, bool? hasNeow, CancellationToken token)
    {
        var goals = query.CustomOpeningCardGoals ?? [];
        bool combat = query.HasCombatRewardConstraints || query.CombatRelicRewards != null;
        if (goals.Length == 0 && !combat) return SearchQueryEvaluation.Match();
        if (!KnownRules(config))
            return SearchQueryEvaluation.Unsupported("CustomRun.OpeningRulesUnknown");
        if (goals.Any(g => g == null || g.Cards == null || g.Cards.Any(c => c == null || c.Card.Category != "CARD" || c.Minimum < 1) ||
            g.MinimumRare < 0 || g.MinimumRare == 0 && g.Cards.Length == 0 ||
            g.CandidatesOnly && g.Source is not ("DRAFT" or "SEALED_DECK")))
            return SearchQueryEvaluation.Unsupported("CustomRun.InvalidOpeningGoal");
        if (goals.Any(g => g.Source != null && !config.Has(g.Source))) return SearchQueryEvaluation.NoMatch("CustomRun.OpeningSourceAbsent");
        var actions = OpeningActions(config);
        if (!combat && goals.All(g => g.Source != null) && actions.Length > 0)
        {
            int last = Array.FindLastIndex(actions, a => goals.Any(g => g.Source == a.Id));
            actions = actions.Take(last + 1).ToArray();
        }
        if (actions.Length == 0 || hasNeow == false)
        {
            if (goals.Length > 0) return SearchQueryEvaluation.NoMatch("CustomRun.NoOpeningAward");
            actions = [];
        }
        else if (hasNeow is null) return SearchQueryEvaluation.Unknown("CustomRun.NeowEpochNotCaptured");
        var effects = authority.EffectAuthority;
        if (!KnownStartingRelics(effects))
            return SearchQueryEvaluation.Unknown("CustomRun.StartingRelicEffectsUnknown");
        var preparation = GetOpeningPreparation(authority, config);
        var context = preparation.Context with { Seed = input.SeedIdentity };
        var state = preparation.Start(input.RootHash, combat);
        var groups = new List<OpeningCardGroup>();
        var rares = preparation.Rares;
        string? issue = GenerateOffers(actions, config, effects, context, ref state, groups, token, preparation);
        if (issue != null)
        {
            var completed = groups.Select(g => g.Source).ToHashSet();
            var known = goals.Where(g => g.Source != null && completed.Contains(g.Source)).ToArray();
            if (!CustomOpeningSelection.TryChoose(groups, known, rares, token, out _))
                return SearchQueryEvaluation.NoMatch("CustomRun.OpeningCardMinimaRejected:P" + (authority.PlayerSlotIndex + 1));
            return SearchQueryEvaluation.Unknown(issue);
        }
        if (!CustomOpeningSelection.TryChoose(groups, goals, rares, token, out var obtained))
            return SearchQueryEvaluation.NoMatch("CustomRun.OpeningCardMinimaRejected:P" + (authority.PlayerSlotIndex + 1));
        var opening = goals.Length == 0 ? SearchQueryEvaluation.Match() :
            SearchQueryEvaluation.Match(OpeningEvidence(groups, obtained, authority.PlayerSlotIndex + 1));
        if (!combat) return opening;

        string? combatIssue = PrepareCombat(authority, config, input, context, ref state, actions.Length > 0, out var inputs);
        if (combatIssue is not null) return SearchQueryEvaluation.Unknown(combatIssue);
        var awarded = obtained.Select((c,i) => c with { Id = state.NextInstanceId + i, FloorAdded = 1 }).ToImmutableArray();
        state = state with { OpeningCompleted = true, Cards = state.Cards.AddRange(awarded),
            Deck = state.Deck.AddRange(awarded.Select(c => c.Id)), NextInstanceId = state.NextInstanceId + awarded.Length };
        return ProductionExactSearchEvaluator.CombineIndependentEvaluations(opening, CustomCombatSearch.Evaluate(
            query, context, state, inputs, token, authority.AvailableCardIdentities, authority.PlayersCount > 1 ? authority.PlayerSlotIndex + 1 : 0));
    }

    // The standard modifiers consume the player's reward stream when generating
    // offers. Which of those cards the player takes does not change a later
    // monster reward pool or Vintage's first-act relic eligibility.
    internal static string? PreparePreviewRewards(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config,
        CustomOpeningPreview preview, out PredictorState state, out CustomCombatInputs inputs)
    {
        var start = preview.Rewards ?? throw new InvalidOperationException("CustomRun.OpeningUnavailable");
        state = start.AfterOffers with { OpeningCompleted = true };
        return PrepareCombat(authority, config, start.Input, start.Context, ref state, preview.Groups.Count > 0, out inputs);
    }

    private static string? PrepareCombat(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config,
        TrustedRootHashInput input, PredictorContext context, ref PredictorState state, bool openingDealt, out CustomCombatInputs inputs)
    {
        inputs = default;
        var effects = authority.EffectAuthority!;
        var unlock = authority.SupportEvidence.Unlock;
        if (context.Character.Entry == "IRONCLAD" && context.RevealedEpochs.IsDefaultOrEmpty &&
            (unlock.NumberOfRuns is null or 0) && (!unlock.Complete || unlock.NumberOfRuns == null))
            return "CustomRun.TutorialRewardPremiseMissing";
        inputs = new(PoolIssue(context, effects, colorless: false, reward: true),
            effects.HasExactPotions && effects.PotionPoolExact, true, effects.PotionGap == PotionGenerationGap.Options);
        if (config.Has("VINTAGE"))
        {
            if (!TryInitializeBags(authority, context, input, ref state))
            {
                inputs = inputs with { HasBag = false };
                return null;
            }
            if (config.Has("DEADLY_EVENTS")) state = Remove(state, new("RELIC", "JUZU_BRACELET"));
            if (openingDealt && config.ClearsStarterDeck)
                state = Remove(state, new("RELIC", "PANDORAS_BOX"));
        }
        return null;
    }

    private static string? GenerateOffers((string Id, OpeningCardAction Action)[] actions, CustomRunSearchConfig config,
        NeowEffectAuthoritySnapshot effects, PredictorContext context, ref PredictorState state,
        List<OpeningCardGroup> groups, CancellationToken token, OpeningPreparation? preparation = null)
    {
        int copies = config.Has("HOARDER") ? 3 : 1;
        foreach (var (source, action) in actions)
        {
            var pool = preparation?.Pool(source);
            var issue = pool == null ? PoolIssue(context, effects, action.Recipe.Colorless, action.OffersSelection) : pool.Issue;
            if (issue != null) return issue;
            for (int i = 0; i < action.Groups; i++)
            {
                token.ThrowIfCancellationRequested();
                var cards = pool == null || context.SearchPlayerCount <= 0
                    ? PredictorRewardGeneration.GenerateCards(context, ref state, action.Recipe, action.OffersSelection).ToArray()
                    : pool.Draw(context, ref state);
                groups.Add(new(source, cards, action.Picks, action.Copies * copies));
            }
        }
        return null;
    }

    private static SearchMatchEvidence[] OpeningEvidence(List<OpeningCardGroup> groups, List<PredictorCard> obtained, int seat)
    {
        var evidence = new List<SearchMatchEvidence>(groups.Count + 1);
        var acquired = obtained.Select(card => card.Key).ToArray();
        int offset = 0;
        foreach (var group in groups)
        {
            int count = (group.Picks == 0 ? group.Cards.Length : group.Picks) * group.Copies;
            evidence.Add(new("CustomRun.OpeningGroup", Ordinal: seat, OutcomeId: group.Source,
                OrderedOptionKeys: group.Cards.Select(card => card.Key).ToArray(),
                AcquisitionOrder: acquired[offset..(offset + count)], StreamDomain: "rewards"));
            offset += count;
        }
        evidence.Add(new("CustomRun.OpeningCards", Ordinal: seat, AcquisitionOrder: acquired, StreamDomain: "rewards"));
        return evidence.ToArray();
    }

    private static string? PoolIssue(PredictorContext context, NeowEffectAuthoritySnapshot effects, bool colorless, bool reward)
    {
        // A missing cost/keyword/upgrade description does not change the drawn
        // identity. Membership, native order, rarity and creation hooks do.
        if (effects.RewardCardOptionsUnobserved) return "CustomRun.CardFactoryOptionsUnobserved";
        if (colorless)
            return effects.HasCapturedIdentityFoundation && effects.ColorlessRewardPool != null &&
                (effects.ColorlessRewardIdentityPoolExact || effects.ColorlessRewardPoolExact) && effects.ColorlessRewardHooksNoOpExact ?
                null : "CustomRun.ColorlessCardPoolIncomplete";
        if (!effects.HasCapturedIdentityFoundation || !CombatRewardPoolRules.HasCardIdentities(effects) || !effects.CharacterRewardHooksNoOpExact)
            return "CustomRun.CharacterCardPoolIncomplete";
        if (reward && context.Modifiers.Any(m => m.Key.Entry == "CHARACTER_CARDS" && m.Character != context.Character &&
            (!context.Catalog!.CharacterPools.Any(p => p.Character == m.Character) ||
             !(effects.CustomCharacterCardPools?.Any(p => p.CharacterKey == m.Character) == true ||
               (effects.OtherCharacterIdentityPoolsExact || effects.OtherCharacterPoolsExact) && effects.OtherCharacterRewardHooksNoOpExact))))
            return "CustomRun.ExtraCharacterPoolUnavailable";
        return null;
    }

    private static PredictorContext CreateContext(RuntimeContextAuthoritySnapshot authority, NeowEffectAuthoritySnapshot effects,
        string seed, CustomRunSearchConfig config)
    {
        var character = authority.Character.CharacterKey;
        var own = (effects.CharacterRewardPool ?? []).ToImmutableArray();
        var others = (effects.OtherCharacterPools ?? []).Concat(effects.CustomCharacterCardPools ?? []).ToArray();
        var catalog = new PredictorCatalog(own, (effects.ColorlessRewardPool ?? []).ToImmutableArray())
        {
            AllCharacterCards = own.Concat(others.SelectMany(p => p.Cards)).DistinctBy(c => c.CardKey).ToImmutableArray(),
            CharacterPools = others.Select(p => new PredictorCharacterPool(p.CharacterKey, p.Cards.Select(c => c.CardKey).ToImmutableArray()))
                .Prepend(new(character, own.Select(c => c.CardKey).ToImmutableArray())).ToImmutableArray()
        };
        var unlock = authority.SupportEvidence.Unlock;
        return new(seed, authority.GameVersion, character, authority.Ascension, authority.CatalogFingerprint,
            authority.UnlockSnapshotFingerprint, unlock.RevealedEpochs, unlock.SeenEncounters, [],
            unlock.NumberOfRuns ?? authority.WorldAuthority?.EncounterNumberOfRuns ?? 0)
        {
            Catalog = catalog, SearchPlayerCount = authority.PlayersCount,
            PotionPool = effects.PotionOptionsUnobserved ? [] : (effects.PotionPool ?? []).Select(PredictorPotionOption.FromSnapshot).ToImmutableArray(),
            Modifiers = config.Modifiers.Select(m => new PredictorRunModifier(new("MODIFIER", m.Id),
                m.Character == null ? null : ModelKey.TryParseExact(m.Character, out var key) ? key : new("CHARACTER", m.Character))).ToImmutableArray()
        };
    }

    private static PredictorState CreateState(PredictorContext context, RuntimeContextAuthoritySnapshot authority,
        NeowEffectAuthoritySnapshot effects, ulong root, CustomRunSearchConfig config)
    {
        var streams = CreateStreams(context.RuntimeProfile, PredictorSeedState.Streams(context), authority.PlayerSlotIndex, root);
        return CreateStartingInventory(authority, effects, config, streams);
    }

    private static PredictorState CreateStartingInventory(RuntimeContextAuthoritySnapshot authority,
        NeowEffectAuthoritySnapshot effects, CustomRunSearchConfig config, ImmutableArray<PredictorStreamState> streams)
    {
        long next = 1;
        var deck = (config.ClearsStarterDeck ? [] : effects.OrderedDeck ?? [])
            .Select(c => PredictorInitialization.ToCard(c) with { Id = next++ }).ToImmutableArray();
        var relics = effects.StartingRelics!.Select(key => new PredictorRelic(next++, key, 1)).ToImmutableArray();
        return new(next, new(1, 1, "custom-opening"), effects.CurrentGold ?? 0, deck, deck.Select(c => c.Id).ToImmutableArray(),
            relics, Enumerable.Repeat<PredictorPotion?>(null, effects.PotionCapacity ?? (authority.Ascension >= 4 ? 2 : 3)).ToImmutableArray(),
            streams, new(CardRarityRules.InitialOffset, PotionDropRules.InitialChance), PredictorRelicBag.Empty(false), PredictorRelicBag.Empty(false));
    }

    private static bool TryInitializeBags(RuntimeContextAuthoritySnapshot authority, PredictorContext context,
        TrustedRootHashInput input, ref PredictorState state)
    {
        var effects = authority.EffectAuthority!;
        if (!effects.HasExactRelicBagSourcePools || authority.PlayersCount > 1 &&
            authority.WorldAuthority?.Beta109Generation is not { HasExactPartyRelicBags: true }) return false;
        var shuffled = NeowRewardGenerator.BuildSearchRelicBag(context.RuntimeProfile, input.RootHash, authority);
        var allowed = new List<NeowEffectRelicSnapshot>();
        foreach (var relic in shuffled)
        {
            bool? eligible = StandardOpeningRelicEligibility.AllowsCapsuleDrop(relic, authority);
            if (eligible == null) return false;
            if (eligible.Value) allowed.Add(relic);
        }
        // Vintage only pulls from the personal bag, then removes that key from
        // the shared bag. Shared draws never enter this first-room projection.
        var buckets = allowed.GroupBy(r => string.IsNullOrEmpty(r.RarityCode) ? r.Rarity.ToString() : r.RarityCode)
            .Select(g => new PredictorBagBucket(g.Key,g.Select(r => r.RelicKey).ToImmutableArray())).ToImmutableArray();
        state = state with { PersonalBag = new(false, [], buckets, []) };
        return true;
    }

    private static PredictorState Remove(PredictorState state, ModelKey relic) => state with
        { PersonalBag = state.PersonalBag.Remove(relic), SharedBag = state.SharedBag.Remove(relic) };
}
