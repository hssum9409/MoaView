# Local, explicitly invoked release. There are no Git hooks or hosted build jobs.
#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Tag,
    [switch]$Publish,
    [switch]$Public,
    [switch]$IncludeExecutable,
    [switch]$IncludeInstaller,
    [switch]$CreateRepository
)
$ErrorActionPreference = 'Stop'
$repo = 'hssum9409/MoaView'
$ssh = "git@github.com:$repo.git"
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Invoke-ReleaseCommand([string]$Program) {
    & $Program @args
    if ($LASTEXITCODE) { throw "$Program failed with exit code $LASTEXITCODE" }
}

Push-Location $root
try {
    $python = if (Test-Path .\.tools\python\Scripts\python.exe) { '.\.tools\python\Scripts\python.exe' } else { 'python' }
    $version = $Tag.Substring(1)
    $notes = "docs/RELEASE-$version.md"
    $assets = if ($Public) { "artifacts/public-releases/$Tag" } else { "artifacts/releases/$Tag" }
    $options = @()
    if ($Public) { $options += '--public' }
    if ($IncludeExecutable -and !$Public) { throw '-IncludeExecutable requires -Public.' }
    if ($IncludeExecutable) { $options += '--include-executable' }
    if ($IncludeInstaller -and !$IncludeExecutable) { throw '-IncludeInstaller requires -Public -IncludeExecutable.' }
    if ($IncludeInstaller) { $options += '--include-installer' }
    if ($CreateRepository -and $Public) { throw '-CreateRepository only creates a private repository.' }
    if ($CreateRepository -and !$Publish) { throw '-CreateRepository requires -Publish.' }
    if (!(Test-Path -LiteralPath $notes -PathType Leaf)) { throw "Missing release notes: $notes" }
    Invoke-ReleaseCommand $python -X utf8 tools/prepare_release.py $Tag @options
    if (!$Publish) { return }

    if ((Invoke-ReleaseCommand git branch --show-current) -ne 'main' -or
        (Invoke-ReleaseCommand git status --porcelain)) { throw 'Publish from a clean main branch.' }
    $current = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($current -ne $version) { throw 'Only the current project version can be published as Latest.' }
    Invoke-ReleaseCommand git merge-base --is-ancestor "refs/tags/$Tag" HEAD
    if ($IncludeExecutable -and (Invoke-ReleaseCommand git rev-parse "refs/tags/$Tag^{commit}") -ne
            (Invoke-ReleaseCommand git rev-parse HEAD)) { throw 'The public executable must come from the tagged HEAD.' }
    $login = Invoke-ReleaseCommand gh api user --hostname github.com --jq .login
    if ($login -ne $repo.Split('/')[0]) { throw "Unexpected GitHub account for $repo." }
    $hasOrigin = (Invoke-ReleaseCommand git remote) -contains 'origin'
    if ($CreateRepository) {
        if ($hasOrigin) { throw 'An origin already exists. Do not use -CreateRepository again.' }
        Invoke-ReleaseCommand gh repo create $repo --private --description '모아뷰 · Windows x64 포터블 사진 및 동영상 뷰어'
    }
    $info = Invoke-ReleaseCommand gh repo view $repo --json 'nameWithOwner,visibility' | ConvertFrom-Json
    $visibility = if ($Public) { 'PUBLIC' } else { 'PRIVATE' }
    if ($info.nameWithOwner -cne $repo -or $info.visibility -cne $visibility) {
        throw "Expected $repo with visibility $visibility. Public releases require -Public."
    }
    if (!$hasOrigin) { Invoke-ReleaseCommand git remote add origin $ssh }
    $urls = @(Invoke-ReleaseCommand git remote get-url --push --all origin)
    if ($urls.Count -ne 1 -or $urls[0] -notin $ssh,"https://github.com/$repo.git","https://github.com/$repo") {
        throw 'The push URL of origin does not match MoaView.'
    }
    $releases = Invoke-ReleaseCommand gh release list --repo $repo --limit 100 --json 'tagName,isDraft' | ConvertFrom-Json
    $prior = $releases | Where-Object tagName -eq $Tag
    if ($prior -and !$prior.isDraft) { throw "Release $Tag is already published." }
    Invoke-ReleaseCommand git push --atomic -u origin refs/heads/main "refs/tags/$Tag"
    if (!$prior) {
        $title = if ($Public -and !$IncludeExecutable) { "MoaView $version · 소스와 샘플" } else { "MoaView $version · Windows x64" }
        Invoke-ReleaseCommand gh release create $Tag --repo $repo --draft --verify-tag --title $title --notes-file $notes
    }
    $draft = Invoke-ReleaseCommand gh release view $Tag --repo $repo --json 'isDraft,assets,body' | ConvertFrom-Json
    if (!$draft.isDraft -or $draft.body.Replace("`r","").Trim() -cne (Get-Content $notes -Raw).Replace("`r","").Trim()) {
        throw 'Check existing release notes before continuing.'
    }
    $names = @("MoaView-$version-samples.zip", "MoaView-$version-source.zip", 'SHA256SUMS.txt')
    if (!$Public -or $IncludeExecutable) { $names += "MoaView-$version-win-x64.zip" }
    if ($IncludeInstaller) { $names += "MoaView-$version-Setup-x64.exe" }
    $files = @(Get-ChildItem -LiteralPath $assets -Force)
    if ($files.Count -ne $names.Count -or ($files | Where-Object {
        $_.PSIsContainer -or $_.LinkType -eq 'SymbolicLink' -or $_.Name -cnotin $names
    })) { throw 'Unexpected files in the release folder.' }
    if ($draft.assets | Where-Object { $_.name -cnotin $files.Name }) { throw 'Unexpected assets in draft.' }
    foreach ($file in $files) {
        if ($file.Name -cnotin $draft.assets.name) {
            Invoke-ReleaseCommand gh release upload $Tag --repo $repo $file.FullName
        }
    }
    $download = "artifacts/checks/$Tag-github-$([Guid]::NewGuid().ToString('N'))"
    Invoke-ReleaseCommand gh release download $Tag --repo $repo --dir $download
    Invoke-ReleaseCommand $python -X utf8 tools/prepare_release.py $Tag @options --verify $download
    Invoke-ReleaseCommand gh release edit $Tag --repo $repo --verify-tag --draft=false --latest
    $published = Invoke-ReleaseCommand gh release view $Tag --repo $repo --json 'url,tagName,isDraft,publishedAt' | ConvertFrom-Json
    if ($published.isDraft -or $published.tagName -cne $Tag -or !$published.publishedAt) {
        throw 'The published release could not be confirmed.'
    }
    Write-Host "Published $($published.url)"
} finally {
    Pop-Location
}
