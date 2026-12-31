using RolltheSpire2.Presentation.Localization;
using System.Text.Json;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal sealed record FeedbackIssueText(string Title, string Body);

/// <summary>Two portable templates derived from the same redacted snapshot as the ZIP.</summary>
internal static class FeedbackIssueTemplate
{
    internal const string NewIssueUrl = "https://github.com/FalseOcean/rollthespire2/issues/new";
    // Keep query strings bounded. Long reports remain available verbatim through copy / ZIP.
    internal const int MaxPrefillUrlLength = 7500;

    // Only fixed localization strings can enter an external URL. In particular
    // never use an attachment's Markdown, including a recovered legacy ZIP.
    internal static string PublicUrl(string language)
    {
        var text = JsonUiTextProvider.CreateUi13(language);
        return PrefillUrl(new(text.Get("feedback.previous.title"), text.Get("feedback.submit.describe"))) ?? NewIssueUrl;
    }

    // Legacy Markdown can explicitly ask players to post the entire ZIP in public.
    // Reuse only the validated export identity. The archive itself stays intact.
    internal static string RecoveredSummary(string language, RecoveredFeedbackBundle previous)
    {
        var text = JsonUiTextProvider.CreateUi13(language);
        var localTime = previous.ExportedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",
            System.Globalization.CultureInfo.InvariantCulture);
        return string.Join("\n", text.Format("feedback.previous.selected", localTime),
            Path.GetFileName(previous.Path), "", text.Get("feedback.submit.describe"), text.Get("feedback.submit.attach"));
    }

    internal static FeedbackIssueText Create(string language, string environmentJson, string? editorJson,
        string bundleName, int rt2Logs, int godotLogs, int warnings, string? latestSearchSeed)
    {
        var text = JsonUiTextProvider.CreateUi13(language);
        string unknown = text.Get("feedback.report.unavailable");
        using var environment = JsonDocument.Parse(environmentJson);
        JsonElement env = environment.RootElement;
        string Field(JsonElement value, string key) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var item)
            && item.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? Scalar(item.ToString()) : unknown;
        string build = Field(env, "Rt2Build");
        string module = Field(env, "Rt2LoadedModuleId");
        // Old exports lack the scope check and cannot claim a matching startup module.
        string dllHash = env.TryGetProperty("Rt2StartupFileSha256", out _)
            ? (text.Get("feedback.report.startup_hash")) + $": {Field(env, "Rt2StartupFileSha256")}"
            : (text.Get("feedback.report.legacy_hash")) + $": {Field(env, "Rt2LoadedAssemblySha256")}";
        string mods = env.TryGetProperty("Mods", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.GetArrayLength().ToString(System.Globalization.CultureInfo.InvariantCulture) : unknown;
        string running = env.TryGetProperty("SearchRunning", out var search) && search.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? search.GetBoolean() ? text.Get("feedback.report.running") : text.Get("feedback.report.idle") : unknown;
        string editorSummary = unknown;
        if (editorJson is not null)
        {
            using var editor = JsonDocument.Parse(editorJson);
            JsonElement draft = editor.RootElement;
            string Character(JsonElement player)
            {
                if (!player.TryGetProperty("Character", out var character)) return unknown;
                return character.ValueKind == JsonValueKind.Object ? Field(character, "Serialized") : Scalar(character.ToString());
            }
            if (draft.ValueKind == JsonValueKind.Object)
            {
                string ascension = Field(draft, "Ascension");
                if (draft.TryGetProperty("Players", out var players) && players.ValueKind == JsonValueKind.Array && players.GetArrayLength() > 0)
                    editorSummary = (text.Get("feedback.report.multiplayer")) + " / A" + ascension + " / " +
                        string.Join(", ", players.EnumerateArray().Take(4).Select((p, i) => $"P{i + 1}: {Character(p)}"));
                else editorSummary = (text.Get("feedback.report.solo")) + " / " + Character(draft) + " / A" + ascension;
            }
        }
        string seed = string.IsNullOrWhiteSpace(latestSearchSeed) ? unknown : Scalar(latestSearchSeed);
        string collected = text.Format("feedback.report.collected", rt2Logs, godotLogs, warnings);
        string titleVersion = build.Split('+')[0];
        if (titleVersion.Length > 64) titleVersion = titleVersion[..64] + "…";
        string title = text.Format("feedback.report.title", titleVersion);
        string body = text.Format("feedback.report.body", build,
            module,
            dllHash,
            Field(env, "GameVersion"),
            Field(env, "Godot"),
            Field(env, "OS"),
            Field(env, "Architecture"),
            Field(env, "GPU"),
            Field(env, "RenderingDriver"),
            mods,
            Field(env, "CapturedUtc"),
            running,
            editorSummary,
            seed,
            Scalar(bundleName),
            collected);
        return new(title, body);
    }

    internal static string? PrefillUrl(FeedbackIssueText issue)
    {
        string url = NewIssueUrl + "?title=" + Uri.EscapeDataString(issue.Title) + "&body=" + Uri.EscapeDataString(issue.Body);
        return url.Length <= MaxPrefillUrlLength ? url : null;
    }

    private static string Scalar(string value)
    {
        // Values can originate from mod manifests; prevent new Markdown blocks/links in the generated report.
        string text = new(value.Select(c => char.IsControl(c) || c is '[' or ']' or '<' or '>' or '`' ? ' ' : c).ToArray());
        text = text.Trim();
        return text.Length > 240 ? text[..240] + "…" : text;
    }
}
