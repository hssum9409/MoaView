# Run against a freshly built local artifact. Use a disposable copy and a private
# temporary HKCU test key. The optional live Windows shell check is never run here.
param(
    [Parameter(Mandatory)][string]$Artifact,
    [ValidateRange(1,200)][int]$Cycles=1,
    [ValidateRange(0,100)][int]$StartupRuns=0,
    [switch]$LaunchOnly,
    [switch]$ReferenceRaw,
    [switch]$Public,
    [switch]$InstallPlayback,
    [switch]$WindowsHeic,
    [switch]$MultipleDisplays
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$source=(Resolve-Path -LiteralPath $Artifact).Path
$work=Join-Path $root ('.tools\portable-' + [Guid]::NewGuid().ToString('N'))
$extract=Join-Path $work '압축 해제'
$sample=Join-Path $root 'artifacts\samples\한글 테스트'
$runner=Join-Path $root 'tests\Viewer.Smoke\bin\Release\net10.0-windows\win-x64'
if (!(Test-Path -LiteralPath "$sample\03.avif") -or !(Test-Path -LiteralPath "$sample\..\color\pq.heic")) {
    throw 'Run tools/PrepareSamples.ps1 -Large first.'
}

if ($InstallPlayback -and (!$Public -or $LaunchOnly)) { throw '-InstallPlayback requires -Public and full checks.' }
if ($InstallPlayback) {
    $version = ([xml](Get-Content -LiteralPath "$root\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
    if (!(Test-Path -LiteralPath "$root\artifacts\MoaView-$version-samples.zip" -PathType Leaf)) {
        throw 'Run tools/sample_archive.py before the full playback and sample checks.'
    }
}
if ($Public) {
    if ($MultipleDisplays -or $StartupRuns) { throw 'The display and benchmark suites target the private build.' }
    if (![IO.File]::Exists($source)) { throw 'Pass the public ZIP, not a directory.' }
    & "$root\.tools\python\Scripts\python.exe" -X utf8 "$root\tools\verify_public_binary.py" $source
    if ($LASTEXITCODE) { throw 'Invalid public ZIP.' }
}

function New-TestProcess([string]$Exe,[string]$WorkingDirectory,[string[]]$Parameter) {
    $psi=[Diagnostics.ProcessStartInfo]::new($Exe)
    $psi.UseShellExecute=$false
    $psi.CreateNoWindow=$true
    $psi.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $psi.RedirectStandardOutput=$true
    $psi.RedirectStandardError=$true
    $psi.StandardOutputEncoding=[Text.Encoding]::UTF8
    $psi.WorkingDirectory=$WorkingDirectory
    foreach ($argument in $Parameter) { $psi.ArgumentList.Add($argument) }
    $psi.Environment['PATH']="$env:SystemRoot\System32;$env:SystemRoot"
    $psi.Environment['DOTNET_ROOT']="$work\no-sdk"
    $psi.Environment['DOTNET_ROOT_X64']="$work\no-sdk"
    $psi.Environment['DOTNET_MULTILEVEL_LOOKUP']='0'
    $psi.Environment['MOAVIEW_SKIP_ASSOCIATION_UPDATE']='1'
    $psi.Environment.Remove('VLC_PLUGIN_PATH') | Out-Null
    return [Diagnostics.Process]::Start($psi)
}

function Test-Startup([string]$Folder,[string]$InputName,[string]$Decoder,[string[]]$Paths) {
    if (!$Paths) { $Paths = @([IO.Path]::GetFullPath("$sample\$InputName")) }
    $app=New-TestProcess "$Folder\MoaView.exe" $work $Paths
    try {
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $ok=$false
        do {
            Start-Sleep -Milliseconds 80
            $app.Refresh()
            if ($app.HasExited) { throw "Exited on $InputName with $($app.ExitCode)" }
            $paths=$app.Modules.FileName
            if ($paths -notcontains "$Folder\coreclr.dll") { continue }
            if ($Decoder -eq 'WindowsVideo') {
                if ($paths -match '\\libvlc.dll$') { throw 'Unexpected native VLC during Windows playback.' }
                $ok=($paths -match '\\(wmp|mfplat|wmvcore)\.dll$').Count -gt 0
            } elseif ($Decoder -eq 'libvlc') {
                $ok=$paths -contains "$Folder\libvlc\win-x64\libvlc.dll" -and
                    ($paths -match 'libavcodec_plugin\.dll$').Count -gt 0
            } else {
                if ($paths -match '\\libvlc.dll$') { throw "Unexpected VLC startup for $InputName" }
                foreach ($worker in [Diagnostics.Process]::GetProcessesByName('MoaView.DecodeHost')) {
                    try {
                        if ($worker.HasExited -or $worker.MainModule.FileName -ne "$Folder\MoaView.DecodeHost.exe") { continue }
                        $dlls=$worker.Modules.FileName
                        if ($dlls -contains "$Folder\coreclr.dll" -and $dlls -contains "$Folder\$Decoder") {
                            if ($Decoder -eq 'MoaRaw.dll' -and $dlls -notcontains "$Folder\LibRaw.dll") { continue }
                            if ($Decoder -eq 'MoaHeif.dll' -and
                                    ($dlls -notcontains "$Folder\heif.dll" -or $dlls -notcontains "$Folder\libde265.dll" -or
                                     $dlls -notcontains "$Folder\MoaColor.dll")) { continue }
                            $ok=$true
                        }
                    } finally { $worker.Dispose() }
                }
            }
        } while (!$ok -and $watch.Elapsed.TotalSeconds -lt 18)
        if (!$ok) { throw "Local module check failed for $InputName" }
        Write-Host "PASS  EXE $InputName loaded bundled runtime and $Decoder ($($watch.ElapsedMilliseconds) ms)"
        # A command-line photo can already be decoding before a top-level window exists.
        do {
            $app.Refresh()
            if ($app.HasExited) { throw "Exited before close on $InputName with code $($app.ExitCode) $($app.StandardError.ReadToEnd())" }
            $handle=$app.MainWindowHandle
            $ready=($handle -ne 0 -and $app.MainWindowTitle.Contains([IO.Path]::GetFileName($InputName)) -and $app.WaitForInputIdle(500))
            if (!$ready) { Start-Sleep -Milliseconds 75 }
        } while (!$ready -and $watch.Elapsed.TotalSeconds -lt 18)
        if (!$ready) { throw "No responsive $InputName window within 18 seconds, handle $handle" }
        Write-Host "PASS  Responsive $InputName window with matching title at $($watch.ElapsedMilliseconds) ms"
        if (!$app.CloseMainWindow()) { throw "Main window did not accept close on $InputName, handle $handle" }
        if (!$app.WaitForExit(8000)) { throw "Still running 8 seconds after closing $InputName" }
        if ($app.ExitCode -ne 0) { throw "Closing $InputName returned $($app.ExitCode) $($app.StandardError.ReadToEnd())" }
    } finally {
        if (!$app.HasExited) { $app.Kill($true); $app.WaitForExit() }
        $app.Dispose()
    }
}

[IO.Directory]::CreateDirectory($extract) | Out-Null
try {
    if ([IO.File]::Exists($source)) {
        [IO.Compression.ZipFile]::ExtractToDirectory($source,$extract)
    } else { Copy-Item -LiteralPath $source -Destination $extract -Recurse }
    $dirs=@(Get-ChildItem -LiteralPath $extract -Directory)
    if ($dirs.Count -ne 1) { throw 'Expected one top-level folder.' }
    $folder=$dirs[0].FullName
    $manifest=Get-Content -LiteralPath "$folder\SHA256SUMS.txt"
    foreach ($entry in $manifest) {
        if ($entry -notmatch '^([A-Fa-f0-9]{64})  (.+)$') { throw 'Invalid manifest entry.' }
        $target=[IO.Path]::GetFullPath((Join-Path $folder $Matches[2]))
        if (!$target.StartsWith("$folder\") -or (Get-FileHash -LiteralPath $target).Hash -ne $Matches[1]) {
            throw "Checksum mismatch in $entry"
        }
    }
    if (@(Get-ChildItem -LiteralPath $folder -Recurse -File).Count -ne ($manifest.Count+1)) { throw 'Unlisted file present.' }
    Write-Host "PASS  $($manifest.Count) SHA-256 entries and single root"
    Test-Startup $folder '01.jpg' 'PresentationCore.dll'
    Test-Startup $folder '02.webp' 'MoaWebp.dll'
    Test-Startup $folder '03.avif' 'MoaAvif.dll'
    if (!$Public) { Test-Startup $folder '..\color\pq.heic' 'MoaHeif.dll' }
    elseif ($WindowsHeic) { Test-Startup $folder '..\color\plain.heic' 'PresentationCore.dll' }
    Test-Startup $folder '..\..\checks\raw\chart.dng' 'MoaRaw.dll'
    Test-Startup $folder '..\..\checks\raw\package.eip' 'MoaRaw.dll'
    if ($Public) { Test-Startup $folder '..\silent.mp4' 'WindowsVideo' }
    else { Test-Startup $folder '04.mp4' 'libvlc' }
    $one=[IO.Directory]::CreateDirectory("$work\목록\a1").FullName
    $two=[IO.Directory]::CreateDirectory("$work\목록\a2").FullName
    Copy-Item -LiteralPath "$sample\01.jpg" -Destination "$one\first-a1.jpg"
    Copy-Item -LiteralPath "$sample\02.webp" -Destination "$two\second-a2.webp"
    Test-Startup $folder 'first-a1.jpg' 'PresentationCore.dll' @($two,$one)
    $comicPath=Join-Path $work '압축 사진.cbz'
    $comic=[IO.Compression.ZipFile]::Open($comicPath,[IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($comic,"$sample\02.webp",'가족/01.webp') | Out-Null
    } finally { $comic.Dispose() }
    Test-Startup $folder '압축 사진.cbz' 'MoaWebp.dll' @($comicPath)
    if (Test-Path -LiteralPath "$folder\Data") { throw 'Default startup unexpectedly wrote preferences or thumbnails.' }
    if (!$LaunchOnly) {
        # The test apphost uses the released app's runtime and library manifest.
        # No SDK, other runtime files or video plugins are copied from the build tree.
        foreach ($ext in 'dll','exe') { Copy-Item -LiteralPath "$runner\Viewer.Smoke.$ext" -Destination $folder }
        foreach ($ext in 'runtimeconfig.json','deps.json') {
            Copy-Item -LiteralPath "$folder\MoaView.$ext" -Destination "$folder\Viewer.Smoke.$ext"
        }
        function Invoke-PortableCheck([string[]]$Parameter,[int]$TimeoutMs) {
            $smoke=New-TestProcess "$folder\Viewer.Smoke.exe" $root $Parameter
            try {
                $out=$smoke.StandardOutput.ReadToEndAsync()
                $err=$smoke.StandardError.ReadToEndAsync()
                if (!$smoke.WaitForExit($TimeoutMs)) { throw 'Packaged smoke timeout.' }
                if ($err.Result) { Write-Host $err.Result }
                if ($smoke.ExitCode) { throw "Packaged smoke failed with $($smoke.ExitCode) $($out.Result)" }
                return $out.Result
            } finally {
                if (!$smoke.HasExited) { $smoke.Kill($true); $smoke.WaitForExit() }
                $smoke.Dispose()
            }
        }
        foreach ($scenario in '--initial','--initial-broken','--early-close') {
            Write-Host (Invoke-PortableCheck $scenario 45000)
        }
        $examples=Join-Path $work '전자책 자료'
        Write-Host (Invoke-PortableCheck @('--ebook-samples', $examples) 45000)
        foreach ($book in '스케치.pdf','압축 문서.zip') {
            Test-Startup $folder $book 'MoaPdf.dll' @((Join-Path $examples $book))
        }
        foreach ($book in '여백의 기록.epub','압축 도서.zip') {
            Test-Startup $folder $book 'PresentationCore.dll' @((Join-Path $examples $book))
        }
        Write-Host (Invoke-PortableCheck '--ebooks' 150000)
        Write-Host (Invoke-PortableCheck '--pdf-scroll' 90000)
        Write-Host (Invoke-PortableCheck '--controller-focus' 90000)
        Write-Host (Invoke-PortableCheck '--media-keys' 90000)
        if ($Public) {
            Write-Host (Invoke-PortableCheck '--public-windows' 90000)
            Write-Host (Invoke-PortableCheck '--associations' 90000)
            Write-Host (Invoke-PortableCheck '--books' 90000)
            Write-Host (Invoke-PortableCheck '--raw' 90000)
            Write-Host (Invoke-PortableCheck '--repeat-defaults' 90000)
            if ($ReferenceRaw) { Write-Host (Invoke-PortableCheck '--camera-raw' 600000) }
            if ($InstallPlayback) {
                # This explicit developer option installs only into the temporary copy.
                Write-Host (Invoke-PortableCheck '--install-playback' 960000)
                Write-Host (Invoke-PortableCheck '--public-extended' 90000)
                Write-Host (Invoke-PortableCheck '--ebooks' 150000)
                Write-Host (Invoke-PortableCheck '--controller-focus' 90000)
                Write-Host (Invoke-PortableCheck '--media-keys' 90000)
                Write-Host (Invoke-PortableCheck '--setup-data' 90000)
                $installed=@(Get-ChildItem -LiteralPath "$folder\Data\Playback" -Directory)
                if ($installed.Count -ne 1) { throw 'Unexpected installation directory.' }
                $unexpected=Join-Path $installed[0].FullName 'vlc\plugins\unlisted-test.dll'
                New-Item -Path $unexpected -ItemType File -ErrorAction Stop | Out-Null
                Write-Host (Invoke-PortableCheck '--public-windows' 90000)
                Remove-Item -LiteralPath $unexpected
                Write-Host (Invoke-PortableCheck '--disable-playback' 40000)
                Write-Host (Invoke-PortableCheck '--install-playback' 40000)
                foreach ($scenario in '--repeat-defaults','--video-frames','--media','--music','--track') {
                    Write-Host (Invoke-PortableCheck $scenario 150000)
                }
                foreach ($check in 'verify_samples.py','verify_heic.py') {
                    & "$root\.tools\python\Scripts\python.exe" -X utf8 "$root\tools\$check" $folder
                    if ($LASTEXITCODE) { throw "Failed $check" }
                }
            }
            Write-Host 'PASS  Public portable verification'
            return
        }
        if ($StartupRuns) {
            $rows=for ($i=1; $i -le $StartupRuns; $i++) {
                $clock=[Diagnostics.Stopwatch]::GetTimestamp()
                $timings=Invoke-PortableCheck "--startup=$clock" 45000
                if ($timings -notmatch 'first JPEG=(\d+) video=(\d+) interactive=(\d+) preview=(True|False)') {
                    throw "Missing timings. $timings"
                }
                [pscustomobject]@{Sample=$i; JpegMs=[int]$Matches[1]; VideoMs=[int]$Matches[2]
                    InteractiveMs=[int]$Matches[3]; EarlyPreview=$Matches[4] -eq 'True'}
                if ($i%10 -eq 0) { Write-Host "Completed $i of $StartupRuns new process checks." }
            }
            $rows | Export-Csv -NoTypeInformation -Encoding utf8 -LiteralPath "$root\artifacts\checks\startup.csv"
            $p95=[int][math]::Ceiling(0.95*$StartupRuns)-1
            Write-Host "PASS  $StartupRuns fresh processes, p95 JPEG $(@($rows.JpegMs | Sort-Object)[$p95]) ms, controls $(@($rows.InteractiveMs | Sort-Object)[$p95]) ms, video $(@($rows.VideoMs | Sort-Object)[$p95]) ms"
        }
        $cases = @('--library','--folders','--associations','--media','--frames','--order','--timing','--color','--surface',
            '--split','--organize','--books','--photos','--music','--track','--web','--raw','--repeat-defaults','--video-frames')
        if ($MultipleDisplays) { $cases += '--displays' }
        foreach ($scenario in $cases) {
            Write-Host (Invoke-PortableCheck $scenario 120000)
        }
        if ($ReferenceRaw) {
            Write-Host (Invoke-PortableCheck '--camera-raw' 600000)
        }
        $results=Invoke-PortableCheck "$Cycles" (120000+5000*$Cycles)
        Write-Host $results
        if (!$results.Contains('UI smoke complete')) { throw 'Missing packaged smoke results.' }
    }
    Write-Host 'PASS  Portable verification'
} finally {
    $resolved=(Resolve-Path -LiteralPath $work).Path
    if ($resolved -eq $work -and [IO.Path]::GetDirectoryName($resolved) -eq "$root\.tools" -and
            [IO.Path]::GetFileName($resolved) -match '^portable-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
