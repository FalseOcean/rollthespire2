using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Ui.Icons;

namespace RolltheSpire2.Ui.Controls.Pickers;

internal sealed partial class ObjectPickerPanel
{
    private const float FullCardTileWidth = 184, FullCardTileHeight = 258;
    private Control AddNativePickerCard(Button tile, ModelKey key)
        => AddNativeCard(tile, key, new(FullCardTileWidth, FullCardTileHeight), .55f);

    private static void IgnoreInput(Node node)
    {
        node.SetProcessInput(false); node.SetProcessUnhandledInput(false);
        node.SetProcessUnhandledKeyInput(false);
        if (node is Control control) { control.MouseFilter = MouseFilterEnum.Ignore; control.FocusMode = FocusModeEnum.None; }
        foreach (var child in node.GetChildren()) IgnoreInput(child);
    }

    private Control AddNativeCard(Control tile, ModelKey key, Vector2 size, float scale)
    {
        // Center the native frame (-150,-211)..(150,211), not the protruding cost gem.
        var crop = new Control
        {
            Size = size,
            MouseFilter = MouseFilterEnum.Ignore
        };
        tile.AddChild(crop);
        NCard? card = null;
        void ShowIdentity(Exception? error = null)
        {
            if (error != null)
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(error, "PickerCardVisualUnavailable",
                    nameof(ObjectPickerPanel), key.Serialized, "issues.capture_failed",
                    Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning);
            if (card != null && GodotObject.IsInstanceValid(card))
            {
                card.Hide();
                card.QueueFree();
            }
            // A captured identity can outlive its artwork or its registration.
            // Keep this tile searchable and selectable without guessing a donor.
            string name = NameOf(key);
            var label = _p.Label(name == key.Serialized ? name : name + "\n" + key.Serialized, 16);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.MouseFilter = MouseFilterEnum.Ignore;
            label.ClipText = true;
            label.Position = new(8, 8);
            label.Size = size - new Vector2(16, 16);
            crop.AddChild(label);
        }
        try
        {
            var original = ModelDb.GetByIdOrNull<CardModel>(new ModelId(key.Category, key.Entry));
            if (original is null || original.Id.Category != key.Category || original.Id.Entry != key.Entry)
            {
                ShowIdentity();
                return crop;
            }
            var model = original.ToMutable();
            NativeCardPortraits.BindDisplayModel(model);
            // Detached scene and model. No live holder, combat pool or discovery.
            card = PreloadManager.Cache.GetScene("res://scenes/cards/card.tscn").Instantiate<NCard>();
            card.Model = model;
            card.Position = size / 2;
            card.Scale = Vector2.One * scale;
            card.Ready += () =>
            {
                try
                {
                    card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
                    card.GetNode<Control>("%Highlight").Hide();
                    IgnoreInput(card);
                }
                catch (Exception ex) { ShowIdentity(ex); }
            };
            crop.AddChild(card);
        }
        catch (Exception ex) { ShowIdentity(ex); }
        return crop;
    }
}
