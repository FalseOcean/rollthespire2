using System.Reflection;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Apply only where the native card factory filters for this run. Unlocked
// collections used for other purposes may still include the excluded cards.
internal static class CardFactoryPools
{
    private static readonly Lazy<Func<IRunState, IEnumerable<CardModel>, IEnumerable<CardModel>>> Filter = new(() =>
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var method = typeof(CardFactory).GetMethod("FilterForRun", flags) ?? typeof(CardFactory).GetMethod("FilterForPlayerCount", flags)
            ?? throw new MissingMethodException(typeof(CardFactory).FullName, "FilterForRun / FilterForPlayerCount");
        return method.CreateDelegate<Func<IRunState, IEnumerable<CardModel>, IEnumerable<CardModel>>>();
    });

    internal static IEnumerable<CardModel> ForRun(IRunState run, IEnumerable<CardModel> candidates) =>
        Filter.Value(run, candidates);
}
