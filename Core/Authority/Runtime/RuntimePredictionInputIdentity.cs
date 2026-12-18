using RolltheSpire2.Core.Rewards;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Authority.Runtime;

// Stable copied execution inputs for resume/manual-attempt identity. This is
// deliberately stricter than the user-facing game/content/unlock environment:
// eligibility, unknown facts and authority completeness still affect execution.
internal static class RuntimePredictionInputIdentity
{
    private static readonly HashSet<string> DerivedOrDiagnostic = new(StringComparer.Ordinal)
    {
        "CapturedAtUtc", "CaptureDiagnosticCode", "WarningCodes", "SupportScope",
        "UnlockSnapshotFingerprint", "EffectSnapshotFingerprint", "WorldSnapshotFingerprint",
        "CatalogFingerprint", "SnapshotFingerprint", "UnlockFingerprint", "DeckFingerprint",
        "RelicBagFingerprint", "PotionPoolFingerprint", "ContextFingerprint",
        "CaptureEvidence", "EvidenceCode", "AuthorityEvidenceCode", "EventIsSharedAuthorityEvidence",
        "EncounterAuthorityEvidenceCode", "VerifiedRealGameFixtureIds", "ModInspectionEvidence",
        "LoadedModsInspected", "LoadedOtherMods",
        // Capsule resume binds the new facts on the bags it can actually consume.
        "UsesDefaultDropEligibility", "ModStackable"
    };

    // Canonical member order is a property of the DTO type. Resolve it once, so
    // thousands of repeated cards and relics can go straight to the hash writer.
    // These options hold serializer metadata only, never a captured authority.
    private static readonly JsonSerializerOptions Ordinary = CreateOptions(customRun: false);
    private static readonly JsonSerializerOptions Custom = CreateOptions(customRun: true);

    internal static JsonNode? AuthorityPayload(RuntimeContextAuthoritySnapshot authority, bool customRun = false) =>
        CanonicalValue(authority, customRun);

    internal static JsonNode? WorldPayload(WorldAuthoritySnapshot world) => CanonicalValue(world, false);

    private static JsonNode? CanonicalValue<T>(T value, bool customRun) => JsonValue.Create(value,
        (JsonTypeInfo<T>)(customRun ? Custom : Ordinary).GetTypeInfo(typeof(T)));

    private static JsonSerializerOptions CreateOptions(bool customRun)
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Kind != JsonTypeInfoKind.Object) return;
            int rank = 0;
            foreach (var property in type.Properties.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                property.Order = rank++;
                if (DerivedOrDiagnostic.Contains(property.Name) || !customRun && type.Type == typeof(NeowEffectAuthoritySnapshot) &&
                    property.Name == nameof(NeowEffectAuthoritySnapshot.CustomCharacterCardPools))
                {
                    property.Get = null;
                    continue;
                }
                // Preserve old vanilla payloads. Carry the actual starting inventory
                // when it can alter the ordinary combat sequence for this seat.
                if (!customRun && type.Type == typeof(NeowEffectAuthoritySnapshot) &&
                    property.Name == nameof(NeowEffectAuthoritySnapshot.StartingRelics))
                    property.ShouldSerialize = static (source, _) =>
                        StartingCombatRewardRules.HasListeners((NeowEffectAuthoritySnapshot)source);
                // Persisted inputs retain the old ordinary generator fields,
                // which the current DTO accepts only on read.
                if (type.Type == typeof(Beta109AncientRuleObservation))
                {
                    if (property.Name == nameof(Beta109AncientRuleObservation.PatchedAncientGenerators))
                        property.Get = static _ => Array.Empty<string>();
                    if (property.Name == nameof(Beta109AncientRuleObservation.StandardOptionWrapper))
                        property.Get = static _ => true;
                }
                if (type.Type == typeof(NeowOfferCatalog))
                {
                    if (property.Name == nameof(NeowOfferCatalog.BinaryChoices))
                        property.ShouldSerialize = static (source, _) =>
                            !((NeowOfferCatalog)source).BinaryChoices.SequenceEqual(ModernNeowIdentityRules.BinaryChoices);
                    if (property.Name == nameof(NeowOfferCatalog.UnresolvedEligibility))
                        property.ShouldSerialize = static (source, _) => !((NeowOfferCatalog)source).UnresolvedEligibility.IsEmpty;
                }
                if (IsRunCount(property.Name) && property.Get is { } get)
                    property.Get = source => NormalizeRunCount(get(source));
            }
        });
        var options = new JsonSerializerOptions { TypeInfoResolver = resolver };
        options.Converters.Add(new FactDictionaryConverterFactory());
        options.MakeReadOnly();
        return options;
    }

    // Encounter rules distinguish the first run, later runs and unknown history.
    private static object? NormalizeRunCount(object? value)
    {
        if (value is int count) return count == 0 ? 0 : 1;
        return value;
    }

    private static bool IsRunCount(string name) =>
        name is "NumberOfRuns" or "EncounterNumberOfRuns" or "number_of_runs" or "encounter_number_of_runs";

    // Dictionary keys come from the captured content rather than DTO metadata.
    // Preserve the same ordinal ordering and fact normalization for arbitrary keys.
    private sealed class FactDictionaryConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type type) =>
            typeof(System.Collections.IDictionary).IsAssignableFrom(type) ||
            type.GetInterfaces().Append(type).Any(i => i.IsGenericType &&
                (i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IDictionary<,>)));

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(FactDictionaryConverter<>).MakeGenericType(type))!;
    }

    private sealed class FactDictionaryConverter<T> : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            WriteCanonical(writer, JsonSerializer.SerializeToNode(value), normalizeFacts: true);
        }
    }

    internal static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node, bool normalizeFacts = false)
    {
        switch (node)
        {
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var item in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (normalizeFacts && DerivedOrDiagnostic.Contains(item.Key)) continue;
                    writer.WritePropertyName(item.Key);
                    if (normalizeFacts && IsRunCount(item.Key) && item.Value is JsonValue count && count.TryGetValue<int>(out int runs))
                        writer.WriteNumberValue(runs == 0 ? 0 : 1);
                    else
                        WriteCanonical(writer, item.Value, normalizeFacts);
                }
                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array) WriteCanonical(writer, item, normalizeFacts);
                writer.WriteEndArray();
                break;
            case null: writer.WriteNullValue(); break;
            default: node.WriteTo(writer); break;
        }
    }
}
