using System.Text.Json;
using System.Text.Json.Serialization;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Ui.Persistence;

internal static class UserDocumentJson
{
    internal static JsonConverter<ModelKey> ModelKeys { get; } = new ModelKeyStringConverter();

    // Strict editable documents must reject fields an older writer would discard.
    internal static JsonSerializerOptions StrictOptions(bool caseInsensitive = false) => new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = caseInsensitive,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { ModelKeys }
    };

    private sealed class ModelKeyStringConverter : JsonConverter<ModelKey>
    {
        public override ModelKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? value = reader.GetString();
            // Inactive editor rows store the empty ModelKey as a single colon.
            if (value == ":") return default;
            if (!ModelKey.TryParseExact(value, out ModelKey key))
                throw new JsonException("PersistenceModelKeyInvalid");
            return key;
        }

        public override void Write(Utf8JsonWriter writer, ModelKey value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Serialized);
    }
}
