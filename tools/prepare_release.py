"""Check a local MoaView tag and stage just its four GitHub release assets."""
import argparse
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
ARTIFACTS = ROOT / "artifacts"
SUMS = "SHA256SUMS.txt"


def entries(archive, prefix):
    files = {}
    seen = set()
    for item in archive.infolist():
        if not item.filename.startswith(prefix):
            raise ValueError(f"Wrong ZIP root: {item.filename}")
        name = item.filename[len(prefix):].rstrip("/")
        parts = name.casefold().split("/")
        if (not name or "\\" in name or ":" in name or name.casefold() in seen
                or any(part in ("", ".", "..", "data", ".git") for part in parts)):
            raise ValueError(f"Unexpected archive path: {item.filename}")
        seen.add(name.casefold())
        if not item.is_dir():
            files[name] = item
    return files


def digest(stream):
    return hashlib.file_digest(stream, "sha256").hexdigest()


def check(directory, version):
    tag = f"refs/tags/v{version}"
    snapshot = subprocess.check_output(
        ["git", "-c", "core.autocrlf=false", "archive", "--format=zip", tag], cwd=ROOT
    )
    with ZipFile(BytesIO(snapshot)) as tree:
        sources = {name: tree.read(item) for name, item in entries(tree, "").items()}
    if ElementTree.fromstring(sources["Directory.Build.props"]).findtext("./PropertyGroup/Version") != version:
        raise ValueError("Version in the tagged source does not match the tag")

    sums = []
    for kind in ("win-x64", "samples", "source"):
        base = f"MoaView-{version}-{kind}"
        path = directory / f"{base}.zip"
        with ZipFile(path) as archive:
            files = entries(archive, base + "/")
            if kind == "source":
                if files.keys() != sources.keys():
                    raise ValueError(f"Source file list differs from tag: {sorted(files.keys() ^ sources.keys())}")
                for name, data in sources.items():
                    if archive.read(files[name]) != data:
                        raise ValueError(f"Source differs from tag: {name}")
            elif kind == "samples":
                if (len(files) < 2 or archive.testzip() is not None
                        or archive.read(files["시작하기.txt"]) != sources["docs/기능확인.txt"]):
                    raise ValueError("Sample archive or its guide does not match this release")
            else:
                required = {"MoaView.exe", "MoaView.DecodeHost.exe", "MoaRaw.dll", "frames/MoaView.FrameReader.exe"}
                if not required.issubset(files):
                    raise ValueError(f"Missing application files: {sorted(required - files.keys())}")
                if f"MoaView/{version}" not in json.loads(archive.read(files["MoaView.deps.json"]))["libraries"]:
                    raise ValueError("Portable app version differs from tag")
                remaining = dict(files)
                manifest = archive.read(remaining.pop(SUMS)).decode("utf-8-sig")
                for line in manifest.splitlines():
                    expected, name = line.split("  ", 1)
                    with archive.open(remaining.pop(name.replace("\\", "/"))) as stream:
                        if digest(stream) != expected.lower():
                            raise ValueError(f"Portable file checksum mismatch: {name}")
                if remaining:
                    raise ValueError(f"Unlisted portable files: {sorted(remaining)}")
        with path.open("rb") as stream:
            sums.append(f"{digest(stream)}  {path.name}\n")
        print(f"OK {path.name} ({len(files)} files)")
    return "".join(sums).encode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag", help="e.g. v0.7.0")
    parser.add_argument("--verify", type=Path, help="verify four downloaded assets without creating any files")
    args = parser.parse_args()
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", args.tag):
        parser.error("expected vMAJOR.MINOR.PATCH")
    version = args.tag[1:]
    names = [f"MoaView-{version}-{kind}.zip" for kind in ("win-x64", "samples", "source")]
    target = ARTIFACTS / "releases" / args.tag
    if args.verify:
        if {p.name for p in args.verify.iterdir()} != set(names + [SUMS]):
            raise ValueError("Expected exactly three archives and SHA256SUMS.txt")
        sums = check(args.verify, version)
        if (args.verify / SUMS).read_bytes() != sums or (target / SUMS).read_bytes() != sums:
            raise ValueError("Downloaded files differ from the staged release")
        print(f"Verified downloaded assets against {target / SUMS}")
        return
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as scratch:
        staging = Path(scratch) / args.tag
        staging.mkdir()
        for name in names:
            shutil.copyfile(ARTIFACTS / name, staging / name)
        (staging / SUMS).write_bytes(check(staging, version))
        if target.exists():
            if ({p.name for p in target.iterdir()} != set(names + [SUMS])
                    or (target / SUMS).read_bytes() != (staging / SUMS).read_bytes()
                    or check(target, version) != (staging / SUMS).read_bytes()):
                raise ValueError(f"Existing release differs. Left untouched: {target}")
        else:
            staging.rename(target)
    print(f"Ready for manual upload: {target}")


if __name__ == "__main__":
    main()
