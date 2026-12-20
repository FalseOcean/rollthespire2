using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.Effects;

internal static class PartyNeowProjection
{
    internal static IReadOnlyList<Core.Neow.NeowChoiceResult> ProjectChoices(
        SeedPredictionRequest request, ulong root, Xoshiro256StarStar niche, Xoshiro256StarStar potions,
        bool sharedRngKnown = true,
        IReadOnlyDictionary<ModelKey, IReadOnlySet<ModelKey>>? authoredCapsuleEffects = null,
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? preparedRelicBag = null,
        bool captureTransformationContinuation = false,
        IReadOnlyList<ModelKey>? observedMenu = null)
    {
        var owner = request.Authority;
        if (owner.EffectAuthority is { } effects)
            owner = owner.WithEffectAuthority(effects with { CurrentPotionCount = 0, PotionCapacity = owner.Ascension >= 4 ? 2 : 3 });
        bool identityExact = true;
        var menu = observedMenu;
        if (menu == null)
        {
            var offers = Core.Neow.ModernNeowIdentityPredictor.PredictModernCore(root, owner, Beta111Profile.Instance, owner.IsBeta111NeowIdentityAuthorityExact);
            identityExact = offers.ExactAuthority && !offers.UnknownEligibilityAffectedPool;
            menu = offers.RelicKeys;
        }
        return menu.Select((key, index) =>
        {
            bool sharedConsumer = owner.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 &&
                (key == BaseGameModelKeys.Relics.PhialHolster ||
                !Core.Rewards.VanillaRelicRewardEffects.TryGet(owner.ProfileId, key, out var behavior) ||
                (behavior.OnObtainCapabilities & (Core.Rewards.RelicOnObtainRewardEffects.ConsumesNicheRng |
                    Core.Rewards.RelicOnObtainRewardEffects.NestedRelicObtain)) != 0);
            var effect = !request.ShouldProjectNeowEffects(key)
                ? Core.Neow.NeowChoiceFacts.UnrequestedNeowEffects
                : !identityExact
                    ? NeowEffectProjection.UnknownAuthority(key, "party.neow-identity-authority-incomplete")
                : !sharedRngKnown && sharedConsumer
                ? NeowEffectProjection.UnknownAuthority(key, "party.earlier-player-shared-opening-unresolved")
                : new NeowEffectProjectionEngine(Beta111Profile.Instance, "beta111.party-neow", root, owner,
                    enableComplexBonesDeckInteractions: true)
                {
                    AuthoredCapsuleEffects = authoredCapsuleEffects,
                    CaptureTransformationContinuation = captureTransformationContinuation
                }.Project(key, NeowEffectRngContext.CreateFromRootHash(Beta111Profile.Instance, root,
                    owner.PlayerSlotIndex, owner.VersionResolution.SemanticProfileId)
                        .WithShared(niche.Clone(), potions.Clone()), preparedRelicBag);
            return Core.Neow.NeowChoiceFacts.Choice(index + 1, key, request,
                identityExact ? PredictionPrecision.Exact : PredictionPrecision.Unknown,
                observedMenu == null ? "beta111.party-neow.initial" : "live.neow.buttons", effect)
                with { PartyMenu = identityExact ? menu : null };
        }).ToArray();
    }

    internal static IEnumerable<Core.Neow.NeowChoiceResult> ConcreteRoutes(Core.Neow.NeowChoiceResult choice)
    {
        // Even when resolving the first order exceeded its budget, the
        // generated menu is still an observation. Give Exact a chance to
        // check it. No unseen shared cursor is available to the next seat.
        if (choice.BonesOutcome is not { OriginalRoutes.Count: > 0 } bones) { yield return choice; yield break; }
        foreach (var route in bones.OriginalRoutes)
        {
            var continuation = route.OpeningRewardContinuation;
            yield return choice with
            {
                BonesOutcome = bones with { OriginalRoutes = [route], OutcomeGroups = bones.OutcomeGroups
                    .Where(g => g.OriginalRoutes.Any(r => r.RouteId == route.RouteId))
                    .Select(g => g with { RepresentativeRoute = route, OriginalRoutes = [route], EquivalentAcquisitionOrders = [route.AcquisitionOrder] }).ToArray() },
                OpeningRewardContinuations = continuation is null ? null :
                    new([continuation], continuation.Precision, "", continuation.Route.EvidenceCode)
            };
        }
    }

    internal static IReadOnlyList<PartyNeowResult>? Find(PartySeedInformation initial, OrderedPartyAuthority party,
        IReadOnlyList<PartyNeowParticipant> participants, Func<IReadOnlyList<PartyNeowResult>, bool> accepts,
        CancellationToken cancellationToken = default)
    {
        if (initial.PartyFingerprint != party.Fingerprint || initial.Root != Beta111Profile.Instance.ComputeRootSeed(initial.Seed))
            throw new InvalidOperationException("Party.N.WrongRootOrParty");
        if (participants.Select(p => p.Slot).Distinct().Count() != participants.Count ||
            !participants.Select(p => p.Slot).SequenceEqual(participants.Select(p => p.Slot).Order()) ||
            participants.Any(p => p.Slot < 0 || p.Slot >= party.Players.Count))
            throw new ArgumentException("Party.N.InvalidParticipantPrefix");
        foreach (var p in participants)
        {
            if (PartyNeowAdmission.UnsupportedReason(p.Plan.Option) is { } reason) throw new ArgumentException(reason);
            if (!initial.Players[p.Slot].Offers.Contains(p.Plan.Option)) return null;
        }
        var streams = NeowEffectRngContext.CreateFromRootHash(Beta111Profile.Instance, initial.Root, 0);
        // PartyNeowAdmission excludes Bones and both Capsules. None of the
        // admitted transactions reads a bag or exposes its remaining contents.
        return Visit(0, streams.Niche, streams.CombatPotionGeneration, []);

        IReadOnlyList<PartyNeowResult>? Visit(int progress, Xoshiro256StarStar niche, Xoshiro256StarStar potions,
            List<PartyNeowResult> prefix)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (progress == participants.Count) return accepts(prefix) ? prefix.ToArray() : null;
            var participant = participants[progress];
            var owner = party.Players[participant.Slot];
            // Only the shared streams are carried. RNG owner remains the actual slot, not progress.
            var rng = NeowEffectRngContext.CreateFromRootHash(Beta111Profile.Instance, initial.Root, participant.Slot,
                    owner.VersionResolution.SemanticProfileId)
                .WithShared(niche.Clone(), potions.Clone());
            var engine = new NeowEffectProjectionEngine(Beta111Profile.Instance, "beta111.party-neow", initial.Root, owner);
            var projection = engine.ProjectPartyOption(participant.Plan.Option, rng);
            foreach (var result in Choices(participant, projection.EffectGroups))
            {
                prefix.Add(result);
                var found = Visit(progress + 1, rng.Niche, rng.CombatPotionGeneration, prefix);
                prefix.RemoveAt(prefix.Count - 1);
                if (found is not null) return found;
            }
            return null;
        }
    }

    // Complete optional rewards before the next participant. No local predicate/first-match pruning.
    private static IEnumerable<PartyNeowResult> Choices(PartyNeowParticipant participant, IReadOnlyList<PredictedEffectGroup> groups)
    {
        var fixedGroups = groups.Where(g => g.SelectionPolicy is EffectSelectionPolicy.NoPlayerChoice or EffectSelectionPolicy.ForcedObtain).ToArray();
        var selections = new List<(string Id, IReadOnlyList<PredictedEffectGroup>[] Values)>();
        foreach (var alternatives in groups.Where(g => g.SelectionSetId is not null).GroupBy(g => g.SelectionSetId!))
            selections.Add((alternatives.Key, alternatives.OrderBy(g => g.GroupOrder).Select(g => (IReadOnlyList<PredictedEffectGroup>)new[] { g }).ToArray()));
        foreach (var group in groups.Where(g => g.SelectionSetId is null && !fixedGroups.Contains(g)).OrderBy(g => g.GroupOrder))
        {
            if (group.SelectionPolicy is not (EffectSelectionPolicy.ChooseOneOrSkip or EffectSelectionPolicy.OptionalClaim))
                throw new InvalidOperationException("Party.N.UnclosedChoice:" + group.GroupId);
            var alternatives = group.SelectionPolicy == EffectSelectionPolicy.OptionalClaim
                ? new[] { (IReadOnlyList<PredictedEffectGroup>)new[] { group } }
                : group.OrderedItems.GroupBy(e => e.OfferItemId ?? throw new InvalidOperationException("Party.N.MissingChoiceIdentity"))
                    .Select(items => (IReadOnlyList<PredictedEffectGroup>)new[] { group with { OrderedItems = items.ToArray() } }).ToArray();
            selections.Add((group.GroupId, alternatives));
        }
        if (participant.Plan.Choices.Select(c => c.GroupId).Distinct().Count() != participant.Plan.Choices.Count ||
            participant.Plan.Choices.Any(c => selections.All(s => s.Id != c.GroupId)))
            throw new ArgumentException("Party.N.IllegalChoiceGroup");
        foreach (var result in Expand(0, [], fixedGroups.ToList())) yield return result;

        IEnumerable<PartyNeowResult> Expand(int index, List<PartyNeowChoice> choices, List<PredictedEffectGroup> selected)
        {
            if (index == selections.Count)
            {
                yield return new(participant.Slot, participant.Plan.Option, participant.Plan.Intent, choices.ToArray(), groups,
                    selected.OrderBy(g => g.GroupOrder).ToArray());
                yield break;
            }
            var selection = selections[index];
            bool maySkip = groups.Any(g => g.GroupId == selection.Id &&
                g.SelectionPolicy is EffectSelectionPolicy.ChooseOneOrSkip or EffectSelectionPolicy.OptionalClaim);
            var explicitChoice = participant.Plan.Choices.SingleOrDefault(c => c.GroupId == selection.Id);
            IEnumerable<int> candidates = explicitChoice is not null ? new[] { explicitChoice.Index } : Enumerable.Range(maySkip ? -1 : 0, selection.Values.Length + (maySkip ? 1 : 0));
            foreach (int choice in candidates)
            {
                if (choice < (maySkip ? -1 : 0) || choice >= selection.Values.Length) throw new ArgumentException("Party.N.IllegalTakeSkipOrTarget");
                choices.Add(new(selection.Id, choice));
                int previous = selected.Count;
                if (choice >= 0) selected.AddRange(selection.Values[choice]);
                foreach (var result in Expand(index + 1, choices, selected)) yield return result;
                selected.RemoveRange(previous, selected.Count - previous); choices.RemoveAt(choices.Count - 1);
            }
        }
    }
}
