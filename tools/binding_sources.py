"""Collect the exact VideoLAN sources used by the two desktop assemblies.

Use the commit recorded by both 3.10.2 NuGet packages. The Windows build
uses unmodified C# and XAML with dedicated SDK projects, not sample assets,
mobile workloads, third-party fonts or binaries from the upstream repository.
"""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tarfile
import tempfile
from zipfile import ZipFile, ZipInfo

COMMIT = "3082c09ca955131c705fc4767fde03e9c4a14999"
SHA256 = "b9e12cbca8038fc78b468f53da80c0fb24f01963cb3c7205a23abbc7f832b79f"
ARCHIVE = f"libvlcsharp-{COMMIT}.tar.gz"
ROOT = Path(__file__).resolve().parents[1]

PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>{framework}</TargetFramework>
    <AssemblyName>{name}</AssemblyName>
    <RootNamespace>{name}</RootNamespace>
    <Version>3.10.2</Version>
    <Authors>VideoLAN</Authors>
    <EnableSourceControlManagerQueries>false</EnableSourceControlManagerQueries>
    <SourceRevisionId>{commit}</SourceRevisionId>
    <RepositoryUrl>https://github.com/videolan/libvlcsharp</RepositoryUrl>
    <DefineConstants>DESKTOP</DefineConstants>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <LangVersion>9.0</LangVersion>
    <NeutralLanguage>en</NeutralLanguage>
    <DebugType>none</DebugType>
    <DebugSymbols>false</DebugSymbols>
    <EnableDefaultItems>false</EnableDefaultItems>
    <UseWPF>{wpf}</UseWPF>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../src/{name}/**/*.cs" Exclude="../../src/{name}/Platforms/**/*.cs;../../src/{name}/obj/**/*.cs;../../src/{name}/bin/**/*.cs" />
{other}  </ItemGroup>
</Project>
"""
WPF = """    <Page Include="../../src/LibVLCSharp.WPF/Themes/Generic.xaml" Link="Themes/Generic.xaml" />
    <ProjectReference Include="../Core/LibVLCSharp.csproj" />
"""


def acquire():
    cache = ROOT / ".tools"
    cache.mkdir(exist_ok=True)
    path = cache / ARCHIVE
    if not path.exists():
        with tempfile.TemporaryDirectory(dir=cache) as tmp:
            part = Path(tmp) / ARCHIVE
            subprocess.run(["curl.exe", "-q", "-fsSL", "--proto", "=https", "--proto-redir", "=https",
                            "--max-time", "120", "--max-filesize", "6000000", "--retry", "2",
                            "-o", str(part), f"https://codeload.github.com/videolan/libvlcsharp/tar.gz/{COMMIT}"],
                           check=True)
            if hashlib.sha256(part.read_bytes()).hexdigest() != SHA256:
                raise ValueError("Upstream LibVLCSharp source archive changed")
            part.rename(path)
    if hashlib.sha256(path.read_bytes()).hexdigest() != SHA256:
        raise ValueError("Unexpected LibVLCSharp source archive")
    return path


def collect(path):
    result = {}
    prefix = f"libvlcsharp-{COMMIT}/"
    with tarfile.open(path, "r:gz") as archive:
        for item in archive:
            if not item.isfile() or not item.name.startswith(prefix):
                continue
            name = item.name[len(prefix):]
            if name not in ("LICENSE", "NEWS", "README.md", "global.json", "src/Directory.Build.props",
                            "src/assets/icon.png", "buildsystem/build.cake") and not name.startswith(
                                ("src/LibVLCSharp/", "src/LibVLCSharp.WPF/")):
                continue
            if name in result or any(p in ("", ".", "..") for p in name.split("/")) or "\\" in name or ":" in name:
                raise ValueError("Invalid upstream path")
            result[name] = archive.extractfile(item).read()
    if len(result) != 92:
        raise ValueError("Incomplete LibVLCSharp sources")
    result["rebuild/Directory.Build.props"] = result["rebuild/Directory.Build.targets"] = b"<Project />\n"
    result["rebuild/Core/LibVLCSharp.csproj"] = PROJECT.format(
        name="LibVLCSharp", framework="net10.0", commit=COMMIT, wpf="false", other="").encode()
    result["rebuild/Wpf/LibVLCSharp.WPF.csproj"] = PROJECT.format(
        name="LibVLCSharp.WPF", framework="net10.0-windows", commit=COMMIT, wpf="true", other=WPF).encode()
    result["BUILD.txt"] = (
        f"LibVLCSharp and LibVLCSharp.WPF 3.10.2, VideoLAN. LGPL-2.1-or-later. See LICENSE.\n"
        f"Unmodified source subset from https://github.com/videolan/libvlcsharp/tree/{COMMIT}\n"
        f"Upstream codeload tar.gz SHA-256 {SHA256}\n"
        "MoaView added the rebuild projects for a desktop-only .NET 10 build. No upstream source edits.\n"
        "Extract this archive. In its root, with a .NET 10 Windows x64 SDK, run:\n"
        "dotnet build rebuild/Wpf/LibVLCSharp.WPF.csproj -c Release -p:NuGetAudit=false\n"
        "Replace both LibVLCSharp*.dll files next to MoaView.exe with the two DLLs from\n"
        "rebuild/Wpf/bin/Release/net10.0-windows after exiting the viewer.\n"
    ).encode()
    return result


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("output", type=Path)
    target = args.parse_args().output
    inputs = collect(acquire())
    with ZipFile(target, "x") as out:
        for name, data in sorted(inputs.items()):
            item = ZipInfo(name, (2026, 12, 17, 0, 0, 0))
            item.create_system = 0
            out.writestr(item, data)
    print(f"{target.name} {len(inputs)} files {hashlib.sha256(target.read_bytes()).hexdigest()}")


if __name__ == "__main__":
    main()
