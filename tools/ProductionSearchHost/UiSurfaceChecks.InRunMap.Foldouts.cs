using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.InRunMap;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckDrawingFoldoutNavigation(Node root, InRunMapNodeDetails product, Action<bool, string> check)
    {
        var icons = (IGameIconResolver)DiagnosticField(product, "_icons");
        var names = (IGameContentNameResolver)DiagnosticField(product, "_names");
        var viewport = new SubViewport { Name = "DrawingFoldoutViewport", HandleInputLocally = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        root.AddChild(viewport);
        viewport.NotifyMouseEntered();
        var view = new InRunMapNodeDetails(icons, names);
        viewport.AddChild(view);
        view.SetProcess(false);
        var branches = new InRunMapDetailSection("", "", [], Enumerable.Range(1, 8)
            .Select(index => new InRunMapDetailChoice("branch-" + index, "Choose event option " + index)).ToArray())
        { BranchRow = true, StableId = "foldout-check-branches" };
        var cards = new InRunMapDetailSection("Card reward", "", [], Enumerable.Range(1, 8)
            .Select(index => new InRunMapDetailChoice("card-" + index, "", new(new("CARD", "STRIKE_IRONCLAD"),
                GameContentKind.Card, DisplayName: "Card reward " + index))).ToArray())
        { StableId = "foldout-check-cards" };
        var occurrence = new InRunMapDetailSection("Possible events", "Candidate event", [],
            [new("occurrence-first", "Use this event")]) { CollapsedByDefault = true, FoldoutId = "occurrence" };
        var premises = new InRunMapNodeEditorData("foldout-check", "", [new("", "", [],
            [new("premise-first", "Set the reward premise")])], [], [], [], "Close");
        var sections = new[] { branches, cards }.Concat(OutcomeRows(1, 12)).Append(occurrence)
            .Concat(OutcomeRows(13, 12)).ToArray();
        var data = new InRunMapNodeDetailData("foldout-check", "Drawing node", "", [], sections, [],
            Premises: premises, PremisesLabel: "Reward premises");
        int edits = 0;
        view.ChoiceRequested += (_, _) => edits++;

        static IEnumerable<InRunMapDetailSection> OutcomeRows(int start, int count) => Enumerable.Range(start, count)
            .Select(index => new InRunMapDetailSection("", "Forecasted room result " + index, [], []));
        T Named<T>(string name) where T : Control => (T)view.FindChild(name, recursive: true, owned: false)!;
        Button? Choice(string id) => Descendants(view).OfType<Button>()
            .FirstOrDefault(button => button.HasMeta("choice_id") && button.GetMeta("choice_id").AsString() == id);
        ScrollContainer Results() => Named<ScrollContainer>("NodeDetailScroll");
        bool VisibleInResults(Control control)
        {
            var scroll = Results();
            var area = scroll.GetGlobalRect();
            var horizontal = scroll.GetHScrollBar();
            float bottom = area.End.Y - (horizontal.Visible ? horizontal.Size.Y : 0);
            var rect = control.GetGlobalRect();
            return control.IsVisibleInTree() && rect.Position.Y >= area.Position.Y - 1 && rect.End.Y <= bottom + 1;
        }
        async Task Frames()
        {
            for (int frame = 0; frame < 4; frame++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        void Click(Button button)
        {
            Vector2 point = button.GetGlobalRect().GetCenter();
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            foreach (bool pressed in new[] { true, false })
                viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point,
                    GlobalPosition = point, Pressed = pressed }, true);
        }
        void KeyPress(Key key)
        {
            foreach (bool pressed in new[] { true, false })
                viewport.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed }, true);
        }
        (int Branches, int Cards) HorizontalOffsets() => (Named<ScrollContainer>("EventBranchScroll").ScrollHorizontal,
            Named<ScrollContainer>("CardRewardScroll").ScrollHorizontal);

        try
        {
            // A controlled long result layout; this test exercises the real foldout controls and input dispatch.
            foreach (var size in new[] { new Vector2I(960, 610), new Vector2I(740, 510) })
            {
                viewport.Size = size;
                var bounds = new Rect2(Vector2.Zero, size);
                var anchor = new Rect2(new(size.X / 2f, 100), new(32, 32));
                view.ShowNode(data, anchor, bounds);
                await Frames();
                Named<ScrollContainer>("EventBranchScroll").ScrollHorizontal = 130;
                Named<ScrollContainer>("CardRewardScroll").ScrollHorizontal = 105;
                var originalOffsets = HorizontalOffsets();
                var toggle = Named<Button>("NodeSection_occurrence");
                Results().EnsureControlVisible(toggle);
                await Frames();
                check(originalOffsets is { Branches: > 0, Cards: > 0 } && Results().ScrollVertical > 0 && VisibleInResults(toggle),
                    "foldout fixture has scrolled branch, card and result lists at " + size);

                Click(toggle);
                // Publish a new same-node projection while the foldout restore is queued.
                var projected = data with { Sections = data.Sections.Select(section => section with
                    { Choices = section.Choices.Select(choice => choice with { Id = choice.Id + "-new" }).ToArray() }).ToArray() };
                view.ShowNode(projected, anchor, bounds);
                await Frames();
                toggle = Named<Button>("NodeSection_occurrence");
                check(Choice("occurrence-first-new") is { } eventChoice && VisibleInResults(eventChoice) && VisibleInResults(toggle) &&
                    HorizontalOffsets() == originalOffsets && viewport.GuiGetFocusOwner() == toggle,
                    "opening an event foldout reveals its first option and preserves location through reprojection at " + size);
                KeyPress(Key.Tab);
                await Frames();
                check(Choice("occurrence-first-new") is { } tabTarget && viewport.GuiGetFocusOwner() == tabTarget && VisibleInResults(tabTarget),
                    "keyboard focus follows the event toggle into the revealed option at " + size);
                toggle.GrabFocus();
                KeyPress(Key.Enter);
                await Frames();
                toggle = Named<Button>("NodeSection_occurrence");
                check(Choice("occurrence-first-new") == null && VisibleInResults(toggle) && Results().ScrollVertical > 0 &&
                    viewport.GuiGetFocusOwner() == toggle && HorizontalOffsets() == originalOffsets,
                    "keyboard collapse retains the event toggle and the scrolled lists at " + size);

                var premise = Named<Button>("PremisesExpansion");
                Results().EnsureControlVisible(premise);
                await Frames();
                Click(premise);
                await Frames();
                premise = Named<Button>("PremisesExpansion");
                check(Choice("premise-first") is { } firstPremise && VisibleInResults(firstPremise) && VisibleInResults(premise) &&
                    Results().ScrollVertical > 0 && HorizontalOffsets() == originalOffsets,
                    "clicking the premise foldout at the bottom immediately exposes its input at " + size);

                Click(premise);
                view.ShowNode(new("other-node", "Other node", "", [], [], []), anchor, bounds);
                await Frames();
                check(view.HoverNodeId == "other-node" && Results().ScrollVertical == 0 &&
                    Results().ScrollHorizontal == 0 && edits == 0,
                    "a different node ignores queued foldout restoration and no foldout authors a choice at " + size);
                view.CloseHover();
            }
        }
        finally
        {
            viewport.QueueFree();
            await Frames();
        }
    }
}
