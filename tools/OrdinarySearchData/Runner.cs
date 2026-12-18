using Godot;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;
using RolltheSpire2.Tests.FastSearch;

public partial class Runner : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();
    private void Run()
    {
        try
        {
            string pack = Arg("--pck"), output = Path.GetFullPath(Arg("--output"));
            if (!ProjectSettings.LoadResourcePack(pack, replaceFiles: true))
                throw new InvalidDataException("Versioned pack required");
            string version = VerifiedAssemblyVersion(Arg("--game-dll"));
            System.Environment.SetEnvironmentVariable("RT2_AUTHORED_GODOT_RUNNER", "1");
            NativeWorkbenchCheckEnvironment.Initialize("OrdinarySearchData.Native", version);
            if (MegaCrit.Sts2.Core.Modding.ModManager.Mods.Any(m => m.state == MegaCrit.Sts2.Core.Modding.ModLoadState.Loaded) ||
                HarmonyLib.Harmony.GetAllPatchedMethods().Any())
                throw new InvalidDataException("The generator requires a clean native model registry");
            var registry = RuntimeAuthorityEnvironment.Current.Authority;
            var full = UnlockState.all;
            var serial = full.ToSerializable();
            var acts = ModelDb.ActsByIndex.SelectMany(g => g).Select(a => a.Id).Distinct().ToArray();
            foreach (var act in acts) SaveManager.Instance.Progress.MarkActAsSeen(act);
            var interpretation = RuntimeAuthorityInterpreter.Interpret(registry);
            // 0.113.0 has an audited binary hash but no same-version registry entry. Its
            // own observed catalog and unlock universe must match the verified 0.113.1 hash.
            var anchor = VerifiedVanillaBaselineRegistry.GetAll().SingleOrDefault(b =>
                b.GameVersion == (version == "0.113.0" ? "0.113.1" : version));
            if (anchor is null || !registry.Fingerprint.Complete ||
                registry.Fingerprint.OverallSemanticHash != anchor.OverallSemanticHash ||
                registry.UnlockAuthority.Any(d => !d.AuthorityComplete))
                throw new InvalidDataException($"No verified exact-version native data: {version}, {interpretation}");
            registry = registry with
            {
                // Read both sides of the detached request from native UnlockState.all;
                // the runner's empty in-memory account is not an ordinary search input.
                CurrentUnlockState = registry.UnlockAuthority.Select(u =>
                    new RuntimeCurrentUnlockDomainSnapshot(u.Domain, u.UnlockUniverse, true, u.EvidenceCode)).ToArray()

            };
            var catalog = RuntimeCharacterCatalogCapture.Capture();
            var encounters = RuntimeEncounterCatalogCapture.Capture();
            var decks = RuntimeAuthoritySnapshotCapture.CaptureCharacterStartingDecks();
            if (!catalog.IdentityCaptureComplete || !encounters.IdentityCaptureComplete || decks is null)
                throw new InvalidDataException("Incomplete catalog");
            var chars = catalog.CharactersInSourceOrder.ToArray();
            if (chars.Length == 0 || chars.Any(c => !CharacterIdentity.FromKey(c).IsKnownVanilla))
                throw new InvalidDataException("Unexpected character catalog");
            var targets = new Dictionary<string, MorphicGroveTarget[]>();
            foreach (var key in chars)
                foreach (int count in new[] { 1, 2 })
                    foreach (bool authored in new[] { false, true })
                        targets.Add(OrdinarySearchData.TargetKey(key, count, authored),
                            Beta111MorphicGroveAuthorityCapture.CaptureAuthoredTargets(RuntimeProfileId.Beta111, key, count, 2, full, authored));
            var profile = Beta111Profile.Instance;
            var seed = ProfileSeedGenerator.CreateProbeSeed(profile);
            var provenance = OrderedPartyAuthority.Hash(string.Join(",", serial.UnlockedEpochs.Order()) + "|" +
                string.Join(",", serial.EncountersSeen.Select(id => id.ToString()).Order()) + "|" + serial.NumberOfRuns);
            var header = new OrdinarySearchData.Header(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Arg("--game-dll")))), registry, encounters, chars, decks.ToArray(), serial.UnlockedEpochs.ToArray(),
                serial.EncountersSeen.Select(id => new ModelKey(id.Category, id.Entry)).ToArray(), serial.NumberOfRuns, provenance, targets);
            Directory.CreateDirectory(output);
            string Prefix(string file) => Path.Combine(output, version + "-" + file + ".br");
            if (!OS.GetCmdlineUserArgs().Contains("--verify-only")) Write(Prefix("header"), header);
            Console.WriteLine($"OrdinarySearchNative version={version} semantic={registry.Fingerprint.OverallSemanticHash} gameSha256={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Arg("--game-dll"))))}");
            foreach (var key in chars)
                foreach (bool party in new[] { false, true })
                {
                    string file = Prefix(OrdinarySearchData.VariantFile(key, party));
                    if (OS.GetCmdlineUserArgs().Contains("--verify-only")) continue;
                    var variants = new Dictionary<string, OrdinarySearchData.Change[]>();
                    JsonElement? template = null;
                    for (int n = party ? 2 : 1; n <= (party ? SeedPredictionInputLimits.MaximumPlayers : 1); n++)
                        for (int a = 0; a <= SeedPredictionInputLimits.MaximumAscension; a++)
                        {
                            var roster = Enumerable.Repeat(key, n).ToArray();
                            var players = party ? PartyRuntimeAuthorityCapture.Capture(profile, seed, roster,
                                Enumerable.Repeat(serial, n).ToArray(), a, version, Enumerable.Repeat("AssumedFullyUnlocked", n).ToArray()).Players :
                                [RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(profile,seed,CharacterIdentity.FromKey(key),a,version,
                          1,0,WorldGameMode.Singleplayer,PredictionGameModeAuthority.ExplicitRequest,full,
                          explicitDiscoveredActs:acts.Select(id=>new ModelKey(id.Category,id.Entry)).ToArray())];
                            for (int slot = 0; slot < n; slot++)
                            {
                                var authority = RuntimeContextAuthorityCapture.AttachCardIdentityAuthority(players[slot]);
                                if (authority.EffectAuthority is null || authority.WorldAuthority?.Beta109Generation is null ||
                                    authority.AvailableCardIdentities is not { Count: > 0 } || !authority.IsVanilla)
                                    throw new InvalidDataException($"Incomplete player: {key} {n} {slot} A{a}");
                                var observed = JsonSerializer.SerializeToElement(authority, ProductionSearchReplay.JsonOptions);
                                template ??= observed;
                                variants.Add(OrdinarySearchData.VariantKey(n, slot, a), Diff(template.Value, observed, []).ToArray());
                            }
                        }
                    Write(file, new OrdinarySearchData.Variants(template!.Value, variants));
                    Console.WriteLine($"OrdinarySearchCapture {key} party={party} profiles={variants.Count} bytes={new FileInfo(file).Length}");
                }
            OrdinarySearchData data;
            if (OS.GetCmdlineUserArgs().Contains("--embedded"))
            {
                if (!OrdinarySearchData.TryGet(version, out data) || OrdinarySearchData.TryGet(version + ".unknown", out _))
                    throw new InvalidDataException("Exact version selection from embedded data");
            }
            else
            {
                using var headerFile = File.OpenRead(Prefix("header"));
                data = new OrdinarySearchData(OrdinarySearchData.Read<OrdinarySearchData.Header>(headerFile), name => File.OpenRead(Prefix(name)));
            }
            if (data.GameAssemblySha256 != header.GameAssemblySha256 || data.RuntimeAuthority.GameVersion != version)
                throw new InvalidDataException($"Ordinary source differs from reviewed assembly for {version}");
            string orderedCards = VerifyOrderedPools(data, header);
            VerifyHeader(data, header);
            Verify(data, version);
            if (OS.GetCmdlineUserArgs().Contains("--ordered-cards"))
                File.WriteAllText(Arg("--ordered-cards"), orderedCards);
            Console.WriteLine("OrdinarySearchPassed");
            GetTree().Quit();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); GetTree().Quit(1); }
    }

    static string Arg(string name)
    {
        var args = OS.GetCmdlineUserArgs();
        return args[Array.IndexOf(args, name) + 1];
    }

    static void Write<T>(string file, T value)
    {
        using var output = File.Create(file);
        using var brotli = new BrotliStream(output, CompressionLevel.SmallestSize);
        JsonSerializer.Serialize(brotli, value, new JsonSerializerOptions(ProductionSearchReplay.JsonOptions) { WriteIndented = false });
    }

    static IEnumerable<OrdinarySearchData.Change> Diff(JsonElement before, JsonElement after, string[] path)
    {
        if (JsonElement.DeepEquals(before, after)) yield break;
        if (before.ValueKind == JsonValueKind.Object && after.ValueKind == JsonValueKind.Object &&
            before.EnumerateObject().Select(p => p.Name).SequenceEqual(after.EnumerateObject().Select(p => p.Name)))
        {
            foreach (var member in after.EnumerateObject())
                foreach (var change in Diff(before.GetProperty(member.Name), member.Value, [.. path, member.Name]))
                    yield return change;
        }
        else yield return new(path, after.Clone());
    }
}
