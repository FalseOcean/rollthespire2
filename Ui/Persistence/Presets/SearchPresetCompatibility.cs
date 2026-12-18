using RolltheSpire2.Ui.Workspace;
using System.Collections;
using System.Reflection;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Ui.Persistence;

internal sealed record SearchPresetUnresolvedReference(
    string Path,
    string StableIdentity,
    string Reason);

internal sealed record SearchPresetWorkbenchLoadResolution(
    WorkbenchSearchDraft? Draft,
    IReadOnlyList<SearchPresetUnresolvedReference> Unresolved,
    string Issue)
{
    public bool CanLoad => Draft is not null;
    public ModelKey? MissingRequiredOutput { get; init; }
}

/// <summary>
/// B-Compatibility only resolves whether persisted stable content identities still
/// exist in the current RT2-relevant SemanticUniverse or encounter identity catalog.
/// It deliberately ignores CurrentUnlockState and never becomes Search admission authority.
/// Current intent is indivisible: compatibility never removes conditions. Card
/// exclusion snapshots retain missing identities for Exact's explicit Unknown path;
/// other unresolved identities still prevent use of the template.
/// </summary>
internal static class SearchPresetCompatibilityResolver
{
    /// <summary>
    /// Prefer the complete editor state. If it contains retired selections, try the
    /// same roster and active conditions without the optional editor snapshots.
    /// </summary>
    internal static SearchPresetWorkbenchLoadResolution ResolveWorkbench(
        SearchPresetDefinition preset, RuntimeAuthoritySnapshot authority,
        RuntimeEncounterCatalogSnapshot encounterCatalog)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(encounterCatalog);
        if (preset.Workbench is not { } draft)
            return new(null, preset.UnresolvedAsset?.References ?? [], preset.UnresolvedAsset?.Issue ?? "PresetCurrentIntentRequired");
        var resolution = Resolve(draft, authority, encounterCatalog);
        return !resolution.CanLoad && draft.HasEditorSnapshots
            ? Resolve(draft.WithoutEditorSnapshots(), authority, encounterCatalog) : resolution;
    }

    internal static SearchPresetWorkbenchLoadResolution Resolve(WorkbenchSearchDraft candidate,
        RuntimeAuthoritySnapshot authority, RuntimeEncounterCatalogSnapshot encounterCatalog, bool forSeedRecheck = false)
    {
        try
        {
            ValidateWorkbenchShape(candidate);
            candidate = candidate.WithoutCapturedAuthority();
            var unresolved = FindUnresolvedIntentReferences(candidate, authority,
                "Workbench", deferActVariants: true, encounterCatalog: encounterCatalog, forSeedRecheck: forSeedRecheck);
            if (unresolved.Count != 0)
                return new(null, unresolved, HasAuthorityIncomplete(unresolved)
                    ? "CurrentSemanticAuthorityIncomplete" : "PresetWorkbenchReferencesUnavailable")
                {
                    MissingRequiredOutput = forSeedRecheck ? MissingRequiredOutput(candidate.Query, unresolved) : null
                };
            return new(candidate, [], string.Empty);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            return new(null, [], "PresetWorkbenchShapeUnresolved:" + ex.Message);
        }
    }

    // A missing alternative, ban or inactive editor slot says nothing about a seed.
    // A mandatory output missing from its complete domain rules out every seed,
    // even when another domain is still unknown. Never rewrite the saved query.
    private static ModelKey? MissingRequiredOutput(SearchQuery query, IReadOnlyList<SearchPresetUnresolvedReference> unresolved)
    {
        var missing = unresolved.Where(r => r.Reason is "StableIdentityMissingFromCurrentSemanticUniverse"
                or "StableIdentityMissingFromCurrentSemanticUniverse:Cards")
            .Select(r => r.StableIdentity).ToHashSet(StringComparer.Ordinal);
        if (missing.Count == 0) return null;
        var requests = query.Players.Select(p => p.Conditions).Prepend(query).ToArray();
        foreach (var request in requests)
        {
            SearchCompiler.ValidateAuthoredShape(request);
            CustomRunPredicates.Validate(request);
        }
        foreach (var key in requests.SelectMany(RequiredOutputs))
            if (key is { } output && missing.Contains(output.Serialized)) return output;
        return null;
    }

    private static IEnumerable<ModelKey?> RequiredOutputs(SearchQuery query)
    {
        foreach (var effect in query.StructuredOpeningEffects)
            if (!effect.IsEmpty && effect.Scope == NeowStructuredEffectScope.TransformResults &&
                effect.OutputKind == NeowStructuredOutputKind.Card &&
                (effect.Kind, effect.OutputKeys.Count) is (NeowStructuredConditionKind.ExactSingle, 1) or
                    (NeowStructuredConditionKind.ExactUnorderedPair, 1 or 2))
                foreach (var card in effect.OutputKeys) yield return card;
        if (query.TransformationAggregate is { } transform)
        {
            var requirements = transform.NormalizeRequirements(PandoraRewardOpening.ForDraft(query));
            var cardsRequired = requirements.Length > 0
                ? requirements.SelectMany(r => r.TargetMultiset) : transform.TargetMultiset;
            foreach (var card in cardsRequired) yield return card;
        }
        if (query.CombatCardRewards is { } cards)
            foreach (var card in cards.Slots.Take(cards.Count)) yield return card;
        if (query.CombatPotionRewards is { } potions)
            foreach (var slot in potions.Slots.Take(potions.Count))
                if (slot.Requirement == CombatPotionSlotRequirement.DropSpecific) yield return slot.PotionKey;
        if (query.CombatRelicRewards is { } relics)
            foreach (var relic in relics.Slots) yield return relic;
        if (query.TreasureRelics is { IsValid: true } chest &&
            (query.Players.Count == 0 || chest.IsPartyFirstChest))
            foreach (var relic in chest.Slots.Take(chest.Count)) yield return relic;
        foreach (var goal in query.CustomOpeningCardGoals ?? [])
            foreach (var minimum in goal.Cards) yield return minimum.Card;
        foreach (var condition in query.MerchantRelicConditions) yield return condition.TargetRelicKey;
        foreach (var condition in query.MerchantPotionConditions ?? []) yield return condition.TargetPotionKey;
        foreach (var condition in query.MerchantColorlessConditions) yield return condition.TargetCardKey;
        foreach (var sequence in query.MerchantColorlessSequenceConditions)
            foreach (var card in sequence.Slots.Take(sequence.Count)) yield return card;
        foreach (var sequence in query.RelicShopSequenceConditions)
            foreach (var relic in sequence.Slots.Take(sequence.Count)) yield return relic;
    }

    // Runtime authority DTOs are immutable captures. A new capture owns a new
    // index; weak ownership cannot keep an obsolete game environment alive.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RuntimeAuthoritySnapshot, SemanticUniverseIndex> UniverseIndexes = new();

    // A positive catalog hit identifies an authored item even when the rest of
    // its domain is partial. Only each editor's own pool can prove ineligibility.
    internal static Func<ModelKey, bool> KnownContent(RuntimeAuthoritySnapshot authority) =>
        UniverseIndexes.GetValue(authority, static value => new(value)).Contains;

    internal static IReadOnlyList<SearchPresetUnresolvedReference> FindUnresolvedIntentReferences(
        object intent, RuntimeAuthoritySnapshot authority, string rootPath, bool deferActVariants = false,
        RuntimeEncounterCatalogSnapshot? encounterCatalog = null, bool forSeedRecheck = false)
    {
        var universe = UniverseIndexes.GetValue(authority, static value => new(value));
        var encounters = encounterCatalog is null ? null : new HashSet<ModelKey>(encounterCatalog.EncounterKeys, ModelKeyComparer.Instance);
        var unresolved = new List<SearchPresetUnresolvedReference>();
        VisitWorkbenchIntent(intent, rootPath, (key, path) =>
        {
            // RuntimeAuthority has no Act domain. Workbench variant membership is
            // checked by the live editor transaction; seed opening contexts have no Acts.
            if (deferActVariants && key.Category == "ACT") return;
            // This negative predicate can still prove a mismatch from known cards.
            // Exact receives the whole original set and decides whether absence is
            // proven; compatibility must not drop its unresolved obligations.
            if (path.Contains(".CombatCardExclusion.CardKeys[", StringComparison.Ordinal) ||
                path.Contains(".CombatRewardEditor.ExcludedCollection.Cards[", StringComparison.Ordinal)) return;
            if (key.Category == BaseGameModelKeys.Categories.Encounter)
            {
                // Schema 1's Bosses domain cannot establish non-boss absence.
                // This is content existence, not current pool/unlock eligibility.
                if (encounters?.Contains(key) == true) return;
                unresolved.Add(new(path, key.Serialized, encounterCatalog?.IdentityCaptureComplete == true
                    ? "StableIdentityMissingFromCurrentSemanticUniverse:Encounters"
                    : "CurrentSemanticDomainAuthorityIncomplete:Encounters:" + (encounterCatalog?.EvidenceCode ?? "EncounterCatalogUnavailable")));
                return;
            }
            universe.TryResolveAny(key, path, unresolved);
        }, forSeedRecheck);
        return unresolved;
    }

    internal static void ValidateWorkbenchShape(WorkbenchSearchDraft draft)
    {
        if (draft.Version is not (1 or 2 or 3 or 4 or 5))
            throw new InvalidDataException("PresetWorkbenchVersionUnsupported");
        // Inspect only authored/init properties, never computed getters (which may
        // assume complete DTOs), runtime authority, or serializable unlock internals.
        VisitWorkbenchIntent(draft, "Workbench", (_, _) => { });
        if (!CharacterIdentity.FromKey(draft.Character).IsValid || draft.Ascension is < SeedPredictionInputLimits.MinimumAscension or > SeedPredictionInputLimits.MaximumAscension)
            throw new InvalidDataException("PresetWorkbenchContextInvalid");
        bool party = draft.Mode == WorldGameMode.Multiplayer;
        if (draft.Mode is not (WorldGameMode.Singleplayer or WorldGameMode.Multiplayer) ||
            party != (draft.Players.Count > 0) ||
            draft.Query.Players.Count != draft.Players.Count)
            throw new InvalidDataException("PresetWorkbenchModeMismatch");
        ValidateExclusion(draft.Query, draft.CombatRewardEditor);
        foreach (var player in draft.Players)
        {
            var query = draft.Query.Players.FirstOrDefault(p => p.Slot == player.Slot)?.Conditions;
            if (query is not null) ValidateExclusion(query, player.CombatRewardEditor);
        }
        if (!party) return;
        if (draft.Version < 2 || draft.Players.Count is < 2 or > SeedPredictionInputLimits.MaximumPlayers || draft.Character != draft.Players[0].Character ||
            draft.Players.Where((p, i) => p.Slot != i || draft.Query.Players[i].Slot != i ||
                !CharacterIdentity.FromKey(p.Character).IsValid || (draft.Version < 5 && p.Unlocks is null) ||
                (draft.Version == 5 && (p.Unlocks is not null || p.UnlockSource is not ("CurrentContext" or "AssumedFullyUnlocked"))) ||
                string.IsNullOrWhiteSpace(p.UnlockSource)).Any())
            throw new InvalidDataException("PresetWorkbenchRosterInvalid");
        if (draft.Query.TransformationAggregate is not null || draft.Query.Players.Any(p =>
            p.Conditions.Players.Count != 0 || p.Conditions.TransformationAggregate is { IsAncientOnly: false }))
            throw new InvalidDataException("PresetWorkbenchPartyConditionsUnsupported");
    }

    private static void ValidateExclusion(SearchQuery query, CombatRewardSearchDraft? state)
    {
        var exclusion = query.CombatCardExclusion;
        if (exclusion is not null && (!exclusion.HasValidShape() || !exclusion.HasValidCardKeys()))
            throw new InvalidDataException("PresetCardExclusionInvalid");
        if (state is null) return;
        if (state.ExclusionBattleCount is < 1 or > 6 || !Enum.IsDefined(state.CollectionMode) ||
            exclusion is not null && (exclusion.BattleCount != state.ExclusionBattleCount || exclusion.Mode != state.CollectionMode))
            throw new InvalidDataException("PresetCardExclusionRangeInvalid");
        if (state.ExcludedCollection is null) return;
        if (!state.HasMatchingExclusionSnapshot(exclusion))
            throw new InvalidDataException("PresetCardExclusionSnapshotMismatch");
    }

    private static void VisitWorkbenchIntent(object value, string path, Action<ModelKey, string> visitKey, bool forSeedRecheck = false)
    {
        if (value is ModelKey key)
        {
            if (!key.IsValid) throw new InvalidDataException("PresetStableIdentityInvalid:" + path);
            visitKey(key, path);
            return;
        }
        Type type = value.GetType();
        if (type.IsEnum)
        {
            bool valid = value switch
            {
                CrystalSphereSeedCards cards => EventOpportunitySemantics.ValidCrystalCards(cards),
                CrystalSphereSearchRelics relics => EventOpportunitySemantics.ValidCrystalRelics(relics),
                _ => Enum.IsDefined(type, value)
            };
            if (!valid) throw new InvalidDataException("PresetEnumValueUnsupported:" + path);
            return;
        }
        if (value is string || type.IsPrimitive || type.IsValueType) return;
        // Unlock state is a game-owned serializable DTO and carries no ModelKey
        // identity. Strict JSON materialization preserves it without interpretation.
        if (value is MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState) return;
        if (value is IEnumerable sequence)
        {
            int index = 0;
            foreach (object? item in sequence)
            {
                if (item is null)
                {
                    if (value is not IEnumerable<ModelKey?>)
                        throw new InvalidDataException("PresetNullListEntry:" + path);
                }
                else VisitWorkbenchIntent(item, $"{path}[{index}]", visitKey, forSeedRecheck);
                index++;
            }
            return;
        }
        var nullability = new NullabilityInfoContext();
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetMethod is null || property.SetMethod is null || property.GetIndexParameters().Length != 0) continue;
            // Captured pools are deliberately excluded; they are removed before
            // writing and rebound by the existing Workbench compiler.
            if (property.Name is "MorphicGroveScenario" or "EventScenario") continue;
            // Exact compares the complete observed set against the original alternatives.
            // Editor restoration still resolves each identity before applying a preset.
            if (forSeedRecheck && value is ModelKeySetFilter &&
                property.Name == nameof(ModelKeySetFilter.Any)) continue;
            object? child = property.GetValue(value);
            if (forSeedRecheck && property.Name == nameof(CombatCardRewardSequenceSearchCondition.Slots))
                child = value switch
                {
                    CombatCardRewardSequenceSearchCondition c => c.Slots.Take(c.Count).ToArray(),
                    CombatPotionRewardSequenceSearchCondition c => c.Slots.Take(c.Count).ToArray(),
                    MerchantColorlessSequenceSearchCondition c => c.Slots.Take(c.Count).ToArray(),
                    RelicShopSequenceSearchCondition c => c.Slots.Take(c.Count).ToArray(),
                    _ => child
                };
            if (child is not null) VisitWorkbenchIntent(child, path + "." + property.Name, visitKey, forSeedRecheck);
            else if (nullability.Create(property).WriteState == NullabilityState.NotNull)
                throw new InvalidDataException("PresetRequiredValueMissing:" + path + "." + property.Name);
        }
    }

    private static bool HasAuthorityIncomplete(IEnumerable<SearchPresetUnresolvedReference> unresolved) =>
        unresolved.Any(item => item.Reason.StartsWith("CurrentSemanticDomainAuthorityIncomplete:", StringComparison.Ordinal));

    private sealed class SemanticUniverseIndex
    {
        private readonly Dictionary<string, HashSet<string>> _domains = new(StringComparer.Ordinal);
        private readonly HashSet<string> _all = new(StringComparer.Ordinal);
        private readonly HashSet<string> _complete = new(StringComparer.Ordinal);

        public SemanticUniverseIndex(RuntimeAuthoritySnapshot authority)
        {
            foreach (RuntimeSemanticDomainSnapshot domain in authority.SemanticUniverse)
            {
                var set = new HashSet<string>(
                    domain.Items.Select(item => item.StableIdentity).Where(value => !string.IsNullOrWhiteSpace(value)),
                    StringComparer.Ordinal);
                _domains[domain.Domain] = set;
                _all.UnionWith(set);
                if (domain.AuthorityComplete) _complete.Add(domain.Domain);
            }
        }

        public bool Contains(ModelKey key) => key.IsValid && _all.Contains(key.Serialized);

        public bool TryResolveAny(
            ModelKey key,
            string path,
            List<SearchPresetUnresolvedReference> unresolved)
        {
            string[] candidateDomains = key.Category switch
            {
                BaseGameModelKeys.Categories.Character => new[] { RuntimeAuthorityDomains.Characters },
                BaseGameModelKeys.Categories.Card => new[] { RuntimeAuthorityDomains.Cards },
                BaseGameModelKeys.Categories.Relic => new[] { RuntimeAuthorityDomains.Relics },
                BaseGameModelKeys.Categories.Potion => new[] { RuntimeAuthorityDomains.Potions },
                // Ancient identities are EVENT:* in the current Beta111 runtime authority,
                // so EVENT references may legitimately live in either domain.
                BaseGameModelKeys.Categories.Event => new[] { RuntimeAuthorityDomains.Events, RuntimeAuthorityDomains.Ancients },
                _ => Array.Empty<string>()
            };

            if (candidateDomains.Length > 0)
            {
                foreach (string domain in candidateDomains)
                {
                    if (_domains.TryGetValue(domain, out HashSet<string>? values) && values.Contains(key.Serialized))
                        return true;
                }
                foreach (string domain in candidateDomains)
                {
                    if (!_complete.Contains(domain))
                    {
                        unresolved.Add(new SearchPresetUnresolvedReference(
                            path,
                            key.Serialized,
                            "CurrentSemanticDomainAuthorityIncomplete:" + domain));
                        return false;
                    }
                }
                unresolved.Add(new SearchPresetUnresolvedReference(path, key.Serialized, "StableIdentityMissingFromCurrentSemanticUniverse"));
                return false;
            }

            if (_all.Contains(key.Serialized)) return true;
            if (_complete.Count != _domains.Count)
            {
                unresolved.Add(new SearchPresetUnresolvedReference(path, key.Serialized, "CurrentSemanticDomainAuthorityIncomplete:UnknownCategory"));
                return false;
            }
            unresolved.Add(new SearchPresetUnresolvedReference(path, key.Serialized, "StableIdentityMissingFromCurrentSemanticUniverse"));
            return false;
        }
    }
}
