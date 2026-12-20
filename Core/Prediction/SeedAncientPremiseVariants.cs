using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Prediction;

public sealed record AncientPremiseObservationFailure(int Act, ModelKey Ancient, Exception Error);

/// <summary>
/// Bounded, request-owned Ancient option alternatives. Independent observations
/// stay shared. Preparation retains the existing per-Ancient 8/4 combination
/// cache; selecting an alternative never replays an entire seed or a route.
/// </summary>
public sealed class SeedAncientPremiseVariants
{
    private delegate AncientPredictionResult? MenuForAct(int act, AncientOptionConditionProfile conditions);

    private sealed record Variants(ModelKey[] Keys, AncientPredictionResult[] Results)
    {
        internal AncientPredictionResult Select(AncientOptionConditionProfile conditions)
        {
            int mask = 0;
            for (int i = 0; i < Keys.Length; i++)
                if (conditions.TryGetOptionEligibility(Keys[i], out bool eligible) && eligible) mask |= 1 << i;
            return Results[mask];
        }
    }

    private readonly SeedPredictionRequest _request;
    private readonly SeedPredictionFacts _facts;
    private readonly Dictionary<(int Act, ModelKey Ancient), Variants> _variants = [];
    public IReadOnlyList<AncientPremiseObservationFailure> Failures { get; }

    private SeedAncientPremiseVariants(SeedPredictionRequest request, SeedPredictionFacts facts)
    {
        _request = request; _facts = facts;
        var failures = new List<AncientPremiseObservationFailure>();
        bool conditionalWorld = facts.ModelAssumptions.ContainsKey(SeedPredictionDomainSelection.World);

        MenuForAct BindMenus(WorldAuthoritySnapshot? world, IReadOnlyList<AncientPredictionResult> identities)
        {
            if (identities.Count == 0) return (_, _) => null;
            var project = WorldPredictionEngine.BindAncientMenu(request, facts.CanonicalSeed, world!);
            return (act, conditions) =>
            {
                var known = identities.FirstOrDefault(a => a.Act == act);
                return known is { AncientKey.IsValid: true } ? project(known, conditions) : known;
            };
        }

        var strict = new Lazy<MenuForAct>(() => BindMenus(request.Authority.WorldAuthority,
            facts.AncientMenuSources?.Observed ?? facts.World?.Ancients ?? []));
        var conditionalMenus = new Lazy<MenuForAct>(() =>
        {
            if (facts.AncientMenuSources is not { } sources)
                throw new InvalidOperationException("AncientPremiseConditionalInputsUnavailable");
            var estimated = BindMenus(sources.ModeledWorld, sources.Modeled);
            return (act, conditions) =>
            {
                var observed = strict.Value(act, conditions);
                return estimated(act, conditions) is { } estimate ? SeedAnalysisModelResults.CombineAncient(observed, estimate) : observed;
            };
        });

        foreach (var ancient in facts.World?.Ancients ?? [])
        {
            if (ancient.OptionEvidenceCode.Value == "live.ancient.buttons") continue;
            var keys = AncientOptionConditionProfile.OptionsForAncient(ancient.AncientKey)
                .Where(key => request.AncientOptionConditions.ShowArrivalOption(key, request.Authority.IsVanilla)).ToArray();
            if (keys.Length == 0) continue;
            try
            {
                var menu = conditionalWorld || ancient.OptionReplayAssumption.Length > 0 ? conditionalMenus.Value : strict.Value;
                var results = new AncientPredictionResult[1 << keys.Length];
                for (int mask = 0; mask < results.Length; mask++)
                {
                    var conditions = request.AncientOptionConditions;
                    for (int i = 0; i < keys.Length; i++)
                        conditions = conditions.WithOptionEligibility(keys[i], (mask & (1 << i)) != 0);
                    var revised = menu(ancient.Act, conditions);
                    results[mask] = revised?.AncientKey == ancient.AncientKey
                        ? revised : throw new InvalidOperationException("AncientPremiseIdentityUnavailable");
                }
                _variants[(ancient.Act, ancient.AncientKey)] = new(keys, results);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Only this Ancient's edited premise is unavailable. Other
                // variants and the original facts remain usable with this cause.
                failures.Add(new(ancient.Act, ancient.AncientKey, error));
            }
        }
        Failures = failures.ToArray();
    }

    public static SeedAncientPremiseVariants Prepare(SeedPredictionRequest request, SeedPredictionFacts facts)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(facts);
        if (request.RequestId != facts.Context.RequestId ||
            request.Authority.UnlockSnapshotFingerprint != facts.Context.UnlockSnapshotFingerprint ||
            request.Authority.CatalogFingerprint != facts.Context.CatalogFingerprint)
            throw new ArgumentException("AncientPremiseFactsContextMismatch");
        return new(request, facts);
    }

    public bool HasVariants(int act, ModelKey ancient) => _variants.ContainsKey((act, ancient));

    public bool CanRevise(AncientOptionConditionProfile conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        if (conditions.DarvAllowPandorasBoxRelicSet != _request.AncientOptionConditions.DarvAllowPandorasBoxRelicSet)
            return false;
        if (_request.Authority.IsVanilla && _request.AncientOptionConditions.OrobasTouchOfOrobasConditionMet &&
            !conditions.OrobasTouchOfOrobasConditionMet) return false;
        return (_facts.World?.Ancients ?? []).All(ancient =>
            _variants.ContainsKey((ancient.Act, ancient.AncientKey)) ||
            !AncientOptionConditionProfile.OptionsForAncient(ancient.AncientKey)
                .Any(k => conditions.TryGetOptionEligibility(k, out bool next) &&
                    _request.AncientOptionConditions.TryGetOptionEligibility(k, out bool previous) && next != previous));
    }

    public SeedPredictionRevision Revise(AncientOptionConditionProfile conditions)
    {
        if (!CanRevise(conditions))
            throw new InvalidOperationException("AncientPremiseRevisionUnavailable",
                Failures.FirstOrDefault()?.Error);
        var request = _request.WithAncientOptionConditions(conditions);
        return new(request, _facts with
        {
            Context = _facts.Context with { RequestId = request.RequestId },
            World = _facts.World is { } world ? world with
            {
                Ancients = world.Ancients.Select(a => _variants.TryGetValue((a.Act, a.AncientKey), out var variants)
                    ? variants.Select(conditions) : a).ToArray()
            } : null,
            Diagnostics = _facts.Diagnostics.Select(d => d.Code == PredictionDiagnosticCodes.RequestId
                ? d with { Value = request.RequestId.Serialized } : d).ToArray()
        });
    }
}
