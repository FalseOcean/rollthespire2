using System.Text.Json;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private EditorInputs _editorInputs;
    private string? _boundEditorFreshness;

    // Main-thread transaction-local input sharing. There is only one retained solo
    // request and one table request, discarded when observed content/progress changes.
    private sealed class EditorInputs(SearchWorkspace store)
    {
        private int _depth;
        private string _freshness = "", _soloKey = "", _partyKey = "";
        private EditorRefreshContext? _solo;
        private OrderedPartyAuthority? _party;
        private SerializableUnlockState _unlocks = null!;
        private IReadOnlyList<CharacterStartingDeckSnapshot>? _startingDecks;
        private PreparedInputs? _prepared;
        private OrdinarySearchData? _ordinary;
        private sealed record PreparedInputs(EditorEnvironmentObservedInputs Input, string Freshness,
            RuntimeContextAuthoritySnapshot? Solo, ModelKey Character, int Ascension);
        internal string Freshness => _freshness;
        internal int AuthorityCaptures { get; private set; }
        internal int Observations { get; private set; }

        internal void AdoptPreparedInputs(EditorEnvironmentObservedInputs input, string freshness,
            RuntimeContextAuthoritySnapshot? solo, ModelKey character, int ascension)
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (_depth != 0) throw new InvalidOperationException("EditorPreparedInputsInsideObservation");
            _prepared = new(input, freshness, solo, character, ascension);
        }

        internal IDisposable Observe(ModRuntimeSnapshot runtime)
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (_depth++ > 0) return new Observation(this);
            try
            {
                _ordinary = null;
                if (store.SearchEnvironment == SeedSearchEnvironment.Ordinary &&
                    !OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out _ordinary))
                {
                    _prepared = null; _solo = null; _party = null;
                    _freshness = "ordinary/unavailable/" + runtime.Detection.NormalizedVersion;
                    _startingDecks = null;
                    return new Observation(this);
                }
                if (_ordinary is not null)
                {
                    _prepared = null;
                    string ordinaryKey = "ordinary/" + runtime.Detection.NormalizedVersion;
                    if (_freshness != ordinaryKey)
                    {
                        _unlocks = _ordinary.FullUnlocks();
                        _startingDecks = _ordinary.StartingDecks;
                        _freshness = ordinaryKey;
                        _solo = null;
                        _party = null;
                        _soloKey = _partyKey = "";
                    }
                    Observations++;
                    return new Observation(this);
                }
                // No runtime catalog mutation revision exists. The entry boundary
                // refreshes global content; progress/account and every starting deck
                // are observed here, never guessed from the selected character alone.
                // The entry owner may pass a fully reobserved same-turn receipt once.
                // Nested restore/bindings share it; every later outer transaction
                // returns to fresh native reads through the same capture consumer.
                var prepared = _prepared; _prepared = null;
                var input = prepared?.Input ?? EditorEnvironmentObservation.Capture();
                _unlocks = input.Unlocks;
                _startingDecks = input.StartingDecks;
                string freshness = prepared?.Freshness ?? input.Freshness(runtime, RuntimeAuthorityEnvironment.Current.Authority);
                if (_freshness != freshness)
                {
                    _freshness = freshness; _solo = null; _party = null;
                    _soloKey = _partyKey = "";
                }
                if (prepared?.Solo is { } solo)
                {
                    string key = $"{_freshness}/{prepared.Character}/{prepared.Ascension}/1/0";
                    // Authority keeps CaptureRuntimeReadOnly's CurrentAccount evidence;
                    // this handoff changes ownership, not support provenance.
                    _solo = new(key, _unlocks, solo); _soloKey = key; AuthorityCaptures++;
                }
                Observations++;
            }
            catch { _depth--; throw; }
            return new Observation(this);
        }

        internal EditorRefreshContext Solo(ModRuntimeSnapshot runtime, ModelKey character, int ascension, bool fullUnlocks,
            SerializableUnlockState? soloLobbyUnlocks = null)
        {
            RequireEnvironment();
            string key = $"{_freshness}/{character}/{ascension}/1/0" + (soloLobbyUnlocks is not null
                ? "/lobby/" + JsonSerializer.Serialize(soloLobbyUnlocks) : fullUnlocks ? "/full" : "");
            if (_solo is null || key != _soloKey)
            {
                var unlocks = _ordinary is not null ? null : soloLobbyUnlocks is not null ? UnlockState.FromSerializable(soloLobbyUnlocks) :
                    fullUnlocks ? UnlockState.all : null;
                var authority = _ordinary?.Solo(character, ascension) ?? RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(runtime.Profile,
                    ProfileSeedGenerator.CreateProbeSeed(runtime.Profile), CharacterIdentity.FromKey(character),
                    ascension, runtime.Detection.DisplayVersion, predictionGameMode: WorldGameMode.Singleplayer,
                    predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest, explicitUnlockState: unlocks);
                _solo = new(key, _ordinary is null ? soloLobbyUnlocks ?? unlocks?.ToSerializable() ?? _unlocks : _unlocks, authority)
                    { OrdinaryData = _ordinary };
                _soloKey = key; AuthorityCaptures++;
            }
            return _solo;
        }

        internal int? StartingStrikeDefendCount(ModelKey character) => _startingDecks?
            .FirstOrDefault(deck => deck.CharacterKey == character)?.OrderedDeck
            .Count(card => card.IsBasic && (card.IsStrike || card.IsDefend) && card.CanRemove);

        internal OrderedPartyAuthority Party(ModRuntimeSnapshot runtime, IReadOnlyList<ModelKey> characters,
            IReadOnlyList<SerializableUnlockState> unlocks, int ascension, IReadOnlyList<string> sources)
        {
            RequireEnvironment();
            string key = JsonSerializer.Serialize(new { Freshness = _freshness, characters, unlocks, ascension, sources });
            if (_party is null || key != _partyKey)
            {
                _party = _ordinary?.Party(characters, ascension) ?? PartyRuntimeAuthorityCapture.Capture(runtime.Profile,
                    ProfileSeedGenerator.CreateProbeSeed(runtime.Profile), characters, unlocks,
                    ascension, runtime.Detection.NormalizedVersion, sources);
                _partyKey = key; AuthorityCaptures += characters.Count;
            }
            return _party;
        }

        private void RequireEnvironment()
        {
            if (_ordinary is null && store.SearchEnvironment == SeedSearchEnvironment.Ordinary)
                throw new InvalidOperationException("query.environment.ordinary_data_unavailable");
        }

        internal CompiledSearch Compile(WorkbenchSearchDraft draft, ModRuntimeSnapshot runtime)
        {
            if (draft.Environment != store.SearchEnvironment) return draft.Compile(runtime, out _);
            using var inputs = Observe(runtime);
            if (draft.Players.Count == 0)
                return draft.Compile(runtime, out _, Solo(runtime, draft.Character, draft.Ascension, draft.UseFullUnlocks, draft.SoloLobbyUnlocks).Authority);
            var party = Party(runtime, draft.Players.Select(p => p.Character).ToArray(),
                draft.Players.Select(p => p.RequireUnlocks()).ToArray(), draft.Ascension,
                draft.Players.Select(p => p.UnlockSource).ToArray());
            return draft.Compile(runtime, out _, party.Players[0], party);
        }

        private sealed class Observation(EditorInputs owner) : IDisposable
        {
            public void Dispose() => owner._depth--;
        }
    }

    private EditorRefreshContext? ActiveEditorContext() => EditorContextForSeat(_multiplayer ? _seat : 0);

    private EditorRefreshContext? EditorContextForSeat(int seat)
    {
        if (!_multiplayer) return _editorInputs.Solo(_runtime, _soloCharacter, _soloAscension, SoloFullUnlocks, _soloLobbyUnlocks);
        var party = EditorParty();
        return party is null ? null : new EditorRefreshContext(_persistence.SearchEnvironment + "/" + party.Fingerprint + "/" + seat,
            _lobbyUnlocks[seat]!, party.Players[seat])
            { OrdinaryData = SeedSearchEnvironmentInputs.Ordinary(_persistence.SearchEnvironment, _runtime) };
    }

    internal IDisposable ObserveEnvironmentInputs() => _editorInputs.Observe(_runtime);

    internal void AdoptPreparedInputs(EditorEnvironmentObservedInputs input, string freshness,
        RuntimeContextAuthoritySnapshot? solo, ModelKey character, int ascension) =>
        _editorInputs.AdoptPreparedInputs(input, freshness, solo, character, ascension);

    // Called after the main-menu content observation, including hot opens.
    internal void RefreshEnvironmentInputs()
    {
        if (OrdinarySearchUnavailable) return;
        using var observation = _editorInputs.Observe(_runtime);
        // An outer Open observation may already have advanced Freshness. Compare
        // against the editors' last successful binding, not that observation.
        if (_boundEditorFreshness != _editorInputs.Freshness)
        {
            int seat = ActiveProfileSeat;
            if (CompatibleSearch && _multiplayer && _readLobby is null && seat >= 0)
            {
                if (LobbyUnlockReadout.ReadLocalProfile(nameof(QueryWorkbenchFrame), seat) is { } progress)
                    _lobbyUnlocks[seat] = progress;
                else ReceiptText(_text.Get("query.context.local_read_failed"));
                UpdateSeatReadLabels();
            }
            InvalidateEnvironmentProbabilityPreview();
            RefreshEditorContexts();
        }
    }

    internal (int Observations, int AuthorityCaptures) EditorInputCounts =>
        (_editorInputs.Observations, _editorInputs.AuthorityCaptures);
}
