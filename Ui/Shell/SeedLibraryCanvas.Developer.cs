using Godot;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private void RenderDeveloperSeed(SeedLibraryEntry entry)
    {
        string title = entry.TitleFor(_language);
        var actions = DetailHeading(title, _labels.Get("library.developer_pick") + " · " + entry.Seed + "\n" +
            (entry.Context is { } context ? FormatContext(context) : _labels.Get("library.context_unavailable")), entry.DeveloperDetails?.Icons);
        AddAction(actions, _labels.Get("library.copy_seed"), () => CopySeed(entry.Seed)).Name = "CopyDeveloperSeed";
        var predict = AddAction(actions, _labels.Get("library.developer.predict"), () => OpenRequested?.Invoke(entry), true);
        predict.Name = "PredictDeveloperSeed"; predict.Disabled = !entry.CanOpen;
        var favorite = AddAction(ManagementActions(), _labels.Get("library.add_to_my_favorites"), () =>
            OpenSave(entry.Seed, entry.Context!, entry.FavoriteNote(_language), initialTitle: title));
        favorite.Name = "FavoriteDeveloperSeed"; favorite.Disabled = !entry.CanOpen;
        if (!entry.CanOpen)
            _detail.AddChild(Text(IssueText("issues.saved_seed_context_unavailable"), 16, true));
        if (!string.IsNullOrWhiteSpace(entry.NoteFor(_language))) _detail.AddChild(Text(entry.NoteFor(_language), 20));
        string instructions = entry.DeveloperDetails?.Instructions.Resolve(_language) ?? "";
        if (instructions.Length > 0)
        {
            _detail.AddChild(Text(_labels.Get("library.instructions.heading"), 18, true));
            _detail.AddChild(Text(instructions, 19));
        }
    }
}
