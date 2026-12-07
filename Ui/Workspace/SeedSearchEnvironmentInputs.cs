using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Workspace;

internal static class SeedSearchEnvironmentInputs
{
    internal static OrdinarySearchData? Ordinary(SeedSearchEnvironment? environment, ModRuntimeSnapshot runtime)
    {
        if (environment != SeedSearchEnvironment.Ordinary) return null;
        if (OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out var data)) return data;
        throw new InvalidOperationException("query.environment.ordinary_data_unavailable");
    }

    internal static (RuntimeAuthoritySnapshot Content, RuntimeEncounterCatalogSnapshot Encounters) Catalogs(
        SeedSearchEnvironment? environment, ModRuntimeSnapshot runtime) =>
        Ordinary(environment, runtime) is { } data
            ? (data.RuntimeAuthority, data.Encounters)
            : (RuntimeAuthorityEnvironment.Current.Authority, RuntimeEncounterCatalogCapture.Capture());
}
