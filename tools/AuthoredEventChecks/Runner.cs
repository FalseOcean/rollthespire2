using System;
using System.Reflection;
using System.IO;
using System.Security.Cryptography;
using Godot;

public partial class Runner : Node
{
    public override void _Ready()
    {
        // Checks may attach controls to SceneTree.Root after scene setup ends.
        Callable.From(RunChecks).CallDeferred();
    }

    private async void RunChecks()
    {
        int result = 1;
        try
        {
            string check = System.Environment.GetEnvironmentVariable("RT2_NATIVE_CHECK") ?? "--authored-morphic";
            var mod = Assembly.Load("RolltheSpire2");
            string location = mod.Location;
            string hash = string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(location)));
            Console.WriteLine($"Host=AuthoredEventChecks;check={check};mod={(string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : location)};modMvid={mod.ManifestModule.ModuleVersionId};modSha256={hash}");
            if (System.Environment.GetEnvironmentVariable("RT2_NATIVE_GAME_PCK") is { Length: > 0 } pck &&
                !ProjectSettings.LoadResourcePack(pck, replaceFiles: true))
                throw new InvalidOperationException("Native check resource pack unavailable");
            System.Environment.SetEnvironmentVariable("RT2_AUTHORED_GODOT_RUNNER", "1");
            var assembly = Assembly.Load("Rt2FunctionalChecks");
            var asyncCheck = check switch { "--result-map-layout" => "ResultMapLayoutChecks",
                "--opening-reward-preview" => "OpeningRewardPreviewChecks",
                "--combat-reward-picker" => "CombatRewardOpeningPickerChecks",
                "--event-search-preview" => "EventSearchPreviewChecks",
                "--workbench-drafts" => "WorkbenchDraftChecks",
                "--workbench-content" => "WorkbenchContentChecks",
                "--workbench-seed-check" => "WorkbenchSeedVerificationChecks",
                "--workbench-favorites" => "WorkbenchFavoriteChecks",
                "--party-first-chest" => "PartyFirstChestChecks",
                "--blitz-merchant-transform" => "BlitzMerchantTransformChecks",
                "--hunter-map-overview" => "HunterMapOverviewChecks",
                "--analysis-environment" => "AnalysisEnvironmentChecks",
                "--paired-map-workbench" => "PairedMapWorkbenchChecks",
                "--blitz-reward-reroll" => "BlitzRewardRerollChecks",
                "--dread-search" => "DreadSearchChecks",
                "--feedback-inputs-ui" => "FeedbackInputUiChecks", "--persistent-search-ui" => "PersistentSearchUiChecks", _ => null };
            if (asyncCheck is not null)
                result = await (System.Threading.Tasks.Task<int>)assembly.GetType("RolltheSpire2.Tests.FastSearch." + asyncCheck, true)!
                    .GetMethod("RunAsync")!.Invoke(null, null)!;
            else result = (int)assembly.EntryPoint!.Invoke(null, new object[] { new[] { check } })!;
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
        Console.WriteLine($"Host=AuthoredEventChecks;exitCode={result}");
        GetTree().Quit(result);
    }
}
