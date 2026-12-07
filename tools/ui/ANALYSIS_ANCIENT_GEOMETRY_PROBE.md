# Inspect the Ancient panel in seed information

Open a seed with a known Ancient in act 2 or 3 at a logical window size of 1600 × 900. Select the act in the workbench. The inspector shows the identity and offers for the selected act. Switching acts replaces those controls. Use the same seed and select the other act for the second measurement.

In a one-off native host, wait for two layout frames after selecting the tab. On the Godot main thread, read the visible row and its children from the mounted analysis page.

```csharp
var row = page.FindChild("AncientIdentityAndOptions", true, false) as Control;
if (row is null || !row.IsVisibleInTree())
    throw new InvalidOperationException("Select an act with a visible Ancient.");

var identity = row.GetNode<Control>("AncientIdentity");
var offers = row.GetNode<Control>("AncientOffers");
GD.Print($"Ancient row={row.GetGlobalRect()} identity={identity.GetGlobalRect()} offers={offers.GetGlobalRect()}");
foreach (Control tile in offers.GetChildren().OfType<Control>().Where(tile => tile.IsVisibleInTree()))
    GD.Print($"Offer child {tile.GetIndex()} rect={tile.GetGlobalRect()}");
```

For a Chinese screenshot with three named offers, choose a seed and an act that produce all three. Capture the rendered viewport after layout. A condition editor appears for Ancients with editable qualifications. Opening it can change the row's position, so record its state with the screenshot.

The [production inspector](../../Ui/Pages/Analysis/AnalysisPage.Inspector.cs) owns these node names. The [native predictor check](../ProductionSearchHost/UiSurfaceChecks.Predictor.cs) exercises tab selection, visible conditions and translated output through `--predictor-surface-checks --analysis-model-premises`.
