using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private WorkbenchSearchDraft? _partyDraft;
    private WorkbenchSearchDraft? _lastPartyDraft;
    private string _partySelectionSeed = "";
    private AnalysisRequestDraft? _soloDraft;
    private (int? Choice, string Route) _soloSelection;
    private void SelectPartyMode(bool multiplayer)
    {
        if (_capturedRunInformation is not null) return;
        if (multiplayer == (_partyDraft is not null)) return;
        // A temporary lobby is not the player's saved party or solo preset.
        // Leave it before choosing the draft for the other mode.
        if (_usingCustomLobby)
        {
            RestoreBeforeCustomLobby();
            if (multiplayer == (_partyDraft is not null)) { AnalyzeIfSeedEntered(); return; }
        }
        if (HasLiveRunPredictionBinding) ClearSeedLibraryOverrides();
        if (!multiplayer)
        {
            _lastPartyDraft = _partyDraft;
            _partyDraft = null;
            _page.ConfigureParty(1);
            var solo = _soloDraft ?? _page.CurrentDraft;
            _page.SetPredictorContext(solo.CharacterKey, solo.Ascension, 1, 0, solo.AncientOptionConditions,
                _soloSelection.Route ?? "", _soloSelection.Choice, "", false);
            if (ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, _page.CurrentDraft.RawSeed, out _, out _)) AnalyzeCurrentDraft();
            else PersistPartyConfiguration();
            return;
        }
        var current = _page.CurrentDraft;
        _soloDraft = current;
        _soloSelection = (_page.PreferredOpeningChoiceSlotIndex, _page.PreferredOpeningRouteId);
        var draft = _lastPartyDraft;
        if (draft is null)
        {
            var slots = Enumerable.Range(0, 2).ToArray();
            draft = new WorkbenchSearchDraft(current.CharacterKey, current.Ascension,
                Search.Semantics.SearchQuery.Empty with { Players = slots.Select(slot =>
                    new Search.Semantics.PlayerOfferQuery(slot, Search.Contracts.ModelKeySetFilter.Empty)).ToArray() },
                current.AncientOptionConditions)
            {
                Mode = Core.World.Snapshots.WorldGameMode.Multiplayer,
                Players = slots.Select(slot => new WorkbenchPlayerDraft(slot, current.CharacterKey,
                    FullUnlocks(), "AssumedFullyUnlocked")).ToArray(), Environment = _page.EnvironmentMode
            };
        }
        // Predictor owns its roster; only explicit result/favorite navigation imports Search intent.
        _partyDraft = ForEnvironment(draft);
        _page.ConfigureParty(draft.Players.Count);
        SelectPartyPlayer(0);
        PersistPartyConfiguration();
    }
    private string _sourcePartyDraftKey = "";
    private bool _bindingPartyDocument;
    private readonly Dictionary<int, (int? Choice, string Route)> _partySelections = [];
    private readonly HashSet<int> _partyExplicitSelections = [];

    internal void SetPartyDraft(WorkbenchSearchDraft? draft, string? seed = null, PartySeedInformation? witness = null,
        int? selectedSlot = null)
    {
        if (HasLiveRunPredictionBinding || _usingCustomLobby) ClearSeedLibraryOverrides();
        if (draft is not null) draft = ForEnvironment(draft);
        string sourceKey = System.Text.Json.JsonSerializer.Serialize(draft);
        bool changed = seed is not null || _sourcePartyDraftKey != sourceKey || witness is not null || (draft is null) != (_partyDraft is null);
        _sourcePartyDraftKey = sourceKey;
        if (changed) _partyDraft = draft;
        if (changed) { _partySelections.Clear(); _partyExplicitSelections.Clear(); _partySelectionSeed = seed ?? _page.CurrentDraft.RawSeed; }
        if (witness is not null)
            foreach (var transaction in witness.Transactions)
                _partySelections[transaction.Slot] = (witness.Players[transaction.Slot].Offers.ToList().IndexOf(transaction.Option) + 1,
                    transaction.OpeningRouteId);
        _page.ConfigureParty(draft?.Players.Count ?? 1);
        if (draft is null)
        {
            if (_page.CurrentDraft.PlayersCount > 1)
                _page.SetPredictorContext(_page.CurrentDraft.CharacterKey, _page.CurrentDraft.Ascension, 1, 0,
                    _page.CurrentDraft.AncientOptionConditions, "", null, "", false);
            return;
        }
        _lastPartyDraft = draft;
        if (seed is not null) _page.SetSeedText(seed, commit: true);
        SelectPartyPlayer(selectedSlot ?? (changed ? 0 : Math.Clamp(_page.CurrentDraft.PlayerSlotIndex, 0, draft.Players.Count - 1)));
    }

    private void SelectPartyPlayer(int slot)
    {
        if (_partyDraft is not { } draft || slot < 0 || slot >= draft.Players.Count) return;
        var selected = _partySelections.GetValueOrDefault(slot);
        _page.SetPredictorContext(draft.Players[slot].Character, draft.Ascension, draft.Players.Count, slot,
            draft.Query.Players[slot].AncientPremises, selected.Route ?? "", selected.Choice, "", false);
        if (ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, _page.CurrentDraft.RawSeed, out _, out _)) AnalyzeCurrentDraft();
    }

    private void AnalyzeParty(AnalysisRequestDraft draft)
    {
        var configured = _partyDraft!;
        var players = configured.Players.ToArray();
        players[draft.PlayerSlotIndex] = players[draft.PlayerSlotIndex] with { Character = draft.CharacterKey };
        configured = configured with { Players = players, Character = players[0].Character, Ascension = draft.Ascension,
            Query = configured.Query with { Players = configured.Query.Players.Select(p => p.Slot == draft.PlayerSlotIndex
                ? p with { AncientPremises = draft.AncientOptionConditions } : p).ToArray() } };
        _partyDraft = configured;
        // Search predicates do not filter this document; authored Capsule-effect premises do carry over.
        var characters = players.Select(p => p.Character).ToArray();
        var party = _page.OrdinaryData?.Party(characters, draft.Ascension) ??
            Infrastructure.Snapshots.PartyRuntimeAuthorityCapture.Capture(_runtime.Profile, draft.RawSeed,
            characters, players.Select(p => p.RequireUnlocks()).ToArray(), draft.Ascension,
            _runtime.Detection.NormalizedVersion, players.Select(p => p.UnlockSource).ToArray());
        if (_page.UseDreadWorld(draft.Ascension, party.Players, party.UnlockSources) ||
            _page.OpeningConfiguration is { BaseMode: "Standard" })
            party = CustomWorldRules.Project(party, CustomWorldRules.OpeningBagRemovals(_page.OpeningConfiguration));
        if (_page.OpeningConfiguration?.Has("CHARACTER_CARDS") == true && _page.HasCustomCombatRewards)
            party = new(party.Players.Select((p, i) => BindOpeningCardPools(p, players[i].RequireUnlocks())).ToArray(),
                party.UnlockProvenance, party.World, party.UnlockSources);
        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, draft.RawSeed, out var canonical, out var issue))
            throw new InvalidOperationException(issue);
        var root = _runtime.Profile.ComputeRootSeed(canonical);
        var rng = NeowEffectRngContext.CreateFromRootHash(_runtime.Profile, root, 0);
        bool sharedRngKnown = true;
        var selectedRelics = new Dictionary<int, Core.Identity.ModelKey>();
        for (int slot = 0; slot <= draft.PlayerSlotIndex; slot++)
        {
            var owner = party.Players[slot];
            var premises = slot == draft.PlayerSlotIndex ? draft.AncientOptionConditions
                : _page.ResolveAncientPremises(configured.Query.Players[slot].AncientPremises);
            SeedPredictionRequest? request;
            SeedPredictionRequestError error;
            bool created = _capturedRunInformation is not null
                ? SeedPredictionRequest.TryCreateCapturedPartyInformation(draft.RawSeed, party, slot, premises,
                    SeedPredictionDomainSelection.All, SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false,
                    out request, out error)
                : SeedPredictionRequest.TryCreate(draft.RawSeed, owner.Character, owner.Ascension, owner.PlayersCount, slot,
                    owner, premises, SeedPredictionDomainSelection.All, SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false,
                    out request, out error);
            if (!created) throw new InvalidOperationException("Party.InformationRequest:" + error);
            IReadOnlyList<Core.Neow.NeowChoiceResult> choices;
            var liveMenu = ObservedNeow(request!, canonical);
            Exception? openingFailure = null;
            try
            {
                choices = PartyNeowProjection.ProjectChoices(request!, root, rng.Niche, rng.CombatPotionGeneration, sharedRngKnown,
                    Search.Semantics.PartyInitialQuery.CapsuleEffectPremise(configured.Query.Players[slot].Conditions),
                    captureTransformationContinuation: true, observedMenu: liveMenu);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                openingFailure = ex;
                choices = liveMenu is null ? [] : ObservedIdentityChoices(request!, liveMenu);
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex, "AnalysisPartyOpeningFailed",
                    nameof(AnalysisPageController), "PartyOpening", "issues.prediction_failed",
                    correlationId: $"request={request!.RequestId.Serialized};seed={canonical};slot={slot}");
            }
            var selection = _partySelections.GetValueOrDefault(slot);
            _checkingOpeningSlot = slot;
            bool identitiesKnown = choices.Count > 0 && choices.All(c => c.IdentityPrecision is PredictionPrecision.Exact or PredictionPrecision.Partial);
            var desired = configured.Query.Players[slot].Conditions.OpeningRoute?.RouteRelicKey;
            // Older merged favorites could pair the original receipt with
            // another check's automatic pick. Resolve that seat against the
            // actual menu, including the concrete Bones pickup order.
            if (identitiesKnown && _strictLibrarySeed == canonical && desired is null && !_partyExplicitSelections.Contains(slot) &&
                _searchTargets is { } targets && targets.Seed == canonical && targets.Ascension == draft.Ascension &&
                targets.Characters.Length == players.Length && targets.Characters[slot] == players[slot].Character &&
                targets.Openings[slot] is { } recorded)
            {
                var option = choices.FirstOrDefault(c => c.RelicKey == recorded.Relic);
                var path = option?.BonesOutcome?.OriginalRoutes.FirstOrDefault(r =>
                    r.AcquisitionOrder.SequenceEqual(recorded.Pickups))?.OpeningRewardContinuation;
                if (option is null || recorded.Pickups.Length == 2 && path is null)
                {
                    selection = (null, "");
                    ReopenedWithoutRequestedOpening = true;
                }
                else if (path is not null) selection = (option.SlotIndex, path.Route.RouteId);
                else if (selection.Choice != option.SlotIndex) selection = (option.SlotIndex, "");
            }
            // The native buttons can arrive after a reference menu was displayed. Move a
            // preview by route identity, never by a now unrelated button at the old index.
            if (HasLiveRunPredictionBinding && identitiesKnown && !string.IsNullOrWhiteSpace(selection.Route))
            {
                var matching = choices.FirstOrDefault(c => PartyNeowProjection.ConcreteRoutes(c).Any(r =>
                    r.OpeningRewardContinuations?.Routes.Any(x => x.Route.RouteId == selection.Route) == true));
                if (matching is not null) selection = (matching.SlotIndex, selection.Route);
                else
                {
                    selection = (null, "");
                    _partyExplicitSelections.Remove(slot);
                    _partySelections.Remove(slot);
                }
            }
            if (!HasLiveRunPredictionBinding && _strictLibrarySeed == canonical && (selection.Choice.HasValue || !string.IsNullOrWhiteSpace(selection.Route)))
                ValidateLibrarySelection(choices, selection.Choice, selection.Route);
            if (identitiesKnown && _strictLibrarySeed == canonical && desired is { IsValid: true } && !choices.Any(c => c.RelicKey == desired))
                throw new InvalidOperationException(UnavailableOpening);
            var choice = choices.FirstOrDefault(c => c.SlotIndex == selection.Choice)
                ?? choices.FirstOrDefault(c => !string.IsNullOrWhiteSpace(selection.Route) &&
                    PartyNeowProjection.ConcreteRoutes(c).Any(r => r.OpeningRewardContinuations?.Routes.Any(x => x.Route.RouteId == selection.Route) == true))
                ?? choices.FirstOrDefault(c => c.RelicKey == desired)
                ?? (identitiesKnown ? _page.DefaultPartyOpening(owner, choices) : null);
            Core.Neow.NeowChoiceResult[] routes = choice is null ? [] : PartyNeowProjection.ConcreteRoutes(choice).ToArray();
            var concrete = routes.FirstOrDefault(c => c.OpeningRewardContinuations?.Routes.Any(r => r.Route.RouteId == selection.Route) == true)
                ?? routes.FirstOrDefault() ?? choice;
            var continuation = concrete?.OpeningRewardContinuations?.Routes.FirstOrDefault();
            if (choice is not null)
            {
                _partySelections[slot] = (choice.SlotIndex, continuation?.Route.RouteId ?? selection.Route ?? "");
                selectedRelics[slot] = choice.RelicKey;
            }
            if (slot == draft.PlayerSlotIndex)
            {
                request!.PartyOpeningChoices = choices;
                request = BindSearchTargets(request);
                _page.PartyChest = _capturedRunInformation is not null ? null :
                    () => PreviewPartyChest(configured, party, canonical, root);
                RecordInputs(request, party, new { configured.Query,
                    Seats = _partySelections.OrderBy(p => p.Key).Select(p => new { Slot = p.Key, p.Value.Choice, p.Value.Route }).ToArray() });
                var facts = RuntimeProfileRegistry.Observe(_runtime.Detection, request);
                if (openingFailure is not null)
                {
                    const string reason = "AnalysisDomainFailed:Neow";
                    facts = facts with
                    {
                        Neow = new([], PredictionPrecision.Unknown, Core.World.SeedDomainEvaluationStatus.Unknown, reason),
                        CombatRewards = Core.Rewards.NormalCombatRewardSequencePredictionResult.Unknown(owner.ProfileId,
                            "NeowPrerequisite:" + reason, owner.EffectSnapshotFingerprint),
                        ModelAssumptions = facts.ModelAssumptions.Where(pair => pair.Key is not
                            (SeedPredictionDomainSelection.Neow or SeedPredictionDomainSelection.NormalCombatRewards)).ToDictionary(),
                        Warnings = facts.Warnings.Append(new PredictionWarning(PredictionWarningCode.AnalysisFailed)).ToArray(),
                        Diagnostics = facts.Diagnostics.Append(new PredictionDiagnostic(PredictionDiagnosticCodes.Exception,
                            "PartyOpening:" + openingFailure)).ToArray()
                    };
                }
                facts = WithLiveRooms(request, facts);
                _bindingPartyDocument = true;
                try
                {
                    _page.SetPredictorContext(owner.Character.CharacterKey, owner.Ascension, owner.PlayersCount, slot,
                        draft.AncientOptionConditions, continuation?.Route.RouteId ?? selection.Route ?? "", choice?.SlotIndex ?? selection.Choice, "", false);
                    _page.ShowFacts(request, facts, players[slot].Unlocks, party);
                }
                finally { _bindingPartyDocument = false; }
                if (_page.HasCustomCombatRewards) selectedRelics.Clear();
                _page.SetPartyOpeningChoices(selectedRelics);
                RefreshResultOrigin();
                SetAnalysisResultStatus(facts);
                return;
            }
            // Every displayed information-page choice is a pickup, including defaults.
            // Search retains its separate unauthored-opening policy.
            sharedRngKnown &= continuation?.NicheState is not null && continuation.CombatPotionGenerationState is not null;
            if (sharedRngKnown)
                rng = NeowEffectRngContext.CreateFromRootHash(_runtime.Profile, root, slot + 1)
                    .WithShared(continuation!.NicheState!.Restore(), continuation.CombatPotionGenerationState!.Restore());
        }
    }
}
