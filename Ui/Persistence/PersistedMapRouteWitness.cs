namespace RolltheSpire2.Ui.Persistence;

// Exact evidence transported with its result, never reconstructed from an editor.
internal sealed record PersistedMapRouteWitness(int Act, string RouteId, string OutcomeId)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BigGameHunter { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Flight { get; init; }
}
