# Run as administrator. The administrator session of the privilege matrix test (one UAC prompt): installs the certificate, Program Files, the administrator task and the administrator receiver,
# and when priv-test-done.flag is placed, cleans up everything it installed. Does not touch the firewall (the three servers are called from the Windows side via 127.0.0.1)
# WinOpUiAccess.exe (uiAccess) is not started here (starting it from an elevated parent would give it an administrator token and change what the uiAccess column means). matrix.sh starts it with normal privileges, and cleanup is done here
# What it installs: one certificate in Cert:\LocalMachine\Root, C:\Program Files\WinOp, and the task WinOp-PrivTest-admin. Only WinOp.exe (47802) and the winforms target (the receiver) run as administrator
# Staged beforehand in %LOCALAPPDATA%\winop-mcp\priv-test by make stage-privilege (after make build build-uia sign-uia): WinOpUiAccess.signed.exe, WinOpUiAccess.cer, WinOp.exe, mcp-call.ps1 and winforms\ (the pinned winforms target)
# Then run scripts/privilege-matrix/matrix.sh (make verify-privilege) with normal privileges
# -Thumbprint: the SHA1 Fingerprint that make sign-uia printed (required; see Import-UiAccessCert)
param([Parameter(Mandatory)][string]$Thumbprint)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\winop-mcp"
$stage = "$root\priv-test"
$logFile = "$root\log\priv-test.log"
$done = "$root\priv-test-done.flag"
$ready = "$root\priv-test-ready.flag"
$pf = "$env:ProgramFiles\WinOp"
$task = 'WinOp-PrivTest-admin'
$targetState = "$stage\target-state.json"
$maxWaitSec = 1200
New-Item -ItemType Directory -Force "$root\log" | Out-Null
function Log($s) { [IO.File]::AppendAllText($logFile, "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') [priv-admin] $s`n") }
# The .cer comes from a folder any normal-privilege process can write, so trust only the thumbprint the user copied from make sign-uia,
# and only a code-signing, non-CA leaf with the subject sign-uiaccess.sh gives. The checked bytes are the ones added (no re-read of the file)
function Import-UiAccessCert([string]$Path, [string]$Thumbprint) {
    $c = New-Object Security.Cryptography.X509Certificates.X509Certificate2 (, [IO.File]::ReadAllBytes($Path))
    $want = ($Thumbprint -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    if ($c.Thumbprint -ne $want) { throw "certificate thumbprint $($c.Thumbprint) is not the given $want" }
    if ($c.Subject -ne 'CN=WinOp MCP uiAccess (local)') { throw "unexpected certificate subject: $($c.Subject)" }
    $bc = @($c.Extensions | Where-Object { $_ -is [Security.Cryptography.X509Certificates.X509BasicConstraintsExtension] })
    if ($bc.Count -ne 1 -or $bc[0].CertificateAuthority) { throw 'the certificate must be a non-CA leaf (basicConstraints CA:FALSE)' }
    $eku = @($c.Extensions | Where-Object { $_ -is [Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension] })
    if ($eku.Count -ne 1 -or @($eku[0].EnhancedKeyUsages).Count -ne 1 -or $eku[0].EnhancedKeyUsages[0].Value -ne '1.3.6.1.5.5.7.3.3') { throw 'the certificate must allow code signing only' }
    $store = New-Object Security.Cryptography.X509Certificates.X509Store 'Root', 'LocalMachine'
    $store.Open('ReadWrite'); try { $store.Add($c) } finally { $store.Close() }
    $c.Thumbprint
}
# Counts only what this session placed in Program Files (the normal-privilege WinOp in %LOCALAPPDATA% is neither counted nor stopped)
function PfProcs { @(Get-Process -Name WinOp, WinOpUiAccess, WinFormsTarget -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq 'WinOpUiAccess' -or ($_.Path -and $_.Path.StartsWith($pf, [StringComparison]::OrdinalIgnoreCase)) }) }

$thumb = $null
$imported = $false
$armed = $false # until the prerequisite check passes, cleanup deletes nothing (leftovers are reported and it stops instead of deleting them)
try {
    if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'not elevated' }
    Log "start user=$env:USERDOMAIN\$env:USERNAME localappdata=$env:LOCALAPPDATA"

    # If anything is left over from a previous session, install nothing and stop (the user decides whether to clean up)
    $stale = @()
    if (Test-Path -LiteralPath $pf) { $stale += "dir:$pf" }
    if (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue) { $stale += "task:$task" }
    if (Get-ChildItem Cert:\LocalMachine\Root | Where-Object Subject -like '*WinOp MCP uiAccess*') { $stale += 'cert' }
    if (PfProcs) { $stale += 'process' }
    if ($stale) { throw "leftovers from an earlier run: $($stale -join ',')" }
    $armed = $true

    Remove-Item -LiteralPath $done, $ready, $targetState -ErrorAction SilentlyContinue
    foreach ($f in 'WinOpUiAccess.signed.exe', 'WinOpUiAccess.cer', 'WinOp.exe', 'winforms\WinFormsTarget.exe') { if (-not (Test-Path -LiteralPath "$stage\$f")) { throw "missing staged file: $stage\$f" } }

    # 1. Certificate: record the thumbprint first (cleanup deletes by this thumbprint)
    $cer = "$stage\WinOpUiAccess.cer"
    $thumb = Import-UiAccessCert $cer $Thumbprint
    Log "cert thumbprint=$thumb"
    $imported = $true
    Log "root has cert: $(Test-Path "Cert:\LocalMachine\Root\$thumb")"

    # 2. Place in Program Files (this is the only place an elevated exe runs from)
    New-Item -ItemType Directory -Force $pf | Out-Null
    Copy-Item -LiteralPath "$stage\WinOpUiAccess.signed.exe" -Destination "$pf\WinOpUiAccess.exe" -Force
    Copy-Item -LiteralPath "$stage\WinOp.exe" -Destination "$pf\WinOp.exe" -Force
    Copy-Item -LiteralPath "$stage\winforms" -Destination "$pf\winforms" -Recurse -Force
    Log "pf files: $((Get-ChildItem $pf).Name -join ',')"
    $sig = Get-AuthenticodeSignature -FilePath "$pf\WinOpUiAccess.exe"
    Log "uiaccess exe signature: status=$($sig.Status) thumbprint=$($sig.SignerCertificate.Thumbprint)"
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ne $thumb) { throw "the exe's signature is not a valid one by the imported certificate (status=$($sig.Status))" }

    # 3. Administrator task (only while logged on; highest privilege). Started after registration
    $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $task -Principal $principal -Settings $settings -Force `
        -Action (New-ScheduledTaskAction -Execute "$pf\WinOp.exe" -Argument '--local-only --port 47802' -WorkingDirectory $pf) | Out-Null
    Log "task registered: $(@(Get-ScheduledTask -TaskName $task).Count)"
    Start-ScheduledTask -TaskName $task
    for ($i = 0; $i -lt 30 -and -not (Get-Process -Name WinOp -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($pf, [StringComparison]::OrdinalIgnoreCase) }); $i++) { Start-Sleep -Milliseconds 500 }
    Log "admin WinOp processes: $(@(Get-Process -Name WinOp -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($pf, [StringComparison]::OrdinalIgnoreCase) }).Count)"

    # Administrator receiver (the winforms target, started directly from this elevated session). The hwnd and typed contents appear in its state file (protocol 1)
    $target = Start-Process "$pf\winforms\WinFormsTarget.exe" -ArgumentList '--state', "`"$targetState`"", '--x', '100', '--y', '100' -PassThru
    $hwnd = $null
    for ($i = 0; $i -lt 30 -and -not $hwnd; $i++) { try { $s = Get-Content -LiteralPath $targetState -Raw | ConvertFrom-Json; if ($s.ready) { $hwnd = $s.hwnd } } catch {}; if (-not $hwnd) { Start-Sleep -Milliseconds 500 } }
    Log "target pid=$($target.Id) hwnd=$(if ($hwnd) { $hwnd } else { 'none' })"

    Set-Content -LiteralPath $ready -Value (Get-Date -Format o)
    Log 'setup done (ready flag written); waiting for priv-test-done.flag'
    for ($i = 0; $i -lt $maxWaitSec -and -not (Test-Path -LiteralPath $done); $i++) { Start-Sleep 1 }
    Log "wait ended: done.flag=$(Test-Path -LiteralPath $done) waited=${i}s"
} catch { Log "error: $($_.Exception.Message)" }
finally {
  if ($armed) {
    Remove-Item -LiteralPath $ready -ErrorAction SilentlyContinue
    Log 'cleanup start'
    Stop-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
    foreach ($p in (PfProcs)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    # Deleting before the process ends leaves the Program Files folder behind. Wait for it to end and repeat until it is gone
    foreach ($p in (PfProcs)) { Wait-Process -Id $p.Id -Timeout 30 -ErrorAction SilentlyContinue }
    Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue
    if ($thumb -and $imported) { Remove-Item -LiteralPath "Cert:\LocalMachine\Root\$thumb" -ErrorAction SilentlyContinue }
    for ($i = 0; $i -lt 10 -and (Test-Path -LiteralPath $pf); $i++) {
        Remove-Item -LiteralPath $pf -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $pf) { Start-Sleep 1 }
    }
    Remove-Item -LiteralPath $done -ErrorAction SilentlyContinue
    $certN = if ($thumb) { @(Get-ChildItem Cert:\LocalMachine\Root | Where-Object Thumbprint -eq $thumb).Count } else { 'n/a' }
    $subjN = @(Get-ChildItem Cert:\LocalMachine\Root | Where-Object Subject -like '*WinOp MCP uiAccess*').Count
    $taskN = @(Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue).Count
    $procN = @(Get-Process -Name WinOpUiAccess -ErrorAction SilentlyContinue).Count
    $adminN = @(Get-Process -Name WinOp, WinFormsTarget -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($pf, [StringComparison]::OrdinalIgnoreCase) }).Count
    Log "cleanup done: cert=$certN certBySubject=$subjN task=$taskN dir=$(Test-Path -LiteralPath $pf) WinOpUiAccess=$procN adminWinOpAndTarget=$adminN"
  }
}
