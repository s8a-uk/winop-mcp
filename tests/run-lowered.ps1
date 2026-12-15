# CI only: runs a command with normal privileges (Medium) from the elevated runner, through tests\Lowered.cs. Prints its output afterwards
# and exits with its exit code; with -NoWait, starts it and returns (its output goes to -Log).
# usage: powershell -NoProfile -ExecutionPolicy Bypass -File run-lowered.ps1 -Command "<command line>" [-Log <file>] [-NoWait]
param([Parameter(Mandatory)][string]$Command, [string]$Log = "$env:TEMP\run-lowered-$PID.log", [switch]$NoWait)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'Lowered.cs')
$r = [Lowered]::Run($Command, $Log, -not $NoWait)
if ($NoWait) { Write-Host "started pid=$r (log: $Log)"; exit 0 }
Get-Content -LiteralPath $Log -Encoding UTF8 | Write-Host
exit $r
