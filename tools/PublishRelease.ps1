# Local, explicitly invoked release. There are no Git hooks or hosted build jobs.
#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Tag,
    [switch]$Publish,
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
    $assets = "artifacts/releases/$Tag"
    if ($CreateRepository -and !$Publish) { throw '-CreateRepository requires -Publish.' }
    if (!(Test-Path -LiteralPath $notes -PathType Leaf)) { throw "Missing release notes: $notes" }
    Invoke-ReleaseCommand $python -X utf8 tools/prepare_release.py $Tag
    if (!$Publish) { return }

    if ((Invoke-ReleaseCommand git branch --show-current) -ne 'main' -or
        (Invoke-ReleaseCommand git status --porcelain)) { throw 'Publish from a clean main branch.' }
    $current = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($current -ne $version) { throw 'Only the current project version can be published as Latest.' }
    Invoke-ReleaseCommand git merge-base --is-ancestor "refs/tags/$Tag" HEAD
    $login = Invoke-ReleaseCommand gh api user --hostname github.com --jq .login
    if ($login -ne $repo.Split('/')[0]) { throw "Unexpected GitHub account for $repo." }
    $hasOrigin = (Invoke-ReleaseCommand git remote) -contains 'origin'
    if ($CreateRepository) {
        if ($hasOrigin) { throw 'An origin already exists. Do not use -CreateRepository again.' }
        Invoke-ReleaseCommand gh repo create $repo --private --description '모아뷰 · Windows x64 포터블 사진 및 동영상 뷰어'
    }
    $info = Invoke-ReleaseCommand gh repo view $repo --json 'nameWithOwner,isPrivate' | ConvertFrom-Json
    if ($info.nameWithOwner -ne $repo -or !$info.isPrivate) { throw 'Expected the private MoaView repository.' }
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
        Invoke-ReleaseCommand gh release create $Tag --repo $repo --draft --verify-tag --title "MoaView $version · Windows x64" --notes-file $notes
    }
    $draft = Invoke-ReleaseCommand gh release view $Tag --repo $repo --json 'isDraft,assets,body' | ConvertFrom-Json
    if (!$draft.isDraft -or $draft.body.Replace("`r","").Trim() -cne (Get-Content $notes -Raw).Replace("`r","").Trim()) {
        throw 'Check existing release notes before continuing.'
    }
    $files = @(Get-ChildItem -LiteralPath $assets -File)
    if ($draft.assets | Where-Object { $_.name -cnotin $files.Name }) { throw 'Unexpected assets in draft.' }
    foreach ($file in $files) {
        if ($file.Name -cnotin $draft.assets.name) {
            Invoke-ReleaseCommand gh release upload $Tag --repo $repo $file.FullName
        }
    }
    $download = "artifacts/checks/$Tag-github-$([Guid]::NewGuid().ToString('N'))"
    Invoke-ReleaseCommand gh release download $Tag --repo $repo --dir $download
    Invoke-ReleaseCommand $python -X utf8 tools/prepare_release.py $Tag --verify $download
    Invoke-ReleaseCommand gh release edit $Tag --repo $repo --verify-tag --draft=false --latest
    $published = Invoke-ReleaseCommand gh release view $Tag --repo $repo --json 'url,tagName,isDraft,publishedAt' | ConvertFrom-Json
    if ($published.isDraft -or $published.tagName -cne $Tag -or !$published.publishedAt) {
        throw 'The published release could not be confirmed.'
    }
    Write-Host "Published $($published.url)"
} finally {
    Pop-Location
}
