using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed partial class NextRoomForecast
{
    private Beta109WorldGenerationSnapshot? _ancientRules;
    internal bool HasBoss => !IsBlitz && run.CurrentActIndex + 1 < run.Acts.Count &&
        (run.CurrentRoom?.RoomType != RoomType.Boss || Combat.Room?.RoomType == RoomType.Boss);
    internal int NextAct => run.CurrentActIndex + 2;
    internal int LastAct => run.Acts.Count;
    internal AncientEventModel Ancient(int act) => run.Acts[act - 1].Ancient;

    // Only the event catalog is stable. Re-evaluate each menu independently
    // with this seat's current cards and relics, without taking an earlier gift.
    internal IEnumerable<ModelKey> Gifts(int act)
    {
        var source = Details().Source;
        int slot = run.GetPlayerSlotIndex(player);
        _ancientRules ??= ReflectionNeowEffectSnapshotAdapter.CaptureWorld(
            RuntimeProfileRegistry.Select(RuntimeVersionCompatibility.Resolve(version)),
            run.Rng.StringSeed, CharacterIdentity.FromKey(Key(player.Character)), run.AscensionLevel,
            run.Players.Count, slot, noRunModifiers: !run.Modifiers.Any(), effects: null,
            predictionGameMode: PartyChest ? WorldGameMode.Multiplayer : WorldGameMode.Singleplayer,
            predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest,
            gameVersion: version, explicitUnlockState: player.UnlockState,
            orderedCharacters: run.Players.Select(p => Key(p.Character)).ToArray(),
            explicitDiscoveredActs: MegaCrit.Sts2.Core.Saves.SaveManager.Instance.Progress.DiscoveredActs.Select(Key).ToArray()
        ).Beta109Generation;
        if (_ancientRules == null) return [];
        var key = Key(Ancient(act));
        var contexts = _ancientRules.AncientEventContexts.Select(c => c.Act == act && c.AncientKey == key
            ? c with { HookDecision = Beta109HookDecision.Allow } : c).ToArray();
        var result = Beta109AncientOptionProvider.PredictEventLocal(_ancientRules with { AncientEventContexts = contexts },
            act, key, slot, source.Context.Character, PredictorRun.AncientConditions(source.Context, source.State));
        return result.Options.Select(o => o.OptionKey).Where(k => k.IsValid);
    }
}
