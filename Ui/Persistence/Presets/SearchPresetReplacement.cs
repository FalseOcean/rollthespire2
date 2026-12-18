using System.Text.Json;
using System.Text.Json.Serialization;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Persistence;

/// <summary>
/// An explicit alternative for the editor only. Vanilla's SerializableRunV21ToV22
/// maps the reworked card in saves. Its two identities remain distinct in RT2
/// history, validation, shares, favorites and continuation keys.
/// </summary>
internal sealed record SearchPresetReplacement(ModelKey OldCard, ModelKey NewCard, SearchPresetDefinition Copy)
{
    private static readonly ModelKey RapidShot = new(BaseGameModelKeys.Categories.Card, "RAPID_SHOT");
    private static readonly ModelKey TwinShot = new(BaseGameModelKeys.Categories.Card, "TWIN_SHOT");

    internal static SearchPresetReplacement? ForEditor(SearchPresetDefinition source,
        SearchPresetWorkbenchLoadResolution original, RuntimeAuthoritySnapshot authority,
        RuntimeEncounterCatalogSnapshot encounters)
    {
        if (source.Workbench is not { } draft || original.CanLoad || original.Unresolved.Count == 0 ||
            original.Unresolved.Any(r => r.StableIdentity != RapidShot.Serialized ||
                r.Reason != "StableIdentityMissingFromCurrentSemanticUniverse")) return null;

        // Use the normal preset codec. Only typed ModelKeys participate, never
        // free text, references in labels, or the captured runtime catalogue.
        var codec = SearchPresetStore.CreateJsonOptions();
        var keys = new EditorCardKeys();
        codec.Converters.Insert(0, keys);
        var data = JsonSerializer.SerializeToUtf8Bytes(draft.ToPresetIntent(), codec);
        if (!keys.FoundOldCard || keys.FoundNewCard) return null;
        var copy = JsonSerializer.Deserialize<WorkbenchSearchDraft>(data, codec);
        if (copy is null || !SearchPresetCompatibilityResolver.Resolve(copy, authority, encounters).CanLoad) return null;
        var now = DateTimeOffset.UtcNow;
        return new(RapidShot, TwinShot, new("replacement:" + Guid.NewGuid().ToString("N"),
            SearchPresetSource.Temporary, source.Title, "", copy.Character, copy.Ascension, copy,
            SearchQueryProjection.CountConditions(copy.Query), [], SearchPresetProbabilitySnapshot.Unavailable(now),
            SearchPresetProvenance.Unknown("", now), now));
    }

    private sealed class EditorCardKeys : JsonConverter<ModelKey>
    {
        internal bool FoundOldCard { get; private set; }
        internal bool FoundNewCard { get; private set; }

        public override ModelKey Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            UserDocumentJson.ModelKeys.Read(ref reader, type, options);

        public override void Write(Utf8JsonWriter writer, ModelKey value, JsonSerializerOptions options)
        {
            FoundOldCard |= value == RapidShot;
            FoundNewCard |= value == TwinShot;
            UserDocumentJson.ModelKeys.Write(writer, value == RapidShot ? TwinShot : value, options);
        }
    }
}
