using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckBonesTransformSources(Node root, string output, ModRuntimeSnapshot runtime)
    {
        runtime = runtime with { Detection = new("0.114.0", "0.114.0", "beta", "BonesSources", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        var text = JsonUiTextProvider.CreateUi13("en");
        var names = RuntimeGameContentNameResolver.Create("en");
        var bones = BaseGameModelKeys.Relics.NeowsBones;
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var target = new ModelKey("CARD", "OFFERING");
        const string neowId = "N.BonesLeafyAnyCompanion", eventId = "E.MORPHIC_GROVE";
        string path = Path.Combine(output, "bones-transform-workspace");
        Control host = null!;
        QueryWorkbenchFrame frame = null!;
        void Open()
        {
            host = new Control { Size = new Vector2(1600, 900) };
            root.AddChild(host);
            frame = new QueryWorkbenchFrame(runtime, new SearchWorkspace(path, false)) { Size = host.Size };
            host.AddChild(frame);
            frame.AttachOverlay(host);
            frame.Refresh("en", text);
        }
        Button ButtonNamed(string name) => host.FindChildren(name, "Button", true, false).OfType<Button>()
            .SingleOrDefault(b => b.IsVisibleInTree()) ?? throw new InvalidDataException("Missing visible " + name);
        void Press(Button button)
        {
            if (!button.IsVisibleInTree() || button.Disabled) throw new InvalidDataException("Unavailable button " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        async Task Settle()
        {
            for (int i = 0; i < 3; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        void AssertRequest(WorkbenchSearchDraft draft)
        {
            var q = draft.Query;
            if (q.OpeningRoute?.RouteRelicKey != bones || q.OpeningRouteRelicRequirement is not { OrderMode: BonesRouteOrderMode.AnyOrder } pair ||
                pair.ParentRouteRelicKey != bones ||
                !pair.RequiredRelicKeys.SequenceEqual([leafy]) ||
                !q.EventSequenceConstraints.Any(e => e.Keys.Any.Concat(e.Keys.All).Contains(new ModelKey("EVENT", "MORPHIC_GROVE"))) ||
                q.TransformationAggregate is not { Opening: TransformationOpening.BonesLeafyAnyCompanion,
                    PickupOrder: TransformationPickupOrder.Any, CompanionRelic: null, MorphicGrove: true,
                    Predicate: TransformationAggregatePredicate.ContainsMultiset } aggregate ||
                !aggregate.TargetMultiset.SequenceEqual([target]) || aggregate.SourceCounts().Count != 2 ||
                aggregate.SourceCounts().GetValueOrDefault(neowId) != 2 || aggregate.SourceCounts().GetValueOrDefault(eventId) != 2)
                throw new InvalidDataException("Editor or disk did not retain the event, original partner freedom, both sources and named target");
        }
        Open();
        try
        {
            // Only supply the starting player configuration. Author every condition through the visible controls.
            frame.RestoreDraft(frame.CaptureDraft() with { Character = BaseGameModelKeys.Characters.Ironclad, UseFullUnlocks = true });
            frame.Refresh("en", text);
            Press(ButtonNamed("SearchCategory_neow"));
            await Settle();
            var sources = frame.FindChild("NeowSources", true, false);
            string bonesName = names.Resolve(bones, GameContentKind.Relic);
            Press(sources.FindChildren("*", "Button", true, false).OfType<Button>().Single(b =>
                b.GetChildren().OfType<Label>().Any(label => label.Text == bonesName)));
            await Settle();
            sources = frame.FindChild("NeowSources", true, false);
            Press(sources.FindChildren("*", "Button", true, false).OfType<Button>().Single(b =>
                b.AccessibilityName == names.Resolve(leafy, GameContentKind.Relic)));
            Press(ButtonNamed("SearchCategory_events"));
            await Settle();
            Press(ButtonNamed("EventQueueChoose"));
            for (int act = 1; act <= 3; act++)
            {
                var actPicker = (OptionButton)host.FindChild("EventPickerAct", true, false);
                actPicker.Select(act - 1);
                actPicker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)(act - 1));
                await Settle();
                if (host.FindChild("EventChoice_MORPHIC_GROVE", true, false) is Button choice && choice.IsVisibleInTree())
                { Press(choice); break; }
            }
            Press(ButtonNamed("SearchCategory_transform"));
            await Settle();
            string Toggle(string id) => "TransformationSourceToggle_" + id.Replace('.', '_');
            Press(ButtonNamed(Toggle(neowId)));
            Press(ButtonNamed(Toggle(eventId)));
            Press(ButtonNamed("TransformationObjective1"));
            var slot = frame.FindChild("TransformationAddTarget", true, false);
            Press(slot.GetChildren().OfType<Button>().First());
            var picker = host.FindChild("WorkbenchObjectPicker", true, false);
            Press(picker.FindChildren("*", "Button", true, false).OfType<Button>().Single(b =>
                b.AccessibilityName == names.Resolve(target, GameContentKind.Card)));
            AssertRequest(frame.CaptureDraft());
            frame.CloseSearch();
            host.Free();
            AssertRequest(new SearchWorkspace(path, false).LoadWorkbench() ?? throw new InvalidDataException("Draft was not saved"));

            Open();
            Press(ButtonNamed("SearchCategory_transform"));
            await Settle();
            AssertRequest(frame.CaptureDraft());
            if (!ButtonNamed(Toggle(neowId)).ButtonPressed || !ButtonNamed(Toggle(eventId)).ButtonPressed)
                throw new InvalidDataException("Reopened editor does not show both selected sources");
            Console.WriteLine("BONES_TRANSFORM_SOURCES_PASS opening=NEOWS_BONES required=LEAFY_POULTICE companion=any order=any " +
                "event=MORPHIC_GROVE neowSlots=2 eventSlots=2 target=OFFERING disk=true reopened=true");
        }
        finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
    }
}
