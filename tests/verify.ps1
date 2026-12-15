# The Windows-side test run shared by `make verify` (from WSL) and CI. Runs from the test location laid out by `make stage-test`:
# WinOp\WinOp.exe, WinOpScenarios.exe, targets\<name>\target.json..., mcp-tests.ps1, verify.ps1 (this file).
# Each run's exit code is its number of failures; the sum is printed and is the exit code. Report: run\scenarios.txt
# usage: powershell -NoProfile -ExecutionPolicy Bypass -File verify.ps1 [-Part all|scenarios|mcp] [-Frameworks a,b] [-McpTarget <name>]
# -Frameworks: run the scenarios only on these targets (default: all staged). -McpTarget: the target mcp-tests.ps1 uses (its default otherwise)
# -Integrity: the level this run is at and the tests expect (CI runs it elevated and lowered; a normal desktop run is medium)
# -Only: run only these scenarios or tags (WinOpScenarios --only), and not the abandon run. CI's framework jobs give 'framework'
param([ValidateSet('all', 'scenarios', 'mcp')][string]$Part = 'all', [string]$Frameworks = '', [string]$McpTarget = '',
      [ValidateSet('medium', 'high')][string]$Integrity = 'medium', [string]$Only = '')
$env:WINOP_EXPECT_INTEGRITY = $Integrity # read by WinOpScenarios.exe
$here = $PSScriptRoot
$exe = Join-Path $here 'WinOp\WinOp.exe'
$f = 0
Set-Location $here

if ($Part -ne 'mcp') {
    New-Item -ItemType Directory -Force run | Out-Null
    Remove-Item run\scenarios.txt -ErrorAction SilentlyContinue
    # Targets staged from TARGETS_DIR may lack these; say so instead of leaving them out silently
    $absent = @{ winui3 = 'not staged: comes from the winop-ui-targets release (make fetch-targets) or TARGETS_DIR'
                 flutter = 'not staged: comes from the winop-ui-targets release (make fetch-targets) or TARGETS_DIR'
                 uwp = 'not installed: installing a package changes the machine, so only CI runs tests\install-uwp.ps1' }
    $fw = @(if ($Frameworks) { '--frameworks', $Frameworks }) # not $only: PowerShell names ignore case, and $Only is the parameter
    foreach ($n in 'winui3', 'flutter', 'uwp') {
        if (($Frameworks -and $n -notin ($Frameworks -split ',')) -or (Test-Path (Join-Path $here "targets\$n\target.json"))) { continue }
        $line = "SKIP $n ($($absent[$n]))"
        Write-Host $line
        [IO.File]::AppendAllText((Join-Path $here 'run\scenarios.txt'), "$line`r`n") # UTF-8 without BOM, as the scenarios write
    }
    $sel = @(if ($Only) { '--only', $Only })
    & .\WinOpScenarios.exe @fw @sel --report run\scenarios.txt; $f += $LASTEXITCODE
    if (-not $Only) { & .\WinOpScenarios.exe @fw --only abandon --uia-wait-ms 400 --report run\scenarios.txt; $f += $LASTEXITCODE }
    if ($Part -eq 'scenarios') { Write-Host "scenarios: $f failed"; exit $f }
}

# mcp-tests.ps1 starts WinOp.exe --local-only --port 47830 from here and stops it at the end; then --selfcheck
powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'mcp-tests.ps1') -Exe $exe -Port 47830 -Targets (Join-Path $here 'targets') -Integrity $Integrity @(if ($McpTarget) { '-TargetName', $McpTarget }); $f += $LASTEXITCODE
& $exe --selfcheck | Out-String | Write-Host; $f += $LASTEXITCODE
Write-Host "$(if ($Part -eq 'mcp') { 'mcp' } else { 'verify' }): $f failed"
exit $f
