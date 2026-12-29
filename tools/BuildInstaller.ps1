# Repackage only the self-contained public portable ZIP. Never harvest a developer's build directory.
param([ValidatePattern('^[\w-][\w.-]*$')][string]$Name)
. "$PSScriptRoot\Environment.ps1"
$version = ([xml](Get-Content -LiteralPath "$RepoRoot\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version.' }
$base = "MoaView-$version"
$folder = "$RepoRoot\artifacts\public-builds"
$inputName = if ($Name) { $Name } else { "$base-win-x64" }
$outputName = if ($Name) { "$Name-Setup" } else { "$base-Setup-x64" }
$zip = "$folder\$inputName.zip"
$setup = "$folder\$outputName.exe"
if (Test-Path -LiteralPath $setup) { throw 'Use a new package name.' }
if (!(Test-Path -LiteralPath $zip -PathType Leaf) -or (Get-Item -LiteralPath $zip).LinkType) {
    throw 'Build an audited public ZIP with Package.ps1 -Public first.'
}
& "$PSScriptRoot\BootstrapInstaller.ps1"
$compiler = "$RepoRoot\.tools\inno-7.1.1\ISCC.exe"
$stage = "$RepoRoot\.tools\installer-$([Guid]::NewGuid().ToString('N'))"
$payload = Join-Path $stage $inputName
$python = "$RepoRoot\.tools\python\Scripts\python.exe"
$guard = [IO.File]::Open($zip, 'Open', 'Read', 'Read')
try {
    & $python -X utf8 "$PSScriptRoot\verify_public_binary.py" $zip --local-build
    if ($LASTEXITCODE) { throw 'Public package audit failed.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $stage)
    $manifest = (Get-FileHash -LiteralPath "$payload\SHA256SUMS.txt").Hash
    $marker = Join-Path $stage 'MoaView.install'
    [IO.File]::WriteAllText($marker, 'MoaView.PerUser.v1', [Text.Encoding]::ASCII)
    # Inno accepts PNG rather than ICO for its wizard header. Reuse the app's
    # original 128 px PNG frame byte-for-byte, without an external image tool.
    $brand = Join-Path $stage 'MoaView.png'
    $icon = [IO.File]::ReadAllBytes("$RepoRoot\src\Viewer.App\MoaView.ico")
    for ($i = 0; $i -lt [BitConverter]::ToUInt16($icon,4); $i++) {
        $pos = 6 + $i * 16
        if ($icon[$pos] -ne 128) { continue }
        $size = [BitConverter]::ToUInt32($icon,$pos+8)
        $offset = [BitConverter]::ToUInt32($icon,$pos+12)
        [IO.File]::WriteAllBytes($brand, $icon[$offset..($offset + $size - 1)])
        break
    }
    # Make the shipped notices available before any installation. Keep the
    # original files and offer a searchable-by-name copy inside the wizard.
    $notices = Join-Path $stage 'MoaView-Notices.txt'
    $docs = @(Get-Item -LiteralPath "$payload\licenses\COMPONENTS.txt")
    $docs += Get-ChildItem -LiteralPath "$payload\licenses" -Filter '*.txt' -File |
        Where-Object Name -NotIn 'COMPONENTS.txt','BUILD-SHA256.txt' | Sort-Object Name
    $docs += Get-Item -LiteralPath "$RepoRoot\.tools\inno-7.1.1\license.txt"
    $noticeText = foreach ($doc in $docs) {
        $label = if ($doc.Name -eq 'license.txt') { 'Inno Setup.txt' } else { $doc.Name }
        "=== MoaView notice: $label"
        [IO.File]::ReadAllText($doc.FullName, [Text.UTF8Encoding]::new($false, $true))
    }
    [IO.File]::WriteAllLines($notices, [string[]]$noticeText, [Text.Encoding]::UTF8)
    $uninstallList = Join-Path $stage 'Uninstall.iss'
    $payloadBytes = (Get-Item -LiteralPath $marker).Length
    $entries = foreach ($file in Get-ChildItem -LiteralPath $payload -Recurse -Force | Sort-Object { $_.FullName.Length } -Descending) {
        $relative = [IO.Path]::GetRelativePath($payload,$file.FullName)
        if ($relative -match '[{}";*?]' -or $file.LinkType) { throw "Unexpected installer path: $relative" }
        if ($file.PSIsContainer) { 'Type: dirifempty; Name: "{app}\' + $relative + '"' }
        else {
            $payloadBytes += $file.Length
            'Type: files; Name: "{app}\' + $relative + '"'
        }
    }
    $entries += 'Type: files; Name: "{app}\MoaView.install"'
    $entries += 'Type: dirifempty; Name: "{app}"'
    [IO.File]::WriteAllLines($uninstallList, [string[]]$entries, [Text.Encoding]::UTF8)
    # Generate the wizard choices from exactly the extension list in the audited app.
    $library = Get-Content -LiteralPath "$RepoRoot\src\Viewer.Core\MediaLibrary.cs" -Raw
    $formats = foreach ($group in 'Pictures','RawPictures','Videos','Ebooks','Audio') {
        $match = [regex]::Match($library, ('public const string ' + $group + ' = "([^"]+)";'))
        if (!$match.Success -or $match.Groups[1].Value -notmatch '^\*\.[a-z0-9]+(;\*\.[a-z0-9]+)*$') {
            throw "Cannot read $group from MediaLibrary.cs."
        }
        "--define=$group=" + $match.Groups[1].Value.Replace('*','').Replace(';',',')
    }
    # Compile the same pages and extension groups in a no-payload harness.
    # Nothing from this temporary test folder enters the public installer.
    $fixture = "$stage\MoaView-portable-wizard-test-long-folder"
    [IO.Directory]::CreateDirectory("$fixture\Data") | Out-Null
    [IO.File]::WriteAllText("$fixture\MoaView.exe", 'fixture')
    [IO.File]::WriteAllText("$fixture\Data\settings.json", '{}')
    & $compiler @formats '--no-ide-signtools' '--quiet' "--define=AppVersion=$version" "--output-dir=$stage" "$PSScriptRoot\SetupWizardTests.iss"
    if ($LASTEXITCODE) { throw 'Wizard test compilation failed.' }
    $log = "$stage\WizardTests.log"
    $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-',"/LOG=`"$log`"")
    $test = Start-Process -FilePath "$stage\WizardTests.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern 'MoaView wizard regression passed' -Quiet)) {
        Get-Content -LiteralPath $log -Tail 15
        throw 'Wizard regression test failed.'
    }
    Select-String -LiteralPath $log -Pattern 'PASS ' | ForEach-Object Line
    # Give the no-payload test runner its own previous version and installation marker.
    $prior = Join-Path $stage '이전 버전'
    [IO.Directory]::CreateDirectory($prior) | Out-Null
    [IO.File]::Copy("$stage\WizardTests.exe", "$prior\MoaView.exe")
    [IO.File]::Copy($marker, "$prior\MoaView.install")
    $log = "$stage\UpdateTests.log"
    $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-', '/MOAUPDATE=installed',
        "/DIR=`"$prior`"", "/LOG=`"$log`"")
    $test = Start-Process -FilePath "$stage\WizardTests.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern 'MoaView update regression passed' -Quiet)) {
        Get-Content -LiteralPath $log -Tail 24
        throw 'Update window regression test failed.'
    }
    Select-String -LiteralPath $log -Pattern 'PASS ' | ForEach-Object Line
    $options = @('--no-ide-signtools','--quiet',"--define=Payload=$payload","--define=Marker=$marker",
        "--define=Brand=$brand","--define=Notices=$notices","--define=PayloadSize=$payloadBytes","--define=UninstallList=$uninstallList",
        "--define=ManifestHash=$manifest","--define=AppVersion=$version","--output-dir=$stage",
        "--output-filename=$outputName","$PSScriptRoot\MoaView.iss")
    & $compiler @formats @options
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    $output = Join-Path $stage "$outputName.exe"
    $info = (Get-Item -LiteralPath $output).VersionInfo
    if ($info.FileVersionRaw -ne [Version]"$version.0" -or $info.ProductVersion.Trim() -ne $version -or
        $info.FileDescription.TrimEnd(' ') -cne 'MoaView Setup (Update v1)') {
        throw "Bad Setup version $($info.FileVersionRaw) / $($info.ProductVersion)."
    }
    & $python -X utf8 -c 'import sys,pathlib; sys.path.insert(0,sys.argv[1]); from verify_public_binary import no_machine_paths; no_machine_paths("Setup.exe",pathlib.Path(sys.argv[2]).read_bytes())' $PSScriptRoot $output
    if ($LASTEXITCODE) { throw 'Installer path scan failed.' }
    [IO.File]::Move($output, $setup)
    $receipt = [ordered]@{}
    foreach ($script in 'MoaView.iss','SetupWizard.iss','UpdateWizard.iss','SetupAssociations.iss','SetupWizardTests.iss','BuildInstaller.ps1','BootstrapInstaller.ps1') {
        $receipt[$script] = (Get-FileHash -LiteralPath "$PSScriptRoot\$script").Hash.ToLowerInvariant()
    }
    $receipt['installer'] = (Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
    $receipt['portable'] = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$setup.built.json", ($receipt | ConvertTo-Json))
    Get-FileHash -LiteralPath $setup | Format-List
}
finally {
    $guard.Dispose()
    if (Test-Path -LiteralPath $stage) {
        $resolved = (Resolve-Path -LiteralPath $stage).Path
        if ($resolved -eq $stage -and [IO.Path]::GetDirectoryName($resolved) -eq "$RepoRoot\.tools" -and
            [IO.Path]::GetFileName($resolved) -match '^installer-[0-9a-f]{32}$' -and !(Get-Item -LiteralPath $stage).LinkType) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
