# Install Inno Setup locally for packaging. No elevation, global file types or shortcuts.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\.tools'))
[IO.Directory]::CreateDirectory($root) | Out-Null
$name = 'innosetup-7.1.1-x64.exe'
$package = Join-Path $root $name
$path = Join-Path $root 'inno-7.1.1'
$expected = '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
if (!(Test-Path -LiteralPath $package -PathType Leaf)) {
    $url = "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/$name"
    curl.exe -q --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 2 --max-time 180 --output $package $url
    if ($LASTEXITCODE) { throw 'Inno Setup download failed.' }
}
if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $expected) { throw 'Unexpected installer hash.' }
function Assert-InnoPublisher([string]$File) {
    $signature = Get-AuthenticodeSignature -LiteralPath $File
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Pyrsys B.V.,*') {
        throw "Inno Setup signature check failed for $File."
    }
}
Assert-InnoPublisher $package
$compiler = Join-Path $path 'ISCC.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $options = @('/PORTABLE=1','/CURRENTUSER','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOICONS','/SP-',"/DIR=`"$path`"")
    $process = Start-Process -FilePath $package -ArgumentList $options -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode) { throw "Inno Setup bootstrap failed ($($process.ExitCode))." }
}
Assert-InnoPublisher $compiler
if ((Get-FileHash -LiteralPath $compiler).Hash -ne 'e0f9f1dc32032650c6629f6dee41eb6d20ba140e4e3c07c25d8a24f9ba781644' -or
    (& $compiler --version) -ne '7.1.1') { throw 'Unexpected compiler version.' }
Write-Host "Verified portable Inno Setup compiler at $compiler"
