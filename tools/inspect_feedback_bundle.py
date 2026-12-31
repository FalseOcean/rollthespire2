"""Read the recorded evidence in one local RT2 feedback ZIP."""

import argparse
from datetime import datetime, timezone
import json
import re
import sys
import zipfile
import zlib


MANIFEST = "manifest.json"
ENVIRONMENT = "environment.json"
SEARCH = "search-evidence.json"
MANUAL = "seed-check-evidence.json"
EDITOR = "current-editor.json"
ANALYSIS = "analysis-evidence.json"
SEARCH_INPUTS = "prediction-inputs/search.json"
ANALYSIS_INPUTS = "prediction-inputs/analysis.json"
REPORT = "report.json"
COMPARISON = "result-comparison.json"
OPERATIONS = "operations.json"
PLAY = "play-evidence.json"
PRIOR = tuple(f"prediction-inputs/prior-{n:02}.json" for n in range(1, 9))
ENTRY_LIMITS = dict.fromkeys((MANIFEST, ENVIRONMENT, SEARCH, MANUAL, EDITOR, ANALYSIS), 8 << 20)
ENTRY_LIMITS.update(dict.fromkeys((REPORT, COMPARISON, OPERATIONS, PLAY, ANALYSIS), 32 << 20))
ENTRY_LIMITS.update(dict.fromkeys((SEARCH_INPUTS, ANALYSIS_INPUTS, *PRIOR), 128 << 20))
REPORT_ID = re.compile(r"[0-9a-f]{20}")
INPUT_STATES = {"observed", "partial", "capture-failed", "not-observed"}
PROBLEMS = {"corrupt", "missing", "mismatch", "unsupported", "too-large"}
MODEL_KEY = re.compile(r"(?:CARD|RELIC|POTION|ANCIENT|EVENT|ENCOUNTER|CHARACTER):[A-Z][A-Z0-9_]{0,63}")
SEED = re.compile(r"[A-Z0-9]{1,12}|[0-9]{4}-[0-9]{2}-[0-9]{2}")
VERSION = re.compile(r"v?[0-9]{1,3}\.[0-9]{1,3}(?:\.[0-9]{1,3})?")
RT2_BUILD = re.compile(VERSION.pattern + r"\+(?:Release|Debug)(?:\.(?:[0-9a-fA-F]{7,40}|[0-9a-fA-F]{64}))?")
MODULE_ID = re.compile(r"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")
SHA256 = re.compile(r"[0-9a-fA-F]{64}")
CORRELATION_ID = re.compile(r"[0-9a-fA-F]{32}")
ACCOUNT_NUMBER = re.compile(r"7656119[0-9]{10}")
MISSING_FIELD = re.compile(r"(?:Request|RuntimeObserved|RuntimeAuthority|SharedWorld|Seats(?:\[[0-9]{1,2}\])?)(?:\.[A-Za-z]{1,32}){0,6}")
VERDICTS = {"Match", "NoMatch", "Unknown", "NotEvaluatedByPolicy", "Unsupported", "Cancelled"}
PREMISE_FIELD = re.compile(
    r"Context\.(?:GameVersion|Profile|Mode|Ascension|SelectedSlot|SearchEnvironment|Players|CustomRun(?:\.BaseMode|\.Modifiers)?"
    r"|Players\[[0-9]\]\.(?:Slot|Character|UnlockSource|AncientPremises|OpeningPremise|Selection|NumberOfRuns|UnlockedEpochs|EncountersSeen))")
KNOWN_STEPS = ("StartPressed", "CaptureDraft", "Submitted", "StartingSession", "StartFailed", "SessionInstalled",
               "Feasibility", "Progress", "ReceiverFinished", "AuxiliaryFailed", "CleanupFailed", "CancelRequested",
               "Analyze", "Binding", "InputsCaptured", "Result", "OverviewMap", "ChooseOpening", "SelectionChanged",
               "Workbench", "SharePreview")


def object_value(value):
    return value if isinstance(value, dict) else {}


def safe_token(pattern, value):
    if isinstance(value, str) and pattern.fullmatch(value) and not ACCOUNT_NUMBER.search(value):
        return value
    return None


def safe_version(value):
    return safe_token(VERSION, value.partition("+")[0]) if isinstance(value, str) else None


def safe_identity(pattern, value):
    token = safe_token(pattern, value)
    return token.lower() if token is not None else None


def export_environment(status, env):
    result = {"status": status}
    if status != "recorded":
        return result

    build = env.get("Rt2Build")
    module = safe_identity(MODULE_ID, env.get("Rt2LoadedModuleId"))
    if module == "00000000-0000-0000-0000-000000000000":
        module = None
    result.update(condensed({"game": safe_version(env.get("GameVersion"))}))
    result.update({
        "rt2": safe_version(build),
        "rt2_build": safe_token(RT2_BUILD, build),
        "rt2_loaded_module_id": module,
        "rt2_startup_file_sha256": safe_identity(SHA256, env.get("Rt2StartupFileSha256")) if module else None,
    })
    # An explicit null is a modern capture with an unknown startup hash.
    # A legacy hash carries no proven relationship to a loaded module.
    if "Rt2StartupFileSha256" not in env:
        legacy_hash = safe_identity(SHA256, env.get("Rt2LoadedAssemblySha256"))
        if legacy_hash is not None:
            result["rt2_legacy_file_sha256"] = legacy_hash
    return result


def safe_time(value):
    if not isinstance(value, str) or len(value) > 40:
        return None
    try:
        # The exporter can write seven fractional digits. The summary shows seconds.
        seconds = re.sub(r"\.[0-9]+(?=Z$|[+-][0-9]{2}:[0-9]{2}$)", "", value)
        result = datetime.fromisoformat(seconds.replace("Z", "+00:00"))
    except ValueError:
        return None
    if result.tzinfo is not None:
        try:
            return result.astimezone(timezone.utc).isoformat(timespec="seconds")
        except OverflowError:
            return None
    return None


def status_value(value, allowed):
    return value if isinstance(value, str) and value in allowed else None


def read_entry(archive, entries, name):
    matches = entries[name]
    if not matches:
        return "not-recorded", {}
    if len(matches) != 1:
        return "corrupt", {}
    entry = matches[0]
    limit = ENTRY_LIMITS[name]
    if entry.file_size > limit:
        return "too-large", {}
    try:
        with archive.open(entry) as stream:
            data = stream.read(limit + 1)
        if len(data) > limit:
            return "too-large", {}
        document = json.loads(data.decode("utf-8-sig"))
    except (OSError, EOFError, ValueError, RuntimeError, zipfile.BadZipFile, zlib.error):
        return "corrupt", {}
    if not isinstance(document, dict):
        return "corrupt", {}
    if name in (SEARCH_INPUTS, ANALYSIS_INPUTS, *PRIOR):
        # Dispose of large pool/authority sections after decoding. The summary
        # needs only the exporter's identity, coverage and existing missing fields.
        request = object_value(document.get("Request"))
        document = {key: document.get(key) for key in ("SchemaVersion", "Source", "CorrelationId", "Status", "Missing", "InputSource")}
        document["Request"] = {key: request.get(key) for key in ("BatchId", "RequestId")}
    return "recorded", document


def document_status(read_status, claim, document, schemas=None):
    if read_status == "not-recorded":
        if claim == "included" or claim in ("partial", "observed"):
            return "missing"
        return status_value(claim, INPUT_STATES) or read_status
    if read_status != "recorded" or schemas is None:
        return read_status
    version = document.get("SchemaVersion")
    if type(version) is not int:
        return "corrupt"
    return "recorded" if version in schemas else "unsupported"


def model_references(query):
    # Read the model keys emitted by the exporter. This is a preview of mentions,
    # including exclusions, and does not interpret how the query combines them.
    query = object_value(query)
    pending = [(None, value) for key, value in reversed(list(query.items())) if key != "Players"]
    players = query.get("Players")
    if isinstance(players, list):
        for player in reversed(players[:4]):
            player = object_value(player)
            slot = player.get("Slot")
            seat = slot + 1 if type(slot) is int and 0 <= slot < 4 else None
            pending.extend((seat, player[key]) for key in ("Conditions", "Offers") if key in player)

    models = []
    seen = set()
    while pending and len(models) < 12:
        seat, value = pending.pop()
        if isinstance(value, dict):
            if "Serialized" in value:
                pending.append((seat, value["Serialized"]))
            else:
                pending.extend((seat, child) for child in reversed(list(value.values())))
        elif isinstance(value, list):
            pending.extend((seat, child) for child in reversed(value))
        elif identity := safe_token(MODEL_KEY, value):
            if (seat, identity) not in seen:
                models.append({"seat": seat, "model": identity})
                seen.add((seat, identity))
    return models


def subject(status, record, version=None, seed=None, identifier=None):
    if status != "recorded":
        return {"status": status}
    return condensed({
        "status": status,
        "game": safe_version(version),
        "seed": safe_token(SEED, seed),
        "id": safe_token(CORRELATION_ID, identifier),
        "models": model_references(record.get("Query")),
    })


def condensed(record):
    return {key: value for key, value in record.items() if value is not None and value != []}


def input_pair(entries, receipts, name, source, expected, request_id_key):
    read_status, document = entries[name]
    receipt = object_value(receipts.get(name))
    status = document_status(read_status, receipt.get("Status"), document, (1,))
    if status in ("not-recorded", "not-observed") and receipt.get("Reason") == "ArchivedObservationIdDoesNotMatch":
        status = "mismatch"
    if status != "recorded":
        return {"status": status}

    actual = safe_token(CORRELATION_ID, document.get("CorrelationId"))
    nested_id = object_value(document.get("Request")).get(request_id_key)
    receipt_id = receipt.get("CorrelationId")
    coverage = status_value(document.get("Status"), INPUT_STATES)
    # Encoding failures are written by FeedbackInputFile under its storage
    # source (search/analysis), before a normal observation can be encoded.
    recorded_source = document.get("Source")
    file_source = "search" if source == "Search" else "analysis"
    source_matches = recorded_source == source or coverage == "capture-failed" and recorded_source == file_source
    if actual is None or coverage is None or not source_matches:
        return {"status": "corrupt"}
    if any(value is not None and value != actual for value in (expected, nested_id, receipt_id, receipt.get("ExpectedId"))):
        return {"status": "mismatch", "input_id": actual}
    if receipt.get("Status") is not None and receipt["Status"] != coverage:
        return {"status": "corrupt"}

    missing = document.get("Missing")
    missing_fields = []
    if isinstance(missing, list):
        for item in missing:
            field = safe_token(MISSING_FIELD, object_value(item).get("Field"))
            if field is not None and field not in missing_fields:
                missing_fields.append(field)
                if len(missing_fields) == 8:
                    break
    return condensed({
        "status": "paired" if expected is not None else "unlinked",
        "input_id": actual,
        "coverage": coverage,
        "input_source": status_value(document.get("InputSource"), ("EmbeddedGameData", "RuntimeCapture")),
        "missing_parts": len(missing) if isinstance(missing, list) else None,
        "missing_fields": missing_fields,
    })


def operation_summary(entries, receipts, status, timeline):
    """Emit known fields only. Descriptions, logs and exceptions stay in the ZIP."""
    if status != "recorded":
        return {"status": status}
    attempts = timeline.get("Attempts")
    current = safe_token(CORRELATION_ID, timeline.get("CurrentLaunch"))
    if not isinstance(attempts, list) or not current:
        return {"status": "corrupt"}
    launches, attention, linked = set(), [], 0
    problems = ("Failed", "Partial", "NoMatches", "Rejected", "Cancelled", "Pending",
                "OpenAtCapture", "NoTerminalBeforeRestart", "Unknown", "Unsupported")
    sources = {"Search": ("Search", "BatchId"), "Analysis": ("SeedAnalysis", "RequestId")}
    for attempt in attempts:
        row = object_value(attempt)
        area = status_value(row.get("Area"), ("Search", "Analysis", "Check", "Play", "ResultAction"))
        launch = safe_token(CORRELATION_ID, row.get("LaunchId"))
        key = safe_token(CORRELATION_ID, row.get("AttemptId"))
        input_id = safe_token(CORRELATION_ID, row.get("InputId"))
        outcome = status_value(row.get("Status"), problems)
        if not outcome and row.get("AuxiliaryFailure") is True:
            outcome = "AuxiliaryFailure"
        if not area or not launch or not key:
            status = "corrupt"
            continue
        launches.add(launch)
        path = status_value(row.get("InputEntry"), (SEARCH_INPUTS, ANALYSIS_INPUTS, *PRIOR))
        pairing = None
        if row.get("InputEntry") is not None:
            if not path or area not in sources or not input_id:
                status = "corrupt"
                continue
            source, request_key = sources[area]
            pairing = input_pair(entries, receipts, path, source, input_id, request_key)["status"]
            linked += int(pairing == "paired")
            if pairing in PROBLEMS or pairing == "not-recorded":
                status = pairing if pairing in PROBLEMS else "missing"
        if outcome or pairing in PROBLEMS:
            events = row.get("Events")
            last = None
            if isinstance(events, list):
                for value in events:
                    event = object_value(value)
                    step = status_value(event.get("Step"), KNOWN_STEPS)
                    if step:
                        last = step
                    if step and (step in ("AuxiliaryFailed", "CleanupFailed") or
                                 status_value(event.get("Outcome"), problems) or object_value(event.get("Data")).get("Error")):
                        break
            attention.append(condensed({"area": area, "outcome": outcome, "id": key, "step": last,
                "previous_launch": launch != current, "input_id": input_id, "file": path, "pairing": pairing}))
    return {"status": status, "attempts": len(attempts), "launches": len(launches), "linked_inputs": linked,
            "gaps": sum(v for v in object_value(timeline.get("Gaps")).values() if type(v) is int and 0 < v < 10**7),
            "attention": attention[-24:]}


def result_summary(status, comparison, focus, search, analysis):
    if status != "recorded":
        return {"status": status}
    source = object_value(comparison.get("Source"))
    row = object_value(source.get("Row"))
    delivery = object_value(row.get("Delivery"))
    proof = object_value(delivery.get("OriginalDecision"))
    projected = object_value(comparison.get("Analysis"))
    reported = object_value(search.get("ReportedRow"))
    batch = safe_token(CORRELATION_ID, source.get("VerifiedBatchId"))
    seed = safe_token(SEED, row.get("Seed"))
    link = status_value(source.get("Link"), ("DeliveredRow", "NoRecordedBatchId",
        "MissingOrConflictingSubmission", "ConflictingDelivery", "ConflictingHistoryId",
        "ConflictingQuery", "ConflictingQueryFingerprint", "ConflictingOriginalDecision"))
    if not link or not seed or not reported:
        status = "corrupt"
    elif (reported.get("Seed") != seed or focus.get("BatchId") != batch or search.get("RecordedBatchId") != batch
          or search.get("HistoryId") != source.get("HistoryId")
          or projected.get("LastAttemptedRequestId") != focus.get("RequestId")
          or projected.get("AttemptId") != focus.get("AnalysisAttemptId")
          or analysis and (analysis.get("RequestId") != focus.get("RequestId") or analysis.get("Seed") != seed)):
        status = "mismatch"
    elif link == "DeliveredRow":
        original = object_value(delivery.get("SearchSubmission"))
        association = object_value(row.get("SourceAssociation"))
        if (not batch or not safe_token(CORRELATION_ID, focus.get("RowId")) or
                focus.get("RowId") != delivery.get("RowId") or delivery.get("Seed") != seed or
                original.get("BatchId") != batch or delivery.get("BatchId") != batch or
                original.get("StartedAtUtc") != row.get("SearchStartedAtUtc") or
                source.get("HistoryId") and original.get("HistoryId") != source.get("HistoryId") or
                association.get("SearchRecordId") and association["SearchRecordId"] != source.get("HistoryId") or
                association.get("QueryKey") and original.get("QueryKey") != association["QueryKey"] or
                not delivery.get("ManualDecision") and row.get("QueryFingerprint") and
                original.get("QueryFingerprint") != row.get("QueryFingerprint") or
                reported != row or proof and proof.get("Seed") != seed):
            status = "mismatch"
    elif batch or focus.get("RowId"):
        status = "mismatch"
    fields = object_value(comparison.get("Changes")).get("Fields")
    known = [field for item in fields if (field := safe_token(PREMISE_FIELD, object_value(item).get("Field")))] \
        if isinstance(fields, list) else []
    return condensed({"status": status, "seed": seed, "link": link,
        "entry_point": status_value(source.get("EntryPoint"), ("SearchResults", "LibraryHistory")),
        "row_id": safe_token(CORRELATION_ID, focus.get("RowId")),
        "verdict": status_value(proof.get("ValidationDisposition"), VERDICTS),
        "stored_verdict": status_value(row.get("ValidationDisposition"), VERDICTS),
        "recheck": status_value(object_value(source.get("Recheck")).get("ValidationDisposition"), VERDICTS),
        "changed_fields": len(fields) if isinstance(fields, list) else None, "premises": known[:32] or None})


def matches_play(play, focus, seed):
    """A matching envelope does not establish that each native event belongs to that run."""
    if (play.get("Selection") != "NewRunAfterResultCopy" or play.get("ClipboardUseVerified") is not False or
            not focus.get("RowId") or not focus.get("BatchId") or play.get("RowId") != focus.get("RowId") or
            play.get("BatchId") != focus.get("BatchId") or not isinstance(play.get("Records"), list) or
            not isinstance(play.get("Runs"), list) or not play["Runs"]):
        return False
    runs = set()
    for value in play["Runs"]:
        run = object_value(value)
        key = safe_identity(CORRELATION_ID, run.get("RunId"))
        start = object_value(run.get("Start"))
        if (not key or key in runs or start.get("RowId") != focus["RowId"] or start.get("BatchId") != focus["BatchId"]
                or not seed or object_value(start.get("Actual")).get("Seed") != seed):
            return False
        runs.add(key)
    for value in play["Records"]:
        event = object_value(value)
        key = safe_identity(MODULE_ID, event.get("RunId"))
        if not key or key.replace("-", "") not in runs or event.get("Seed") != seed:
            return False
    return True


def inspect(path):
    with zipfile.ZipFile(path) as archive:
        names = {name: [] for name in ENTRY_LIMITS}
        for entry in archive.infolist():
            if entry.filename in names:
                names[entry.filename].append(entry)
        if not any(names.values()):
            return None
        entries = {name: read_entry(archive, names, name) for name in names}

    status, manifest = entries[MANIFEST]
    status = document_status(status, "included", manifest, (1, 2))
    report = {"manifest": {"status": status}}
    if status == "recorded":
        report["manifest"].update(condensed({"schema": manifest["SchemaVersion"], "utc": safe_time(manifest.get("ExportedUtc"))}))
    else:
        manifest = {}
    claims = object_value(manifest.get("Evidence"))
    receipts = object_value(manifest.get("PredictionInputs"))
    info = object_value(manifest.get("Report"))

    def get(name, schemas=None):
        read_status, document = entries[name]
        claim = "included" if name == ENVIRONMENT and manifest else claims.get(name)
        if name in (REPORT, COMPARISON, OPERATIONS):
            claim = {REPORT: "included" if info else None, COMPARISON: info.get("Comparison"),
                     OPERATIONS: info.get("Operations")}[name]
        state = document_status(read_status, claim, document, schemas)
        return state, document if state == "recorded" else {}

    report_status, detail = get(REPORT, (1,))
    kind = status_value(detail.get("Kind"), ("General", "SearchResultMismatch"))
    focus = object_value(detail.get("Focus"))
    if report_status != "not-recorded":
        report_id = safe_token(REPORT_ID, detail.get("ReportId"))
        if report_status == "recorded":
            if not kind or not report_id or not isinstance(detail.get("Description"), str):
                report_status = "corrupt"
            elif (report_id != info.get("ReportId") or info.get("Kind") != kind or info.get("Entry") != REPORT
                  or bool(focus) != (kind == "SearchResultMismatch")):
                report_status = "mismatch"
        report["report"] = condensed({"status": report_status, "kind": kind, "id": report_id,
            "description_present": bool(detail.get("Description")),
            "play_link": status_value(detail.get("GameplayLink"), ("NoCorrelatedRunObservation", "NewRunAfterResultCopy"))})
        report["operations"] = operation_summary(entries, receipts, *get(OPERATIONS, (1,)))

    status, env = get(ENVIRONMENT)
    report["export_environment"] = export_environment(status, env)

    status, search = get(SEARCH, (1, 2))
    batch = object_value(search.get("LatestAttempt"))
    selected = search.get("SchemaVersion") == 2
    if selected:
        delivered = object_value(object_value(search.get("ReportedRow")).get("Delivery"))
        if kind != "SearchResultMismatch" or search.get("Selection") != "ReportedResult":
            status = "mismatch"
        batch = {"BatchId": search.get("RecordedBatchId"), "Request": delivered.get("SearchSubmission")} \
            if search.get("RecordedBatchId") else {}
    request = object_value(batch.get("Request"))
    batch_id = safe_token(CORRELATION_ID, batch.get("BatchId"))
    if status == "recorded" and not batch:
        status = "not-observed"
    elif status == "recorded" and (batch_id is None or not request):
        status = "corrupt"
    elif status == "recorded" and request.get("BatchId") not in (None, batch_id):
        status = "mismatch"
    report["batch_search"] = subject(status, request, request.get("GameVersion"), identifier=batch_id)
    if status == "recorded":
        start = safe_token(SEED, request.get("CanonicalStartSeed"))
        if start is not None:
            report["batch_search"]["start_seed"] = start
    report["batch_search"]["inputs"] = input_pair(entries, receipts, SEARCH_INPUTS, "Search", batch_id, "BatchId")
    history = object_value(search.get("SelectedStoredHistory"))
    if history:
        report["stored_history"] = subject("recorded", object_value(history.get("Request")),
            object_value(history.get("Context")).get("GameVersion"), identifier=history.get("DisplayBatchId"))

    status, manual = get(MANUAL, (1,))
    request = object_value(manual.get("Request"))
    context = object_value(manual.get("Context"))
    source = status_value(manual.get("Source"), ("Workbench", "SharePreview"))
    verdict = status_value(manual.get("ValidationDisposition"), VERDICTS)
    if status == "recorded" and (source is None or verdict is None or not request):
        status = "corrupt"
    report["manual_seed_check"] = subject(status, request, context.get("GameVersion"), manual.get("Seed"))
    if status == "recorded":
        report["manual_seed_check"].update(condensed({
            "source": source,
            "verdict": verdict,
            "environment": status_value(manual.get("SearchEnvironment"), ("Ordinary", "Compatible")),
            "context": manual.get("ContextAvailable") if type(manual.get("ContextAvailable")) is bool else None,
            "utc": safe_time(manual.get("PublishedUtc")),
        }))

    status, editor = get(EDITOR)
    report["editor_at_export"] = subject(status, editor, editor.get("GameVersion"))

    status, analysis = get(ANALYSIS)
    request_id = safe_token(CORRELATION_ID, analysis.get("RequestId"))
    report["seed_analysis"] = subject(status, analysis, analysis.get("GameVersion"), analysis.get("Seed"), request_id)
    report["seed_analysis"]["inputs"] = input_pair(entries, receipts, ANALYSIS_INPUTS, "SeedAnalysis", request_id, "RequestId")
    if selected or kind == "SearchResultMismatch":
        report["reported_search"] = report.pop("batch_search")
        report["reported_result"] = result_summary(*get(COMPARISON, (1,)), focus, search, analysis)
        for key, section in (("RequestId", "seed_analysis"), ("BatchId", "reported_search")):
            pair = report[section]["inputs"]
            if pair.get("input_id") and pair["input_id"] != focus.get(key):
                pair["status"] = "mismatch"
    if info:
        state, play = get(PLAY)
        records = play.get("Records")
        if kind == "SearchResultMismatch":
            if state == "recorded":
                if (detail.get("GameplayLink") != "NewRunAfterResultCopy" or
                        not matches_play(play, focus, report["reported_result"].get("seed"))):
                    state = "mismatch"
            elif state not in PROBLEMS and detail.get("GameplayLink") == "NewRunAfterResultCopy":
                state = "missing"
        report["gameplay"] = condensed({"status": state,
            "facts": len(records) if isinstance(records, list) else None})
    return report


LABELS = {
    "report": ("玩家反馈", "Player report"), "kind": ("反馈类型", "Subject"),
    "description_present": ("包内私有描述", "Private description in ZIP"),
    "General": ("一般问题", "General"), "SearchResultMismatch": ("结果与筛选条件不符", "Search result mismatch"),
    "operations": ("操作记录", "Operations"), "launches": ("启动次数", "Launches"),
    "attempts": ("操作数", "Attempts"), "gaps": ("读取缺口", "Read gaps"),
    "linked_inputs": ("已核对输入的操作数", "Operations with paired inputs"),
    "attention": ("需留意", "Review"), "previous_launch": ("此前启动", "Previous launch"),
    "AuxiliaryFailure": ("交付、保存或清理等步骤出错", "Delivery, persistence or cleanup warning"),
    "reported_result": ("玩家指出的结果", "Reported result"),
    "reported_search": ("原结果所属搜索", "Search that delivered this row"),
    "row_id": ("结果行编号", "Result row ID"), "link": ("关联依据", "Link evidence"),
    "entry_point": ("打开分析的入口", "Analysis entry point"),
    "stored_verdict": ("打开时存有的判定", "Stored verdict"), "recheck": ("本次复核", "Current recheck"),
    "changed_fields": ("前提变化项数", "Changed premises"),
    "premises": ("变化的字段", "Changed fields"),
    "input_source": ("输入来源", "Input source"), "gameplay": ("游戏观察", "Gameplay observations"),
    "facts": ("原生记录数", "Native records"), "play_link": ("实玩对照", "Gameplay comparison"),
    "NewRunAfterResultCopy": ("复制该行后开的相符新局，未验证粘贴", "Matching new run after copy, paste not verified"),
    "NoCorrelatedRunObservation": ("没有可靠关联的实玩记录", "No correlated run observation"),
    "NoTerminalBeforeRestart": ("此前启动未见结束记录", "No terminal event before restart"),
    "NoRecordedBatchId": ("没有原批次编号", "Original batch ID unavailable"),
    "DeliveredRow": ("原始交付行", "Original delivered row"),
    "manifest": ("归档清单", "Manifest"),
    "export_environment": ("导出环境", "Export environment"),
    "batch_search": ("最近一次批量搜索", "Latest batch search"),
    "stored_history": ("当时所选历史记录", "Selected stored history"),
    "manual_seed_check": ("最近一次手动单颗核验", "Latest manual seed check"),
    "editor_at_export": ("导出时的编辑器草稿", "Editor draft at export"),
    "seed_analysis": ("种子分析视图", "Seed analysis view"),
    "schema": ("格式", "Schema"), "utc": ("UTC 时间", "UTC time"),
    "game": ("游戏版本", "Game version"), "rt2": ("归档的 RT2 版本", "Reported RT2 version"),
    "rt2_build": ("RT2 构建标签", "RT2 build label"),
    "rt2_loaded_module_id": ("当时加载的 RT2 模块 ID（MVID）", "Loaded RT2 module ID (MVID)"),
    "rt2_startup_file_sha256": ("启动时确认模块对应的 DLL SHA-256", "Startup DLL SHA-256 (matching module ID)"),
    "rt2_legacy_file_sha256": ("旧记录的 DLL SHA-256（与加载模块的对应关系未知）",
                               "Legacy DLL SHA-256 (relationship to loaded module unknown)"),
    "unavailable": ("未取得", "Unavailable"),
    "seed": ("记录的种子", "Recorded seed"), "start_seed": ("扫描起始种子", "Scan start seed"),
    "id": ("关联编号", "Correlation ID"),
    "input_id": ("输入关联编号", "Input correlation ID"),
    "source": ("入口", "Entry point"), "verdict": ("当时的判定", "Recorded verdict"),
    "environment": ("筛选环境", "Search environment"), "context": ("当时的核验上下文", "Recorded check context"),
    "models": ("涉及的模型（含排除项等）", "Referenced models (including exclusions)"),
    "inputs": ("归档输入", "Archived inputs"), "coverage": ("采集状态", "Capture status"),
    "missing_parts": ("缺失项数", "Missing parts"),
    "missing_fields": ("缺失字段", "Missing fields"),
    "recorded": ("已记录", "recorded"), "not-recorded": ("包中未记录", "not recorded in this bundle"),
    "not-observed": ("未观察到", "not observed"), "missing": ("应有文件缺失", "expected entry missing"),
    "corrupt": ("损坏或格式无效", "damaged or invalid"), "unsupported": ("格式版本不支持", "unsupported schema"),
    "too-large": ("超过检查器读取上限", "above the inspection size limit"),
    "capture-failed": ("采集失败", "capture failed"), "partial": ("部分采集", "partial"),
    "observed": ("已采集", "observed"), "paired": ("编号对应", "correlation IDs match"),
    "mismatch": ("归档编号不一致", "correlation IDs differ"),
    "unlinked": ("有附件，缺对应记录供核对", "attachment present without a corresponding record"),
    "Workbench": ("工作台", "Workbench"), "SharePreview": ("分享预览", "Share preview"),
    "Match": ("符合", "Match"), "NoMatch": ("不符合", "No match"),
    "Unknown": ("未确认", "Unknown"), "Unsupported": ("不支持", "Unsupported"),
    "NotEvaluatedByPolicy": ("按设置未核验", "Not evaluated by policy"), "Cancelled": ("已取消", "Cancelled"),
    "Ordinary": ("普通", "Ordinary"), "Compatible": ("兼容", "Compatible"),
    "present": ("已记录", "present"), "absent": ("缺失", "missing"),
}


def show_text(report, language):
    index = 0 if language == "zh" else 1

    def label(key):
        return LABELS[key][index]

    def render(row, indent):
        for key, value in row.items():
            if key == "status":
                continue
            if key == "inputs":
                print(f"{indent}{label(key)} · {label(value['status'])}")
                render(value, indent + "  ")
                continue
            if key == "attention":
                for item in value:
                    outcome = item.get("outcome") or item["pairing"]
                    title = label(outcome) if outcome in LABELS else outcome
                    prior = label("previous_launch") if item["previous_launch"] else ""
                    step = f" / {item['step']}" if item.get("step") else ""
                    print(f"{indent}{label(key)} · {prior} {item['area']}{step} {title} · {item['id']} "
                          f"{item.get('file', '')} {item.get('pairing', '')}".rstrip())
                continue
            if key == "models":
                value = ", ".join((f"P{item['seat']} " if item["seat"] is not None else "") + item["model"] for item in value)
            elif key in ("missing_fields", "premises"):
                value = ", ".join(value)
            elif key in ("context", "description_present"):
                value = label("present" if value else "absent")
            elif key in ("source", "verdict", "stored_verdict", "recheck", "environment", "coverage", "kind", "play_link"):
                value = label(value)
            elif key == "link" and value in LABELS:
                value = label(value)
            elif value is None:
                value = label("unavailable")
            print(f"{indent}{label(key)} {value}")

    for section, row in report.items():
        print(f"{label(section)} · {label(row['status'])}")
        render(row, "  ")
    print(("以上为包内记录。当前环境的复查需要另行运行。",
           "This reports archived evidence. Rechecking in the current environment requires a separate run.")[index])


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", help="local RT2 feedback ZIP")
    parser.add_argument("--lang", choices=("zh", "en"), default="zh", help="display language")
    parser.add_argument("--json", action="store_true", help="emit a machine-readable summary")
    args = parser.parse_args()
    try:
        report = inspect(args.bundle)
    except (OSError, ValueError, zipfile.BadZipFile, zipfile.LargeZipFile):
        report = None
    if report is None:
        if args.json:
            print('{"status":"unreadable-archive"}')
        else:
            print("无法读取 RT2 反馈 ZIP。" if args.lang == "zh" else "Could not read an RT2 feedback ZIP.", file=sys.stderr)
        return 2

    if args.json:
        print(json.dumps(report, indent=2))
    else:
        show_text(report, args.lang)
    return int(any(row["status"] in PROBLEMS or row.get("inputs", {}).get("status") in PROBLEMS
                   for row in report.values()))


if __name__ == "__main__":
    sys.exit(main())
