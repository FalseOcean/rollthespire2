using System.Text.Json;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Runtime;


public partial class Runner
{
    private static void VerifyHeader(OrdinarySearchData data, OrdinarySearchData.Header native)
    {
        static void Equal<T>(T saved, T observed, string label)
        {
            var options = ProductionSearchReplay.JsonOptions;
            if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(saved, options), JsonSerializer.SerializeToElement(observed, options)))
                throw new InvalidDataException("Ordinary catalog divergence: " + label);
        }
        Equal(data.RuntimeAuthority with { CapturedAtUtc = native.RuntimeAuthority.CapturedAtUtc }, native.RuntimeAuthority, "seven domains and all unlocks");
        Equal(data.Characters.ToArray(), native.Characters, "characters");
        Equal(data.Encounters, native.Encounters, "encounters");
        Equal(data.StartingDecks.ToArray(), native.StartingDecks, "starting decks");
        var unlock = data.FullUnlocks();
        Equal(unlock.UnlockedEpochs.ToArray(), native.Epochs, "unlocked epochs");
        Equal(unlock.EncountersSeen.Select(id => new ModelKey(id.Category, id.Entry)).ToArray(), native.Seen, "seen encounters");
        Equal(unlock.NumberOfRuns, native.Runs, "runs");
        foreach (var character in native.Characters)
            foreach (int players in new[] { 1, 2, 3, 4 })
                foreach (bool authored in new[] { true, false })
                    foreach (int count in new[] { 1, 2 })
                        Equal(data.InitialBasicTargets(character, players, count, authored).ToArray(), native.InitialTargets[
                            OrdinarySearchData.TargetKey(character, players, authored)].Take(count).ToArray(), "authored basic/transform candidates");
    }

    private static void Verify(OrdinarySearchData data, string version)
    {
        if (RuntimeAuthorityInterpreter.Interpret(data.RuntimeAuthority).VanillaUnlockStatus != VanillaUnlockOverallStatus.Full)
            throw new InvalidDataException("Full unlock coverage missing");
        var profile = Beta111Profile.Instance;
        string seed = ProfileSeedGenerator.CreateProbeSeed(profile);
        for (int n = 2; n <= 4; n++)
        {
            var roster = Enumerable.Range(1, n).Select(i => data.Characters[i % data.Characters.Count]).ToArray();
            int ascension = n == 4 ? 10 : n;
            var native = PartyRuntimeAuthorityCapture.Capture(profile, seed, roster,
                roster.Select(_ => data.FullUnlocks()).ToArray(), ascension, version, roster.Select(_ => "AssumedFullyUnlocked").ToArray());
            var reconstructed = data.Party(roster, ascension);
            for (int slot = 0; slot < n; slot++)
            {
                var observed = RuntimeContextAuthorityCapture.AttachCardIdentityAuthority(native.Players[slot]);
                var expected = JsonSerializer.SerializeToElement(observed, ProductionSearchReplay.JsonOptions);
                var actual = JsonSerializer.SerializeToElement(reconstructed.Players[slot], ProductionSearchReplay.JsonOptions);
                // The packet binds its own fingerprint to the entire restored roster.
                var differences = Diff(expected, actual, []).Where(d => d.Path[^1] is not ("WorldSnapshotFingerprint" or "SnapshotFingerprint" or "CapturedAtUtc") &&
                    !d.Path.SequenceEqual(["WorldAuthority", "Beta109Generation", "UnlockFingerprint"])).Take(5).ToArray();
                if (differences.Length > 0) throw new InvalidDataException($"Mixed party P{slot + 1}/{n}: " + string.Join("; ", differences.Select(d => string.Join(".", d.Path))));
            }
            Console.WriteLine($"MixedPartyNativeParity players={n} A{ascension} roles={string.Join(",", roster.AsEnumerable())}");
        }
        var started = System.Diagnostics.Stopwatch.StartNew();
        var solo = data.Solo(data.Characters[0], 0);
        var cold = started.Elapsed.TotalMilliseconds;
        started.Restart();
        for (int i = 0; i < 1000; i++)
            if (!ReferenceEquals(solo, data.Solo(data.Characters[0], 0))) throw new InvalidDataException("Cached player authority");
        Console.WriteLine($"OrdinaryPersonal coldMs={cold:F2} warm1000Ms={started.Elapsed.TotalMilliseconds:F2}");
        var authority = Beta111MerchantColorlessAuthority.From(solo);
        var input = TrustedRootHashInput.FromCanonicalSeed(profile, "000000000001");
        var shop = Beta111NormalMerchantColorlessSequenceProjector.Project(input.RootHash, authority, 1);
        var first = shop.Merchants.Single().UncommonColorless;
        var effects = solo.EffectAuthority!;
        var pool = effects.MerchantColorlessOrderedPool!.Where(c => c.CardKey != first).ToArray();
        var changed = solo.WithEffectAuthority(effects with { MerchantColorlessOrderedPool = pool });
        var alternate = Beta111NormalMerchantColorlessSequenceProjector.Project(input.RootHash, Beta111MerchantColorlessAuthority.From(changed), 1);
        if (shop.Precision != PredictionPrecision.Exact || alternate.Precision != PredictionPrecision.Exact ||
            alternate.Merchants.Single().UncommonColorless == first) throw new InvalidDataException("First shop pool control");
        var query = SearchQuery.Empty with { MerchantColorlessConditions = [new(1, MerchantColorlessSlot.Uncommon, first)] };
        SearchDisposition Exact(RuntimeContextAuthoritySnapshot a)
        {
            var context = new SearchContext(profile.ProfileId, a.Character.CharacterKey, 0, a,
                new(version, version, "beta", "verified-native", true, ""), SearchEvaluationAssumptions.BroadDefault);
            var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new(input.CanonicalSeed, 1, 1, 1));
            if (!prepared.Success) throw new InvalidDataException("First shop compile: " + prepared.Issue);
            return ProductionExactSearchEvaluator.Evaluate(prepared.Plan!.Model, input).Evaluation.Disposition;
        }
        if (Exact(solo) != SearchDisposition.Match || Exact(changed) != SearchDisposition.NoMatch)
            throw new InvalidDataException("First shop Exact did not distinguish the captured pools");
        if (version is "0.114.0" or "0.115.0") VerifyNativeShop(input.CanonicalSeed, first, alternate.Merchants.Single().UncommonColorless, () =>
        {
            var live = RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(profile, input.CanonicalSeed, solo.Character, 0,
                version, 1, 0, WorldGameMode.Singleplayer, PredictionGameModeAuthority.ExplicitRequest, UnlockState.all);
            CheckOrder("patched runtime merchant", pool.Select(c => c.CardKey.Serialized),
                live.EffectAuthority?.MerchantColorlessOrderedPool?.Select(c => c.CardKey.Serialized));
            Console.WriteLine($"MerchantPool ordinary={effects.MerchantColorlessOrderedPool!.Count} patchedRuntime={pool.Length}");
            if (Exact(data.Solo(data.Characters[0], 0)) != SearchDisposition.Match)
                throw new InvalidDataException("Patched live pool affected ordinary search");
        });
        Console.WriteLine($"FirstShop Exact=Match/NoMatch seed={input.CanonicalSeed} ordinary={first} changed={alternate.Merchants.Single().UncommonColorless} orderedUncommon={authority.UncommonPool.Count}");
    }
}
