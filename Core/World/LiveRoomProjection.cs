using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Core.World;

internal sealed record ObservedAncientOffer(ModelKey Key, bool Locked);
internal sealed record ObservedAncientMenu(int Act, int Slot, ModelKey Ancient,
    System.Collections.Immutable.ImmutableArray<ObservedAncientOffer> Offers);

// Analysis only. The observed queues already include discovery edits and post-shuffle hooks.
// Keep the opening cursor semantics of the seed report, regardless of the current floor.
internal static class LiveRoomProjection
{
    private const string Evidence = "live.act.room-set";
    private const SourceAuthority Native = SourceAuthority.OfficialRuntimeExact;
    private const SnapshotCompleteness Complete = SnapshotCompleteness.Complete;
    private const PredictionPrecision Exact = PredictionPrecision.Exact;

    internal static SeedPredictionFacts Apply(SeedPredictionRequest request, SeedPredictionFacts facts,
        IReadOnlyList<PredictorActState> rooms, bool startedWithNeow, IReadOnlyList<ObservedAncientMenu> observed)
    {
        var world = facts.World ?? WorldPredictionResult.Unknown("MissingWorldPrediction");
        var selected = world.SelectedActs.ToList();
        var bosses = world.Bosses.ToList();
        var ancients = world.Ancients.ToList();
        var encounters = world.EncounterSequences.ToList();
        var events = world.EventPoolSequencePrediction?.Acts.ToList() ?? [];
        var issues = world.EventSequenceIssues.ToDictionary();
        var source = request.Authority.WorldAuthority;
        var generation = source?.Beta109Generation;
        var menus = facts.AncientMenuSources;
        var failures = new List<PredictionDiagnostic>();
        var liveEvents = new HashSet<int>();
        var predictMenu = new Lazy<Func<AncientPredictionResult, AncientOptionConditionProfile, AncientPredictionResult>>(
            () => WorldPredictionEngine.BindAncientMenu(request, facts.CanonicalSeed, source!));
        var estimateMenu = new Lazy<Func<AncientPredictionResult, AncientOptionConditionProfile, AncientPredictionResult>>(
            () => WorldPredictionEngine.BindAncientMenu(request, facts.CanonicalSeed, menus!.ModeledWorld));

        foreach (var row in rooms)
        {
            int act = row.Act;
            if (!row.Key.IsValid) continue;
            while (selected.Count < act) selected.Add(default);
            if (selected[act - 1].IsValid && selected[act - 1] != row.Key)
            {
                bosses.RemoveAll(b => b.Act == act);
                ancients.RemoveAll(a => a.Act == act);
                encounters.RemoveAll(a => a.Act == act);
                events.RemoveAll(a => a.Act == act);
            }
            selected[act - 1] = row.Key;
            if (row.Bosses.Length > 0)
            {
                bosses.RemoveAll(b => b.Act == act);
                bosses.AddRange(row.Bosses.Select((key, i) => new BossPredictionResult(
                    act, i + 1, key, Exact, Native, Complete, "", 0, Evidence)));
            }
            if (row.Ancient.IsValid)
            {
                var prior = ancients.FirstOrDefault(a => a.Act == act && a.AncientKey == row.Ancient);
                var identity = new AncientPredictionResult(act, row.Ancient, Exact, PredictionPrecision.Unknown,
                    Native, Complete, "", 0, "", 0, [], Evidence, "live.menu.unavailable");
                var observedMenu = observed.FirstOrDefault(m => m.Act == act && m.Slot == request.PlayerSlotIndex &&
                    m.Ancient == row.Ancient && m.Ancient.Entry != "NEOW");
                try
                {
                    if (source is not null && observedMenu is null)
                    {
                        prior = predictMenu.Value(identity, request.AncientOptionConditions);
                        if (menus is not null)
                        {
                            prior = SeedAnalysisModelResults.CombineAncient(prior, estimateMenu.Value(identity, request.AncientOptionConditions));
                        }
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    failures.Add(new(PredictionDiagnosticCodes.Exception, $"LiveAncientMenu.Act{act}: {error}"));
                }
                ancients.RemoveAll(a => a.Act == act);
                if (observedMenu is not null)
                    prior = identity with
                    {
                        Options = observedMenu.Offers.Select((item, i) =>
                            new AncientOptionPredictionResult(i + 1, item.Key, Exact, "live.ancient.buttons")
                            { IsLocked = item.Locked, IsSelectable = !item.Locked }).ToArray(),
                        OptionPrecision = Exact, OptionEvidenceCode = "live.ancient.buttons",
                        OptionsEvaluationStatus = AncientOptionsEvaluationStatus.EvaluatedNonEmpty
                    };
                ancients.Add((prior ?? identity) with { IdentityPrecision = Exact, Authority = Native, Completeness = Complete,
                    IdentityRngStream = "", IdentityRngCallCount = 0, IdentityRngTrace = [], IdentityEvidenceCode = Evidence });
            }
            if (row.NormalEncounters.Length + row.EliteEncounters.Length > 0)
            {
                encounters.RemoveAll(a => a.Act == act);
                encounters.Add(new(act, row.Key, Queue(row.NormalEncounters), Queue(row.EliteEncounters), Exact, ""));
            }
            if (row.RawEvents.Length == 0 && row.Bosses.Length == 0) continue;
            try
            {
                var shared = generation?.EventAuthority.OrderedSharedEventsRaw ?? [];
                var local = generation?.OrderedActCatalog.FirstOrDefault(a => a.ActKey == row.Key)?.OrderedRawEvents ?? [];
                var queue = row.RawEvents.Select(key =>
                {
                    bool isShared = shared.Contains(key) && !local.Contains(key);
                    var pool = isShared ? shared : local;
                    int ordinal = 0;
                    for (int i = 0; i < pool.Count; i++)
                        if (pool[i] == key) { ordinal = i + 1; break; }
                    var epochs = generation?.EventAuthority.EpochsInFilterOrder
                        .Where(e => e.MembershipExact && e.OrderedMemberKeys.Contains(key)).Select(e => e.EpochId).ToArray();
                    return new EventPoolSequenceProjector.Candidate(key,
                        isShared ? EventPoolSourceKind.Shared : EventPoolSourceKind.ActLocal, ordinal, epochs ?? []);
                }).ToList();
                int sharedCount = queue.Count(e => e.Source == EventPoolSourceKind.Shared);
                var prepared = new EventPoolSequenceProjector.PreparedAct(act, row.Key, queue,
                    queue.Count - sharedCount, sharedCount, 0, []);
                var context = new EventEffectiveCandidateContext(act == 1 && !startedWithNeow ? 0 : 1,
                    true, Evidence, generation is null ? EventImmutableEligibilityContext.Unknown :
                        EventImmutableEligibilityContext.From(generation));
                var projected = EventPoolSequenceProjector.Complete(request.Authority.ProfileId, prepared, context,
                    Native, Complete, 0, 0, Evidence, generation?.EventAuthority);
                events.RemoveAll(a => a.Act == act);
                events.Add(projected);
                liveEvents.Add(act);
                issues.Remove(act);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                failures.Add(new(PredictionDiagnosticCodes.Exception, $"LiveEvents.Act{act}: {error}"));
            }
        }
        var ordered = ancients.OrderBy(a => a.Act).ToArray();
        bool allActs = selected.Count > 0 && selected.All(k => k.IsValid) && rooms.Count == selected.Count;
        bool allBosses = allActs && rooms.All(a => a.Bosses.Length > 0);
        bool allAncients = allActs && rooms.All(a => a.Ancient.IsValid || a.Act == 1 && !startedWithNeow);
        bool allEvents = allActs && liveEvents.Count == selected.Count;
        bool allRooms = allBosses && allAncients && allEvents &&
            rooms.All(a => a.NormalEncounters.Length > 0 && a.EliteEncounters.Length > 0);
        return facts with
        {
            Diagnostics = facts.Diagnostics.Concat(failures).ToArray(),
            AncientMenuSources = menus is null ? null : new(menus.ModeledWorld, ordered, ordered),
            World = world with
            {
                SelectedActs = selected, Ancients = ordered, Bosses = bosses.OrderBy(b => b.Act).ThenBy(b => b.Ordinal).ToArray(),
                BossStatus = bosses.Count == 0 ? world.BossStatus : SeedDomainEvaluationStatus.Evaluated,
                AncientStatus = ordered.Length == 0 ? world.AncientStatus : SeedDomainEvaluationStatus.Evaluated,
                BossIssueCode = allBosses ? "" : world.BossIssueCode, AncientIssueCode = allAncients ? "" : world.AncientIssueCode,
                RoomGenerationIssueCode = allRooms ? "" : world.RoomGenerationIssueCode,
                EncounterSequences = encounters.OrderBy(a => a.Act).ToArray(),
                EventSequenceIssues = issues,
                EventSequenceReplayAssumption = allEvents ? "" : world.EventSequenceReplayAssumption,
                EventPoolSequencePrediction = liveEvents.Count == 0 ? world.EventPoolSequencePrediction :
                    EventPoolSequenceProjector.Build(request.Authority.ProfileId, events.OrderBy(a => a.Act).ToArray(),
                        allEvents ? Native : SourceAuthority.Incomplete, allEvents ? Complete : SnapshotCompleteness.Partial,
                        facts.Context.RequestId.Serialized, Evidence)
            }
        };
    }

    private static EncounterSequenceEntryResult[] Queue(IEnumerable<ModelKey> keys) =>
        keys.Select((key, i) => new EncounterSequenceEntryResult(i + 1, key)).ToArray();
}
