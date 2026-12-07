namespace RolltheSpire2.Core.PredictorRuntime;

internal enum CrystalLanguageNegativeKind { None, RewardDomain, Geometry, OrderedQuery }
internal sealed record CrystalGeometryMemoProfile(int DeadEntries,long DeadHits,long DeadCapacityMisses,
    int WordEntries,long WordHits,long WordCapacityMisses)
{
    public long AbstractMemoSuppressedByWordHits { get; init; }
}
internal sealed record CrystalGoalSearchResult(CrystalOffsetVerdict Verdict,PredictorCrystalSolution? Plan,
    int RewardStates,long Recipes,long GeometryNodes,long VerifiedWords,long PaddingUnknown,double Seconds,int Batches=0,
    int LanguageNodes=0,int LanguageRoots=0,double CompileSeconds=0,int LanguagePruned=0,
    CrystalLanguageNegativeKind NegativeKind=CrystalLanguageNegativeKind.None,bool NegativeCacheHit=false,
    bool RootCardSlotsRejected=false)
{
    public CrystalLanguageCompilationProfile? CompilationProfile { get; init; }
    public CrystalGeometryMemoProfile? GeometryMemoProfile { get; init; }
}
