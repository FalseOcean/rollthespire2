using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class EventSearchEditor
{
    private void CaptureResultPools(ModelKey character, int ascension, int players, int seat,
        Core.Authority.RuntimeContextAuthoritySnapshot? partyAuthority = null,
        MegaCrit.Sts2.Core.Unlocks.UnlockState? unlocks = null, OrdinarySearchData? ordinary = null)
    {
        var single = new Lazy<IReadOnlyList<ModelKey>>(() => Candidates(1));
        var pair = new Lazy<IReadOnlyList<ModelKey>>(() => Candidates(2));
        _draft.TransformCandidates = count => count switch
        {
            1 => single.Value,
            2 => pair.Value,
            _ => throw new ArgumentOutOfRangeException(nameof(count))
        };
        _draft.CrystalEffects = null;
        _draft.CrystalCharacter = character;
        _draft.CardPickerMetadata = new Dictionary<ModelKey, CardPickerCandidateMetadata>(ModelKeyComparer.Instance);
        _draft.MultiplayerOnlyCards = new HashSet<ModelKey>(ModelKeyComparer.Instance);
        var effects = partyAuthority?.EffectAuthority;
        if (partyAuthority is null && (players == 1 || unlocks is not null))
        {
            effects = ReflectionNeowEffectSnapshotAdapter.Capture(_runtime.Profile, ProfileSeedGenerator.CreateProbeSeed(_runtime.Profile),
                CharacterIdentity.FromKey(character), ascension, players, seat, _runtime.Profile.ProfileId, _runtime.Detection.DisplayVersion,
                RuntimeProfilePolicies.EffectCatalogRules(_runtime.Profile.ProfileId), unlocks).EffectAuthority;
        }
        if (effects is not null)
        {
            _draft.CrystalEffects = effects;
            _draft.CardPickerMetadata = CardPickerMetadataCapture.FromAuthority(effects, character);
            _draft.MultiplayerOnlyCards = (effects.CharacterRewardPool ?? []).Concat(effects.ColorlessRewardPool ?? [])
                .Concat(effects.TransformPool ?? []).Concat((effects.OtherCharacterPools ?? []).SelectMany(pool => pool.Cards))
                .Where(card => card.IsMultiplayerOnly).Select(card => card.CardKey).ToHashSet(ModelKeyComparer.Instance);
        }
        IReadOnlyList<ModelKey> Candidates(int count)
        {
            try
            {
                if (players > 1 && unlocks is null) return [];
                var targets = ordinary?.InitialBasicTargets(character, players, count, false) ??
                    Beta111MorphicGroveAuthorityCapture.CaptureAuthoredTargets(_runtime.Profile.ProfileId, character, players, count, unlocks);
                return targets[0].OrderedSourceCandidates!.Select(c => c.CardKey).Distinct().ToArray();
            }
            catch (Exception exception)
            {
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "EditorCatalogCaptureFailed", "EventEditorPrototype",
                    "InitialBasicTransformPool:" + count, "issues.capture_failed", Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning);
                return [];
            }
        }
    }

    private IReadOnlyList<ModelKey> ResultPool(EventResultConditionKind kind) => kind switch
    {
        EventResultConditionKind.FakeMerchantOfferedFakeRelic => Beta111EventResultCatalog.FakeMerchantRelics,
        EventResultConditionKind.TrashHeapGrabCard => Beta111EventResultCatalog.TrashHeapGrabCards,
        EventResultConditionKind.TrashHeapDiveRelic => Beta111EventResultCatalog.TrashHeapDiveRelics,
        _ when EventResultTransformSemantics.IsTransform(kind) => _draft.TransformCandidates(EventResultTransformSemantics.DrawCount(kind)),
        _ => throw new InvalidOperationException("EventResult.ObjectPickerOutsideWhitelist:" + kind)
    };

    private ModelKey[] ColorChoices()
    {
        var supported = Beta111EventResultCatalog.ColorfulOrder(SemanticProfile);
        return LegacyColorChoices.Intersect(supported).Concat(supported.Except(LegacyColorChoices)).ToArray();
    }

    private RngSemanticProfileId SemanticProfile => RuntimeVersionCompatibility.Resolve(_runtime.Detection.DisplayVersion).SemanticProfileId;
}
