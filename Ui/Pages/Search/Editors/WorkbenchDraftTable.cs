using System.Text.Json;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

// One editing session per mode. Editors see only active rows. The same row
// owns an unfinished selection, a suspended selection and a complete one.
// Changing the roster never requires a query or an editor import.
internal sealed class WorkbenchDraftTable
{
    internal WorkbenchDraftTable(bool party)
    {
        Party = party;
        Count = party ? 2 : 1;
        _pages.Add(_openings);
    }

    internal bool Party { get; }
    internal int Count { get; private set; }
    internal bool UseFullUnlocks { get; set; }

    private interface IPage
    {
        Action Park();
        void Resize(int count);
        void Replace();
        void WriteInputs(Utf8JsonWriter writer, int slot);
    }

    private static readonly JsonSerializerOptions InputOptions = new() { IncludeFields = true };

    private sealed class Page<T, TInputs>(Dictionary<int, T> active, Func<T, TInputs> inputs) : IPage where T : class, new()
    {
        private readonly Dictionary<int, T> _away = [];
        // Visiting an empty seat must not invalidate undo.
        private readonly T _empty = new();

        internal IEnumerable<T> Active => active.Values;
        internal IEnumerable<T> All => active.Values.Concat(_away.Values);
        internal T At(int slot)
        {
            if (!active.TryGetValue(slot, out var row)) active.Add(slot, row = new());
            return row;
        }

        public Action Park()
        {
            var present = active.ToArray();
            var away = _away.ToArray();
            Replace();
            return () =>
            {
                Replace();
                foreach (var pair in present) active.Add(pair.Key, pair.Value);
                foreach (var pair in away) _away.Add(pair.Key, pair.Value);
            };
        }

        public void Resize(int count)
        {
            foreach (int slot in active.Keys.Where(slot => slot >= count).ToArray())
                if (active.Remove(slot, out var row)) _away[slot] = row;
            foreach (int slot in _away.Keys.Where(slot => slot < count).ToArray())
                if (_away.Remove(slot, out var row)) active.Add(slot, row);
        }

        public void Replace()
        {
            active.Clear();
            _away.Clear();
        }

        public void WriteInputs(Utf8JsonWriter writer, int slot) =>
            JsonSerializer.Serialize(writer, inputs(active.GetValueOrDefault(slot, _empty)), InputOptions);
    }

    private readonly List<IPage> _pages = [];
    internal void Register<T, TInputs>(Dictionary<int, T> active, Func<T, TInputs> inputs) where T : class, new() =>
        _pages.Add(new Page<T, TInputs>(active, inputs));

    // The preference also applies to the first picker, before a reward
    // constraint exists. Clearing targets leaves it alone.
    internal sealed class Opening
    {
        public CustomOpeningCardGoal[] Goals { get; set; } = [];
        public bool? AllowAnyRewardOpening { get; set; }

        internal void Import(SearchQuery query)
        {
            Goals = query.CustomOpeningCardGoals ?? [];
            AllowAnyRewardOpening = query.OpeningRoute is null && query.HasCombatRewardConstraints
                ? query.AllowAnyCombatRewardOpening : null;
        }
    }

    private readonly Page<Opening, Opening> _openings = new([], static row => row);
    internal Opening At(int slot) => _openings.At(slot);

    internal void UseDefaultOpening()
    {
        foreach (var value in _openings.All) value.AllowAnyRewardOpening = null;
    }

    internal bool HasOpeningGoals => _openings.Active.Any(row => row.Goals.Length > 0);

    internal Action ClearOpeningGoals()
    {
        var saved = _openings.Active.Where(row => row.Goals.Length > 0)
            .Select(row => (row, row.Goals)).ToArray();
        foreach (var (row, _) in saved) row.Goals = [];
        return () => { foreach (var (row, goals) in saved) row.Goals = goals; };
    }

    // Keep the rows themselves, including uncommitted inputs and seats outside
    // the current roster. Only a new table import calls Replace on its own rows.
    internal Action Park()
    {
        int count = Count;
        bool full = UseFullUnlocks;
        var pages = _pages.Select(page => page.Park()).ToArray();
        Count = Party ? 2 : 1;
        UseFullUnlocks = false;
        return () =>
        {
            Count = count;
            UseFullUnlocks = full;
            foreach (var restore in pages) restore();
        };
    }

    internal void Resize(int count)
    {
        foreach (var page in _pages) page.Resize(count);
        Count = count;
    }

    internal void Replace(int count, bool useFullUnlocks)
    {
        foreach (var page in _pages) page.Replace();
        UseFullUnlocks = useFullUnlocks;
        Count = count;
    }

    internal void WriteInputs(Utf8JsonWriter writer)
    {
        writer.WriteStartArray();
        for (int slot = 0; slot < Count; slot++)
        {
            writer.WriteStartArray();
            foreach (var page in _pages) page.WriteInputs(writer, slot);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }
}
