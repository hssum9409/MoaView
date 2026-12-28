# Exercise the exact Setup binary in a new checkout-local directory. Never take over an existing installation.
param(
    [ValidatePattern('^[\w-][\w.-]*$')][string]$Name,
    [string]$Directory,
    [switch]$InstallPlayback,
    [switch]$Isolated
)
. "$PSScriptRoot\Environment.ps1"
$version = ([xml](Get-Content -LiteralPath "$RepoRoot\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version.' }
$builds = "$RepoRoot\artifacts\public-builds"
$folder = if ($Directory) { (Resolve-Path -LiteralPath $Directory).Path } else { $builds }
$zipName = if ($Name) { "$Name.zip" } else { "MoaView-$version-win-x64.zip" }
$exeName = if ($Name) { "$Name-Setup.exe" } else { "MoaView-$version-Setup-x64.exe" }
$zip = Join-Path $folder $zipName
$setup = Join-Path $folder $exeName
$runner = "$RepoRoot\tests\Viewer.Smoke\bin\Release\net10.0-windows\win-x64"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MoaView_is1'
$default = "$env:LOCALAPPDATA\Programs\MoaView"
$data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MoaView'
if ($data -ne "$env:LOCALAPPDATA\MoaView") { throw 'Unexpected profile location.' }
$shortcuts = @("$([Environment]::GetFolderPath('DesktopDirectory'))\MoaView.lnk",
               "$([Environment]::GetFolderPath('Programs'))\MoaView.lnk")
$check = "$RepoRoot\artifacts\checks\$version\setup-$([Guid]::NewGuid().ToString('N'))"
$app = "$check\설치 테스트"
$uninstall = "$app\unins000.exe"
if (Test-Path Env:MOAVIEW_SETUP_TEST_ROOT) { throw 'Unexpected inherited installer test environment.' }
$legacy = 'HKCU:\Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall\MoaView_is1'
$realFiles = @("$data\settings.json","$data\automatic-update-check","$default\MoaView.exe","$default\SHA256SUMS.txt") + $shortcuts
$realKey = $key
if ($Isolated) {
    $key = $key.Replace('MoaView_is1','MoaView.Verify_is1')
    $legacy = $legacy.Replace('MoaView_is1','MoaView.Verify_is1')
    $data = "$check\MoaView"
}
function Get-Digest([string]$File) { (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant() }
function Assert-CleanMachine {
    $paths = @($key,$legacy,$data)
    if (!$Isolated) { $paths += @($default) + $shortcuts }
    foreach ($path in $paths) {
        if (Test-Path -LiteralPath $path) { throw "Use a clean test account. Existing entry at $path." }
    }
    if (Get-Process -Name 'MoaView' -ErrorAction SilentlyContinue) { throw 'Close MoaView first.' }
}
function Get-AssociationSnapshot {
    $state = @()
    if ($Isolated) {
        foreach ($file in $realFiles) {
            if (Test-Path -LiteralPath $file -PathType Leaf) { $state += "$file=$(Get-Digest $file)" }
        }
        if (Test-Path -LiteralPath $realKey) {
            $real = Get-ItemProperty -LiteralPath $realKey
            $state += "$($real.InstallLocation) $($real.DisplayVersion) $($real.UninstallString)"
        }
        $types = 'HKCU:\Software\MoaView\Capabilities\FileAssociations'
        if (Test-Path -LiteralPath $types) {
            foreach ($ext in (Get-Item -LiteralPath $types).GetValueNames() | Sort-Object) {
                if ($ext -notmatch '^\.[a-z0-9]+$') { throw 'Unexpected format.' }
                foreach ($sub in 'DefaultIcon','shell\open\command') {
                    $target = "HKCU:\Software\Classes\MoaView$ext\$sub"
                    if (Test-Path -LiteralPath $target) { $state += "$target=$((Get-Item -LiteralPath $target).GetValue(''))" }
                }
            }
        }
    }
    foreach ($path in 'HKCU:\Software\MoaView\Capabilities','HKCU:\Software\MoaView\Capabilities\FileAssociations',
        'HKCU:\Software\Classes\Applications\MoaView.exe\shell\open\command','HKCU:\Software\RegisteredApplications') {
        if (!(Test-Path -LiteralPath $path)) { continue }
        $item = Get-Item -LiteralPath $path
        foreach ($name in $item.GetValueNames() | Sort-Object) {
            if ($path.EndsWith('RegisteredApplications') -and $name -ne 'MoaView') { continue }
            $state += "$path/$name=$($item.GetValue($name))"
        }
    }
    foreach ($format in '.jpg','.png','.raw','.cr3','.avif','.mp4','.gif','.epub','.pdf') {
        $path = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$format\UserChoice"
        if (Test-Path -LiteralPath $path) { $state += "$format=$((Get-Item -LiteralPath $path).GetValue('ProgId'))" }
    }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($state -join "`n"))))
}
function Get-InstalledSnapshot {
    $files = foreach ($entry in Get-ChildItem -LiteralPath $app -Force -File -Recurse | Sort-Object FullName) {
        [IO.Path]::GetRelativePath($app, $entry.FullName) + ' ' + (Get-Digest $entry.FullName)
    }
    return $files -join "`n"
}
function Invoke-InstallerStep([string]$Label, [switch]$ExpectFailure, [switch]$Remove, [switch]$Media,
        [switch]$Background, [switch]$ExpectMediaFailure, [string]$Updates) {
    $file = if ($Remove) { $uninstall } else { $setup }
    $log = "$check\$Label.log"
    $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=`"$log`"")
    if (!$Remove) { $options += @('/SP-','/NOICONS','/TASKS=""',"/DIR=`"$app`"") }
    if ($Isolated -and !$Remove) { $options += '/MOAVERIFY=1' }
    if ($Media) { $options += '/MEDIA=1' }
    if ($Updates -in '0','1') { $options += "/UPDATES=$Updates" }
    # Inno runs removal from a temporary child that deletes unins000.exe after
    # its parent exits. Wait for that tree before inspecting the directory.
    # Setup itself must return while an opted-in media worker is still running.
    $process = Start-Process -FilePath $file -ArgumentList $options -WindowStyle Hidden -PassThru -Wait:$Remove
    if ($Background) {
        # The wizard's background button uses the same event. Exercise the real installed helper.
        $signal = $null
        $timer = [Diagnostics.Stopwatch]::StartNew()
        try {
            while (!$process.HasExited -and $timer.Elapsed.TotalSeconds -lt 150) {
                # Wait until the download has actually begun, not just the event creation.
                $partial = Get-ChildItem -LiteralPath "$data\Playback" -Recurse -Filter 'vlc.zip' -File -ErrorAction SilentlyContinue
                if ($partial.Length -gt 0 -and [Threading.EventWaitHandle]::TryOpenExisting('Local\MoaView.Setup.BackgroundMedia', [ref]$signal)) {
                    [void]$signal.Set()
                    break
                }
                Start-Sleep -Milliseconds 80
            }
        } finally { if ($signal) { $signal.Dispose() } }
    }
    $process.WaitForExit()
    $process.Refresh()
    if (($process.ExitCode -eq 0) -eq $ExpectFailure.IsPresent) {
        throw "$Label returned unexpected exit code $($process.ExitCode). See $log"
    }
    if (!$ExpectFailure -and !$Remove) {
        if (!(Select-String -LiteralPath $log -Pattern 'MoaView payload verified' -Quiet)) { throw "Missing payload check in $log" }
        if (!(Select-String -LiteralPath $log -Pattern 'MoaView reached native finish page' -Quiet) -or
            !(Select-String -LiteralPath $log -Pattern 'MoaView Finish invoked, Cancel hidden' -Quiet) -or
            !(Select-String -LiteralPath $log -Pattern 'MoaView setup completed' -Quiet)) { throw "Setup never finished. See $log" }
        $installed = Get-ItemProperty -LiteralPath $key
        if ($installed.InstallLocation.TrimEnd('\') -ne $app -or $installed.DisplayVersion -ne $version -or
            !(Test-Path -LiteralPath $uninstall)) { throw 'Wrong per-user installation registration.' }
    }
    if ($Media) {
        $output = Get-Content -LiteralPath $log -Raw -Encoding utf8
        if ($Background) {
            if ($output -notmatch 'MoaView media continues in background') { throw "Handoff not acknowledged in $log" }
        } elseif ($ExpectMediaFailure) {
            if ($output -notmatch 'MoaView media failed' -or $output -match 'MoaView media verified and enabled') {
                throw "Missing media failure in $log"
            }
        } else {
            if ($output -notmatch 'MoaView media verified and enabled' -or
                $output -notmatch 'MoaView media progress 100\b') { throw "Media setup not verified in $log" }
            $downloaded = $output -match 'MoaView media progress [1-9][0-9]?\b'
            if (($Label -eq 'reuse') -eq $downloaded) { throw "Unexpected media transfer in $log" }
        }
    } elseif (!$Remove -and (Select-String -LiteralPath $log -Pattern 'MoaView media progress' -Quiet)) {
        throw 'Setup started a media download without opt-in.'
    }
    Write-Host "PASS $Label (exit $($process.ExitCode))"
}
function Assert-InstalledFiles {
    $payload = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $prefix = [IO.Path]::GetFileNameWithoutExtension($zipName) + '/'
        foreach ($entry in $payload.Entries) {
            if (!$entry.FullName.StartsWith($prefix)) { throw 'Invalid ZIP root.' }
            $relative = $entry.FullName.Substring($prefix.Length).Replace('/','\')
            $source = $entry.Open()
            try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($source)) }
            finally { $source.Dispose() }
            if (!$names.Add($relative) -or (Get-Digest "$app\$relative") -ne $hash) { throw "Mismatch for $relative" }
        }
        foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File -Force) {
            $relative = [IO.Path]::GetRelativePath($app,$file.FullName)
            if (!$names.Contains($relative) -and $relative -notin 'MoaView.install','unins000.exe','unins000.dat','keep.me') {
                throw "Unexpected file from setup: $relative"
            }
        }
        if ([IO.File]::ReadAllText("$app\MoaView.install") -cne 'MoaView.PerUser.v1') { throw 'Missing marker.' }
        if ((Get-Item -LiteralPath "$app\MoaView.exe").VersionInfo.FileVersionRaw -ne [Version]"$version.0") { throw 'Wrong viewer version.' }
        Write-Host "PASS byte match of all $($names.Count) ZIP files and exact installed file list"
    } finally { $payload.Dispose() }
}
# No user profile existed at the start. Only move the exact, freshly verified QA
# extension back into this run's artifacts. Never move settings or unknown files.
function Get-ExpectedMedia {
    $prefix = 'Playback\video-3.0.24-945159fc5b-v1'
    $expected = @{}
    foreach ($line in Get-Content -LiteralPath "$RepoRoot\src\Viewer.Core\PlaybackFiles.txt") {
        if ($line -notmatch '^([a-f0-9]{64})  ((?:ffmpeg|vlc)/.+)$') { throw 'Invalid pinned media list.' }
        $expected.Add("$prefix\$($Matches[2].Replace('/','\'))", $Matches[1])
    }
    foreach ($bridge in 'MoaView.FrameReader.exe','MoaHeif.dll','heif.dll') {
        $expected.Add("$prefix\ffmpeg\$bridge", (Get-Digest "$app\extensions\$bridge"))
    }
    if ($expected.Count -ne 163) { throw 'Incomplete expected media set.' }
    return $expected
}
function Assert-MediaProfile([hashtable]$Expected) {
    if ((Resolve-Path -LiteralPath $data).Path -ne $data -or
        ((Get-Item -LiteralPath $data -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected media profile root.'
    }
    $remaining = $Expected.Clone()
    $dirs = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($name in $Expected.Keys) {
        $dir = [IO.Path]::GetDirectoryName($name)
        while ($dir) { [void]$dirs.Add($dir); $dir = [IO.Path]::GetDirectoryName($dir) }
    }
    foreach ($entry in Get-ChildItem -LiteralPath $data -Recurse -Force) {
        $path = [IO.Path]::GetRelativePath($data,$entry.FullName)
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked profile entry.' }
        if ($entry.PSIsContainer) {
            if (!$dirs.Remove($path)) { throw 'Unexpected profile folder. Left unchanged.' }
        } else {
            if (!$remaining.ContainsKey($path) -or (Get-Digest $entry.FullName) -ne $remaining[$path]) {
                throw 'Unrecognized profile content. Left unchanged.'
            }
            $remaining.Remove($path)
        }
    }
    if ($remaining.Count -or $dirs.Count) { throw 'Incomplete media installation.' }
    Write-Host "PASS exact profile tree with $($Expected.Count) pinned media files"
}
function Save-TestMedia([hashtable]$Expected) {
    if ((Resolve-Path -LiteralPath $check).Path -ne $check -or
        [IO.Path]::GetDirectoryName($check) -ne "$RepoRoot\artifacts\checks\$version" -or
        [IO.Path]::GetFileName($check) -notmatch '^setup-[a-f0-9]{32}$' -or
        (Get-Item -LiteralPath $check).LinkType -or (Test-Path -LiteralPath "$check\verified-profile") -or
        (Get-Process -Name 'MoaView' -ErrorAction SilentlyContinue)) { throw 'Unexpected QA destination or running viewer.' }
    Assert-MediaProfile $Expected
    [IO.Directory]::Move($data, "$check\verified-profile")
}
function Test-InstalledView([string]$Scenario = '--installed-ui') {
    $smoke = "$app\Viewer.Smoke"
    foreach ($ext in 'dll','exe') { [IO.File]::Copy("$runner\Viewer.Smoke.$ext","$smoke.$ext") }
    foreach ($ext in 'runtimeconfig.json','deps.json') { [IO.File]::Copy("$app\MoaView.$ext","$smoke.$ext") }
    try {
        & "$smoke.exe" $Scenario
        if ($LASTEXITCODE) { throw 'Installed application smoke test failed.' }
    }
    finally {
        foreach ($ext in 'exe','dll','runtimeconfig.json','deps.json') { Remove-Item -LiteralPath "$smoke.$ext" }
    }
}
function Test-UpdateView {
    # Both scenarios run off-screen with a local HttpMessageHandler. Only the
    # disposable copy can set update preferences. No process is launched on exit.
    $stage = Join-Path $check 'update-ui'
    if (Test-Path -LiteralPath $stage) { throw 'Update test already exists.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $stage)
    $portable = Join-Path $stage ([IO.Path]::GetFileNameWithoutExtension($zipName))
    foreach ($ext in 'dll','exe') { [IO.File]::Copy("$runner\Viewer.Smoke.$ext","$portable\Viewer.Smoke.$ext") }
    foreach ($ext in 'runtimeconfig.json','deps.json') { [IO.File]::Copy("$portable\MoaView.$ext","$portable\Viewer.Smoke.$ext") }
    [IO.File]::WriteAllText("$portable\MoaView.UpdateTests",'')
    foreach ($mode in 'now','exit') {
        & "$portable\Viewer.Smoke.exe" --update-ui $setup $mode
        if ($LASTEXITCODE) { throw "Update UI test failed ($mode)." }
    }
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ($resolved -ne "$check\update-ui" -or (Get-Item -LiteralPath $resolved).LinkType -or
        !(Test-Path -LiteralPath "$portable\MoaView.UpdateTests")) { throw 'Unexpected update test location.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
if (Test-Path -LiteralPath $check) { throw 'Expected a fresh setup test location.' }
Assert-CleanMachine
$before = Get-AssociationSnapshot
$setupHash = Get-Digest $setup
$zipHash = Get-Digest $zip
$built = Get-Content -LiteralPath "$builds\$exeName.built.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($script in 'MoaView.iss','SetupWizard.iss','UpdateWizard.iss','SetupAssociations.iss','SetupWizardTests.iss','BuildInstaller.ps1','BootstrapInstaller.ps1') {
    if ($built[$script] -ne (Get-Digest "$PSScriptRoot\$script")) { throw "Rebuild setup after changing $script." }
}
if ($setupHash -ne $built.installer -or $zipHash -ne $built.portable -or
    $setupHash -ne (Get-Digest "$builds\$exeName") -or $zipHash -ne (Get-Digest "$builds\$zipName")) {
    throw 'Refusing to run an installer that differs from the local build.'
}
& "$RepoRoot\.tools\python\Scripts\python.exe" -X utf8 "$PSScriptRoot\verify_public_binary.py" $zip --local-build
if ($LASTEXITCODE) { throw 'Invalid public ZIP.' }
[IO.Directory]::CreateDirectory($check) | Out-Null
Write-Host "Installer logs in $check"
Push-Location $RepoRoot
try {
    Test-UpdateView
    if ($Isolated) {
        $env:MOAVIEW_SETUP_TEST_ROOT = $check
        Write-Host 'Checking the same Setup in an isolated installation, uninstall entry and profile.'
    }
    Invoke-InstallerStep 'clean'
    Assert-InstalledFiles
    Test-InstalledView
    [IO.File]::WriteAllText("$app\keep.me", 'unmanaged')
    $mutex = [Threading.Mutex]::new($false, 'Local\MoaView.Installed.Running')
    try { Invoke-InstallerStep 'running' -ExpectFailure }
    finally { $mutex.Dispose() }
    # A previous install may contain a modified library. Force a late failure after
    # the files have been copied and require the original bytes to be restored.
    $probe = "$app\licenses\COMPONENTS.txt"
    [IO.File]::WriteAllText($probe, 'previous version')
    $prior = Get-InstalledSnapshot
    $locked = [IO.File]::Open("$app\SHA256SUMS.txt", 'Open', 'Read', 'Read')
    try { Invoke-InstallerStep 'rollback' -ExpectFailure }
    finally { $locked.Dispose() }
    if ((Get-InstalledSnapshot) -cne $prior -or [IO.File]::ReadAllText($probe) -ne 'previous version' -or
        !(Select-String -LiteralPath "$check\rollback.log" -Pattern 'MoaView previous files restored' -Quiet) -or
        (Test-Path -LiteralPath "$app\.moaview-rollback")) { throw 'Restoring the previous version failed.' }
    Write-Host 'PASS all previous files and modified content restored on late failure'
    if ($InstallPlayback) {
        if (Test-Path -LiteralPath $data) { throw 'Profile already exists. Skipping media test.' }
        $expected = Get-ExpectedMedia
    }
    Invoke-InstallerStep 'upgrade' -Media:$InstallPlayback -Background:$InstallPlayback
    if ($InstallPlayback) {
        Test-InstalledView '--installed-background'
        Assert-MediaProfile $expected
        Write-Host 'PASS media download finished after Setup exited, with notification in a running viewer'
        $sample = $expected.Keys | Where-Object { $_.EndsWith('\vlc\libvlc.dll') } | Select-Object -First 1
        if (!$sample) { throw 'Missing LibVLC for the lock test.' }
        $lockedMedia = [IO.File]::Open("$data\$sample", 'Open', 'Read', 'None')
        try { Invoke-InstallerStep 'media-failure' -Media -ExpectMediaFailure -Updates '1' }
        finally { $lockedMedia.Dispose() }
        $withOptIn = $expected.Clone()
        $withOptIn.Add('automatic-update-check','e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855')
        Assert-MediaProfile $withOptIn
        Write-Host 'PASS setup opted in to automatic checks without rewriting viewer settings'
        Write-Host 'PASS failed extension check did not prevent installation or overwrite the profile'
        Invoke-InstallerStep 'reuse' -Media -Updates '0'
        Assert-MediaProfile $expected
        Write-Host 'PASS setup opted out of automatic checks without touching media'
        Write-Host 'PASS setup verified the media extension without another download'
    }
    Assert-InstalledFiles
    if ((Test-Path -LiteralPath "$app\.moaview-rollback") -or [IO.File]::ReadAllText("$app\keep.me") -ne 'unmanaged') {
        throw 'Upgrade changed unrelated files or left a backup.'
    }
    Invoke-InstallerStep 'remove' -Remove
    if ($InstallPlayback) {
        Save-TestMedia $expected
        Write-Host 'PASS uninstall preserves verified profile, QA profile archived'
    }
    Assert-CleanMachine
    if ([IO.File]::ReadAllText("$app\keep.me") -ne 'unmanaged' -or
        @(Get-ChildItem -LiteralPath $app -Force).Count -ne 1) { throw 'Uninstall cleanup mismatch.' }
    if ((Get-AssociationSnapshot) -ne $before) { throw 'Windows file associations changed.' }
    Remove-Item -LiteralPath "$app\keep.me"
    [IO.Directory]::Delete($app)
    Write-Host 'PASS HKCU uninstall registration removed, unrelated file preserved, no user data, shortcuts or association changes'
    if (!$Directory -and $InstallPlayback) {
        $inputs = [ordered]@{}
        foreach ($name in 'MoaView.iss','SetupWizard.iss','UpdateWizard.iss','SetupAssociations.iss','SetupWizardTests.iss','BuildInstaller.ps1','BootstrapInstaller.ps1','VerifyInstaller.ps1') {
            $inputs[$name] = Get-Digest "$PSScriptRoot\$name"
        }
        $proof = [ordered]@{version=$version; installer=$setupHash; portable=$zipHash; media=$true; inputs=$inputs}
        [IO.File]::WriteAllText("$setup.verified.json", ($proof | ConvertTo-Json))
    }
}
finally {
    Pop-Location
    try {
        # If a check failed during a handoff, allow only this installation's worker
        # to finish before removing the program it is still running from.
        if ($InstallPlayback -and (Test-Path -LiteralPath $uninstall)) {
            foreach ($worker in Get-Process -Name MoaView -ErrorAction SilentlyContinue) {
                if ($worker.Path -eq "$app\MoaView.exe") { [void]$worker.WaitForExit(960000) }
            }
        }
        if ((Test-Path -LiteralPath $uninstall) -and (Test-Path -LiteralPath $key) -and
            (Get-ItemProperty -LiteralPath $key).InstallLocation.TrimEnd('\') -eq $app) {
            Invoke-InstallerStep 'cleanup' -Remove
        }
        if ($InstallPlayback -and $expected -and (Test-Path -LiteralPath $data)) {
            if ($withOptIn -and (Test-Path -LiteralPath "$data\automatic-update-check")) { Save-TestMedia $withOptIn }
            else { Save-TestMedia $expected }
        }
    } finally {
        if ($Isolated) { Remove-Item -LiteralPath Env:MOAVIEW_SETUP_TEST_ROOT -ErrorAction SilentlyContinue }
    }
}
