using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunOperations;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Isolated native host. Only the selector and scene container are fixtures.
// Vanilla creates the stock, awaits the choice, and performs the real transform.
internal static class BlitzMerchantTransformChecks
{
    private static void Check(bool value, string why)
    {
        if (!value) throw new InvalidOperationException("BlitzMerchantTransform: " + why);
    }

    public static async Task<int> RunAsync()
    {
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("BlitzMerchantTransform", "");
        string version = runtime.Detection.NormalizedVersion;
        bool available = MerchantRuntimeBinding.BlitzCardTransform != null;
        Check(OperationPredictionCatalog.ById.ContainsKey(OperationPredictionCatalog.BlitzTransform) == available,
            "settings follow the installed stock type");
        if (!available)
        {
            Console.WriteLine("BLITZ_MERCHANT_TRANSFORM " + version + " no stock type");
            return 0;
        }
        var harmony = new Harmony("rt2.merchant.transform.fixture." + Guid.NewGuid().ToString("N"));
        TestMode.IsOn = true;
        typeof(ModRuntime).GetProperty("Snapshot")!.SetValue(null, runtime);
        new SearchWorkspace(OS.GetUserDataDir(), false).SetOperationPredictionEnabled(true);
        try
        {
            Check(StartupPatchInstallation.Install(harmony, "OperationObservation", PredictorOperationCapture.Install),
                "observers installed");
            await Verify("000000001234", "ROYAL_GAMBLE", version);
            await Verify("000000000013", "ORBIT", version);
            Console.WriteLine("BLITZ_MERCHANT_TRANSFORM passed " + version);
            return 0;
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    private static void Set(object target, string name, object value)
    {
        var property = AccessTools.Property(target.GetType(), name);
        if (property == null) AccessTools.Field(target.GetType(), name).SetValue(target, value);
        else property.SetValue(target, value);
    }

    private static async Task Verify(string seed, string expected, string version)
    {
        var player = Player.CreateForNewRun<Regent>(UnlockState.all, 1);
        var mode = Enum.Parse<GameMode>("Blitz");
        var run = NativeGameFixture.CreateRun([player], seed, mode);
        LocalContext.NetId = player.NetId;
        var manager = RunManager.Instance;
        Set(manager, "State", run);
        Set(manager, "AscensionManager", Activator.CreateInstance(typeof(AscensionManager), mode, 0)!);
        var stack = AccessTools.Property(typeof(RunManager), "CardSelectorStack");
        stack?.SetValue(manager, Activator.CreateInstance(stack.PropertyType, run));
        run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(player.UnlockState), run.Rng.UpFront);
        player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
        manager.GenerateRooms();
        var initialCards = player.Deck.Cards.ToArray();
        var strike = initialCards.OfType<StrikeRegent>().First();
        var room = new MerchantRoom();
        run.PushRoom(room);
        var inventory = (MerchantInventory)typeof(MerchantInventory).GetMethod("CreateForBlitzMerchant")!.Invoke(null, [player])!;
        using var roomInventory = NativeGameFixture.UseRoomInventory(run, room, inventory);
        var entry = MerchantRuntimeBinding.Entries(inventory).Single(e => e.GetType() == MerchantRuntimeBinding.BlitzCardTransform);
        var game = new NGame();
        var scenes = new NSceneContainer();
        var native = new NRun();
        var ui = new NGlobalUi();
        var overlay = new NOverlayStack();
        Set(game, "RootSceneContainer", scenes);
        Set(scenes, "CurrentScene", native);
        Set(native, "GlobalUi", ui);
        Set(native, "_state", run);
        Set(ui, "Overlays", overlay);
        var overlays = (System.Collections.IList)AccessTools.Field(typeof(NOverlayStack), "_overlays").GetValue(overlay)!;
        typeof(NGame).GetProperty("Instance")!.SetValue(null, game);
        string State() => JsonSerializer.Serialize(new { player = player.ToSerializable(), rng = run.Rng.ToSerializable(),
            entry.IsStocked }, new JsonSerializerOptions { IncludeFields = true });
        try
        {
            await Select(cancel: true);
            await Select(cancel: false);
        }
        finally
        {
            typeof(NGame).GetProperty("Instance")!.SetValue(null, null);
            overlay.Free(); ui.Free(); native.Free(); scenes.Free(); game.Free();
        }

        async Task Select(bool cancel)
        {
            var screen = new NDeckTransformSelectScreen();
            var view = new NTransformPreview();
            screen.AddChild(view);
            Set(screen, "_transformPreview", view);
            overlays.Add(screen);
            try
            {
                Check(PredictorOperationCapture.ActiveBlitzTransform(player) == null, "an unrelated picker is not a shop choice");
                using var selector = NativeGameFixture.UseSelector(new SuspendedSelector(screen));
                string initial = State();
                var purchase = (Task<bool>)MerchantRuntimeBinding.Purchase.Invoke(entry, BindingFlags.DoNotWrapExceptions,
                    null, [inventory, false], null)!;
                if (purchase.IsFaulted) await purchase;
                Check(!purchase.IsCompleted && PredictorOperationCapture.ActiveBlitzTransform(player) == screen, "bound the native purchase");
                var snapshot = PredictorOperationCapture.Capture(run, version, screen);
                var id = PredictorLiveRunCapture.Id(strike);
                var waiting = PredictorOperation.Preview(snapshot, []).Waiting;
                Check(waiting.Cancelable && waiting.Selection.CandidateCardIds.Contains(id), "actual cancelable candidates");
                var hover = CardTargetOperationForecast.Build(snapshot, id);
                Check(hover.Source == TransformSelectionForecast.BlitzMerchant && hover.Faults.IsEmpty &&
                    hover.Branches.Single().Sections.First().CardGroups.Single().Cards.Single().Key.Entry == expected,
                    "hover " + expected);
                var shown = OperationForecastProjection.Project(hover);
                Check(OperationPredictionPolicy.SourceFeature(shown.Source) == OperationPredictionCatalog.BlitzTransform &&
                    OperationDisplayPolicy.TransformOnly(shown) && !OperationDisplayPolicy.HiddenSource(shown.Source),
                    "selection uses its own setting and shows the transformed face");
                Check(TransformConfirmationPreview.IsSupported(view), "confirmation belongs to this purchase");
                var selection = PredictorOperationCapture.Read<HashSet<CardModel>>(screen, "_selectedCards");
                selection.Add(strike);
                IEnumerable<CardTransformation> preview = [new(strike)];
                var labels = TransformConfirmationPreview.Prepare(view, ref preview);
                Check(labels.IsEmpty && preview.Single().Replacement?.Id.Entry == expected, "confirmed face matches hover");
                Check(State() == initial && !purchase.IsCompleted && selection.SetEquals([strike]),
                    "reading the forecast leaves the run, choice and purchase untouched");
                PredictorOperationCapture.Read<TaskCompletionSource<IEnumerable<CardModel>>>(screen, "_completionSource")
                    .SetResult(cancel ? [] : [strike]);
                Check(await purchase == !cancel && PredictorOperationCapture.ActiveBlitzTransform(player) == null, "selection settled");
                if (cancel) Check(State() == initial, "cancellation preserves the stock and streams");
                else Check(!entry.IsStocked && !player.Deck.Cards.Contains(strike) && player.Deck.Cards.Count == initialCards.Length &&
                    player.Deck.Cards.Except(initialCards).Single().Id.Entry == expected, "actual vanilla replacement");
                Console.WriteLine($"BLITZ_MERCHANT {seed} cancel={cancel} expected={expected} actual={string.Join(',',player.Deck.Cards.Select(c=>c.Id.Entry))}");
            }
            finally { overlays.Clear(); screen.Free(); }
        }
    }

    private sealed class SuspendedSelector(NDeckTransformSelectScreen screen) : MegaCrit.Sts2.Core.TestSupport.ICardSelector
    {
        public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
        {
            Set(screen, "_cards", options.ToArray());
            Set(screen, "_prefs", new CardSelectorPrefs(CardSelectorPrefs.TransformSelectionPrompt, minSelect, maxSelect)
                { Cancelable = true });
            return screen.CardsSelected();
        }
        public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options,
            IReadOnlyList<CardRewardAlternative> alternatives) => throw new NotSupportedException();
    }
}
