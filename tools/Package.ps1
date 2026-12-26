param([ValidatePattern('^[\w-][\w.-]*$')][string]$Name, [switch]$NoZip, [switch]$Public)
. "$PSScriptRoot\Environment.ps1"
$ErrorActionPreference='Stop'
if (!$Name) {
    $version=([xml](Get-Content -LiteralPath "$RepoRoot\Directory.Build.props" -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version.' }
    $Name="MoaView-$version-win-x64"
}
function Invoke-DotnetBuildStep {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet failed with code $LASTEXITCODE" }
}
Push-Location $RepoRoot
$scratch = $null
try {
    $output = Join-Path $RepoRoot 'artifacts'
    $publishFlags = @()
    if ($Public) {
        $output = Join-Path $output 'public-builds'
        $publishFlags += '-p:MoaPublicPortable=true'
    }
    $dist = Join-Path $output $Name
    if ((Test-Path -LiteralPath $dist) -or (Test-Path -LiteralPath "$dist.zip")) {
        throw 'An artifact with this name exists. Pass a new -Name for this build.'
    }
    if (!(Test-Path -LiteralPath "$env:DOTNET_ROOT\dotnet.exe")) { throw 'Run tools/Bootstrap.ps1 first.' }
    $scratch = Join-Path $RepoRoot ('.tools\publish-' + [Guid]::NewGuid().ToString('N'))
    $app = Join-Path $scratch $Name
    if ($Public) {
        [IO.Directory]::CreateDirectory($scratch) | Out-Null
        & '.\.tools\python\Scripts\python.exe' -X utf8 'tools\verify_public_binary.py' --write-inputs "$scratch\BUILD-SHA256.txt"
        if ($LASTEXITCODE) { throw 'Could not record the source inputs.' }
    }
    $decoder = Join-Path $scratch ('decoder-' + [Guid]::NewGuid().ToString('N'))
    $toolsBuild = 'tests/Viewer.Smoke/bin/Release/net10.0-windows/win-x64/Viewer.Smoke.dll'
    Invoke-DotnetBuildStep restore Viewer.slnx --configfile NuGet.Config --locked-mode
    Invoke-DotnetBuildStep build tests/Viewer.Smoke -c Release --no-restore --verbosity quiet
    Invoke-DotnetBuildStep restore src/Viewer.App -r win-x64 '-p:SelfContained=true' @publishFlags --configfile NuGet.Config --locked-mode
    Invoke-DotnetBuildStep publish src/Viewer.App -r win-x64 -c Release --self-contained true --no-restore '-p:SatelliteResourceLanguages=ko' @publishFlags -o $app
    Invoke-DotnetBuildStep publish src/Viewer.DecodeHost -r win-x64 -c Release --self-contained true --no-restore '-p:SatelliteResourceLanguages=ko' @publishFlags -o $decoder

    # Both processes run from a single, byte-identical copy of the desktop runtime.
    foreach ($file in Get-ChildItem -LiteralPath $decoder -Recurse -File) {
        $dest=Join-Path $app ([IO.Path]::GetRelativePath($decoder,$file.FullName))
        if (Test-Path -LiteralPath $dest) {
            if ((Get-FileHash -LiteralPath $dest).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Non-identical runtime file $dest"
            }
        } else {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $dest
        }
    }
    $required = @('MoaView.exe','MoaView.DecodeHost.exe','MoaRaw.dll','LibRaw.dll','MoaWebp.dll','MoaAvif.dll','MoaDisplay.dll',
        'frames\MoaView.FrameReader.exe','MoaColor.dll','MoaPdf.dll','coreclr.dll','PresentationFramework.dll')
    if ($Public) {
        if (Test-Path -LiteralPath "$app\libvlc") { throw 'Native VLC must not be published.' }
        $ext = New-Item -ItemType Directory -Path "$app\extensions"
        Copy-Item -LiteralPath '.tools\ffreader\bin\MoaView.FrameReader.exe','.tools\public-heif\bin\MoaHeif.dll',
            '.tools\public-heif\bin\heif.dll' -Destination $ext.FullName
        $required += @('extensions\MoaView.FrameReader.exe','extensions\MoaHeif.dll','extensions\heif.dll')
    } else {
        $required += @('frames\avcodec-62.dll','frames\avformat-62.dll','frames\avutil-60.dll','frames\swscale-9.dll',
            'MoaHeif.dll','heif.dll','libde265.dll','libvlc\win-x64\libvlc.dll')
    }
    foreach ($relative in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $app $relative))) { throw "Missing $relative" }
    }
    if (!$Public -and (Get-ChildItem "$app\libvlc\win-x64\plugins\access" -File | Where-Object Name -notin @('libfilesystem_plugin.dll','libattachment_plugin.dll'))) {
        throw 'Unexpected access plugin in local-only build.'
    }
    if (!$Public) { Invoke-DotnetBuildStep $toolsBuild --cache $app }
    Copy-Item -LiteralPath 'licenses' -Destination "$app\licenses" -Recurse
    if ($Public) {
        Copy-Item -LiteralPath "$scratch\BUILD-SHA256.txt" -Destination "$app\licenses"
        $bindingZip = "$app\licenses\LibVLCSharp-source.zip"
        & '.\.tools\python\Scripts\python.exe' -X utf8 'tools\binding_sources.py' $bindingZip
        if ($LASTEXITCODE) { throw 'Cannot obtain verified LibVLCSharp source.' }
        $bindings = "$scratch\bindings"
        [IO.Compression.ZipFile]::ExtractToDirectory($bindingZip, $bindings)
        Invoke-DotnetBuildStep build "$bindings\rebuild\Wpf\LibVLCSharp.WPF.csproj" -c Release '-p:NuGetAudit=false' --verbosity quiet
        foreach ($assembly in 'LibVLCSharp.dll','LibVLCSharp.WPF.dll') {
            Copy-Item -LiteralPath "$bindings\rebuild\Wpf\bin\Release\net10.0-windows\$assembly" -Destination $app -Force
        }
    }
    $net = Join-Path $env:NUGET_PACKAGES 'microsoft.netcore.app.runtime.win-x64\10.0.16'
    $desktop = Join-Path $env:NUGET_PACKAGES 'microsoft.windowsdesktop.app.runtime.win-x64\10.0.16'
    $notices = @{
        'LibRaw.txt'='.tools\libraw-81b02b2d\LICENSE.LGPL'
        'LibRaw-notices.txt'='.tools\libraw-81b02b2d\COPYRIGHT'
        'LibRaw-CDDL.txt'='.tools\libraw-81b02b2d\LICENSE.CDDL'
        'GoPro-VC5.txt'='.tools\gpr-446c736a\LICENSE-MIT'
        'libjpeg-turbo.txt'='.tools\libjpeg-turbo-3.2.1\LICENSE.md'
        'IJG.txt'='.tools\libjpeg-turbo-3.2.1\README.ijg'
        'zlib.txt'='.tools\zlib-1.4\LICENSE'
        'ffmpeg.txt'='.tools\ffmpeg-8.1.4\COPYING.LGPLv2.1'
        'libavif.txt'='.tools\libavif-1.4.2\LICENSE'
        'dav1d.txt'='.tools\libavif-1.4.2\ext\dav1d\COPYING'
        'libwebp.txt'='.tools\libwebp-1.6.0\COPYING'
        'libwebp-PATENTS.txt'='.tools\libwebp-1.6.0\PATENTS'
        'libheif.txt'='.tools\libheif-1.23.7\COPYING'
        'libde265.txt'='.tools\libde265-1.1.3\COPYING'
        'Little-CMS.txt'='.tools\Little-CMS-lcms2.20\LICENSE'
        'dotnet.txt'="$net\LICENSE.TXT"
        'dotnet-third-party.txt'="$net\THIRD-PARTY-NOTICES.TXT"
        'desktop.txt'="$desktop\LICENSE"
        'packages.lock.json'='src\Viewer.App\packages.lock.json'
    }
    if ($Public) { $notices.Remove('libde265.txt') }
    foreach ($entry in $notices.GetEnumerator()) {
        Copy-Item -LiteralPath $entry.Value -Destination (Join-Path "$app\licenses" $entry.Key)
    }
    $heifSource = New-Item -ItemType Directory -Path "$app\licenses\heif-source"
    $heifInputs = @('.tools\libheif-v1.23.7.tar.gz','src\Native\MoaHeif.cpp','tools\Environment.ps1')
    if ($Public) { $heifInputs += @('tools\CompilePublicHeif.cmd','tools\BuildFrameReader.ps1') }
    else { $heifInputs += @('.tools\libde265-v1.1.3.tar.gz','tools\BuildImageLibraries.cmd','tools\BuildNative.ps1','tools\CompileNative.cmd') }
    foreach ($item in $heifInputs) {
        Copy-Item -LiteralPath $item -Destination $heifSource.FullName
    }
    if (!(Test-Path -LiteralPath '.tools\gpr-vc5-446c736a.tar')) {
        & '.\.tools\python\Scripts\python.exe' 'tools\gpr_sources.py'
        if ($LASTEXITCODE) { throw 'Could not prepare VC-5 decoder sources.' }
    }
    if ((Get-FileHash -LiteralPath '.tools\gpr-vc5-446c736a.tar').Hash -ne
        '315544642246119C421D6F150AD0F1CB15590FF339DC0C157803DB5E4EA3EBE4') { throw 'Unexpected VC-5 source payload.' }
    $rawSource = New-Item -ItemType Directory -Path "$app\licenses\raw-source"
    foreach ($item in @('.tools\libraw-81b02b2d.tar.gz','.tools\libjpeg-turbo-3.2.1.tar.gz',
            '.tools\zlib-1.4.tar.gz','.tools\gpr-vc5-446c736a.tar','tools\BuildRaw.ps1','tools\CompileRaw.cmd',
            'tools\Environment.ps1','tools\raw\CMakeLists.txt','tools\gpr_sources.py',
            'src\Native\MoaRaw.cpp','src\Native\GprRaw.cpp','src\Native\MoaVc5.c','src\Native\CameraJpeg.c')) {
        $dest = Join-Path $rawSource.FullName $item
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
        Copy-Item -LiteralPath $item -Destination $dest
    }
    $frameSource = New-Item -ItemType Directory -Path "$app\licenses\ffmpeg-source"
    foreach ($item in @('.tools\ffmpeg-8.1.4.tar.xz','.tools\dav1d.tar.gz','tools\build-ffmpeg.sh',
            'tools\BuildFrameReader.ps1','tools\CompileFrameReader.cmd','tools\BuildNative.ps1','tools\CompileNative.cmd',
            'tools\Environment.ps1','tools\msvc-compat','src\Native\FrameReader.cpp')) {
        Copy-Item -LiteralPath $item -Destination $frameSource.FullName -Recurse
    }
    Copy-Item -LiteralPath 'docs\사용안내.txt' -Destination $app
    Copy-Item -LiteralPath 'docs\CAMERA-RAW.md' -Destination "$app\카메라 RAW.txt"
    $hashes = Get-ChildItem -LiteralPath $app -Recurse -File | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash + '  ' + [IO.Path]::GetRelativePath($app,$_.FullName)
    }
    [IO.File]::WriteAllLines("$app\SHA256SUMS.txt",[string[]]$hashes)
    [IO.Directory]::CreateDirectory($output) | Out-Null
    if (!(Test-Path -LiteralPath $app) -or !([IO.Path]::GetFullPath($app)).StartsWith("$RepoRoot\.tools\publish-") -or
        !([IO.Path]::GetFullPath($dist)).StartsWith("$RepoRoot\artifacts\")) { throw 'Bad staging path.' }
    # Validate while still in the temporary build tree. A failed build must
    # never leave a public-looking ZIP in the release input directory.
    if (!$NoZip -or $Public) {
        [IO.Compression.ZipFile]::CreateFromDirectory($app,"$app.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
    }
    if ($Public) {
        & '.\.tools\python\Scripts\python.exe' -X utf8 'tools\verify_public_binary.py' "$app.zip" --local-build
        if ($LASTEXITCODE) { throw 'Public package audit failed.' }
    }
    [IO.Directory]::Move($app,$dist)
    if (!$NoZip) {
        [IO.File]::Move("$app.zip","$dist.zip")
        Get-FileHash -LiteralPath "$dist.zip" | Format-List
    }
    Write-Host "Built $dist"
} finally {
    Pop-Location
    if ($scratch -and (Test-Path -LiteralPath $scratch)) {
        $resolved=(Resolve-Path -LiteralPath $scratch).Path
        if ($resolved -eq $scratch -and [IO.Path]::GetDirectoryName($resolved) -eq "$RepoRoot\.tools" -and
            [IO.Path]::GetFileName($resolved) -match '^publish-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
