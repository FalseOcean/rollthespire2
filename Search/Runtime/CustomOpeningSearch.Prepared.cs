using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal static partial class CustomOpeningSearch
{
    // Each compiled seat and modifier configuration owns its captured pools. A
    // new capture (including another seat or game version) gets a separate entry.
    private static readonly ConditionalWeakTable<RuntimeContextAuthoritySnapshot,
        ConditionalWeakTable<CustomRunSearchConfig, Lazy<OpeningPreparation>>> Preparations = new();

    private static OpeningPreparation GetOpeningPreparation(RuntimeContextAuthoritySnapshot authority,
        CustomRunSearchConfig config) => Preparations.GetValue(authority, static _ => new())
            .GetValue(config, c => new(() => new OpeningPreparation(authority, c))).Value;

    private sealed class OpeningPreparation
    {
        internal PredictorContext Context { get; }
        internal IReadOnlySet<ModelKey> Rares { get; }
        private readonly PredictorState _startingState;
        private readonly ImmutableArray<PredictorStream> _streams;
        private readonly int _slot;
        private readonly IRuntimeProfile _profile;
        private readonly Dictionary<string, Lazy<OpeningPool>> _pools = new();

        internal OpeningPreparation(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config)
        {
            var effects = authority.EffectAuthority!;
            Context = CreateContext(authority, effects, "", config);
            _slot = authority.PlayerSlotIndex;
            _profile = Context.RuntimeProfile;
            _streams = PredictorSeedState.Streams(Context);
            _startingState = CreateStartingInventory(authority, effects, config, []);
            Rares = Context.Catalog!.AllCharacterCards.Concat(Context.Catalog.ColorlessCards)
                .Where(c => c.Rarity == EffectCardRarity.Rare).Select(c => c.CardKey).ToHashSet();
            foreach (var (source, action) in OpeningActions(config))
            {
                // A later action may have incomplete authority. Only resolve its
                // pool if the requested prefix actually reaches that action.
                _pools[source] = new(() =>
                {
                    var recipe = action.Recipe;
                    var issue = PoolIssue(Context, effects, recipe.Colorless, action.OffersSelection);
                    var cards = issue == null ? PredictorRewardGeneration.ResolveCardPool(
                        Context, _startingState, ref recipe, action.OffersSelection) : [];
                    return new(recipe, cards, issue);
                });
            }
        }

        internal OpeningPool Pool(string source) => _pools[source].Value;

        internal PredictorState Start(ulong root, bool combat)
        {
            // Opening recipes use only Rewards. A following battle also needs
            // its untouched streams, including the profile-specific ones.
            var streams = combat || Context.SearchPlayerCount <= 0 ? _streams : [PredictorStream.Rewards];
            return _startingState with { Streams = CreateStreams(_profile, streams, _slot, root) };
        }
    }

    private static ImmutableArray<PredictorStreamState> CreateStreams(IRuntimeProfile profile,
        ImmutableArray<PredictorStream> streams, int slot, ulong root) => streams.Select(s =>
    {
        bool personal = s is PredictorStream.Rewards or PredictorStream.Shops or PredictorStream.Transformations or PredictorStream.NonCombatGeneration;
        ulong seed = personal ? unchecked(root + (ulong)slot) : root;
        return PredictorStreamState.Capture(s, new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(seed, PredictorSeedState.Name(s))));
    }).ToImmutableArray();

    private sealed record OpeningPool(PredictorRewardPlan Recipe, IReadOnlyList<NeowEffectCardSnapshot> Cards, string? Issue)
    {
        // KnownStartingRelics excludes panel-size and late card hooks. Within
        // a group the sole pool change is removal of the card just offered.
        // GenerateCard owns rarity, odds offset, RNG and card construction.
        internal PredictorCard[] Draw(PredictorContext context, ref PredictorState state)
        {
            if (Recipe.CardCount == 1)
                return [PredictorRewardGeneration.GenerateCard(context, ref state, Recipe, Cards)];
            var remaining = new List<NeowEffectCardSnapshot>(Cards);
            var result = new PredictorCard[Recipe.CardCount];
            for (int i = 0; i < result.Length; i++)
            {
                var card = PredictorRewardGeneration.GenerateCard(context, ref state, Recipe, remaining);
                result[i] = card;
                if (i + 1 < result.Length)
                    remaining.RemoveAt(remaining.FindIndex(c => c.CardKey == card.Key));
            }
            return result;
        }
    }
}
