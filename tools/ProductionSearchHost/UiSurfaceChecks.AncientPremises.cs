using System.Collections;
using System.Reflection;
using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.Identity;
using Godot;
using RolltheSpire2.Ui.Pages.Analysis;

internal static partial class UiSurfaceChecks
{
    private static CheckButton VisibleAncientPremise(Node page, IReadOnlyList<Button> tabs, int act, ModelKey key)
    {
        tabs[act - 1].EmitSignal(Button.SignalName.Pressed);
        string name = "AncientPremise" + key.Entry;
        if (page.FindChild(name, true, false) is null)
            ((Button)page.FindChild("AncientConditionsToggle", true, false)).EmitSignal(Button.SignalName.Pressed);
        return page.FindChild(name, true, false) is CheckButton { Disabled: false } toggle
            ? toggle : throw new InvalidOperationException("Editable Ancient premise missing: " + key);
    }

    private static async Task RunAncientPremiseChecksAsync(AnalysisPage page)
    {
        object Field(string name) => page.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!;
        DictionaryEntry[] Entries(IDictionary dictionary) => dictionary.Keys.Cast<object>()
            .Select(key => new DictionaryEntry(key, dictionary[key])).ToArray();
        var request = page.LastRequest!;
        var document = page.LastFacts!;
        var variantOwner = (SeedAncientPremiseVariants)Field("_ancientPremiseVariants");
        var variantCache = (IDictionary)typeof(SeedAncientPremiseVariants)
            .GetField("_variants", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(variantOwner)!;
        var cachedVariants = Entries(variantCache);
        var maps = Entries((IDictionary)Field("_overviewMaps"));
        var routes = Entries((IDictionary)Field("_overviewRoutes"));
        var selection = page.PreferredOpeningRouteId;
        var tabs = (List<Button>)Field("_wbTabs");
        int analyses = 0, variants = 0;
        void Analyze(AnalysisRequestDraft _) => analyses++;
        page.AnalyzeRequested += Analyze;
        try
        {
            foreach (var entry in cachedVariants)
            {
                var table = entry.Value!;
                var keys = (RolltheSpire2.Core.Identity.ModelKey[])table.GetType().GetProperty("Keys")!.GetValue(table)!;
                int act = ((ValueTuple<int, ModelKey>)entry.Key).Item1;
                VisibleAncientPremise(page, tabs, act, keys[0]);
                var mapSurface = page.FindChild($"Act{act}OverviewMap", true, false);
                for (int mask = 0; mask < 1 << keys.Length; mask++)
                {
                    var conditions = request.AncientOptionConditions;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        bool enabled = (mask & (1 << i)) != 0;
                        conditions = conditions.WithOptionEligibility(keys[i], enabled);
                        VisibleAncientPremise(page, tabs, act, keys[i]).ButtonPressed = enabled;
                    }
                    var expected = WorldPredictionEngine.Predict(Beta111Profile.Instance, document.CanonicalSeed,
                        request.Ascension, request.PlayerSlotIndex, request.Character.CharacterKey,
                        request.Authority.WorldAuthority, request.Authority.EffectAuthority, conditions);
                    var actual = page.LastFacts!.World!.Ancients.ToArray();
                    if (JsonSerializer.Serialize(actual) != JsonSerializer.Serialize(expected.Ancients) ||
                        page.LastRequest!.AncientOptionConditions != conditions ||
                        !ReferenceEquals(page.LastRequest.Authority, request.Authority))
                        throw new Exception("Ancient premise cache differs from fresh World prediction");
                    if (!ReferenceEquals(variantOwner, Field("_ancientPremiseVariants")) || variantCache.Count != cachedVariants.Length ||
                        cachedVariants.Any(variant => !ReferenceEquals(variantCache[variant.Key], variant.Value)) ||
                        !ReferenceEquals(document.Neow,page.LastFacts.Neow) || !ReferenceEquals(document.Relics,page.LastFacts.Relics) ||
                        !ReferenceEquals(document.CombatRewards,page.LastFacts.CombatRewards) ||
                        maps.Any(m => !ReferenceEquals(((IDictionary)Field("_overviewMaps"))[m.Key], m.Value)) ||
                        routes.Any(r => !ReferenceEquals(((IDictionary)Field("_overviewRoutes"))[r.Key], r.Value)) ||
                        selection != page.PreferredOpeningRouteId || analyses != 0 ||
                        !ReferenceEquals(mapSurface, page.FindChild($"Act{act}OverviewMap", true, false)))
                        throw new Exception("Ancient premise editing invalidated independent observations");
                    variants++;
                }
                foreach (var key in keys)
                {
                    request.AncientOptionConditions.TryGetOptionEligibility(key, out bool original);
                    VisibleAncientPremise(page, tabs, act, key).ButtonPressed = original;
                }
            }
            if (variants == 0) throw new Exception("Fixture did not cover Ancient premise alternatives");
            // Hold an existing map result until after a premise revision. The
            // async surface must still bind it without a fresh prediction.
            var mapCache = (IDictionary)Field("_overviewMaps");
            var (pendingAct, pendingOwner) = cachedVariants.Select(e => ((int, ModelKey))e.Key).OrderBy(pair => pair.Item1).First();
            var pendingKey = AncientOptionConditionProfile.OptionsForAncient(pendingOwner).First();
            VisibleAncientPremise(page, tabs, pendingAct, pendingKey);
            var originalMap = (Task<MapPrediction>)mapCache[pendingAct]!;
            var pending = new TaskCompletionSource<MapPrediction>(TaskCreationOptions.RunContinuationsAsynchronously);
            mapCache[pendingAct] = pending.Task;
            page.GetType().GetMethod("RenderWorkbench", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
            var revision = page.LastRequest!.RequestId;
            request.AncientOptionConditions.TryGetOptionEligibility(pendingKey, out bool originalValue);
            VisibleAncientPremise(page, tabs, pendingAct, pendingKey).ButtonPressed = !originalValue;
            pending.SetResult(await originalMap);
            for (int frame = 0; frame < 3; frame++) await page.ToSignal(page.GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
            if (page.LastRequest.RequestId == revision || page.FindChild($"Act{pendingAct}OverviewMap", true, false).GetChildCount() == 0 || analyses != 0)
                throw new Exception("Premise revision discarded an in-flight map");
            mapCache[pendingAct] = originalMap;
            VisibleAncientPremise(page, tabs, pendingAct, pendingKey).ButtonPressed = originalValue;
            tabs[1].EmitSignal(Button.SignalName.Pressed);
            Godot.GD.Print($"ANCIENT_PREMISES_PASS variants={variants};fullAnalyses={analyses};authorityAndMapsReused=true;openingPreserved=true;inFlightMap=true");
        }
        finally { page.AnalyzeRequested -= Analyze; }
    }
}
