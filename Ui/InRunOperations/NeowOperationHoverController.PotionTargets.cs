using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Potions;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

internal sealed partial class NeowOperationHoverController
{
    // Native aiming starts after the bottle has lost focus. The manager emits
    // these signals only after accepting a target, for both mouse and controller.
    internal static void ObservePotionTargets(NPotionContainer belt)
    {
        for (Node? parent = belt.GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent is not NGlobalUi ui) continue;
            if (ui.IsNodeReady()) Bind(ui.TargetManager);
            else ui.Ready += () => Bind(ui.TargetManager);
            break;
        }

        void Bind(NTargetManager manager)
        {
            if (!IsInstanceValid(belt) || !belt.IsInsideTree() || !IsInstanceValid(manager)) return;
            void Hovered(Node node)
            {
                try
                {
                    if (InRunFeaturePreferences.OperationPredictionEnabled &&
                        OperationSurfaceHoverCapture.AimingHolder(manager) is { } holder)
                        Activate(holder, ModRuntime.Snapshot.Detection.NormalizedVersion);
                }
                catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=potionAim", error); }
            }
            void Ended()
            {
                try
                {
                    if (_active is { _owner: NPotionHolder holder, _request.PotionSource.Aim: not null } &&
                        IsInstanceValid(_active) && IsInstanceValid(holder) && belt.IsAncestorOf(holder))
                        _active.Clear();
                }
                catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=potionAimEnd", error); }
            }
            manager.CreatureHovered += Hovered;
            manager.NodeHovered += Hovered;
            manager.TargetingEnded += Ended;
            belt.TreeExiting += () =>
            {
                if (!IsInstanceValid(manager)) return;
                manager.CreatureHovered -= Hovered;
                manager.NodeHovered -= Hovered;
                manager.TargetingEnded -= Ended;
            };
        }
    }
}
