using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

internal static class DreadSearchText
{
    internal static string Progress(IUiTextProvider text, IReadOnlyList<string> sources)
    {
        var assumed = LobbyUnlockReadout.SlotsWithSource(sources, "AssumedFullyUnlocked");
        var unread = LobbyUnlockReadout.SlotsWithSource(sources, LobbyUnlockReadout.AssumedUnreadSlot);
        return (assumed.Length == 0 ? "" : " " + text.Format("predictor.dread.assumed", assumed)) +
            (unread.Length == 0 ? "" : " " + text.Format("query.context.unread_assumed", unread));
    }

    internal static string? Issue(IUiTextProvider text, string issue)
    {
        if (issue.StartsWith("CustomRun.UnsupportedModifier:", StringComparison.Ordinal))
            return text.Get("query.dread.modifiers");
        if (!issue.StartsWith("query.dread.", StringComparison.Ordinal)) return null;
        var parts = issue.Split(':', 2);
        if (!text.TryGet(parts[0], out var message)) return null;
        return parts.Length == 2 ? text.Format(parts[0], parts[1]) : message;
    }
}
