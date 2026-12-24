"""Stage a manual release. Public executables require a separate, audited build."""
import argparse
import hashlib
import json
import re
import shutil
import stat
import subprocess
import tempfile
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
ARTIFACTS = ROOT / "artifacts"
SUMS = "SHA256SUMS.txt"
PUBLIC_KINDS = ("samples", "source")
PRIVATE_KINDS = ("win-x64", *PUBLIC_KINDS)
INSTALLER_INPUTS = ("MoaView.iss", "SetupWizard.iss", "UpdateWizard.iss", "SetupAssociations.iss", "SetupWizardTests.iss", "BuildInstaller.ps1", "BootstrapInstaller.ps1", "VerifyInstaller.ps1")


def entries(archive, prefix):
    files = {}
    seen = set()
    for item in archive.infolist():
        if not item.filename.startswith(prefix):
            raise ValueError(f"Wrong ZIP root: {item.filename}")
        name = item.filename[len(prefix):].rstrip("/")
        parts = name.casefold().split("/")
        if (item.orig_filename != item.filename or not name or "\\" in name or ":" in name or name.casefold() in seen
                or any(part in ("", ".", "..", "data", ".git") or part.endswith((" ", "."))
                       or any(ord(c) < 32 for c in part) for part in parts)):
            raise ValueError(f"Unexpected archive path: {item.filename}")
        seen.add(name.casefold())
        if not item.is_dir():
            files[name] = item
    return files


def digest(stream):
    return hashlib.file_digest(stream, "sha256").hexdigest()


def read_sources(version, candidate=False):
    if candidate:
        names = subprocess.check_output(["git", "ls-files", "--cached", "--others", "--exclude-standard", "-z"], cwd=ROOT)
        paths = [name.decode("utf-8") for name in names.split(b"\0") if name]
        if any((ROOT / name).is_symlink() or not (ROOT / name).is_file() for name in paths):
            raise ValueError("Unresolved, missing or symbolic file in candidate")
        return {name: (ROOT / name).read_bytes() for name in paths}
    tag = f"refs/tags/v{version}"
    snapshot = subprocess.check_output(
        ["git", "-c", "core.autocrlf=false", "archive", "--format=zip", tag], cwd=ROOT
    )
    with ZipFile(BytesIO(snapshot)) as tree:
        return {name: tree.read(item) for name, item in entries(tree, "").items()}


def check_public_metadata(archive, files):
    if (archive.comment or len(files) != len(archive.infolist())
            or any(item.comment or item.extra or stat.S_ISLNK(item.external_attr >> 16)
                   or item.flag_bits & 1 for item in files.values())):
        raise ValueError("Unexpected metadata, directory or symlink in the public ZIP")


def check_portable(archive, files, version):
    required = {"MoaView.exe", "MoaView.dll", "MoaView.deps.json", "MoaView.DecodeHost.exe",
                "MoaRaw.dll", "frames/MoaView.FrameReader.exe", SUMS}
    if not required.issubset(files):
        raise ValueError(f"Missing application files: {sorted(required - files.keys())}")
    if f"MoaView/{version}" not in json.loads(archive.read(files["MoaView.deps.json"]))["libraries"]:
        raise ValueError("Portable app version differs from the release")
    remaining = dict(files)
    manifest = archive.read(remaining.pop(SUMS)).decode("utf-8-sig")
    for line in manifest.splitlines():
        expected, name = line.split("  ", 1)
        item = remaining.pop(name.replace("\\", "/"), None)
        if not item or not re.fullmatch("[a-fA-F0-9]{64}", expected):
            raise ValueError(f"Unexpected portable checksum entry: {name}")
        with archive.open(item) as stream:
            if digest(stream) != expected.lower():
                raise ValueError(f"Portable file checksum mismatch: {name}")
    if remaining:
        raise ValueError(f"Unlisted portable files: {sorted(remaining)}")


def check_installer(directory, version, sources, require_proof):
    from verify_public_binary import no_machine_paths
    path = directory / f"MoaView-{version}-Setup-x64.exe"
    if not 0 < path.stat().st_size <= 384 * 1024 * 1024:
        raise ValueError("Unexpected installer size")
    data = path.read_bytes()
    if not data.startswith(b"MZ"):
        raise ValueError("Invalid installer header")
    no_machine_paths(path.name, data)
    sha = hashlib.sha256(data).hexdigest()
    if require_proof:
        proof = ARTIFACTS / "public-builds" / (path.name + ".verified.json")
        if not proof.is_file() or proof.is_symlink():
            raise ValueError("Run VerifyInstaller.ps1 -InstallPlayback before staging Setup")
        with (directory / f"MoaView-{version}-win-x64.zip").open("rb") as content:
            portable = digest(content)
        expected = {"version": version, "installer": sha, "portable": portable, "media": True,
                    "inputs": {name: hashlib.sha256(sources["tools/" + name]).hexdigest() for name in INSTALLER_INPUTS}}
        if json.loads(proof.read_bytes()) != expected:
            raise ValueError("Installer, portable ZIP or packaging inputs differ from the verified release")
    print(f"OK {path.name} ({len(data)} bytes)")
    return f"{sha}  {path.name}\n"


def check(directory, version, *, public=False, generated=None, executable=False, installer=False, candidate=False):
    sources = read_sources(version, candidate)
    if ElementTree.fromstring(sources["Directory.Build.props"]).findtext("./PropertyGroup/Version") != version:
        raise ValueError("Source version differs from the requested version")

    sums = []
    for kind in (PUBLIC_KINDS if public and not executable else PRIVATE_KINDS):
        base = f"MoaView-{version}-{kind}"
        path = directory / f"{base}.zip"
        with ZipFile(path) as archive:
            files = entries(archive, base + "/")
            if public:
                check_public_metadata(archive, files)
            if kind == "source":
                if files.keys() != sources.keys():
                    raise ValueError(f"Source file list differs from tag: {sorted(files.keys() ^ sources.keys())}")
                for name, data in sources.items():
                    if archive.read(files[name]) != data:
                        raise ValueError(f"Source differs from tag: {name}")
                    if public and (name.lower().endswith((".dll", ".exe", ".pdb", ".nupkg", ".zip", ".msi"))
                                   or data.startswith(b"MZ")):
                        raise ValueError(f"Unexpected binary in public source: {name}")
            elif kind == "samples":
                if (len(files) < 2 or archive.testzip() is not None
                        or archive.read(files["시작하기.txt"]) != sources["docs/기능확인.txt"]):
                    raise ValueError("Sample archive or its guide does not match this release")
                if generated is not None:
                    if files.keys() != generated.keys():
                        raise ValueError("Sample list differs from the generated set")
                    for name, data in generated.items():
                        if archive.read(files[name]) != data:
                            raise ValueError(f"Sample differs from generated input: {name}")
            else:
                if public:
                    from verify_public_binary import audit
                    revision = None if candidate else subprocess.check_output(
                        ["git", "rev-parse", f"refs/tags/v{version}^{{commit}}"], cwd=ROOT).strip().decode("ascii")
                    audit(archive, files, version, sources, local_build=generated is not None, revision=revision)
                check_portable(archive, files, version)
        with path.open("rb") as stream:
            sums.append(f"{digest(stream)}  {path.name}\n")
        print(f"OK {path.name} ({len(files)} files)")
    if installer:
        if not public or not executable:
            raise ValueError("Installer requires the public portable package")
        sums.append(check_installer(directory, version, sources, require_proof=generated is not None))
    return "".join(sums).encode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag", help="e.g. v0.7.0")
    parser.add_argument("--public", action="store_true", help="stage only source and generated samples")
    parser.add_argument("--include-executable", action="store_true", help="include only the audited public-builds ZIP")
    parser.add_argument("--include-installer", action="store_true", help="add the installer verified against that same ZIP")
    parser.add_argument("--candidate", action="store_true", help="local public preview against working files, never a tagged release")
    parser.add_argument("--verify", type=Path, help="verify downloaded assets against a staged release")
    args = parser.parse_args()
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", args.tag):
        parser.error("expected vMAJOR.MINOR.PATCH")
    version = args.tag[1:]
    if (args.include_executable or args.candidate) and not args.public:
        parser.error("--include-executable and --candidate require --public")
    if args.include_installer and not args.include_executable:
        parser.error("--include-installer requires --public --include-executable")
    options = dict(public=args.public, executable=args.include_executable, installer=args.include_installer, candidate=args.candidate)
    kinds = PUBLIC_KINDS if args.public and not args.include_executable else PRIVATE_KINDS
    names = [f"MoaView-{version}-{kind}.zip" for kind in kinds]
    if args.include_installer:
        names.append(f"MoaView-{version}-Setup-x64.exe")
    group = "public-releases" if args.public else "releases"
    target = ARTIFACTS / ("candidates" if args.candidate else group) / args.tag

    def exact_files(directory):
        return (not directory.is_symlink() and not directory.is_junction()
                and {p.name for p in directory.iterdir()} == set(names + [SUMS])
                and all(p.is_file() and not p.is_symlink() for p in directory.iterdir()))

    if args.verify:
        if not exact_files(args.verify) or not exact_files(target):
            raise ValueError(f"Expected exactly {len(names)} release files and SHA256SUMS.txt")
        sums = check(args.verify, version, **options)
        if (args.verify / SUMS).read_bytes() != sums or (target / SUMS).read_bytes() != sums:
            raise ValueError("Downloaded files differ from the staged release")
        print(f"Verified downloaded assets against {target / SUMS}")
        return
    generated = None
    if args.public:
        from sample_archive import sample_contents
        generated = sample_contents()
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as scratch:
        staging = Path(scratch) / args.tag
        staging.mkdir()
        for name in names:
            folder = ARTIFACTS / "public-builds" if args.public and name.endswith(("-win-x64.zip", "-Setup-x64.exe")) else ARTIFACTS
            origin = folder / name
            if not origin.is_file() or origin.is_symlink() or folder.is_junction() or folder.is_symlink():
                raise ValueError(f"Missing or redirected release input: {origin}")
            shutil.copyfile(origin, staging / name)
        (staging / SUMS).write_bytes(check(staging, version, generated=generated, **options))
        if target.exists():
            if (not exact_files(target)
                    or (target / SUMS).read_bytes() != (staging / SUMS).read_bytes()
                    or check(target, version, **options) != (staging / SUMS).read_bytes()):
                raise ValueError(f"Existing release differs. Left untouched: {target}")
        else:
            staging.rename(target)
    print(f"Local candidate (working tree): {target}" if args.candidate else f"Ready for manual upload: {target}")


if __name__ == "__main__":
    main()
