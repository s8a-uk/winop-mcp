# CI only: downloads the named zips of the pinned winop-ui-targets release (tests/targets.lock.json), checks each against its
# sha256 there and extracts it into the test location's targets (uwp.zip, a package to install, goes to <RunnerTemp>\uwp).
# Locally `make fetch-targets` does the same from WSL. Needs GH_TOKEN for gh.
# usage: powershell -NoProfile -ExecutionPolicy Bypass -File tests\ci-fetch-targets.ps1 -Zips "winforms special" -Test <test dir>
param([Parameter(Mandatory)][string]$Zips, [Parameter(Mandatory)][string]$Test)
$ErrorActionPreference = 'Stop'
$lock = Get-Content (Join-Path $PSScriptRoot 'targets.lock.json') -Raw | ConvertFrom-Json
if ($lock.tag -eq 'UNRELEASED' -or @($lock.assets.PSObject.Properties | Where-Object { $_.Value -notmatch '^[0-9a-f]{64}$' }).Count) {
    throw "tests\targets.lock.json pins no winop-ui-targets release yet: set its tag and the sha256 of each zip from that release's SHA256SUMS"
}
$names = @($Zips -split '[ ,]+' | Where-Object { $_ } | ForEach-Object { "$_.zip" })
$unknown = @($names | Where-Object { -not $lock.assets.PSObject.Properties[$_] })
if ($unknown.Count) { throw "not in tests\targets.lock.json: $($unknown -join ', ')" }
$dl = Join-Path $env:RUNNER_TEMP 'targets-dl'
gh release download $lock.tag -R $lock.repo -D $dl --clobber ($names | ForEach-Object { '-p'; $_ })
if ($LASTEXITCODE) { exit $LASTEXITCODE }
foreach ($n in $names) {
    $f = Join-Path $dl $n
    $h = (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($h -ne $lock.assets.$n) { throw "${n}: sha256 $h is not the $($lock.assets.$n) of tests\targets.lock.json" }
    # Each zip holds <name>\ folders of the targets root
    $to = if ($n -eq 'uwp.zip') { Join-Path $env:RUNNER_TEMP 'uwp' } else { Join-Path $Test 'targets' }
    Expand-Archive $f -DestinationPath $to -Force
}
