using Godot;

namespace RolltheSpire2.Search.FamilyExecution;

// One immutable table per logical input batch. Dense and compact dispatches
// both address it by the original ordinal, including private transport.
internal static class GpuSeedOrdinalPrefix
{
    internal static uint TileGroups(ulong first, int count) =>
        ((uint)(first % 1156) + (uint)count + 1155u) / 1156u;

    internal static string ProductLookup() =>
        FamilyGpuComputeUtility.LoadEmbeddedShader("SeedSuffixProduct.glsl")
            .Replace("/*__TABLE_OFFSET__*/", NeowPrefixHashCache.SuffixProducts.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    internal static string WithDenseTiles(string source, string main, string predicate, string scope)
    {
        string tiles = ProductLookup() + "\n" + FamilyGpuComputeUtility.LoadEmbeddedShader("TransformationDenseTiles.glsl")
            .Replace("/*__MATCH_ROOT__*/", predicate, StringComparison.Ordinal);
        return GpuIntegerNumerics.ReplaceUnique(source, main, tiles + "\n" + main +
            "\n    if (batch.v[4] == 0u && batch.v[7] != 0u) { evaluate_tiles(); return; }", scope);
    }

    internal static int Bytes(int capacity) => NeowPrefixHashCache.TableWordsFor(capacity) * sizeof(uint);

    internal static bool TryUpload(RenderingDevice device, Rid buffer, SearchBatch batch, int count, int capacity)
    {
        if (count == 0 || batch.BatchCandidateCount > capacity || batch.CandidateSource == SearchCandidateSource.Text && (batch.BatchBase > NeowPrefixHashCache.SpaceSize ||
            (ulong)batch.BatchCandidateCount > NeowPrefixHashCache.SpaceSize - batch.BatchBase))
            return false;
        var words = NeowPrefixHashCache.BuildTable(batch, batch.BatchCandidateCount, capacity);
        FamilyGpuComputeUtility.Update(device, buffer, words, "E.PrefixHash");
        return true;
    }
}
