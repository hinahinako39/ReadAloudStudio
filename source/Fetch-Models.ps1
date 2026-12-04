param([ValidateSet('core','phones','asr','voices','cori','northern','coach','coach-legacy','all')][string]$Group = 'core')
$ErrorActionPreference = 'Stop'
$base = Join-Path (Split-Path $PSScriptRoot) 'engine/models/hub'
$manifest = Get-Content -Raw (Join-Path $PSScriptRoot 'models.json') | ConvertFrom-Json
$coreGroups = @('phones','asr')
$voiceName = switch ($Group) { 'cori' { 'cori' }; 'northern' { 'northern_english_male' } }
$selectedGroups = switch ($Group) {
    'core' { $coreGroups }
    'all'  { $coreGroups + @('voices','coach') }
    'cori' { 'voices' }
    'northern' { 'voices' }
    default { $Group }
}
$fileStep = 0
$fileTotal = 0
foreach ($model in $manifest) {
    if ($model.group -notin $selectedGroups) { continue }
    foreach ($entry in $model.files) {
        if (!$voiceName -or $entry.name.StartsWith("en/en_GB/$voiceName/medium/")) { $fileTotal++ }
    }
}
function Write-ModelProgress($file, [long]$bytes) {
    Write-Host ("STEFN-PROGRESS stage=models step={0} total={1} label={2} bytes={3} of={4}" -f $script:fileStep,$fileTotal,$file.name,$bytes,$file.bytes)
}
function Receive-ModelFile($url, $part, $file) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = (Get-Command curl.exe -CommandType Application | Select-Object -First 1).Source
    $info.Arguments = '--fail --silent --show-error --location --retry 3 --connect-timeout 15 --output "' + $part + '" "' + $url + '"'
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($info)
    try {
        $errorText = $process.StandardError.ReadToEndAsync()
        while (!$process.WaitForExit(500)) {
            $downloaded = Get-Item -LiteralPath $part -ErrorAction SilentlyContinue
            if ($downloaded) { Write-ModelProgress $file $downloaded.Length }
        }
        if ($process.ExitCode -ne 0) { throw ("Download failed: {0} {1}" -f $url,$errorText.Result.Trim()) }
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}
function Install-Model($m) {
    $cache = Join-Path $base ('models--' + $m.id.Replace('/','--'))
    $snapshot = Join-Path $cache ('snapshots/' + $m.revision)
    [void](New-Item -Type Directory -Path $snapshot -Force)
    foreach ($file in $m.files) {
        if ($voiceName -and !$file.name.StartsWith("en/en_GB/$voiceName/medium/")) { continue }
        $script:fileStep++
        $dest = Join-Path $snapshot $file.name
        # Windows PowerShell 5.1 needs an extended path for deep voice snapshots.
        if ($env:OS -eq 'Windows_NT' -and ($dest.Length + 5) -ge 260) {
            $dest = [IO.Path]::GetFullPath($dest)
            $dest = if ($dest.StartsWith('\\')) { '\\?\UNC\' + $dest.Substring(2) } else { '\\?\' + $dest }
        }
        [void](New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force)
        if (Test-Path -LiteralPath $dest) {
            $ok = (Get-Item -LiteralPath $dest).Length -eq $file.bytes
            if ($ok -and $file.sha256) { $ok = (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash -eq $file.sha256 }
            if ($ok) { Write-ModelProgress $file $file.bytes; continue }
        }
        $url = 'https://huggingface.co/' + $m.id + '/resolve/' + $m.revision + '/' + $file.name
        $part = $dest + '.part'
        Write-Host ('Downloading ' + $m.id + '/' + $file.name)
        Write-ModelProgress $file 0
        Receive-ModelFile $url $part $file
        if ((Get-Item -LiteralPath $part).Length -ne $file.bytes) { throw "Incomplete: $url" }
        if ($file.sha256 -and (Get-FileHash -Algorithm SHA256 -LiteralPath $part).Hash -ne $file.sha256) { throw "Checksum failed: $url" }
        Move-Item -Force -LiteralPath $part -Destination $dest
        Write-ModelProgress $file $file.bytes
    }
    [void](New-Item -Type Directory -Force -Path (Join-Path $cache 'refs'))
    $mainRef = Join-Path $cache 'refs/main'
    if ($m.group -eq 'voices') {
        $names = if ($voiceName) { $voiceName } else { 'cori','northern_english_male' }
        foreach ($name in $names) {
            [IO.File]::WriteAllText((Join-Path $cache "refs/$name"), $m.revision)
        }
    }
    if (!$voiceName -or !(Test-Path -LiteralPath $mainRef)) {
        [IO.File]::WriteAllText($mainRef, $m.revision)
    }
    if ($m.group -eq 'coach') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses/Notice.txt') -Destination $snapshot -Force
    }
}

foreach ($m in $manifest) {
    if ($m.group -notin $selectedGroups) { continue }
    if ($m.group -ne 'voices') { Install-Model $m; continue }
    # Desktop requests and manual installers share the .part files and revision pointers.
    $voiceCache = Join-Path $base ('models--' + $m.id.Replace('/','--'))
    [void](New-Item -ItemType Directory -Force -Path $voiceCache)
    $lock = [IO.File]::Open((Join-Path $voiceCache 'install.lock'), 'OpenOrCreate', 'Write', 'None')
    try { Install-Model $m } finally { $lock.Dispose() }
}

if ('coach' -in $selectedGroups) {
    $runner = Join-Path (Split-Path $PSScriptRoot) 'runtime/llama'
    $archive = 'llama-b7700-bin-win-cpu-x64.zip'
    $hash = '33be28730fb2d6e16782870c6411b055b52fb4ffb025a28b52f0e74a0d714851'
    $url = "https://github.com/ggml-org/llama.cpp/releases/download/b7700/$archive"
    $cacheDir = Join-Path ([IO.Path]::GetTempPath()) 'ReadAloudStudio-models'
    [void](New-Item -Type Directory -Force -Path $cacheDir,$runner)
    $zip = Join-Path $cacheDir $archive
    if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip).Hash -ne $hash) {
        & curl.exe --fail --silent --show-error --location --retry 3 --output ($zip+'.part') $url
        if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath ($zip+'.part')).Hash -ne $hash) { throw "Runner download or checksum failed." }
        Move-Item -LiteralPath ($zip+'.part') -Destination $zip -Force
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $bundle = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($entry in $bundle.Entries) {
            if ($entry.Name -match '^(llama-completion\.exe|llama\.dll|ggml[\w-]*\.dll|lib(curl-x64|omp140\.x86_64)\.dll)$') {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $runner $entry.Name),$true)
            }
        }
    } finally { $bundle.Dispose() }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses/llama-LICENSE.txt') -Destination $runner -Force
}
