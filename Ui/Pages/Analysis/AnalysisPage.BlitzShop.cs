using Godot;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private Label? _blitzShopPreview;

    private void AddBlitzShopPreview(Node parent)
    {
        if (_liveRunPremises?.GameMode != "Blitz") return;
        _blitzShopPreview = WNote("");
        _blitzShopPreview.Name = "BlitzShopPreview";
        parent.AddChild(_blitzShopPreview);
        RefreshBlitzShopPreview();
    }

    private void RefreshBlitzShopPreview()
    {
        if (_wbPage != 3 || _blitzShopPreview is not { } label || !GodotObject.IsInstanceValid(label) ||
            label.IsQueuedForDeletion()) return;
        label.Visible = _liveRunPremises?.GameMode == "Blitz";
        if (!label.Visible) return;
        var preview = ObservePreview("BlitzShop", () =>
        {
            if (_liveShopRun is not { } run || LastRequest is not { } request ||
                run.Rng.StringSeed != request.OriginalSeed || run.Players.Count != request.PlayersCount ||
                run.Players.ElementAtOrDefault(request.PlayerSlotIndex)?.Character.Id.Entry != request.Authority.Character.CharacterKey.Entry)
                return null;
            return BlitzMerchantPreview.Read(run, request.PlayerSlotIndex);
        });
        string text = preview switch
        {
            null => Text("predictor.shop_blitz.unavailable"),
            { Act: null } => Text("predictor.shop_blitz.finished"),
            _ => _uiText!.Format("predictor.shop_blitz.next", preview.Act.Value, BlitzServiceNames(preview))
        };
        if (label.Text != text) label.Text = text;
    }

    private string BlitzServiceNames(BlitzMerchantPreview preview)
    {
        var names = preview.Services.Select(name => name ?? Text("predictor.shop_blitz.no_enchantment"));
        if (preview.UnverifiedEnchantment) names = names.Append(Text("predictor.shop_blitz.unknown_enchantment"));
        return string.Join(" · ", names);
    }
}
