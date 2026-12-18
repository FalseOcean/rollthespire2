using RolltheSpire2.Core.Prediction;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;

internal static class KaleidoscopePartialRunChecks
{
    private static int _calls;
    private const string Seed = "P7QQ83J42QLZ";

    internal static void Run(string version)
    {
        var unlocks = UnlockState.all;
        var ironclad = ModelDb.GetById<CharacterModel>(new("CHARACTER", "IRONCLAD"));
        var silent = ModelDb.GetById<CharacterModel>(new("CHARACTER", "SILENT"));
        var pools = unlocks.CharacterCardPools.Where(pool => pool != ironclad.CardPool).Order().ToArray();
        int poolComparisons = 0;
        foreach (var (count, slot) in new[] { (1, 0), (4, 0), (4, 1), (4, 2), (4, 3) })
        {
            var roster = Enumerable.Range(0, count).Select(i => (i == slot ? ironclad : silent, unlocks)).ToArray();
            var full = KaleidoscopeCardCreationCapture.CreateDetachedPlayer(ironclad, unlocks, count, ascension: 10,
                playerSlotIndex: slot, seed: Seed, roster: roster);
            foreach (var (seed, knownParty) in new[] { ((string?)null, false), (Seed, false), (null, true) })
            {
                if (count == 1 && (seed is not null || knownParty)) continue;
                var partial = KaleidoscopeCardCreationCapture.CreateDetachedPlayer(ironclad, unlocks, count, ascension: 10,
                    playerSlotIndex: slot, seed: seed, roster: knownParty ? roster : null);
                var run = partial.RunState;
                Require(run is not RunState && run.GetType().Assembly == typeof(KaleidoscopeCardCreationCapture).Assembly &&
                    run.Players.Count == count && run.Players[slot] == partial && run.GetPlayerSlotIndex(partial) == slot &&
                    run.AscensionLevel == 10 && run.ActFloor == 1 && run.CurrentActIndex == 0 && run.TotalFloor == 1 &&
                    run.CardMultiplayerConstraint == full.RunState.CardMultiplayerConstraint && run.GameMode == full.RunState.GameMode,
                    $"incomplete opening {count}/{slot} returned wrong seat or context");
                if (knownParty)
                    Require(run.Players.Select(p => p.Character.Id).SequenceEqual(roster.Select(s => s.Item1.Id)) &&
                        run.Players.All(p => p.PlayerRng is null),
                        "missing seed concealed a supplied party member");
                Require(seed is null ? partial.PlayerRng is null : partial.PlayerRng.Seed == full.PlayerRng.Seed,
                    "partial player seed differs from the actual seat seed");
                foreach (var pool in pools)
                {
                    var expected = KaleidoscopeCardCreationCapture.GetPossibleCards(full, pool);
                    var actual = KaleidoscopeCardCreationCapture.GetPossibleCards(partial, pool);
                    Require(expected.Count > 0 && expected.SequenceEqual(actual), $"ordered {pool.Id} {count}/{slot}");
                    poolComparisons++;
                }
            }

            if (count > 1)
            {
                var rosterKeys = roster.Select(s => (new ModelKey(s.Item1.Id.Category, s.Item1.Id.Entry), unlocks)).ToArray();
                var fullGroups = Rewards(version, slot, rosterKeys);
                var partialGroups = Rewards(version, slot, null);
                Require(fullGroups.SequenceEqual(partialGroups), $"Kaleidoscope offers differ in slot {slot} without teammates");
                Console.WriteLine($"KALEIDOSCOPE_OFFERS slot={slot} groups={string.Join(" / ", partialGroups)}");
            }

            // The operation path uses a separately deserialized native run. Mutating it
            // must not advance either source RNG or change either player's inventory.
            var source = (RunState)full.RunState;
            string State() => JsonSerializer.Serialize(new { Rng = source.Rng.ToSerializable(),
                Players = source.Players.Select(p => p.ToSerializable()), source.MapPointHistory });
            var before = State();
            var detached = KaleidoscopeCardCreationCapture.CreateDetachedPlayer(full);
            Require(detached != full && detached.RunState != source && detached.RunState.GetPlayerSlotIndex(detached) == slot,
                "live clone lost its selected player");
            _ = KaleidoscopeCardCreationCapture.GetPossibleCards(detached, pools[0]);
            detached.PlayerRng.Rewards.NextInt(10);
            detached.RunState.Rng.UnknownMapPoint.NextInt(10);
            Require(before == State(), "live clone changed original RNG or inventory");
        }

        // A third-party selector depending on the missing teammate invalidates its
        // pool only. Exercise the same snapshot entry used by search and seed info.
        var hook = new Harmony("rt2.tests.kaleidoscope-partial-party");
        var method = AccessTools.Method(typeof(CardCreationOptions), nameof(CardCreationOptions.GetPossibleCards));
        _calls = 0;
        hook.Patch(method, prefix: new HarmonyMethod(typeof(KaleidoscopePartialRunChecks), nameof(ReadTeammateForSilentPool)));
        try
        {
            var result = NeowEffectRuntimeSnapshotCapture.Capture(RuntimeProfileRegistry.Select(version), Seed,
                CharacterIdentity.FromKey(BaseGameModelKeys.Characters.Ironclad), 10, version, 4, 2, unlocks);
            var effect = result.EffectAuthority ?? throw new Exception(result.DiagnosticSummary);
            Require(_calls == 0 && effect.RewardCardOptionsUnobserved && !effect.HasExactKaleidoscopePools &&
                effect.OtherCharacterPools is { Count: > 1 }, "selector ran during capture or erased the source pools");
            var profile = RuntimeProfileRegistry.Select(version);
            var authority = new RuntimeContextAuthoritySnapshot(CharacterIdentity.FromKey(BaseGameModelKeys.Characters.Ironclad),
                10, 2, 4, true, true, result.AllCharacterCardPoolsUnlocked, result.UnlockedCommonCards,
                result.UnlockedUncommonCards, version, profile.ProfileId, true, null, null, result.UnlockAuthority,
                result.UnlockCompleteness, result.CharacterResolution, effect);
            Require(SeedModelAssumptions.TryCreate(authority, out var modeled, out var reasons, SeedPredictionDomainSelection.Neow) &&
                reasons[SeedPredictionDomainSelection.Neow].Contains(SeedModelAssumptions.StandardRewardCards) &&
                !authority.EffectAuthority!.HasExactKaleidoscopePools, "estimate leaked into authoritative offers");
            var offered = new NeowEffectProjectionEngine(profile, "KaleidoscopePartial", Seed, modeled)
                .Project(BaseGameModelKeys.Relics.Kaleidoscope).EffectGroups;
            Require(_calls == 0 && offered.Count == 2 && offered.All(g =>
                g.OrderedItems.Count(e => e.Kind == PredictedEffectKind.AddCard) == 3), "conditional groups unavailable");

            // Explicitly run the controlled fixture against the low-level reader.
            // Still test that a known partial party failure stays pool-local.
            var isolated = ReflectionNeowEffectSnapshotAdapter.ObserveKaleidoscopePools(ironclad, unlocks,
                effect.OtherCharacterPools, 4, 10, 2, Seed, new NativeObservationSchedule(), null).GetAwaiter().GetResult();
            var captured = isolated.Pools ?? throw new Exception(isolated.Issue);
            Require(_calls > 0, "partial reader control did not exercise the test hook");
            var issues = captured.Where(p => p.CandidateCaptureIssue is not null).ToArray();
            Require(issues.Length == 1 && issues[0].CandidateCaptureIssue!.Contains("party slot 0") &&
                captured.Count > 1 && captured.Where(p => p != issues[0]).All(p => p.Cards.Count > 0),
                string.Join(" | ", captured.Select(p => p.PoolId + "=" + p.CandidateCaptureIssue)));
        }
        finally { hook.Unpatch(method, HarmonyPatchType.Prefix, hook.Id); }
        Console.WriteLine($"KALEIDOSCOPE_PARTIAL_PASS version={version} orderedPools={poolComparisons} " +
            "soloSeedless=true multiplayerSeats=4 liveCloneChecks=5 partialPoolIssues=1 captureCalls=0 estimatedGroups=2");
    }

    private static string[] Rewards(string version, int slot, IReadOnlyList<(ModelKey, UnlockState)>? roster)
    {
        var profile = RuntimeProfileRegistry.Select(version);
        var character = CharacterIdentity.FromKey(BaseGameModelKeys.Characters.Ironclad);
        var capture = NeowEffectRuntimeSnapshotCapture.Capture(profile, Seed, character, 10, version, 4, slot, UnlockState.all, roster);
        var authority = new RuntimeContextAuthoritySnapshot(character, 10, slot, 4, true, true, capture.AllCharacterCardPoolsUnlocked,
            capture.UnlockedCommonCards, capture.UnlockedUncommonCards, version, profile.ProfileId, true, null, null,
            capture.UnlockAuthority, capture.UnlockCompleteness, capture.CharacterResolution, capture.EffectAuthority);
        var groups = new NeowEffectProjectionEngine(profile, "KaleidoscopePartial", Seed, authority)
            .Project(BaseGameModelKeys.Relics.Kaleidoscope).EffectGroups;
        Require(groups.Count == 2 && groups.All(g => g.OrderedItems.Count(e => e.Kind == PredictedEffectKind.AddCard) == 3),
            "expected two three-card rewards");
        return groups.Select(group => string.Join(",", group.OrderedItems.Where(e => e.Kind == PredictedEffectKind.AddCard)
            .Select(e => e.TargetKey!.Value.Entry))).ToArray();
    }

    private static void ReadTeammateForSilentPool(CardCreationOptions __instance, Player player)
    {
        _calls++;
        if (__instance.CardPools.Contains(ModelDb.GetById<CharacterModel>(new("CHARACTER", "SILENT")).CardPool))
            _ = player.RunState.Players[0].Character.Id;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("KaleidoscopePartialRun: " + message);
    }
}
