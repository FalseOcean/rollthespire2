using MegaCrit.Sts2.Core.Helpers;

namespace RolltheSpire2.Compatibility;

// Keep the game dependency out of the standalone profile and seed-vector code.
internal static class GeneratedSeedWordFilter
{
    internal static bool IsBlocked(string text) =>
        text.Length == 12 && BadWordChecker.ContainsBadWord(text);
}
