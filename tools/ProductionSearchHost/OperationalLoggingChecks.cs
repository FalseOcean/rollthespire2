using System.Reflection;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Infrastructure.Snapshots;


internal static class OperationalLoggingChecks
{
    internal static async Task RunAsync(bool simulateIoFailure)
    {
        int checks=0;
        void Check(bool pass,string name) { checks++; if(!pass)throw new InvalidOperationException(name); }
        using var scope=Log.SearchScope("logging-check-session");
        Log.Info("loggingCheckDefault=true");
        Log.Detail("loggingCheckDetail=true");
        await Task.WhenAll(Enumerable.Range(0,4).Select(i=>Task.Run(()=> {
            for(int n=0;n<20;n++) Log.TryBackgroundInfo($"loggingCheckWorker=true;worker={i};n={n}");
        })));
        Log.Flush();
        string text=ReadLiveLog();
        Check(text.Contains("loggingCheckDefault=true;logSession=logging-check-session"),"correlated default file evidence");
        Check(text.Contains("loggingCheckDetail=true")==Log.DetailEnabled,"detail opt-in persisted");
        Check(text.Split('\n').Count(l=>l.Contains("loggingCheckWorker=true") && l.Contains("logSession=logging-check-session"))==80,"worker events complete and correlated");
        Exception fault;
        try { throw new InvalidOperationException("OuterFixture",new IOException("InnerFixture")); }
        catch(Exception ex){fault=ex;}
        Log.Fault("searchFault=true;phase=LoggingFixture;plan=fixture;safeCursor=123",fault);
        Log.Flush();
        text=ReadLiveLog();
        Check(text.Contains("InnerFixture") && text.Contains("exceptionJson=") && text.Contains("OperationalLoggingChecks"),"full inner exception and stack persisted");
        if(simulateIoFailure)
        {
            // Test-only injection in the existing sink, never a production path override.
            var field=Log.Store.GetField("_writer",BindingFlags.Static|BindingFlags.NonPublic)!;
            var original=field.GetValue(null);
            var broken=new StreamWriter(new BrokenStream());
            field.SetValue(null,broken);
            try {
                Check(!Log.TryBackgroundWarning("loggingInjectedIoFailure=true"),"file failure isolated");
                Log.TryBackgroundWarning("loggingInjectedIoFailure=true");
                Check(Log.LastFailureCode.Contains("OperationalLog"),"failure observable");
            } finally {field.SetValue(null,original); try {broken.Dispose();} catch {}}
        }
        Log.Info($"loggingChecks=PASS;checks={checks};detail={Log.DetailEnabled};ioFailure={simulateIoFailure}");
        Log.Flush();
    }
    internal static ProductionSearchSession CreateFaultSession(PreparedSearch request, bool cpuFault, bool cpuOnly)
    {
        if (request.RunOptions.SkipExactValidation)
            throw new ArgumentException("Fault recovery checks require Exact validation", nameof(request));
        string scopeId = cpuFault ? "logging-cpu-fault-check" : "logging-exact-fault-check";
        using var scope = Log.SearchScope(scopeId);
        ProductionSearchReplay.LogSessionWorkload(request, scopeId);
        var plan=RolltheSpire2.Search.FamilyExecution.FamilyExecutionCoordinator.Plan(request, gpuAvailable: cpuFault || cpuOnly ? false : null);
        var eta=RolltheSpire2.Search.FamilyExecution.FamilySearchEtaProjectorV1.Project(RolltheSpire2.Search.Compilation.SearchEstimationPreparation.ForRun(request, plan), plan);
        if(cpuFault)
        {
            var families=plan.OrderedFamilies;
            var cpu=families.First(f=>!f.UsesGpu);
            var factory=cpu.CreateExecution!;
            var fault=cpu with { CreateExecution=(body,services)=> {
                var runtime=factory(body,services);
                runtime.GetType().GetField("_matches",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(runtime,
                    (Func<ulong,bool>)(_=>throw new InvalidOperationException("CpuSelectedFaultFixture")));
                return runtime;
            }};
            plan=RolltheSpire2.Search.FamilyExecution.FamilyPlanner.InOrder(families.Select(f=>ReferenceEquals(f,cpu)?fault:f).ToArray());
            return new(request,plan,eta,65536,64,null,"",failOnPhysicalRecovery:true);
        }
        int first = 1;
        return new(request,plan,eta,16777216,64,null,"",failOnPhysicalRecovery:true,
            exactEvaluator:(model,input) =>
            {
                if (Interlocked.Exchange(ref first, 0) == 1)
                    throw new InvalidOperationException("LoggingExactFaultFixture");
                return ProductionExactSearchEvaluator.EvaluateCandidate(model, input);
            });
    }

    internal static void CheckRecoveredFault(PreparedSearch request, SearchProgressSnapshot progress,
        SearchContinuationSnapshot saved, bool cpuFault)
    {
        if (progress.State != SearchRunState.Completed || progress.FailureCode.Length != 0)
            throw new InvalidOperationException($"Fault fixture did not complete: {progress.State} {progress.FailureCode}");
        if (cpuFault)
        {
            if (progress.PendingCandidateCount != 0 || saved.PendingCandidates.Count != 0 ||
                !progress.ExecutionWarnings.Any(w => w.StartsWith("FilterIsolated:", StringComparison.Ordinal) &&
                    w.Contains(";stage=CpuMatcher;", StringComparison.Ordinal) && w.Contains("CpuSelectedFaultFixture", StringComparison.Ordinal)))
                throw new InvalidOperationException("CPU matcher failure did not isolate the filter and retain its cause");
            return;
        }

        var pending = saved.PendingCandidates.SingleOrDefault();
        var profile = RuntimeProfileRegistry.Select(request.Model.Detection);
        if (progress.PendingCandidateCount != 1 || pending is null || pending.Stage != "CandidateCheck" ||
            pending.FailureCode != "CandidateCheckFailed:InvalidOperationException" ||
            !pending.ExceptionText.Contains("LoggingExactFaultFixture", StringComparison.Ordinal) ||
            pending.Seed != VisibleSeedCandidateCodec.FormatOrdinal(profile, pending.Ordinal) ||
            pending.QueryFingerprint != request.Model.CompiledSearch.SemanticFingerprint ||
            pending.SnapshotFingerprint != request.SnapshotFingerprint ||
            string.IsNullOrEmpty(saved.ContinuationFingerprint) || pending.ContinuationFingerprint != saved.ContinuationFingerprint ||
            pending.Ordinal >= saved.NextOrdinal ||
            saved.PublishedOrdinals.Contains(pending.Ordinal))
            throw new InvalidOperationException("Exact failure lost its pending identity, cause or scan frontier");
    }
    private static string ReadLiveLog()
    { using var reader=new StreamReader(new FileStream(Log.CurrentLogPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)); return reader.ReadToEnd(); }
    private static class Log
    {
        private static readonly Type Facade=typeof(ProductionSearchReplay).Assembly.GetType("RolltheSpire2.Bootstrap.RuntimeLog",true)!;
        internal static readonly Type Store=typeof(ProductionSearchReplay).Assembly.GetType("RolltheSpire2.Bootstrap.OperationalFileLog",true)!;
        private static object? Call(string method,params object?[] args)=>Facade.GetMethod(method,BindingFlags.Public|BindingFlags.Static)!.Invoke(null,args);
        internal static IDisposable SearchScope(string id)=>(IDisposable)Call("SearchScope",id)!;
        internal static string CurrentLogPath=>(string)Facade.GetProperty("CurrentLogPath")!.GetValue(null)!;
        internal static string LastFailureCode=>(string)Facade.GetProperty("LastFailureCode")!.GetValue(null)!;
        internal static bool DetailEnabled=>(bool)Facade.GetField("DetailEnabled")!.GetValue(null)!;
        internal static void Info(string s)=>Call("Info",s);
        internal static void Detail(string s)=>Call("Detail",s);
        internal static bool TryBackgroundInfo(string s)=>(bool)Call("TryBackgroundInfo",s)!;
        internal static bool TryBackgroundWarning(string s)=>(bool)Call("TryBackgroundWarning",s)!;
        internal static void Fault(string s,Exception ex)=>Call("Fault",s,ex);
        internal static void Flush()=>Store.GetMethod("Flush")!.Invoke(null,null);
    }
    private sealed class BrokenStream:MemoryStream
    {
        public override void Write(byte[] b,int o,int c)=>throw new IOException("Injected logging failure");
        public override void Write(ReadOnlySpan<byte> b)=>throw new IOException("Injected logging failure");
        public override void Flush()=>throw new IOException("Injected logging failure");
    }
}
