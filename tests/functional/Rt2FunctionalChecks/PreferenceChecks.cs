using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Workspace;

internal static class PreferenceChecks
{
    internal static int Run()
    {
        using var profile = new TestProfile();
        string folder = profile.Folder;
        var state = Directory.CreateDirectory(PlayerDataFiles.StateDirectory(folder)).FullName;
        string path = Path.Combine(state, "user_preferences.json");
        File.WriteAllText(path, """{"OperationPredictionEnabled":true,"LanguageOverride":"zh"}""");
        var main = SearchWorkspace.Open(folder);
        var second = SearchWorkspace.Open(folder);
        if (main.Preferences is not { OperationTier: OperationTier.Full, MultiplayerOperationTier: OperationTier.Off })
            throw new Exception("A solo setting from before the split must never enable multiplayer previews");

        main.SetLanguageOverride("en");
        main.SetOperationTier(OperationTier.Fair, multiplayer: true);
        second.SetMapPredictionEnabled(true);
        var saved = SearchWorkspace.ReadFeaturePreferences(folder);
        if (saved is not { LanguageOverride: "en", OperationTier: OperationTier.Full,
            MultiplayerOperationTier: OperationTier.Fair, MapPredictionEnabled: true })
            throw new Exception("A second window overwrote another choice");

        main.SetOperationTier(OperationTier.Off);
        main.SetProfessionalInterface(false, fromIntro: true);
        main.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        var reopened = SearchWorkspace.Open(folder);
        if (reopened.ProfessionalInterface || reopened.SearchEnvironment != SeedSearchEnvironment.Compatible ||
            reopened.Preferences is not { OperationTier: OperationTier.Off, MultiplayerOperationTier: OperationTier.Fair })
            throw new Exception("Changing solo tier or content source must leave co-op and UI mode alone");
        Console.WriteLine("PASS preferences: solo migration, co-op opt-in, modes, language");
        return 0;
    }
}
