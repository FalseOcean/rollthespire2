namespace RolltheSpire2.Presentation.Localization;

internal static class PlayerIssueText
{
    internal static string Notice(IUiTextProvider text, string key) =>
        text.TryGet(key, out string message) ? message : text.Get("issues.unknown");

    internal static string NoticeDetail(IUiTextProvider text, string key) =>
        text.TryGet(key + ".detail", out string detail) ? detail : text.Get("issues.report_detail");
}
