using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Ui.Tooltips;
using System.Globalization;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private string _analysisKey="", _expectationText="", _conditionText="";
    private FamilySearchEtaProjectionV1? _previewEta;
    private readonly WorkbenchProbabilityPreviewQueue _probabilityPreview = new();
    private bool _probabilityPending;
    private string? _displayedEstimateBatch;
    private (string Batch, double? Total, double? Known)? _runProbability;
    private void InvalidateProbabilityPreview()
    {
        _probabilityPreview.Invalidate();
        _probabilityPending = false;
        _analysisKey = "";
    }

    private void InvalidateEnvironmentProbabilityPreview()
    {
        InvalidateProbabilityPreview();
        // The result/history surface belongs to its captured search, not this
        // draft's new environment. Only withdraw the draft estimate here.
        if (_persistence.Runtime.Receiving || _showResults) return;
        _draftCompileIssue = "";
        PresentPendingProbabilityPreview(awaitingRefresh: true);
    }

    private void PresentPendingProbabilityPreview(bool awaitingRefresh = false)
    {
        _displayedEstimateBatch = _showResults ? _persistence.ResultBatch?.Start?.BatchId : null;
        if (_showResults) _runProbability = null;
        _previewEta = null;
        // Pending includes waiting for the normal refresh tick to submit work.
        _probabilityPending = true;
        _expectationText = _conditionText = "";
        _familyEntries.Clear(); RenderFamilyDashboard();
        if (!_showResults) { _executionOrderPending = true; _executionOrderIssue = ""; }
        RenderExecutionOrder();
        _expectationContext = awaitingRefresh
            ? _text.Get("workbench.awaiting_updated_estimates")
            : _text.Get("workbench.calculating_current_conditions");
        PresentExpectations(null, null, null);
    }

    // Hiding must cancel in-flight work and reject late publication. Completed
    // presentation remains valid until query/context/language/estimate inputs change.
    private void SuspendProbabilityPreview()
    {
        _probabilityPreview.Invalidate();
        if (_probabilityPending) _analysisKey = "";
        _probabilityPending = false;
    }

    internal static string CompactNumber(double value, string language = "en", bool odds = false)
    {
        if(!double.IsFinite(value) || value<0) return "—";
        if (value >= 1e15) return value.ToString("0.##E+0", UiLanguages.Culture(language));
        int unit=0;while(value>=999.5 && unit<4){value/=1000;unit++;}
        return value.ToString(value >= 100 && !(odds && unit > 0) ? "0" : value >= 10 ? "0.#" : "0.##", UiLanguages.Culture(language)) +
            (unit == 0 ? "" : JsonUiTextProvider.CreateUi13(language).Get("number.suffix." + unit));
    }
    internal static string Rarity(double? probability, string language = "en") => probability is not { } p || !double.IsFinite(p) || p<0 || p>1
        ? "—" : p==0 ? "1 / ∞" : double.IsPositiveInfinity(1/p)
            ? "1 / 10^" + (-Math.Log10(p)).ToString("0.##", UiLanguages.Culture(language))
            : "1 / "+CompactNumber(1/p, language, odds: true);
    private string Rate(double? rate) => rate is >0 && double.IsFinite(rate.Value) ? _text.Format("workflow.rate",CompactNumber(rate.Value, _language)) : "—";
    // A mean per result is independent of the remaining target and the P99
    // horizon. Keep it in floating point even beyond the ordinal range.
    internal static double? AverageMilliseconds(double? probability, double? rate)
    {
        if (probability is not (> 0 and <= 1) || rate is not > 0 || !double.IsFinite(rate.Value)) return null;
        double ms = 1000d / rate.Value / probability.Value;
        return double.IsFinite(ms) ? ms : null;
    }

    // The conditions describe natural runs. Time is per delivered result
    // over the candidates actually checked by the selected plan.
    internal static double? DeliveryProbability(FamilySearchEtaProjectionV1? eta, double? natural)
    {
        if (eta is null || natural == 0) return natural;
        if (eta.AcceptedResultProbability is { } accepted) return accepted;
        return natural is { } p ? Math.Min(eta.DeliveryCoverage, p * eta.DeliveryProbabilityFactor) : null;
    }

    private string AverageText(double? quote, double? probability, double? rate, bool candidates, bool unverified)
    {
        if (candidates || unverified) return _text.Get("workflow.eta_unverified");
        if (probability == 0) return _text.Get("workflow.eta_zero");
        if (probability is not (> 0 and <= 1)) return _text.Get("workflow.eta_unknown");
        if (quote is >= 0 && double.IsFinite(quote.Value)) return EstimatedDuration(quote);
        if (rate is not > 0 || !double.IsFinite(rate.Value)) return _text.Get("workflow.eta_no_rate");
        return AverageMilliseconds(probability, rate) is { } ms ? EstimatedDuration(ms) : _text.Get("workflow.eta_large");
    }

    private string EstimatedDuration(double? ms) =>
        ms is >= 0 and < 100 ? "<" + Duration(100) : Duration(ms);

    private string Duration(double? milliseconds)
    {
        if(milliseconds is not { } ms || !double.IsFinite(ms) || ms<0) return "—";
        double seconds=ms/1000;
        return seconds<60 ? _text.Format("workflow.seconds",seconds.ToString("0.#",UiLanguages.Culture(_language))) :
            seconds<3600 ? _text.Format("workflow.minutes",(seconds/60).ToString("0.#",UiLanguages.Culture(_language))) :
            seconds<86400 ? _text.Format("workflow.hours",(seconds/3600).ToString("0.#",UiLanguages.Culture(_language))) :
            seconds<365.25*86400 ? _text.Format("workflow.days",CompactNumber(seconds/86400, _language)) :
            _text.Format("workflow.years",CompactNumber(seconds/(365.25*86400), _language));
    }
    private bool ShowBlockedSeeds => _persistence.EffectiveSeedRange == SearchSeedRange.Extended && _persistence.Preferences.ShowBlockedSeeds;
    private string AnalysisKey(string query) => query+_editorInputs.Freshness+_language+":"+Professional+":"+_persistence.EffectiveSearchTarget+":"+_persistence.Preferences.SearchMode+":"+_persistence.SearchWorkers+
        ":blocked="+ShowBlockedSeeds+
        ":range="+_persistence.EffectiveSeedRange+":mapped="+_persistence.AllowMappedCandidates+
        ":gpu="+FamilyDeviceProfileFoundation.Initialization.Capture().Revision+":gpuNumerics="+FamilyGpuNumerics.PreviewRevision+
        ":map="+_persistence.MapLossyPreferences.Identity+":gpuRootBatch="+_persistence.Preferences.GpuRootBatchSize+":compatibleHash="+_persistence.Preferences.UseCompatibleSeedHash;
    private string _draftCompileIssue="";
    private bool UpdateProbabilityPanel(WorkbenchSearchDraft draft,string serialized)
    {
        // The first restore can publish editor changes before the estimate surface exists.
        if (_showResults || !IsVisibleInTree() || _familyRows is null) return true;
        if(_analysisKey==AnalysisKey(serialized)) return _draftCompileIssue.Length==0;
        _displayedEstimateBatch = null;
        _analysisKey=AnalysisKey(serialized);_draftCompileIssue="";_expectationContext="";
        _probabilityPreview.Invalidate();
        _probabilityPending = false;
        CompiledSearch compiled;
        try { compiled=_editorInputs.Compile(draft, _runtime); }
        catch(Exception ex) {
            _draftCompileIssue=Explain(ex);
            PresentExecutionOrderFailure(_draftCompileIssue);
            _previewEta=null;_familyEntries.Clear();
            var q=draft.Query;
            void Pending(string id,bool present) {if(present)_familyEntries.Add(new(id,FamilyTitle(id),null,"—",""));}
            Pending("N",q.OpeningRoute is not null || q.StructuredOpeningEffects.Count>0 ||
                q.NeowOfferWhitelist is not null || !q.LegacyNeow.NeowRelics.IsEmpty);
            Pending("T",q.TransformationAggregate is not null || q.Players.Any(p => p.Conditions.TransformationAggregate is not null));
            Pending("C",q.HasCombatRewardConstraints);
            Pending("A",q.AncientBranches.Any(b=>b.OptionAny.Count>0||b.SeaGlassTargetAny.Count>0)||q.LegacyWorld.AncientOptionFilters.Count>0);
            Pending("V",q.VariantBossBranches.Count>0 || UnknownRoomPrefixRequirements.HasConditions(q));
            Pending("W",HasWorldObservations(q));
            Pending("Treasure", q.TreasureRelics is { IsEmpty: false });
            Pending("R",q.RelicSequenceConstraints.Count>0||q.RelicShopSequenceConditions.Count>0||q.StructuredOpeningEffects.Any(NeowReplayPlan.IsCapsule));
            Pending(MerchantRelicCondition.Domain, q.MerchantRelicConditions is { Count: > 0 } ||
                q.Players.Any(p => p.Conditions.MerchantRelicConditions is { Count: > 0 }));
            Pending(MerchantPotionCondition.Domain, q.MerchantPotionConditions is not null ||
                q.Players.Any(p => p.Conditions.MerchantPotionConditions is not null));
            Pending(FishingRodDrawResearch.Id, q.FishingRodDrawResearch);
            Pending("E",q.EventResultConditions.Count>0);
            Pending("M",q.StandardMaps.Count>0 || q.StandardMapRoutes.Count>0 || q.ElitePrefixResearch is not null);Pending("S",q.MerchantColorlessSequenceConditions.Count>0);
            ApplyFamilySources(q); RenderFamilyDashboard();PresentExpectations(null,null,null);
            return false;
        }
        PresentPendingProbabilityPreview();
        _probabilityPreview.Submit(new(_analysisKey, compiled, _persistence.EffectiveSearchTarget, _persistence.SearchWorkers, _persistence.Preferences.SearchMode == "CPU",
            _persistence.EffectiveFamilyOrder(_manualFamilyOrder)?.ToArray(), _persistence.MapLossyPreferences, _persistence.Preferences.GpuRootBatchSize, _persistence.Preferences.UseCompatibleSeedHash,
            SeedRange: _persistence.EffectiveSeedRange, ShowBlockedSeeds: ShowBlockedSeeds,
            AllowMappedCandidates: _persistence.AllowMappedCandidates && !_persistence.Preferences.SkipExactValidation));
        // Estimate failures do not change admission; canonical compile failures do.
        return true;
    }

    private void PollProbabilityPreview()
    {
        if (!IsVisibleInTree()) return;
        if (_showResults)
        {
            // Saved history has no captured execution plan. Leave an editor
            // completion in the queue until the player returns to the draft.
            if (_persistence.ResultBatch?.Start is not { } start || _runEta is null) return;
            string key = "run:" + start.BatchId + ":" + _language;
            if (_analysisKey != key)
            {
                _analysisKey = key;
                _draftCompileIssue = "";
                PresentPendingProbabilityPreview();
                var plan = start.Plan;
                _probabilityPreview.Submit(new(key, plan.Model.CompiledSearch, plan.TargetMatchCount, plan.WorkerCount,
                    _persistence.Preferences.SearchMode == "CPU", plan.RunOptions.ManualFamilyOrder, plan.MapLossy,
                    plan.RunOptions.GpuRootBatchSize, plan.RunOptions.UseCompatibleSeedHash, (plan, _runEta)));
            }
        }
        else if (_persistence.Runtime.Receiving) return;
        if (!_probabilityPreview.TryTake(out var completed) || completed is null || completed.Request.Key != _analysisKey) return;
        _probabilityPending = false;
        if (completed.Error is not null)
        {
            if (!_showResults) PresentExecutionOrderFailure(completed.Error.Message);
            // The worker records the complete failure even when this page is gone.
            _familyEntries.Clear(); RenderFamilyDashboard();
            _expectationContext = _text.Get("workbench.estimate_unavailable_for_these_conditions");
            PresentExpectations(null, null, null);
            return;
        }
        try
        {
            DescribeProbability(completed.Request.Compiled, completed.Preview!);
            RenderFamilyDashboard();
            if (_showResults) { UpdateRuntimeStats(); UpdateRuntimeVisibility(); }
        }
        catch (Exception ex)
        {
            RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex,
                "ProbabilityPresentationFailed", nameof(QueryWorkbenchFrame), "PresentEstimate", "issues.estimate_failed");
            if (!_showResults) PresentExecutionOrderFailure(ex.Message);
            _familyEntries.Clear(); RenderFamilyDashboard(); _expectationContext = _text.Get("issues.estimate_failed");
            PresentExpectations(null, null, null);
        }
        if (completed.Milliseconds >= 100)
            RuntimeLog.Info($"workbenchPreviewCompleted=true;elapsedMs={completed.Milliseconds:F1};background=true");
    }

    internal string DescribeProbability(CompiledSearch compiled) => DescribeProbability(compiled,
        WorkbenchProbabilityPreview.Compute(compiled, _persistence.EffectiveSearchTarget, _persistence.SearchWorkers, _persistence.Preferences.SearchMode == "CPU",
            _persistence.EffectiveFamilyOrder(_manualFamilyOrder), _persistence.MapLossyPreferences, _persistence.Preferences.GpuRootBatchSize, _persistence.Preferences.UseCompatibleSeedHash,
            seedRange: _persistence.EffectiveSeedRange, showBlockedSeeds: ShowBlockedSeeds,
            allowMappedCandidates: _persistence.AllowMappedCandidates && !_persistence.Preferences.SkipExactValidation));

    internal string DescribeProbability(CompiledSearch compiled, WorkbenchProbabilityPreview preview)
    {
        if (_mapThresholdState is { } thresholds && thresholds.Fingerprint != compiled.SemanticFingerprint)
            _mapThresholdState = null;
        if (_showResults && _persistence.ResultBatch?.Start is { } start)
            _runProbability = (start.BatchId, preview.Joint.Probability, preview.KnownConditionProbability);
        if (!_showResults) ApplyExecutionOrderPreview(preview);
        foreach (string issue in preview.Issues) RuntimeLog.Warn(issue);
        if (compiled.Context.Party is { } party)
        {
            var partyProbability = preview.Joint;
            _familyEntries.Clear(); _previewEta = preview.Eta;
            string PartyCost(string id)
            {
                var entry = preview.Costs.FirstOrDefault(pair => pair.Key.StartsWith(id + ".", StringComparison.Ordinal));
                return entry.Key is null ? "—" : BestQuotedSpeed(entry.Value.Cpu, entry.Value.Gpu);
            }
            var players = compiled.NormalizedQuery.Players;
            double? PartyTerm(string id) => partyProbability.KnownComponents.FirstOrDefault(c => c.Id == id)?.Probability;
            double? shared = PartyTerm("party:shared");
            if (players.Any(p => p.Conditions.CustomOpeningCardGoals is { Length: > 0 }))
                _familyEntries.Add(new(CustomOpeningProbability.Id, FamilyTitle(CustomOpeningProbability.Id),
                    PartyTerm(CustomOpeningProbability.Id), PartyCost(CustomOpeningProbability.Id), ""));
            bool sharedOptions = players.Any(p => p.Conditions.AncientBranches.Count > 0 || p.Conditions.TransformationAggregate is { UsesAncient: true } ||
                p.Conditions.LegacyWorld.AncientOptionFilters.Any(f => f.Act > 1) ||
                p.Conditions.LegacyWorld.AncientSeaGlassTargetFilters.Any(f => f.Act > 1));
            bool sharedMerchant = players.Any(p => p.Conditions.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.FakeMerchantOfferedFakeRelic));
            bool world = HasWorldObservations(compiled.NormalizedQuery) || PartyInitialQuery.HasWorld(compiled.NormalizedQuery);
            if (compiled.NormalizedQuery.TreasureRelics is { IsEmpty: false })
                _familyEntries.Add(new("Treasure", _text.Get("query.treasure.party.title"),
                    PartyTerm(TreasureRelicProbability.ComponentId), "—", _text.Get("workflow.shared")));
            if (world)
                _familyEntries.Add(new("W", FamilyTitle("W"), sharedOptions || sharedMerchant ? null : shared, PartyCost("W"),
                    _text.Get("workflow.shared"), JointlyAttributed: shared.HasValue && (sharedOptions || sharedMerchant)));
            void AddPersonal(string family, PlayerOfferQuery[] owners, string detail)
            {
                if (owners.Length == 0) return;
                var terms = owners.Select(p => (p.Slot, P: family == "R" && (p.Conditions.TreasureRelics is { IsEmpty: false } ||
                    p.Conditions.StructuredOpeningEffects.Any(NeowReplayPlan.IsCapsule) || !p.Conditions.LegacyNeow.CapsuleContainedRelics.IsEmpty ||
                    p.Conditions.LegacyNeow.RequireWarPaint || p.Conditions.LegacyNeow.RequireWhetstone)
                        ? null : PartyTerm($"party:player:{p.Slot}/{family}"))).ToArray();
                double? value = terms.Length == 1 ? terms[0].P : null;
                bool grouped = terms.All(t => t.P.HasValue);
                string note = terms.Length > 1 && terms.Any(t => t.P.HasValue)
                    ? string.Join("\n", terms.Select(t => $"P{t.Slot + 1} · " + (t.P.HasValue ? Rarity(t.P, _language) : _text.Get("coverage.unknown"))))
                    : "";
                if (family == "A") grouped = shared.HasValue;
                if (family == "E" && owners.SelectMany(p => p.Conditions.EventResultConditions).Any(c =>
                    c.Kind is EventResultConditionKind.FakeMerchantOfferedFakeRelic or EventResultConditionKind.MorphicGroveGroupInitialBasicsContains))
                {
                    var events = owners.SelectMany(p => p.Conditions.EventResultConditions).ToArray();
                    value = events.All(c => c.Kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains) ? PartyTerm("party:shared-morphic") :
                        events.All(c => c.Kind == EventResultConditionKind.FakeMerchantOfferedFakeRelic) && !world && !sharedOptions ? shared : null;
                    grouped = value.HasValue || partyProbability.JointlyPriced;
                    note = "";
                }
                _familyEntries.Add(new(family, FamilyTitle(family), value, PartyCost(family), detail,
                    string.Join(" / ", owners.Select(p => $"P{p.Slot + 1}")), grouped && value is null, note));
            }
            var openingOwners = players.Where(p => !p.Offers.IsEmpty || p.SelectedOption is not null || p.Conditions.OpeningRoute is not null).ToArray();
            var shelfOwners = players.Where(p => p.Conditions.MerchantRelicConditions.Count > 0).ToArray();
            var potionOwners = players.Where(p => p.Conditions.MerchantPotionConditions is not null).ToArray();
            if (shelfOwners.Length > 0 || potionOwners.Length > 0)
            {
                var resolver = RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language);
                AddPersonal(MerchantRelicCondition.Domain, shelfOwners, string.Join("\n", shelfOwners.SelectMany(p =>
                    p.Conditions.MerchantRelicConditions.Select(c => $"P{p.Slot + 1} · " + Editors.ShopSearchEditor.DescribeOrdinaryRelic(c, _text, resolver)))));
                AddPersonal(MerchantPotionCondition.Domain, potionOwners, string.Join("\n", potionOwners.SelectMany(p =>
                    p.Conditions.MerchantPotionConditions!.Select(c => $"P{p.Slot + 1} · " + Editors.ShopSearchEditor.DescribePotion(c, _text, resolver)))));
            }
            AddPersonal("N", openingOwners, string.Join("\n", openingOwners
                    .Select(p => $"P{p.Slot + 1} · " + (p.SelectedOption is null ? _text.Get("workbench.initial_offers") :
                        p.SelectedOption.Intent == Core.Effects.PartyNeowIntent.PremiseOnly ? _text.Get("workbench.premise_only") : _text.Get("workbench.selected_result")) + ": " +
                        string.Join(",", p.Offers.All.Concat(p.SelectedOption is null ? p.Conditions.OpeningRoute is { } n ? [n.RouteRelicKey] : [] : new[] { p.SelectedOption.Option }).Select(k =>
                            RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language).Resolve(k, GameContentKind.Relic))))));
            foreach (var family in new[] { "R", "S", "E", "A", "C" })
            {
                var owners = compiled.NormalizedQuery.Players.Where(p => family switch
                {
                    "R" => p.Conditions.TreasureRelics is { IsEmpty: false } || p.Conditions.RelicSequenceConstraints.Count > 0 || p.Conditions.RelicShopSequenceConditions.Count > 0 ||
                        p.Conditions.StructuredOpeningEffects.Any(NeowReplayPlan.IsCapsule) ||
                        !p.Conditions.LegacyNeow.CapsuleContainedRelics.IsEmpty || p.Conditions.LegacyNeow.RequireWhetstone || p.Conditions.LegacyNeow.RequireWarPaint,
                    "S" => p.Conditions.MerchantColorlessSequenceConditions.Count > 0 || p.Conditions.MerchantColorlessConditions.Count > 0,
                    "E" => p.Conditions.EventResultConditions.Count > 0,
                    "A" => p.Conditions.TransformationAggregate is { UsesAncient: true } ||
                        p.Conditions.AncientBranches.Any(b => b.OptionAny.Count > 0 || b.SeaGlassTargetAny.Count > 0) ||
                        p.Conditions.LegacyWorld.AncientOptionFilters.Count > 0 || p.Conditions.LegacyWorld.AncientSeaGlassTargetFilters.Count > 0,
                    "C" => p.Conditions.HasCombatRewardConstraints,
                    _ => false
                }).ToArray();
                AddPersonal(family, owners, family == "C"
                    ? _text.Get("workbench.probability.player_openings")
                    : string.Join(" · ", owners.Select(p => $"P{p.Slot + 1}")));
            }
            var transforms = players.Where(p => p.Conditions.TransformationAggregate is not null).ToArray();
            if (transforms.Length > 0)
            {
                var resolver = Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language);
                AddPersonal("T", transforms, string.Join("\n", transforms.SelectMany(p =>
                    SearchConditionSummary.DescribeTransformation(p.Conditions, _text, resolver)
                        .Select(line => $"P{p.Slot + 1} · {line}"))));
            }
            if (preview.Map is { } sharedMap)
                _familyEntries.Add(MapEntry(compiled, sharedMap, FamilyTitle("M"), PartyCost("M")));
            string premise = _text.Get("workbench.probability.independence");
            double? partyRate = EtaRate(_previewEta);
            _expectationText = ExpectationText(_previewEta?.FirstResultSearchMeanMs, partyProbability.Probability, partyRate, preview.KnownConditionProbability) + "\n" + premise;
            if (partyProbability.Probability is null)
                _expectationText += "\n" + _text.Get("workbench.probability.party_unknown");
            ApplyVariantOpeningPreview(preview);
            ApplyFamilySources(compiled.NormalizedQuery, partyProbability.JointlyPriced);
            _expectationContext = partyProbability.Probability is null ? UnpricedFamilyContext(premise) : premise;
            PresentExpectations(_previewEta?.FirstResultSearchMeanMs, partyProbability.Probability, partyRate, preview.KnownConditionProbability);
            _conditionText = premise + "\n" + string.Join("\n", partyProbability.KnownComponents.Select(c => c.Condition + " · " + Rarity(c.Probability, _language))) +
                "\n" + string.Join("\n", partyProbability.UnknownComponents);
            return _expectationText + "\n" + _conditionText;
        }
        var view=preview.View!;
        var q=compiled.NormalizedQuery;
        var names=RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language);
        string Name(ModelKey k) => names.Resolve(k,k.Category switch {
            "CARD"=>GameContentKind.Card,"RELIC"=>GameContentKind.Relic,"EVENT"=>GameContentKind.Event,
            "CHARACTER"=>GameContentKind.Character,"POTION"=>GameContentKind.Potion,"ENCOUNTER"=>GameContentKind.Encounter,
            "ACT"=>GameContentKind.Act,_=>GameContentKind.Relic });
        string Keys(IEnumerable<ModelKey> keys) => string.Join(" · ",keys.Select(Name));
        var relicKeys=q.RelicSequenceConstraints.SelectMany(c=>c.Keys.Any.Concat(c.Keys.All).Concat(c.Keys.Ban))
            .Concat(q.RelicShopSequenceConditions.SelectMany(c=>c.Slots).Where(k=>k.HasValue).Select(k=>k!.Value));
        string Probability(double? p) => Rarity(p, _language);
        var output=new List<string>();
        _familyEntries.Clear();
        _previewEta=preview.Eta;
        var costs=preview.Costs.ToDictionary(p=>p.Key,p=>BestQuotedSpeed(p.Value.Cpu,p.Value.Gpu));
        if (preview.TransformUsesGpu is bool gpuTransform &&
            (!costs.TryGetValue(TransformationAggregateFamily.Id, out var transformSpeed) || transformSpeed == "—"))
        {
            // An absent timing reference does not hide the planned processor.
            costs[TransformationAggregateFamily.Id] = gpuTransform ? "GPU" : "CPU";
        }
        string Cost(params string[] ids) {
            string FamilyName(string id)=>_text.Get(id switch {
                "N.Neow"=>"query.domain.neow","R.Relic"=>"query.domain.relics","W.World"=>"coverage.world",
                "V.VariantOpening"=>"workflow.family.v",
                "A.AncientOption"=>"query.domain.ancients",_=>"query.domain.events"});
            var found=ids.Where(costs.ContainsKey).Select(id=>ids.Length>1?FamilyName(id)+" · "+costs[id]:costs[id]).ToArray();
            return found.Length==0?"—":string.Join("\n",found.Distinct());
        }
        foreach(var row in view.Rows)
        {
            if(row.Kind is SearchProbabilityRowKind.EventResult or SearchProbabilityRowKind.FirstActUnknownEventPrefix) continue;
            var (title,detail,cost)=row.Kind switch {
                SearchProbabilityRowKind.Neow => (_text.Get("query.domain.neow"),Keys((q.OpeningRoute is { } n?new[]{n.RouteRelicKey}:q.LegacyNeow.NeowRelics.Any.Concat(q.LegacyNeow.NeowRelics.All))
                    .Concat(q.LegacyNeow.NeowRelics.Ban).Concat(q.NeowOfferWhitelist?.AllowedKeys??[])
                    .Concat(q.OpeningRouteRelicRequirement?.RequiredRelicKeys??[]).Concat(q.StructuredOpeningEffects.Where(c => !NeowReplayPlan.IsCapsule(c) || !view.Rows.Any(r => r.Kind == SearchProbabilityRowKind.Relic)).SelectMany(c=>c.OutputKeys))),
                    q.StructuredOpeningEffects.Any(c=>c.OutputKind==NeowStructuredOutputKind.Relic)?Cost("N.Neow","R.Relic"):Cost("N.Neow")),
                SearchProbabilityRowKind.Relic => (_text.Get("query.domain.relics"),Keys(relicKeys),Cost("R.Relic")),
                SearchProbabilityRowKind.CapsuleRelicJoint => (_text.Get("coverage.capsule.joint"),Keys(q.StructuredOpeningEffects.SelectMany(c=>c.OutputKeys).Concat(relicKeys).Distinct()),Cost("R.Relic","N.Neow")),
                SearchProbabilityRowKind.Ancient => (_text.Get("query.domain.ancients"),Keys(q.AncientBranches.SelectMany(b=>b.OptionAny).Concat(q.LegacyWorld.AncientOptionFilters.SelectMany(f=>f.Keys.All))),Cost("A.AncientOption","W.World")),
                SearchProbabilityRowKind.WorldEvent => (_text.Get("coverage.world"),Keys(q.EventSequenceConstraints.SelectMany(c=>c.Keys.Any.Concat(c.Keys.All).Concat(c.Keys.Ban))
                    .Concat(q.AncientBranches.Select(b=>b.AncientKey)).Concat(q.LegacyWorld.AncientIdentityFilters.SelectMany(f=>f.Keys.Any.Concat(f.Keys.All).Concat(f.Keys.Ban)))),Cost("W.World")),
                SearchProbabilityRowKind.CombatReward => (_text.Get("query.domain.combat_rewards"),Keys((q.CombatCardRewards?.Slots.Where(k=>k.HasValue).Select(k=>k!.Value)??[])
                    .Concat(q.CombatPotionRewards?.Slots.Where(p=>p.PotionKey.HasValue).Select(p=>p.PotionKey!.Value)??[])
                    .Concat(q.CombatCardExclusion?.CardKeys??[])),Cost("C.CombatReward")),
                SearchProbabilityRowKind.TransformationAggregate => (_text.Get("query.summary.transform_aggregate"),
                    string.Join("\n", SearchConditionSummary.DescribeTransformation(q, _text, names)), Cost("T.TransformationAggregate")),
                _ => (_text.Get("coverage.shop"),Keys(q.MerchantColorlessSequenceConditions.SelectMany(c=>c.Slots).Where(k=>k.HasValue).Select(k=>k!.Value)),Cost("S.MerchantShopColorless"))
            };
            if (row.Kind == SearchProbabilityRowKind.Neow && q.OpeningRoute is { } route &&
                q.StructuredOpeningEffects.Count == 1 && q.StructuredOpeningEffects[0].OutputKeys.Count == 1 &&
                detail == Name(route.RouteRelicKey) + " · " + Name(q.StructuredOpeningEffects[0].OutputKeys[0]))
                detail = Name(route.RouteRelicKey) + " → " + Name(q.StructuredOpeningEffects[0].OutputKeys[0]);
            if (row.Kind == SearchProbabilityRowKind.CombatReward && q.CombatCardRewards is { } cr &&
                cr.OrderMode == CombatRewardSequenceOrderMode.Ordered && q.CombatPotionRewards is null &&
                q.CombatCardExclusion is null && q.CombatRelicRewards is null)
                detail = string.Join(" · ", cr.Slots.Select((card, i) => card is { } found
                    ? _text.Format("workflow.battle_card", i + 1, Name(found)) : "").Where(s => s.Length > 0));
            if(row.Kind==SearchProbabilityRowKind.TransformationAggregate && row.Probability is null)
                detail += (detail.Length>0 ? "\n" : "") + _text.Get("issues.transform_probability_unconfirmed");
            string id=row.Kind switch {
                SearchProbabilityRowKind.Neow=>"N",SearchProbabilityRowKind.Relic=>"R",SearchProbabilityRowKind.CapsuleRelicJoint=>"N/R",
                SearchProbabilityRowKind.Ancient=>"A",SearchProbabilityRowKind.WorldEvent=>"W",SearchProbabilityRowKind.CombatReward=>"C",
                SearchProbabilityRowKind.TransformationAggregate=>"T",_=>"S"};
            if (row.Kind != SearchProbabilityRowKind.WorldEvent || HasWorldObservations(q))
                _familyEntries.Add(new(id,FamilyTitle(id),row.Probability,id == "N/R" ? Cost("N.Neow", "R.Relic") :
                    costs.FirstOrDefault(k=>k.Key.StartsWith(id+".")).Value??"—",detail,
                    ProbabilityNote: id == "T" && row.Probability is null ? _text.Get("issues.transform_probability_unconfirmed") : ""));
            output.Add(title+(detail.Length>0?"\n"+detail:"")+"\n"+_text.Get("workflow.rarity")+" "+Probability(row.Probability)+"\n"+cost);
        }
        // Chest draws have their own estimate. The R execution stage also
        // checks them, but its queue probability only prices sequence filters.
        if (q.TreasureRelics is { IsEmpty: false })
        {
            var chest = preview.Joint.KnownComponents.FirstOrDefault(c => c.Id == TreasureRelicProbability.ComponentId);
            _familyEntries.Add(new("Treasure", FamilyTitle("Treasure"), chest?.Probability, "—", ""));
        }
        if (preview.Map is { } mapEstimate)
        {
            var entry = MapEntry(compiled, mapEstimate, _text.Get("coverage.map"), Cost("M.StandardMap"));
            string rarity = mapEstimate.Probability.HasValue ? Probability(mapEstimate.Probability) : _text.Get("workbench.unknown");
            output.Add(entry.Title+"\n"+_text.Get("workflow.rarity")+" "+rarity+"\n"+entry.Detail+"\n"+entry.Speed);
            _familyEntries.Add(entry);
        }
        var eventDetails=new List<string>();
        var eventReadings=new List<string>();
        var crystalReadings = new List<string>();
        void AddEventReading(string label, SearchSelectivityEstimate estimate)
        {
            bool crystal = estimate.EvidenceCode == CrystalSphereProbability.Estimated;
            string reading = estimate.Probability is { } p
                ? crystal ? _text.Format("workflow.probability.crystal_model", Rarity(p, _language)) : Rarity(p, _language)
                : _text.Get(estimate.EvidenceCode == "Probability.EventResult.CrystalGeometryUnpriced"
                    ? "workflow.probability.crystal" : "workflow.probability.event_unpriced");
            string line = label + " · " + reading;
            eventReadings.Add(line);
            if (crystal) crystalReadings.Add(line);
        }
        foreach(var c in q.EventResultConditions) {
            if (EventOpportunityPresentation.TryDescribe(_text, names, c, out string opportunityDetail))
            {
                var opportunityPreview = preview.Events[c];
                string opportunitySpeed = BestQuotedSpeed(opportunityPreview.Cpu, opportunityPreview.Gpu);
                string opportunityProbability = Probability(opportunityPreview.Estimate.Probability);
                eventDetails.Add(opportunityDetail);
                AddEventReading(opportunityDetail, opportunityPreview.Estimate);
                output.Add(opportunityDetail + "\n" + _text.Get("workflow.rarity") + " " + opportunityProbability + "\n" + opportunitySpeed);
                continue;
            }
            string entry=c.Kind switch {
                EventResultConditionKind.FakeMerchantOfferedFakeRelic=>"FAKE_MERCHANT",
                EventResultConditionKind.TrashHeapDiveRelic or EventResultConditionKind.TrashHeapGrabCard=>"TRASH_HEAP",
                EventResultConditionKind.ColorfulPhilosophersOfferedColor=>"COLORFUL_PHILOSOPHERS",
                EventResultConditionKind.TrialCase=>"TRIAL",EventResultConditionKind.TinkerTimeTypeAndRider=>"TINKER_TIME",
                _=>EventResultTransformSemantics.Entry(c.Kind) };
            string detail=c.Kind switch {
                EventResultConditionKind.TrialCase=>_text.Get("query.event.results.case_"+((int)c.TrialCase!+1)),
                EventResultConditionKind.TinkerTimeTypeAndRider=>_text.Get("query.event.results.card_type_"+((int)c.TinkerCardType!+1))+
                    (c.TinkerRider is { } rider?" · "+_text.Get("query.event.results.rider."+rider.ToString().ToLowerInvariant()):""),
                _=>Name(c.TargetKey)+(c.MorphicGroveSecondCard is { } second?"\n"+Name(second):"") };
            var eventPreview=preview.Events[c];
            var estimate=eventPreview.Estimate;
            AddEventReading(Name(new("EVENT",entry)) + " · " + detail, estimate);
            string eventSpeed=BestQuotedSpeed(eventPreview.Cpu,eventPreview.Gpu);
            eventDetails.Add(Name(new("EVENT",entry)) + " · " + detail);
            output.Add(Name(new("EVENT",entry))+"\n"+detail+"\n"+_text.Get("workflow.rarity")+" "+Probability(estimate.Probability)+"\n"+eventSpeed);
        }
        if (q.FirstActUnknownEventPrefixCount > 0 || q.FirstActUnknownMonsterPrefixCount > 0)
        {
            bool monster = q.FirstActUnknownMonsterPrefixCount > 0;
            string detail = _text.Get("query.event.unknown.title") + " · " +
                _text.Get(monster ? "query.unknown.monster.option_" + q.FirstActUnknownMonsterPrefixCount :
                    "query.event.unknown.option_" + q.FirstActUnknownEventPrefixCount) + "\n" +
                Probability(view.Rows.FirstOrDefault(row => row.Kind == SearchProbabilityRowKind.FirstActUnknownEventPrefix)?.Probability) +
                "\n" + _text.Get("query.event.unknown.probability_assumption");
            output.Add(detail);
            _familyEntries.Add(new("U", _text.Get("query.event.unknown.title"),
                view.Rows.FirstOrDefault(row => row.Kind == SearchProbabilityRowKind.FirstActUnknownEventPrefix)?.Probability,
                "", _text.Get(monster ? "query.unknown.monster.option_" + q.FirstActUnknownMonsterPrefixCount :
                    "query.event.unknown.option_" + q.FirstActUnknownEventPrefixCount),
                ProbabilityNote: _text.Get("query.event.unknown.probability_assumption")));
        }
        if(eventDetails.Count>0)
        {
            double? eventProbability = view.Rows.FirstOrDefault(row => row.Kind == SearchProbabilityRowKind.EventResult)?.Probability;
            if (preview.CrystalBranchRange is { } range)
                eventReadings.Insert(0, _text.Format("workflow.probability.crystal_range", PassPercentage(range.Low), PassPercentage(range.High)));
            else if (eventProbability is null && preview.Events.Values.All(value => value.Estimate.IsPriced))
                eventReadings.Insert(0, _text.Get("workflow.probability.event_joint"));
            _familyEntries.Add(new("E",_text.Get("query.domain.events"),eventProbability,
                Cost("E.EventResult"),string.Join("\n\n",eventDetails), ProbabilityNote:
                string.Join("\n", eventProbability is null ? eventReadings : crystalReadings)));
        }
        ApplyVariantOpeningPreview(preview);
        if (q.CustomOpeningCardGoals is { Length: > 0 })
            _familyEntries.Add(new(CustomOpeningProbability.Id, FamilyTitle(CustomOpeningProbability.Id),
                preview.Joint.KnownComponents.FirstOrDefault(c => c.Id == CustomOpeningProbability.Id)?.Probability,
                Cost(CustomOpeningProbability.Id), ""));
        if (q.MerchantRelicConditions.Count > 0)
        {
            string detail = string.Join("\n", q.MerchantRelicConditions.Select(c =>
                Editors.ShopSearchEditor.DescribeOrdinaryRelic(c, _text, names)));
            double? shelf = preview.Joint.KnownComponents.FirstOrDefault(c => c.Id == MerchantRelicCondition.Domain)?.Probability;
            _familyEntries.Add(new(MerchantRelicCondition.Domain, FamilyTitle(MerchantRelicCondition.Domain), shelf, Cost(MerchantRelicCondition.Domain), detail));
            output.Add(FamilyTitle(MerchantRelicCondition.Domain) + "\n" + detail);
        }
        if (q.MerchantPotionConditions is { } potions)
        {
            string detail = string.Join("\n", potions.Select(c => Editors.ShopSearchEditor.DescribePotion(c, _text, names)));
            double? shelf = preview.Joint.KnownComponents.FirstOrDefault(c => c.Id == MerchantPotionCondition.Domain)?.Probability;
            _familyEntries.Add(new(MerchantPotionCondition.Domain, FamilyTitle(MerchantPotionCondition.Domain), shelf, Cost(MerchantPotionCondition.Domain), detail));
            output.Add(FamilyTitle(MerchantPotionCondition.Domain) + "\n" + detail);
        }
        if (q.FishingRodDrawResearch)
            _familyEntries.Add(new(FishingRodDrawResearch.Id, FamilyTitle(FishingRodDrawResearch.Id),
                preview.Joint.KnownComponents.FirstOrDefault(c => c.Id == FishingRodDrawResearch.Id)?.Probability,
                Cost(FishingRodDrawResearch.Id), FishingRodDrawSummary(_text, q)));
        // Execution families remain visible even when their probability is priced in a shared block.
        foreach (var (familyId, speed) in costs)
        {
            string id = familyId.Split('.')[0];
            if (!_familyEntries.Any(entry => entry.Id.Split('/').Contains(id)))
                _familyEntries.Add(new(id, FamilyTitle(id), null, speed, _text.Get("workflow.shared"), ExecutionOnly: true));
        }
        double? rate=EtaRate(_previewEta);
        var total = view.Status == SearchProbabilityQuickViewStatus.Impossible ? 0 : view.TotalProbability;
        _expectationText = ExpectationText(_previewEta?.FirstResultSearchMeanMs, total, rate, preview.KnownConditionProbability);
        _expectationContext = compiled.Context.Authority.UsesBestEffortModel
            ? (view.TotalProbability == 0 || view.Status == SearchProbabilityQuickViewStatus.Impossible
                ? _text.Get("workbench.probability.mod_impossible")
                : _text.Get("workbench.probability.mod_estimate")) : "";
        ApplyFamilySources(q);
        if (view.TotalProbability is null && view.Status != SearchProbabilityQuickViewStatus.Impossible)
            _expectationContext = UnpricedFamilyContext(_expectationContext);
        PresentExpectations(_previewEta?.FirstResultSearchMeanMs, total, rate, preview.KnownConditionProbability);
        _conditionText=string.Join("\n\n",output);
        return _expectationText+"\n\n"+_conditionText;
    }

    private string UnpricedFamilyContext(string context)
    {
        var missing = _familyEntries.Where(entry => entry.Probability is null && !entry.JointlyAttributed && !entry.ExecutionOnly)
            .Select(entry => entry.Title).Distinct().ToArray();
        string note = missing.Length == 0 ? _text.Get("workflow.probability.joint") :
            _text.Format("workflow.probability.missing", string.Join(_text.Get("common.list_separator"), missing));
        return context.Length == 0 ? note : note + "\n" + context;
    }

    private static bool HasWorldObservations(SearchQuery query) =>
        query.VariantBossBranches.Count > 0 ||
        query.LegacyWorld.BossFilters.Any(filter => !filter.IsEmpty) || query.LegacyWorld.BossOrdinalFilters.Any(filter => !filter.IsEmpty) ||
        query.AncientBranches.Count > 0 || query.LegacyWorld.AncientIdentityFilters.Any(filter => !filter.IsEmpty) ||
        query.EventSequenceConstraints.Any(condition => !condition.IsEmpty) || query.EncounterQueues.Count > 0;

    private void ApplyVariantOpeningPreview(WorkbenchProbabilityPreview preview)
    {
        IReadOnlyList<FamilyExecutionPlanStage> stages = preview.Eta is { } eta
            ? FamilySearchEtaProjectorV1.EstimationStages(eta.Plan) : [];
        var stage = stages.FirstOrDefault(item => item.Family.FamilyId == VariantOpeningFamily.Id);
        if (stage is null && !preview.Costs.ContainsKey(VariantOpeningFamily.Id)) return;
        var sources = new List<string>();
        if (preview.VariantRestrictsActs) sources.Add(_text.Get("workflow.source.acts"));
        if (preview.VariantRestrictsEvents) sources.Add(_text.Get("workflow.source.events"));
        if (preview.VariantUnknownPrefix > 0) sources.Add(_text.Get("workflow.source.unknown"));
        sources.Add(_text.Format("workflow.variant.survival", stage?.Survival is >= 0 and <= 1
            ? PassPercentage(stage.Survival.Value) : _text.Get("coverage.unknown")));
        string speed = preview.Costs.TryGetValue(VariantOpeningFamily.Id, out var cost)
            ? BestQuotedSpeed(cost.Cpu, cost.Gpu) : "—";
        // V is an execution split of existing conditions. Its conditional sieve
        // survival is displayed separately and never becomes a query-q factor.
        _familyEntries.RemoveAll(entry => entry.Id == "V");
        _familyEntries.Add(new("V", FamilyTitle("V"), null, speed, "", string.Join(" / ", sources), true, ExecutionOnly: true));
    }

    private string PassPercentage(double value) => value is > 0 and < .0001
        ? (value * 100).ToString("0.###E+0", UiLanguages.Culture(_language)) + "%"
        : value.ToString("0.##%", UiLanguages.Culture(_language));

    // Labels connect an existing probability projection to its authored sources.
    // They do not price, split or combine any terms, nor select execution Families.
    private void ApplyFamilySources(SearchQuery query, bool jointlyAttributed = false)
    {
        SearchQuery[] sources = [query, ..query.Players.Select(p => p.Conditions)];
        IReadOnlyList<FamilyExecutionPlanStage> stages = _previewEta is { } eta
            ? FamilySearchEtaProjectorV1.EstimationStages(eta.Plan) : [];
        var names = Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language);
        var format = new SearchConditionSummary.ConditionText(
            Presentation.Localization.JsonUiTextProvider.CreatePredictorUi13(_language), _text, names, compact: true, plainSingleTarget: true);
        string Source(string key) => _text.Get("workflow.source." + key);
        string RelicSources()
        {
            var labels = new List<string>();
            if (sources.Any(q => q.StructuredOpeningEffects.Any(NeowReplayPlan.IsCapsule) ||
                q.LegacyNeow.RequireSmallCapsule || q.LegacyNeow.RequireLargeCapsule ||
                !q.LegacyNeow.CapsuleContainedRelics.IsEmpty || q.LegacyNeow.RequireWhetstone || q.LegacyNeow.RequireWarPaint))
                labels.Add(Source("neow_capsule"));
            if (sources.Any(q => q.RelicSequenceConstraints.Any(c => c.Lane != RelicSequenceKind.Shop)))
                labels.Add(Source("relics"));
            if (sources.Any(q => q.RelicShopSequenceConditions.Count > 0 || q.RelicSequenceConstraints.Any(c => c.Lane == RelicSequenceKind.Shop)))
                labels.Add(Source("shop"));
            return labels.Count == 0 ? Source("relics") : string.Join(" / ", labels);
        }
        string WorldSources()
        {
            var labels = new List<string>();
            if (sources.Any(q => q.VariantBossBranches.Count > 0 ||
                q.LegacyWorld.BossFilters.Count > 0 || q.LegacyWorld.BossOrdinalFilters.Count > 0))
                labels.Add(Source("acts"));
            if (sources.Any(q => q.AncientBranches.Count > 0 || q.LegacyWorld.AncientIdentityFilters.Count > 0))
                labels.Add(Source("ancients"));
            if (sources.Any(q => q.EventSequenceConstraints.Count > 0)) labels.Add(Source("events"));
            return labels.Count == 0 ? Source("acts") : string.Join(" / ", labels);
        }
        string TransformationSources()
        {
            var labels = new List<string>();
            if (sources.Any(q => q.TransformationAggregate?.UsesNeow == true)) labels.Add(Source("neow"));
            if (sources.Any(q => q.TransformationAggregate?.UsesEvents == true)) labels.Add(Source("events"));
            if (sources.Any(q => q.TransformationAggregate?.UsesAncient == true)) labels.Add(Source("ancients"));
            return string.Join(" / ", labels);
        }
        for (int i = 0; i < _familyEntries.Count; i++)
        {
            var entry = _familyEntries[i];
            string stageNote = "";
            if (entry.Probability is null && entry.Id != "V")
            {
                // Conditional pass rates are quoted per selected stage, including
                // stages after an unknown one. A fused unit cannot price one child.
                var stage = stages.FirstOrDefault(s => s.Coverage.Count == 1 && s.Family.FamilyId.Split('.')[0] == entry.Id);
                if (stage?.Survival is >= 0 and <= 1)
                {
                    stageNote = _text.Format("workflow.probability.stage_pass", PassPercentage(stage.Survival.Value));
                }
            }
            string source = entry.Id switch
            {
                "N" => Source("neow"), "R" or "N/R" => RelicSources(),
                "W" => WorldSources(), "A" => Source("ancients"), "E" => Source("events"),
                "C" => Source("combat"), "S" => Source("shop"), "M" => Source("map"),
                "T" => TransformationSources(), _ => ""
            };
            // Reuse the same authored positions, polarity and targets as history.
            // Keep every estimate attached to the batch of predicates it prices.
            string detail = entry.Detail;
            if (!entry.ExecutionOnly)
            {
                switch (entry.Id)
                {
                    case "M":
                        detail = string.Join("\n", query.StandardMaps.Select(format.FormatMapCondition)
                            .Concat(query.StandardMapRoutes.Select(route =>
                                _text.Get($"query.map.scope.act{route.Act}") + " · " + format.FormatMapRoute(route))));
                        break;
                    case "Treasure" when query.TreasureRelics is not null:
                        detail = string.Join("\n", format.TreasureLines(query));
                        break;
                    case "C" when query.Players.Count == 0 && (query.CombatCardRewards?.OrderMode != CombatRewardSequenceOrderMode.Ordered ||
                        query.CombatPotionRewards != null || query.CombatCardExclusion != null || query.CombatRelicRewards != null):
                        detail = string.Join("\n", format.CombatLines(query));
                        break;
                }
            }
            var lines = entry.ExecutionOnly ? [] : ConditionLines(entry.Id, query, format, names, detail);
            _familyEntries[i] = entry with
            {
                Lines = lines,
                Detail = detail,
                Title = entry.Id == "R" && lines.Length > 0 && lines.All(line => line.Domain == "shop")
                    ? _text.Get("query.shop.row.relic") : FamilyTitle(entry.Id),
                Source = string.Join(" · ", new[] { source, entry.Source }.Where(value => value.Length > 0)),
                StageNote = stageNote,
                JointlyAttributed = entry.JointlyAttributed || jointlyAttributed && entry.Probability is null
            };
        }
    }
    private static double? EtaRate(FamilySearchEtaProjectionV1? eta) =>
        eta?.TargetMeanRootHorizon is { } roots && eta.TargetSearchMeanMs is >0 ? roots*1000d/eta.TargetSearchMeanMs.Value :
        eta?.FixedScanRangeMs is >0 ? eta.ScanCount*1000d/eta.FixedScanRangeMs.Value : null;
    internal static bool PreferGpuQuote(double? cpuNs,double? gpuNs) =>
        gpuNs is >0 && double.IsFinite(gpuNs.Value) &&
        (!(cpuNs is >0 && double.IsFinite(cpuNs.Value)) || gpuNs.Value<cpuNs.Value);
    private string BestQuotedSpeed(double? cpuNs,double? gpuNs)
    {
        bool gpu=PreferGpuQuote(cpuNs,gpuNs);
        double? ns=gpu?gpuNs:cpuNs;
        return ns is >0 && double.IsFinite(ns.Value)
            ? _text.Format(gpu?"workflow.quote.gpu":"workflow.quote.cpu",CompactNumber(1e9/ns.Value, _language)) : "—";
    }
    private FamilyEntry MapEntry(CompiledSearch compiled, JointSelectivityResult estimate, string title, string speed)
    {
        var query = compiled.NormalizedQuery;
        bool projected = MapSampleBound.TryProjectDrawings(compiled.Context, query.StandardMapRoutes, out var drawings);
        string detail = query.ElitePrefixResearch is not null && !estimate.ExactlyImpossible
            ? _text.Get("query.map.elite_research.probability")
            : MapProbabilityDetail(query.StandardMaps, estimate, _language, drawings);
        bool canCompare = estimate.MapSample.HasValue && StandardMapProbabilityEstimator.CanCompareThresholds(compiled, projected);
        return new("M", title, estimate.Probability, speed, detail,
            ProbabilityNote: estimate.MapSample.HasValue || !estimate.Probability.HasValue || estimate.ExactlyImpossible ||
                drawings.Length != 0 ? detail : "",
            MapThresholdSource: canCompare ? compiled : null);
    }

    internal static string MapProbabilityDetail(IReadOnlyList<StandardMapSearchCondition> conditions,
        JointSelectivityResult estimate, string language, MapSampleBound[]? drawings = null)
    {
        var labels = JsonUiTextProvider.CreateUi13(language);
        drawings ??= [];
        if (estimate is { ExactlyImpossible: true, EvidenceCode: "Probability.StandardMap.CountBounds" })
            return labels.Get("workbench.map.impossible");
        string text;
        // The summary already gives the rarity. Raw counts belong to an explicit threshold comparison.
        if (estimate.MapSample is { } sample)
            text = sample.Hits == 0 ? labels.Get("workbench.map.no_observation") : "";
        else if (drawings.Length > 0 && estimate.EvidenceCode == "Probability.StandardMap.Empirical")
            text = labels.Get("workbench.map.legacy_estimate");
        else return MapProbabilityExplanation(estimate.EvidenceCode, estimate.Probability.HasValue, language);

        if (drawings.Any(d => d.FixedOccurrences > 0))
            text += labels.Get("workbench.map.excluded_nodes");
        var bounds = conditions.Select(MapSampleBound.From).Concat(drawings);
        bool separatePaths = Enumerable.Range(1, 3).Any(act => bounds
            .Where(c => (c.Scope == 0 || c.Scope == act) && c.Comparison == StandardMapComparison.AtLeast && c.MaximumDimension >= 0)
            .Select(c => c.Dimension).Distinct().Skip(1).Any());
        if (separatePaths) text += labels.Get("workbench.map.independent_maxima");
        return text.TrimStart();
    }

    internal static string MapProbabilityExplanation(string evidence, bool known, string language)
    {
        var labels = JsonUiTextProvider.CreateUi13(language);
        return labels.Get(evidence switch
        {
            "Probability.StandardMap.CountBounds" => "workbench.map.count_bounds",
            _ when known => "workbench.map.sample_estimate",
            _ when evidence.Contains("RouteSequence", StringComparison.Ordinal) => "workbench.map.unknown_drawn_routes",
            _ when evidence.Contains("NoObserved", StringComparison.Ordinal) => "workbench.map.no_observation",
            _ when evidence.Contains("ContextMismatch", StringComparison.Ordinal) => "workbench.map.unknown_context",
            _ => "workbench.map.unknown_joint_distribution"
        });
    }

    private string ExpectationText(double? time,double? probability,double? rate, double? known = null) =>
        _text.Get("workflow.total_rarity")+"   "+OverallRarity(probability, known)+"\n"+
        _text.Get("workflow.expected_speed")+"   "+Rate(rate * (_previewEta?.EquivalentScanFactor ?? 1d))+"\n"+
        _text.Get("workflow.eta")+"   "+EstimatedDuration(time);
}
