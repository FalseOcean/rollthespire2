using System;
using RolltheSpire2.Tests.FastSearch;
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
            string check = System.Environment.GetEnvironmentVariable("RT2_NATIVE_CHECK") ?? throw new ArgumentException("Set RT2_NATIVE_CHECK");
            var mod = typeof(RolltheSpire2.Search.Semantics.SearchCompiler).Assembly;
            string location = mod.Location;
            string hash = string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(location)));
            Console.WriteLine($"Host=AuthoredEventChecks;check={check};mod={(string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : location)};modMvid={mod.ManifestModule.ModuleVersionId};modSha256={hash}");
            if (System.Environment.GetEnvironmentVariable("RT2_NATIVE_GAME_PCK") is { Length: > 0 } pck &&
                !ProjectSettings.LoadResourcePack(pck, replaceFiles: true))
                throw new InvalidOperationException("Native check resource pack unavailable");
            System.Environment.SetEnvironmentVariable("RT2_AUTHORED_GODOT_RUNNER", "1");
            result = await NativeChecks.Run(check);
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
        Console.WriteLine($"Host=AuthoredEventChecks;exitCode={result}");
        GetTree().Quit(result);
    }
}
