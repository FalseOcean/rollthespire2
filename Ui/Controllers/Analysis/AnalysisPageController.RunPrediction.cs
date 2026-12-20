using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private SeedLibraryContext? _capturedRunInformation;
    private string _capturedRunInformationSeed = "";
    private (string Seed, SeedLibraryContext Context, LiveRunPredictionPremises Premises)? _liveRunPredictionBinding;
    internal bool HasLiveRunPredictionBinding => _liveRunPredictionBinding.HasValue;

    private void SetLiveRunPredictionBinding(string seed, SeedLibraryContext context, LiveRunPredictionPremises premises)
    {
        _liveRunPredictionBinding = (seed, context, premises);
        _page.SetLiveRunPredictionPremises(premises);
        RefreshEnvironmentLock();
    }

    private LiveRunPredictionPremises? LivePremises(SeedPredictionRequest request, string seed)
    {
        if (_liveRunPredictionBinding is not { } binding || binding.Seed != seed ||
            binding.Context.Ascension != request.Ascension || binding.Context.Players.Count != request.PlayersCount ||
            binding.Context.Players[request.PlayerSlotIndex].Character != request.Character.CharacterKey) return null;
        return binding.Premises;
    }

    private ModelKey[]? ObservedNeow(SeedPredictionRequest request, string seed) =>
        LivePremises(request, seed)?.Menus.FirstOrDefault(m => m.Act == 1 && m.Slot == request.PlayerSlotIndex &&
            m.Ancient == new ModelKey("EVENT", "NEOW"))?.Offers.Select(o => o.Key).ToArray();

    private static NeowChoiceResult[] ObservedIdentityChoices(SeedPredictionRequest request, ModelKey[] keys) =>
        keys.Select((key, index) => NeowChoiceFacts.Choice(index + 1, key, request, PredictionPrecision.Exact,
            "live.neow.buttons", NeowEffectProjection.UnknownAuthority(key, "live.neow.effect-unavailable"))).ToArray();

    private void BindObservedSoloOpening(SeedPredictionRequest request)
    {
        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, request.OriginalSeed, out var seed, out _) ||
            ObservedNeow(request, seed) is not { } keys || request.Authority.ProfileId != RuntimeProfileId.Beta111) return;
        ulong root = _runtime.Profile.ComputeRootSeed(seed);
        var choices = ObservedIdentityChoices(request, keys);
        for (int i = 0; i < keys.Length; i++)
        {
            try
            {
                var effect = Beta111NeowEffectProjector.ProjectFromRootHash(keys[i], PredictionPrecision.Exact,
                    request.Authority, root, request.EnableComplexBonesDeckInteractions, captureTransformationContinuation: true);
                choices[i] = NeowChoiceFacts.Choice(i + 1, keys[i], request, PredictionPrecision.Exact, "live.neow.buttons", effect);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(error, "LiveOpeningEffectFailed",
                    nameof(AnalysisPageController), "NeowEffect", "issues.prediction_failed",
                    correlationId: $"request={request.RequestId.Serialized};relic={keys[i]}");
            }
        }
        request.PartyOpeningChoices = choices;
    }

    private SeedPredictionFacts WithLiveRooms(SeedPredictionRequest request, SeedPredictionFacts facts)
    {
        if (LivePremises(request, facts.CanonicalSeed) is not { } premises ||
            facts.InputStatus != SeedPredictionInputStatus.Ready) return facts;

        var result = premises.Rooms.IsDefaultOrEmpty ? facts :
            LiveRoomProjection.Apply(request, facts, premises.Rooms, premises.StartedWithNeow, premises.Menus);
        var observed = ObservedNeow(request, facts.CanonicalSeed);
        if (observed != null)
        {
            var choices = request.PartyOpeningChoices ?? ObservedIdentityChoices(request, observed);
            result = result with { Neow = new(choices, PredictionPrecision.Exact, SeedDomainEvaluationStatus.Evaluated) };
        }
        Bootstrap.RuntimeLog.Info("liveRoomAnalysis=true;data=" + Bootstrap.RuntimeLog.SafeJson(new
        {
            Request = facts.Context.RequestId.Serialized, facts.CanonicalSeed, request.PlayerSlotIndex,
            ReplayIssue = facts.World?.RoomGenerationIssueCode,
            ObservedNeow = observed?.Select(k => k.Serialized),
            Acts = premises.Rooms.Select(a => new { a.Act, Key = a.Key.Serialized,
                Ancient = a.Ancient.Serialized, Bosses = a.Bosses.Select(k => k.Serialized),
                Events = a.RawEvents.Length, Normal = a.NormalEncounters.Length, Elite = a.EliteEncounters.Length })
        }));
        return result;
    }

    private void ClearLiveRunPredictionBinding()
    {
        _liveRunPredictionBinding = null;
        _page.SetLiveRunPredictionPremises(null);
        RefreshEnvironmentLock();
    }

    private void DetachLiveRunPredictionWhenInputsChange(AnalysisRequestDraft draft)
    {
        if (_liveRunPredictionBinding is not { } binding) return;
        var context = binding.Context;
        if (draft.RawSeed != binding.Seed || draft.Ascension != context.Ascension ||
            draft.PlayersCount != context.Players.Count || draft.PlayerSlotIndex < 0 || draft.PlayerSlotIndex >= context.Players.Count ||
            context.Players[draft.PlayerSlotIndex].Character != draft.CharacterKey)
            ClearSeedLibraryOverrides();
    }

    // Session-only choices for an expanded live roster. They never become an
    // offline configuration, and are reused only after the shell matches the run.
    internal (string Seed, SeedLibraryContext Context)? CurrentRunPredictionContext =>
        _capturedRunInformation is not null && _partyDraft is { } party
            ? (_capturedRunInformationSeed, PartyContext(party)) : null;
}
