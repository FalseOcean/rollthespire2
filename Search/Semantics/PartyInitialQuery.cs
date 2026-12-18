using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

internal static class PartyInitialQuery
{
    // Empty drawing data did not exist in older queries. Preserve their resume
    // identity while including every active route in new whole-table fingerprints.
    private static readonly JsonSerializerOptions FingerprintJsonOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { info =>
            {
                if (info.Type != typeof(SearchQuery)) return;
                var encounterProperty = info.Properties.First(p => p.Name == nameof(SearchQuery.EncounterQueues));
                encounterProperty.ShouldSerialize = (_, value) => value is not IReadOnlyList<EncounterQueueSearchCondition> { Count: 0 };
                var property = info.Properties.First(p => p.Name == nameof(SearchQuery.StandardMapRoutes));
                property.ShouldSerialize = (_, value) => value is not IReadOnlyList<StandardMapRouteCondition> { Count: 0 };
            } }
        }
    };

    internal const string OpeningPremiseId = "PartyOpening.UnselectedNeutralC.UnspecifiedCapsuleNoObtainEffects.v3";
    internal static IReadOnlyDictionary<ModelKey, IReadOnlySet<ModelKey>> CapsuleEffectPremise(SearchQuery query)
    {
        ModelKey[] sources = [BaseGameModelKeys.Relics.SmallCapsule, BaseGameModelKeys.Relics.LargeCapsule];
        return sources.ToDictionary(source => source, source => (IReadOnlySet<ModelKey>)query.StructuredOpeningEffects
            .Where(c => c.Scope == NeowStructuredEffectScope.NestedRelics &&
                (c.SourceRelicKey == source || c.SourceRelicKey == BaseGameModelKeys.Relics.NeowsBones))
            .SelectMany(c => c.OutputKeys)
            .Concat(query.LegacyNeow.CapsuleContainedRelics.Any)
            .Concat(query.LegacyNeow.CapsuleContainedRelics.All)
            .Concat(query.LegacyNeow.RequireWhetstone ? new[] { BaseGameModelKeys.OrdinaryRelics.Whetstone } : [])
            .Concat(query.LegacyNeow.RequireWarPaint ? new[] { BaseGameModelKeys.OrdinaryRelics.WarPaint } : [])
            .ToHashSet());
    }

    internal static bool HasWorld(SearchQuery q) => q.EncounterQueues.Count > 0 || q.VariantBossBranches.Count > 0 || q.LegacyWorld.BossFilters.Count > 0 || q.LegacyWorld.BossOrdinalFilters.Count > 0;
    internal static CompiledSearch Compile(SearchQuery query, SearchContext context)
    {
        if (query.TreasureRelics is { } chest)
        {
            if (!chest.IsPartyFirstChest) throw new ArgumentException("PartyTreasure.FirstChestOnly");
            query = query with { TreasureRelics = chest with { Slots = chest.Slots.ToArray() } };
        }
        var authored = query;
        var party = context.Party ?? throw new ArgumentException("Party.AuthorityMissing");
        if (query.Players.Count != party.Players.Count || context.Authority.PlayerSlotIndex != 0 ||
            context.Authority.PlayersCount != party.Players.Count || context.CharacterKey != party.Players[0].Character.CharacterKey ||
            context.Authority.UnlockSnapshotFingerprint != party.Players[0].UnlockSnapshotFingerprint ||
            context.Authority.CatalogFingerprint != party.Players[0].CatalogFingerprint ||
            context.Authority.WorldSnapshotFingerprint != party.World.SnapshotFingerprint ||
            context.Ascension != party.Players[0].Ascension || context.Detection.NormalizedVersion != party.Players[0].GameVersion)
            throw new ArgumentException("Party.ContextMismatch");
        if (query.TransformationAggregate is not null || query.Players.Any(p => p.Conditions.TransformationAggregate is { IsAncientOnly: false }))
            throw new ArgumentException("Party.TransformationAggregateNotInScope");
        if (query.FishingRodDrawResearch || query.Players.Any(p => p.Conditions.FishingRodDrawResearch))
            throw new ArgumentException(FishingRodDrawResearch.UnsupportedCode);
        if (query.Players.Where((p, index) => p.Slot != index || p.Conditions.Players.Count > 0).Any())
            throw new ArgumentException("Party.InvalidOrderedSlotPredicate");
        bool elitePrefixConflict = ConjoinEliteResearch(query).Conflict;
        query = BindSharedConditions(query);
        if (query.Players.Any(p => p.Conditions.CustomRun is not null))
            throw new ArgumentException("CustomRun.SharedConfigurationRequired");
        var personalAtSharedLevel = query with { CustomRun = null, Players = [], VariantBossBranches = [], EncounterQueues = [], StandardMaps = [], StandardMapRoutes = [], ElitePrefixResearch = null, EventSequenceConstraints = [],
            TreasureRelics = null,
            FirstActUnknownEventPrefixCount = 0,
            FirstActUnknownMonsterPrefixCount = 0,
            LegacyWorld = query.LegacyWorld with { BossFilters = [], BossOrdinalFilters = [], AncientIdentityFilters = [] } };
        if (!personalAtSharedLevel.HasEmptyShape())
            throw new ArgumentException("Party.PersonalConditionsRequirePlayerSlot");
        bool familyProjection = query.Players.Any(p => !p.Conditions.HasEmptyShape()) ||
            !(query with { Players = [], VariantBossBranches = [],
                LegacyWorld = query.LegacyWorld with { BossFilters = [], BossOrdinalFilters = [] } }).HasEmptyShape();
        if (familyProjection && query.Players.Any(p => p.SelectedOption is not null))
            throw new ArgumentException("Party.LegacySelectedOptionMustBeMigratedToPlayerConditions");
        var personal = query.Players.Select(p => SearchCompiler.CompilePlayer(p.Conditions,
            context with { Party = null, Authority = party.Players[p.Slot], CharacterKey = party.Players[p.Slot].Character.CharacterKey,
                EvaluationAssumptions = new(CustomWorldRules.EffectiveAncientPremises(p.AncientPremises, context.AppliedCustomRun)) })).ToArray();
        var shared = SearchCompiler.CompilePlayer(query with { Players = [], TreasureRelics = null }, context with { Party = null });
        for (int slot = 0; slot < query.Players.Count; slot++)
        {
            var p = query.Players[slot];
            if (p.Slot != slot || p.Offers.Any.Concat(p.Offers.All).Concat(p.Offers.Ban).Any(k => !k.IsValid || k.Category != BaseGameModelKeys.Categories.Relic))
                throw new ArgumentException("Party.InvalidOrderedSlotPredicate");
            PartyNeowQuery.Validate(p);
        }
        if (query.VariantBossBranches.Any(b => !b.IsValid)) throw new ArgumentException("Party.InvalidWorldPredicate");
        if (query.LegacyWorld.BossFilters.Any(b => b.Act is < 1 or > 3) ||
            query.LegacyWorld.BossOrdinalFilters.Any(b => b.Act is < 1 or > 3 || b.Ordinal is < 1 or > 2))
            throw new ArgumentException("Party.InvalidBossObservationOrdinal");
        static ModelKeySetFilter Canonical(ModelKeySetFilter keys) => new(
            keys.Any.Distinct().OrderBy(k => k.Serialized).ToArray(),
            keys.All.Distinct().OrderBy(k => k.Serialized).ToArray(),
            keys.Ban.Distinct().OrderBy(k => k.Serialized).ToArray());
        var normalized = query with
        {
            TreasureRelics = query.TreasureRelics is { OrderMode: TreasureRelicOrderMode.PartyAll } row
                ? row with { Slots = row.Slots.OrderBy(k => k!.Value.Serialized, StringComparer.Ordinal).ToArray() }
                : query.TreasureRelics,
            EncounterQueues = shared.NormalizedQuery.EncounterQueues,
            StandardMapRoutes = shared.NormalizedQuery.StandardMapRoutes,
            ElitePrefixResearch = shared.NormalizedQuery.ElitePrefixResearch,
            Players = query.Players.Select(p => p with { Offers = Canonical(p.Offers),
                Conditions = p.Conditions with { CombatCardExclusion = personal[p.Slot].NormalizedQuery.CombatCardExclusion,
                    MerchantRelicConditions = personal[p.Slot].NormalizedQuery.MerchantRelicConditions,
                    MerchantPotionConditions = personal[p.Slot].NormalizedQuery.MerchantPotionConditions,
                    NeowOfferWhitelist = personal[p.Slot].NormalizedQuery.NeowOfferWhitelist,
                    TransformationAggregate = personal[p.Slot].NormalizedQuery.TransformationAggregate },
                SelectedOption = p.SelectedOption is { } plan ? plan with { Choices = plan.Choices.OrderBy(c => c.GroupId, StringComparer.Ordinal).ToArray() } : null,
                Results = p.Results.DistinctBy(c => JsonSerializer.Serialize(c)).OrderBy(c => JsonSerializer.Serialize(c), StringComparer.Ordinal).ToArray() }).ToArray(),
            VariantBossBranches = query.VariantBossBranches.Select(b => b with { FirstBoss = Canonical(b.FirstBoss), SecondBoss = Canonical(b.SecondBoss) })
                .DistinctBy(b => JsonSerializer.Serialize(b)).OrderBy(b => b.Act).ThenBy(b => JsonSerializer.Serialize(b), StringComparer.Ordinal).ToArray(),
            LegacyWorld = query.LegacyWorld with
            {
                BossFilters = query.LegacyWorld.BossFilters.Where(b => !b.IsEmpty).Select(b => b with { Keys = Canonical(b.Keys) }).DistinctBy(b => JsonSerializer.Serialize(b)).OrderBy(b => JsonSerializer.Serialize(b)).ToArray(),
                BossOrdinalFilters = query.LegacyWorld.BossOrdinalFilters.Where(b => !b.IsEmpty).Select(b => b with { Keys = Canonical(b.Keys) }).DistinctBy(b => JsonSerializer.Serialize(b)).OrderBy(b => JsonSerializer.Serialize(b)).ToArray()
            }
        };
        if (normalized.VariantBossBranches.Any(b => !b.IncludesSecondBoss && !b.SecondBoss.IsEmpty))
            throw new ArgumentException("Party.SecondBossPredicateWithoutOrdinal");
        var acts = normalized.VariantBossBranches.Select(b => b.Act).Concat(normalized.LegacyWorld.BossFilters.Select(b => b.Act))
            .Concat(normalized.LegacyWorld.BossOrdinalFilters.Select(b => b.Act)).Distinct();
        bool impossible = context.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 &&
            party.World.Beta109Generation is { CanReplayBossIdentityForSearch: true } generation &&
            acts.Any(number => !generation.OrderedActCatalog.Where(a => a.Act == number).Any(act =>
        {
            var branches = normalized.VariantBossBranches.Where(b => b.Act == number).ToArray();
            var variant = branches.Where(b => b.VariantKey == act.ActKey).ToArray();
            if (branches.Length > 0 && variant.Length == 0) return false;
            if (!generation.CanResolveBoss(act)) return true;
            IEnumerable<ModelKey> first = generation.ReplacementBoss(act) is { } replacement
                ? new[] { replacement } : act.Bosses;
            return first.Any(boss =>
            {
                IEnumerable<ModelKey?> seconds = number == 3 && context.Ascension >= 10
                    ? act.Bosses.Where(k => k != boss).Select(k => (ModelKey?)k) : new ModelKey?[] { null };
                return seconds.Any(second =>
                {
                    ModelKey[] all = second is { } key ? [boss, key] : [boss];
                    return (variant.Length == 0 || variant.Any(b => Matches(b.FirstBoss, [boss]) && (!b.IncludesSecondBoss || second is { } s && Matches(b.SecondBoss, [s])))) &&
                        normalized.LegacyWorld.BossFilters.Where(b => b.Act == number).All(b => Matches(b.Keys, all)) &&
                        normalized.LegacyWorld.BossOrdinalFilters.Where(b => b.Act == number).All(b =>
                            b.Ordinal == 1 ? Matches(b.Keys, [boss]) : second is { } s && Matches(b.Keys, [s]));
                });
            });
        }));
        bool unknownPrefixConflict = UnknownRoomPrefixRequirements.HasConflict(normalized);
        bool tooManyChestGoals = normalized.TreasureRelics?.Count > party.Players.Count;
        impossible |= tooManyChestGoals || unknownPrefixConflict || elitePrefixConflict ||
            personal.Any(p => p.Status == QueryNormalizationStatus.Impossible) || shared.Status == QueryNormalizationStatus.Impossible;
        return new CompiledSearch(authored, context, new(normalized, impossible ? QueryNormalizationStatus.Impossible : QueryNormalizationStatus.Legal, [], [], [],
                (unknownPrefixConflict ? new[] { "UnknownRoomPrefix:EventMonsterConflict" } : [])
                    .Concat(tooManyChestGoals ? ["PartyTreasure.MoreGoalsThanOffers"] : [])
                    .Concat(elitePrefixConflict ? ["ElitePrefixResearch:SharedCountsConflict"] : []).ToArray()),
            new(new(ResolvedCombatRewardRouteKind.NotApplicable, null, false, OrderedPartyAuthority.ObservationVersion)), false,
            OrderedPartyAuthority.Hash(party.Fingerprint + "|" + OpeningPremiseId + "|" + (PartyNeowQuery.HasTransactions(normalized) ? Core.Effects.PartyNeowAdmission.ObservationVersion : "") + "|" + JsonSerializer.Serialize(normalized, FingerprintJsonOptions) +
                (query.CustomRun == null ? "" : "|CustomSeats=" + string.Join("|", personal.Select(p => p.SemanticFingerprint))) +
                string.Concat(personal.Where(p => p.NormalizedQuery.MerchantRelicConditions.Count > 0)
                    .Select(p => "|MerchantRelic:P" + p.Context.Authority.PlayerSlotIndex + ":" + p.SemanticFingerprint)) +
                string.Concat(personal.Where(p => p.NormalizedQuery.MerchantPotionConditions is not null)
                    .Select(p => "|MerchantPotion:P" + p.Context.Authority.PlayerSlotIndex + ":" + p.SemanticFingerprint)) +
                string.Concat(personal.Where(p => p.NormalizedQuery.CombatCardExclusion is { IsEmpty: false })
                    .Select(p => "|CardIdentity:P" + p.Context.Authority.PlayerSlotIndex + ":" + p.Context.Authority.CardIdentityFingerprint))))
            { PlayerSearches = personal.Append(shared).ToArray(), UsesPartyFamilyProjection = familyProjection };
    }

    // Older per-seat editors may still submit shared facts. Bind them once here
    // without weakening their conjunction; UI migration can follow separately.
    internal static SearchQuery BindSharedConditions(SearchQuery query)
    {
        var sources = new[] { query }.Concat(query.Players.Select(p => p.Conditions)).ToArray();
        foreach (var source in sources) SearchCompiler.ValidateStandardMapConditions(source);
        var research = ConjoinEliteResearch(query);
        static T[] Unique<T>(IEnumerable<T> values) => values.DistinctBy(v => JsonSerializer.Serialize(v)).ToArray();
        var variants = new List<VariantScopedBossBranch>();
        foreach (int act in sources.SelectMany(q => q.VariantBossBranches).Select(b => b.Act).Distinct())
        {
            var groups = sources.Select(q => q.VariantBossBranches.Where(b => b.Act == act).ToArray()).Where(g => g.Length > 0).ToArray();
            var allowed = groups[0].Select(b => b.VariantKey).ToHashSet();
            foreach (var group in groups.Skip(1)) allowed.IntersectWith(group.Select(b => b.VariantKey));
            if (allowed.Count == 0)
            {
                // Legal contradictory declarations have no shared parent. Keep
                // explicit contradiction rather than turning zero rows into a
                // wildcard or treating the authored shape as malformed.
                variants.AddRange(groups[0].Select(b => b with { FirstBoss = new([], [b.VariantKey], [b.VariantKey]) }));
                continue;
            }
            foreach (var key in allowed)
            {
                var alternatives = groups[0].Where(b => b.VariantKey == key).ToArray();
                foreach (var source in groups.Skip(1))
                    alternatives = alternatives.SelectMany(left => source.Where(right => right.VariantKey == key).Select(right =>
                        new VariantScopedBossBranch(act, key, Conjoin(left.FirstBoss, right.FirstBoss),
                            Conjoin(left.SecondBoss, right.SecondBoss), left.IncludesSecondBoss || right.IncludesSecondBoss))).ToArray();
                variants.AddRange(alternatives);
            }
        }
        return query with
        {
            VariantBossBranches = Unique(variants),
            StandardMaps = Unique(sources.SelectMany(q => q.StandardMaps)),
            ElitePrefixResearch = research.Condition,
            StandardMapRoutes = sources.SelectMany(q => q.StandardMapRoutes).Where(c => !c.IsEmpty)
                .Select(c => c.Normalize()).DistinctBy(c => c.Fingerprint).OrderBy(c => c.Act).ToArray(),
            EncounterQueues = Unique(sources.SelectMany(q => q.EncounterQueues)),
            EventSequenceConstraints = Unique(sources.SelectMany(q => q.EventSequenceConstraints)),
            LegacyWorld = query.LegacyWorld with
            {
                BossFilters = Unique(sources.SelectMany(q => q.LegacyWorld.BossFilters)),
                BossOrdinalFilters = Unique(sources.SelectMany(q => q.LegacyWorld.BossOrdinalFilters)),
                AncientIdentityFilters = SharedAncientIdentities(query)
            },
            Players = query.Players.Select(p => p with { Conditions = p.Conditions with
            {
                VariantBossBranches = [], EncounterQueues = [], StandardMaps = [], StandardMapRoutes = [],
                // A conflicting authored conjunction remains inspectable even
                // though normalization already proves it impossible.
                ElitePrefixResearch = research.Conflict ? p.Conditions.ElitePrefixResearch : null, EventSequenceConstraints = [],
                AncientBranches = p.Conditions.AncientBranches.GroupBy(b => b.Act)
                    .Where(g => g.Any(b => b.OptionAny.Count > 0 || b.SeaGlassTargetAny.Count > 0)).SelectMany(g => g).ToArray(),
                LegacyWorld = p.Conditions.LegacyWorld with { BossFilters = [], BossOrdinalFilters = [], AncientIdentityFilters = [] }
            } }).ToArray()
        };
    }

    // Every seat sees the same Ancient. The options and any Sea Glass target
    // remain attached to the seat and the branch that requested them.
    internal static ActModelKeySetFilter[] SharedAncientIdentities(SearchQuery query)
    {
        var identities = query.LegacyWorld.AncientIdentityFilters
            .Concat(query.Players.SelectMany(p => p.Conditions.LegacyWorld.AncientIdentityFilters)).ToList();
        foreach (var p in query.Players)
            foreach (var group in p.Conditions.AncientBranches.GroupBy(b => b.Act))
                identities.Add(new(group.Key, new(group.Select(b => b.AncientKey).Distinct().ToArray(), [], [])));
        return identities.DistinctBy(v => JsonSerializer.Serialize(v)).ToArray();
    }

    private static (ElitePrefixResearchCondition? Condition, bool Conflict) ConjoinEliteResearch(SearchQuery query)
    {
        var conditions = new[] { query }.Concat(query.Players.Select(p => p.Conditions))
            .Select(q => q.ElitePrefixResearch).OfType<ElitePrefixResearchCondition>().Distinct().ToArray();
        var fixedCounts = conditions.Where(c => c.Mode == ElitePrefixResearchMode.FixedCounts).ToArray();
        // Complete standard maps advance exactly one row per room. Four rooms
        // after the fixed first Monster put the first Elite on row 6, so that
        // legacy condition already implies FloorSeven without losing an obligation.
        bool conflict = fixedCounts.Length > 1 ||
            conditions.Any(c => c.Mode == ElitePrefixResearchMode.FloorSeven) &&
            fixedCounts.Any(c => (long)c.ExtraMonsters + c.Unknowns != 4);
        return (fixedCounts.FirstOrDefault() ?? conditions.FirstOrDefault(), conflict);
    }

    private static ModelKeySetFilter Conjoin(ModelKeySetFilter left, ModelKeySetFilter right)
    {
        ModelKey[] any = left.Any.Count == 0 ? right.Any.ToArray() : right.Any.Count == 0 ? left.Any.ToArray() : left.Any.Intersect(right.Any).ToArray();
        ModelKey[] all = left.All.Concat(right.All).Distinct().ToArray();
        ModelKey[] ban = left.Ban.Concat(right.Ban).Distinct().ToArray();
        if (left.Any.Count > 0 && right.Any.Count > 0 && any.Length == 0)
        {
            all = all.Append(left.Any[0]).Distinct().ToArray();
            ban = ban.Append(left.Any[0]).Distinct().ToArray();
        }
        return new(any, all, ban);
    }
    internal static bool Matches(ModelKeySetFilter condition, IEnumerable<ModelKey> values)
    {
        var set = values.ToHashSet();
        return (condition.Any.Count == 0 || condition.Any.Any(set.Contains)) && condition.All.All(set.Contains) && !condition.Ban.Any(set.Contains);
    }
    internal static bool MatchesWorld(SearchQuery query, PartySeedInformation observation) =>
        EvaluateWorld(query, observation).Disposition == SearchDisposition.Match;

    internal static SearchQueryEvaluation EvaluateWorld(SearchQuery query, PartySeedInformation observation)
    {
        SearchQueryEvaluation? unresolved = null;
        SearchQueryEvaluation MissingBoss(int act, int? ordinal = null)
        {
            string slot = ordinal.HasValue ? $":Ordinal{ordinal}" : string.Empty;
            string reason = $"Party.BossIdentityMissing:Act{act}{slot}:{observation.BossIssueCode}";
            return observation.BossStatus == Core.World.SeedDomainEvaluationStatus.Unsupported
                ? SearchQueryEvaluation.Unsupported(reason) : SearchQueryEvaluation.Unknown(reason);
        }
        SearchQueryEvaluation Slot(int act, int ordinal, ModelKeySetFilter keys)
        {
            if (ordinal == 2 && (act != 3 || observation.Ascension < 10) && !observation.Bosses.Any(b => b.Act == act && b.Ordinal == ordinal))
                return SearchQueryEvaluation.NoMatch("Party.SecondBossAbsent");
            var boss = observation.Bosses.FirstOrDefault(b => b.Act == act && b.Ordinal == ordinal);
            if (boss is null || (!boss.SearchIdentityReplayable && boss.IdentityPrecision != PredictionPrecision.Exact)) return MissingBoss(act, ordinal);
            return Matches(keys, [boss.BossKey]) ? SearchQueryEvaluation.Match()
                : SearchQueryEvaluation.NoMatch("Party.InitialWorldPredicate");
        }
        foreach (var filter in query.LegacyWorld.BossFilters)
        {
            var result = QueryKeySetPredicate.MatchActBosses(observation.Bosses, filter.Act, observation.Ascension, filter.Keys);
            if (result == SearchDisposition.NoMatch) return SearchQueryEvaluation.NoMatch("Party.InitialWorldPredicate");
            if (result == SearchDisposition.Unknown)
                unresolved ??= MissingBoss(filter.Act);
        }
        foreach (var filter in query.LegacyWorld.BossOrdinalFilters)
        {
            var result = Slot(filter.Act, filter.Ordinal, filter.Keys);
            if (result.Disposition == SearchDisposition.NoMatch) return result;
            if (result.Disposition != SearchDisposition.Match) unresolved ??= result;
        }
        foreach (var group in query.VariantBossBranches.GroupBy(b => b.Act))
        {
            if (observation.ActIdentityPrecision != PredictionPrecision.Exact || observation.Acts.Count < group.Key)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("Party.SelectedActMissing");
                continue;
            }
            SearchQueryEvaluation? possible = null;
            bool matched = false;
            foreach (var branch in group.Where(b => b.VariantKey == observation.Acts[group.Key - 1]))
            {
                var first = branch.FirstBoss.IsEmpty ? SearchQueryEvaluation.Match() : Slot(branch.Act, 1, branch.FirstBoss);
                var second = branch.IncludesSecondBoss ? Slot(branch.Act, 2, branch.SecondBoss) : SearchQueryEvaluation.Match();
                if (first.Disposition == SearchDisposition.NoMatch || second.Disposition == SearchDisposition.NoMatch) continue;
                if (first.Disposition == SearchDisposition.Match && second.Disposition == SearchDisposition.Match)
                {
                    matched = true;
                    break;
                }
                possible ??= first.Disposition != SearchDisposition.Match ? first : second;
            }
            if (matched) continue;
            if (possible == null) return SearchQueryEvaluation.NoMatch("Party.InitialWorldPredicate");
            unresolved ??= possible;
        }
        return unresolved ?? SearchQueryEvaluation.Match();
    }
    internal static bool MatchesOffers(SearchQuery query, PartySeedInformation observation) => query.Players.All(p =>
        Matches(p.Offers, observation.Players.Single(o => o.Slot == p.Slot).Offers));
}
