using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record NeowPartyPlayer(RuntimeContextAuthoritySnapshot Authority,
    ModelKeySetFilter[] RichGates, ModelKey[] RequiredOffers, NeowReplayPlan Offers,
    NeowReplayPlan[] Predicates, (ulong Any, ulong All, ulong Ban)[]? Gates)
{
    internal ulong? RequiredCurseMask { get; } = CompileCurseMask(Offers, Gates);

    private static ulong? CompileCurseMask(NeowReplayPlan plan, (ulong Any, ulong All, ulong Ban)[]? gates)
    {
        if (gates is null || !plan.Authority.IdentityAuthorityExact) return null;
        ulong curses = 0;
        foreach (var id in plan.Authority.EligibleCurseRelicIds)
        {
            if (NeowIdentityOfferFacts.IsPositiveCandidate(id)) return null;
            curses |= Beta110FastRelicCatalog.Bit(id);
        }
        ulong allowed = curses;
        foreach (var gate in gates)
        {
            ulong all = gate.All & curses;
            if (all != 0) allowed &= System.Numerics.BitOperations.IsPow2(all) ? all : 0;
            if (gate.Any != 0 && (gate.Any & ~curses) == 0) allowed &= gate.Any;
            allowed &= ~gate.Ban;
        }
        return allowed == curses ? null : allowed;
    }
}

internal sealed class NeowPartyProgram(NeowPartyPlayer[] players, NeowReplayPlan[] plans, bool optimize)
{
    private readonly NeowPartyPlayer[] _cpuPlayers = players;
    private readonly NeowReplayPlan[] _cpuPlans = plans;
    private readonly bool _optimize = optimize;
    internal bool UsesCurseGate { get; } = optimize && players.Any(player => player.RequiredCurseMask.HasValue);
    internal NeowCpuFourWayPreGate? FourWay { get; } = optimize && players.Length > 0 ? NeowCpuFourWayPreGate.TryCompileParty(players[0]) : null;
    internal double? FirstCurseReach { get; } = optimize && players.Length > 0 && players[0].RequiredCurseMask is { } allowed
        ? players[0].Offers.Authority.EligibleCurseRelicIds.Count(id => (allowed & Beta110FastRelicCatalog.Bit(id)) != 0) /
            (double)players[0].Offers.Authority.EligibleCurseRelicIds.Length
        : null;
    private static bool MatchesRichOffers(ulong root, NeowPartyPlayer player)
    {
        var offers = ModernNeowIdentityPredictor.PredictModernCore(root, player.Authority, Beta111Profile.Instance, true).RelicKeys;
        return player.RichGates.All(gate => PartyInitialQuery.Matches(gate, offers)) && player.RequiredOffers.All(offers.Contains);
    }
        private bool MatchesOffers(ulong root, NeowPartyPlayer player, out NeowReplayObservation observation)
        {
            if (player.RequiredCurseMask is { } allowed)
            {
                byte curse = NeowPartyReplay.ObserveCurse(root, player.Offers, out var rng);
                if ((allowed & Beta110FastRelicCatalog.Bit(curse)) == 0) { observation = default; return false; }
                observation = NeowPartyReplay.ObserveAfterCurse(root, player.Offers, curse, rng);
            }
            else observation = NeowPartyReplay.Observe(root, player.Offers);
            if (player.Gates is null) return MatchesRichOffers(root, player);
            ulong top = Beta110FastRelicCatalog.Bit(observation.First) | Beta110FastRelicCatalog.Bit(observation.Second) |
                Beta110FastRelicCatalog.Bit(observation.Curse);
            // Each Any row is an independent gate. Combining them into one OR
            // would weaken the whole authored conjunction.
            foreach (var gate in player.Gates)
                if (gate.Any != 0 && (top & gate.Any) == 0 || (top & gate.All) != gate.All || (top & gate.Ban) != 0) return false;
            return true;
        }
        internal bool MatchesInitialOffers(ulong root)
        {
            foreach (var player in _cpuPlayers)
                if (!MatchesOffers(root, player, out _)) return false;
            return true;
        }
        internal bool MatchesInitialOffersReference(ulong root) => _cpuPlayers.All(p => MatchesRichOffers(root, p));
        internal bool Matches(ulong root)
        {
            if (!_optimize) return MatchesInitialOffersReference(root) && _cpuPlans.All(plan => NeowPartyReplay.Matches(root, plan));
            Span<NeowReplayObservation> offers = stackalloc NeowReplayObservation[_cpuPlayers.Length];
            // All slots' initial gates still precede every local predicate/fault.
            for (int i = 0; i < _cpuPlayers.Length; i++)
                if (!MatchesOffers(root, _cpuPlayers[i], out offers[i])) return false;
            for (int i = 0; i < _cpuPlayers.Length; i++)
            {
                var player = _cpuPlayers[i];
                if (player.Predicates.Length == 0) continue;
                var observation = NeowPartyReplay.CompleteObservation(root, player.Predicates[0], offers[i]);
                foreach (var plan in player.Predicates)
                    if (!NeowPartyReplay.Matches(root, plan, observation)) return false;
            }
            return true;
        }
}
