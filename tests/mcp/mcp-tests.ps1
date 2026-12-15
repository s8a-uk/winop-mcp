# MCP-level tests. usage: mcp-tests.ps1 -Exe <WinOp.exe> [-Port 47830] -Targets <the test location's targets folder> [-TargetName <name>]
# Starts -Exe with --local-only --port <Port> (127.0.0.1 only; no permission prompt), starts -TargetName (a standard target whose parts UIA sees;
# default winforms if staged, else wpf) and checks each tool through MCP,
# judging by the target's state file. Stops the target and the server at the end. Only our own target's window is looked at or printed.
# Do not touch the mouse or keys while it runs (touching causes a retry via user_active). The exit code is the number of failures
# -Integrity / -UiAccess: the privilege WinOp is expected to run at (CI runs these tests at each level; the targets it starts run at the
# integrity of this script). -ServerOnly: skip the command-line checks, for an exe that only starts through the shell (uiAccess)
param([Parameter(Mandatory)][string]$Exe, [int]$Port = 47830, [Parameter(Mandatory)][string]$Targets, [string]$TargetName = '',
      [ValidateSet('medium', 'high')][string]$Integrity = 'medium', [switch]$UiAccess, [switch]$ServerOnly)
if (-not $TargetName) { $TargetName = if (Test-Path -LiteralPath (Join-Path $Targets 'winforms\target.json')) { 'winforms' } else { 'wpf' } }
$m = Get-Content -LiteralPath (Join-Path $Targets "$TargetName\target.json") -Raw -Encoding UTF8 | ConvertFrom-Json
$title = "WinOp Test Target - $($m.framework)"
$ErrorActionPreference = 'Stop'
$url = "http://127.0.0.1:$Port/mcp"
$root = "$env:LOCALAPPDATA\winop-mcp"
$tokenPath = "$root\token.txt"
$token = $null # read after the server has started: a fresh machine (CI) has no token until then
$logPath = "$root\log\winop.log"
$run = Join-Path $PSScriptRoot 'run'
$statePath = Join-Path $run "mcp-$TargetName.json"
$script:fails = 0; $script:n = 0
$server = $null; $target = $null
$typed = 'mcpあいう😀'; $setText = 'セット値 😀'

function Call([string]$method, $params, [string]$tok = $token) {
    $body = [Text.Encoding]::UTF8.GetBytes((@{ jsonrpc = '2.0'; id = 1; method = $method; params = $params } | ConvertTo-Json -Depth 10 -Compress))
    $h = @{ Accept = 'application/json, text/event-stream' }
    if ($tok) { $h.Authorization = "Bearer $tok" }
    $r = Invoke-WebRequest -Uri $url -Method Post -Headers $h -ContentType 'application/json; charset=utf-8' -Body $body -UseBasicParsing
    $text = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
    $data = ($text -split "`n" | Where-Object { $_ -like 'data:*' } | ForEach-Object { $_.Substring(5) }) -join ''
    if (-not $data) { $data = $text }
    $data | ConvertFrom-Json
}
function Status([string]$tok) { try { [void](Call 'tools/list' @{} $tok); 200 } catch { if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { -1 } } }
function Tool([string]$name, $a = @{}) {
    $j = Call 'tools/call' @{ name = $name; arguments = $a }
    $texts = @($j.result.content | Where-Object type -eq 'text' | ForEach-Object text)
    $err = if ($j.result.isError) { ($texts[0] | ConvertFrom-Json).error } else { $null }
    [pscustomobject]@{ Err = [bool]$j.result.isError; Code = $err.code; Message = $err.message; Text = ($texts -join "`n")
                       Types = @($j.result.content | ForEach-Object type); Images = @($j.result.content | Where-Object type -eq 'image') }
}
# Input tools: if refused because of user activity or a fight over the foreground, wait a moment and retry up to 3 times
function Input([string]$name, $a) {
    for ($i = 0; $i -lt 3; $i++) { $r = Tool $name $a; if ($r.Code -notin 'user_active', 'foreground_denied') { return $r }; Start-Sleep -Milliseconds 1500 }
    $r
}
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:n++
    if ($ok) { Write-Host "PASS $name" } else { $script:fails++; Write-Host "FAIL $name $detail" }
}
function Ref([string]$snap, [string]$name) { $id = if ($m.ids.$name) { $m.ids.$name } else { $name }; if ($snap -match "\[(e\d+)\] [^\n]*? id=`"$id`"") { $Matches[1] } else { $null } }
# The target replaces its state file by rename; a read can miss it, so retry
function State { for ($i = 0; $i -lt 20; $i++) { try { return (Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { Start-Sleep -Milliseconds 50 } }; $null }
function WaitState([scriptblock]$cond, [int]$ms = 3000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do { $s = State; if ($s -and (& $cond $s)) { return $s }; Start-Sleep -Milliseconds 100 } while ($sw.ElapsedMilliseconds -lt $ms)
    $s
}
function MyLine { @((Tool 'list_windows').Text -split "`n" | Where-Object { $_ -match "^window hwnd=$hwnd " })[0] }

try {
    $logStart = if (Test-Path -LiteralPath $logPath) { @(Get-Content -LiteralPath $logPath -Encoding UTF8).Count } else { 0 }

    # Startup
    if (-not $ServerOnly) {
        $v = (& $Exe --version | Out-String).Trim()
        Check 'startup --version' ($LASTEXITCODE -eq 0 -and $v -match '^\d+\.\d+\.\d+') "exit=$LASTEXITCODE out=$v"
        $null = & { $ErrorActionPreference = 'Continue'; & $Exe --port x 2>&1 | Out-String } # usage goes to stderr
        Check 'startup --port x -> exit 2' ($LASTEXITCODE -eq 2) "exit=$LASTEXITCODE"
    }
    $server = Start-Process -FilePath $Exe -ArgumentList '--local-only', '--port', "$Port" -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 40 -and -not (Test-Path -LiteralPath $tokenPath); $i++) { Start-Sleep -Milliseconds 250 }
    $token = (Get-Content -LiteralPath $tokenPath -Raw).Trim()
    for ($i = 0; $i -lt 40 -and (Status $token) -ne 200; $i++) { Start-Sleep -Milliseconds 250 }
    Start-Sleep -Milliseconds 500
    $server.Refresh()
    Check 'startup no visible window' (-not $server.HasExited -and $server.MainWindowHandle -eq [IntPtr]::Zero) "exited=$($server.HasExited) main=$($server.MainWindowHandle)"

    # Auth
    Check 'auth no token -> 401' ((Status '') -eq 401) ''
    Check 'auth wrong token -> 401' ((Status ('0' * 64)) -eq 401) ''

    # tools/list
    $names = @((Call 'tools/list' @{}).result.tools.name)
    $want = 'status list_windows snapshot screenshot focus_window click scroll drag type_text press_keys invoke set_value' -split ' '
    Check 'tools/list 12 names' ($names.Count -eq 12 -and -not (Compare-Object $names $want)) ($names -join ',')

    # status
    $st = (Tool 'status').Text | ConvertFrom-Json
    Check "status integrity=$Integrity uiAccess=$([bool]$UiAccess)" ($st.integrity -eq $Integrity -and $st.uiAccess -eq [bool]$UiAccess) "$($st.integrity) uiAccess=$($st.uiAccess)"
    Check 'status listen 127.0.0.1 only' ((@($st.listen) -join ',') -eq "127.0.0.1:$Port") (@($st.listen) -join ',')
    Check 'status version, paused, monitors' ($st.version -and $st.paused -is [bool] -and @($st.monitors).Count -ge 1 -and @($st.monitors | Where-Object primary).Count -eq 1) ''

    # Argument errors (shape checks in the MCP adapter)
    foreach ($c in @(
            @('click {}', 'click', @{}),
            @('click {ref, capture_id}', 'click', @{ ref = 'e1'; capture_id = 'c1'; x = 1; y = 1 }),
            @('click {button:x}', 'click', @{ ref = 'e1'; button = 'x' }),
            @('scroll {direction:x}', 'scroll', @{ ref = 'e1'; direction = 'x' }),
            @('drag {button:middle}', 'drag', @{ ref = 'e1'; to_ref = 'e2'; button = 'middle' }))) {
        $r = Tool $c[1] $c[2]
        Check "args $($c[0]) -> not_supported" ($r.Err -and $r.Code -eq 'not_supported') $r.Text
    }

    # The target (protocol 1). Started without taking the foreground
    New-Item -ItemType Directory -Force $run | Out-Null
    Remove-Item -LiteralPath $statePath -ErrorAction SilentlyContinue
    $targs = @($m.args) + @('--state', "`"$statePath`"", '--x', '100', '--y', '100')
    $target = Start-Process -FilePath (Join-Path (Join-Path $Targets $TargetName) $m.command) -ArgumentList $targs -PassThru
    $s = WaitState { param($x) $x.ready } $m.startupTimeoutMs
    $hwnd = [long]$s.hwnd
    Check 'target ready' ([bool]$s.ready -and $s.pid -eq $target.Id) "pid=$($s.pid)"

    # press_keys with a bad key name (needs a real hwnd)
    $r = Tool 'press_keys' @{ hwnd = $hwnd; keys = 'hankaku' }
    Check 'args press_keys {keys:hankaku} -> not_supported' ($r.Err -and $r.Code -eq 'not_supported') $r.Text

    # Each tool once
    $line = MyLine
    Check 'list_windows has the target, access=full' ($line -match "integrity=$Integrity access=full") ''
    $snap = Tool 'snapshot' @{ hwnd = $hwnd }
    $single = Ref $snap.Text 'singleLine'; $button = Ref $snap.Text 'incrementButton'; $list = Ref $snap.Text 'itemList'
    Check 'snapshot refs' (-not $snap.Err -and $snap.Text -match '^window hwnd=' -and $single -and $button -and $list) "single=$single button=$button list=$list"
    $shot = Tool 'screenshot' @{ hwnd = $hwnd; max_long_edge = 3840 }
    $sj = $shot.Text | ConvertFrom-Json
    Check 'screenshot [image, text]' ((($shot.Types) -join ',') -eq 'image,text' -and $shot.Images[0].mimeType -eq 'image/png' -and $sj.captureId -and $sj.width -gt 0 -and -not $sj.allBlack) "$(($shot.Types) -join ',') $($shot.Text)"
    $r = Input 'focus_window' @{ hwnd = $hwnd }
    Check 'focus_window -> foreground' (-not $r.Err -and ($r.Text | ConvertFrom-Json).foreground -and (MyLine) -match ' foreground ') $r.Text
    $r = Tool 'invoke' @{ ref = $button }
    $s = WaitState { param($x) $x.state.counter -eq 1 }
    Check 'invoke -> counter 1' (-not $r.Err -and $s.state.counter -eq 1) "$($r.Text) counter=$($s.state.counter)"
    $r = Input 'click' @{ ref = $button }
    $s = WaitState { param($x) $x.state.counter -eq 2 }
    Check 'click(ref) -> counter 2' (-not $r.Err -and $s.state.counter -eq 2) "$($r.Text) counter=$($s.state.counter)"
    $r = Input 'click' @{ ref = $single }
    $s = WaitState { param($x) $x.state.focused -eq 'singleLine' }
    Check 'click(ref) singleLine -> focused' (-not $r.Err -and $s.state.focused -eq 'singleLine') "$($r.Text) focused=$($s.state.focused)"
    $r = Input 'type_text' @{ hwnd = $hwnd; text = $typed }
    $tj = if (-not $r.Err) { $r.Text | ConvertFrom-Json }
    $s = WaitState { param($x) $x.state.singleLine -eq $typed }
    Check 'type_text -> singleLine, landed' ($tj -and $tj.sent -eq $tj.total -and $tj.landed -eq $true -and $s.state.singleLine -eq $typed) $r.Text
    $r = Input 'press_keys' @{ hwnd = $hwnd; keys = 'ctrl+a delete' }
    $s = WaitState { param($x) $x.state.singleLine -eq '' }
    Check 'press_keys ctrl+a delete -> empty' (-not $r.Err -and $s.state.singleLine -eq '') $r.Text
    $r = Tool 'set_value' @{ ref = $single; text = $setText }
    $s = WaitState { param($x) $x.state.singleLine -eq $setText }
    Check 'set_value -> readback and state' (-not $r.Err -and ($r.Text | ConvertFrom-Json).value -eq $setText -and $s.state.singleLine -eq $setText) ''
    $r = Input 'scroll' @{ ref = $list; direction = 'down'; amount = 3 }
    $s = WaitState { param($x) $x.state.listTop -gt 0 }
    Check 'scroll -> listTop' (-not $r.Err -and ($r.Text | ConvertFrom-Json).scrolled -eq 3 -and $s.state.listTop -gt 0) "$($r.Text) listTop=$($s.state.listTop)"
    # drag: slider thumb to 3/4 of the track, in image coordinates (scale 1 at 3840, so image = screen - origin)
    $s = State
    $shot = (Tool 'screenshot' @{ hwnd = $hwnd; max_long_edge = 3840 }).Text | ConvertFrom-Json
    $th = $s.rects.sliderThumb; $tr = $s.rects.slider
    $ty = [int]($th[1] + $th[3] / 2 - $shot.origin.y)
    $r = Input 'drag' @{ capture_id = $shot.captureId; x = [int]($th[0] + $th[2] / 2 - $shot.origin.x); y = $ty; to_x = [int]($tr[0] + $tr[2] * 3 / 4 - $shot.origin.x); to_y = $ty }
    $s = WaitState { param($x) $x.state.slider -gt 0 }
    Check 'drag slider -> value' (-not $r.Err -and ($r.Text | ConvertFrom-Json).completed -and $s.state.slider -gt 0) "$($r.Text) scale=$($shot.scale) slider=$($s.state.slider)"

    # Error mapping
    $r = Tool 'snapshot' @{ hwnd = 1 }
    Check 'snapshot {hwnd:1} -> window_not_found' ($r.Err -and $r.Code -eq 'window_not_found' -and $r.Message) $r.Text
    $j = Call 'tools/call' @{ name = 'no_such_tool'; arguments = @{} }
    Check 'unknown tool -> JSON-RPC error' ($j.error -and $j.error.code -is [int] -and -not $j.result) ($j | ConvertTo-Json -Compress -Depth 5)
} catch { $script:fails++; Write-Host "FAIL exception: $($_.Exception.Message)" }
finally {
    if ($target -and -not $target.HasExited) { [void]$target.CloseMainWindow(); if (-not $target.WaitForExit(3000)) { $target.Kill() } }
    if ($server) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue; [void]$server.WaitForExit(5000) }
}

# Log: the lines added during this run (counted only, never printed) must not hold typed text, the target's title or the token
$added = @(if (Test-Path -LiteralPath $logPath) { Get-Content -LiteralPath $logPath -Encoding UTF8 | Select-Object -Skip $logStart })
$leak = @($added | Where-Object { $_.Contains($typed) -or $_.Contains($setText) -or $_.Contains($title) -or ($token -and $_.Contains($token)) -or $_ -match 'Bearer' })
Write-Host "log: added=$($added.Count) tool=$(@($added | Where-Object { $_ -match 'tool=' }).Count) leaking=$($leak.Count)"
Check 'log has tool lines and no contents' ($added.Count -gt 0 -and @($added | Where-Object { $_ -match 'tool=' }).Count -gt 0 -and $leak.Count -eq 0) "added=$($added.Count) leaking=$($leak.Count)"

# selfcheck
if (-not $ServerOnly) {
    $sc = (& $Exe --selfcheck | Out-String)
    Check 'selfcheck ok, exit 0' ($LASTEXITCODE -eq 0 -and $sc -match 'selfcheck: ok') "exit=$LASTEXITCODE"
}

Write-Host "mcp-tests: $($script:n - $script:fails)/$($script:n) passed"
exit $script:fails
