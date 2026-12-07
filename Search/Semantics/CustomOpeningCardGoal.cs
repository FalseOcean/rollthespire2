using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Search.Semantics;

public sealed record CustomOpeningCardMinimum(ModelKey Card, int Minimum);

/// <summary>All minima describe one legal selection. Null source sums the cards obtained from the enabled opening actions.</summary>
public sealed record CustomOpeningCardGoal(string? Source, bool CandidatesOnly,
    CustomOpeningCardMinimum[] Cards, int MinimumRare = 0);
