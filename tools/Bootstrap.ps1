# Install the SDK privately. No system PATH changes or administrative rights required.
. "$PSScriptRoot\Environment.ps1"
$version = (Get-Content -Raw -LiteralPath "$RepoRoot\global.json" | ConvertFrom-Json).sdk.version
$archive = Join-Path $RepoRoot '.tools\sdk.zip'
$sha = '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282'
if (!(Test-Path -LiteralPath "$env:DOTNET_ROOT\sdk\$version\dotnet.dll")) {
    New-Item -ItemType Directory -Force -Path $env:DOTNET_ROOT | Out-Null
    if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -Algorithm SHA512 -LiteralPath $archive).Hash -ne $sha) {
        & curl.exe --fail --location --silent --show-error --retry 3 --output $archive "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x64.zip"
        if ($LASTEXITCODE -ne 0) { throw 'SDK download failed' }
    }
    if ((Get-FileHash -Algorithm SHA512 -LiteralPath $archive).Hash -ne $sha) { throw 'SDK hash mismatch' }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $env:DOTNET_ROOT, $true)
    Remove-Item -LiteralPath $archive
}
& "$env:DOTNET_ROOT\dotnet.exe" --list-sdks
if ($LASTEXITCODE -ne 0) { throw 'SDK verification failed' }
