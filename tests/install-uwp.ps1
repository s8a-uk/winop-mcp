# CI only: installs the UWP target (uwp.zip of the winop-ui-targets release, built by its targets\uwp\build.ps1) and adds it to
# the test location's targets. Kept here, not there: it is setup of this repository's test machine, not part of building a target.
# It changes the machine (a trusted test certificate, an installed package), so `make verify` never runs it; verify.ps1 then reports uwp as skipped.
# Needs an elevated session (the certificate goes to LocalMachine\TrustedPeople).
# usage: powershell -NoProfile -ExecutionPolicy Bypass -File tests\install-uwp.ps1 -Package <the extracted uwp folder> -Targets <test dir>\targets
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Targets)
$ErrorActionPreference = 'Stop'
# It trusts a certificate machine-wide and installs a package, and the runner is thrown away afterwards; a desktop is not
if (-not $env:CI) { throw 'CI only: this trusts a test certificate in LocalMachine\TrustedPeople and installs a package (GitHub Actions sets CI)' }
$pkg = @(Get-ChildItem $Package -File | Where-Object Extension -in '.msix', '.appx')
if ($pkg.Count -ne 1) { throw "expected one package in $Package, found $($pkg.Count)" }

# A throwaway code-signing certificate made here: its Subject must equal the manifest's Publisher (CN=WinOp Test Target).
# The release ships the package unsigned and no certificate or key crosses repositories; the AUMID depends only on Name and Publisher
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=WinOp Test Target' -KeyUsage DigitalSignature -FriendlyName 'WinOp test target (CI)' `
    -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName | Select-Object -Last 1
if (-not $signtool) { throw 'signtool.exe (Windows SDK) was not found' }
$cer = Join-Path $env:TEMP 'winop-uwp-test.cer'
try {
    & $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $pkg[0].FullName
    if ($LASTEXITCODE) { throw "signtool failed ($LASTEXITCODE)" }
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
} finally {
    # The private key is needed only to sign: it does not outlive this step (the public part stays trusted for the install)
    Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $cer -ErrorAction SilentlyContinue
}

$deps = @(Get-ChildItem (Join-Path $Package 'Dependencies') -File -ErrorAction SilentlyContinue | ForEach-Object FullName)
if ($deps.Count) { Add-AppxPackage -Path $pkg[0].FullName -DependencyPath $deps } else { Add-AppxPackage -Path $pkg[0].FullName }
$family = (Get-AppxPackage -Name 'WinOp.TestTarget.Uwp').PackageFamilyName
Write-Host "installed $family"

$dir = Join-Path $Targets 'uwp'
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item (Join-Path $Package 'target.json') $dir
if ((Get-Content (Join-Path $dir 'target.json') -Raw | ConvertFrom-Json).aumid -ne "$family!App") { throw "target.json aumid does not match the installed family name $family" }
