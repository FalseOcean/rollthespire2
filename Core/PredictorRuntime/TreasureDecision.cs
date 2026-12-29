using System.Numerics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.PredictorRuntime;

// Only contested completions count. Zero means nobody can still contest.
// One bit per offered slot. The target bit witnesses a win, other bits
// witness the specific single consolation in at least one losing completion.
internal sealed record TreasureDecision(int Self, int Target, int[] Votes, string[] Keys,
    PredictorOperationEventRng Cursor, RngSemanticProfileId Profile)
{
    internal const int Pending = -1;

    // Hover replaces the local ballot, including an unacknowledged change.
    internal bool SameScenario(TreasureDecision other) =>
        Self == other.Self && Target == other.Target && Cursor == other.Cursor && Profile == other.Profile &&
        Keys.SequenceEqual(other.Keys) && Votes.Length == other.Votes.Length &&
        !Votes.Where((vote, seat) => seat != Self && vote != other.Votes[seat]).Any();

    internal int Outcomes(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int n = Votes.Length;
        if (n is < 2 or > 8 || Keys.Length != n || Self < 0 || Self >= n || Target < 0 || Target >= n ||
            Votes.Any(v => v < Pending || v >= n) ||
            (Cursor.S0 | Cursor.S1 | Cursor.S2 | Cursor.S3) == 0)
            throw new ArgumentException("Invalid ordinary treasure vote");
        int me = 1 << Self, target = 1 << Target, pending = 0, upper = (1 << n) - 1;
        var fixedSeats = new int[n];
        for (int seat = 0; seat < n; seat++)
        {
            int slot = seat == Self ? Target : Votes[seat];
            if (slot == Pending) pending |= 1 << seat;
            else
            {
                fixedSeats[slot] |= 1 << seat;
                if (slot != Target) upper &= ~(1 << slot);
            }
        }

        var rng = Xoshiro256StarStar.FromState(Cursor.S0, Cursor.S1, Cursor.S2, Cursor.S3, Cursor.Calls);
        var moves = new List<int>();
        var fights = new Dictionary<(int, int), (int Winner, int End)>();
        (int Winner, int End) Fight(int start, int seats)
        {
            if ((seats & (seats-1)) == 0) return (seats, start);
            if (fights.TryGetValue((start,seats), out var hit)) return hit;
            int pos = start, alive = seats;
            Span<int> hands = stackalloc int[3];
            while ((alive & (alive-1)) != 0)
            {
                token.ThrowIfCancellationRequested();
                hands.Clear();
                for (int left = alive; left != 0; left &= left-1)
                {
                    if (pos == moves.Count) moves.Add(rng.NextInt(3));
                    hands[moves[pos++]] |= left & -left;
                }
                for (int i = 0; i < 3; i++)
                    if (hands[(i+1)%3] != 0 && hands[(i+2)%3] == 0) alive &= ~hands[i];
            }
            return fights[(start,seats)] = (alive,pos);
        }

        var order = Enumerable.Range(0,n).ToArray();
        if (Profile != RngSemanticProfileId.Modern113)
            Array.Sort(order, (a,b) => string.CompareOrdinal(Keys[a], Keys[b]));
        var prizes = new Dictionary<(int,int),int[]>();
        int Prize(int offset, int empty, int rank)
        {
            if (!prizes.TryGetValue((offset,empty), out var slots))
            {
                slots = order.Where(i => (empty & (1 << i)) != 0).ToArray();
                var shuffle = Xoshiro256StarStar.FromState(Cursor.S0, Cursor.S1, Cursor.S2, Cursor.S3, Cursor.Calls);
                shuffle.Advance(offset);
                shuffle.UnstableShuffle(slots, Profile);
                prizes.Add((offset,empty),slots);
            }
            return 1 << slots[rank];
        }

        // Earlier losers matter only by how many precede us in seat order.
        // Equal prefixes have identical continuations, including the final shuffle.
        var visited = new HashSet<(int,int,int,int,int)>();
        int found = 0;
        void Visit(int slot, int free, int offset, int empty, int rank)
        {
            token.ThrowIfCancellationRequested();
            if (slot == n) { found |= Prize(offset,empty,rank); return; }
            if (!visited.Add((slot,free,offset,empty,rank))) return;
            for (int subset = free;; subset = (subset-1) & free)
            {
                int seats = fixedSeats[slot] | subset;
                // A solo pickup is not a won fight. Here subset must be zero,
                // the last subset of this prefix, so no later votes can join.
                if (seats == me) break;
                var (winner,end) = Fight(offset,seats);
                if (winner == me) found |= target;
                else Visit(slot+1, free ^ subset, end, seats == 0 ? empty | (1 << slot) : empty,
                    rank + BitOperations.PopCount((uint)(seats & ~winner & (me-1))));
                if (found == upper || subset == 0 || slot == n-1) break;
            }
        }
        Visit(0,pending,0,0,0);
        return found;
    }
}
