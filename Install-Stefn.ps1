[CmdletBinding()]
param([switch]$Cuda, [switch]$WithCoach)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or [Environment]::GetEnvironmentVariable('PROCESSOR_ARCHITECTURE') -notin 'AMD64','x86' -or ![Environment]::Is64BitOperatingSystem) {
    throw 'Stefn requires Windows x64.'
}
$source = Join-Path $PSScriptRoot 'source'
$runtime = Join-Path $PSScriptRoot 'runtime'
$python = Join-Path $runtime 'python/python.exe'
if (!(Test-Path (Join-Path $PSScriptRoot 'ReadAloudStudio.exe'))) { throw 'Extract the complete Stefn update ZIP before running setup.' }
[void](New-Item -Type Directory -Force -Path $runtime)
$lock = [IO.File]::Open((Join-Path $runtime 'setup.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    if (!(Test-Path -LiteralPath $python)) {
        $name = 'cpython-3.11.18+20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz'
        $hash = 'ae1f5a86e700982f23eefec97fd71622a5719b5b7b952c0a43bad94c63a47825'
        $url = 'https://github.com/astral-sh/python-build-standalone/releases/download/20261124/' + $name.Replace('+','%2B')
        $stage = Join-Path $runtime 'setup-3.11.18'
        [void](New-Item -Type Directory -Force -Path $stage)
        $archive = Join-Path $stage $name
        if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $hash) {
            Write-Host 'Downloading standalone Python 3.11 (x64)...'
            & curl.exe --fail --location --retry 3 --output ($archive + '.part') $url
            if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath ($archive + '.part')).Hash -ne $hash) { throw 'Python download or SHA-256 verification failed.' }
            Move-Item -LiteralPath ($archive + '.part') -Destination $archive -Force
        }
        & tar.exe -xf $archive -C $stage
        if ($LASTEXITCODE -ne 0) { throw 'Python extraction failed.' }
        $destination = Join-Path $runtime 'python'
        if (Test-Path -LiteralPath $destination) { throw "Incomplete Python directory: $destination. Move it aside, then retry." }
        Move-Item -LiteralPath (Join-Path $stage 'python') -Destination $destination
        Remove-Item -LiteralPath $archive
    }
    $variant = if ($Cuda) { 'cu128' } else { 'cpu' }
    & $python -I -B -X utf8 (Join-Path $source 'install_runtime.py') $variant
    if ($LASTEXITCODE -ne 0) { throw 'Python runtime setup failed. See the preceding error and rerun setup.' }
    & (Join-Path $source 'Fetch-Models.ps1') -Group core
    if ($WithCoach) { & (Join-Path $source 'Fetch-Models.ps1') -Group coach }
    Write-Host 'Setup complete. Open ReadAloudStudio.exe to start Stefn.'
} finally { $lock.Dispose() }
