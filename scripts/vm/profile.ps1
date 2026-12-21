<#
.SYNOPSIS
  Dot-sourced by start.ps1 and vm.ps1: a clone's own profile (APPDATA and LOCALAPPDATA under <clone>\profile),
  seeded once from the real %APPDATA%\Pollux, so a clone never writes the settings, workspaces or logs of an
  installed Pollux.
#>
function Initialize-CloneProfile([string]$Dir) {
    $profileDir = Join-Path $Dir 'profile'
    $result = [pscustomobject]@{
        Dir        = $profileDir
        Roaming    = Join-Path $profileDir 'Roaming'
        Local      = Join-Path $profileDir 'Local'
        SeededFrom = $null
    }
    if (-not (Test-Path $result.Roaming)) {
        New-Item -ItemType Directory -Force $result.Roaming, $result.Local | Out-Null
        $real = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'Pollux'
        if (Test-Path $real) { Copy-Item $real $result.Roaming -Recurse; $result.SeededFrom = $real }
    }
    $result
}
