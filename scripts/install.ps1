# Installs WinOp MCP.
#   -Mode medium   (default; no elevation needed): installs to %LOCALAPPDATA%\winop-mcp\WinOp\ and starts at sign-in via HKCU\...\Run ("WinOp MCP").
#                  Using HKCU Run avoids elevation and Task Scheduler; explorer launches WinOp.exe at medium integrity with no console window.
#   -Mode uiaccess (elevated): installs signed WinOpUiAccess.exe to C:\Program Files\WinOp and imports its certificate into LocalMachine\Root.
#                  Not started at sign-in—launch on demand (unelevated) and stop when done.
#   -Mode admin    (elevated; not recommended): installs WinOp.exe to C:\Program Files\WinOp and registers an on-demand scheduled task ("WinOp MCP (admin)", RunLevel Highest).
#   -Firewall      (elevated): adds an inbound Windows Firewall rule for WSL access on -Port.
#
# SECURITY (uiaccess and admin):
#   The bearer token lives in %LOCALAPPDATA%\winop-mcp\token.txt so the WSL client can read it, which means any medium-integrity process
#   under your user can also read it. Because a medium-integrity process can launch WinOpUiAccess.exe without a UAC prompt (and use it once running),
#   this UIPI/UAC bypass exists for as long as uiaccess (or admin) mode remains installed—not only while you manually run it.
#   Install these modes only when needed, uninstall them afterwards, and use them only on a machine where nothing untrusted runs as your user.
#   medium mode has no such bridge—it never crosses UIPI.
#
# Prerequisites:
#   - uiaccess: stage WinOpUiAccess.signed.exe and WinOpUiAccess.cer via `make build-uia sign-uia deploy-uia`, and pass -Thumbprint from `make sign-uia`.
#   - medium / admin: WinOp.exe must sit next to this script (from a release zip or `make deploy`).
#
# Idempotent: removes any prior installation via `uninstall.ps1 -Reinstall` first. Does not launch WinOp after installing
# (launching from an elevated shell would give WinOp an administrator token).
param(
    [ValidateSet('medium', 'uiaccess', 'admin')][string]$Mode = 'medium',
    [switch]$Firewall, [ValidateRange(1, 65535)][int]$Port = 47800, [string]$RemoteAddress = 'LocalSubnet',   # connection source. Not narrowed by adapter (the WSL adapter is recreated on every sign-in, so the rule would no longer match the ID it remembers; seen on real hardware)
    [string]$Program = '',                                        # exe the rule targets. Defaults to the exe of Mode
    [string]$Source = $PSScriptRoot,                              # where WinOp.exe and the scripts are (the extracted release zip, or the destination of make deploy)
    [string]$Stage = "$env:LOCALAPPDATA\winop-mcp\stage",         # uiaccess: where WinOpUiAccess.signed.exe and WinOpUiAccess.cer are (make deploy-uia)
    [string]$Thumbprint = '')                                     # uiaccess: the certificate's SHA1 Fingerprint as make sign-uia printed it (required)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\winop-mcp"
$appDir = "$root\WinOp"
$pf = "$env:ProgramFiles\WinOp"
$ruleName = 'WinOp MCP (WSL)'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'WinOp MCP'
$taskName = 'WinOp MCP (admin)'
$logDir = "$root\log"
# This may run elevated, and %LOCALAPPDATA%\winop-mcp is writable by any normal-privilege process: a junction there must not redirect an elevated write elsewhere
foreach ($d in $root, $appDir, "$appDir\wsl", $logDir) { if ((Test-Path -LiteralPath $d) -and ((Get-Item -LiteralPath $d -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "$d is a link (junction or symlink); refusing to use it" } }
New-Item -ItemType Directory -Force $logDir | Out-Null
function Log($s) { [IO.File]::AppendAllText("$logDir\install.log", "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') [install] $s`n"); Write-Host $s }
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
try {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Log "start mode=$Mode firewall=$Firewall port=$Port admin=$isAdmin user=$env:USERDOMAIN\$env:USERNAME"
    if (($Mode -ne 'medium' -or $Firewall) -and -not $isAdmin) { throw "mode=$Mode firewall=$Firewall needs an elevated PowerShell (see the header of this script)" }
    if ($Mode -eq 'uiaccess' -and -not $Thumbprint) { throw '-Mode uiaccess needs -Thumbprint: the SHA1 Fingerprint that make sign-uia printed' }
    if ($Mode -eq 'admin') { Log 'WARNING: admin mode is not recommended. Prefer -Mode medium, or -Mode uiaccess to operate admin windows.' }
    if ($Mode -ne 'medium') { Log 'WARNING: while this mode is installed, any normal-privilege process of yours can start/use WinOp with token.txt to read and operate elevated windows without UAC. Uninstall it when no longer needed.' }

    # Before any change, check that everything to be placed is present
    $need = switch ($Mode) {
        'medium' { if ($Source -ne $appDir) { "$Source\WinOp.exe", "$Source\mcp-call.ps1" } }
        'admin' { "$Source\WinOp.exe" }
        'uiaccess' { "$Stage\WinOpUiAccess.signed.exe", "$Stage\WinOpUiAccess.cer" }
    }
    foreach ($f in $need) { if (-not (Test-Path -LiteralPath $f)) { throw "missing file: $f" } }
    if ($Mode -eq 'medium' -and -not (Test-Path -LiteralPath "$appDir\WinOp.exe") -and $Source -eq $appDir) { throw "missing file: $appDir\WinOp.exe" }

    # Remove the previous install (of any mode). A running WinOp is also stopped here.
    # When re-running from %ProgramFiles%\WinOp\ itself, keep $pf intact so $Source is not deleted before we read from it
    $reinstallArgs = @{ Reinstall = $true }
    if ($Source -eq $pf) { $reinstallArgs.KeepProgramFiles = $true }
    & "$PSScriptRoot\uninstall.ps1" @reinstallArgs

    function Copy-SupportFiles([string]$Dest) {
        $repoRoot = Split-Path -Parent $Source
        foreach ($f in 'mcp-call.ps1', 'install.ps1', 'uninstall.ps1') {
            if (Test-Path -LiteralPath "$Source\$f") { Copy-Item -LiteralPath "$Source\$f" -Destination $Dest -Force }
        }
        foreach ($f in 'LICENSE', 'THIRD-PARTY-NOTICES.txt') {
            $srcFile = if (Test-Path -LiteralPath "$Source\$f") { "$Source\$f" } elseif (Test-Path -LiteralPath "$repoRoot\$f") { "$repoRoot\$f" } else { $null }
            if ($srcFile) { Copy-Item -LiteralPath $srcFile -Destination $Dest -Force }
        }
        if (Test-Path -LiteralPath "$Source\wsl") {
            Copy-Item -LiteralPath "$Source\wsl" -Destination $Dest -Recurse -Force
        } elseif (Test-Path -LiteralPath "$Source\register-claude.sh") {
            # Running directly from the repository's scripts\ folder (flat layout)
            New-Item -ItemType Directory -Force "$Dest\wsl" | Out-Null
            foreach ($s in 'winop-env.sh', 'winop-headers.sh', 'register-claude.sh', 'mcp.sh') {
                if (Test-Path -LiteralPath "$Source\$s") { Copy-Item -LiteralPath "$Source\$s" -Destination "$Dest\wsl" -Force }
            }
        }
    }

    $thumb = $null
    # The port the rule opens is the port WinOp listens on (it took no --port before, so -Port changed the rule only)
    $portArg = "--port $Port"
    switch ($Mode) {
        'medium' {
            New-Item -ItemType Directory -Force $appDir | Out-Null
            if ($Source -ne $appDir) {
                # From a release zip or %ProgramFiles%\WinOp: copy exe, scripts, notices and WSL client scripts
                Copy-Item -LiteralPath "$Source\WinOp.exe" -Destination $appDir -Force
                Copy-SupportFiles $appDir
                # The user chose to install these: drop the downloaded-file mark the copies keep, so the sign-in start shows no security prompt (not confirmed on real hardware)
                @("$appDir\WinOp.exe", "$appDir\mcp-call.ps1", "$appDir\install.ps1", "$appDir\uninstall.ps1") + @(Get-ChildItem -LiteralPath "$appDir\wsl" -File -ErrorAction SilentlyContinue).FullName |
                    Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { Unblock-File -LiteralPath $_ }
                # If switching from admin/uiaccess by running %ProgramFiles%\WinOp\install.ps1, remove $pf now that files are copied
                if ($Source -eq $pf) { Remove-Item -LiteralPath $pf -Recurse -Force -ErrorAction SilentlyContinue }
            }
            $exe = "$appDir\WinOp.exe"
            New-Item -Path $runKey -Force | Out-Null
            Set-ItemProperty -Path $runKey -Name $runName -Value "`"$exe`" $portArg"
        }
        'uiaccess' {
            $thumb = Import-UiAccessCert "$Stage\WinOpUiAccess.cer" $Thumbprint
            $exe = "$pf\WinOpUiAccess.exe"
            try {
                New-Item -ItemType Directory -Force $pf | Out-Null
                Copy-Item -LiteralPath "$Stage\WinOpUiAccess.signed.exe" -Destination $exe -Force
                # Checked on the copy in Program Files (not writable without elevation). Valid = the signature matches the file's contents, not just its signer
                $sig = Get-AuthenticodeSignature -FilePath $exe
                Log "signature: status=$($sig.Status) thumbprint=$($sig.SignerCertificate.Thumbprint)"
                if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ne $thumb) { throw "the exe's signature is not a valid one by the imported certificate (status=$($sig.Status))" }
                if ($Source -ne $pf) { Copy-SupportFiles $pf }
            } catch {
                # Undo what this branch added, so a failed install leaves no trusted root behind
                Remove-Item -LiteralPath $exe -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath "Cert:\LocalMachine\Root\$thumb" -ErrorAction SilentlyContinue
                throw
            }
        }
        'admin' {
            New-Item -ItemType Directory -Force $pf | Out-Null
            $exe = "$pf\WinOp.exe"
            if ($Source -ne $pf) {
                Copy-Item -LiteralPath "$Source\WinOp.exe" -Destination $exe -Force
                Copy-SupportFiles $pf
                @("$pf\WinOp.exe", "$pf\mcp-call.ps1", "$pf\install.ps1", "$pf\uninstall.ps1") + @(Get-ChildItem -LiteralPath "$pf\wsl" -File -ErrorAction SilentlyContinue).FullName |
                    Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { Unblock-File -LiteralPath $_ }
            }
            $me = "$env:USERDOMAIN\$env:USERNAME"
            Register-ScheduledTask -TaskName $taskName -Force `
                -Principal (New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Highest) `
                -Settings (New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries) `
                -Action (New-ScheduledTaskAction -Execute $exe -Argument $portArg -WorkingDirectory $pf) | Out-Null
        }
    }
    Log "installed exe: $exe"
    # explorer.exe starts it unelevated from an elevated prompt but passes no arguments; the default port needs none
    $startHint = if ($Port -eq 47800) { "explorer.exe `"$exe`"" } else { "Start-Process `"$exe`" -ArgumentList '--port','$Port' (from a non-elevated PowerShell)" }

    $rules = @()
    if ($Firewall) {
        if (-not $Program) { $Program = $exe }
        Log "firewall: port=$Port remote='$RemoteAddress' program=$Program"
        # A rule for this exe created automatically from the permission prompt (all ports, all adapters) would widen inbound access, so delete it (uninstall.ps1 -Reinstall already deleted by name and exe path, but just in case)
        @(Get-NetFirewallApplicationFilter | Where-Object Program -eq $Program | Get-NetFirewallRule | Where-Object DisplayName -ne $ruleName) | Remove-NetFirewallRule
        # WinOp listens only on 127.0.0.1 and the WSL adapter's address, so it is not reachable from the LAN (Windows does not accept packets addressed to another adapter)
        # Limits: that relies on the strong host model, not on the rule (LocalSubnet, all profiles). In medium mode the rule's exe
        # is in a folder this user can write, so any program of this user could put another exe there and receive on this port
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $Port -Program $Program -RemoteAddress $RemoteAddress -Action Allow -Profile Any | Out-Null
        $rules = @($ruleName)
        Log "rule added: count=$(@(Get-NetFirewallRule -DisplayName $ruleName).Count) remote=$RemoteAddress"
    } else { Log "no firewall rule (add -Firewall; without it Windows shows a prompt the first time WinOp listens on the WSL adapter)" }

    $state = [ordered]@{
        mode = $Mode; installedAt = (Get-Date -Format o); exe = $exe; port = $Port
        runValue = $(if ($Mode -eq 'medium') { $runName }); task = $(if ($Mode -eq 'admin') { $taskName })
        firewallRules = $rules; certThumbprint = $thumb; programFiles = $(if ($Mode -ne 'medium') { $pf })
    }
    [IO.File]::WriteAllText("$root\install-state.json", ($state | ConvertTo-Json -Depth 3), (New-Object Text.UTF8Encoding $false))
    Log "done. state: $root\install-state.json"
    Log $(switch ($Mode) {
        'medium' { "WinOp starts at next sign-in. To start now (not elevated): $startHint" }
        # It runs at high integrity, so only an elevated prompt can stop it
        'uiaccess' { "Start when needed (not elevated): $startHint. Stop afterwards, from an elevated prompt: taskkill /f /im WinOpUiAccess.exe" }
        'admin' { "Start when needed: schtasks /run /tn `"$taskName`". Stop afterwards, from an elevated prompt: schtasks /end /tn `"$taskName`"" } })
    # The one line a WSL user needs: it prints the claude mcp add-json command (the token stays in token.txt)
    $scriptDir = if ($Mode -eq 'medium') { $appDir } else { $pf }
    if (Test-Path -LiteralPath "$scriptDir\wsl\register-claude.sh") {
        $wslReg = "$scriptDir\wsl\register-claude.sh" -replace "'", "'\''"
        $portEnv = if ($Port -ne 47800) { "WINOP_PORT=$Port " } else { '' }
        Log "To use it from Claude Code in WSL, run this in WSL and then the command it prints: ${portEnv}bash `"`$(wslpath '$wslReg')`""
        if (-not $Firewall) { Log 'WSL reaches WinOp only through the firewall: install with -Firewall from an elevated PowerShell, or allow WinOp when Windows asks' }
    }
} catch { Log "error: $($_.Exception.Message)"; throw }
