using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

public sealed record CustomRunModifier(string Id, string? Character = null);

// Absence of this object represents ordinary play. A custom Standard lobby can have no modifiers.
public sealed record CustomRunSearchConfig(string BaseMode, CustomRunModifier[] Modifiers)
{
    internal bool ChangesRules => Modifiers.Length > 0 || !string.Equals(BaseMode, "Standard", StringComparison.OrdinalIgnoreCase);
    // Neow switches to the modifier menu only when at least one is active.
    // Dread alone keeps the real opening choices and their continuations.
    internal bool ReplacesNeow => Modifiers.Length > 0;
    public bool Has(string id) => Modifiers.Any(modifier => modifier.Id == id);
    internal bool PausesCombatRewardFilters => Has("BIG_GAME_HUNTER");
    internal static bool ClearsDeck(string id) => id is "DRAFT" or "SEALED_DECK" or "INSANITY";
    internal bool ClearsStarterDeck => Modifiers.Any(m => ClearsDeck(m.Id));
    internal bool AllowsBagRelic(ModelKey key) => key.Entry switch
    {
        "JUZU_BRACELET" => !Has("DEADLY_EVENTS"),
        "PANDORAS_BOX" => !ClearsStarterDeck,
        _ => true
    };

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(BaseMode) || Modifiers is null ||
            Modifiers.Any(m => m is null || string.IsNullOrWhiteSpace(m.Id) ||
                (m.Id == "CHARACTER_CARDS" && string.IsNullOrWhiteSpace(m.Character))) ||
            Modifiers.Distinct().Count() != Modifiers.Length ||
            Modifiers.Count(m => m.Id is "DRAFT" or "SEALED_DECK" or "INSANITY") > 1)
            throw new ArgumentException("CustomRun.InvalidConfiguration");
    }
}

public sealed record CombatRelicRewardSequence(int Count, CombatRewardSequenceOrderMode OrderMode, ModelKey?[] Slots);
