using RolltheSpire2.Compatibility;
using Godot;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private Button? _favoriteSeed;
    private Label? _favoriteReceipt;
    private Action? _favoriteSeedRequested;
    private bool _capturedRunParty;
    internal event Action? FavoriteSeedRequested
    {
        add { _favoriteSeedRequested += value; RefreshFavoriteSeed(); }
        remove { _favoriteSeedRequested -= value; RefreshFavoriteSeed(); }
    }
    internal bool CanFavoriteVisibleSeed => !_capturedRunParty && _wbHasResult && _requestBar.HasValidVisibleSeed && LastFacts is not null &&
        ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, CurrentDraft.RawSeed, out var canonical, out _) && LastFacts.CanonicalSeed == canonical;

    private void BuildFavoriteSeed(Control rail)
    {
        _favoriteSeed = _palette.Button(""); _favoriteSeed.Name = "FavoritePredictionSeed";
        _favoriteSeed.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _favoriteSeed.Pressed += () => { if (CanFavoriteVisibleSeed) _favoriteSeedRequested?.Invoke(); };
        rail.AddChild(_favoriteSeed);
        _favoriteReceipt = WLabel(""); _favoriteReceipt.Visible = false; rail.AddChild(_favoriteReceipt);
        RefreshFavoriteSeed();
    }

    private void RefreshFavoriteSeed()
    {
        if (_favoriteSeed is null) return;
        _favoriteSeed.Visible = !_capturedRunParty && _favoriteSeedRequested is not null;
        _favoriteSeed.Text = Text(!HasDreadWorld && _liveRunPremises?.IsStandardReference == true
            ? "predictor.live.favorite_reference" : "predictor.favorite_seed");
        _favoriteSeed.Disabled = !CanFavoriteVisibleSeed;
    }

    internal void ShowLibraryReceipt(string message)
    {
        if (_favoriteReceipt is not null) { _favoriteReceipt.Text = message; _favoriteReceipt.Visible = message.Length > 0; }
    }
}
