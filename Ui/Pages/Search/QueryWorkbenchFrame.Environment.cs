using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    // Preserve hand-edited lobby settings within the current opening. Disk drafts omit transient lobby state.
    private readonly Dictionary<SeedSearchEnvironment, WorkbenchSearchDraft> _environmentDrafts = [];

    internal void SaveEnvironmentDraft(SeedSearchEnvironment previous)
    {
        if (!_restored || _loadFailed || previous == SeedSearchEnvironment.Ordinary &&
            !RolltheSpire2.Infrastructure.Snapshots.OrdinarySearchData.TryGet(_runtime.Detection.NormalizedVersion, out _)) return;
        var draft = CaptureDraft().WithoutCapturedAuthority() with { Environment = previous };
        _persistence.SaveWorkbench(draft);
        _environmentDrafts[previous] = draft;
    }

    internal void RestoreEnvironmentDraft(SeedSearchEnvironment selected)
    {
        _boundEditorFreshness = null;
        _analysisKey = _editorPartyKey = _lastSaved = "";
        _restoredCaptureStamp = null;
        _showResults = false;
        _loadFailed = false;
        _restoreFailure = "";
        _persistence.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(_runtime, selected));
        try
        {
            if (!_environmentDrafts.TryGetValue(selected, out var draft))
            {
                var saved = _persistence.LoadWorkbench(selected);
                if (saved is not null) draft = PrepareSavedEditorParty(saved);
                else draft = InitialEnvironmentDraft(selected);
            }
            RestoreDraft(draft with { Environment = selected }, render: false);
        }
        catch (Exception error)
        {
            _loadFailed = true;
            _restoreFailure = error.Message;
            if (_restoreFailure != "integration.draft_read_unavailable")
                _persistence.RecordPresentationFailure(error, "WorkbenchRestore");
        }
    }

    private WorkbenchSearchDraft InitialEnvironmentDraft(SeedSearchEnvironment selected)
    {
        var other = selected == SeedSearchEnvironment.Ordinary ? SeedSearchEnvironment.Compatible : SeedSearchEnvironment.Ordinary;
        if (_environmentDrafts.TryGetValue(other, out var previous) && previous.Query.CustomRun is not { ChangesRules: true })
        {
            var catalogs = SeedSearchEnvironmentInputs.Catalogs(selected, _runtime);
            var resolution = SearchPresetCompatibilityResolver.Resolve(previous.ToPresetIntent(), catalogs.Content, catalogs.Encounters);
            if (resolution is { CanLoad: true, Draft: { } intent })
                return BindPresetEnvironment(intent with { UseFullUnlocks = selected == SeedSearchEnvironment.Ordinary }, selected);
        }
        return new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, _soloAscension, SearchQuery.Empty,
            AncientOptionConditionProfile.BroadDefault) { Environment = selected, UseFullUnlocks = selected == SeedSearchEnvironment.Ordinary };
    }
}
