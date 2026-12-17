param([switch]$LibrariesOnly, [switch]$Windows, [switch]$PublicHeif)
. "$PSScriptRoot\Environment.ps1"
$tools = Join-Path $RepoRoot '.tools'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with C++ x64 and Windows SDK.' }
$env:MOA_VCVARS = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if ($Windows -or $PublicHeif) {
    if ($LibrariesOnly -or ($Windows -and $PublicHeif)) { throw 'Choose one reader build target.' }
    [IO.Directory]::CreateDirectory("$tools\winreader") | Out-Null
    Push-Location $RepoRoot
    try {
        if ($PublicHeif) {
            if (!(Test-Path -LiteralPath "$tools\ffreader\bin\avcodec.lib")) { throw 'Build the FFmpeg import libraries first.' }
            & "$PSScriptRoot\CompilePublicHeif.cmd"
        } else {
            & "$PSScriptRoot\CompileFrameReader.cmd" windows
        }
        if ($LASTEXITCODE) { throw 'Public native reader build failed.' }
    } finally { Pop-Location }
    return
}
$env:MOA_GIT = Split-Path (Split-Path (Get-Command git.exe).Source)
if (!(Test-Path -LiteralPath "$env:MOA_GIT\bin\bash.exe")) { throw 'Install Git for Windows (including Bash).' }
if (!(Test-Path -LiteralPath "$tools\libavif-1.4.2\ext\dav1d\build\src\libdav1d.a")) {
    throw 'Run tools\BuildNative.ps1 first to build the pinned dav1d decoder and install NASM.'
}
function Expand-FrameDependency([string]$Name, [string]$Url, [string]$Hash, [string]$Destination, [string]$Marker, [string]$Member) {
    $archive = Join-Path $tools $Name
    if (!(Test-Path -LiteralPath $archive)) {
        & curl.exe --fail --location --silent --show-error --retry 3 -o $archive $Url
        if ($LASTEXITCODE) { throw "Download failed for $Name" }
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Hash) { throw "Hash mismatch in $Name" }
    if (!(Test-Path -LiteralPath "$Destination\$Marker")) {
        New-Item -ItemType Directory -Force -Path $Destination | Out-Null
        # Keep a single archive path intact. A splatted scalar string is
        # expanded one character at a time by PowerShell.
        if ($Member) { tar.exe -xf $archive -C $Destination $Member }
        else { tar.exe -xf $archive -C $Destination }
        if ($LASTEXITCODE) { throw "Extraction failed for $Name" }
    }
}
Expand-FrameDependency 'ffmpeg-8.1.4.tar.xz' 'https://ffmpeg.org/releases/ffmpeg-8.1.4.tar.xz' '8155BDAF6640BFCEC206D543A152832D1737A225EB64EDF7D9E4F912F0F04BAC' $tools 'ffmpeg-8.1.4\configure'
$make = 'make-4.4.1-3-x86_64.pkg.tar.zst'
Expand-FrameDependency $make "https://repo.msys2.org/msys/x86_64/$make" 'AF0BDBA17F06FE037F0194069ADAA31A8FE45F1A11381501896AEA1FAE37BD5D' "$tools\ffmake" 'usr\bin\make.exe' 'usr/bin/make.exe'
Push-Location $RepoRoot
try {
    & "$PSScriptRoot\CompileFrameReader.cmd" $(if ($LibrariesOnly) { 'libs' } else { 'all' })
    if ($LASTEXITCODE) { throw 'Frame reader build failed. See .tools\ffbuild\ffbuild\config.log for configuration diagnostics.' }
} finally { Pop-Location }
