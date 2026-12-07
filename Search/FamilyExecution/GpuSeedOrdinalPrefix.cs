using Godot;

namespace RolltheSpire2.Search.FamilyExecution;

// One immutable table per logical input batch. Dense and compact dispatches
// both address it by the original ordinal, including private transport.
internal static class GpuSeedOrdinalPrefix
{
    internal static int Bytes(int capacity) => NeowPrefixHashCache.TableWordsFor(capacity) * sizeof(uint);

    internal static bool TryUpload(RenderingDevice device, Rid buffer, SearchBatch batch, int count, int capacity)
    {
        if (count == 0 || batch.BatchCandidateCount > capacity || batch.BatchBase > NeowPrefixHashCache.SpaceSize ||
            (ulong)batch.BatchCandidateCount > NeowPrefixHashCache.SpaceSize - batch.BatchBase)
            return false;
        var words = NeowPrefixHashCache.BuildTable(batch.BatchBase, batch.BatchCandidateCount, capacity);
        FamilyGpuComputeUtility.Update(device, buffer, words, "E.PrefixHash");
        return true;
    }
}
