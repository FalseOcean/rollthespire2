using RolltheSpire2.Presentation.Localization;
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

        foreach (var language in UiLanguages.All)
        {
            if (UiLanguages.Resolve("", language.GameCode!) != language.Code ||
                UiLanguages.Resolve("", language.Locale.Replace('-', '_')) != language.Code ||
                UiLanguages.Resolve(language.Code, "eng") != language.Code)
                throw new Exception($"Language matching failed for {language.Code}");
            main.SetLanguageOverride(language.Code);
            if (SearchWorkspace.Open(folder).Preferences.LanguageOverride != language.Code)
                throw new Exception($"Language override lost for {language.Code}");
        }
        main.SetLanguageOverride("");
        if (SearchWorkspace.Open(folder).Preferences.LanguageOverride != "" ||
            UiLanguages.Resolve("", "zht") != "zh-Hant" || UiLanguages.Resolve("", "zh_HK") != "zh-Hant" ||
            UiLanguages.Resolve("", "zh_Hans") != "zh" || UiLanguages.Resolve("", "es_MX") != "es-419" ||
            UiLanguages.Resolve("", "esp") != "es-419" || UiLanguages.Resolve("", "spa") != "es-ES" ||
            UiLanguages.Resolve("", "ptb") != "pt-BR" || UiLanguages.Resolve("", "ara") != "en")
            throw new Exception("Follow-game language or regional fallback failed");

        main.SetOperationTier(OperationTier.Off);
        main.SetProfessionalInterface(true);
        main.SetProfessionalSearchTarget(7);
        main.SetSeedRange(SearchSeedRange.Extended);
        main.SetProfessionalInterface(false, fromIntro: true);
        main.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        var reopened = SearchWorkspace.Open(folder);
        if (reopened.ProfessionalInterface || reopened.SearchEnvironment != SeedSearchEnvironment.Compatible ||
            reopened.Preferences is not { OperationTier: OperationTier.Off, MultiplayerOperationTier: OperationTier.Fair })
            throw new Exception("Changing solo tier or content source must leave co-op and UI mode alone");
        if (reopened.EffectiveSearchTarget != 30 || reopened.EffectiveSeedRange != SearchSeedRange.Natural ||
            reopened.EffectiveFamilyOrder(["N.Neow"]) != null)
            throw new Exception("Simple search inherited advanced controls");
        reopened.SetProfessionalInterface(true);
        if (reopened.EffectiveSearchTarget != 7 || reopened.EffectiveSeedRange != SearchSeedRange.Extended ||
            reopened.EffectiveFamilyOrder(["N.Neow"]) is not ["N.Neow"])
            throw new Exception("Simple search overwrote Pro settings");
        Console.WriteLine("PASS preferences: solo migration, co-op opt-in, modes, language");
        return 0;
    }
}
