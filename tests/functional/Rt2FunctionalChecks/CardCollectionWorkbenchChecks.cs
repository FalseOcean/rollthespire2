using System.Text.Json;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Native editor/preset transactions, without starting a search or changing a run.
internal static class CardCollectionWorkbenchChecks
{
    internal static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("NativeCardCollectionWorkbench");
        string directory = Path.Combine(Path.GetTempPath(), "RolltheSpire2-card-collection-workbench", Guid.NewGuid().ToString("N"));
        var collections = new CardCollectionStore(directory);
        var keys = ModelDb.AllCards.Take(3).Select(c => new ModelKey(c.Id.Category, c.Id.Entry)).ToArray();
        var saved = collections.Save(null, "Retained collection", [keys[0]]);
        var frame = new QueryWorkbenchFrame(runtime, new SearchWorkspace(directory, false));
        frame.ConfigureCardCollections(collections);
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) throw new InvalidOperationException("CardCollectionWorkbench: " + message); }
        WorkbenchSearchDraft Draft(CardCollectionSnapshot snapshot, int count = 3, CombatCardCollectionMode mode = CombatCardCollectionMode.Blacklist) => new(
            BaseGameModelKeys.Characters.Ironclad, 10,
            SearchQuery.Empty with { CombatCardExclusion = new(count, snapshot.Cards.ToArray()) { Mode = mode } },
            AncientOptionConditionProfile.BroadDefault)
        { CombatRewardEditor = CombatRewardSearchDraft.Empty with { ExcludedCollection = snapshot, ExclusionBattleCount = count, CollectionMode = mode } };
        void Same(WorkbenchSearchDraft draft, CardCollectionSnapshot snapshot, int count, string message)
        {
            Check(draft.Query.CombatCardExclusion is { } exclusion && exclusion.BattleCount == count &&
                exclusion.CardKeys.Count == snapshot.Cards.Count && new HashSet<ModelKey>(exclusion.CardKeys, ModelKeyComparer.Instance).SetEquals(snapshot.Cards), message + " query members/range");
            var actual = draft.CombatRewardEditor?.ExcludedCollection;
            Check(actual is not null && actual.Id == snapshot.Id && actual.Name == snapshot.Name && actual.Revision == snapshot.Revision &&
                actual.Cards.Count == snapshot.Cards.Count && new HashSet<ModelKey>(actual.Cards, ModelKeyComparer.Instance).SetEquals(snapshot.Cards), message + " snapshot identity/revision/members");
        }
        try
        {
            var editor = (CombatRewardSearchEditor)typeof(QueryWorkbenchFrame).GetField("_combatEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(frame)!;
            // The collection selector belongs to the professional combat editor.
            editor.Professional = true;
            editor.Size = new(980, 680);
            editor.Refresh("en", JsonUiTextProvider.CreateUi13("en"), BaseGameModelKeys.Characters.Ironclad, 10, 1, 0);
            var selector = (OptionButton)editor.FindChild("CombatCardExclusionCollection", true, false);
            foreach (var field in new[] { selector, (OptionButton)editor.FindChild("CombatCardCollectionMode", true, false) })
                Check(field.GetThemeStylebox("normal") is StyleBoxFlat rest &&
                    field.GetParent<Panel>().GetThemeStylebox("panel") is StyleBoxFlat panel && rest.BgColor != panel.BgColor,
                    "collection selector is distinguishable from the condition panel: " + field.Name);
            Check(frame.CaptureDraft().Query.CombatCardExclusion is null, "initial rendered collection selection is disabled");
            selector.Select(1);
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            Same(frame.CaptureDraft(), saved, 3, "actual selector event enables default three-combat request");
            var modeSelector = (OptionButton)editor.FindChild("CombatCardCollectionMode", true, false);
            modeSelector.Select(1);
            modeSelector.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            Check(frame.CaptureDraft().Query.CombatCardExclusion?.Mode == CombatCardCollectionMode.Whitelist &&
                frame.CaptureDraft().CombatRewardEditor?.CollectionMode == CombatCardCollectionMode.Whitelist,
                "actual mode control changes query and editor sidecar together");
            Same(frame.CaptureDraft(), saved, 3, "whitelist toggle preserves authored collection");
            modeSelector = (OptionButton)editor.FindChild("CombatCardCollectionMode", true, false);
            Check(modeSelector.ItemCount == 3 && modeSelector.GetItemText(2) == "Offer at least one of these",
                "collection control exposes a distinct localized third mode");
            modeSelector.Select(2);
            modeSelector.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
            Check(frame.CaptureDraft().Query.CombatCardExclusion?.Mode == CombatCardCollectionMode.AnyOffered &&
                frame.CaptureDraft().CombatRewardEditor?.CollectionMode == CombatCardCollectionMode.AnyOffered,
                "the third mode survives an actual editor change alongside its saved revision");
            Same(frame.CaptureDraft(), saved, 3, "offer-any toggle preserves authored collection");
            Button RangeButton(string name) => (Button)editor.FindChild(name, true, false);
            RangeButton("CombatCardExclusionIncrease").EmitSignal(BaseButton.SignalName.Pressed);
            Same(frame.CaptureDraft(), saved, 4, "actual increase button updates exported query range");
            RangeButton("CombatCardExclusionDecrease").EmitSignal(BaseButton.SignalName.Pressed);
            RangeButton("CombatCardExclusionDecrease").EmitSignal(BaseButton.SignalName.Pressed);
            Same(frame.CaptureDraft(), saved, 2, "actual decrease button updates exported query range");

            var mutableMembers = saved.Cards.ToList();
            frame.RestoreDraft(Draft(saved with { Cards = mutableMembers }, 6), render: false);
            mutableMembers.Add(keys[1]);
            Same(frame.CaptureDraft(), saved, 6, "editor detaches the selected collection");
            Check(frame.CaptureDraft().Query.CombatCardRewards is null && frame.CaptureDraft().Query.CombatPotionRewards is null,
                "negative collection works without positive combat targets");
            collections.Save(saved.Id, "Changed collection", [keys[1], keys[2]]);
            Same(frame.CaptureDraft(), saved, 6, "library edits do not change an existing request");

            var presetStore = new SearchPresetStore(Path.Combine(directory, "presets"));
            frame.RestoreDraft(Draft(saved, 5, CombatCardCollectionMode.Whitelist), render: false);
            var whitelistPreset = presetStore.Save("Whitelist collection", "", [], frame.CapturePreset());
            frame.ApplyPreset(whitelistPreset, render: false);
            Same(frame.CaptureDraft(), saved, 5, "whitelist preset keeps original allowed set");
            Check(frame.CaptureDraft().Query.CombatCardExclusion?.Mode == CombatCardCollectionMode.Whitelist &&
                frame.CaptureDraft().CombatRewardEditor?.CollectionMode == CombatCardCollectionMode.Whitelist,
                "whitelist mode survives real preset save and restore");
            frame.RestoreDraft(Draft(saved, 2, CombatCardCollectionMode.AnyOffered), render: false);
            var anyPreset = presetStore.Save("Any member", "", [], frame.CapturePreset());
            frame.ApplyPreset(new SearchPresetStore(Path.Combine(directory, "presets")).GetPresets().Single(p => p.Id == anyPreset.Id),
                render: false);
            Same(frame.CaptureDraft(), saved, 2, "offered member keeps the original revision across store reload");
            Check(frame.CaptureDraft().Query.CombatCardExclusion?.Mode == CombatCardCollectionMode.AnyOffered &&
                frame.CaptureDraft().CombatRewardEditor?.CollectionMode == CombatCardCollectionMode.AnyOffered,
                "offer-any mode survives a reload");
            foreach (var presetToShare in new[] { anyPreset, whitelistPreset })
            {
                var original = presetToShare.Workbench!.Query.CombatCardExclusion!;
                var shared = SearchPresetShare.Decode(SearchPresetShare.Encode(presetToShare));
                frame.ApplyPreset(shared, render: false);
                var actual = frame.CaptureDraft().Query.CombatCardExclusion!;
                Check(actual.Mode == original.Mode && actual.BattleCount == original.BattleCount &&
                    actual.CardKeys.SequenceEqual(original.CardKeys), "shared semantic-only query restores " + original.Mode);
            }
            var unordered = saved with { Cards = keys.OrderByDescending(k => k.Serialized, StringComparer.Ordinal).ToArray() };
            var beforeNormalization = Draft(unordered, 4);
            var normalizedQuery = beforeNormalization.Compile(runtime, out _).NormalizedQuery;
            Check(!normalizedQuery.CombatCardExclusion!.CardKeys.SequenceEqual(unordered.Cards, ModelKeyComparer.Instance),
                "fixture exercises actual compiler reordering rather than identical authored order");
            var normalized = beforeNormalization with { Query = normalizedQuery };
            SearchPresetCompatibilityResolver.ValidateWorkbenchShape(normalized);
            frame.RestoreDraft(normalized, render: false);
            Same(frame.CaptureDraft(), unordered, 4, "compiled set order does not invalidate its collection snapshot");
            var reorderedPreset = presetStore.Save("Normalized collection", "", [], frame.CapturePreset(normalized));
            frame.ApplyPreset(reorderedPreset, render: false);
            Same(frame.CaptureDraft(), unordered, 4, "normalized query and authored snapshot survive real preset save and use");
            frame.RestoreDraft(Draft(saved, 6), render: false);
            var preset = presetStore.Save("Collection search", "", [], frame.CapturePreset());
            var reloaded = new SearchPresetStore(Path.Combine(directory, "presets")).GetPresets().Single(p => p.Id == preset.Id);
            Check(reloaded.Workbench is not null, "new snapshot survives strict preset persistence");
            collections.Delete(saved.Id);
            frame.ApplyPreset(reloaded, render: false);
            Same(frame.CaptureDraft(), saved, 6, "deleted library source does not block saved snapshot use");

            var phantom = new ModelKey("CARD", "RT2_UNAVAILABLE_COLLECTION_MEMBER");
            var unavailable = saved with { Cards = new[] { keys[0], phantom } };
            frame.RestoreDraft(Draft(unavailable), render: false);
            var missingPreset = presetStore.Save("Unavailable member", "", [], frame.CapturePreset());
            var resolution = SearchPresetCompatibilityResolver.ResolveWorkbench(missingPreset, RuntimeAuthorityEnvironment.Current.Authority, RolltheSpire2.Infrastructure.Snapshots.RuntimeEncounterCatalogCapture.Capture());
            Check(resolution.CanLoad, "legally authored missing collection member remains executable as unverified");
            frame.ApplyPreset(missingPreset, render: false);
            Same(frame.CaptureDraft(), unavailable, 3, "preset use never filters missing identities");
            var compiled = frame.CaptureDraft().Compile(runtime, out var authority);
            Check(authority.AvailableCardIdentities is { } identities && !identities.Contains(phantom, ModelKeyComparer.Instance),
                "exclusion-only compile captures all registered card identities without inventing missing content");
            Check(compiled.Query.CombatCardExclusion?.CardKeys.Contains(phantom, ModelKeyComparer.Instance) == true,
                "missing member survives compilation");

            string json = JsonSerializer.Serialize(frame.CaptureDraft(), SearchPresetStore.CreateJsonOptions());
            var history = JsonSerializer.Deserialize<WorkbenchSearchDraft>(json, SearchPresetStore.CreateJsonOptions())!;
            Same(history, unavailable, 3, "history/workspace typed draft round-trip");
            var old = Draft(saved) with { Query = SearchQuery.Empty, CombatRewardEditor = null };
            frame.RestoreDraft(old, render: false);
            Check(frame.CaptureDraft().Query.CombatCardExclusion is null, "old draft without collection sidecar remains disabled");

            void Reject(WorkbenchSearchDraft bad, string message)
            {
                bool rejected = false;
                try { SearchPresetCompatibilityResolver.ValidateWorkbenchShape(bad); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected, message);
            }
            var noSnapshotRangeConflict = Draft(saved, 6) with
            {
                CombatRewardEditor = CombatRewardSearchDraft.Empty with { ExclusionBattleCount = 2 }
            };
            frame.RestoreDraft(noSnapshotRangeConflict, render: false);
            var restoredWithoutSnapshot = frame.CaptureDraft();
            Check(restoredWithoutSnapshot.Query.CombatCardExclusion is { BattleCount: 6 } restoredExclusion &&
                restoredExclusion.CardKeys.SequenceEqual(saved.Cards, ModelKeyComparer.Instance) &&
                restoredWithoutSnapshot.CombatRewardEditor is { ExcludedCollection: null, ExclusionBattleCount: 6 },
                "ordinary restore without a snapshot keeps Query members and range over the sidecar range");
            Reject(noSnapshotRangeConflict, "preset without a snapshot still rejects a sidecar range different from Query");

            Reject(Draft(saved with { Cards = Array.Empty<ModelKey>() }), "empty collection cannot become an enabled preset condition");
            Reject(Draft(saved) with { Query = SearchQuery.Empty }, "snapshot cannot silently replace or restore an absent query condition");
            Reject(Draft(saved with { Cards = new[] { BaseGameModelKeys.Characters.Ironclad } }), "non-card members are rejected");
            Reject(Draft(saved with { Cards = new[] { default(ModelKey) } }), "malformed snapshot identities remain invalid input");
            Reject(Draft(saved with { Cards = new[] { keys[0], keys[0] } }), "duplicate snapshot members remain invalid input");
            Reject(Draft(saved) with { CombatRewardEditor = CombatRewardSearchDraft.Empty with { ExcludedCollection = saved with { Cards = null! } } },
                "null snapshot members remain invalid input");
            Reject(Draft(saved) with { Query = SearchQuery.Empty with { CombatCardExclusion = new(3, null!) } },
                "null execution members remain invalid input");
            Reject(Draft(saved, 7), "out-of-scope battle range is rejected");
            Reject(Draft(saved) with { CombatRewardEditor = Draft(saved, 3, CombatCardCollectionMode.Whitelist).CombatRewardEditor },
                "a sidecar cannot silently switch query collection mode");

            var party = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10,
                SearchQuery.Empty with { Players = [new(0, ModelKeySetFilter.Empty) { Conditions = Draft(saved, 2).Query },
                    new(1, ModelKeySetFilter.Empty) { Conditions = Draft(unavailable, 5, CombatCardCollectionMode.Whitelist).Query }] }, AncientOptionConditionProfile.BroadDefault)
            { Version = 4, Mode = WorldGameMode.Multiplayer, GameVersion = runtime.Detection.NormalizedVersion, Profile = runtime.Profile.ProfileId,
                Players = [new(0, BaseGameModelKeys.Characters.Ironclad, UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")
                    { CombatRewardEditor = Draft(saved, 2).CombatRewardEditor },
                    new(1, BaseGameModelKeys.Characters.Silent, UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")
                    { CombatRewardEditor = Draft(unavailable, 5, CombatCardCollectionMode.Whitelist).CombatRewardEditor }] };
            frame.RestoreDraft(party, render: false);
            var restoredParty = frame.CaptureDraft();
            for (int seat = 0; seat < 2; seat++)
            {
                var expected = seat == 0 ? saved : unavailable;
                int count = seat == 0 ? 2 : 5;
                Same(Draft(expected, count) with { Query = restoredParty.Query.Players[seat].Conditions,
                    CombatRewardEditor = restoredParty.Players[seat].CombatRewardEditor }, expected, count, "party seat " + seat);
            }
            var partyPreset = presetStore.Save("Party collection search", "", [], frame.CapturePreset());
            frame.ApplyPreset(partyPreset, render: false);
            Check(frame.CaptureDraft().Query.Players[1].Conditions.CombatCardExclusion!.CardKeys.Contains(phantom, ModelKeyComparer.Instance),
                "party preset preserves each seat's missing-card obligation");
            Check(frame.CaptureDraft().Query.Players[0].Conditions.CombatCardExclusion!.Mode == CombatCardCollectionMode.Blacklist &&
                frame.CaptureDraft().Query.Players[1].Conditions.CombatCardExclusion!.Mode == CombatCardCollectionMode.Whitelist,
                "party preset preserves distinct per-seat modes");
            var second = Draft(unavailable, 5, CombatCardCollectionMode.AnyOffered);
            var partyAny = party with
            {
                Query = party.Query with { Players = [party.Query.Players[0], party.Query.Players[1] with { Conditions = second.Query }] },
                Players = [party.Players[0], party.Players[1] with { CombatRewardEditor = second.CombatRewardEditor }]
            };
            frame.RestoreDraft(partyAny, render: false);
            var partyAnyPreset = presetStore.Save("Party offered member", "", [], frame.CapturePreset());
            frame.ApplyPreset(SearchPresetShare.Decode(SearchPresetShare.Encode(partyAnyPreset)), render: false);
            var sharedParty = frame.CaptureDraft().Query.Players;
            Check(sharedParty[0].Conditions.CombatCardExclusion is { Mode: CombatCardCollectionMode.Blacklist, BattleCount: 2 } &&
                sharedParty[1].Conditions.CombatCardExclusion is { Mode: CombatCardCollectionMode.AnyOffered, BattleCount: 5 } retained &&
                retained.CardKeys.Contains(phantom) && retained.CardKeys.Contains(keys[0]),
                "party share keeps per-seat collection modes, windows and unresolved identities");
            Check(!frame.HasActiveSearch, "all checks leave search stopped");
            Console.WriteLine($"CARD_COLLECTION_WORKBENCH checks={checks};failures=0;fixtures={directory};seedScans=0");
            return 0;
        }
        finally { frame.Free(); }
    }
}
