"""Exercise offline release staging against explicit, locally archived releases."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify(tool, directory, receipt, *options, failures=()):
    result = subprocess.run(
        [
            "pwsh", "-NoProfile", "-File", str(tool),
            "-PublicationDirectory", str(directory),
            "-CandidateReceipt", str(receipt), *map(str, options),
        ],
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        timeout=45,
        check=False,
    )
    lines = [line for line in result.stdout.splitlines() if line.startswith("FAIL ")]
    if failures:
        assert result.returncode == 1, (result.returncode, result.stdout, result.stderr)
        assert len(lines) == len(failures), (lines, failures, result.stderr)
        for expected in failures:
            assert any(line.startswith(f"FAIL {expected}") for line in lines), (expected, lines)
    else:
        assert result.returncode == 0, (result.stdout, result.stderr)
        assert "matches candidate" in result.stdout


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_json(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False), encoding="utf-8")


def replace_once(path, old, new):
    content = path.read_text(encoding="utf-8-sig")
    assert content.count(old) == 1, (path, old)
    path.write_text(content.replace(old, new, 1), encoding="utf-8")


def refresh_receipt(directory, receipt):
    """Keep the outer hashes consistent so only the independent content checks can fail."""
    candidate = read_json(receipt)
    downloads = directory / "downloads"
    dll = directory / "workshop-candidate/content/RolltheSpire2/RolltheSpire2.dll"
    candidate["workshopContent"][dll.name] = digest(dll)
    for name in candidate["packages"]:
        if name.endswith(".zip"):
            candidate["packages"][name] = digest(downloads / name)
    checksum_file = downloads / "SHA256SUMS.txt"
    checksum_file.write_text("".join(
        f"{sha}  {name}\n" for name, sha in candidate["packages"].items() if name.endswith(".zip")
    ), encoding="utf-8")
    if checksum_file.name in candidate["packages"]:
        candidate["packages"][checksum_file.name] = digest(checksum_file)
    result = directory / "fixture-receipt.json"
    write_json(result, candidate)
    return result


def change_archive(path, replacements):
    temporary = path.with_suffix(".tmp")
    with zipfile.ZipFile(path) as original, zipfile.ZipFile(temporary, "w") as modified:
        for entry in original.infolist():
            if entry.filename not in replacements:
                modified.writestr(entry, original.read(entry))
        for name, data in replacements.items():
            if data is not None:
                modified.writestr(name, data, compress_type=zipfile.ZIP_DEFLATED)
    temporary.replace(path)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publication", type=Path, required=True)
    parser.add_argument("--receipt", type=Path, required=True)
    parser.add_argument("--previous-publication", type=Path, required=True)
    parser.add_argument("--previous-receipt", type=Path, required=True)
    parser.add_argument("--older-dll", type=Path, required=True, help="RC DLL with the same release version")
    parser.add_argument("--scratch", type=Path, required=True)
    args = parser.parse_args()

    tool = Path(__file__).resolve().parents[2] / "tools" / "Test-ReleaseStaging.ps1"
    candidate = read_json(args.receipt)
    version = candidate["version"]
    verify(tool, args.publication, args.receipt)
    verify(tool, args.previous_publication, args.previous_receipt)
    print("PASS selected and previous archived public releases", flush=True)

    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="release-staging-", dir=scratch) as temp:
        fixtures = Path(temp)
        assert fixtures.resolve().is_relative_to(scratch)

        def copy_fixture(name):
            destination = fixtures / name
            for folder in ("downloads", "release-notes", "workshop-candidate"):
                shutil.copytree(args.publication / folder, destination / folder)
            return destination

        stale = copy_fixture("stale-beta")
        replace_once(
            stale / "release-notes" / "workshop-home.zh-CN.txt",
            "公开测试版 0.115.0", "公开测试版 0.114.0",
        )
        verify(tool, stale, args.receipt, failures=("Workshop homepage zh-CN: Beta game version",))
        print("PASS wrong Workshop zh-CN beta points to homepage compatibility", flush=True)

        drift = copy_fixture("old-text")
        changelog = drift / "release-notes" / f"workshop-{version}.zh-CN.txt"
        replace_once(changelog, "优化部分界面的显示和滚动。", "改进了筛选条件的编辑体验。")
        verify(tool, drift, args.receipt, failures=(
            "Workshop changelog zh-CN: Missing or out-of-order text for workshopChangelog.zh: 优化部分界面的显示和滚动。",
        ))
        approved = fixtures / "approved-channel-copy.json"
        notes = changelog.read_text(encoding="utf-8")
        write_json(approved, {"workshopChangelog.zh": [
            line[2:] for line in notes.splitlines() if line.startswith("- ")
        ]})
        verify(tool, drift, args.receipt, "-ApprovedChannelCopy", approved)
        print("PASS old bullet diagnosed alone; explicit channel-only wording accepted", flush=True)

        platform = copy_fixture("channel-format")
        github = platform / "release-notes" / f"github-{version}.bilingual.md"
        body = github.read_text(encoding="utf-8").replace("\n- ", "\n* ")
        github.write_bytes((body + "\n## Downloads\n\nSee attached packages.\n").replace("\n", "\r\n").encode("utf-8"))
        verify(tool, platform, args.receipt)
        print("PASS independent GitHub formatting and download section allowed", flush=True)

        resources = copy_fixture("resource-drift")
        source = resources / "downloads" / f"RolltheSpire2-{version}-source.zip"
        project_name = "RolltheSpire2/RolltheSpire2.csproj"
        with zipfile.ZipFile(source) as archive:
            project = archive.read(project_name)
            ordinary = next(n for n in archive.namelist() if n.endswith("-header.br"))
            cost = next(n for n in archive.namelist() if n.endswith("/CanonicalCostReference.json"))
            seed = next(n for n in archive.namelist() if "/DeveloperSeeds/" in n and n.endswith(".json"))
            replacements = {
                ordinary: archive.read(ordinary) + b"\0",
                cost: archive.read(cost) + b"\n",
                seed: None,
                "RolltheSpire2/OfficialPresets/new.json": b"{}",
                "RolltheSpire2/DeveloperSeeds/other.json": b"{}",
                "RolltheSpire2/OfficialPresets/nested/not-included.json": b"{}",
            }
        change_archive(source, replacements)
        verify(tool, resources, refresh_receipt(resources, args.receipt), failures=(
            f"Embedded resource RolltheSpire2.OrdinarySearch.{Path(ordinary).name}: {ordinary} SHA-256",
            f"Embedded resource RolltheSpire2.Search.FamilyExecution.CanonicalCostReference.json.gz: {cost} SHA-256",
            f"Embedded resource RolltheSpire2.DeveloperSeeds.{Path(seed).name}: Not declared",
            "Embedded resource RolltheSpire2.OfficialPresets.new.json: Missing",
            "Embedded resource RolltheSpire2.DeveloperSeeds.other.json: Missing",
        ))
        print("PASS new, stale, precompressed and generated resources diagnosed by name", flush=True)

        # Research files can stay in the archive. Only a declared pattern selects them.
        maps = copy_fixture("map-resources")
        map_zip = maps / "downloads" / source.name
        map_file = "RolltheSpire2/Search/Selectivity/MapEvidence/test.paired.br"
        change_archive(map_zip, {map_file: b"fixture"})
        verify(tool, maps, refresh_receipt(maps, args.receipt))
        added = (b'<ItemGroup><EmbeddedResource Include="Search/Selectivity/MapEvidence/*.paired.br" '
                 b'LogicalName="RolltheSpire2.MapEvidence.%(Filename)%(Extension)" />'
                 b'<EmbeddedResource Include="MissingGroup/*.json" /></ItemGroup>')
        change_archive(map_zip, {project_name: project.replace(b"</Project>", added + b"</Project>")})
        verify(tool, maps, refresh_receipt(maps, args.receipt), failures=(
            "Source resource declarations: No source ZIP files match MissingGroup/*.json",
            "Embedded resource RolltheSpire2.MapEvidence.test.paired.br: Missing",
        ))
        print("PASS declared paired data and empty groups checked independently of retained files", flush=True)

        # No project evaluation. Unknown conditions cannot silently bypass comparison.
        conditional = project.replace(b'<EmbeddedResource ', b'<EmbeddedResource Condition="false" ', 1)
        change_archive(source, {project_name: conditional})
        verify(tool, resources, refresh_receipt(resources, args.receipt),
               failures=("Source resource declarations: Unsupported resource declaration",))
        print("PASS conditional declaration reported as unsupported", flush=True)

        different_payload = copy_fixture("different-dll")
        dll = different_payload / "workshop-candidate/content/RolltheSpire2/RolltheSpire2.dll"
        shutil.copyfile(args.older_dll, dll)
        verify(tool, different_payload, args.receipt, failures=("Workshop staged RolltheSpire2.dll: Candidate SHA-256",))
        print("PASS older DLL with the same version isolated to Workshop payload", flush=True)

        # Make every binary hash agree on the RC DLL to exercise the independent embedded-copy check.
        downloads = different_payload / "downloads"
        mod_zip = downloads / f"RolltheSpire2-{version}.zip"
        change_archive(mod_zip, {"RolltheSpire2/RolltheSpire2.dll": dll.read_bytes()})
        altered_receipt = refresh_receipt(different_payload, args.receipt)
        suffix = ".gz" if b"<_Rt2Text " in project else ""
        verify(tool, different_payload, altered_receipt, failures=(
            f"Embedded resource RolltheSpire2.Texts.zh.DeveloperNotes.release.json{suffix}: ",
            f"Embedded resource RolltheSpire2.Texts.en.DeveloperNotes.release.json{suffix}: ",
            "Public source notes zh: Release text count", "Public source notes en: Release text count",
            "GitHub copy zh: Missing or out-of-order text for github.zh:",
            "GitHub copy en: Missing or out-of-order text for github.en:",
            "Workshop changelog zh-CN: Missing or out-of-order text for workshopChangelog.zh:",
            "Workshop changelog en-US: Missing or out-of-order text for workshopChangelog.en:",
            "Workshop homepage zh-CN: Missing or out-of-order text for workshopHome.zh:",
            "Workshop homepage en-US: Missing or out-of-order text for workshopHome.en:",
        ))
        print("PASS matching hashes still expose stale embedded copy in both languages", flush=True)


if __name__ == "__main__":
    main()
