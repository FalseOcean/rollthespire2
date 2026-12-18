using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Components;

internal static class SeedSearchEnvironmentControls
{
    internal static void Refresh(OptionButton option, SearchWorkspace workspace, IUiTextProvider text) =>
        Refresh(option, workspace.SearchEnvironment, workspace.Runtime.Receiving, text);

    internal static void Refresh(OptionButton option, SeedSearchEnvironment environment, bool locked, IUiTextProvider text)
    {
        if (option.ItemCount == 0)
        {
            option.AddItem(string.Empty, (int)SeedSearchEnvironment.Ordinary);
            option.AddItem(string.Empty, (int)SeedSearchEnvironment.Compatible);
        }
        option.SetItemText(0, text.Get("settings.search_environment.ordinary"));
        option.SetItemText(1, text.Get("settings.search_environment.compatible"));
        option.Select(option.GetItemIndex((int)environment));
        option.Disabled = locked;
    }

    internal static void Bind(OptionButton option, SearchWorkspace workspace, IUiTextProvider text)
    {
        Refresh(option, workspace, text);
        option.ItemSelected += index =>
        {
            workspace.SetSearchEnvironment((SeedSearchEnvironment)option.GetItemId((int)index));
            if (GodotObject.IsInstanceValid(option) && option.IsInsideTree())
                option.Select(option.GetItemIndex((int)workspace.SearchEnvironment));
        };
    }
}
