# Uninstalls WinOp MCP (autostart entry, scheduled task, firewall rules, uiAccess certificate, and installed files).
# Elevation is required only when removing administrator-level items (scheduled task, firewall rules, certificate, or %ProgramFiles%\WinOp).
# Removes firewall rules matching our rule name or executables under %LOCALAPPDATA%\winop-mcp\WinOp\ and %ProgramFiles%\WinOp\ (including auto-created prompt rules).
# Keeps token.txt and logs by default; pass -Purge to remove the entire %LOCALAPPDATA%\winop-mcp directory.
# -Reinstall is internal (called by install.ps1 to clean up prior registrations without removing WinOp\ or printing a leftover report).
param([switch]$Purge, [switch]$Reinstall, [switch]$KeepProgramFiles)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\winop-mcp"
$appDir = "$root\WinOp"
$pf = "$env:ProgramFiles\WinOp"
$ruleName = 'WinOp MCP (WSL)'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'WinOp MCP'
$taskName = 'WinOp MCP (admin)'
$statePath = "$root\install-state.json"
$logDir = "$root\log"
# %LOCALAPPDATA%\winop-mcp is writable by any normal-privilege process, and this script may run elevated.
# A junction there must not redirect an elevated write or delete elsewhere
function Test-Link($p) { (Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) }
foreach ($d in $root, $appDir, $logDir) { if (Test-Link $d) { throw "$d is a link (junction or symlink); refusing to use it" } }
# Deletes a folder without following links inside it: a link (junction, symlink) is removed itself, never its target. A link given as the folder is removed alone
function Remove-Tree($p) {
    if (-not (Test-Path -LiteralPath $p)) { return }
    $i = Get-Item -LiteralPath $p -Force
    if ($i.Attributes -band [IO.FileAttributes]::ReparsePoint) { if ($i.PSIsContainer) { [IO.Directory]::Delete($p) } else { [IO.File]::Delete($p) }; return }
    foreach ($c in @(Get-ChildItem -LiteralPath $p -Force)) {
        if ($c.PSIsContainer -or ($c.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Remove-Tree $c.FullName }
        else { $c.Attributes = 'Normal'; [IO.File]::Delete($c.FullName) }
    }
    [IO.Directory]::Delete($p)
}
New-Item -ItemType Directory -Force $logDir | Out-Null
function Log($s) { [IO.File]::AppendAllText("$logDir\install.log", "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') [uninstall] $s`n"); Write-Host $s }
# Only the WinOp we placed (other WinOp.exe instances outside our install folders are left alone). Includes processes whose path cannot be read (another elevated process); if they cannot be stopped, it is a failure
function OurProcs { foreach ($p in @(Get-Process -Name WinOp, WinOpUiAccess -ErrorAction SilentlyContinue)) { $f = try { $p.MainModule.FileName } catch { $null }; if (-not $f -or $f.StartsWith("$appDir\", 'OrdinalIgnoreCase') -or $f.StartsWith("$pf\", 'OrdinalIgnoreCase')) { $p } } }
function OurRules {
    $byPath = Get-NetFirewallApplicationFilter | Where-Object { $_.Program -and ($_.Program.StartsWith("$appDir\", 'OrdinalIgnoreCase') -or $_.Program.StartsWith("$pf\", 'OrdinalIgnoreCase')) } | Get-NetFirewallRule
    @(Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue) + @($byPath) | Sort-Object Name -Unique
}
# By the exact subject sign-uiaccess.sh gives, never by a thumbprint read from install-state.json (any normal-privilege process can rewrite that file)
function OurCerts { @(Get-ChildItem Cert:\LocalMachine\Root | Where-Object Subject -eq 'CN=WinOp MCP uiAccess (local)') }
try {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $state = if (Test-Path -LiteralPath $statePath) { try { Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json } catch { $null } } else { $null }
    Log "start reinstall=$Reinstall purge=$Purge admin=$isAdmin state=$(if ($state) { $state.mode } else { 'none' })"

    $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    $rules = @(OurRules)
    $certs = OurCerts
    $hasPf = Test-Path -LiteralPath $pf
    $adminItems = @(if ($task) { "task:$taskName" }; if ($certs) { 'cert' }; if ($hasPf) { "dir:$pf" })
    $skipRules = $false
    if (-not $isAdmin) {
        if ($adminItems) { throw "needs an elevated PowerShell to remove: $($adminItems -join ',')" }
        if ($rules) { if ($Reinstall) { $skipRules = $true; Log 'not elevated: keeping firewall rules' } else { throw "needs an elevated PowerShell to remove: firewall rules ($(($rules).DisplayName -join ','))" } }
    }

    # 1. Stop (task -> process). Deleting Program Files before the process ends leaves the folder behind
    if ($task) { Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue; Unregister-ScheduledTask -TaskName $taskName -Confirm:$false; Log 'task removed' }
    # A process that exits on its own meanwhile is not a failure; one that is still running is
    foreach ($p in @(OurProcs)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; Log "stopped pid=$($p.Id)" } catch { if (Get-Process -Id $p.Id -ErrorAction SilentlyContinue) { throw } } }
    foreach ($p in @(OurProcs)) { Wait-Process -Id $p.Id -Timeout 30 -ErrorAction SilentlyContinue }
    # 2. Autostart, rules, certificate
    if (Get-ItemProperty -Path $runKey -Name $runName -ErrorAction SilentlyContinue) { Remove-ItemProperty -Path $runKey -Name $runName; Log 'run value removed' }
    if (-not $skipRules -and $rules) { $rules | Remove-NetFirewallRule; Log "firewall rules removed: $($rules.Count)" }
    foreach ($c in $certs) { Remove-Item -LiteralPath "Cert:\LocalMachine\Root\$($c.Thumbprint)"; Log "cert removed: $($c.Thumbprint)" }
    if (-not $KeepProgramFiles) { for ($i = 0; $i -lt 10 -and (Test-Path -LiteralPath $pf); $i++) { try { Remove-Tree $pf } catch { Start-Sleep 1 } } }
    if ($Reinstall) { Log 'reinstall cleanup done'; return }

    # 3. Placed files and state
    # The whole WinOp\ folder (exe, scripts, wsl\), this script included: PowerShell has already read it. It fails while a shell sits in it (reported below)
    Remove-Item -LiteralPath $statePath -ErrorAction SilentlyContinue
    try { Remove-Tree $appDir } catch { Log "WinOp folder not removed: $($_.Exception.Message)" }
    try { Remove-Tree "$root\stage" } catch { Log "stage not removed: $($_.Exception.Message)" }
    if ($Purge) { Log 'purge: removing the whole folder including token and logs'; Remove-Tree $root }

    # 4. Check for leftovers
    $left = @(
        if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) { "task:$taskName" }
        if (Get-ItemProperty -Path $runKey -Name $runName -ErrorAction SilentlyContinue) { "run:$runName" }
        foreach ($r in @(OurRules)) { "rule:$($r.DisplayName)" }
        foreach ($c in (OurCerts)) { "cert:$($c.Thumbprint)" }
        if (Test-Path -LiteralPath $pf) { "dir:$pf" }
        if (Test-Path -LiteralPath $appDir) { "dir:$appDir" }
        foreach ($p in @(OurProcs)) { "process:$($p.Id)" }
    )
    $msg = "leftovers=$($left.Count) $($left -join ',')"
    if ($Purge) { Write-Host $msg } else { Log $msg }
    if ($left) { exit 1 }
} catch { if (Test-Path -LiteralPath $logDir) { Log "error: $($_.Exception.Message)" } else { Write-Host "error: $($_.Exception.Message)" }; throw }
