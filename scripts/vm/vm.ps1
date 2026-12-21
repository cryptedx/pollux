<#
.SYNOPSIS
  VM side of scripts/vm.sh: builds, tests, configures and removes throwaway Pollux clones under -Root. Runs over
  ssh, outside the desktop session (session.ps1 covers what needs the desktop).
.DESCRIPTION
  Layout: <Root>\<slug> is one clone (or an unpacked release), its app in <Root>\<slug>\artifacts\win-arm64;
  <Root>\current.txt names the slug the other commands use by default; <Root>\.tools holds these scripts.
  Only processes whose executable lies under <Root> are ever stopped.
  -Action set changes one setting in the clone's own settings.json: -Key is a dotted path (snap.folder), -Value
  base64 of UTF-8 text, NUL-terminated, so quotes and backslashes survive ssh.
#>
param(
    [Parameter(Mandatory)] [ValidateSet('build', 'release', 'test', 'stop', 'status', 'clean', 'set')] [string]$Action,
    [Parameter(Mandatory)] [string]$Root,
    [string]$Slug,
    [string]$Bundle,
    [string]$Ref,
    [string]$Tag,
    [string]$Repo = 'cryptedx/pollux',
    [string[]]$Project,
    [switch]$All,
    [string]$Key,
    [string]$Value
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# Build servers left running would keep files in the clone locked, so clean could not delete it.
# Environment, not -nodeReuse:false on the command line: dotnet test hands unknown arguments to the test app.
$env:MSBUILDDISABLENODEREUSE = '1'
$env:UseSharedCompilation = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
# UTF-8 instead of the OEM code page: dotnet's localized messages reach the build log and the Mac intact.
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false

$currentFile = Join-Path $Root 'current.txt'
. (Join-Path $PSScriptRoot 'profile.ps1')

function Resolve-Slug {
    if ($Slug) { return $Slug }
    if (Test-Path $currentFile) { return (Get-Content $currentFile -Raw).Trim() }
    throw "No clone yet. Run: scripts/vm.sh install <ref>"
}

function Get-CloneProcesses([string]$Dir) {
    $prefix = (Join-Path $Dir '').ToLowerInvariant()
    Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.ToLowerInvariant().StartsWith($prefix) }
}

function Stop-Clone([string]$Dir) {
    $procs = @(Get-CloneProcesses $Dir)
    foreach ($p in $procs) {
        Write-Host "Stopping $($p.ProcessName) (pid $($p.Id)) $($p.Path)"
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    }
    if ($procs) {
        # Stop-Process returns before the process is gone; clean would then hit its still-locked DLLs.
        $procs | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 800
    }
}

# The few lines of a failed step's log that explain it: the distinct C# and analyzer errors first, then the first
# XAML compiler error (after a C# error the XAML compiler fails too, and its WMC errors only echo that one).
# Without either: the distinct other errors (NuGet, MSBuild, SDK), else the log's tail.
function Write-Failure([string]$Log, [string]$Dir) {
    $clone = '(?i)' + [regex]::Escape((Join-Path $Dir ''))
    # Paths relative to the clone; no MSBuild " [project.csproj::TargetFramework=...]" suffix, so repeats collapse.
    $lines = @(Get-Content $Log -Encoding UTF8 | ForEach-Object { ($_ -replace $clone, '' -replace '\s+\[[^\[\]]+\]\s*$', '').Trim() })
    $code = @($lines | Where-Object { $_ -match ': error (CS|CA)\d+' } | Select-Object -Unique)
    $xaml = @($lines | Where-Object { $_ -match 'error WMC\d+' } | Select-Object -First 1)
    $other = @($lines | Where-Object { $_ -match ': error [A-Z]+\d+' } | Select-Object -Unique)
    if ($code -or $xaml) { @($code | Select-Object -First 10) + $xaml | Write-Host }
    elseif ($other) { $other | Select-Object -First 10 | Write-Host }
    else { Get-Content $Log -Encoding UTF8 -Tail 20 | Write-Host }
    if ($code.Count -gt 10) { Write-Host "... and $($code.Count - 10) more C# errors" }
}

function Invoke-Logged([string]$Log, [scriptblock]$Block) {
    # Windows PowerShell turns redirected native stderr into error records; with 'Stop' the first one would throw.
    $ErrorActionPreference = 'Continue'
    # Appended as UTF-8 lines (PowerShell 5's >> writes UTF-16), so grep and Select-String find "error CS".
    & $Block *>&1 | ForEach-Object { "$_" } | Add-Content -Path $Log -Encoding UTF8
    if ($LASTEXITCODE -ne 0) {
        $exit = $LASTEXITCODE
        Write-Failure $Log (Get-Location).Path
        throw "failed (exit $exit), full log: $Log"
    }
}

# settings.json is JSONC; ConvertFrom-Json in PowerShell 5 takes neither comments nor trailing commas.
function ConvertFrom-Jsonc([string]$Text) {
    $out = New-Object Text.StringBuilder
    $inString = $false
    $comma = $false # held back until the next token shows it is not a trailing one
    for ($i = 0; $i -lt $Text.Length; $i++) {
        $c = $Text[$i]
        $next = if ($i + 1 -lt $Text.Length) { $Text[$i + 1] } else { [char]0 }
        if ($inString) {
            [void]$out.Append($c)
            if ($c -eq [char]'\') { [void]$out.Append($next); $i++ } elseif ($c -eq [char]'"') { $inString = $false }
        } elseif ($c -eq [char]'/' -and $next -eq [char]'/') {
            $end = $Text.IndexOf("`n", $i)
            $i = if ($end -lt 0) { $Text.Length } else { $end - 1 }
        } elseif ($c -eq [char]'/' -and $next -eq [char]'*') {
            $end = $Text.IndexOf('*/', $i + 2)
            $i = if ($end -lt 0) { $Text.Length } else { $end + 1 }
        } elseif ([char]::IsWhiteSpace($c)) {
            [void]$out.Append($c)
        } elseif ($c -eq [char]',') {
            $comma = $true
        } else {
            if ($comma -and $c -ne [char]'}' -and $c -ne [char]']') { [void]$out.Append(',') }
            $comma = $false
            [void]$out.Append($c)
            if ($c -eq [char]'"') { $inString = $true }
        }
    }
    ConvertFrom-Json $out.ToString()
}

function Get-JsonType($Value) {
    if ($null -eq $Value) { 'null' }
    elseif ($Value -is [bool]) { 'boolean' }
    elseif ($Value -is [string]) { 'string' }
    elseif ($Value -is [array]) { 'array' }
    elseif ($Value -is [System.Management.Automation.PSCustomObject]) { 'object' }
    else { 'number' }
}

# Sets one dotted key in a settings file. The value is a JSON literal (true, 30, "text", [...], {...}); text that is
# not JSON is taken as a string, so a Windows path needs no JSON quoting.
function Set-JsonSetting([string]$File, [string]$Key, [string]$Literal) {
    $root = if (Test-Path $File) { ConvertFrom-Jsonc ([IO.File]::ReadAllText($File)) } else { [pscustomobject]@{} }
    try {
        $value = (ConvertFrom-Json ('{"v":' + $Literal + '}')).v
    } catch {
        if ($Literal -match '^\s*[\[{"]') { throw "not valid JSON: $Literal" }
        $value = $Literal
    }
    $parts = $Key.Split('.')
    $node = $root
    for ($i = 0; $i -lt $parts.Count - 1; $i++) {
        $name = $parts[$i]
        $prop = $node.PSObject.Properties[$name]
        if (-not $prop) { $node | Add-Member -NotePropertyName $name -NotePropertyValue ([pscustomobject]@{}); $prop = $node.PSObject.Properties[$name] }
        if ((Get-JsonType $prop.Value) -ne 'object') { throw "$name in $Key is not an object in $File" }
        $node = $prop.Value
    }
    $prop = $node.PSObject.Properties[$parts[-1]]
    if ($prop) {
        $old = ConvertTo-Json -InputObject $prop.Value -Compress -Depth 100
        if ((Get-JsonType $prop.Value) -ne (Get-JsonType $value)) { Write-Host "note: $Key was a $(Get-JsonType $prop.Value), now a $(Get-JsonType $value)" }
        $prop.Value = $value
    } else {
        $old = '(not set)'
        Write-Host "note: $Key was not in settings.json; Pollux ignores keys it does not know, so check the spelling"
        $node | Add-Member -NotePropertyName $parts[-1] -NotePropertyValue $value
    }
    # Without this, PowerShell 5 may write arrays as {"value":[...],"Count":n}.
    Remove-TypeData System.Array -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force (Split-Path $File) | Out-Null
    # UTF-8 without BOM, written aside and moved over: a running Pollux reloads the file when it changes.
    [IO.File]::WriteAllText("$File.new", (ConvertTo-Json -InputObject $root -Depth 100) + "`r`n")
    Move-Item -Force "$File.new" $File
    Write-Host "${Key}: $old -> $(ConvertTo-Json -InputObject $value -Compress -Depth 100)"
}

New-Item -ItemType Directory -Force $Root | Out-Null

switch ($Action) {
    'build' {
        $dir = Join-Path $Root $Slug
        $log = Join-Path $Root "$Slug.build.log"
        [IO.File]::WriteAllText($log, "build $Ref $(Get-Date -Format s)`r`n")
        Stop-Clone $dir
        New-Item -ItemType Directory -Force $dir | Out-Null
        Push-Location $dir
        try {
            if (-not (Test-Path .git)) { Invoke-Logged $log { git init --quiet } }
            # The ref is named explicitly: git clone would skip refs/remotes/* in a bundle.
            Invoke-Logged $log { git fetch --quiet --force $Bundle $Ref }
            Invoke-Logged $log { git -c advice.detachedHead=false checkout --quiet --force --detach FETCH_HEAD }
            $sha = (git rev-parse --short HEAD).Trim()
            Write-Host "Checked out $Ref ($sha) in $dir; publishing ARM64 Release (log: $log)..."
            $sw = [Diagnostics.Stopwatch]::StartNew()
            # Same command as release.yml; the RID follows from Platform.
            Invoke-Logged $log { dotnet publish src\Pollux.App -c Release -p:Platform=ARM64 -o artifacts\win-arm64 }
            Write-Host ("Built {0} in {1:n0} s: {2}" -f $sha, $sw.Elapsed.TotalSeconds, (Join-Path $dir 'artifacts\win-arm64\Pollux.exe'))
        } finally {
            Pop-Location
            Remove-Item $Bundle -ErrorAction SilentlyContinue
        }
        Set-Content $currentFile $Slug
    }
    'release' {
        $dir = Join-Path $Root $Slug
        $out = Join-Path $dir 'artifacts\win-arm64'
        Stop-Clone $dir
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
        New-Item -ItemType Directory -Force $out | Out-Null
        $zip = Join-Path $dir 'Pollux-win-arm64.zip'
        $sums = Join-Path $dir 'SHA256SUMS'
        $base = "https://github.com/$Repo/releases/download/$Tag"
        Write-Host "Downloading $base/Pollux-win-arm64.zip ..."
        # curl.exe: Invoke-WebRequest takes minutes for the same file.
        curl.exe -fsSL -o $zip "$base/Pollux-win-arm64.zip"
        if ($LASTEXITCODE -ne 0) { throw "download failed (curl exit $LASTEXITCODE)" }
        curl.exe -fsSL -o $sums "$base/SHA256SUMS"
        if ($LASTEXITCODE -ne 0) { throw "SHA256SUMS download failed (curl exit $LASTEXITCODE)" }
        $expected = (Get-Content $sums | Where-Object { $_ -match '\sPollux-win-arm64\.zip$' } | ForEach-Object { ($_ -split '\s+')[0] }) | Select-Object -First 1
        $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
        if (-not $expected -or $actual -ne $expected.ToUpperInvariant()) { throw "SHA256 mismatch: expected $expected, got $actual" }
        Write-Host "SHA256 ok ($actual)"
        Expand-Archive $zip -DestinationPath $out -Force
        Set-Content $currentFile $Slug
        Write-Host "Unpacked $Tag to $out"
    }
    'test' {
        $dir = Join-Path $Root (Resolve-Slug)
        if (-not (Test-Path (Join-Path $dir '.git'))) { throw "$dir is not a source clone (release builds have no tests)" }
        # Comes in as one comma-separated string over ssh.
        $Project = @($Project | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
        if (-not $Project) { $Project = 'tests\Pollux.Core.Tests', 'tests\Pollux.Copilot.Tests' }
        if (-not (Get-Command node -ErrorAction SilentlyContinue)) { Write-Warning 'node is not on PATH: the fake-CLI Copilot tests will be inconclusive. Run: scripts/vm.sh setup' }
        Push-Location $dir
        $failed = 0
        try {
            foreach ($p in $Project) {
                Write-Host "== dotnet test --project $p"
                dotnet test --project $p -c Release
                if ($LASTEXITCODE -ne 0) { $failed++ }
            }
        } finally { Pop-Location }
        if ($failed) { exit 1 }
    }
    'stop' {
        Stop-Clone (Join-Path $Root (Resolve-Slug))
    }
    'set' {
        $dir = Join-Path $Root (Resolve-Slug)
        if (-not (Test-Path (Join-Path $dir 'artifacts'))) { throw "$dir has no build. Run: scripts/vm.sh install <ref>" }
        # The same profile run uses, seeded now if the clone never ran, so the setting is there at its first start.
        $own = Initialize-CloneProfile $dir
        if ($own.SeededFrom) { Write-Host "Seeded the clone's profile from $($own.SeededFrom)" }
        $file = Join-Path $own.Roaming 'Pollux\settings.json'
        Set-JsonSetting $file $Key ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Value)).Split([char]0)[0])
        if (Get-CloneProcesses $dir | Where-Object ProcessName -eq 'Pollux') { Write-Host 'The running Pollux reloads settings.json by itself.' }
    }
    'status' {
        $current = if (Test-Path $currentFile) { (Get-Content $currentFile -Raw).Trim() } else { '' }
        Get-ChildItem $Root -Directory | Where-Object Name -ne '.tools' | ForEach-Object {
            $sha = if (Test-Path (Join-Path $_.FullName '.git')) { (git -C $_.FullName rev-parse --short HEAD 2>$null) } else { 'release' }
            $mark = if ($_.Name -eq $current) { '*' } else { ' ' }
            $running = @(Get-CloneProcesses $_.FullName | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ' '
            '{0} {1,-28} {2,-9} {3}' -f $mark, $_.Name, $sha, $running
        }
        $others = Get-Process Pollux -ErrorAction SilentlyContinue | Where-Object { $_.Path -and -not $_.Path.ToLowerInvariant().StartsWith((Join-Path $Root '').ToLowerInvariant()) }
        foreach ($p in $others) { "  (not ours) Pollux pid $($p.Id) $($p.Path)" }
    }
    'clean' {
        $targets = if ($All) { Get-ChildItem $Root -Directory | Where-Object Name -ne '.tools' } else { Get-Item (Join-Path $Root (Resolve-Slug)) -ErrorAction SilentlyContinue }
        foreach ($t in @($targets)) {
            if (-not $t) { continue }
            Stop-Clone $t.FullName
            Write-Host "Removing $($t.FullName)"
            Remove-Item $t.FullName -Recurse -Force
            Remove-Item (Join-Path $Root "$($t.Name).build.log") -ErrorAction SilentlyContinue
            if ((Test-Path $currentFile) -and (Get-Content $currentFile -Raw).Trim() -eq $t.Name) { Remove-Item $currentFile }
        }
    }
}
