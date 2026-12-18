using Godot;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private const string CrystalText = "predictor.events.crystal.";

    private void OfferCrystalPreview(Node area, EventResultSearchCondition[] goals, int branch)
    {
        var button = WAction(CrystalText + "show");
        button.Name = "CrystalSearchSolve" + branch;
        var body = WColumn();
        body.Name = "CrystalSearchPreview" + branch;
        body.Hide();
        area.AddChild(button);
        area.AddChild(body);
        button.Pressed += () =>
        {
            if (button.Disabled) return;
            if (body.GetChildCount() > 0)
            {
                body.Visible = !body.Visible;
                button.Text = Text(body.Visible ? "predictor.collapse" : CrystalText + "show");
                if (body.Visible) RevealReportRow(body);
                return;
            }
            Solve();
        };

        async void Solve()
        {
            if (LastRequest is not { } request || !TryGetProjectionRoot(out ulong root))
            {
                body.AddChild(WNote(Text(CrystalText + "unknown")));
                body.Show();
                button.Text = Text("predictor.collapse");
                return;
            }
            button.Disabled = true;
            button.Text = Text(CrystalText + "busy");
            using var cancel = new CancellationTokenSource();
            button.TreeExiting += cancel.Cancel;
            bool CanPublish() => !cancel.IsCancellationRequested && IsInstanceValid(button) && button.IsInsideTree()
                && IsInstanceValid(body) && body.IsInsideTree() && ReferenceEquals(LastRequest, request);
            var authority = request.Authority;
            string seed = LastFacts!.CanonicalSeed;
            try
            {
                var result = await Task.Run(() =>
                    CrystalSphereSearchEvaluator.Preview(goals, root, authority, cancel.Token), cancel.Token);
                if (!CanPublish()) return;
                if (result.Witness is { } witness) RenderCrystalPreview(body, goals, root, witness);
                else body.AddChild(WNote(Text(CrystalText + (result.Verdict == SearchDisposition.NoMatch ? "miss" : "unknown"))));
                body.Show();
                button.Text = Text("predictor.collapse");
                RevealReportRow(body);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception error)
            {
                RuntimeIssueLedger.Current.Record(error, "CrystalSearchPreviewFailed", nameof(AnalysisPage),
                    "OfflineCrystalSearch", CrystalText + "unknown",
                    correlationId: $"seed={seed};slot={request.PlayerSlotIndex};branch={branch};request={request.RequestId.Serialized}");
                if (!CanPublish()) return;
                WClear(body);
                body.AddChild(WNote(Text(CrystalText + "unknown")));
                var retry = WAction("predictor.map.retry_prediction");
                retry.Pressed += () => { WClear(body); body.Hide(); Solve(); };
                body.AddChild(retry);
                body.Show();
                button.Text = Text("predictor.collapse");
            }
            finally
            {
                if (IsInstanceValid(button))
                {
                    button.TreeExiting -= cancel.Cancel;
                    button.Disabled = false;
                }
            }
        }
    }

    private void RenderCrystalPreview(VBoxContainer body, EventResultSearchCondition[] goals, ulong root,
        CrystalSphereSeedWitness witness)
    {
        var request = LastRequest!;
        var names = _contentNames!;
        string Format(string key, params object[] args) => _uiText!.Format(CrystalText + key, args);
        string Card(string entry) => names.Resolve(new ModelKey("CARD", entry), GameContentKind.Card);
        var lines = new List<string>();
        if (witness.Steps.Length == 6) lines.Add(Format("debt", Card("DEBT")));
        else if (Beta111EventOptionResultProjector.Project(root, request.PlayerSlotIndex, "CRYSTAL_SPHERE",
                     request.Authority.VersionResolution.SemanticProfileId).FirstOrDefault()?.GoldAmount is { } cost)
            lines.Add(_uiText!.Format("predictor.event.stable.cost", cost));
        if (witness.Rewards.Any(r => r.Kind == "CURSE")) lines.Add(Format("curse", Card("DOUBT")));
        for (int i = 0; i < witness.Steps.Length; i++)
        {
            var move = witness.Steps[i];
            lines.Add(Format("step", i + 1, Text("predictor.crystal." + move.Tool), move.Y + 1, move.X + 1));
        }
        foreach (var rarity in witness.Rewards.SelectMany(r => r.RelicRolls))
            lines.Add(Format("roll", EventOpportunityPresentation.Rarity(_uiText!, rarity)));

        // RewardsSet groups card rewards together. Number only card rewards,
        // keep the reroll sequence and take from the bottom so indices survive.
        if (!witness.CardTakes.IsEmpty)
        {
            var slots = witness.Rewards.Where(r => r.Kind.StartsWith("CARD_", StringComparison.Ordinal))
                .SelectMany(r => Enumerable.Range(0, r.Copies).Select(copy => (r.ItemIndex, copy)))
                .Select((slot, i) => (slot, index: i + 1)).ToDictionary(item => item.slot, item => item.index);
            lines.Add(Text(CrystalText + "order"));
            if (!witness.CardRerolls.IsEmpty)
                lines.Add(Format("reroll", string.Join(" → ", witness.CardRerolls.Select(r => slots[(r.ItemIndex, r.SubscriptionIndex)]))));
            foreach (var take in witness.CardTakes.OrderByDescending(t => slots[(t.ItemIndex, t.SubscriptionIndex)]))
                lines.Add(Format("take", slots[(take.ItemIndex, take.SubscriptionIndex)], names.Resolve(take.Card, GameContentKind.Card)));
        }

        var entry = EventEligibilityPresentation.Describe(_uiText!, request.Authority.ProfileId,
            request.Authority.VersionResolution.SemanticProfileId, goals[0].TargetKey, request.PlayersCount);
        string scope = (entry is null ? "" : entry.Text + " ") + Text(CrystalText + "scope");
        body.AddChild(WNote(scope));
        var panel = new HBoxContainer();
        panel.AddThemeConstantOverride("separation", 14);
        body.AddChild(panel);
        panel.AddChild(CrystalCenters(witness));
        var instructions = WNote(string.Join("\n", lines));
        instructions.Name = "CrystalSearchInstructions";
        panel.AddChild(instructions);
        string header = $"{LastFacts!.CanonicalSeed} · {request.Authority.GameVersion} · " +
            $"{names.Resolve(request.Character.CharacterKey, GameContentKind.Character)} A{request.Ascension} · " +
            $"P{request.PlayerSlotIndex + 1}/{request.PlayersCount}";
        var text = string.Join("\n", new[] { header }.Concat(goals.Select(goal =>
            EventOpportunityPresentation.DescribeResult(_uiText!, names, goal))).Append(scope).Concat(lines));
        var copy = WAction(CrystalText + "copy");
        copy.Name = "CrystalSearchCopy";
        copy.Pressed += () => { DisplayServer.ClipboardSet(text); copy.Text = Text(CrystalText + "copied"); };
        body.AddChild(copy);
    }

    private Control CrystalCenters(CrystalSphereSeedWitness witness)
    {
        const int side = PredictorCrystalBoard.Side, pitch = 22;
        var board = new Control
        {
            Name = "CrystalSearchBoard", CustomMinimumSize = Vector2.One * (side * pitch),
            MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkBegin
        };
        board.Draw += () =>
        {
            var size = Vector2.One * (pitch - 2);
            var line = _palette.Color(_palette.Line);
            var fill = _palette.Color(_palette.Selected);
            var ink = _palette.Color(_palette.Canvas);
            var font = ThemeDB.FallbackFont;
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                if ((PredictorCrystalBoard.InitialFog & PredictorCrystalBoard.Bit(x, y)) != 0)
                    board.DrawRect(new Rect2(new Vector2(x, y) * pitch, size), line);
            for (int i = 0; i < witness.Steps.Length; i++)
            {
                var move = witness.Steps[i];
                var pos = new Vector2(move.X, move.Y) * pitch;
                board.DrawRect(new Rect2(pos, size), fill);
                board.DrawString(font, pos + new Vector2(0, 16), (i + 1).ToString(),
                    HorizontalAlignment.Center, size.X, 16, ink);
            }
        };
        return board;
    }
}
