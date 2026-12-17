"""Verify local camera fixtures and (optionally) a finished --camera-raw smoke log."""
import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile

TOOLS = Path(__file__).resolve().parent
CACHE = TOOLS.parent / ".tools"


def verify_input(path, expected, size):
    if path.stat().st_size != size:
        raise ValueError(f"Unexpected size for {path.name}")
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
            raise ValueError(f"Checksum mismatch for {path.name}")


def optional_download(path, expected, size, url):
    # Explicit developer command only. Never overwrite an existing input.
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=path.parent) as directory:
        staged = Path(directory) / "download"
        subprocess.run(["curl.exe", "-fLsS", "--proto", "=https", "--proto-redir", "=https",
                        "--max-filesize", str(size), "--max-time", "180", "--retry", "2",
                        "-o", str(staged), url], check=True)
        verify_input(staged, expected, size)
        staged.rename(path)


def verify(fetch, log):
    names = set()
    total = 0
    for line in (TOOLS / "raw_reference_files.txt").read_text(encoding="utf-8").splitlines():
        if not line or line.startswith("#"):
            continue
        expected, size, relative, url = line.split("|")
        if not re.fullmatch(r"raw-media/\d+\.[a-z0-9]+|lightfields/original\.lf[pr]", relative):
            raise ValueError("Unexpected reference path")
        if not url.startswith(("https://raw.pixls.us/getfile.php/",
                               "https://raw.githubusercontent.com/imageio/imageio-binaries/master/images/")):
            raise ValueError("Unrecognized reference source")
        path = CACHE / relative
        if path.name in names:
            raise ValueError(f"Duplicate camera fixture {path.name}")
        size = int(size)
        if fetch and not path.exists():
            optional_download(path, expected, size, url)
        verify_input(path, expected, size)
        names.add(path.name)
        total += size
    if len(names) != 61 or total != 1907340406:
        raise ValueError("Reference manifest changed")
    print(f"PASS  {len(names)} camera originals, {total} bytes, all file sizes and SHA-256 digests match")
    if log:
        records = re.findall(r"^PASS\s+(\S+) (Embedded|Developed) to (Developed|Reduced) (\d+)x(\d+) in \d+ms",
                             log.read_text(encoding="utf-8-sig"), re.M)
        if len(records) != len(names) or {r[0] for r in records} != names:
            raise ValueError("Test log does not cover the same input set exactly once")
        reduced = {name for name, first, mode, w, h in records if mode == "Reduced"}
        if reduced != {"3900.iiq", "6565.3fr", "7176.raf"} or sum(r[1] == "Embedded" for r in records) != 45:
            raise ValueError("Unexpected development or preview mode")
        print("PASS  All 61 matched the log, 45 previews, 16 direct, 58 native size, 3 reduced")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fetch", action="store_true", help="Download missing public test originals (up to 1.91 GB)")
    parser.add_argument("--log", type=Path, help="Optional UTF-8 log of a --camera-raw or -ReferenceRaw run")
    options = parser.parse_args()
    verify(options.fetch, options.log)
