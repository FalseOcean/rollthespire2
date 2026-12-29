using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.TestSupport;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;

internal static class PlayerChoices
{
    internal static int Run()
    {
        if (Environment.GetEnvironmentVariable("RT2_AUTHORED_GODOT_RUNNER") != "1")
            throw new InvalidOperationException("Use existing AuthoredEventChecks native runner");
        TestMode.IsOn = true;
        RuntimeSnapshotThreadGuard.BindCurrentThread();
        typeof(MegaCrit.Sts2.Core.Modding.ModManager).GetProperty("State")!.SetValue(null, MegaCrit.Sts2.Core.Modding.ModManagerState.Initialized);
        ModelDb.Init(); MegaCrit.Sts2.Core.Modding.AssemblyInfo.Init();
        MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache.Init(); ModelDb.InitIds();
        MegaCrit.Sts2.Core.Saves.SaveManager.Instance.InitSettingsDataForTest();
        MegaCrit.Sts2.Core.Saves.SaveManager.Instance.SettingsSave.Language = "eng";
        MegaCrit.Sts2.Core.Localization.LocManager.Initialize();
        const string version = "0.115.0";
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var authority = data.Solo(BaseGameModelKeys.Characters.Ironclad, 10);
        var discoveredActs = authority.WorldAuthority!.Beta109Generation!.ActSelectionGroups
            .SelectMany(group => group.Candidates).Where(candidate => candidate.DiscoveredInSingleplayer)
            .Select(candidate => candidate.ActKey).Distinct().ToImmutableArray();
        var context = new PredictorContext("000000000000", version, authority.Character.CharacterKey, authority.Ascension,
            authority.CatalogFingerprint, authority.UnlockSnapshotFingerprint, MegaCrit.Sts2.Core.Timeline.EpochModel.AllEpochIds.ToImmutableArray(),
            ModelDb.AllEncounters.Select(e => new ModelKey(e.Id.Category, e.Id.Entry)).ToImmutableArray(), discoveredActs, 1) { AccountWongoPoints = 0 };

        var run = PredictorSeedCapture.CreateRun(context, authority);
        PredictorOperationChecks.Run(run);
        PredictorOperationSceneChecks.Run(run);
        return 0;
    }
}
