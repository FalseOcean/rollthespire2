using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;
using System.Text.Json;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private string? _lastLoggedFeedback;
    private bool _openingFeedbackSource;
    internal Action<string, string, object, bool>? FeedbackAction { get; set; }
    private void ObserveAction(string action, object data) =>
        FeedbackAction?.Invoke(action, LastRequest?.RequestId.Serialized ?? "", data, false);
    internal SearchResultFeedback? FeedbackSource { get; private set; }

    internal event Action? MismatchRequested
    {
        add => _requestBar.MismatchRequested += value;
        remove => _requestBar.MismatchRequested -= value;
    }

    // Only an explicit navigation from a result list supplies an origin.
    // Reconfiguring the same prediction preserves the comparison. Typing,
    // randomizing or opening an unrelated record severs it, even for equal seeds.
    internal void WithResultSource(SearchResultFeedback? source, Action open)
    {
        FeedbackSource = source;
        _openingFeedbackSource = true;
        try
        {
            open();
            if (source is null || _liveRunPremises is not null || source.Row.Seed != CurrentDraft.RawSeed)
                ClearFeedbackSource();
            else _requestBar.ShowMismatchEntry(true);
        }
        catch { ClearFeedbackSource(); throw; }
        finally { _openingFeedbackSource = false; }
    }

    private void ClearFeedbackSource()
    {
        FeedbackSource = null;
        _requestBar.ShowMismatchEntry(false);
    }

    internal void RecordViewedAnalysis()
    {
        try
        {
            if (CaptureFeedbackEvidence() is not { } view) return;
            string json = JsonSerializer.Serialize(view);
            if (json == _lastLoggedFeedback) return;
            RuntimeLog.Info("analysisViewObserved=true;data=" + json);
            _lastLoggedFeedback = json;
        }
        catch (Exception ex)
        {
            RuntimeIssueLedger.Current.Record(ex, "FeedbackMetadataCaptureFailed", "AnalysisPage",
                "RecordViewedAnalysis", "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
        }
    }

    // Read the already projected view. Exporting must never choose a route or rerun a prediction.
    internal object? CaptureFeedbackEvidence(bool detailed = false)
    {
        if (LastFacts is not { } facts) return null;
        return new
        {
            Source = "SeedAnalysis.LastFacts",
            LiveRoomCounts = _liveRunPremises?.Rooms.Select(a => new { a.Act, Key = a.Key.Serialized,
                Events = a.RawEvents.Length, Normal = a.NormalEncounters.Length, Elite = a.EliteEncounters.Length,
                Bosses = a.Bosses.Select(k => k.Serialized) }),
            RequestId = facts.Context.RequestId.Serialized,
            Seed = facts.CanonicalSeed, GameVersion = facts.DetectedGameVersion,
            Rules = LastRequest?.Authority.VersionResolution.SemanticProfileId.ToString(),
            Character = facts.Context.CharacterKey.Serialized, facts.Context.Ascension, facts.Context.PlayersCount,
            facts.Context.PlayerSlotIndex, facts.Context.UnlockSnapshotFingerprint, facts.Context.CatalogFingerprint,
            InputStatus = facts.InputStatus.ToString(), facts.InputIssue, facts.ModelAssumptions,
            ViewSelection = new { Opening = _selectedNeowRelicKey.IsValid ? _selectedNeowRelicKey.Serialized : null,
                PreferredOpeningChoiceSlotIndex, PreferredOpeningRouteId, PreferredRewardRouteGroupId,
                AncientPremises = LastRequest?.AncientOptionConditions },
            Neow = facts.Neow is { } neow ? new
            {
                Status = neow.Status.ToString(), neow.IssueCode,
                Choices = neow.Choices.Select(c => new
                {
                    c.SlotIndex, Key = c.RelicKey.Serialized, IdentityPrecision = c.IdentityPrecision.ToString(),
                    IdentityEvidence = c.EvidenceCode.ToString(),
                    EffectPrecision = c.EffectPrecision.ToString(), Evidence = c.EffectEvidenceCode.ToString(),
                    Kaleidoscope = c.RelicKey == BaseGameModelKeys.Relics.Kaleidoscope ? CardOffers(c.EffectGroups) : null,
                    Bones = c.BonesOutcome is { } bones ? new
                    {
                        AvailableRouteCount = bones.OriginalRoutes.Count,
                        Routes = bones.OriginalRoutes.OrderByDescending(r => r.RouteId == PreferredOpeningRouteId ||
                                r.OpeningRewardContinuation?.Route.RouteId == PreferredOpeningRouteId)
                            .DistinctBy(r => string.Join("|", r.AcquisitionOrder.Select(k => k.Serialized)))
                            .Take(2).Select(r => new { r.RouteId, Order = r.AcquisitionOrder.Select(k => k.Serialized),
                                Curse = r.SharedContinuation.FinalCurseKey?.Serialized,
                                Kaleidoscope = r.RelicScopedResults.Where(v => v.SourceRelicKey == BaseGameModelKeys.Relics.Kaleidoscope)
                                    .Select(v => CardOffers(v.EffectGroups)) })
                    } : null
                })
            } : null,
            Ancients = facts.World?.Ancients.Select(a => new { a.Act, Key = a.AncientKey.Serialized,
                IdentityEvidence = a.IdentityEvidenceCode.ToString(), OptionEvidence = a.OptionEvidenceCode.ToString(),
                IdentityPrecision = a.IdentityPrecision.ToString(), OptionPrecision = a.OptionPrecision.ToString(),
                Status = a.OptionsEvaluationStatus.ToString(), a.OptionIssueCode, a.OptionReplayAssumption,
                Options = a.Options.Select(o => o.OptionKey.Serialized) }),
            WorldIssue = facts.World?.AncientIssueCode,
            Section = PageKeys.ElementAtOrDefault(_wbPage),
            EnvironmentMode,
            ResultDomains = detailed ? CaptureProjectedResults(facts) : null
        };
    }

    // A click can afford a richer snapshot than the operation history. These
    // are existing facts and completed view caches. In particular do not call
    // map generation, lazy preview functions, the notebook or an Exact check.
    private object CaptureProjectedResults(Core.Prediction.SeedPredictionFacts facts)
    {
        var parts = new Dictionary<string, JsonElement>();
        void Add(string name, object? value)
        {
            if (value is null) return;
            try { parts[name] = JsonSerializer.SerializeToElement(value, SearchFeedbackAttempt.Json); }
            catch (Exception error)
            {
                parts[name] = JsonSerializer.SerializeToElement(new { Status = "capture-failed", Reason = error.ToString() });
            }
        }
        Add("Warnings", facts.Warnings);
        Add("Diagnostics", facts.Diagnostics);
        Add("LiveRunPremises", _liveRunPremises);
        Add("SearchTargets", _searchGoals);
        Add("Opening", facts.Neow?.Choices.Select(c => new
        {
            c.SlotIndex, c.RelicKey, c.IdentityPrecision, c.EffectPrecision, c.EffectGroups,
            Routes = c.BonesOutcome?.OriginalRoutes.Select(route => new
            {
                route.RouteId, route.AcquisitionOrder, route.Precision, route.EffectiveRouteStatus,
                route.RouteProjectionStatus, route.PlayerChoiceSelections, route.SharedContinuation.FinalCurseKey,
                RewardRoute = route.OpeningRewardContinuation?.Route,
                Relics = route.RelicScopedResults.Select(r => new { r.SourceRelicKey, r.Precision, r.EffectGroups })
            })
        }));
        Add("Party", facts.Party);
        Add("CustomOpening", _customOpening);
        Add("World", facts.World);
        Add("Relics", facts.Relics);
        Add("CombatRewards", Rewards(facts.CombatRewards));
        Add("ExpandedRewards", Rewards(_expandedRewards));
        Add("CustomRewards", new { Battles = _customBattles, Issue = _customBattleIssue, Inputs = _customInputs });
        Add("Merchant", _merchantProjection);
        Add("MarkedPrices", _markedPrices);
        Add("Events", _eventProjection);
        Add("EventTransformResults", _eventTransformResults);
        Add("StableEventResults", _stableEventResults);
        Add("Maps", _overviewMaps.Select(pair => new
        {
            Act = pair.Key, State = pair.Value.Status, Error = pair.Value.Exception?.ToString(),
            Result = pair.Value.IsCompletedSuccessfully ? pair.Value.Result : null,
            FromObservedMap = _liveRouteKey is not null && _routeBook?.Seen.ContainsKey(pair.Key) == true
        }));
        Add("DrawnRoutes", _overviewRoutes.Select(pair => new { Act = pair.Key, pair.Value.Coordinates }));
        // ValueTuple fields are otherwise written as empty objects.
        if (_mapComparison is { IsCompletedSuccessfully: true } map)
            Add("MapComparison", new
            {
                Properties = map.Result.Properties.Select(p => new { p.Condition, p.Value, p.Split }),
                Routes = map.Result.Routes.Select(p => new { p.Route, p.Match }),
                Prefixes = map.Result.Prefixes.Select(p => new { p.Prefix, p.Met })
            });
        Add("View", new
        {
            _standardRewardCount, _customRewardCount, _revealRequestedRewards, _showStandardOpening,
            _shopSection, _moreShops, _routeSubview, _overviewRouteMetrics, _unknownJuzuOverride, _liveJuzuPreview,
            _declaredCapsulePickups, _pandoraCountOverride
        });
        return parts;

        static object? Rewards(Core.Rewards.NormalCombatRewardSequencePredictionResult? rewards) => rewards is null ? null : new
        {
            rewards.Status, rewards.Act, rewards.ActKey, rewards.IssueCode, rewards.AuthorityFingerprint,
            rewards.Precision, rewards.RngCallCount, rewards.ProjectionScope, rewards.RouteSelectionMode,
            rewards.RealOpeningRewardRouteCount, rewards.ProjectedOpeningRewardRouteCount, rewards.Diagnostics,
            rewards.Battles, Routes = rewards.Routes.Select(r => new
            {
                r.RouteGroupId, r.EquivalentRoutes, r.Status, r.Battles, r.Precision, r.IssueCode, r.ContinuationFingerprint
            })
        };
    }

    private static object[] CardOffers(IReadOnlyList<PredictedEffectGroup> groups) =>
        groups.Select(g => new { g.GroupId, g.GroupOrder,
            Cards = g.OrderedItems.Where(i => i.Kind == PredictedEffectKind.AddCard)
                .Select(i => new { i.ItemOrder, Key = i.TargetKey?.Serialized, i.HasGlam }).ToArray() })
            .Where(g => g.Cards.Length > 0).ToArray();
}
