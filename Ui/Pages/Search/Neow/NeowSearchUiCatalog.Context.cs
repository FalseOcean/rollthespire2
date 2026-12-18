using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Ui.Pages.Search.Neow;

internal sealed partial record NeowSearchUiCatalog
{
    internal static NeowSearchUiCatalog FromAuthority(RuntimeContextAuthoritySnapshot authority)
    {
        var catalog = FromAuthority(authority.ProfileId, authority.Character.CharacterKey, authority.EffectAuthority);
        if (authority.ProfileId != RuntimeProfileId.Beta111 ||
            authority.CapturedNeowOffers == null && authority.VanillaNeowCatalogExact != true) return catalog;
        var preparation = authority.NeowPreparation;
        var candidates = new HashSet<ModelKey>(preparation.EligibleCurses);
        foreach (var curse in preparation.EligibleCurses)
        {
            var pool = preparation.ForCurse(curse);
            candidates.UnionWith(pool.FixedCandidates);
            foreach (var choice in pool.AppendChoices)
            {
                if (choice.TrueEligible) candidates.Add(choice.TrueCandidate);
                if (choice.FalseEligible) candidates.Add(choice.FalseCandidate);
            }
        }
        if (authority.CapturedNeowOffers is { PossibleExtraOffers.IsDefaultOrEmpty: false } extended)
            candidates.UnionWith(extended.PossibleExtraOffers);
        return catalog with { RouteRelics = candidates.OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray(),
            RouteEligibilityComplete = authority.HasExactModernNeowIdentityInputs &&
                authority.CapturedNeowOffers is not { PossibleExtraOffers.IsDefaultOrEmpty: false } };
    }

    internal static IReadOnlyList<ModelKey> OrdinaryIdentities(RuntimeContextAuthoritySnapshot authority)
    {
        // A vanilla snapshot elides the canonical list when it matches the built-in one.
        var identities = authority.CapturedNeowOffers?.AllPossibleRelics is { } captured
            ? (IReadOnlyList<ModelKey>)captured : BaseGameModelKeys.Relics.AllNeow;
        return identities.Distinct().OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<ModelKey> AllRuntimeIdentities() => ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.Neow>().AllPossibleOptions
        .Where(o => o.Relic is not null).Select(o => new ModelKey("RELIC", o.Relic!.Id.Entry))
        .Distinct().OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray();

    public static IReadOnlySet<ModelKey> CaptureModeAllowedIdentities(ModelKey character, int ascension, int count)
    {
        var model = ModelDb.GetById<CharacterModel>(new ModelId("CHARACTER", character.Entry));
        var players = Enumerable.Range(0, count).Select(i => Player.CreateForNewRun(model, UnlockState.none, (ulong)(i + 1))).ToArray();
        var run = DetachedStandardRunBinding.Create(players, ascension, "000000000000");
        // Only the run-mode gate here: do not infer unlock eligibility from UnlockState.none.
        return AllRuntimeIdentities().Where(k => ModelDb.GetById<RelicModel>(new ModelId(k.Category, k.Entry)).IsAllowed(run)).ToHashSet();
    }

    // Main-thread UI capture only. Never attach these temporary players/run to RunManager.
    // The other temporary players supply population count for IsAllowed; no outcomes are simulated.
    public static NeowSearchUiCatalog CaptureForPicker(ModRuntimeSnapshot runtime, ModelKey character,
        int ascension, int players, int seat, UnlockState unlocks,
        RolltheSpire2.Core.Authority.RuntimeContextAuthoritySnapshot? sharedAuthority = null)
    {
        string seed = RolltheSpire2.Compatibility.ProfileSeedGenerator.CreateProbeSeed(runtime.Profile);
        sharedAuthority ??= RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(runtime.Profile, seed,
            CharacterIdentity.FromKey(character), ascension, runtime.Detection.DisplayVersion, players, seat,
            explicitUnlockState: unlocks);
        var catalog = FromAuthority(sharedAuthority);
        bool modern = sharedAuthority.ProfileId == RuntimeProfileId.Beta111;
        if (sharedAuthority.EffectAuthority is null)
        {
            // The seat can have a captured offer menu without a captured deck
            // or effect catalog. Only use the actual menu in that case.
            if (modern && (sharedAuthority.CapturedNeowOffers != null || sharedAuthority.VanillaNeowCatalogExact == true))
                return catalog;
            throw new InvalidOperationException("Picker candidate capture unavailable");
        }
        if (modern && catalog.OrdinaryRelics.Count == 0) return catalog;

        // An optional native drop check must not erase unrelated captured cards,
        // potions or opening options. Do not construct a foreign character or
        // evaluate a foreign relic predicate just to narrow the picker.
        try
        {
            return NarrowRuntimeCatalog(catalog, character, players, seat, ascension, unlocks, seed, modern);
        }
        catch (Exception error) when (modern)
        {
            // A custom act list can make even a temporary run impossible. Only the
            // extra relic filter depended on that run. Preserve the observed menu.
            RuntimeIssueLedger.Current.Record(error, "EditorCatalogCaptureFailed", nameof(NeowSearchUiCatalog),
                "OptionalRelicEligibility", "issues.capture_failed", RuntimeIssueSeverity.Warning);
            return WithoutRelicProof(catalog);
        }
    }

    private static NeowSearchUiCatalog WithoutRelicProof(NeowSearchUiCatalog catalog) => catalog with
    {
        CompleteCandidatePools = catalog.CompleteCandidatePools
            .Where(pool => pool != NeowCandidatePoolKind.OrdinaryRelics).ToHashSet()
    };

    private static NeowSearchUiCatalog NarrowRuntimeCatalog(NeowSearchUiCatalog catalog, ModelKey character,
        int players, int seat, int ascension, UnlockState unlocks, string seed, bool modern)
    {
        var model = ModelDb.GetByIdOrNull<CharacterModel>(new ModelId(character.Category, character.Entry));
        if (model is null || model.GetType().Assembly != typeof(CharacterModel).Assembly)
            return WithoutRelicProof(catalog);
        var temporaryPlayers = Enumerable.Range(0, players)
            .Select(i => Player.CreateForNewRun(model, unlocks, (ulong)(i + 1))).ToArray();
        var run = DetachedStandardRunBinding.Create(temporaryPlayers, ascension, seed);
        bool NativeOrUnknown(ModelKey key)
        {
            var relic = ModelDb.GetByIdOrNull<RelicModel>(new ModelId(key.Category, key.Entry));
            return relic is null || relic.GetType().Assembly != typeof(RelicModel).Assembly || relic.IsAllowed(run);
        }
        var relics = catalog.OrdinaryRelics.Where(NativeOrUnknown).ToArray();
        if (modern) return catalog with { OrdinaryRelics = relics };
        var owner = temporaryPlayers[seat];
        var allowed = ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.Neow>().AllPossibleOptions
            .Where(o => o.Relic is { } relic &&
                (relic.GetType().Assembly != typeof(RelicModel).Assembly || relic.IsAllowedAtNeow(owner)))
            .Select(o => new ModelKey("RELIC", o.Relic!.Id.Entry)).Distinct().ToArray();
        return catalog with { RouteRelics = allowed, OrdinaryRelics = relics,
            BonesNeowRelics = allowed.Where(k => k != BaseGameModelKeys.Relics.NeowsBones).ToArray(), RouteEligibilityComplete = true };
    }
}
