using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.World;

/// <summary>
/// User-declared assumptions for Ancient option predicates that are simple,
/// binary, and not yet derivable from the immutable route-state snapshot.
/// These values affect only option-pool construction; they never mutate game state.
/// All enabled is the broad/default preset inherited from the validated g10ab5 selector.
/// </summary>
public sealed record AncientOptionConditionProfile(
    bool TezcataraHasBasicStrike,
    bool NonupeipeSwiftEnchantableAtLeast4,
    bool TanxInstinctEnchantableAtLeast3,
    bool PaelGoopyDefendCardsAtLeast3 = true,
    bool PaelAllowLegionNoEventPet = true,
    bool PaelRemovableCardsAtLeast5 = true,
    bool OrobasArchaicToothConditionMet = true,
    bool OrobasTouchOfOrobasConditionMet = true,
    bool DarvAllowPandorasBoxRelicSet = true)
{
    private sealed record OptionPremise(string Ancient, ModelKey Key,
        Func<AncientOptionConditionProfile, bool> Read,
        Func<AncientOptionConditionProfile, bool, AncientOptionConditionProfile> Set);

    private static readonly OptionPremise[] Premises =
    [
        new("PAEL", Relic("PAELS_CLAW"), p => p.PaelGoopyDefendCardsAtLeast3,
            (p, value) => p with { PaelGoopyDefendCardsAtLeast3 = value }),
        new("PAEL", Relic("PAELS_LEGION"), p => p.PaelAllowLegionNoEventPet,
            (p, value) => p with { PaelAllowLegionNoEventPet = value }),
        new("PAEL", Relic("PAELS_TOOTH"), p => p.PaelRemovableCardsAtLeast5,
            (p, value) => p with { PaelRemovableCardsAtLeast5 = value }),
        new("OROBAS", Relic("ARCHAIC_TOOTH"), p => p.OrobasArchaicToothConditionMet,
            (p, value) => p with { OrobasArchaicToothConditionMet = value }),
        new("OROBAS", Relic("TOUCH_OF_OROBAS"), p => p.OrobasTouchOfOrobasConditionMet,
            (p, value) => p with { OrobasTouchOfOrobasConditionMet = value }),
        new("TEZCATARA", Relic("NUTRITIOUS_SOUP"), p => p.TezcataraHasBasicStrike,
            (p, value) => p with { TezcataraHasBasicStrike = value }),
        new("NONUPEIPE", Relic("BEAUTIFUL_BRACELET"), p => p.NonupeipeSwiftEnchantableAtLeast4,
            (p, value) => p with { NonupeipeSwiftEnchantableAtLeast4 = value }),
        new("TANX", Relic("TRI_BOOMERANG"), p => p.TanxInstinctEnchantableAtLeast3,
            (p, value) => p with { TanxInstinctEnchantableAtLeast3 = value }),
        new("DARV", Relic("PANDORAS_BOX"), p => p.DarvAllowPandorasBoxRelicSet,
            (p, value) => p with { DarvAllowPandorasBoxRelicSet = value })
    ];

    private static readonly IReadOnlyDictionary<ModelKey, OptionPremise> ByKey = Premises.ToDictionary(p => p.Key);

    public static IReadOnlyList<ModelKey> AuthoredOptionKeys { get; } =
        Array.AsReadOnly(Premises.Where(p => p.Key.Entry != "PANDORAS_BOX").Select(p => p.Key).ToArray());
    // Only arrival-state assumptions have alternate menus. Pandora is fixed by the run.
    private static readonly ILookup<string, ModelKey> ByAncient =
        AuthoredOptionKeys.ToLookup(key => ByKey[key].Ancient, StringComparer.Ordinal);
    internal static IEnumerable<ModelKey> OptionsForAncient(ModelKey ancient) => ByAncient[ancient.Entry];

    // Vanilla trading excludes starter relics. Keep a previously disabled Touch
    // visible so a saved assumption can be inspected and restored.
    internal bool ShowArrivalOption(ModelKey key, bool vanilla) =>
        key.Entry != "TOUCH_OF_OROBAS" || !vanilla || !OrobasTouchOfOrobasConditionMet;

    public static AncientOptionConditionProfile BroadDefault { get; } = new(
        TezcataraHasBasicStrike: true,
        NonupeipeSwiftEnchantableAtLeast4: true,
        TanxInstinctEnchantableAtLeast3: true,
        PaelGoopyDefendCardsAtLeast3: true,
        PaelAllowLegionNoEventPet: true,
        PaelRemovableCardsAtLeast5: true,
        OrobasArchaicToothConditionMet: true,
        OrobasTouchOfOrobasConditionMet: true,
        DarvAllowPandorasBoxRelicSet: true);

    public bool IsBroadDefault => Premises.All(p => p.Read(this));

    public bool TryGetOptionEligibility(ModelKey option, out bool eligible)
    {
        if (ByKey.TryGetValue(option, out var premise))
        {
            eligible = premise.Read(this);
            return true;
        }
        eligible = true;
        return false;
    }

    public AncientOptionConditionProfile WithOptionEligibility(ModelKey option, bool eligible) =>
        ByKey.TryGetValue(option, out var premise) ? premise.Set(this, eligible) : this;

    public string Fingerprint => string.Join(
        ":",
        TezcataraHasBasicStrike ? "1" : "0",
        NonupeipeSwiftEnchantableAtLeast4 ? "1" : "0",
        TanxInstinctEnchantableAtLeast3 ? "1" : "0",
        PaelGoopyDefendCardsAtLeast3 ? "1" : "0",
        PaelAllowLegionNoEventPet ? "1" : "0",
        PaelRemovableCardsAtLeast5 ? "1" : "0",
        OrobasArchaicToothConditionMet ? "1" : "0",
        OrobasTouchOfOrobasConditionMet ? "1" : "0",
        DarvAllowPandorasBoxRelicSet ? "1" : "0");

    private static ModelKey Relic(string entry) => new(BaseGameModelKeys.Categories.Relic, entry);
}
