# Export only authored inputs, lockfiles, documentation and notices.
param([ValidatePattern('^[\w-][\w.-]*$')][string]$Name)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$Name) {
    $version=([xml](Get-Content -LiteralPath "$root\Directory.Build.props" -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version.' }
    $Name="MoaView-$version-source"
}
$out=Join-Path $root "artifacts\$Name.zip"
if (Test-Path -LiteralPath $out) { throw 'Use a new archive name.' }
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out)) | Out-Null
$inputs=@(
    foreach ($file in '.gitattributes','.gitignore','Directory.Build.props','Directory.Build.targets','global.json','NuGet.Config',
            'Viewer.slnx','README.md','IMPLEMENTATION_PLAN.md') {
        Get-Item -LiteralPath (Join-Path $root $file) -Force
    }
    foreach ($dir in 'tools','docs','licenses') {
        Get-ChildItem -LiteralPath (Join-Path $root $dir) -File |
            Where-Object { $_.Extension -in '.ps1','.cmd','.py','.md','.txt','.sh','.iss' -or
                ($dir -eq 'docs' -and $_.Name -in 'metrics.csv','startup.csv','startup-repeat.csv','startup-candidates.csv','startup-breakdown.csv',
                    'metrics-0.5.0.csv','startup-0.5.0.csv','startup-repeat-0.5.0.csv',
                    'metrics-0.6.0.csv','startup-0.6.0.csv','startup-repeat-0.6.0.csv') }
    }
    Get-Item -LiteralPath (Join-Path $root 'tools\msvc-compat\stdalign.h')
    Get-Item -LiteralPath (Join-Path $root 'tools\raw\CMakeLists.txt')
    Get-Item -LiteralPath (Join-Path $root 'src\Viewer.Core\PlaybackFiles.txt')
    foreach ($dir in 'src','tests') {
        Get-ChildItem -LiteralPath (Join-Path $root $dir) -File -Recurse |
            Where-Object { $_.FullName -notmatch '\\(bin|obj|TestResults)\\' -and
                    ($_.Extension -in '.cs','.csproj','.c','.cpp','.xaml','.manifest','.ico' -or $_.Name -eq 'packages.lock.json') }
    }
)
$zip=[IO.Compression.ZipFile]::Open($out,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $inputs | Sort-Object FullName) {
        $relative=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,"$Name/$relative") | Out-Null
    }
} finally { $zip.Dispose() }
$check=[IO.Compression.ZipFile]::OpenRead($out)
try {
    if ($check.Entries.Count -ne $inputs.Count) { throw 'Source count mismatch.' }
    foreach ($entry in $check.Entries) {
        $relative=$entry.FullName.Substring($Name.Length+1)
        $inputFile=Join-Path $root $relative
        $stream=$entry.Open()
        try {
            $sha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))
            if ($sha -ne (Get-FileHash -LiteralPath $inputFile).Hash) { throw "Hash mismatch in $relative" }
        } finally { $stream.Dispose() }
    }
    Write-Host "Verified $($check.Entries.Count) source files."
} finally { $check.Dispose() }
Get-FileHash -LiteralPath $out | Format-List
