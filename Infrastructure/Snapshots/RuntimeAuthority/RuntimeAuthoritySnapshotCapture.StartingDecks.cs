using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;

internal sealed record CharacterStartingDeckSnapshot(
    ModelKey CharacterKey,
    IReadOnlyList<NeowEffectCardSnapshot> OrderedDeck)
{
    // Sparse by design. The six verified ordinary headers predate these
    // fields and have no starters with a modeled normal combat reward effect.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ModelKey>? StartingRewardRelics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StartingRelicsUnavailable { get; init; }

    internal CharacterStartingDeckSnapshot WithStartingRelics(IReadOnlyList<ModelKey>? keys)
    {
        if (keys is null || keys.Any(key => !key.IsValid || key.Category != BaseGameModelKeys.Categories.Relic))
            return this with { StartingRelicsUnavailable = true, StartingRewardRelics = null };
        var rewards = keys.Where(StartingCombatRewardRules.Applies).ToArray();
        return this with { StartingRelicsUnavailable = false, StartingRewardRelics = rewards.Length > 0 ? rewards : null };
    }
}

internal static partial class RuntimeAuthoritySnapshotCapture
{
    // Environment-only evidence: extending the persisted environment identity must
    // not silently change schema 1's verified vanilla compatibility fingerprint.
    internal static IReadOnlyList<CharacterStartingDeckSnapshot>? CaptureCharacterStartingDecks()
    {
        using var observation = new CharacterStartingDeckObservation();
        while (observation.MoveNext()) { }
        return observation.Result;
    }

    internal static IReadOnlyList<CharacterStartingDeckSnapshot>? CaptureCharacterStartingDecks(Type modelDb)
    {
        using var observation = new CharacterStartingDeckObservation(modelDb);
        while (observation.MoveNext()) { }
        return observation.Result;
    }

    // Each step reads at most one character definition list or one card's metadata.
    // The synchronous and sliced consumers deliberately use the same conversion.
    internal sealed class CharacterStartingDeckObservation(Type? modelDb = null) : IDisposable
    {
        private IReadOnlyList<object>? _characters;
        private readonly List<CharacterStartingDeckSnapshot> _output = [];
        private readonly HashSet<ModelKey> _seen = new(ModelKeyComparer.Instance);
        private List<NeowEffectCardSnapshot> _deck = [];
        private IEnumerator? _cards;
        private ModelKey _key;
        private int _character;
        private bool _completed;
        internal IReadOnlyList<CharacterStartingDeckSnapshot>? Result { get; private set; }

        internal bool MoveNext()
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (_completed) return false;
            try
            {
                if (_characters is null)
                {
                    if (modelDb is null)
                    {
                        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(candidate =>
                            string.Equals(candidate.GetName().Name, "sts2", StringComparison.OrdinalIgnoreCase));
                        modelDb = assembly is null ? null : FindType(assembly, "MegaCrit.Sts2.Core.Models.ModelDb", "ModelDb");
                    }
                    if (modelDb is null || !TryReadStaticEnumerable(modelDb, "AllCharacters", out var characters))
                        return Fail();
                    _characters = characters;
                    return true;
                }
                if (_cards is not null)
                {
                    if (!_cards.MoveNext())
                    {
                        if (_deck.Count == 0) return Fail();
                        (_cards as IDisposable)?.Dispose(); _cards = null;
                        var starters = ReadStartingRelics(_characters[_character - 1]);
                        _output.Add(new CharacterStartingDeckSnapshot(_key, _deck.ToArray()).WithStartingRelics(starters));
                        return true;
                    }
                    if (_cards.Current is not { } card) return Fail();
                    var converted = ReflectionNeowEffectSnapshotAdapter.ConvertCardModel(
                        card, _deck.Count, "character", $"starter:{_key.Entry}:{_deck.Count}");
                    if (converted is null) return Fail();
                    _deck.Add(converted);
                    return true;
                }
                if (_character == _characters.Count)
                { Result = _output.ToArray(); _completed = true; return false; }
                object character = _characters[_character++];
                if (!TryModelKey(character, out _key) || !_seen.Add(_key) ||
                    character.GetType().GetProperty("StartingDeck", PublicInstance)?.GetValue(character) is not IEnumerable source)
                    return Fail();
                _deck = []; _cards = source.GetEnumerator();
                return true;
            }
            catch
            {
                // Missing deck evidence makes identity unavailable; it must never
                // turn a partial capture into a comparable environment.
                return Fail();
            }
        }

        private bool Fail()
        {
            _completed = true; Result = null;
            try { (_cards as IDisposable)?.Dispose(); } catch { }
            _cards = null;
            return false;
        }

        public void Dispose()
        {
            _completed = true;
            (_cards as IDisposable)?.Dispose(); _cards = null;
        }
    }

    // Only the game's unpatched definition getter is trusted. An extension
    // may expose an already materialized auto-property; read its instance
    // storage directly. Never invoke an external getter, iterator or relic hook.
    private static IReadOnlyList<ModelKey>? ReadStartingRelics(object character)
    {
        try
        {
            var property = character.GetType().GetProperty(nameof(CharacterModel.StartingRelics), PublicInstance);
            if (property?.GetMethod is not { DeclaringType: { } owner } getter ||
                Harmony.GetPatchInfo(getter) is { Owners.Count: > 0 }) return null;
            if (character is CharacterModel && getter.GetBaseDefinition().DeclaringType != typeof(CharacterModel))
                return null;
            object? values;
            if (owner.Assembly == typeof(CharacterModel).Assembly && character is CharacterModel native)
                values = native.StartingRelics;
            else
            {
                if (!getter.IsDefined(typeof(CompilerGeneratedAttribute), false)) return null;
                var field = owner.GetField("<StartingRelics>k__BackingField",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                values = field?.GetValue(character);
            }

            if (values is ModelKey[] keys) return keys;
            if (values is not IReadOnlyList<RelicModel> list ||
                values is not RelicModel[] && values.GetType() != typeof(List<RelicModel>) &&
                values.GetType().Assembly != typeof(CharacterModel).Assembly) return null;
            var copied = new ModelKey[list.Count];
            for (int i = 0; i < copied.Length; i++)
            {
                var id = list[i].Id;
                copied[i] = new(id.Category, id.Entry);
            }
            return copied;
        }
        catch (Exception ex)
        {
            Diagnostics.RuntimeIssueLedger.Current.Record(ex, "StartingRelicObservationFailed",
                nameof(RuntimeAuthoritySnapshotCapture), "EnvironmentCapture", "issues.capture_failed");
            return null;
        }
    }
}
