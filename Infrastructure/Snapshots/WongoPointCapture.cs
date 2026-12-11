using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal static class WongoPointCapture
{
    private static readonly Func<UnlockState, int>? PlayerPoints = typeof(UnlockState)
        .GetProperty("WongoPoints")?.GetMethod?.CreateDelegate<Func<UnlockState, int>>();
    private static readonly System.Reflection.PropertyInfo? SavedPoints =
        typeof(SerializableUnlockState).GetProperty("WongoPoints");

    internal static int FromPlayer(UnlockState unlocks) =>
        PlayerPoints?.Invoke(unlocks) ?? SaveManager.Instance.Progress.WongoPoints;

    internal static int? LegacyAccountPoints(string gameVersion) =>
        Version.TryParse(gameVersion, out var version) && version >= new Version(0, 115, 0)
            ? null : SaveManager.Instance.Progress.WongoPoints;

    internal static int? FromDeclared(SerializableUnlockState unlocks, string gameVersion) =>
        LegacyAccountPoints(gameVersion) ?? ReadDeclared(unlocks);

    internal static int? ReadDeclared(SerializableUnlockState unlocks) => SavedPoints?.GetValue(unlocks) as int?;

    internal static void SetDeclared(SerializableUnlockState unlocks, int? points) =>
        SavedPoints?.SetValue(unlocks, points);
}
