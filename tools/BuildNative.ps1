param([switch]$LibrariesOnly, [switch]$CheckHeif)
if ($LibrariesOnly -and $CheckHeif) { throw 'Choose either a library-only build or a full build with HEIC checks.' }
. "$PSScriptRoot\Environment.ps1"
$tools = Join-Path $RepoRoot '.tools'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with the C++ x64 toolchain and Windows SDK.' }
$env:MOA_VCVARS = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
function Get-CodecArchive([string]$FileName,[string]$Source,[string]$Sha) {
    $path = Join-Path $tools $FileName
    if (!(Test-Path -LiteralPath $path)) {
        & curl.exe --fail --location --silent --show-error --retry 3 -o $path $Source
        if ($LASTEXITCODE -ne 0) { throw "Download failed for $FileName" }
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Sha) { throw "Hash mismatch in $FileName" }
    return $path
}
New-Item -ItemType Directory -Force -Path "$tools\native" | Out-Null
foreach ($lib in @(
    @('strukturag/libheif','v1.23.7','libheif-1.23.7','90E389CAAD285CA4946461D56D1C115E56BCBB5141D9038050282AF91064FBC7'),
    @('strukturag/libde265','v1.1.3','libde265-1.1.3','189BAA08FD6D2DD34DB099DE411BD6B2E6BD5EB88E81236A3D0FA3826B9715C4'),
    @('mm2/Little-CMS','lcms2.20','Little-CMS-lcms2.20','49908A4492FE7FC886517D636474BD953EBE698D38ECD3EE5862DFA308DD43AE')
)) {
    $slug = if ($lib[0] -eq 'mm2/Little-CMS') { 'lcms' } else { $lib[0].Split('/')[1] }
    $package = Get-CodecArchive "$slug-$($lib[1]).tar.gz" "https://codeload.github.com/$($lib[0])/tar.gz/refs/tags/$($lib[1])" $lib[3]
    if (!(Test-Path -LiteralPath "$tools\$($lib[2])\CMakeLists.txt")) {
        tar.exe -xzf $package -C $tools
        if ($LASTEXITCODE) { throw "Extraction failed for $slug" }
    }
}
$avif = Get-CodecArchive 'avif.tar.gz' 'https://codeload.github.com/AOMediaCodec/libavif/tar.gz/refs/tags/v1.4.2' '2B645287340BA5A631D268B551DC2D72BD73AC33335962DD36DCDB6D8366921D'
$dav = Get-CodecArchive 'dav1d.tar.gz' 'https://codeload.github.com/videolan/dav1d/tar.gz/refs/tags/1.5.5' '76AD07AB121D68407B64A6F50F540C90CA0B066D178BDC9ADBEA14ACF4CE25A9'
$nasm = Get-CodecArchive 'nasm.zip' 'https://www.nasm.us/pub/nasm/releasebuilds/2.16.03/win64/nasm-2.16.03-win64.zip' '3EE4782247BCB874378D02F7EAB4E294A84D3D15F3F6EE2DE2F47A46AA7226E6'
if (!(Test-Path -LiteralPath "$tools\libavif-1.4.2\CMakeLists.txt")) {
    tar -xf $avif -C $tools
    if ($LASTEXITCODE) { throw 'libavif extraction failed' }
}
$target = "$tools\libavif-1.4.2\ext\dav1d"
$webp = Get-CodecArchive 'webp.tar.gz' 'https://storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0.tar.gz' 'E4AB7009BF0629FD11982D4C2AA83964CF244CFFBA7347ECD39019A9E38C4564'
if (!(Test-Path -LiteralPath "$tools\libwebp-1.6.0\CMakeLists.txt")) {
    tar -xf $webp -C $tools
    if ($LASTEXITCODE) { throw 'libwebp extraction failed' }
}
if (!(Test-Path -LiteralPath "$target\meson.build")) {
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    tar -xf $dav --strip-components 1 -C $target
    if ($LASTEXITCODE) { throw 'dav1d extraction failed' }
}
if (!(Test-Path -LiteralPath "$tools\nasm-2.16.03\nasm.exe")) {
    [IO.Compression.ZipFile]::ExtractToDirectory($nasm, $tools, $true)
}
if (!(Test-Path -LiteralPath "$tools\python\Scripts\cmake.exe")) {
    python -m venv "$tools\python"
    if ($LASTEXITCODE) { throw 'Python venv creation failed' }
    & "$tools\python\Scripts\python.exe" -m pip --isolated install --disable-pip-version-check --no-cache-dir 'meson==1.9.1' 'ninja==1.13.0' 'cmake==3.31.10'
    if ($LASTEXITCODE) { throw 'Native build dependencies failed' }
}
Push-Location $RepoRoot
try {
    if (!$LibrariesOnly) { & "$PSScriptRoot\BuildFileIcons.ps1" }
    & "$PSScriptRoot\CompileNative.cmd" $(if ($LibrariesOnly) { 'libs' } elseif ($CheckHeif) { 'check-heif' } else { 'all' })
    if ($LASTEXITCODE) { throw 'Native image or display build failed' }
} finally { Pop-Location }
