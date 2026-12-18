namespace RolltheSpire2.Ui.Pages.Search.Editors;

// Shared rows are not keyed by seat. Move these with their owning tables so
// the next environment cannot edit a parked map, queue or shared selection.
internal sealed partial class ActInformationSearchEditor
{
    internal Action ParkMaps()
    {
        var rows = _drafts.ToArray();
        _drafts.Clear();
        return () =>
        {
            _drafts.Clear();
            foreach (var pair in rows) _drafts.Add(pair.Key, pair.Value);
        };
    }
}

internal sealed partial class EventSearchEditor
{
    internal Action ParkSharedEvents()
    {
        var queue = _partyQueue.ToArray();
        var prefix = (_partyUnknownPrefix.EventCount, _partyUnknownPrefix.MonsterCount);
        _partyQueue.Clear();
        _partyUnknownPrefix.EventCount = _partyUnknownPrefix.MonsterCount = 0;
        return () =>
        {
            _partyQueue.Clear();
            _partyQueue.AddRange(queue);
            (_partyUnknownPrefix.EventCount, _partyUnknownPrefix.MonsterCount) = prefix;
        };
    }
}

internal sealed partial class AncientSearchEditor
{
    internal Action ParkSharedAncients()
    {
        var selected = _partyIdentities.SelectMany(mode =>
            mode.Select(pair => (mode, act: pair.Key, saved: pair.Value))).ToArray();
        bool advanced = _partyAdvanced;
        _partyAdvanced = false;
        foreach (var (mode, act, _) in selected) mode[act] = [];
        return () =>
        {
            _partyAdvanced = advanced;
            foreach (var (mode, act, saved) in selected) mode[act] = saved;
        };
    }
}

internal sealed partial class RelicSequenceSearchEditor
{
    internal Action ParkChests()
    {
        var slots = _partyChest.TreasureSlots;
        var tabs = (_treasurePage, _partyTreasurePage);
        _treasurePage = _partyTreasurePage = true;
        _partyChest.TreasureSlots = new Core.Identity.ModelKey?[slots.Length];
        return () =>
        {
            _partyChest.TreasureSlots = slots;
            (_treasurePage, _partyTreasurePage) = tabs;
        };
    }
}
