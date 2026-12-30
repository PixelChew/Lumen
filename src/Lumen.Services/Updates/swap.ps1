# Swaps the running Lumen for a new version. Lumen starts this just before it closes.
# If the new version does not open and stay open, the old one is put back and opened.
param([int]$LumenId, [string]$App, [string]$Ready, [string]$Work, [string]$Commit, [int]$Wait = 120)
$ErrorActionPreference = 'Stop'
$previous = Join-Path $Work 'previous'
$broken = Join-Path $Work 'broken'
$healthy = Join-Path $Work 'healthy.txt'

function Write-Note($text) {
    try { "$(Get-Date -Format s) $text" | Add-Content -LiteralPath (Join-Path $Work 'swap.log') -Encoding UTF8 } catch { }
}

# A virus scanner can hold a file for a moment, so a move is tried for up to 30 seconds.
function Move-Folder($from, $to) {
    for ($i = 1; ; $i++) {
        try { [IO.Directory]::Move($from, $to); return }
        catch { if ($i -ge 60) { throw }; Start-Sleep -Milliseconds 500 }
    }
}

function Remove-Folder($path) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}

function Open-Lumen {
    $options = @{ FilePath = (Join-Path $App 'Lumen.exe'); WorkingDirectory = $App; PassThru = $true }
    if ($env:LUMEN_ARGUMENTS) { $options.ArgumentList = $env:LUMEN_ARGUMENTS }
    Start-Process @options
}

$new = $null
$moved = $false
$old = Get-Process -Id $LumenId -ErrorAction SilentlyContinue
Set-Content -LiteralPath (Join-Path $Work 'swap-started.txt') -Value 'ok'
try {
    Write-Note "Installing $Commit"
    if ($old -and -not $old.WaitForExit(30000)) { $old.Kill(); $old.WaitForExit() }
    Remove-Folder $previous
    Remove-Folder $broken
    if (Test-Path -LiteralPath $healthy) { Remove-Item -LiteralPath $healthy -Force }
    Move-Folder $App $previous
    $moved = $true
    Move-Folder $Ready $App

    $env:LUMEN_HEALTHY_FILE = $healthy
    $new = Open-Lumen
    $until = (Get-Date).AddSeconds($Wait)
    while (-not (Test-Path -LiteralPath $healthy)) {
        if ($new.HasExited) { throw 'It closed by itself' }
        if ((Get-Date) -gt $until) { throw 'It did not open in time' }
        Start-Sleep -Milliseconds 500
    }
    Write-Note 'Installed'
}
catch {
    Write-Note "Going back: $_"
    $env:LUMEN_HEALTHY_FILE = $null
    try {
        if ($new -and -not $new.HasExited) { $new.Kill(); $new.WaitForExit() }
        # Only go back if the old version was moved away.
        if ($moved) {
            if (Test-Path -LiteralPath $App) { Move-Folder $App $broken }
            Move-Folder $previous $App
        }
        # A new version that was never opened may be tried again.
        if ($new) { Set-Content -LiteralPath (Join-Path $Work 'swapped-back.txt') -Value $Commit }
    }
    catch { Write-Note "Could not go back: $_" }
    try { [void](Open-Lumen) } catch { Write-Note "Could not open Lumen: $_" }
}
