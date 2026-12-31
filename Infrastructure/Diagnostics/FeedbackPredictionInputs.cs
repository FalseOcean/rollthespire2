using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Infrastructure.Diagnostics;

// All references belong to the attempted request. Encoding can run after the editor,
// the runtime environment or the visible seat has changed.
internal sealed record FeedbackPredictionInputs(string Source, string CorrelationId, object Request,
    RuntimeContextAuthoritySnapshot Authority, OrderedPartyAuthority? Party, RuntimeAuthoritySnapshot Environment,
    string? EmbeddedGameAssemblySha256 = null)
{
    private sealed record MissingField(string Field, string Reason);
    private static readonly JsonSerializerOptions Json = CreateOptions();
    private readonly DateTimeOffset _recordedUtc = DateTimeOffset.UtcNow;

    internal byte[] Encode()
    {
        var missing = new List<MissingField>();
        JsonElement? Part(string field, object? value, string unavailable)
        {
            if (value is null)
            {
                missing.Add(new(field, unavailable));
                return null;
            }
            try { return JsonSerializer.SerializeToElement(value, Json); }
            catch (Exception ex)
            {
                RuntimeIssueLedger.Current.Record(ex, "FeedbackInputEncodingFailed", nameof(FeedbackPredictionInputs),
                    field, "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning, correlationId: CorrelationId);
                missing.Add(new(field, ex.ToString()));
                return null;
            }
        }

        // Ordinary mode reads a versioned embedded catalog, not the live
        // modded one. No native capture was performed for these inputs.
        bool embedded = EmbeddedGameAssemblySha256 is not null;
        PredictionInputObservations.Environments.TryGetValue(Environment, out var runtime);
        var environment = embedded ? null : Part("RuntimeObserved", runtime?.FeedbackSource, "RawEnvironmentNotRetained");
        var derivedEnvironment = Part("RuntimeAuthority", Environment, "EnvironmentNotObserved");
        if (!Environment.Fingerprint.Complete)
            missing.Add(new("RuntimeAuthority.Fingerprint", Environment.Fingerprint.EvidenceCode));
        var roster = Party?.Players ?? [Authority];
        var seats = roster.Select(player =>
        {
            int slot = player.PlayerSlotIndex;
            string field = $"Seats[{slot}]";
            PredictionInputObservations.Contexts.TryGetValue(player.CaptureOrigin, out var raw);
            var observed = embedded ? null : Part(field + ".Observed", raw, "RawSeatObservationNotRetained");
            if (!embedded && raw is not null)
            {
                ReportEffectGaps(raw.Effect, field + ".Observed.Effect", missing);
                ReportWorldGaps(raw.World, field + ".Observed.World", missing);
                if (raw.VanillaNeowCatalogExact != true && raw.CapturedNeowOffers is null)
                    missing.Add(new(field + ".Observed.CapturedNeowOffers", raw.NeowCatalogEvidence ?? "NeowCatalogNotObserved"));
            }
            if (!player.SupportEvidence.Unlock.Complete)
                missing.Add(new(field + ".Unlock", player.SupportEvidence.Unlock.CaptureEvidence));
            if (player.EffectAuthority is null)
                missing.Add(new(field + ".Derived.EffectAuthority", "EffectAuthorityNotObserved"));
            if (player.WorldAuthority is null)
                missing.Add(new(field + ".Derived.WorldAuthority", "WorldAuthorityNotObserved"));
            return new { Slot = slot, Character = player.Character.CharacterKey,
                UnlockSource = Party?.UnlockSources[slot] ?? player.SupportEvidence.Unlock.Source.ToString(),
                UnlockProvenance = Party?.UnlockProvenance[slot], Observed = observed,
                Derived = Part(field + ".Derived", player, "SeatAuthorityNotObserved") };
        }).ToArray();
        object? shared = null;
        if (Party is { } party)
        {
            PredictionInputObservations.Worlds.TryGetValue(party.World, out var union);
            shared = new { party.Fingerprint, Observed = embedded ? null : Part("SharedWorld.Observed", union, "PartyUnionObservationNotRetained"),
                Derived = Part("SharedWorld.Derived", party.World, "SharedWorldNotObserved") };
            if (!embedded && union is not null) ReportWorldGaps(union, "SharedWorld.Observed", missing);
        }
        else if (Authority.PlayersCount != 1)
            missing.Add(new("Seats", "OnlySelectedSeatAuthorityAvailable"));
        var request = Part("Request", Request, "RequestNotRecorded");
        return JsonSerializer.SerializeToUtf8Bytes(new { SchemaVersion = 1, Source, CorrelationId, RecordedUtc = _recordedUtc,
            InputSource = embedded ? "EmbeddedGameData" : "RuntimeCapture", EmbeddedGameAssemblySha256,
            Status = missing.Count == 0 ? "observed" : "partial", Request = request,
            RuntimeObserved = environment, RuntimeAuthority = derivedEnvironment, Seats = seats, SharedWorld = shared, Missing = missing }, Json);
    }

    private static void ReportEffectGaps(ReflectionNeowEffectSnapshotAdapter.EffectObservedInputs effect,
        string field, List<MissingField> missing)
    {
        if (effect.Failure is { } failure)
        {
            missing.Add(new(field, failure.DiagnosticSummary));
            return;
        }
        void Pool(string name, ReflectionNeowEffectSnapshotAdapter.PoolCapture pool)
        {
            if (pool.Items is null || !pool.Exact)
                missing.Add(new(field + "." + name, pool.Source));
        }
        Pool(nameof(effect.SelectedCards), effect.SelectedCards);
        Pool(nameof(effect.ColorlessCards), effect.ColorlessCards);
        Pool(nameof(effect.CurseCards), effect.CurseCards);
        Pool(nameof(effect.CharacterPotions), effect.CharacterPotions);
        Pool(nameof(effect.SharedPotions), effect.SharedPotions);
        Pool(nameof(effect.CharacterRelics), effect.CharacterRelics);
        Pool(nameof(effect.SharedRelics), effect.SharedRelics);
        if (effect.Deck is null || !effect.DeckExact) missing.Add(new(field + ".Deck", "StartingDeckCaptureIncomplete"));
        if (effect.KaleidoscopePoolIssue is { Length: > 0 } issue) missing.Add(new(field + ".KaleidoscopePools", issue));
        if (effect.OtherCharacterPools is null || !effect.OtherPoolsExact)
            missing.Add(new(field + ".OtherCharacterPools", "OtherCharacterPoolsCaptureIncomplete"));
    }

    private static void ReportWorldGaps(ReflectionNeowEffectSnapshotAdapter.WorldObservedInputs world,
        string field, List<MissingField> missing)
    {
        if (world.Failure is { } failure) missing.Add(new(field, failure.CaptureDiagnosticCode));
        else if (world.ModernAuthority is null) missing.Add(new(field + ".ModernAuthority", "ModernWorldInputsNotObserved"));
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(RuntimeContextObservedInputs))
                Include<RuntimeContextObservedInputs, NeowOfferCatalog?>(info, "CapturedNeowOffers", x => x.CapturedNeowOffers);
            else if (info.Type == typeof(RuntimeContextAuthoritySnapshot))
            {
                Include<RuntimeContextAuthoritySnapshot, ModernNeowIdentityPreparation>(info, "NeowPreparation", x => x.NeowPreparation);
                Include<RuntimeContextAuthoritySnapshot, bool>(info, "UsesStandardOpeningAssumption", x => x.UsesStandardOpeningAssumption);
            }
            else if (info.Type == typeof(ModernNeowBinaryChoice))
            {
                Include<ModernNeowBinaryChoice, bool>(info, "TrueEligible", x => x.TrueEligible);
                Include<ModernNeowBinaryChoice, bool>(info, "FalseEligible", x => x.FalseEligible);
            }
            else if (info.Type == typeof(NeowEffectAuthoritySnapshot))
                Include<NeowEffectAuthoritySnapshot, IReadOnlyList<NeowEffectPotionSnapshot>?>(info, "ObservedMerchantPotionStock", x => x.ObservedMerchantPotionStock);
            else if (info.Type == typeof(ReflectionNeowEffectSnapshotAdapter.PoolCapture))
            {
                foreach (var property in info.Properties.Where(p => p.Name is "Cards" or "Relics" or "Potions").ToArray())
                    info.Properties.Remove(property);
                Include<ReflectionNeowEffectSnapshotAdapter.PoolCapture, string?>(info, "ItemsType",
                    x => x.Cards is not null ? "cards" : x.Relics is not null ? "relics" : x.Potions is not null ? "potions" : null);
            }
        });
        return new(ProductionSearchReplay.JsonOptions) { TypeInfoResolver = resolver, WriteIndented = false };
    }

    private static void Include<T, TValue>(JsonTypeInfo info, string name, Func<T, TValue> get)
    {
        var property = info.CreateJsonPropertyInfo(typeof(TValue), name);
        property.Get = value => get((T)value);
        info.Properties.Add(property);
    }
}
