using Godot;
using HarmonyLib;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class CombatRewardOpeningPickerChecks
{
    public static async Task<int> RunAsync()
    {
        const string version = "0.115.0", seed = "00000000826V";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("CombatRewardPicker", version);
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException("Missing ordinary data");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
        store.SetSkipExactValidation(false);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        var text = JsonUiTextProvider.CreateUi13("en");
        var names = RuntimeGameContentNameResolver.Create("en");
        string wheel = names.Resolve(new("RELIC", "PRAYER_WHEEL"), GameContentKind.Relic);
        string candy = names.Resolve(new("RELIC", "LASTING_CANDY"), GameContentKind.Relic);
        var iron = BaseGameModelKeys.Characters.Ironclad;
        var small = BaseGameModelKeys.Relics.SmallCapsule;
        var feed = new ModelKey("CARD", "FEED");
        var target = SearchQuery.Empty with { CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered, [null, feed]) };
        var any = target with { AllowAnyCombatRewardOpening = true };
        WorkbenchSearchDraft Draft(SearchQuery query, int ascension = 10) => new(iron, ascension, query, AncientOptionConditionProfile.BroadDefault)
        {
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true, GameVersion = version, Profile = runtime.Profile.ProfileId
        };
        WorkbenchSearchDraft Capsule(string relic) => Draft(target with
        {
            OpeningRoute = new(small),
            StructuredOpeningEffects = [new(small, NeowStructuredConditionKind.ExactSingle, NeowStructuredEffectScope.NestedRelics,
                NeowStructuredOutputKind.Relic, [new ModelKey("RELIC", relic)])]
        });
        static T Field<T>(object instance, string field) => (T)AccessTools.Field(instance.GetType(), field).GetValue(instance)!;
        int checks = 0;
        void Check(bool ok, string cause)
        {
            if (!ok) throw new InvalidOperationException("CombatRewardPicker: " + cause);
            ++checks;
        }
        async Task Settle()
        {
            for (int i = 0; i < 6; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        try
        {
            AccessTools.Field(typeof(WorkspaceShell), "_applyingPreparedPage").SetValue(shell, true);
            Field<Button>(shell, "_search").EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var frame = Field<QueryWorkbenchFrame>(shell, "_references");
            var combat = Field<CombatRewardSearchEditor>(frame, "_combatEditor");
            void Toggle(bool enabled)
            {
                store.SetAllowAnyCombatRewardOpening(enabled);
                frame.ApplyRewardOpeningPreference();
            }
            bool Allows(int battle) => combat.ResidualCandidates(battle - 1).Contains(feed);
            void Combat() => Field<Dictionary<string, Button>>(frame, "_domainButtons")["combat"].EmitSignal(BaseButton.SignalName.Pressed);

            // 826V gives Wheel from an unspecified Small Capsule. A zero under
            // neutral rewards alone must not claim this request is impossible.
            JointSelectivityResult Estimate(WorkbenchSearchDraft draft) =>
                JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(draft.ForExecution().Compile(runtime, out _)));
            var emptyCapsule = target with { OpeningRoute = new(small) };
            var partial = Estimate(Draft(emptyCapsule));
            Check(!partial.ExactlyImpossible && partial.Probability is null, "unpriced capsule can supply Wheel");
            Check(Estimate(Capsule("PRAYER_WHEEL")).Probability > 0, "declared Wheel still priced");
            Check(Estimate(Draft(emptyCapsule with
            {
                CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [feed])
            })).ExactlyImpossible, "no supported profile can give Feed on the first fight");

            Toggle(true);
            frame.RestoreDraft(Draft(SearchQuery.Empty));
            Combat();
            await Settle();
            ((Button)combat.FindChild("CombatCardSpecificMode", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            Check(!frame.CaptureDraft().Query.AllowAnyCombatRewardOpening && !Allows(1) && Allows(2),
                "first picker sees the preference even before the empty reward query can carry it");

            frame.RestoreDraft(Draft(any));
            Check(!combat.HasImpossibleCardSelection && Allows(2) &&
                combat.CardFeasibilityNotice == text.Format("issues.opening_card_one", wheel), "a single modified opening supports battle two");
            var saved = frame.CaptureDraft();
            Toggle(false);
            var neutral = frame.CaptureDraft();
            Check(!neutral.Query.AllowAnyCombatRewardOpening && neutral.Query.CombatCardRewards?.Slots[1] == feed &&
                combat.HasImpossibleCardSelection && !Allows(2), "default scope retains the conflicting card");
            frame.RestoreDraft(saved);
            Check(frame.CaptureDraft().Query.AllowAnyCombatRewardOpening && !combat.HasImpossibleCardSelection && Allows(2),
                "saved any-opening scope survives a different machine preference");
            Toggle(true);
            frame.RestoreDraft(neutral);
            Check(!frame.CaptureDraft().Query.AllowAnyCombatRewardOpening && combat.HasImpossibleCardSelection && !Allows(2),
                "saved default scope survives a different machine preference");

            var miss = (await frame.CheckSavedSeeds(neutral, "neutral", [seed], CancellationToken.None))[seed];
            var hit = (await frame.CheckSavedSeeds(saved, "any", [seed], CancellationToken.None))[seed];
            Check(miss.EffectiveValidationDisposition == SearchDisposition.NoMatch &&
                hit.EffectiveValidationDisposition == SearchDisposition.Match && hit.RewardOpenings is [{ Relic: "RELIC:SMALL_CAPSULE" }],
                "Production Exact confirms the scope change on the same seed");

            frame.RestoreDraft(Draft(target with { OpeningRoute = new(small) }));
            Check(!Allows(1) && Allows(2) && !combat.HasImpossibleCardSelection,
                "an open Small Capsule can add Wheel but cannot create a first-battle rare");
            frame.RestoreDraft(Capsule("PRAYER_WHEEL"));
            Check(!frame.CaptureDraft().Query.AllowAnyCombatRewardOpening && !combat.HasImpossibleCardSelection && Allows(2),
                "pinned Wheel supplies a second reward");
            frame.RestoreDraft(Capsule("LASTING_CANDY"));
            Check(combat.HasImpossibleCardSelection && !Allows(2), "pinned Candy only adds a power");
            ModelKey[] capsules = [small, BaseGameModelKeys.Relics.LargeCapsule];
            frame.RestoreDraft(Draft(any with { LegacyNeow = any.LegacyNeow with { NeowRelics = new([], [], capsules) } }));
            Check(!combat.HasImpossibleCardSelection && Allows(2), "Bones can still yield a capsule");
            frame.RestoreDraft(Draft(any with { LegacyNeow = any.LegacyNeow with
                { NeowRelics = new([], [], [.. capsules, BaseGameModelKeys.Relics.NeowsBones]) } }));
            Check(combat.HasImpossibleCardSelection && !Allows(2), "the authored menu rules out every capsule route");
            var combined = any with { CombatCardRewards = new(4, CombatRewardSequenceOrderMode.Ordered,
                [null, feed, feed, new ModelKey("CARD", "BARRICADE")]) };
            frame.RestoreDraft(Draft(combined));
            Check(!combat.HasImpossibleCardSelection && combat.CardFeasibilityNotice == text.Format("issues.opening_card_both", wheel, candy),
                "Wheel and Candy together can supply the fourth battle power");
            frame.RestoreDraft(Draft(combined with { AllowAnyCombatRewardOpening = false, OpeningRoute = new(small) }));
            Check(combat.HasImpossibleCardSelection, "an unspecified Small Capsule still has only one slot");
            var large = BaseGameModelKeys.Relics.LargeCapsule;
            frame.RestoreDraft(Draft(combined with { AllowAnyCombatRewardOpening = false, OpeningRoute = new(large) }));
            Check(!combat.HasImpossibleCardSelection, "an unspecified Large Capsule permits the pair");
            frame.RestoreDraft(Draft(combined with { AllowAnyCombatRewardOpening = false, OpeningRoute = new(large),
                StructuredOpeningEffects = [new(large, NeowStructuredConditionKind.ExactUnorderedPair,
                    NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [BaseGameModelKeys.OrdinaryRelics.Whetstone])] }));
            Check(combat.HasImpossibleCardSelection, "a guaranteed neutral pickup leaves only one slot");
            frame.RestoreDraft(Draft(combined with { LegacyNeow = combined.LegacyNeow with
                { NeowRelics = new([], [], [BaseGameModelKeys.Relics.LargeCapsule, BaseGameModelKeys.Relics.NeowsBones]) } }));
            Check(combat.HasImpossibleCardSelection, "one Small Capsule cannot supply both modifiers across separate battles");
            frame.RestoreDraft(Draft(any with { CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered,
                [null, new ModelKey("CARD", "BARRICADE")]) }));
            Check(combat.CardFeasibilityNotice == text.Format("issues.opening_card_either", wheel, candy),
                "either modifier alone can supply the second battle power");
            frame.RestoreDraft(Draft(any, 6));
            Check(Allows(1), "A6 can reach rare in battle one with Wheel");
            frame.RestoreDraft(Draft(any, 7));
            Check(!Allows(1) && Allows(2), "A7 requires a later battle");
            frame.RestoreDraft(Draft(any with { CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Unordered, [feed, feed]) }));
            Check(combat.HasImpossibleCardSelection && !Allows(1), "two groups in one battle cannot fill two battle targets");

            var party = Draft(SearchQuery.Empty with { Players = [new(0, ModelKeySetFilter.Empty) { Conditions = any },
                new(1, ModelKeySetFilter.Empty) { Conditions = target }] }) with
            {
                Version = 4, Mode = WorldGameMode.Multiplayer,
                Players = [new(0, iron, data.FullUnlocks(), "AssumedFullyUnlocked"), new(1, iron, data.FullUnlocks(), "AssumedFullyUnlocked")]
            };
            frame.RestoreDraft(party);
            frame.Refresh("en", text);
            Combat();
            await Settle();
            Check(Allows(2) && !combat.HasImpossibleCardSelection, "seat one accepts any opening");
            Field<Dictionary<int, Button>>(frame, "_seatButtons")[1].EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Check(!Allows(2) && combat.HasImpossibleCardSelection, "same character in seat two retains its own scope");

            // V1 writes no AllowAnyCombatRewardOpening field for a neutral request.
            // The recipient's machine preference must not widen or narrow the old query.
            foreach (bool allow in new[] { false, true })
            {
                Toggle(!allow);
                var request = Draft(allow ? any : target);
                var now = DateTimeOffset.UnixEpoch;
                var code = PresetShareChecks.LegacyCode(new("old", SearchPresetSource.Temporary, "old", "",
                    iron, 10, request, 1, [], SearchPresetProbabilitySnapshot.Unavailable(now),
                    SearchPresetProvenance.Unknown(version, now), now));
                frame.ApplyPreset(SearchPresetShare.Decode(code, "en"));
                await Settle();
                var imported = frame.CaptureDraft();
                var result = (await frame.CheckSavedSeeds(imported, QueryHistoryIdentity.Key(imported), [seed], CancellationToken.None))[seed];
                Check(imported.Query.AllowAnyCombatRewardOpening == allow && imported.Query.CombatCardRewards?.Slots[1] == feed &&
                    (allow ? result.EffectiveValidationDisposition == SearchDisposition.Match &&
                        result.RewardOpenings is [{ Relic: "RELIC:SMALL_CAPSULE" }] : result.EffectiveValidationDisposition == SearchDisposition.NoMatch),
                    "old code and current Exact keep the original opening policy under the opposite preference " + allow);
                Console.WriteLine($"REWARD_SHARE_V1 seed={seed} allow={allow} local={!allow} result={result.EffectiveValidationDisposition}");
            }
            Console.WriteLine($"COMBAT_REWARD_PICKER_PASS checks={checks} game={version} seed={seed}");
            return 0;
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
    }
}
