using Godot;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private readonly CardCollectionStore? _cardCollections;
    private readonly IGameIconResolver _collectionIcons = new ReflectionGameIconResolver("card-collections");
    private CardCollectionEditorOverlay? _collectionEditor;
    private Button? _newCardCollection, _returnFromCollections;
    private string _selectedCollection = "";
    private CardCollectionSnapshot[] _visibleCollections = [];
    private bool _collectionReturnToSearch;
    internal event Action? CardCollectionReturnRequested;

    private void AttachCardCollectionEditor(Control shell)
    {
        if (_cardCollections is null) return;
        _collectionEditor = new();
        var tooltips = AnchoredTooltipHost.CreateDefault();
        AddChild(tooltips);
        UiTooltip.AttachScope(this, tooltips, shell);
        UiTooltip.AttachScope(_collectionEditor, this);
        shell.AddChild(_collectionEditor);
        _collectionEditor.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _collectionEditor.Cancelled += EndModal;
        _collectionEditor.SaveRequested += (id, name, cards) =>
        {
            try
            {
                CardCollectionSnapshot saved = _cardCollections.Save(id, name, cards);
                _selectedCollection = saved.Id;
                _collectionEditor.CloseCommitted();
                EndModal();
                ClearFilter();
                RefreshEntries();
                if (id is not null)
                    ShowReceipt(_labels.Get("library.collection.saved"));
                else HideReceipt();
            }
            catch (Exception ex)
            {
                RecordLibraryIssue(ex, "SaveCardCollection");
                _collectionEditor.ShowIssue(_labels.Get("library.collection.save_failed"));
            }
        };
    }

    internal void OpenCardCollection(string? id, bool returnToSearch = false)
    {
        _collectionReturnToSearch = returnToSearch;
        if (id is not null) _selectedCollection = id;
        ShowSection(LibrarySection.CardCollections);
        RefreshEntries();
        if (id is not null)
        {
            _cardCollections!.Refresh();
            if (_cardCollections.TryGet(id, out var collection)) EditCardCollection(collection);
            else ShowIssue(_labels.Get("library.collection.snapshot_retained"));
        }
    }

    private void EditCardCollection(CardCollectionSnapshot? source, bool copy = false)
    {
        if (_collectionEditor is null) return;
        BeginModal();
        try { _collectionEditor.Open(_language, source, copy); }
        catch (Exception ex)
        {
            _collectionEditor.CloseCommitted();
            EndModal();
            RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex,
                "CardCollectionEditorFailed", nameof(SeedLibraryCanvas), "OpenCardCollection", "issues.library_failed");
            ShowIssue(IssueText("issues.collection_open_failed"), ex.ToString());
        }
    }

    private IEnumerable<bool> PresentCardCollectionList()
    {
        if (_cardCollections is null) { _visibleCollections = []; yield break; }
        _cardCollections.Refresh();
        _visibleCollections = _cardCollections.GetAll().Where(c => Matches(c.Name))
            .OrderByDescending(c => c.UpdatedAtUtc).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToArray();
        if (!_visibleCollections.Any(c => c.Id == _selectedCollection))
            _selectedCollection = _visibleCollections.FirstOrDefault()?.Id ?? "";
        var issues = _cardCollections.LoadIssues;
        ShowLoadNotice(issues.Count > 0 ? IssueText("issues.collection_load_failed") : "", issues);
        foreach (var collection in _visibleCollections)
        {
            AddListItem(collection.Id, collection.Name,
                _labels.Format("library.cards", collection.Cards.Count),
                collection.Id == _selectedCollection,
                () => { _selectedCollection = collection.Id; SelectDetail(); });
            yield return true;
        }
    }

    private IEnumerable<bool> PresentCardCollectionDetail()
    {
        var selected = _visibleCollections.FirstOrDefault(c => c.Id == _selectedCollection);
        if (selected is null)
        {
            EmptyDetail(_labels.Get("library.collection.empty"));
            yield break;
        }
        var actions = DetailHeading(selected.Name,
            _labels.Format("library.collection.count_rules", selected.Cards.Count));
        AddAction(actions, _labels.Get("library.edit_collection"), () => EditCardCollection(selected), true).Name = "EditCardCollection";
        AddAction(actions, _labels.Get("library.duplicate"), () => EditCardCollection(selected, copy: true)).Name = "DuplicateCardCollection";
        AddDeleteAction(ManagementActions(), () => ConfirmDeleteCardCollection(selected)).Name = "DeleteCardCollection";
        yield return true;
        foreach (var card in selected.Cards)
        {
            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 10);
            var descriptor = _collectionIcons.Resolve(card, GameContentKind.Card, IconVariant.Small);
            if (descriptor.Texture is { } texture)
                row.AddChild(new TextureRect { Texture = texture, CustomMinimumSize = new(24, 24),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
            string name = _names.Resolve(card, GameContentKind.Card);
            row.AddChild(Text(name, 17));
            UiTooltip.BindItem(row, card, GameContentKind.Card, name);
            _detail.AddChild(row);
            yield return true;
        }
    }

    private void ConfirmDeleteCardCollection(CardCollectionSnapshot collection)
    {
        if (_confirmation is null || _cardCollections is null) return;
        _confirmed = () =>
        {
            try
            {
                if (!_cardCollections.Delete(collection.Id)) throw new IOException("CardCollectionMissing");
                HideReceipt();
            }
            catch (Exception error)
            {
                RecordLibraryIssue(error, "DeleteCardCollection");
                ShowIssue(_labels.Get("library.collection.delete_failed"), error.ToString());
            }
            RefreshEntries();
        };
        BeginModal();
        _confirmation.Open(_labels.Get("library.delete_collection"),
            _labels.Format("library.collection.confirm_delete", collection.Name),
            _labels.Get("library.delete"), _labels.Get("library.cancel"));
    }
}
