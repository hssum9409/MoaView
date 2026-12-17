"""Create a reproducible source-only payload for the GoPro VC-5 reader."""
from hashlib import sha256
from pathlib import Path
from tarfile import TarInfo, USTAR_FORMAT, open as tar_open

root = Path(__file__).resolve().parents[1] / ".tools"
archive = root / "gpr-446c736a.tar.gz"
target = root / "gpr-vc5-446c736a.tar"
if sha256(archive.read_bytes()).hexdigest() != "ddb09f4910f07f43e7d93dbda41d20a6af572be5ac7032052f2fa24b33aeeb0c":
    raise ValueError("Unexpected GoPro source archive")

with tar_open(archive, "r:gz") as src, tar_open(target, "w", format=USTAR_FORMAT) as dest:
    for item in sorted(src.getmembers(), key=lambda e: e.name):
        if not item.isfile():
            continue
        name = item.name.split("/", 1)[1]
        if name not in ("LICENSE-MIT", "LICENSE-APACHE") and not name.startswith((
            "source/lib/common/", "source/lib/vc5_common/", "source/lib/vc5_decoder/"
        )):
            continue
        header = TarInfo("gpr-446c736a/" + name)
        header.size = item.size
        dest.addfile(header, src.extractfile(item))
print(target.name, sha256(target.read_bytes()).hexdigest().upper())
