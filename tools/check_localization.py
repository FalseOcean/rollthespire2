"""Read-only RT2 translation checks and module-level translation queues (Python 3.10+)."""
import argparse
from collections import Counter, defaultdict
from io import BytesIO
import json
from pathlib import Path
import re
import subprocess
import sys
import tarfile

ROOT = Path(__file__).resolve().parents[1]
TEXTS = ROOT / "Texts"
UI = ("UI/legacy.json", "UI/workbench.json")
RELEASE = "DeveloperNotes/release.json"
SLOTS = re.compile(r"\{\d+(?:,-?\d+)?(?::[^{}\r\n]+)?\}")
LINKS = re.compile(r"\{\{[^{}]+\}\}|\[\[([^|\]]+)(?:\|[^\]]+)?\]\]")


def unique(pairs):
    result = {}
    for k, v in pairs:
        if k in result:
            raise ValueError(f"duplicate key {k}")
        result[k] = v
    return result


def parse(raw):
    return json.loads(raw, object_pairs_hook=unique)


def strings(data, path=()):
    if isinstance(data, str):
        yield "/".join(path), data
    elif isinstance(data, dict):
        for key, value in data.items():
            yield from strings(value, (*path, key))
    elif isinstance(data, list):
        for i, value in enumerate(data):
            yield from strings(value, (*path, str(i)))
    elif data is not None:
        raise ValueError(f"expected string at {path}")


def rows(file, raw):
    if file.endswith(".md"):
        return {"body": raw.replace("\r\n", "\n").strip()}
    data = parse(raw)
    if not isinstance(data, dict):
        raise ValueError("expected object")
    if file in UI and not all(isinstance(v, str) for v in data.values()):
        raise ValueError("expected string values")
    if file.startswith("SeedLibrary/") and not all(
            isinstance(entry, dict) and entry and all(isinstance(v, str) for v in entry.values())
            for entry in data.values()):
        raise ValueError("expected seed IDs with string fields")
    if file == RELEASE:
        # Identify updates by stable version instead of shifting array offsets.
        if data.get("Id") != "release" or not isinstance(data.get("Title"), str) or not data["Title"].strip():
            raise ValueError("invalid release identity or title")
        versions = {}
        for block in data["Blocks"]:
            if "ReleaseVersion" in block:
                version = block["ReleaseVersion"]
                if (version in versions or block["Type"] != "Heading" or
                        not block["Text"].startswith(f"RT2 {version}")):
                    raise ValueError(f"invalid release heading {version}")
                versions[version] = []
            if not versions:
                raise ValueError("missing initial release heading")
            versions[version].append(block)
        data["Blocks"] = versions
    # The legacy Chinese recommendation note belongs to the saved entry.
    # Only title, description and instructions are localized by the provider.
    if file == "SeedLibrary/seeds.json":
        for entry in data.values():
            entry.pop("note", None)
    return dict(strings(data))


def baseline(ref, codes):
    if not ref:
        return {}
    commit = subprocess.check_output(["git", "rev-parse", "--verify", "--end-of-options",
                                      ref + "^{commit}"], cwd=ROOT, text=True).strip()
    raw = subprocess.check_output(["git", "archive", commit, "Texts"], cwd=ROOT)
    old = {}
    with tarfile.open(fileobj=BytesIO(raw)) as archive:
        for item in archive:
            if not item.isfile() or item.name.count("/") < 2:
                continue
            _, code, file = item.name.split("/", 2)
            if code in codes and in_scope(file):
                old[code, file] = rows(file, archive.extractfile(item).read().decode("utf-8-sig"))
    return old


def in_scope(file):
    return file in (*UI, RELEASE, "SeedLibrary/seeds.json", "SeedLibrary/presets.json") or (
        file.startswith("Encyclopedia/v115/") and file.endswith(".md"))


def glossary(folder, code):
    terms = defaultdict(set)
    if folder and code not in ("en", "zh"):
        for line in (folder / f"{code}.tsv").read_text(encoding="utf-8-sig").splitlines():
            zh, en, localized, category = line.split("\t")
            terms[zh, en].add(localized)
    return terms


def tokens(text):
    return Counter(m[1] or m[0] for m in LINKS.finditer(text))


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("codes", nargs="*", help="target codes (default: all)")
    cli.add_argument("--base", help="Git revision for added, changed and removed strings")
    cli.add_argument("--terms", type=Path, help="local directory with CODE.tsv game glossaries")
    cli.add_argument("--view", type=Path, help="write a module-sorted JSONL review queue outside Texts")
    cli.add_argument("--module", help="limit exported rows to this module prefix")
    args = cli.parse_args()
    registry = parse((TEXTS / "languages.json").read_text(encoding="utf-8-sig"))
    codes = [row["Code"] for row in registry]
    for field in ("Code", "Locale", "GameCode", "Name"):
        if len({row[field].casefold() for row in registry}) != len(codes):
            cli.error(f"duplicate {field}")
    targets = args.codes or codes
    if set(targets) - set(codes):
        cli.error("unknown language code")
    if args.module and not args.view:
        cli.error("--module requires --view")
    if args.view and args.view.resolve().is_relative_to(TEXTS.resolve()):
        cli.error("keep review files outside Texts")
    old = baseline(args.base, set(targets) | {"en", "zh"})
    files = sorted(p.relative_to(TEXTS / "en").as_posix()
                   for p in (TEXTS / "en").rglob("*") if p.is_file() and in_scope(p.relative_to(TEXTS / "en").as_posix()))
    index = parse((ROOT / "Infrastructure/DeveloperNotes/index.json").read_text(encoding="utf-8-sig"))
    version = next(c["AcknowledgementVersion"] for c in index["Chapters"] if c["Id"] == "release")
    errors = warnings = 0
    queue = []

    def report(reason, warning=False):
        nonlocal errors, warnings
        errors += not warning
        warnings += warning
        print(("review" if warning else "error"), reason)

    for directory in TEXTS.iterdir():
        if directory.is_dir() and directory.name not in codes:
            report(f"unregistered language {directory.name}")
    for required in (*UI, RELEASE, "SeedLibrary/presets.json", "SeedLibrary/seeds.json"):
        if required not in files:
            report(f"missing en/{required}")
    if not any(f.endswith(".md") for f in files):
        report("missing current encyclopedia")

    def read(code, file):
        path = TEXTS / code / file
        try:
            result = rows(file, path.read_text(encoding="utf-8-sig"))
            if not result:
                raise ValueError("empty resource")
            if file == RELEASE and result.get(f"Blocks/{version}/0/ReleaseVersion") != version:
                raise ValueError(f"missing current release {version}")
            return result
        except (ValueError, OSError, TypeError, KeyError, AttributeError) as exc:
            report(f"{code}/{file}: {exc}")
            return {}

    sources = {c: {f: read(c, f) for f in files} for c in ("zh", "en")}
    for file in files:
        if file != RELEASE and sources["zh"][file].keys() != sources["en"][file].keys():
            report(f"zh/en key mismatch: {file}")
    for code in targets:
        terms = glossary(args.terms, code)
        local = sources[code] if code in sources else {f: read(code, f) for f in files}
        for path in (TEXTS / code).glob("Encyclopedia/v115/*.md"):
            if path.relative_to(TEXTS / code).as_posix() not in files:
                report(f"unexpected article {path}")
        shared = local[UI[0]].keys() & local[UI[1]].keys()
        for key in sorted(shared):
            same = [lang[UI[0]].get(key) == lang[UI[1]].get(key) for lang in sources.values()]
            if same[0] == same[1] and same[0] != (local[UI[0]][key] == local[UI[1]][key]):
                report(f"{code}/UI/{key}: compare legacy and workbench", True)
        print(f"{code}: {len(files)} files, {len(shared)} shared UI keys")
        for file in sorted(set(files) | {f for c, f in old if c in ("zh", "en")}):
            en, zh = (sources[c].get(file, {}) for c in ("en", "zh"))
            before, chinese = (old.get((c, file), {}) for c in ("en", "zh"))
            translated = local.get(file, {})
            for key in sorted(en.keys() | zh.keys() | translated.keys() | before.keys() | chinese.keys()):
                if (file == RELEASE and key.startswith("Blocks/") and not key.startswith(f"Blocks/{version}/")
                        and code not in ("en", "zh") and key not in translated):
                    continue
                location = f"{code}/{file}/{key}"
                source, target = en.get(key), translated.get(key)
                state = ""
                if args.base:
                    if key not in en and key in before:
                        state = "removed"
                    elif key in en and key not in before:
                        state = "added"
                    elif source != before.get(key) or zh.get(key) != chinese.get(key):
                        state = "changed"
                if target is None and source is not None:
                    state = state or "missing"
                    if translated:
                        report(f"{location}: missing")
                elif target is not None and source is None:
                    report(f"{location}: extra")
                elif target is not None:
                    if bool(source.strip()) != bool(target.strip()) or (file.endswith(".md") and not target.strip()):
                        report(f"{location}: blank mismatch")
                    if file in UI and (Counter(SLOTS.findall(source)) != Counter(SLOTS.findall(target)) or
                                       re.search("[{}]", SLOTS.sub("", target))):
                        report(f"{location}: invalid placeholders")
                    if file.endswith(".md") and tokens(target) not in (tokens(source), tokens(zh.get(key, ""))):
                        report(f"{location}: changed article links or model IDs")
                    if file == RELEASE and (key == "Id" or key.endswith(("/Type", "/ReleaseVersion"))) and target != source:
                        report(f"{location}: changed metadata")
                    options = terms.get((zh.get(key), source))
                    if options and target not in options:
                        report(f"{location}: {target!r} vs {sorted(options)}", True)
                    if state == "changed" and target == old.get((code, file), {}).get(key):
                        state = "review-unchanged"
                        report(f"{location}: source changed, check existing translation", True)
                if args.view and (state or not args.base):
                    module = ".".join(key.split(".")[:2]) if file in UI else file.split("/")[0]
                    if not args.module or module.startswith(args.module):
                        queue.append(dict(module=module, code=code, file=file, key=key, status=state,
                                          zh=zh.get(key), en=source, target=target,
                                          old_zh=chinese.get(key), old_en=before.get(key)))
    if args.view:
        queue.sort(key=lambda row: (row["module"], row["file"], row["key"], row["code"]))
        args.view.parent.mkdir(parents=True, exist_ok=True)
        with args.view.open("w", encoding="utf-8") as out:
            for row in queue:
                print(json.dumps(row, ensure_ascii=False), file=out)
    print(f"errors={errors} review={warnings} exported={len(queue)}")
    return int(errors > 0)


if __name__ == "__main__":
    sys.exit(main())
