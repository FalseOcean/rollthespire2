"""Check shipped resources and common ways inline UI copy can reappear."""
from pathlib import Path
import json
import re

ROOT = Path(__file__).resolve().parents[2]
TEXTS = ROOT / "Texts"


def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Duplicate JSON key {key}")
        result[key] = value
    return result


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def slots(value):
    return set(re.findall(r"(?<!\{)\{([0-9]+)", value))


def resources():
    languages = load(TEXTS / "languages.json")
    codes = {row["Code"] for row in languages}
    assert {"en", "zh"} <= codes and len(codes) == len(languages)
    assert len({row["Locale"].casefold() for row in languages}) == len(codes)
    assert codes == {p.name for p in TEXTS.iterdir() if p.is_dir()}
    keys = set()
    for row in languages:
        code = row["Code"]
        assert re.fullmatch("[a-z][a-z0-9_]*", code) and row["Name"].strip()
        for group in ("legacy", "workbench"):
            catalog = Path("UI", group + ".json")
            baseline = load(TEXTS / "en" / catalog)
            keys.update(baseline)
            path = TEXTS / code / catalog
            if code not in {"zh", "en"} and not path.exists():
                continue
            values = load(path)
            if code in {"zh", "en"}:
                assert values.keys() == baseline.keys(), path
            for key, value in values.items():
                assert key in baseline and isinstance(value, str), (path, key)
                if value.strip():
                    assert slots(value) == slots(baseline[key]), (path, key)
    return keys


# Input tokens in older notices and Markdown are parsed, not rendered.
INPUTS = {"战斗使用身份预测", "假设除本瓶", r"生成 (\d+)，入槽 (\d+)", "适用版本："}
DISPLAY = re.compile(r'(?:\b(?:Text|PlaceholderText|AccessibilityName|TooltipText)\s*=|\b(?:Label|Button|AddItem|SetStatus|ReceiptText)\()\s*"([^"]*[a-zA-Z]{2,}[^"]*)"')
BRANDS = {"RT2", r"RT2\n›", "RolltheSpire2", "RolltheSpire2 · "}


def check_source(keys):
    for folder in ("Ui", "Presentation", "Bootstrap", "Infrastructure", "Compatibility"):
        for path in (ROOT / folder).rglob("*.cs"):
            source = path.read_text(encoding="utf-8-sig")
            for key in re.findall(r'\.(?:Get|Format)\("([\w.]+\.[\w.]+)"\s*[,)]', source):
                assert key in keys, (path, key)
            if folder not in {"Ui", "Presentation"}:
                continue
            for number, line in enumerate(source.splitlines(), 1):
                if line.lstrip().startswith("//") or "throw new " in line:
                    continue
                for literal in re.findall(r'"([^"\n]*[\u4e00-\u9fff][^"\n]*)"', line):
                    assert literal in INPUTS, (path, number, literal)
                for literal in DISPLAY.findall(line):
                    assert literal in BRANDS, (path, number, literal)


if __name__ == "__main__":
    keys = resources()
    check_source(keys)
    print(f"PASS declared UI languages, resource keys and placeholders, inline copy ({len(keys)} distinct keys)")
