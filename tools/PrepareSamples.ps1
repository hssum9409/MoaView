param([switch]$Large)
. "$PSScriptRoot\Environment.ps1"
$python = Join-Path $RepoRoot '.tools\python\Scripts\python.exe'
if (!(Test-Path -LiteralPath $python)) { throw 'Run BuildNative.ps1 first using Python 3.12 x64.' }
if (!(Get-Command ffmpeg.exe -ErrorAction SilentlyContinue)) { throw 'FFmpeg with libaom, x264 and x265 is required for test inputs.' }
& $python -m pip --isolated install --disable-pip-version-check --no-cache-dir --only-binary=:all: --require-hashes -r "$PSScriptRoot\sample-requirements.txt"
if ($LASTEXITCODE) { throw 'Fixture dependency installation failed.' }
$options = @()
if ($Large) { $options += '--large' }
& $python "$PSScriptRoot\fixtures.py" @options
if ($LASTEXITCODE) { throw 'Sample generation failed.' }
& $python "$PSScriptRoot\music_samples.py"
if ($LASTEXITCODE) { throw 'Audio sample generation failed.' }
& $python "$PSScriptRoot\frame_samples.py"
if ($LASTEXITCODE) { throw 'Video frame sample generation failed.' }
& $python "$PSScriptRoot\raw_samples.py"
if ($LASTEXITCODE) { throw 'Camera RAW sample generation failed.' }
