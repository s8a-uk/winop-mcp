# The privilege boundary: a WinOp already running at -Level on -Port, against a target window of an elevated (High) process.
# Run it from an elevated shell: the target it starts is elevated. Expected:
#   medium   : the target is listed with access=limited; snapshot gives the limited notice with an image instead of elements;
#              screenshot works; focus_window and type_text are refused with blocked_by_privilege (UIPI)
#   uiaccess          : started by an administrator, the uiAccess server is High with uiAccess: full access (elements, focus, typing)
#   uiaccess-standard : started by a standard user, it is Medium with uiAccess: input crosses UIPI (focus, typing), reading does not:
#                       snapshot gives the limited notice as for medium
#   admin             : full access, the server is High
# Judged by the target's state file. Only our own target's window is looked at or printed. The exit code is the number of failures
# usage: powershell -NoProfile -ExecutionPolicy Bypass -File privilege-tests.ps1 -Level medium|uiaccess|admin -Port <port> -Targets <dir> [-TargetName winforms]
param([Parameter(Mandatory)][ValidateSet('medium', 'uiaccess', 'uiaccess-standard', 'admin')][string]$Level, [Parameter(Mandatory)][int]$Port,
      [Parameter(Mandatory)][string]$Targets, [string]$TargetName = 'winforms')
$ErrorActionPreference = 'Stop'
$url = "http://127.0.0.1:$Port/mcp"
$token = (Get-Content -LiteralPath "$env:LOCALAPPDATA\winop-mcp\token.txt" -Raw).Trim()
$m = Get-Content -LiteralPath (Join-Path $Targets "$TargetName\target.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$run = Join-Path $PSScriptRoot 'run'
$statePath = Join-Path $run "privilege-$TargetName.json"
$script:fails = 0; $script:n = 0; $target = $null
$read = $Level -in 'uiaccess', 'admin'            # UIA reads of the elevated window
$canInput = $Level -ne 'medium'                      # focus and typing into it

function Tool([string]$name, $a = @{}) {
    $body = [Text.Encoding]::UTF8.GetBytes((@{ jsonrpc = '2.0'; id = 1; method = 'tools/call'; params = @{ name = $name; arguments = $a } } | ConvertTo-Json -Depth 10 -Compress))
    $r = Invoke-WebRequest -Uri $url -Method Post -Headers @{ Accept = 'application/json, text/event-stream'; Authorization = "Bearer $token" } -ContentType 'application/json; charset=utf-8' -Body $body -UseBasicParsing
    $text = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
    $data = ($text -split "`n" | Where-Object { $_ -like 'data:*' } | ForEach-Object { $_.Substring(5) }) -join ''
    $j = $(if ($data) { $data } else { $text }) | ConvertFrom-Json
    $texts = @($j.result.content | Where-Object type -eq 'text' | ForEach-Object text)
    $err = if ($j.result.isError) { ($texts[0] | ConvertFrom-Json).error } else { $null }
    [pscustomobject]@{ Err = [bool]$j.result.isError; Code = $err.code; Text = ($texts -join "`n"); Images = @($j.result.content | Where-Object type -eq 'image') }
}
# Transient refusals (physical input, a fight over the foreground) are retried, as in mcp-tests.ps1
function Input([string]$name, $a) { for ($i = 0; $i -lt 3; $i++) { $r = Tool $name $a; if ($r.Code -notin 'user_active', 'foreground_denied') { return $r }; Start-Sleep -Milliseconds 1500 }; $r }
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:n++
    if ($ok) { Write-Host "PASS privilege $Level $name" } else { $script:fails++; Write-Host "FAIL privilege $Level $name $detail" }
}
function State { for ($i = 0; $i -lt 20; $i++) { try { return (Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { Start-Sleep -Milliseconds 50 } }; $null }
function WaitState([scriptblock]$cond, [int]$ms = 3000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do { $s = State; if ($s -and (& $cond $s)) { return $s }; Start-Sleep -Milliseconds 100 } while ($sw.ElapsedMilliseconds -lt $ms)
    $s
}

try {
    $me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'run this from an elevated shell: the target must be elevated' }
    New-Item -ItemType Directory -Force $run | Out-Null
    Remove-Item -LiteralPath $statePath -ErrorAction SilentlyContinue
    $targs = @($m.args) + @('--state', "`"$statePath`"", '--x', '140', '--y', '140')
    $target = Start-Process -FilePath (Join-Path (Join-Path $Targets $TargetName) $m.command) -ArgumentList $targs -PassThru
    $s = WaitState { param($x) $x.ready } $m.startupTimeoutMs
    $hwnd = [long]$s.hwnd
    Check 'target ready' ([bool]$s.ready) "pid=$($s.pid)"

    $st = (Tool 'status').Text | ConvertFrom-Json
    $want = @{ medium = 'medium/False'; uiaccess = 'high/True'; 'uiaccess-standard' = 'medium/True'; admin = 'high/False' }[$Level]
    Check "server is $want" ("$($st.integrity)/$($st.uiAccess)" -eq $want) "$($st.integrity)/$($st.uiAccess)"

    $line = @((Tool 'list_windows').Text -split "`n" | Where-Object { $_ -match "^window hwnd=$hwnd " })[0]
    $access = if ($read) { 'full' } else { 'limited' }
    Check "list_windows integrity=high access=$access" ($line -match "integrity=high access=$access") ($line -replace '^.* (integrity=\S+ access=\S+).*$', '$1')

    $snap = Tool 'snapshot' @{ hwnd = $hwnd }
    $limited = $snap.Text.Contains('insufficient privilege')
    $id = if ($m.ids.singleLine) { $m.ids.singleLine } else { 'singleLine' }
    # On failure, the header line and the id= values of our own target (no other window is read)
    $ids = (@([regex]::Matches($snap.Text, ' id="([^"]*)"') | ForEach-Object { $_.Groups[1].Value }) -join ',')
    if ($read) { Check 'snapshot reads the elements' (-not $snap.Err -and -not $limited -and $snap.Text.Contains("id=`"$id`"")) "err=$($snap.Code) limited=$limited head=$(@($snap.Text -split "`n")[0]) ids=$ids" }
    else { Check 'snapshot gives the limited notice and an image' (-not $snap.Err -and $limited -and $snap.Images.Count -eq 1) "err=$($snap.Code) limited=$limited images=$($snap.Images.Count) lines=$(@($snap.Text -split "`n").Count) head=$(@($snap.Text -split "`n")[0..1] -join ' / ')" }

    $shot = Tool 'screenshot' @{ hwnd = $hwnd }
    $sj = if ($shot.Err) { $null } else { $shot.Text | ConvertFrom-Json }
    Check 'screenshot works' (-not $shot.Err -and $shot.Images.Count -eq 1 -and -not $sj.allBlack) "err=$($shot.Code)"

    $focus = Input 'focus_window' @{ hwnd = $hwnd }
    if ($canInput) { Check 'focus_window works' (-not $focus.Err) "code=$($focus.Code)" }
    else { Check 'focus_window -> blocked_by_privilege' ($focus.Err -and $focus.Code -eq 'blocked_by_privilege') "code=$($focus.Code)" }

    $marker = "priv$Level"
    if ($canInput) {
        # Focus the single-line field: through its element when it can be read, otherwise by a point of the screenshot (the field's place in the target's rects)
        $ref = if ($snap.Text -match "\[(e\d+)\] [^\n]*? id=`"$id`"") { $Matches[1] } else { $null }
        $click = if ($ref) { Input 'click' @{ ref = $ref } } else {
            $r = (State).rects.singleLine; $o = $sj.origin
            Input 'click' @{ capture_id = $sj.captureId; x = [int](($r[0] + $r[2] / 2 - $o.x) * $sj.scale); y = [int](($r[1] + $r[3] / 2 - $o.y) * $sj.scale) } }
        $type = Input 'type_text' @{ hwnd = $hwnd; text = $marker }
        $after = WaitState { param($x) "$($x.state.singleLine)".Contains($marker) }
        Check 'type_text lands in the elevated window' (-not $click.Err -and -not $type.Err -and "$($after.state.singleLine)".Contains($marker)) "click=$($click.Code) type=$($type.Code) landed=$("$($after.state.singleLine)".Contains($marker))"
    } else {
        $type = Input 'type_text' @{ hwnd = $hwnd; text = $marker }
        Start-Sleep -Milliseconds 500
        $after = State
        Check 'type_text -> blocked_by_privilege, nothing lands' ($type.Err -and $type.Code -eq 'blocked_by_privilege' -and -not "$($after.state.singleLine)".Contains($marker)) "code=$($type.Code)"
    }
}
catch { $script:fails++; Write-Host "FAIL privilege $Level $($_.Exception.Message)" }
finally {
    if ($target -and -not $target.HasExited) { [void]$target.CloseMainWindow(); if (-not $target.WaitForExit(3000)) { $target.Kill() } }
}
Write-Host "privilege-tests $Level`: $($script:n - $script:fails)/$($script:n) passed"
exit $script:fails
