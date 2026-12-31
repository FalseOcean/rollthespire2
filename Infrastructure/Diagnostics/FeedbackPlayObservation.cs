using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.World;
using System.Collections.Immutable;
using System.Reflection;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal sealed record FeedbackPlayObservations(string Status, string? RequestedSeed,
    IReadOnlyList<FeedbackPlayRecord> Records, string? Selection = null, Guid? RunId = null);

internal sealed record FeedbackPlayRecord(string Source, string Seed, Guid RunId, int Act, int Floor, int PlayerSlotIndex,
    DateTimeOffset TimeUtc, string Character, int Ascension, string? Ancient,
    int? OfferIndex, ulong? OfferListId, IReadOnlyList<FeedbackPlayItem> Items, bool Truncated,
    string? RoomType = null, string? EncounterOrEvent = null, int? Column = null, int? Row = null,
    long? Sequence = null, ulong? ButtonId = null);

internal sealed record FeedbackPlayItem(string? Key, string? OptionTextKey, bool? IsLocked, int? Upgrades = null);

/// <summary>Detached observations of already-generated native results during actual play.</summary>
internal static class FeedbackPlayObservation
{
    private const int RecordLimit = 48;
    private const int OfferLimit = 16;
    private static readonly Queue<FeedbackPlayRecord> Recent = new();
    private static readonly HashSet<string> FailedSources = new(StringComparer.Ordinal);
    private static RunBinding? _binding;
    private static FeedbackRunLink? _copied;
    internal static void Copied(FeedbackRunLink? source) => _copied = source;
    internal static Guid? BoundRunId(IRunState run) =>
        ReferenceEquals(_binding?.Run, run) ? _binding?.RunId : null;

    // This stays with the live binding even after the bounded diagnostic history rolls over.
    internal static ImmutableArray<ObservedAncientMenu> Menus(IRunState run)
    {
        if (_binding is not { } binding || !ReferenceEquals(binding.Run, run)) return [];
        return binding.Offers.Values.Where(pair => pair.Menu.Slot < run.Players.Count &&
                ReferenceEquals(run.Players[pair.Menu.Slot], pair.Owner))
            .Select(pair => pair.Menu).ToImmutableArray();
    }

    internal static FeedbackPlayObservations Capture(IRunState? run)
    {
        string? seed = run is null ? null : Text(run.Rng.StringSeed);
        var binding = _binding;
        if (run is not null && (binding is null || !ReferenceEquals(run, binding.Run)))
            return new("NoMatchingRunObservation", seed, []);
        lock (Recent)
        {
            var runId = binding?.RunId ?? Recent.LastOrDefault()?.RunId;
            var records = Recent.Where(record => record.RunId == runId).ToArray();
            return new(records.Length == 0 ? "NoRecentObservation" : "Observed", seed, records,
                run is null ? "MostRecentObservedRun" : "ActiveRunReference", runId);
        }
    }

    internal static void InstallRewardObserver(StartupPatchInstallation group) => group.Patch(
        StartupPatchInstallation.RequiredMethod(typeof(NRewardButton), "_Ready", Type.EmptyTypes),
        postfix: new HarmonyMethod(StartupPatchInstallation.RequiredMethod(typeof(FeedbackPlayObservation), nameof(RewardReady))));

    internal static void InstallAncientObserver(StartupPatchInstallation group) => group.Patch(
        StartupPatchInstallation.RequiredMethod(typeof(NAncientEventLayout), nameof(NAncientEventLayout.OnSetupComplete), Type.EmptyTypes),
        postfix: new HarmonyMethod(StartupPatchInstallation.RequiredMethod(typeof(FeedbackPlayObservation), nameof(AncientReady))));

    internal static void Bind(NTopBar topBar, IRunState run)
    {
        if (ReferenceEquals(_binding?.TopBar, topBar) && ReferenceEquals(_binding.Run, run)) return;
        _binding?.Dispose();
        _binding = new(topBar, run);
        _binding.Attach();
        var copied = _copied;
        _copied = null;
        if (copied is not null) _binding.TryLink(copied);
    }

    private sealed class RunBinding(NTopBar topBar, IRunState run) : IDisposable
    {
        private readonly List<(Player Player, Action<RelicModel> Relic, Action<CardModel> Added,
            Action<CardModel> Removed, Action<PotionModel> Potion)> _handlers = [];
        private readonly Dictionary<NClickableControl, Action> _buttons = new(ReferenceEqualityComparer.Instance);
        private readonly int _thread = System.Environment.CurrentManagedThreadId;
        internal long Sequence;
        internal Guid RunId { get; } = Guid.NewGuid();
        internal NTopBar TopBar => topBar;
        internal IRunState Run => run;
        internal FeedbackRunLink? Link { get; private set; }
        internal readonly Dictionary<(int Act, int Slot), (Player Owner, ObservedAncientMenu Menu)> Offers = [];

        internal void TryLink(FeedbackRunLink copied)
        {
            try
            {
                // The game's start timestamp survives loading a save. A table
                // rebuilt after loading an earlier run cannot consume this copy.
                if (typeof(RunManager).GetField("_startTime", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?.GetValue(RunManager.Instance) is not long started) return;
                string mode = run.GameMode.ToString();
                bool custom = typeof(IRunState).GetProperty("IsCustomGame")?.GetValue(run) as bool? ?? mode == "Custom";
                var runtime = ModRuntime.Snapshot;
                var actual = new FeedbackRunSetup(run.Rng.StringSeed, runtime.Detection.NormalizedVersion,
                    runtime.Profile.ProfileId.ToString(), run.AscensionLevel,
                    run.Players.Select(p => new Core.Identity.ModelKey(p.Character.Id.Category, p.Character.Id.Entry).Serialized).ToArray(),
                    mode == "Custom" ? "Standard" : mode, run.Modifiers.Select(m => m.Id.Entry + "/" +
                        (m is CharacterCards cards ? cards.CharacterModel.Entry : "")).ToArray(), custom);
                if (!copied.IsNextStart(actual, started, DateTimeOffset.UtcNow)) return;
                Link = copied;
                Link.Start(RunId, started, actual, run.ExtraFields.StartedWithNeow);
            }
            catch (Exception error) { RecordError("MatchAfterResultCopy", error); }
        }

        internal void Attach()
        {
            topBar.TreeExiting += Dispose;
            foreach (var player in run.Players)
            {
                void Acquired(string source, AbstractModel model)
                {
                    if (!ReferenceEquals(_binding, this) || System.Environment.CurrentManagedThreadId != _thread) return;
                    try
                    {
                        Record(this, source, player, [new(Text(model.Id.ToString()), null, null,
                            model is CardModel card ? card.CurrentUpgradeLevel : null)]);
                    }
                    catch (Exception error) { RecordError(source, error); }
                }
                Action<RelicModel> relic = model => Acquired("Player.RelicObtained", model);
                Action<CardModel> added = model => Acquired("Deck.CardAdded", model);
                Action<CardModel> removed = model => Acquired("Deck.CardRemoved", model);
                Action<PotionModel> potion = model => Acquired("Player.PotionProcured", model);
                player.RelicObtained += relic;
                player.Deck.CardAdded += added;
                player.Deck.CardRemoved += removed;
                player.PotionProcured += potion;
                _handlers.Add((player, relic, added, removed, potion));
            }
        }

        // A release is a UI signal, not a claim that the game awarded anything.
        // Already-populated cards may change between button creation and release.
        // Observe native regeneration too, without running Populate or a callback.
        internal void Watch(NClickableControl button, Action<string> observe, CardReward? cards = null)
        {
            if (_buttons.TryGetValue(button, out var old)) old();
            void RecordSignal(string signal)
            {
                if (!ReferenceEquals(_binding, this) || System.Environment.CurrentManagedThreadId != _thread) return;
                try { observe(signal); }
                catch (Exception ex) { RecordError(signal, ex); }
            }
            void Released(NClickableControl sender) => RecordSignal("Released");
            void Regenerated() => RecordSignal("AfterGenerated");
            void Detach()
            {
                if (!_buttons.Remove(button)) return;
                if (cards is not null) cards.AfterGenerated -= Regenerated;
                if (!GodotObject.IsInstanceValid(button)) return;
                button.Released -= Released;
                button.TreeExiting -= Detach;
            }
            _buttons.Add(button, Detach);
            button.TreeExiting += Detach;
            button.Released += Released;
            if (cards is not null) cards.AfterGenerated += Regenerated;
        }

        public void Dispose()
        {
            if (ReferenceEquals(_binding, this)) _binding = null;
            Link?.Detach(RunId);
            Link = null;
            foreach (var detach in _buttons.Values.ToArray()) detach();
            if (GodotObject.IsInstanceValid(topBar)) topBar.TreeExiting -= Dispose;
            foreach (var (player, relic, added, removed, potion) in _handlers)
            {
                player.RelicObtained -= relic;
                player.Deck.CardAdded -= added;
                player.Deck.CardRemoved -= removed;
                player.PotionProcured -= potion;
            }
            _handlers.Clear();
        }
    }

    private static void AncientReady(NAncientEventLayout __instance)
    {
        const string source = "NAncientEventLayout.OptionButtons";
        try
        {
            // EventRoom entry can complete before the layout's asynchronous dialogue/setup.
            var buttons = __instance.OptionButtons.Take(OfferLimit + 1).ToArray();
            if (_binding is not { } binding ||
                buttons.FirstOrDefault()?.Event is not AncientEventModel { IsFinished: false } ancient ||
                ancient.Owner is not { } player || !ReferenceEquals(player.RunState, binding.Run) ||
                buttons.Any(button => !ReferenceEquals(button.Event, ancient))) return;
            var run = binding.Run;
            int slot = run.GetPlayerSlotIndex(player);
            int act = run.CurrentActIndex + 1;
            // Only a complete native menu can replace the predicted order. Never infer a
            // relic from translated text, an acquisition, a follow-up or a missing button.
            if (slot >= 0 && buttons.Length <= OfferLimit && buttons.All(b => b.Option.Relic is not null) &&
                run.CurrentRoom is EventRoom { CanonicalEvent: AncientEventModel model } && model.Id == ancient.Id)
            {
                var offers = buttons.Select(b => new ObservedAncientOffer(
                    new(b.Option.Relic!.Id.Category, b.Option.Relic.Id.Entry), b.Option.IsLocked)).ToImmutableArray();
                binding.Offers.TryAdd((act, slot), (player, new(act, slot, new(ancient.Id.Category, ancient.Id.Entry), offers)));
            }
            var items = buttons.Select(button =>
                new FeedbackPlayItem(Text(button.Option.Relic?.Id.ToString()),
                    Text(button.Option.TextKey), button.Option.IsLocked)).ToArray();
            ulong group = __instance.GetInstanceId();
            Record(binding, source, player, items, offerListId: group);
            for (int i = 0; i < Math.Min(buttons.Length, OfferLimit); i++)
            {
                int index = i;
                var button = buttons[i];
                var item = items[i];
                ulong id = button.GetInstanceId();
                binding.Watch(button, signal => Record(binding, "NEventOptionButton." + signal, player,
                    [item], index, group, id));
            }
        }
        catch (Exception error) { RecordError(source, error); }
    }

    private static void RewardReady(NRewardButton __instance)
    {
        const string source = "NRewardButton._Ready";
        try
        {
            if (__instance.Reward is not { } reward || _binding is not { } binding ||
                !ReferenceEquals(reward.Player.RunState, binding.Run) ||
                __instance.GetParent() is not { } offerList) return;

            int index = __instance.GetIndex();
            ulong group = offerList.GetInstanceId(), id = __instance.GetInstanceId();
            void Observe(string signal)
            {
                string stage = signal == "AfterGenerated" ? "CardReward.AfterGenerated" : "NRewardButton." + signal;
                switch (reward)
                {
                    case CardReward cards:
                        var items = cards.Cards.Take(OfferLimit + 1)
                            .Select(card => new FeedbackPlayItem(Text(card.Id.ToString()), null, null, card.CurrentUpgradeLevel)).ToArray();
                        Record(binding, stage + ".Cards", cards.Player, items, index, group, id);
                        break;
                    case RelicReward { Relic: { } relic }:
                        Record(binding, stage + ".Relic", reward.Player, [new(Text(relic.Id.ToString()), null, null)],
                            index, group, id);
                        break;
                    case PotionReward { Potion: { } potion }:
                        Record(binding, stage + ".Potion", reward.Player, [new(Text(potion.Id.ToString()), null, null)],
                            index, group, id);
                        break;
                }
            }
            if (reward is not (CardReward or RelicReward or PotionReward)) return;
            Observe("_Ready");
            binding.Watch(__instance, Observe, reward as CardReward);
        }
        catch (Exception error) { RecordError(source, error); }
    }

    private static void Record(RunBinding binding, string source, Player player, FeedbackPlayItem[] items,
        int? offerIndex = null, ulong? offerListId = null, ulong? buttonId = null)
    {
        var run = player.RunState;
        int slot = run.GetPlayerSlotIndex(player);
        if (slot < 0 || string.IsNullOrEmpty(run.Rng.StringSeed)) return;
        var ancient = (run.CurrentRoom as EventRoom)?.CanonicalEvent as AncientEventModel;
        var room = run.CurrentRoom;
        var point = run is RunState { VisitedMapCoords.Count: > 0 } native
            ? native.VisitedMapCoords[^1] : (MegaCrit.Sts2.Core.Map.MapCoord?)null;
        bool truncated = items.Length > OfferLimit;
        var record = new FeedbackPlayRecord(source, Text(run.Rng.StringSeed)!, binding.RunId, run.CurrentActIndex + 1,
            run.TotalFloor, slot, DateTimeOffset.UtcNow, Text(player.Character.Id.ToString())!,
            run.AscensionLevel, Text(ancient?.Id.ToString()), offerIndex, offerListId,
            truncated ? items[..OfferLimit] : items, truncated, room?.GetType().Name,
            Text(room switch { CombatRoom c => c.Encounter.Id.ToString(), EventRoom e => e.CanonicalEvent.Id.ToString(), _ => null }),
            point?.col, point?.row, ++binding.Sequence, buttonId);
        lock (Recent)
        {
            if (Recent.Count == RecordLimit) Recent.Dequeue();
            Recent.Enqueue(record);
        }
        RuntimeLog.Info("playResultObservation=true;observationJson=" + RuntimeLog.SafeJson(record));
        binding.Link?.Observe(record);
    }

    private static void RecordError(string source, Exception error)
    {
        if (FailedSources.Add(source))
            RuntimeIssueLedger.Current.Record(error, "FeedbackPlayObservationFailed",
                nameof(FeedbackPlayObservation), source, "issues.capture_failed");
    }

    private static string? Text(string? value) => value is { Length: > 160 } ? value[..160] : value;
}
