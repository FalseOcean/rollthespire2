using System.Runtime.CompilerServices;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Keep detached native observations reachable for exactly the lifetime of their
// derived snapshots. Fixture/deserialized authorities intentionally have no entry.
internal static class PredictionInputObservations
{
    internal static readonly ConditionalWeakTable<RuntimeContextAuthoritySnapshot, RuntimeContextObservedInputs> Contexts = new();
    internal static readonly ConditionalWeakTable<RuntimeAuthoritySnapshot, RuntimeAuthorityObservedInputs> Environments = new();
    internal static readonly ConditionalWeakTable<WorldAuthoritySnapshot, ReflectionNeowEffectSnapshotAdapter.WorldObservedInputs> Worlds = new();
}
