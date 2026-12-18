using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Controllers;

// Keep the authored goals for comparison. The displayed contents are always
// projected from the active prediction authority, including its modded pools.
internal sealed record AnalysisSearchTargets(string Seed, int Ascension, ModelKey[] Characters, int[] Counts, SearchDisposition Verdict)
{
    internal ModelKey[] ChestTargets { get; init; } = [];
    internal UnknownSearchGoal? Unknown { get; init; }
    internal WorldSearchGoals? World { get; init; }
    internal MapSearchGoals? Map { get; init; }
    internal int[] ChestOpenings { get; init; } = [];
    internal required RewardSearchGoal?[] Rewards { get; init; }
    internal required RecordedRewardOpening?[] Openings { get; init; }
    internal required ShopSearchGoals?[] Shops { get; init; }
    internal required RelicSearchGoals?[] Relics { get; init; }
    internal required AncientTransformGoal?[] Transforms { get; init; }
    internal required AncientOfferGoals?[] Offers { get; init; }
    internal required EventSearchGoals?[] Events { get; init; }

    internal static AnalysisSearchTargets? From(string seed, WorkbenchSearchDraft? source, SearchDisposition verdict,
        IReadOnlyList<CombatRewardOpeningChoice>? openings = null)
    {
        if (source is null) return null;
        var characters = source.Players.Count == 0 ? [source.Character] : source.Players.Select(p => p.Character).ToArray();
        var counts = new int[characters.Length];
        var rewards = new RewardSearchGoal?[characters.Length];
        var recorded = new RecordedRewardOpening?[characters.Length];
        var shops = new ShopSearchGoals?[characters.Length];
        var relics = new RelicSearchGoals?[characters.Length];
        var transforms = new AncientTransformGoal?[characters.Length];
        var events = EventSearchGoals.From(source.Query, characters.Length, verdict);
        var unknown = UnknownSearchGoal.From(source.Query, verdict);
        var world = WorldSearchGoals.From(source.Query, verdict);
        var map = MapSearchGoals.From(source.Query);
        var offers = AncientOfferGoals.From(source.Query, characters.Length);
        void SetSeat(int slot, SearchQuery query)
        {
            var witness = recorded[slot] = verdict == SearchDisposition.Match
                ? RecordedRewardOpening.ForSeat(openings, source.Players.Count == 0 ? null : slot + 1) : null;
            rewards[slot] = RewardSearchGoal.From(query, witness);
            counts[slot] = rewards[slot]?.Count ?? 0;
            shops[slot] = ShopSearchGoals.From(query, source.Environment, verdict);
            relics[slot] = RelicSearchGoals.From(query, characters.Length == 1, verdict);
            transforms[slot] = AncientTransformGoal.From(query, verdict, witness);
        }
        if (source.Players.Count == 0) SetSeat(0, source.Query);
        else
            foreach (var seat in source.Query.Players)
                if ((uint)seat.Slot < counts.Length) SetSeat(seat.Slot, seat.Conditions);
        ModelKey[] chest = source.Players.Count > 1 && source.Query.TreasureRelics is { IsPartyFirstChest: true } row
            ? row.Slots.Take(row.Count).OfType<ModelKey>().ToArray() : [];
        if (world is null && map is null && unknown is null && chest.Length == 0 && !counts.Any(c => c > 0) && shops.All(s => s == null) &&
            transforms.All(t => t == null) && events.All(e => e == null) && relics.All(r => r == null) &&
            offers.All(o => o == null)) return null;
        return new(seed, source.Ascension, characters, counts, verdict)
        {
            ChestTargets = chest,
            Unknown = unknown,
            World = world,
            Map = map,
            Rewards = rewards,
            Openings = recorded,
            Shops = shops,
            Relics = relics,
            Transforms = transforms,
            Offers = offers,
            Events = events,
            ChestOpenings = chest.Length > 0 ? source.Query.Players.Where(p => p.Conditions.OpeningRoute is not null ||
                p.Conditions.AllowAnyCombatRewardOpening && p.Conditions.HasCombatRewardConstraints).Select(p => p.Slot).ToArray() : []
        };
    }

    internal int FocusSlot(int preferred)
    {
        int longest = Counts.Max();
        if (longest == 0 && ChestTargets.Length == 0)
        {
            if ((uint)preferred < Shops.Length && Shops[preferred] is not null) return preferred;
            int shop = Array.FindIndex(Shops, s => s != null);
            if (shop >= 0) return shop;
            if ((uint)preferred < Transforms.Length && Transforms[preferred] is not null) return preferred;
            int transform = Array.FindIndex(Transforms, t => t != null);
            if (transform >= 0) return transform;
            if ((uint)preferred < Events.Length && Events[preferred]?.Outcomes.Length > 0) return preferred;
            int personal = Array.FindIndex(Events, e => e?.Outcomes.Length > 0);
            if (personal >= 0) return personal;
            if ((uint)preferred < Relics.Length && Relics[preferred] is not null) return preferred;
            int relic = Array.FindIndex(Relics, r => r is not null);
            if (relic >= 0) return relic;
            if ((uint)preferred < Offers.Length && Offers[preferred]?.Focus.Personal == true) return preferred;
            int menu = Array.FindIndex(Offers, o => o?.Focus.Personal == true);
            return menu >= 0 ? menu : (uint)preferred < Events.Length ? preferred : 0;
        }
        return (uint)preferred < Counts.Length && Counts[preferred] == longest ? preferred : Array.IndexOf(Counts, longest);
    }
}

internal sealed partial class AnalysisPageController
{
    private AnalysisSearchTargets? _searchTargets;

    private AnalysisSearchTargets? SavedSearchTargets(string seed, SeedLibraryContext context,
        SeedQueryAssociation? link, SearchDisposition verdict, SeedLibraryEntry? favorite, WorkbenchSearchDraft? source = null,
        IReadOnlyList<CombatRewardOpeningChoice>? openings = null)
    {
        // The attached record owns the executed query. Never borrow the active
        // editor's current range, or require history to reopen an older seed.
        try
        {
            if (source is null && link is { QueryKey.Length: > 0 })
            {
                string key = _persistence.NormalizeQueryKey(link.QueryKey);
                if (link.SearchRecordId.Length > 0)
                    source = _persistence.Workspace.QueryHistory.FirstOrDefault(q =>
                        q.Id == link.SearchRecordId && _persistence.NormalizeQueryKey(q.QueryKey) == key)?.Draft;
                if (source is null && favorite is not null)
                {
                    if (!favorite.SavedQueries.TryGetValue(link.QueryKey, out var saved))
                        saved = favorite.SavedQueries.FirstOrDefault(p => _persistence.NormalizeQueryKey(p.Key) == key).Value;
                    if (saved.ValueKind != System.Text.Json.JsonValueKind.Undefined)
                        source = SeedLibraryStore.ReadSavedQuery(saved);
                }
            }
            var windows = AnalysisSearchTargets.From(seed, source, verdict, openings);
            return windows is not null && windows.Ascension == context.Ascension &&
                windows.Characters.SequenceEqual(context.Players.Select(p => p.Character)) ? windows : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportAuxiliaryFailure(ex, "SavedSearchTargets", seed);
            return null;
        }
    }

    private int? InstallSearchTargets(AnalysisSearchTargets? windows, int preferred = 0)
    {
        _searchTargets = windows;
        if (_searchTargets is null) return null;
        int slot = _searchTargets.FocusSlot(preferred);
        if (_searchTargets.Counts.Any(c => c > 0)) _page.OpenRewardOverview();
        else if (_searchTargets.ChestTargets.Length > 0) _page.OpenPartyChestOverview();
        else if (_searchTargets.Shops[slot] is not null) _page.OpenShopOverview();
        else if (_searchTargets.Transforms[slot] is { } transform) _page.OpenActOverview(transform.Act);
        else if (_searchTargets.Events[slot] is { } events) _page.OpenActOverview(events.FocusAct);
        else if (_searchTargets.Relics[slot] is { } relics) _page.OpenRelicOverview(relics);
        else if (_searchTargets.Unknown is not null) _page.OpenActOverview(1);
        else if (_searchTargets.World is { } world) _page.OpenActOverview(world.FocusAct);
        else if (_searchTargets.Offers[slot] is { Focus.Act: var act })
        {
            if (act == 1) _page.OpenRewardOverview();
            else _page.OpenActOverview(act);
        }
        else if (_searchTargets.Map is { } map) _page.OpenActOverview(map.FocusAct);
        return slot;
    }

    private SeedPredictionRequest BindSearchTargets(SeedPredictionRequest request)
    {
        if (_searchTargets is { } source && (request.PlayersCount != source.Characters.Length ||
            request.Ascension != source.Ascension || request.Character.CharacterKey != source.Characters[request.PlayerSlotIndex] ||
            !string.Equals(request.OriginalSeed, source.Seed, StringComparison.OrdinalIgnoreCase)))
            _searchTargets = null;
        var rewards = _searchTargets?.Rewards[request.PlayerSlotIndex];
        int count = rewards?.Count ?? 0;
        int slot = request.PlayerSlotIndex;
        _page.SetSearchTargets(_searchTargets is not { } target ? default : new(rewards, target.Verdict,
            target.Shops[slot], target.Transforms[slot], target.Events[slot], target.Relics[slot], target.Unknown, target.World,
            target.Offers[slot], target.Map));
        if (!_page.UsesOrdinaryEnvironment && rewards?.Query.CombatCardExclusion is not null && request.Authority.AvailableCardIdentities is null)
            request = request.ForModelReplay(RuntimeContextAuthorityCapture.AttachCardIdentityAuthority(request.Authority), request.Domains);
        if (count <= request.CombatRewardProjectionRequest.BattleCount || _page.HasCustomCombatRewards) return request;
        return request.WithCombatRewardProjection(NormalCombatRewardProjectionRequest.RichAnalysis with { BattleCount = count });
    }
}
