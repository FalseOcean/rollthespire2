using RolltheSpire2.Core.Authority;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Search.Semantics;

internal static class CustomWorldRules
{
    internal static bool ClearsDeck(CustomRunSearchConfig? config) =>
        config?.ClearsStarterDeck == true;

    internal static bool CanReuseVanillaFamilies(SearchContext context) =>
        context.AppliedCustomRun is { ChangesRules: true } config && CustomRunPredicates.Unsupported(config) == null &&
        context.Detection.NormalizedVersion is (RuntimeVersionCompatibility.Beta114Version or RuntimeVersionCompatibility.Beta115Version) &&
        context.Authority.IsVanilla && (context.Party?.Players.All(p => p.IsVanilla) ?? true);

    internal static bool PreservesOrdinaryUnknownRooms(SearchContext context) =>
        !MayOverrideUnknownRooms(context) && context.AppliedCustomRun?.Has("DEADLY_EVENTS") != true;

    internal static bool PreservesOrdinaryCombatRewards(SearchContext context, SearchQuery query)
    {
        if (context.AppliedCustomRun is not { ChangesRules: true } config) return true;
        // Ordinary C starts from the untouched personal Rewards stream and uses
        // standard card/potion generation, including between-battle advancement.
        if (!context.Authority.IsVanilla || config.Modifiers.Any(m => CustomRunPredicates.GivesCards(m.Id) ||
            m.Id is "VINTAGE" or "BIG_GAME_HUNTER" || m.Id == "CHARACTER_CARDS" &&
            m.Character != context.CharacterKey.Entry)) return false;
        if (config.Has("MIDAS") && query.LegacyCombatRewardConstraints.Any(c => c.MinimumGold.HasValue || c.MaximumGold.HasValue))
            return false;
        var unlock = context.Authority.SupportEvidence.Unlock;
        return context.CharacterKey.Entry != "IRONCLAD" || unlock.NumberOfRuns is > 0 || !unlock.RevealedEpochs.IsDefaultOrEmpty;
    }

    internal static bool MayOverrideUnknownRooms(SearchContext context) =>
        context.AppliedCustomRun != null && EncounterRunCount(context) is not > 0;

    private static int? EncounterRunCount(SearchContext context) =>
        context.Party?.World.EncounterNumberOfRuns ?? context.Authority.WorldAuthority?.EncounterNumberOfRuns;

    internal static AncientOptionConditionProfile EffectiveAncientPremises(
        AncientOptionConditionProfile premises, CustomRunSearchConfig? config) =>
        config is null ? premises : premises with { DarvAllowPandorasBoxRelicSet = !ClearsDeck(config) };

    // The ordinary filter has a documented fresh-stream premise. A custom
    // game also checks the native first-run override before rolling its odds.
    internal static bool? MatchesUnknownPrefix(SearchContext context, ulong root, bool juzu, int count,
        Func<int, UnknownRoomCategory, bool> accepts)
    {
        var config = context.AppliedCustomRun;
        int? runs = EncounterRunCount(context);
        bool tutorial = Enumerable.Range(0, count).All(i => accepts(i, OrdinaryUnknownRoomPredictor.TutorialRoom(i + 1)));
        if (config is not null && runs == 0) return tutorial;
        var steps = OrdinaryUnknownRoomPredictor.ForAct1Filter(root, count, juzu,
            context.Authority.VersionResolution.SemanticProfileId, config?.Has("DEADLY_EVENTS") == true).Steps;
        bool rolled = steps.Select((step, i) => accepts(i, step.Room)).All(match => match);
        return config is not null && runs is null && rolled != tutorial ? null : rolled;
    }

    internal static bool PreservesColorlessShelf(SearchContext context, RuntimeContextAuthoritySnapshot authority,
        bool verifyAddedCharacterPools = false) =>
        PreservesColorlessShelf(context.AppliedCustomRun, authority, verifyAddedCharacterPools);

    private static bool PreservesColorlessShelf(CustomRunSearchConfig? custom, RuntimeContextAuthoritySnapshot authority,
        bool verifyAddedCharacterPools)
    {
        var extra = custom?.Modifiers.Where(m => m.Id == "CHARACTER_CARDS" &&
            m.Character != authority.Character.CharacterKey.Entry).ToArray();
        if (extra is not { Length: > 0 }) return true;
        if (authority.IsVanilla && (!verifyAddedCharacterPools || !authority.UsesBestEffortModel &&
            extra.All(m => CharacterIdentity.FromKey(new("CHARACTER", m.Character!)).IsKnownVanilla))) return true;
        // A successful regular character slot spends four Shops draws regardless of
        // pool size. A shared identity can nevertheless blacklist a later colorless card.
        var effects = authority.EffectAuthority;
        if (effects is not { OtherCharacterIdentityPoolsExact: true, OtherCharacterPools: not null,
            MerchantColorlessOrderedPoolExact: true, MerchantColorlessOrderedPool: not null }) return false;
        var colorless = effects.MerchantColorlessOrderedPool.Select(c => c.CardKey).ToHashSet();
        return extra.All(modifier => effects.OtherCharacterPools.FirstOrDefault(p => p.CharacterKey.Entry == modifier.Character)
            is { CandidateCaptureIssue: null } pool && !pool.Cards.Any(c => colorless.Contains(c.CardKey)));
    }

    internal static IReadOnlyCollection<ModelKey> OpeningBagRemovals(CustomRunSearchConfig? config)
    {
        var removed = new List<ModelKey>();
        if (config?.Has("DEADLY_EVENTS") == true) removed.Add(new("RELIC", "JUZU_BRACELET"));
        if (ClearsDeck(config)) removed.Add(new("RELIC", "PANDORAS_BOX"));
        return removed;
    }

    internal static bool HasMerchantCardStock(CustomRunSearchConfig? custom, RuntimeContextAuthoritySnapshot authority)
    {
        if (PreservesColorlessShelf(custom, authority, verifyAddedCharacterPools: true)) return true;
        // Even if five colored offers take colorless identities, a large
        // enough pool still guarantees both draws at their usual cost.
        var cards = Beta111MerchantColorlessAuthority.From(authority);
        return cards.HasColorlessInputs && cards.UncommonPool.Distinct().Count() > 5 &&
            (cards.RarePool.Except(cards.UncommonPool).Count() > 5 || cards.RarePool.Distinct().Count() > 6);
    }

    // Custom runs skip tutorial boss substitutions. The act-selection stream
    // still sees the player's actual discovered acts in singleplayer.
    private static WorldAuthoritySnapshot Project(WorldAuthoritySnapshot world, IReadOnlyCollection<ModelKey> removed) =>
        world.Beta109Generation is not { } generation
            ? world : world with { Beta109Generation = generation with
            {
                CustomRunSkipsDiscovery = true, TutorialBossOverrideWillApply = false,
                TutorialBossOverrideAuthorityExact = true, PartyBossDiscoveryExact = true,
                PartyBossDiscoveryOverrides = new Dictionary<string, ModelKey>(),
                RemovedOpeningBagRelics = removed.Count == 0 ? null : removed.ToArray()
            } };

    internal static RuntimeContextAuthoritySnapshot Project(RuntimeContextAuthoritySnapshot player,
        IReadOnlyCollection<ModelKey> removed) =>
        player.WorldAuthority is { } world ? player.WithWorldAuthority(Project(world, removed)) : player;

    internal static OrderedPartyAuthority Project(OrderedPartyAuthority party, IReadOnlyCollection<ModelKey> removed) =>
        new(party.Players.Select(player => Project(player, removed)).ToArray(),
            party.UnlockProvenance, Project(party.World, removed), party.UnlockSources);

    internal static SearchContext Apply(SearchContext context, CustomRunSearchConfig? config)
    {
        if (config is null || ReferenceEquals(config, context.AppliedCustomRun)) return context;
        var removed = OpeningBagRemovals(config);

        return context with
        {
            AppliedCustomRun = config,
            Authority = Project(context.Authority, removed),
            EvaluationAssumptions = new(EffectiveAncientPremises(context.EvaluationAssumptions.AncientEligibilityAssumptions, config)),
            Party = context.Party is null ? null : Project(context.Party, removed)
        };
    }
}
