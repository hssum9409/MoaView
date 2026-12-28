"""Fail closed on a local-build ZIP, unreviewed runtime, source omission or PC path."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile

from binding_sources import COMMIT as BINDING_REVISION

ROOT = Path(__file__).resolve().parents[1]

# Reviewed separately from the ZIP's own manifest. Runtime files were matched to
# Microsoft.NETCore.App.Runtime.win-x64 and WindowsDesktop 10.0.16, AngleSharp
# 1.11.1, Microsoft.Data.Sqlite.Core 10.0.16 and SQLitePCLRaw 3.0.5 in NuGet.
# A dependency update requires matching its files to the new packages again.
RUNTIME = (255, "5c7ce1b2b34ea869463f35f5425e5e3db61789ded8f04301f67653ade5b37f3c")
NOTICES = (17, "b0e048fce4c31e3b6ea96962e057840807ef24a86bf6279d930b9966c44a27f8")
ARCHIVES = {
    "LibVLCSharp-source.zip": "c6c249171e6453c12b67d8ad1348051b0c4f55146b7d24ecec08a3eb723e530f",
    "ffmpeg-source/dav1d.tar.gz": "76ad07ab121d68407b64a6f50f540c90ca0b066d178bdc9adbea14acf4ce25a9",
    "ffmpeg-source/ffmpeg-8.1.4.tar.xz": "8155bdaf6640bfcec206d543a152832d1737a225eb64edf7d9e4f912f0f04bac",
    "heif-source/libheif-v1.23.7.tar.gz": "90e389caad285ca4946461d56d1c115e56bcbb5141d9038050282af91064fbc7",
    "raw-source/.tools/gpr-vc5-446c736a.tar": "315544642246119c421d6f150ad0f1cb15590ff339dc0c157803db5e4ea3ebe4",
    "raw-source/.tools/libjpeg-turbo-3.2.1.tar.gz": "6f5819c51649bce2571a23b1b0cd41eae2f57fc3f8908c7ec9e7047efb65ca13",
    "raw-source/.tools/libraw-81b02b2d.tar.gz": "83626bd442484611d6c1e525858e3e3dc8e61b844e65b6498ec11b9a99963636",
    "raw-source/.tools/zlib-1.4.tar.gz": "4331355048e286908260fdbeaa0b8cf75ceaf2907c75855a093a6487c7032aaa",
}
NATIVE = {
    **{name: "native/" + name for name in ("MoaRaw.dll", "LibRaw.dll", "MoaWebp.dll", "MoaColor.dll",
                                          "MoaAvif.dll", "MoaDisplay.dll", "MoaPdf.dll", "MoaFileIcons.dll")},
    "frames/MoaView.FrameReader.exe": "winreader/MoaView.FrameReader.exe",
    "extensions/MoaView.FrameReader.exe": "ffreader/bin/MoaView.FrameReader.exe",
    "extensions/MoaHeif.dll": "public-heif/bin/MoaHeif.dll",
    "extensions/heif.dll": "public-heif/bin/heif.dll",
}
MANAGED = {"MoaView.exe", "MoaView.DecodeHost.exe", "MoaView.dll", "MoaView.DecodeHost.dll",
           "Viewer.Core.dll", "Viewer.Imaging.dll", "Viewer.Web.dll", "LibVLCSharp.dll", "LibVLCSharp.WPF.dll"}
CONFIG = {name + suffix for name in ("MoaView", "MoaView.DecodeHost")
          for suffix in (".deps.json", ".runtimeconfig.json")}
SOURCE = {
    "사용안내.txt": "docs/사용안내.txt", "카메라 RAW.txt": "docs/CAMERA-RAW.md",
    "licenses/packages.lock.json": "src/Viewer.App/packages.lock.json",
    **{"licenses/" + p: "licenses/" + p for p in
       ("AngleSharp.txt", "Apache-2.0.txt", "COMPONENTS.txt", "GPL-2.0.txt", "LGPL-2.1.txt",
        "LibRaw-components.txt", "Microsoft.Data.Sqlite.txt")},
    **{"licenses/raw-source/" + p: p for p in
       ("tools/BuildRaw.ps1", "tools/CompileRaw.cmd", "tools/Environment.ps1", "tools/raw/CMakeLists.txt",
        "tools/gpr_sources.py", "src/Native/MoaRaw.cpp", "src/Native/GprRaw.cpp",
        "src/Native/MoaVc5.c", "src/Native/CameraJpeg.c")},
    **{"licenses/ffmpeg-source/" + p: "tools/" + p for p in
       ("build-ffmpeg.sh", "BuildFrameReader.ps1", "CompileFrameReader.cmd", "BuildNative.ps1",
        "CompileNative.cmd", "Environment.ps1", "msvc-compat/stdalign.h")},
    "licenses/ffmpeg-source/FrameReader.cpp": "src/Native/FrameReader.cpp",
    **{"licenses/heif-source/" + p: "tools/" + p for p in
       ("BuildFrameReader.ps1", "CompilePublicHeif.cmd", "Environment.ps1")},
    "licenses/heif-source/MoaHeif.cpp": "src/Native/MoaHeif.cpp",
}
INPUTS = "licenses/BUILD-SHA256.txt"
REQUIRED = (set(NATIVE) | MANAGED | CONFIG | set(SOURCE) |
            {"licenses/" + p for p in ARCHIVES} | {"SHA256SUMS.txt", INPUTS})


def build_inputs(sources=None):
    """Bind the portable directory to source inputs without embedding absolute paths."""
    names = {"Directory.Build.props", "Directory.Build.targets", "global.json", "NuGet.Config", "Viewer.slnx",
             "tools/Package.ps1", "tools/binding_sources.py", "tools/BuildImageLibraries.cmd",
             "tools/Bootstrap.ps1", "tools/BuildFileIcons.ps1", *SOURCE.values()}
    if sources is None:
        names.update(p.relative_to(ROOT).as_posix() for p in (ROOT / "src").rglob("*")
                     if p.is_file() and not {"bin", "obj", "Data", "TestResults"}.intersection(p.relative_to(ROOT).parts)
                     and (p.suffix in (".c", ".cpp", ".cs", ".csproj", ".ico", ".manifest", ".xaml")
                          or p.name in ("packages.lock.json", "PlaybackFiles.txt")))
    else:
        names.update(name for name in sources if name.startswith("src/"))
    lines = []
    for name in sorted(names):
        data = sources[name] if sources is not None else (ROOT / name).read_bytes()
        lines.append(f"{hashlib.sha256(data).hexdigest()}  {name}\n")
    return "".join(lines).encode()


def no_machine_paths(name, data):
    lower = data.lower()
    for path in ("\\users\\", "/users/", ".t3" + "/scratch/", ".t3" + "\\scratch\\", str(ROOT).lower()):
        if any(path.encode(enc) in lower for enc in ("utf-8", "utf-16le")):
            raise ValueError(f"Local machine path in {name}")
    if name in MANAGED | set(NATIVE) and b"MPDB" in data:
        raise ValueError(f"Embedded symbols in {name}")


def inventory(entries):
    rows = "".join(f"{digest}  {name}\n" for name, digest in sorted(entries.items()))
    return len(entries), hashlib.sha256(rows.encode()).hexdigest()


def audit(archive, files, version, sources=None, *, local_build=False, revision=None):
    missing = REQUIRED - files.keys()
    if missing:
        raise ValueError(f"Missing public runtime, notices or sources: {sorted(missing)}")
    if sum(item.file_size for item in files.values()) > 512 * 1024**2 or len(files) > 500:
        raise ValueError("Unexpected public archive size")
    runtime, notices = {}, {}
    for name, item in files.items():
        data = archive.read(item)
        digest = hashlib.sha256(data).hexdigest()
        if name.startswith("licenses/") and name[9:] in ARCHIVES:
            if digest != ARCHIVES[name[9:]]:
                raise ValueError(f"Incorrect corresponding source: {name}")
            continue
        no_machine_paths(name, data)
        if name == INPUTS:
            if data != build_inputs(sources):
                raise ValueError("Portable build inputs differ from release sources")
        elif name in SOURCE:
            source = SOURCE[name]
            expected = sources[source] if sources is not None else (ROOT / source).read_bytes()
            if data != expected:
                raise ValueError(f"Packaged notice or build input differs from source: {name}")
        elif name in CONFIG:
            config = json.loads(data)
            if name.endswith(".deps.json") and f"{name[:-10]}/{version}" not in config["libraries"]:
                raise ValueError(f"Incorrect executable version in {name}")
        elif name in MANAGED or name in NATIVE:
            if not data.startswith(b"MZ"):
                raise ValueError(f"Missing Windows image: {name}")
            if name == "Viewer.Core.dll" and b"MoaView.Distribution\x0fpublic-portable" not in data:
                raise ValueError("Missing public-build identifier")
            if name in MANAGED:
                stamp = f"3.10.2+{BINDING_REVISION}" if name.startswith("LibVLCSharp") else (
                    f"{version}+{revision}" if revision else None)
                if stamp and stamp.encode("utf-16le") not in data:
                    raise ValueError(f"Binary source revision mismatch: {name}")
            if name in NATIVE:
                if local_build and data != (ROOT / ".tools" / NATIVE[name]).read_bytes():
                    raise ValueError(f"Wrong locally compiled native file: {name}")
                lower = data.lower()
                required = {"MoaRaw.dll": b"libraw.dll", "frames/MoaView.FrameReader.exe": b"mfreadwrite.dll",
                            "extensions/heif.dll": b"avcodec-62.dll",
                            "extensions/MoaView.FrameReader.exe": b"avcodec-62.dll"}
                if (required.get(name, b"") not in lower or b"libde265.dll" in lower or b"vcomp140.dll" in lower
                        or (name.startswith("frames/") and b"avcodec-" in lower)):
                    raise ValueError(f"Unexpected native dependencies: {name}")
        elif name == "createdump.exe" or (name.endswith(".dll") and ("/" not in name or name.startswith("ko/"))):
            runtime[name] = digest
        elif name.startswith("licenses/") and name.endswith(".txt") and name.count("/") == 1:
            notices[name] = digest
        elif name != "SHA256SUMS.txt":
            raise ValueError(f"Unexpected public file: {name}")
    if inventory(runtime) != RUNTIME:
        raise ValueError("Unreviewed, missing or modified third-party DLL")
    if inventory(notices) != NOTICES:
        raise ValueError("Unreviewed, missing or modified third-party notice")
    print(f"OK public binary: {len(runtime)} upstream runtime files, {len(ARCHIVES)} source archives, no build paths")


def main():
    from prepare_release import entries, check_portable, check_public_metadata
    from xml.etree import ElementTree
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("zip", type=Path, nargs="?")
    mode.add_argument("--write-inputs", type=Path, help="record project source hashes before packaging")
    parser.add_argument("--local-build", action="store_true", help="compare native files to the approved build locations")
    args = parser.parse_args()
    if args.write_inputs:
        with args.write_inputs.open("xb") as out:
            out.write(build_inputs())
        return
    version = ElementTree.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
    with ZipFile(args.zip) as archive:
        files = entries(archive, args.zip.stem + "/")
        check_public_metadata(archive, files)
        audit(archive, files, version, local_build=args.local_build)
        check_portable(archive, files, version)
        print(f"OK {len(files) - 1} file hashes")


if __name__ == "__main__":
    main()
