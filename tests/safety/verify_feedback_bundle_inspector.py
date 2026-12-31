"""Exercise the offline feedback inspector using local synthetic ZIPs."""

import argparse
from copy import deepcopy
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import warnings
import zipfile


TOOL = Path(__file__).resolve().parents[2] / "tools" / "inspect_feedback_bundle.py"
BATCH = "1" * 32
ANALYSIS = "2" * 32
OTHER = "3" * 32
SEARCH_INPUT = "prediction-inputs/search.json"
ANALYSIS_INPUT = "prediction-inputs/analysis.json"
MANUAL = "seed-check-evidence.json"
SEARCH = "search-evidence.json"
EDITOR = "current-editor.json"
PRIVATE_PATH = r"C:\Users\SomePrivateName\Rt2Attachment"
STEAM_ID = "76561198012345678"
LOG_MARKER = "PRIVATE_LOG_TEXT_DO_NOT_PRINT"
MODULE_A = "9485f4ab-1888-4cb1-b46d-c671cbca2219"
MODULE_B = "6cbbadf0-365e-46fc-a666-f4d3a97ec957"
HASH_A = "a" * 64
HASH_B = "b" * 64


def write_bundle(path, documents, extra=()):
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", UserWarning)  # One fixture deliberately has duplicate entries.
        with zipfile.ZipFile(path, "w") as archive:
            for name, content in [*documents.items(), *extra]:
                data = content if isinstance(content, bytes) else json.dumps(content).encode("utf-8")
                archive.writestr(name, data)


def run(path, *options, expect=0):
    before = hashlib.sha256(path.read_bytes()).digest()
    result = subprocess.run([sys.executable, "-B", "-X", "utf8", str(TOOL), str(path), *options],
                            capture_output=True, text=True, encoding="utf-8", timeout=15, check=False)
    assert result.returncode == expect, (result.returncode, result.stdout, result.stderr)
    for secret in (str(path), path.name, PRIVATE_PATH, STEAM_ID, LOG_MARKER, "SomePrivateName"):
        assert secret not in result.stdout + result.stderr, secret
    assert hashlib.sha256(path.read_bytes()).digest() == before
    return json.loads(result.stdout) if "--json" in options else result.stdout


def opening(relic):
    return {"OpeningRoute": {"RouteRelicKey": relic}}


def inputs(source, identity, id_field, status="observed", missing=None):
    return {"SchemaVersion": 1, "Source": source, "CorrelationId": identity,
            "Request": {id_field: identity, "PrivateData": PRIVATE_PATH},
            "Status": status, "Missing": missing or []}


def fixture():
    return {
        "manifest.json": {"SchemaVersion": 2, "ExportedUtc": "2026-12-13T16:48:17.7386301+08:00",
                          "Evidence": {SEARCH: "included", MANUAL: "included", "analysis-evidence.json": "included"},
                          "PredictionInputs": {
                              SEARCH_INPUT: {"CorrelationId": BATCH, "Status": "partial", "Reason": PRIVATE_PATH},
                              ANALYSIS_INPUT: {"CorrelationId": ANALYSIS, "Status": "observed"}},
                          "Warnings": [PRIVATE_PATH, STEAM_ID]},
        "environment.json": {"GameVersion": "0.115.0", "Rt2Build": "1.5.2+" + PRIVATE_PATH,
                             "OperationalLog": {"CurrentLogPath": PRIVATE_PATH}, "Account": STEAM_ID},
        SEARCH: {"SchemaVersion": 1, "LatestAttempt": {"BatchId": BATCH, "Request": {
            "GameVersion": "0.114.0", "CanonicalStartSeed": "4ERDC4BH0EAN", "Query": opening("RELIC:NEOWS_BONES")}}},
        SEARCH_INPUT: inputs("Search", BATCH, "BatchId", "partial", [
            {"Field": "Seats[0].Observed", "Reason": PRIVATE_PATH}, {"Field": PRIVATE_PATH, "Reason": STEAM_ID}]),
        MANUAL: {"SchemaVersion": 1, "Source": "SharePreview", "Seed": "000000000111",
                 "ValidationDisposition": "Match", "ValidationIssue": PRIVATE_PATH,
                 "ContextAvailable": True, "Context": {"GameVersion": "0.115.0"}, "SearchEnvironment": "Ordinary",
                 "Request": {"Query": {"Players": [{"Slot": 1, "Conditions": {
                     **opening("RELIC:NUTRITIOUS_OYSTER"), "Reward": ["CARD:BODY_SLAM", "POTION:SWIFT_POTION"],
                     "Private": [PRIVATE_PATH, "CARD:PRIVATE_" + STEAM_ID]}}]}}},
        EDITOR: {"GameVersion": "0.115.0", "Query": {"Players": [{"Slot": 1, "Conditions":
                 opening({"Serialized": "RELIC:ARCANE_SCROLL", "Entry": "ARCANE_SCROLL"})}]}},
        "analysis-evidence.json": {"RequestId": ANALYSIS, "GameVersion": "0.115.0", "Seed": "000000000111"},
        ANALYSIS_INPUT: inputs("SeedAnalysis", ANALYSIS, "RequestId"),
        "godot/current.log": LOG_MARKER.encode("utf-8"),
    }


def check_build_evidence(directory):
    def bundle(name, environment):
        path = directory / f"{name}.zip"
        write_bundle(path, {"manifest.json": {"SchemaVersion": 2}, "environment.json": environment})
        return path

    common = {"GameVersion": "0.115.0", "Rt2Build": "1.5.2+Release"}
    first = bundle("same-version-a", {**common, "Rt2LoadedModuleId": MODULE_A.upper(),
                                     "Rt2StartupFileSha256": HASH_A.upper()})
    second = bundle("same-version-b", {**common, "Rt2LoadedModuleId": MODULE_B,
                                      "Rt2StartupFileSha256": HASH_B})
    for path, module, digest, other in ((first, MODULE_A, HASH_A, MODULE_B), (second, MODULE_B, HASH_B, MODULE_A)):
        evidence = run(path, "--json")["export_environment"]
        assert evidence == {"status": "recorded", "game": "0.115.0", "rt2": "1.5.2", "rt2_build": "1.5.2+Release",
                            "rt2_loaded_module_id": module, "rt2_startup_file_sha256": digest}
        for language, module_label, hash_label in (("zh", "当时加载的 RT2 模块 ID", "启动时确认模块对应的 DLL SHA-256"),
                                                   ("en", "Loaded RT2 module ID", "Startup DLL SHA-256")):
            report = run(path, "--lang", language)
            assert all(word in report for word in (module_label, module, hash_label, digest, "1.5.2+Release"))
            assert other not in report

    unknown = bundle("unknown-startup", {**common, "Rt2Build": "1.5.2+Release.abcdef1",
                                         "Rt2LoadedModuleId": MODULE_A, "Rt2StartupFileSha256": None,
                                         "Rt2LoadedAssemblySha256": HASH_B, "Rt2HashIssue": PRIVATE_PATH})
    evidence = run(unknown, "--json")["export_environment"]
    assert evidence["rt2_build"] == "1.5.2+Release.abcdef1" and evidence["rt2_loaded_module_id"] == MODULE_A
    assert evidence["rt2_startup_file_sha256"] is None and "rt2_legacy_file_sha256" not in evidence
    assert "Startup DLL SHA-256 (matching module ID) Unavailable" in run(unknown, "--lang", "en")
    assert "启动时确认模块对应的 DLL SHA-256 未取得" in run(unknown, "--lang", "zh")

    legacy = bundle("hash-only", {"Rt2LoadedAssemblySha256": HASH_B.upper()})
    evidence = run(legacy, "--json")["export_environment"]
    assert all(evidence[key] is None for key in ("rt2", "rt2_build", "rt2_loaded_module_id", "rt2_startup_file_sha256"))
    assert evidence["rt2_legacy_file_sha256"] == HASH_B
    assert "Legacy DLL SHA-256 (relationship to loaded module unknown) " + HASH_B in run(legacy, "--lang", "en")
    assert "旧记录的 DLL SHA-256（与加载模块的对应关系未知） " + HASH_B in run(legacy, "--lang", "zh")

    malformed = bundle("malformed-build-identity", {"Rt2Build": "1.5.2+Release." + STEAM_ID,
                                                   "Rt2LoadedModuleId": PRIVATE_PATH,
                                                   "Rt2StartupFileSha256": HASH_A, "Rt2HashIssue": LOG_MARKER})
    evidence = run(malformed, "--json")["export_environment"]
    assert evidence["rt2"] == "1.5.2"
    assert all(evidence[key] is None for key in ("rt2_build", "rt2_loaded_module_id", "rt2_startup_file_sha256"))
    zero_id = bundle("empty-module-id", {"Rt2LoadedModuleId": "00000000-0000-0000-0000-000000000000",
                                         "Rt2StartupFileSha256": HASH_A})
    evidence = run(zero_id, "--json")["export_environment"]
    assert evidence["rt2_loaded_module_id"] is None and evidence["rt2_startup_file_sha256"] is None
    bad_hash = bundle("bad-hash", {"Rt2LoadedModuleId": MODULE_A, "Rt2StartupFileSha256": HASH_A + "\n" + PRIVATE_PATH,
                                   "Rt2LoadedAssemblySha256": HASH_B})
    evidence = run(bad_hash, "--json")["export_environment"]
    assert evidence["rt2_loaded_module_id"] == MODULE_A and evidence["rt2_startup_file_sha256"] is None
    assert "rt2_legacy_file_sha256" not in evidence
    print("PASS same-version modules, scoped startup files, unknown and legacy hashes, bilingual summaries and redaction")


def run_cases(directory):
    current = directory / "private-current.zip"
    write_bundle(current, fixture(), [("../outside.txt", LOG_MARKER.encode("utf-8"))])
    report = run(current, "--json")
    batch = report["batch_search"]
    manual = report["manual_seed_check"]
    editor = report["editor_at_export"]
    assert report["manifest"]["utc"] == "2026-12-13T08:48:17+00:00"
    assert report["export_environment"] == {"status": "recorded", "game": "0.115.0", "rt2": "1.5.2", "rt2_build": None,
                                            "rt2_loaded_module_id": None, "rt2_startup_file_sha256": None}
    assert batch["game"] == "0.114.0" and batch["start_seed"] == "4ERDC4BH0EAN"
    assert batch["models"] == [{"seat": None, "model": "RELIC:NEOWS_BONES"}]
    assert batch["inputs"] == {"status": "paired", "input_id": BATCH, "coverage": "partial",
                               "missing_parts": 2, "missing_fields": ["Seats[0].Observed"]}
    assert manual["seed"] == "000000000111" and manual["verdict"] == "Match" and manual["context"] is True
    assert manual["models"] == [{"seat": 2, "model": key} for key in
                                ("RELIC:NUTRITIOUS_OYSTER", "CARD:BODY_SLAM", "POTION:SWIFT_POTION")]
    assert editor["models"] == [{"seat": 2, "model": "RELIC:ARCANE_SCROLL"}]
    assert report["seed_analysis"]["inputs"]["input_id"] == ANALYSIS
    assert report["seed_analysis"]["inputs"]["status"] == "paired"
    assert "最近一次手动单颗核验" in run(current, "--lang", "zh")
    english = run(current, "--lang", "en")
    assert english.index("RELIC:NEOWS_BONES") < english.index("RELIC:NUTRITIOUS_OYSTER") < english.index("RELIC:ARCANE_SCROLL")
    assert "separate run" in english
    assert not (directory.parent / "outside.txt").exists()
    print("PASS current ZIP preserves recorded versions, A/B/C sources, request IDs, both languages and private fields")

    old = fixture()
    old["manifest.json"] = {"SchemaVersion": 1, "ExportedUtc": "2026-10-01T08:00:00Z", "Logs": []}
    for name in (MANUAL, SEARCH, SEARCH_INPUT, "analysis-evidence.json", ANALYSIS_INPUT):
        old.pop(name)
    legacy = directory / "legacy.zip"
    write_bundle(legacy, old)
    report = run(legacy, "--json")
    assert report["manifest"]["schema"] == 1
    assert report["manual_seed_check"]["status"] == "not-recorded"
    assert report["editor_at_export"]["status"] == "recorded"
    assert report["batch_search"]["inputs"]["status"] == "not-recorded"
    print("PASS legacy ZIP keeps independent editor evidence and marks absent newer entries")

    changed = fixture()
    changed[SEARCH_INPUT]["Request"]["BatchId"] = OTHER
    changed[ANALYSIS_INPUT]["CorrelationId"] = OTHER
    wrong = directory / "wrong-ids.zip"
    write_bundle(wrong, changed)
    report = run(wrong, "--json", expect=1)
    assert report["batch_search"]["inputs"]["status"] == "mismatch"
    assert report["seed_analysis"]["inputs"]["status"] == "mismatch"
    assert report["manual_seed_check"]["verdict"] == "Match"

    selected = fixture()
    selected[SEARCH] = {"SchemaVersion": 1, "SelectedStoredHistory": {
        "DisplayBatchId": BATCH, "Request": {"Query": opening("RELIC:OLD_HISTORY")}}}
    selected_path = directory / "selected-history.zip"
    write_bundle(selected_path, selected)
    report = run(selected_path, "--json")
    assert report["stored_history"]["id"] == BATCH
    assert report["batch_search"]["status"] == "not-observed"
    assert report["batch_search"]["inputs"]["status"] == "unlinked"
    print("PASS mismatched request and analysis IDs, and selected history cannot stand in for an actual batch")

    missing = fixture()
    missing.pop(MANUAL)
    missing.pop(SEARCH_INPUT)
    missing.pop("environment.json")
    missing["manifest.json"]["PredictionInputs"][SEARCH_INPUT].update({
        "Status": "not-observed", "Reason": "ArchivedObservationIdDoesNotMatch"})
    missing_path = directory / "missing.zip"
    write_bundle(missing_path, missing)
    report = run(missing_path, "--json", expect=1)
    assert report["manual_seed_check"]["status"] == "missing"
    assert report["export_environment"]["status"] == "missing"
    assert report["batch_search"]["inputs"]["status"] == "mismatch"

    failed_capture = fixture()
    failed_capture.pop(MANUAL)
    failed_capture["manifest.json"]["Evidence"][MANUAL] = "capture-failed"
    failed_capture["manifest.json"]["PredictionInputs"][ANALYSIS_INPUT]["Status"] = "capture-failed"
    failed_capture[ANALYSIS_INPUT] = {"SchemaVersion": 1, "Source": "analysis", "CorrelationId": ANALYSIS,
                                      "Status": "capture-failed", "Reason": PRIVATE_PATH}
    failed_capture_path = directory / "capture-failed.zip"
    write_bundle(failed_capture_path, failed_capture)
    report = run(failed_capture_path, "--json")
    assert report["manual_seed_check"]["status"] == "capture-failed"
    assert report["seed_analysis"]["inputs"]["coverage"] == "capture-failed"

    no_manifest = directory / "no-manifest.zip"
    write_bundle(no_manifest, {EDITOR: fixture()[EDITOR]})
    report = run(no_manifest, "--json", expect=1)
    assert report["manifest"]["status"] == "missing" and report["editor_at_export"]["status"] == "recorded"
    print("PASS a missing promised entry differs from a recorded capture failure or mismatch")

    bad = fixture()
    bad[SEARCH_INPUT] = b"not-json " + PRIVATE_PATH.encode("utf-8")
    damaged = directory / "damaged-entry.zip"
    write_bundle(damaged, bad, [(ANALYSIS_INPUT, deepcopy(bad[ANALYSIS_INPUT]))])
    report = run(damaged, "--json", expect=1)
    assert report["batch_search"]["inputs"]["status"] == "corrupt"
    assert report["seed_analysis"]["inputs"]["status"] == "corrupt"
    assert report["manual_seed_check"]["seed"] == "000000000111"

    crc = directory / "crc-error.zip"
    write_bundle(crc, fixture())
    crc.write_bytes(crc.read_bytes().replace(b"SharePreview", b"ShareOreview", 1))
    assert run(crc, "--json", expect=1)["manual_seed_check"]["status"] == "corrupt"
    untouched_log = directory / "unread-log.zip"
    write_bundle(untouched_log, fixture())
    untouched_log.write_bytes(untouched_log.read_bytes().replace(LOG_MARKER.encode(), b"?" * len(LOG_MARKER), 1))
    assert run(untouched_log, "--json")["manual_seed_check"]["status"] == "recorded"

    future = fixture()
    future["manifest.json"]["SchemaVersion"] = 3
    ahead = directory / "future-schema.zip"
    write_bundle(ahead, future)
    report = run(ahead, "--json", expect=1)
    assert report["manifest"]["status"] == "unsupported" and report["manual_seed_check"]["verdict"] == "Match"

    unreadable = directory / "unreadable.zip"
    unreadable.write_bytes(b"not zip")
    assert run(unreadable, "--json", expect=2) == {"status": "unreadable-archive"}
    print("PASS invalid JSON, duplicate entries, bad CRC, unread diagnostic logs, future schema and invalid ZIP")


def check_feedback_history(directory):
    docs = fixture()
    marker = "a" * 20
    metadata = {"SchemaVersion": 1, "ReportId": marker, "Kind": "SearchResultMismatch"}
    docs["manifest.json"]["Report"] = {**metadata, "Entry": "report.json", "Operations": "included",
                                      "Comparison": "included"}
    focus = {"BatchId": BATCH, "RequestId": ANALYSIS, "RowId": OTHER, "AnalysisAttemptId": "a" * 32}
    docs["report.json"] = {**metadata, "Focus": focus, "Description": LOG_MARKER}
    started = "2026-12-11T21:20:00Z"
    row = {"Seed": "000000000111", "SearchStartedAtUtc": started, "ValidationDisposition": "Match",
           "Delivery": {"RowId": OTHER, "Seed": "000000000111", "BatchId": BATCH,
                        "OriginalDecision": {"Seed": "000000000111", "ValidationDisposition": "Match"},
                        "SearchSubmission": {"BatchId": BATCH, "StartedAtUtc": started, "HistoryId": BATCH,
                                             "QueryKey": "key-A", "QueryFingerprint": "fingerprint",
                                             "Query": opening("RELIC:NEOWS_BONES")}}}
    row.update({"QueryFingerprint": "fingerprint", "SourceAssociation": {"QueryKey": "key-A", "SearchRecordId": BATCH}})
    docs[SEARCH] = {"SchemaVersion": 2, "Selection": "ReportedResult", "RecordedBatchId": BATCH,
                    "ReportedRow": row, "HistoryId": BATCH}
    docs["result-comparison.json"] = {"SchemaVersion": 1,
        "Source": {"Row": row, "HistoryId": BATCH, "EntryPoint": "LibraryHistory", "VerifiedBatchId": BATCH,
                   "Link": "DeliveredRow", "Recheck": {"ValidationDisposition": "NoMatch"}},
        "Analysis": {"LastAttemptedRequestId": ANALYSIS, "AttemptId": focus["AnalysisAttemptId"]},
        "Changes": {"Fields": [{"Field": PRIVATE_PATH}, {"Field": "Context.SelectedSlot"}]}}
    prior = "prediction-inputs/prior-01.json"
    docs[prior] = inputs("SeedAnalysis", OTHER, "RequestId")
    docs["manifest.json"]["PredictionInputs"][prior] = {"CorrelationId": OTHER, "Status": "observed"}
    docs["operations.json"] = {"SchemaVersion": 1, "CurrentLaunch": BATCH, "Gaps": {"IncompleteRecord": 1},
        "Attempts": [{"LaunchId": OTHER, "AttemptId": ANALYSIS, "Area": "Analysis",
                      "InputId": OTHER, "InputEntry": prior, "Status": "NoTerminalBeforeRestart",
                      "Events": [{"Step": "InputsCaptured"}, {"Step": PRIVATE_PATH}]},
                     {"LaunchId": BATCH, "AttemptId": OTHER, "Area": "Analysis", "Status": "Completed",
                      "InputId": ANALYSIS, "InputEntry": ANALYSIS_INPUT}]}
    bundle = directory / "specific.zip"
    write_bundle(bundle, docs)
    report = run(bundle, "--json")
    assert report["reported_result"]["verdict"] == "Match" and report["reported_result"]["recheck"] == "NoMatch"
    assert report["reported_result"]["premises"] == ["Context.SelectedSlot"]
    assert report["operations"]["attention"][0]["step"] == "InputsCaptured"
    assert report["operations"]["linked_inputs"] == 2 and report["operations"]["attention"][0]["previous_launch"]
    assert "original" in run(bundle, "--lang", "en").lower() and "未见结束" in run(bundle)
    focus["RowId"] = BATCH
    write_bundle(bundle, docs)
    assert run(bundle, "--json", expect=1)["reported_result"]["status"] == "mismatch"
    focus["RowId"] = OTHER
    submission = row["Delivery"]["SearchSubmission"]
    for key in ("QueryFingerprint", "HistoryId", "QueryKey"):
        original = submission[key]
        submission[key] = "another"
        write_bundle(bundle, docs)
        assert run(bundle, "--json", expect=1)["reported_result"]["status"] == "mismatch"
        submission[key] = original
    docs["report.json"]["GameplayLink"] = "NewRunAfterResultCopy"
    docs["manifest.json"]["Evidence"]["play-evidence.json"] = "included"
    docs["play-evidence.json"] = {
        "Selection": "NewRunAfterResultCopy", "ClipboardUseVerified": False, "RowId": OTHER, "BatchId": BATCH,
        "Runs": [{"RunId": "c" * 32, "Start": {"RowId": OTHER, "BatchId": BATCH, "Actual": {"Seed": row["Seed"]}}}],
        "Records": [{"Seed": row["Seed"], "RunId": "cccccccc-cccc-cccc-cccc-cccccccccccc"}]}
    write_bundle(bundle, docs)
    assert run(bundle, "--json")["gameplay"]["status"] == "recorded"
    docs["play-evidence.json"]["Records"][0]["RunId"] = "dddddddd-dddd-dddd-dddd-dddddddddddd"
    write_bundle(bundle, docs)
    assert run(bundle, "--json", expect=1)["gameplay"]["status"] == "mismatch"
    docs["play-evidence.json"]["Records"] = []
    docs[prior]["Request"]["RequestId"] = ANALYSIS
    write_bundle(bundle, docs)
    assert run(bundle, "--json", expect=1)["operations"]["status"] == "mismatch"
    docs["operations.json"]["Attempts"][0]["InputEntry"] = PRIVATE_PATH
    write_bundle(bundle, docs)
    assert run(bundle, "--json", expect=1)["operations"]["status"] == "corrupt"
    print("PASS linked row, recheck, prior launch, private note, swapped row, wrong nested ID, query, play run and unknown entry")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scratch", type=Path, required=True, help="directory for synthetic fixtures")
    args = parser.parse_args()
    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="feedback-inspector-", dir=scratch) as temporary:
        directory = Path(temporary)
        run_cases(directory)
        check_build_evidence(directory)
        check_feedback_history(directory)
    return 0


if __name__ == "__main__":
    sys.exit(main())
