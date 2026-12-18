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
ENTRY_LIMITS = dict.fromkeys((MANIFEST, ENVIRONMENT, SEARCH, MANUAL, EDITOR, ANALYSIS), 8 << 20)
ENTRY_LIMITS.update(dict.fromkeys((SEARCH_INPUTS, ANALYSIS_INPUTS), 64 << 20))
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
    if name in (SEARCH_INPUTS, ANALYSIS_INPUTS):
        # Dispose of large pool/authority sections after decoding. The summary
        # needs only the exporter's identity, coverage and existing missing fields.
        request = object_value(document.get("Request"))
        document = {key: document.get(key) for key in ("SchemaVersion", "Source", "CorrelationId", "Status", "Missing")}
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
    file_source = name.rsplit("/", 1)[1].removesuffix(".json")
    source_matches = recorded_source == source or coverage == "capture-failed" and recorded_source == file_source
    if actual is None or coverage is None or not source_matches:
        return {"status": "corrupt"}
    if any(value is not None and value != actual for value in (expected, nested_id, receipt_id)):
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
        "missing_parts": len(missing) if isinstance(missing, list) else None,
        "missing_fields": missing_fields,
    })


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

    def get(name, schemas=None):
        read_status, document = entries[name]
        claim = "included" if name == ENVIRONMENT and manifest else claims.get(name)
        state = document_status(read_status, claim, document, schemas)
        return state, document if state == "recorded" else {}

    status, env = get(ENVIRONMENT)
    report["export_environment"] = export_environment(status, env)

    status, search = get(SEARCH, (1,))
    batch = object_value(search.get("LatestAttempt"))
    request = object_value(batch.get("Request"))
    batch_id = safe_token(CORRELATION_ID, batch.get("BatchId"))
    if status == "recorded" and not batch:
        status = "not-observed"
    elif status == "recorded" and (batch_id is None or not request):
        status = "corrupt"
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
    return report


LABELS = {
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
            if key == "models":
                value = ", ".join((f"P{item['seat']} " if item["seat"] is not None else "") + item["model"] for item in value)
            elif key == "missing_fields":
                value = ", ".join(value)
            elif key == "context":
                value = label("present" if value else "absent")
            elif key in ("source", "verdict", "environment", "coverage"):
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
