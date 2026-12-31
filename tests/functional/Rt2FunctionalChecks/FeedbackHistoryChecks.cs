using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Ui.Workspace;

internal static class FeedbackHistoryChecks
{
    private static FeedbackJournal Journal(string directory) => new(directory, SearchFeedbackAttempt.Json);
    private static byte[] Input(string id, int slot) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        SchemaVersion = 1, Status = "observed", CorrelationId = id, Seed = "SAME", Slot = slot
    });

    // Used only by Run, in a new temporary profile. The parent kills this
    // child without invoking a shutdown handler, as in a hard hang.
    internal static int BeforeInterruption()
    {
        string path = Console.ReadLine()!;
        var log = Journal(path);
        var inputs = new FeedbackInputFile(path, "search");
        log.Write("Search", "hang", "StartingSession", new { Seed = "SAME", Slot = 2 }, "blocked");
        inputs.Record("blocked", () => Input("blocked", 2));
        if (inputs.ForExport("blocked").Read().Status != "observed") return 3;
        // Simulate another partially-written line after a valid closed record.
        File.AppendAllText(Directory.GetFiles(Path.Combine(path, "feedback-history")).Single(), "{\"LaunchId\":");
        // Leave another launch-local file handle deliberately open. The OS
        // must already have the last game record when the parent kills us.
        var stillPlaying = Journal(path);
        stillPlaying.Write("Play", "linked-before-kill", "GameObservation", new { Act = 2, Floor = 19 },
            outcome: "Observed", rowId: "previous-row");
        Console.WriteLine("ReadyForInterruption");
        Console.ReadLine();
        GC.KeepAlive(stillPlaying);
        return 4;
    }

    internal static int Run()
    {
        int count = 0;
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("FeedbackHistory: " + label);
            count++;
        }

        using var profile = new TestProfile();
        string dir = profile.Folder;
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
            start.ArgumentList.Add(typeof(FeedbackHistoryChecks).Assembly.Location);
        start.ArgumentList.Add("--feedback-before-interruption");
        using (var child = Process.Start(start)!)
        {
            try
            {
                child.StandardInput.WriteLine(dir);
                Check(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult()
                    == "ReadyForInterruption", "separate process entered startup");
            }
            finally { if (!child.HasExited) child.Kill(); child.WaitForExit(); }
        }
        var journal = Journal(dir);
        var search = new FeedbackInputFile(dir, "search");
        var analysis = new FeedbackInputFile(dir, "analysis");
        void Add(FeedbackInputFile inputs, string id, int slot)
        {
            inputs.Record(id, () => Input(id, slot));
            Check(inputs.ForExport(id).Read().Status == "observed", "encode " + id);
        }
        Add(analysis, "bad", 1);
        journal.Write("Analysis", "miss", "Analyze", new { Seed = "SAME", Slot = 1 }, "bad", rowId: "row-A");
        journal.Write("Analysis", "miss", "Result", new { Projected = true }, "bad", "Completed", "row-A");
        journal.Write("Analysis", "miss", "OverviewMap", new { Reason = "MapFailed" }, "bad", "Partial", "row-A");
        Add(search, "A", 0);
        journal.Write("Search", "first", "AuxiliaryFailed", new { Stage = "ResultHandoff", Error = "first delivery failed" });
        journal.Write("Search", "first", "ReceiverFinished", new { Count = 30 }, "A", "Completed");
        for (int i = 0; i < 14; i++)
            journal.Write("Search", "newer-" + i, "ReceiverFinished", new { Count = 1 }, outcome: "Completed");
        for (int i = 0; i < 27; i++)
            journal.Write("Analysis", "later-" + i, "Result", new { Seed = "SAME", Number = i }, "view-" + i,
                "Completed", "row-A");
        Add(search, "B", 1);
        Add(analysis, "ok", 0);
        journal.Write("Search", "second", "ReceiverFinished", new { Slot = 1 }, "B", "Completed");
        journal.Write("Analysis", "good", "Result", new { Slot = 0 }, "ok", "Completed", "row-B");
        var freeze = journal.ForExport(search, analysis, null, "B", "ok");
        journal.Write("Analysis", "too-late", "Result", new { Slot = 3 }, "late", "Failed", "row-A");
        var request = new FeedbackBundleRequest(Path.Combine(dir, "feedback"), dir, "", "", "{}", null,
            new Dictionary<string, string>(), [])
        {
            Description = "private-note https://example.invalid/?foo=1&token=secret-012",
            PredictionInputs = [search.ForExport("B"), analysis.ForExport("ok")], History = freeze
        };
        var result = FeedbackBundle.Export(request);
        using var zip = ZipFile.OpenRead(result.Path);
        string Text(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        JsonElement Part(string name) => JsonSerializer.Deserialize<JsonElement>(Text(name));
        var operations = Part("operations.json");
        var attempts = operations.GetProperty("Attempts").EnumerateArray().ToDictionary(a => a.GetProperty("AttemptId").GetString()!);
        var hang = attempts["hang"];
        Check(attempts["linked-before-kill"].GetProperty("Events")[0].GetProperty("Data").GetProperty("Floor").GetInt32() == 19,
            "last game observation survives process exit with handle open");
        Check(attempts["first"].GetProperty("AuxiliaryFailure").GetBoolean() &&
              attempts["first"].GetProperty("Status").GetString() == "Completed", "recovered auxiliary failure is not lost");
        Check(operations.GetProperty("Gaps").GetProperty("InterruptedOrMalformedRecord").GetInt32() == 1 &&
            hang.GetProperty("Status").GetString() == "NoTerminalBeforeRestart" &&
            hang.GetProperty("LaunchId").GetString() != operations.GetProperty("CurrentLaunch").GetString(), "previous launch retained without crash inference");
        Check(!attempts.ContainsKey("too-late"), "click freezes the operation boundary");
        foreach (var (key, id, slot) in new[] { ("hang", "blocked", 2), ("miss", "bad", 1), ("second", "B", 1), ("good", "ok", 0) })
        {
            var entry = attempts[key];
            var input = Part(entry.GetProperty("InputEntry").GetString()!);
            Check(input.GetProperty("CorrelationId").GetString() == id && input.GetProperty("Slot").GetInt32() == slot,
                "ID and seat " + key);
        }
        Check(attempts["miss"].GetProperty("Status").GetString() == "Partial" &&
            attempts["miss"].GetProperty("Events").GetArrayLength() == 3, "failure retained despite later successes");
        Check(Text("report.json").Contains("private-note") && !Text("report.json").Contains("secret-012") &&
            !Text("issue-zh.md").Contains("private-note") && !Text("issue-en.md").Contains("private-note") &&
            !Uri.UnescapeDataString(FeedbackIssueTemplate.PublicUrl("en")).Contains("private-note"), "private description and query secret");
        var focus = new FeedbackFocus("A", "view-26", "row-A");
        FeedbackHistory Selected() => journal.ForExport(search, analysis, focus, "A", "view-26")();
        string selected = Selected().Json;
        Check(selected.Contains("\"AttemptId\":\"first\"") && selected.Contains("\"AttemptId\":\"miss\"") &&
              !selected.Contains("\"row-B\"") && !selected.Contains("\"AttemptId\":\"second\""), "keep original search after 27 changes, exclude same-seed B");
        Check(Selected().CorrelatedPlay is null, "same seed without copy is not evidence");

        var before = DateTimeOffset.UtcNow.AddSeconds(-30);
        var setup = new FeedbackRunSetup("SAME", "0.115.0", "Beta111", 10, ["P1", "P2"], "Standard", ["A", "B"], true);
        var copy = new FeedbackRunLink("row-A", "A", "LibraryHistory", before, setup, journal);
        long started = before.ToUnixTimeSeconds() + 10;
        Check(copy.IsNextStart(setup, started, DateTimeOffset.UtcNow), "matching new run");
        var ordinary = setup with { Custom = false, Modifiers = [] };
        var ordinaryCopy = copy with { Setup = ordinary };
        var seededCustom = ordinary with { Custom = true };
        Check(ordinaryCopy.IsNextStart(seededCustom, started, DateTimeOffset.UtcNow) &&
            !ordinaryCopy.IsNextStart(seededCustom with { Mode = "Dread" }, started, DateTimeOffset.UtcNow) &&
            !ordinaryCopy.IsNextStart(seededCustom with { Modifiers = ["A"] }, started, DateTimeOffset.UtcNow) &&
            !ordinaryCopy.IsNextStart(seededCustom with { Profile = "Foreign" }, started, DateTimeOffset.UtcNow),
            "vanilla seed field sets custom flag only; preserve the requested mode, modifiers and profile");
        Check(!copy.IsNextStart(setup, started - 20, DateTimeOffset.UtcNow) &&
              !copy.IsNextStart(setup, started, before.AddHours(1)), "reload and expired copy");
        foreach (var other in new[] { setup with { Characters = ["P2", "P1"] }, setup with { Ascension = 7 },
                     setup with { Modifiers = ["B", "A"] }, setup with { Version = "0.114.0" }, setup with { Custom = false } })
            Check(!copy.IsNextStart(other, started, DateTimeOffset.UtcNow), "wrong rule, seats or version");
        var run = Guid.NewGuid();
        copy.Start(run, started, setup, true);
        (copy with { RowId = "row-B", BatchId = "B" }).Start(Guid.NewGuid(), started + 1, setup, true);
        foreach (string source in new[] { "NRewardButton._Ready.Cards", "Deck.CardAdded" })
            copy.Observe(new FeedbackPlayRecord(source, "SAME", run, 1, 1, 1, DateTimeOffset.UtcNow, "P2", 10,
                null, null, null, [new("CARD:ACTUAL", null, null)], false));
        copy.Detach(run);
        var correlated = JsonSerializer.Deserialize<JsonElement>(Selected().CorrelatedPlay!);
        Check(correlated.GetProperty("Runs").GetArrayLength() == 1 &&
              correlated.GetProperty("Runs")[0].GetProperty("RunId").GetString() == run.ToString("N") &&
              !correlated.GetProperty("ClipboardUseVerified").GetBoolean(), "manual paste not inferred");
        var records = correlated.GetProperty("Records");
        Check(records.GetArrayLength() == 2 && records[0].GetProperty("Source").GetString() == "NRewardButton._Ready.Cards" &&
              records[1].GetProperty("Source").GetString() == "Deck.CardAdded", "offered then added");

        CheckPrivacy(Check);
        CheckInputs(dir, Check);
        Console.WriteLine($"FEEDBACK_HISTORY_PASS checks={count} abruptProcess=true partialTail=true lateSuccesses=27");
        return 0;
    }

    private static void CheckPrivacy(Action<bool, string> check)
    {
        const string account = "76561191234567890";
        const string home = @"C:\Users\名";
        var privacy = new FeedbackPrivacy(new Dictionary<string, string> { [home] = "<user>" });
        string input = JsonSerializer.Serialize(new
        {
            Seed = account, Ordinal = 76561191234567890UL, ModelKey = "RELIC:" + account, SteamId = account,
            NetId = 1234567, Error = home + @"\file " + account, refresh_token = "HIDE_A",
            URL = "https://example.invalid/local?k=1&api_key=HIDE_B&foo=2", Extra = "Basic cards",
            session_id = "HIDE_C", accessToken = "HIDE_D", LogSessionId = "RT2-correlation"
        });
        var masked = JsonSerializer.Deserialize<JsonElement>(privacy.Json(input, true));
        check(!masked.GetRawText().Contains("HIDE") && masked.GetProperty("SteamId").GetString() == "0" &&
              masked.GetProperty("NetId").GetInt64() == 0 && masked.GetProperty("Error").GetString() == @"<user>\file 0",
              "paths, structured identities and secrets");
        check(masked.GetProperty("Seed").GetString() == account && masked.GetProperty("Ordinal").GetUInt64() == 76561191234567890UL &&
              masked.GetProperty("ModelKey").GetString() == "RELIC:" + account && masked.GetProperty("Extra").GetString() == "Basic cards" &&
              masked.GetProperty("LogSessionId").GetString() == "RT2-correlation",
              "typed replay values and unsuspicious text");
        check(!privacy.Text("Cookie: a=HIDE; b=HIDE\r\nAuthorization: Basic HIDE\n?token=HIDE&x=1\nBearer HIDE").Contains("HIDE"),
            "cookie, authorization and parameters");
        string log = privacy.Text("netId=1324253 玩家" + account + "角色 {\"SteamID\":1324253,\"refreshToken\":\"HIDE\"}");
        check(!log.Contains(account) && !log.Contains("1324253") && !log.Contains("HIDE"), "plain and JSON log identities");
    }

    private static void CheckInputs(string directory, Action<bool, string> check)
    {
        string path = Path.Combine(directory, "feedback-inputs");
        File.WriteAllBytes(Path.Combine(path, "legacy.json"), Input("original", 1));
        var legacy = new FeedbackInputFile(directory, "legacy");
        check(legacy.ForExport("original").Read().Status == "observed" && legacy.ForExport("wrong").Read().Json is null,
            "pre-1.7 input by id only");
        File.SetLastWriteTimeUtc(Path.Combine(path, "legacy.json"), DateTime.UtcNow.AddDays(-15));
        check(legacy.ForExport(null).Read().Reason == "PreviousObservationExpired" &&
            legacy.ForExport("original").Read().Status == "observed", "aged input needs an exact requested id");
        var cycle = new FeedbackInputFile(directory, "cycle");
        void Save(string id)
        {
            cycle.Record(id, () => Input(id, 0));
            if (cycle.ForExport(id).Read().Status != "observed") throw new InvalidOperationException(id);
        }
        Save("expired");
        string folder = Path.Combine(path, "cycle");
        string expired = Directory.GetFiles(folder, "*.br").Single();
        string other = Path.Combine(folder, "not-owned.br");
        File.WriteAllText(other, "leave alone");
        File.SetLastWriteTimeUtc(expired, DateTime.UtcNow.AddDays(-16));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-16));
        Save("new");
        check(!File.Exists(expired) && File.ReadAllText(other) == "leave alone", "prune owned archives only");
        var reopened = new FeedbackInputFile(directory, "cycle").ForExport(null);
        Save("after-freeze");
        check(reopened.PinnedId == "new" && reopened.ExpectedId is null && reopened.Read().CorrelationId == "new",
            "latest pointer is frozen but not mistaken for the chosen request");
        File.WriteAllBytes(Path.Combine(path, "cycle.latest"), new byte[5000]);
        var oversized = new FeedbackInputFile(directory, "cycle");
        check(oversized.ForExport(null).Read().Status == "capture-failed" &&
            oversized.ReadPrior("after-freeze").Status == "observed", "overlong pointer cannot block an id-addressed input");
        var inputs = new FeedbackInputFile(directory, "queue");
        using var hold = new ManualResetEventSlim();
        inputs.Record("busy", () => { hold.Wait(TimeSpan.FromSeconds(10)); return Input("busy", 0); });
        inputs.Record("problem", () => Input("problem", 1));
        inputs.Preserve("problem");
        for (int i = 0; i < 12; i++)
        {
            string id = "other-" + i;
            inputs.Record(id, () => Input(id, 0));
        }
        var latest = inputs.ForExport(null);
        hold.Set();
        check(latest.Read().CorrelationId == "other-11" && inputs.ForExport("problem").Read().Status == "observed",
            "later rapid changes do not evict the marked problem");
        var corrupt = new FeedbackInputFile(directory, "corrupt");
        corrupt.Record("one", () => throw new InvalidOperationException("fixture"));
        var read = corrupt.ForExport("one").Read();
        check(read.Status == "capture-failed" && read.Reason!.Contains("fixture"), "serialization failure explicit");
        var blocked = Path.Combine(directory, "blocked-file");
        File.WriteAllText(blocked, "occupied");
        Journal(blocked).Write("Search", "problem", "write");
        var offline = new FeedbackInputFile(blocked, "search");
        offline.Record("observed", () => Input("observed", 0));
        var retained = offline.ForExport("observed").Read();
        check(retained.Status == "observed" && retained.Reason!.Contains("InputArchiveWriteFailed"),
            "failed disk write leaves in-memory evidence usable");
    }
}
