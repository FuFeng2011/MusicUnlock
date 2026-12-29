# Music Unlock skill launcher.
# Finds the native CLI released by the single-file app. No Python, network access or fixed user path.
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$SkillArgs)

$ErrorActionPreference = "Stop"
$candidates = New-Object System.Collections.Generic.List[string]
if ($env:MUSICUNLOCK_CLI) { $candidates.Add($env:MUSICUNLOCK_CLI) }

# When run from the companion agent-skill directory, the CLI sits two levels above scripts.
$appFromScript = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$candidates.Add((Join-Path $appFromScript "MusicUnlock.Cli.exe"))

# An installed build records its chosen directory here. This also covers earlier installed copies of the skill.
try {
    $installDir = (Get-ItemProperty -LiteralPath "HKCU:\Software\MusicUnlock" -Name InstallDir -ErrorAction SilentlyContinue).InstallDir
    if ($installDir) { $candidates.Add((Join-Path $installDir "MusicUnlock.Cli.exe")) }
} catch { }
# The single-file GUI extracts its Agent companion here on first use. A pointer keeps copied skill launchers working.
if ($env:LOCALAPPDATA) {
    $pointer = Join-Path $env:LOCALAPPDATA "MusicUnlock\AgentDir.txt"
    if (Test-Path -LiteralPath $pointer -PathType Leaf) {
        $agentDir = (Get-Content -Raw -Encoding UTF8 -LiteralPath $pointer).Trim()
        if ($agentDir) { $candidates.Add((Join-Path $agentDir "MusicUnlock.Cli.exe")) }
    }
    $candidates.Add((Join-Path $env:LOCALAPPDATA "Programs\MusicUnlock\MusicUnlock.Cli.exe"))
}
if ($env:ProgramFiles) { $candidates.Add((Join-Path $env:ProgramFiles "MusicUnlock\MusicUnlock.Cli.exe")) }

$cli = $null
foreach ($candidate in $candidates) {
    if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) { $cli = $candidate; break }
}
if (-not $cli) {
    Write-Error "Music Unlock native CLI not found. Open MusicUnlock-2.0.0.exe and click Copy Agent instruction once, or set MUSICUNLOCK_CLI to MusicUnlock.Cli.exe."
    exit 1
}
& $cli @SkillArgs
exit $LASTEXITCODE