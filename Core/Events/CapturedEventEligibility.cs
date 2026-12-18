using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Events;

// Static rules use identity, source, Act, profile and immutable player facts.
// A captured catalogue owns these answers. Shuffle order and the opening
// Ancient cursor are still evaluated for every seed.
internal sealed class CapturedEventEligibility
{
    private readonly record struct Context(RuntimeProfileId Profile, int Act, EventImmutableEligibilityContext Eligibility);
    private static readonly ConditionalWeakTable<Beta109EventCatalogAuthoritySnapshot,
        ConcurrentDictionary<Context, CapturedEventEligibility>> Catalogues = new();
    private readonly Context _context;
    private readonly ConcurrentDictionary<(ModelKey Key, EventPoolSourceKind Source), EventStaticEligibilityResult> _rules = new();

    private CapturedEventEligibility(Context context) => _context = context;

    internal static CapturedEventEligibility For(Beta109EventCatalogAuthoritySnapshot catalogue,
        RuntimeProfileId profile, int act, EventImmutableEligibilityContext eligibility) =>
        Catalogues.GetValue(catalogue, static _ => new())
            .GetOrAdd(new(profile, act, eligibility), static context => new(context));

    internal EventStaticEligibilityResult Evaluate(EventPoolSequenceProjector.Candidate candidate) =>
        _rules.GetOrAdd((candidate.EventKey, candidate.Source), static (key, context) =>
        {
            var rule = EventStaticEligibilityCatalog.Evaluate(key.Key, context.Act, context.Profile, key.Source, context.Eligibility);
            return rule.AllowedActs is int[] { Length: > 0 } acts
                ? rule with { AllowedActs = Array.AsReadOnly(acts) } : rule;
        }, _context);
}
