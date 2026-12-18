using RolltheSpire2.Presentation.Localization;
using System.Text;
using System.Text.RegularExpressions;

namespace RolltheSpire2.Ui.Tooltips;

// Offsets refer to the readable fallback text. The renderer may replace each
// span with its original sprite(s), without interpreting any other markup.
internal readonly record struct ItemIcon(int Offset, int Length, string Path, int Count)
{
    internal bool IsEnergy => Path.EndsWith("_energy_icon.png", StringComparison.Ordinal);
}

internal static class ItemRules
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Breaks = new(@"\[(?:br|p)\s*/?\]", Options);
    private static readonly Regex Tags = new(@"\[/?(?!img(?:=|\]))[a-z][^\]]*\]", Options);
    private static readonly Regex Images = new(
        @"\[img(?:=[^\]]*)?\](?<path>.*?)\[/img\](?<repeat>\[img(?:=[^\]]*)?\]\k<path>\[/img\])*|\[/?img(?:=[^\]]*)?\]",
        Options | RegexOptions.Singleline);
    private static readonly Regex Resource = new(
        @"\Ares://images/packed/sprite_fonts/(?:(?:colorless|ironclad|regent|necrobinder|silent|defect|fool)_energy|star)_icon\.png\z");

    internal static string? EnergyPath(string? prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return null;
        string path = $"res://images/packed/sprite_fonts/{prefix}_energy_icon.png";
        return Resource.IsMatch(path) ? path : null;
    }

    internal static string Plain(string value) => Plain(value, out _);

    internal static string Plain(string value, out ItemIcon[] icons, string? gameLocale = null)
    {
        icons = [];
        string text = Breaks.Replace(value.ReplaceLineEndings("\n"), "\n");
        text = Regex.Replace(Tags.Replace(text, string.Empty), @"\n{3,}", "\n\n").Trim();
        if (!text.Contains("[img", StringComparison.OrdinalIgnoreCase)) return text;

        // Game descriptions can use a different language from RT2's interface.
        var language = UiLanguages.Find(gameLocale);
        var labels = JsonUiTextProvider.CreateUi13(language?.Code ??
            (text.Any(c => c is >= '\u4e00' and <= '\u9fff') ? "zh" : "en"));
        var result = new StringBuilder(text.Length);
        var spans = new List<ItemIcon>();
        int start = 0;
        foreach (Match match in Images.Matches(text))
        {
            result.Append(text, start, match.Index - start);
            start = match.Index + match.Length;
            string path = match.Groups["path"].Value;
            if (!Resource.IsMatch(path)) continue;

            // A single sprite can be a unit after an explicit cost (0, X, 7...).
            // Only consecutive copies of the same sprite imply a count.
            int count = 1 + match.Groups["repeat"].Captures.Count;
            bool star = path.EndsWith("/star_icon.png", StringComparison.Ordinal);
            int offset = result.Length;
            bool plural = count > 1;
            bool explicitCount = !plural && offset > 0 && char.IsAsciiDigit(result[offset - 1]);
            if (explicitCount)
                plural = result[offset - 1] != '1' || offset > 1 && char.IsAsciiDigit(result[offset - 2]);
            string resource = star ? "tooltip.icon.star" : "tooltip.icon.energy";
            result.Append(count > 1 ? labels.Format(resource + ".count", count)
                : labels.Get(resource + (explicitCount ? plural ? ".after_many" : ".after_one" : ".single")));
            spans.Add(new(offset, result.Length - offset, path, count));
        }
        icons = spans.ToArray();
        return result.Append(text, start, text.Length - start).ToString().TrimEnd();
    }
}
