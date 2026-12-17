param([switch]$LibrariesOnly, [string]$BuildToolsDirectory)
. "$PSScriptRoot\Environment.ps1"
$tools = Join-Path $RepoRoot '.tools'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with C++ x64 and the Windows SDK.' }
$env:MOA_VCVARS = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if (!$BuildToolsDirectory) { $BuildToolsDirectory = $tools }
$env:MOA_BUILD_TOOLS = (Resolve-Path -LiteralPath $BuildToolsDirectory).Path
if (!(Test-Path -LiteralPath "$env:MOA_BUILD_TOOLS\python\Scripts\cmake.exe") -or
    !(Test-Path -LiteralPath "$env:MOA_BUILD_TOOLS\python\Scripts\ninja.exe") -or
    !(Test-Path -LiteralPath "$env:MOA_BUILD_TOOLS\nasm-2.16.03\nasm.exe")) {
    throw 'Run tools\BuildNative.ps1 to prepare CMake, Ninja and NASM first.'
}
function Expand-RawSource([string]$Name, [string]$Repo, [string]$Ref, [string]$Hash, [string]$Marker) {
    $archive = Join-Path $tools "$Name.tar.gz"
    if ($Name -eq 'gpr-446c736a' -and (Test-Path -LiteralPath "$tools\gpr-vc5-446c736a.tar")) {
        # The portable source bundle contains just the decoder, not the SDK samples or encoders.
        $archive = Join-Path $tools 'gpr-vc5-446c736a.tar'
        $Hash = '315544642246119C421D6F150AD0F1CB15590FF339DC0C157803DB5E4EA3EBE4'
    }
    if (!(Test-Path -LiteralPath $archive)) {
        & curl.exe --fail --location --silent --show-error --retry 3 -o $archive "https://codeload.github.com/$Repo/tar.gz/$Ref"
        if ($LASTEXITCODE) { throw "Download failed for $Name" }
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Hash) { throw "Hash mismatch for $Name" }
    $folder = Join-Path $tools $Name
    if (!(Test-Path -LiteralPath "$folder\$Marker")) {
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        tar.exe -xf $archive -C $folder --strip-components 1
        if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$folder\$Marker")) { throw "Extraction failed for $Name" }
    }
}
Expand-RawSource libraw-81b02b2d 'LibRaw/LibRaw' '81b02b2d1a20fccdf6cc957fe4a689671be37554' '83626BD442484611D6C1E525858E3E3DC8E61B844E65B6498EC11B9A99963636' 'libraw\libraw.h'
Expand-RawSource libjpeg-turbo-3.2.1 'libjpeg-turbo/libjpeg-turbo' 'refs/tags/3.2.1' '6F5819C51649BCE2571A23B1B0CD41EAE2F57FC3F8908C7EC9E7047EFB65CA13' 'CMakeLists.txt'
Expand-RawSource zlib-1.4 'madler/zlib' 'refs/tags/v1.4' '4331355048E286908260FDBEAA0B8CF75CEAF2907C75855A093A6487C7032AAA' 'CMakeLists.txt'
Expand-RawSource gpr-446c736a 'gopro/gpr' '446c736a38fb14f51343605c0780d347dc602f89' 'DDB09F4910F07F43E7D93DBDA41D20A6AF572BE5AC7032052F2FA24B33AEEB0C' 'source\lib\vc5_decoder\vc5_decoder.h'
Push-Location $RepoRoot
try {
    & "$PSScriptRoot\CompileRaw.cmd" $(if ($LibrariesOnly) { 'MoaRawCodec' } else { 'MoaRaw' })
    if ($LASTEXITCODE) { throw 'RAW image support could not be built.' }
} finally { Pop-Location }
