using Godot;
using HarmonyLib;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Pages.Search.Neow;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// New content is copied into a detached snapshot, never registered with ModelDb.
// Missing assets and partial catalogs must not corrupt an authored identity.
internal static class WorkbenchContentChecks
{
    private static int _liveNeowReads, _liveActReads;
    private static void ObserveNeow() => _liveNeowReads++;
    private static void RejectTemporaryActs()
    {
        _liveActReads++;
        throw new InvalidOperationException("No default act for index 3!");
    }

    public static async Task<int> RunAsync()
    {
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("WorkbenchContent", "0.115.0");
        if (!OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out var data))
            throw new InvalidOperationException("Missing ordinary data");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        var names = RuntimeGameContentNameResolver.Create("en");
        var text = JsonUiTextProvider.CreateUi13("en");
        var icons = new ReflectionGameIconResolver("content-checks");
        using var portraits = new NativeCharacterPoolIconProvider(icons);
        int checks = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            ++checks;
        }
        async Task Settle()
        {
            for (int i = 0; i < 4; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        async Task Click(Button button)
        {
            Check(button.IsVisibleInTree() && !button.Disabled, "Cannot click " + button.AccessibilityName);
            button.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
        }
        IEnumerable<Button> Buttons(Node parent) =>
            parent.FindChildren("*", owned: false).OfType<Button>().Where(button => button.IsVisibleInTree());

        var iron = BaseGameModelKeys.Characters.Ironclad;
        ModelKey extra = new("CHARACTER", "Test.Guest-A"), absent = new("CHARACTER", "test.guest-A");
        ModelKey target = new("CARD", "Test.Guest-A_One"), shared = new("CARD", "Test.Guest-A_Shared");
        ModelKey multi = new("CARD", "Test.Guest-A_Team"), relic = new("RELIC", "Test.Treasure");
        var config = new CustomRunSearchConfig("Standard", [new("CHARACTER_CARDS", extra.Entry)]);
        var authority = data.Solo(iron, 10);
        var original = authority.EffectAuthority!;
        var prototype = original.CharacterRewardPool!.First(c => c.IsUnlockedInCapturedPool &&
            c.EligibleForPostCombatRewardByPoolMembership && c.Rarity == EffectCardRarity.Common);
        NeowEffectCardSnapshot Card(ModelKey key) => prototype with
        {
            InstanceId = key.Serialized, CardKey = key, SourceAssembly = "Synthetic", IsMultiplayerOnly = false
        };
        var odd = Card(target) with { Rarity = EffectCardRarity.Rare, CardType = EffectCardType.Power };
        var additional = new CharacterCardPoolSnapshot(extra, "guest", 1,
            [odd, Card(shared), Card(multi) with { IsMultiplayerOnly = true },
                Card(new("CARD", "LOCKED")) with { IsUnlockedInCapturedPool = false },
                Card(new("CARD", "STARTER")) with { Rarity = EffectCardRarity.Basic },
                Card(new("CARD", "EXCLUDED")) with { EligibleForPostCombatRewardByPoolMembership = false }]);
        var effects = original with
        {
            CharacterRewardPool = [], CharacterRewardPoolExact = false,
            OtherCharacterPools = [], CustomCharacterCardPools = [additional],
            KaleidoscopePools = [additional], KaleidoscopePoolIssue = null,
            OtherCharacterPoolsExact = false
        };
        try
        {
            // A stale selection can be outside today's menu even though the
            // stored request still knows the exact player.
            ModelKey[] roster = [iron, BaseGameModelKeys.Characters.Silent, extra];
            var bar = new AnalysisRequestBar("00EM", runtime.Profile, portraits, roster, false);
            scene.AddChild(bar);
            bar.UseRail(roster);
            bar.SetContext(absent, 10, 1, 0, false);
            bar.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), names, "");
            await Settle();
            var dropdown = bar.FindChildren("*", owned: false).OfType<OptionButton>()
                .Single(b => b.IsVisibleInTree() && b.ItemCount >= roster.Length);
            Check(bar.CurrentDraft.CharacterKey == absent && dropdown.Text == absent.Serialized &&
                dropdown.IsItemDisabled(dropdown.Selected), "Saved identity substituted");
            ModelKey clicked = default;
            bar.ContextChanged += draft => clicked = draft.CharacterKey;
            dropdown.Select(2);
            dropdown.EmitSignal(OptionButton.SignalName.ItemSelected, 2);
            await Settle();
            Check(clicked == extra && bar.CurrentDraft.CharacterKey == extra &&
                dropdown.ItemCount == roster.Length, "Cannot replace a retired character");
            bar.SetContext(absent, 10, 2, 1, false);
            bar.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("zh"), RuntimeGameContentNameResolver.Create("zh"), "");
            Check(bar.CurrentDraft.CharacterKey == absent && bar.CurrentDraft.PlayerSlotIndex == 1 &&
                dropdown.ItemCount == roster.Length + 1, "Seat or locale refresh changed the request");
            bar.Hide();
            Console.WriteLine("PASS predictor saved key, explicit change, party seat and locale refresh");

            var absentConfig = new CustomRunSearchConfig("Standard", [new("CHARACTER_CARDS", absent.Entry)]);
            Check(ReferenceEquals(authority, CustomCharacterCardPoolCapture.Bind(authority, absentConfig,
                () => throw new Exception("Absent character requested seat unlocks"))),
                "Missing role manufactured an extra pool");
            var nativeConfig = new CustomRunSearchConfig("Standard", [new("CHARACTER_CARDS", "SILENT")]);
            var native = CustomCharacterCardPoolCapture.Bind(authority.WithEffectAuthority(effects), nativeConfig,
                () => MegaCrit.Sts2.Core.Unlocks.UnlockState.all);
            Check(native.EffectAuthority!.CustomCharacterCardPools!.Any(p =>
                p.CharacterKey == BaseGameModelKeys.Characters.Silent && p.Cards.Count > 0),
                "Native extra pool missing after seat-specific capture");
            var party = CombatRewardSearchUiCatalog.FromAuthority(runtime.Profile.ProfileId, effects, true, iron, config);
            Check(party.CardCandidates.ToHashSet().SetEquals([target, shared, multi]) && party.CardCatalogAvailable &&
                !party.CardSupportProofAvailable && !party.CardSupportModelAvailable &&
                party.MultiplayerOnlyCards.SetEquals([multi]), "Additional party reward membership or authority");
            var opening = CardPickerMetadataCapture.Rewards(effects with { CharacterRewardPool = [Card(shared)] },
                iron, false, config);
            Check(opening.Metadata.Keys.ToHashSet().SetEquals([target, shared]) &&
                opening.Metadata[shared].CharacterKeys.ToHashSet().SetEquals([iron, extra]), "Shared key lost a pool");
            Check(!CardPickerMetadataCapture.Rewards(effects, iron, true).Metadata.ContainsKey(target) &&
                !CardPickerMetadataCapture.Rewards(effects, iron, true, config, colorless: true).Metadata.ContainsKey(target),
                "An unrelated opening borrowed an extra pool");
            var kaleidoscope = NeowSearchUiCatalog.FromAuthority(runtime.Profile.ProfileId, iron,
                effects with { CustomCharacterCardPools = [],
                    OtherCharacterPools = [additional with { CharacterKey = absent }] });
            Check(kaleidoscope.OtherCharacterCards.Contains(target) &&
                kaleidoscope.CardPickerMetadata[target].CharacterKeys.SequenceEqual([extra]) &&
                kaleidoscope.MultiplayerOnlyCards.Contains(multi) &&
                !kaleidoscope.CompleteCandidatePools.Contains(NeowCandidatePoolKind.OtherCharacterCards),
                "Effective draw lost metadata or granted negative proof");
            Console.WriteLine("PASS additional and effective card sources, mode, unlock, duplicate and proof boundaries");

            var picker = new ObjectPickerPanel();
            var openingEditor = new NeowSearchEditor(runtime, picker) { Size = new(800, 760) };
            scene.AddChild(openingEditor);
            // A mod changed the live menu and made the default run unconstructable.
            // The ordinary editor must not touch either input, even on a warm switch.
            var hooks = new Harmony("rt2.tests.ordinary.neow-isolation");
            var neow = AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Models.Events.Neow), "AllPossibleOptions");
            var acts = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Models.ActModel), "GetDefaultList");
            try
            {
                hooks.Patch(neow, prefix: new HarmonyMethod(typeof(WorkbenchContentChecks), nameof(ObserveNeow)));
                hooks.Patch(acts, prefix: new HarmonyMethod(typeof(WorkbenchContentChecks), nameof(RejectTemporaryActs)));
                _liveNeowReads = _liveActReads = 0;
                var vanilla = new EditorRefreshContext("solo", data.FullUnlocks(), authority) { OrdinaryData = data };
                bool CanChoose(ModelKey key) => Buttons(openingEditor).Any(b =>
                    b.AccessibilityName == names.Resolve(key, GameContentKind.Relic) && !b.Disabled);
                openingEditor.Refresh("en", iron, 10, 1, 0, sharedContext: vanilla);
                Check(CanChoose(BaseGameModelKeys.Relics.WingedBoots) && !CanChoose(BaseGameModelKeys.Relics.MassiveScroll)
                    && _liveNeowReads == 0 && _liveActReads == 0, "Vanilla solo consulted live Neow or a temporary run");
                openingEditor.Refresh("en", iron, 10, 1, 0, sharedContext: vanilla with { OrdinaryData = null });
                Check(_liveNeowReads > 0 && _liveActReads > 0 && CanChoose(BaseGameModelKeys.Relics.WingedBoots),
                    "Compatible editor lost its captured Neow menu on a failed optional act check");
                _liveNeowReads = _liveActReads = 0;
                var seat = new EditorRefreshContext("third", data.FullUnlocks(), data.Party([iron, iron, iron, iron], 10).Players[2])
                    { OrdinaryData = data };
                openingEditor.Refresh("en", iron, 10, 4, 2, seat.Unlocks, sharedContext: seat);
                Check(!CanChoose(BaseGameModelKeys.Relics.WingedBoots) && CanChoose(BaseGameModelKeys.Relics.MassiveScroll),
                    "Ordinary party used the wrong opening eligibility");
                openingEditor.Refresh("en", iron, 10, 1, 0, sharedContext: vanilla);
                Check(CanChoose(BaseGameModelKeys.Relics.WingedBoots) && _liveNeowReads == 0 && _liveActReads == 0,
                    "Returning to vanilla reused live dependencies");
                Console.WriteLine("PASS ordinary Neow ignores live menu and broken act creation, compatible retains captured options");
            }
            finally
            {
                hooks.Unpatch(acts, HarmonyPatchType.Prefix, hooks.Id);
                hooks.Unpatch(neow, HarmonyPatchType.Prefix, hooks.Id);
            }
            var menuOnly = new EditorRefreshContext("menu-only", data.FullUnlocks(), authority.WithEffectAuthority(null));
            openingEditor.Refresh("en", iron, 10, 1, 0, sharedContext: menuOnly);
            await Settle();
            var arcane = BaseGameModelKeys.Relics.ArcaneScroll;
            await Click(Buttons(openingEditor).Single(b => b.AccessibilityName == names.Resolve(arcane, GameContentKind.Relic)));
            Check(openingEditor.ExportQuery().OpeningRoute?.RouteRelicKey == arcane &&
                openingEditor.ExportQuery().StructuredOpeningEffects.Count == 0, "Effect metadata blocked a captured menu");
            var unknownRelic = original.OrderedRelicBag!.First(r => r.Rarity == EffectRelicRarity.Common) with
                { RelicKey = relic, SourceAssembly = "Synthetic" };
            var partial = authority.WithEffectAuthority(original with { OrderedRelicBag = [unknownRelic], RelicBagExact = false });
            var menu = NeowSearchUiCatalog.CaptureForPicker(runtime, iron, 10, 1, 0,
                MegaCrit.Sts2.Core.Unlocks.UnlockState.all, partial);
            Check(menu.OrdinaryRelics.Contains(relic) && menu.CharacterCards.Count > 0 &&
                !menu.CompleteCandidatePools.Contains(NeowCandidatePoolKind.OrdinaryRelics), "Missing visual erased other domains");
            var defect = BaseGameModelKeys.Characters.Defect;
            var defectAuthority = data.Solo(defect, 10);
            var card = defectAuthority.EffectAuthority!.CharacterRewardPool!.First(c =>
                c.Rarity == EffectCardRarity.Common && c.CardKey != BaseGameModelKeys.Cards.Claw).CardKey;
            var boxes = BaseGameModelKeys.Relics.ScrollBoxes;
            openingEditor.ImportQuery(SearchQuery.Empty with
            {
                OpeningRoute = new(boxes),
                StructuredOpeningEffects = [new(boxes, NeowStructuredConditionKind.StructuredCardComposition,
                    NeowStructuredEffectScope.SelectableOfferGroups, NeowStructuredOutputKind.Card, [card])]
            });
            openingEditor.Refresh("en", defect, 10, 1, 0, render: false,
                sharedContext: new("normal-box", data.FullUnlocks(), defectAuthority));
            Check(openingEditor.RemoveUnavailableSelectionsAfterCharacterChange(
                SearchPresetCompatibilityResolver.KnownContent(data.RuntimeAuthority)).Count == 0 &&
                openingEditor.ExportQuery().StructuredOpeningEffects.Single().OutputKeys.SequenceEqual([card]),
                "Defect ordinary bundle was treated as Triple Claw");
            openingEditor.Hide();
            Console.WriteLine("PASS independent Neow menu, unavailable relic, ordinary Defect bundle");
            var editor = new CombatRewardSearchEditor(runtime, picker, (_, _) => SearchQuery.Empty)
                { Size = new(800, 760) };
            scene.AddChild(editor);
            scene.AddChild(picker);
            picker.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var context = new EditorRefreshContext("partial", data.FullUnlocks(), authority.WithEffectAuthority(effects));
            CustomRunSearchConfig? active = config;
            editor.PlayConfig = () => active;
            void Refresh() => editor.Refresh("en", text, iron, 10, 1, 0, sharedContext: context);
            Refresh();
            await Settle();
            Check(editor.ResidualCandidates(0).ToHashSet().SetEquals([target, shared]), "Solo extra pool incorrect");
            var add = Buttons(editor).First(b => b.Text == text.Get("query.combat.cards.add"));
            await Click(add);
            string LabelFor(ModelKey key) => names.Resolve(key, GameContentKind.Card);
            bool Has(ModelKey key) => Buttons(picker).Any(b => b.AccessibilityName == LabelFor(key));
            Check(Has(target) && Has(shared) && !Has(multi), "Playable card set not visible");
            var tile = Buttons(picker).Single(b => b.AccessibilityName == LabelFor(target));
            Check(tile.FindChildren("*", owned: false).OfType<Label>().Any(l => l.Text.Contains(target.Entry)),
                "Unregistered card rendered a blank tile");
            await Click(Buttons(picker).Single(b => b.AccessibilityName == text.Get("rarity.rare")));
            Check(Has(target) && !Has(shared), "Rarity filter discarded the additional pool");
            await Click(Buttons(picker).Single(b => b.AccessibilityName == LabelFor(target)));
            Check(!picker.Visible && editor.ExportCondition()?.Slots[0] == target, "Click lost the exact target");
            active = null;
            Refresh();
            Check(editor.ResidualCandidates(0).Count == 0 && editor.ExportCondition()?.Slots[0] == target,
                "Removing an extra pool should limit new clicks while retaining the authored request");
            active = config;
            Refresh();
            Check(editor.ResidualCandidates(0).Contains(target), "Re-enabling the pool reused a stale menu");
            Console.WriteLine("PASS real combat editor, empty base, filter, missing artwork, click and rebinding");

            ModelKey? chosen = null;
            var ordinary = new ModelKey("RELIC", "BAG_OF_MARBLES");
            picker.Open(new([ordinary, relic], key => chosen = key, names, text, icons,
                key => key == ordinary ? "Rare" : "Other"));
            await Settle();
            await Click(Buttons(picker).Single(b => b.AccessibilityName == text.Get("rarity.rare")));
            Check(Buttons(picker).Any(b => b.AccessibilityName == names.Resolve(ordinary, GameContentKind.Relic)),
                "A live lookup overrode the shelf's captured rarity");
            await Click(Buttons(picker).Single(b => b.AccessibilityName == text.Get("common.other")));
            await Click(Buttons(picker).Single(b => b.AccessibilityName == names.Resolve(relic, GameContentKind.Relic)));
            Check(chosen == relic, "Opaque relic had no selectable identity");
            Console.WriteLine("PASS captured relic category precedes live data, opaque relic remains selectable");

            var local = SearchQuery.Empty with
            {
                CombatCardRewards = editor.ExportCondition(), MerchantRelicConditions = [new(1, 1, relic)]
            };
            var query = SearchQuery.Empty with
            {
                Players = [new PlayerOfferQuery(0, ModelKeySetFilter.Empty),
                    new PlayerOfferQuery(1, ModelKeySetFilter.Empty) { Conditions = local }], CustomRun = config
            };
            var draft = new WorkbenchSearchDraft(iron, 10, query, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, Mode = WorldGameMode.Multiplayer, Environment = SeedSearchEnvironment.Compatible,
                Players = [new(0, iron, data.FullUnlocks(), "AssumedFullyUnlocked"),
                    new(1, extra, data.FullUnlocks(), "AssumedFullyUnlocked")]
            };
            void Verify(WorkbenchSearchDraft restored, string origin, bool session = true)
            {
                Check(restored.Players.Select(p => p.Character).SequenceEqual([iron, extra]) &&
                    restored.Query.Players[0].Conditions.CombatCardRewards == null &&
                    restored.Query.Players[1].Conditions.CombatCardRewards?.Slots[0] == target &&
                    restored.Query.Players[1].Conditions.MerchantRelicConditions.Single().TargetRelicKey == relic &&
                    (session ? restored.Query.CustomRun?.Modifiers.Single().Character == extra.Entry : restored.Query.CustomRun == null),
                    "Changed party at " + origin);
            }
            var reordered = draft with { Query = query with { Players = query.Players.Reverse().ToArray() } };
            try
            {
                SearchPresetShare.WithSeed("00EM", reordered);
                throw new InvalidOperationException("Share reassigned another player's conditions");
            }
            catch (InvalidDataException e) when (e.Message == "PresetShareRoster") { checks++; }
            var code = SearchPresetShare.WithSeed("00EM", draft);
            var (preset, seed) = SearchPresetShare.ReadClipboard(code, "en");
            Check(seed == "00EM", "Lost paired seed");
            Verify(preset.Workbench!, "RT2P2");
            var directory = Path.GetFullPath(Path.Combine(".build-evidence", "content-checks", Guid.NewGuid().ToString("N")));
            var store = SearchWorkspace.Open(directory);
            store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
            store.SaveWorkbench(draft);
            // The automatic draft omits custom lobby settings by policy. A
            // saved preset owns them and must retain its named extra pool.
            Verify(SearchWorkspace.Open(directory).LoadWorkbench(SeedSearchEnvironment.Compatible)!, "auto draft", session: false);
            var saved = new SearchPresetStore(directory).SaveFromExisting("content", "", [], preset);
            Verify(new SearchPresetStore(directory).GetPresets().Single(p => p.Id == saved.Id).Workbench!, "preset disk");
            var mixed = data.RuntimeAuthority with
            {
                SemanticUniverse = data.RuntimeAuthority.SemanticUniverse.Select(domain =>
                {
                    var key = domain.Domain switch
                    {
                        RuntimeAuthorityDomains.Characters => extra, RuntimeAuthorityDomains.Cards => target,
                        RuntimeAuthorityDomains.Relics => relic, _ => default
                    };
                    return !key.IsValid ? domain : domain with
                    {
                        Items = [..domain.Items, new RuntimeSemanticItem(key.Serialized, [])], AuthorityComplete = false
                    };
                }).ToArray()
            };
            var known = SearchPresetCompatibilityResolver.KnownContent(mixed);
            Check(known(extra) && known(target) && known(relic) && !known(absent), "Partial index lost exact keys");
            var available = SearchPresetCompatibilityResolver.ResolveWorkbench(preset, mixed, data.Encounters);
            Check(available.CanLoad, "Observed references rejected in partial catalog " + available.Issue);
            Verify(available.Draft!, "partial compatibility");
            var missing = SearchPresetCompatibilityResolver.ResolveWorkbench(preset, data.RuntimeAuthority, data.Encounters);
            Check(!missing.CanLoad && new[] { extra, target, relic }.All(k =>
                missing.Unresolved.Any(r => r.StableIdentity == k.Serialized)), "Missing references replaced");
            Verify(preset.Workbench!, "after failed compatibility");
            Console.WriteLine("PASS disk and paired share preserve seats, custom pool, target, relic and failed retry");
            Console.WriteLine($"WORKBENCH_CONTENT_PASS checks={checks};directory={directory}");
            return 0;
        }
        finally { scene.QueueFree(); await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame); }
    }
}
