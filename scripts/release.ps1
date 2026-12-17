# FILE: scripts/release.ps1
# Created: 2026-05-28 | Revised: 2026-12-17 | Rev: 3
# Changed by: Claude Opus 5.5 on behalf of James Reed

<#
.SYNOPSIS
  Sign + verify every .exe and .dll in the GreatEmailApp publish dir via
  Microsoft Trusted Signing.

.DESCRIPTION
  Bolts onto publish.ps1's output. Takes the publish dir (NOT the zip)
  and:

    1. Finds every .exe and .dll in it (runtimes\ included) whose
       Authenticode signature is not already Valid. Files that already
       carry a valid signature (Microsoft's WebView2 / Sqlite /
       System.* DLLs, BouncyCastle, ...) are left alone.
    2. Ensures the Trusted Signing CSP/dlib (`Azure.CodeSigning.Dlib`)
       is installed locally
    3. Authenticates with Azure (`az login` interactive by default;
       service-principal env vars also supported for CI)
    4. Calls `signtool sign` on those files (in batches) using the
       Trusted Signing dlib, then `signtool verify /pa` on them
    5. Re-checks EVERY .exe/.dll in the dir and fails if any is still
       not validly signed, or if a file it signed has no timestamp
    6. Prints SHA-256 of GreatEmailApp.exe for release notes

  Why every DLL and not just the exe (FIX-2026-12-17-002): Windows 11
  Smart App Control checks each file a process loads. A file that
  Microsoft's cloud service doesn't know yet (every new build) is
  allowed only if it has a valid signature, and there is no "run
  anyway" button. v0.14.0 signed only GreatEmailApp.exe, so on PCs with
  Smart App Control on, the exe started, GreatEmailApp.Core.dll was
  blocked (0x800711C7), and the app closed without showing a window.
  Third-party DLLs that ship unsigned (MailKit, MimeKit, H.NotifyIcon,
  SQLitePCLRaw, e_sqlite3, Konscious) get our signature too. That is
  the usual fix, and an Authenticode signature doesn't touch a .NET
  strong-name signature.

  SmartScreen's "Windows protected your PC" warning on downloaded
  files is a separate, reputation-based check. Signing doesn't remove
  it right away; it fades as the release gets downloads.

  Closes P2-TD-7 "Code signing for the installer" from the roadmap.
  Ported from TGFF's release.ps1 (2026-05-21) because the same Trusted
  Signing account + cert profile cover both apps -- see
  "Why the cert profile is named PrintMaestro" in scripts/SIGNING.md.

  Recommended flow:
    1. Run publish.ps1 to produce the publish dir
    2. Run THIS script to sign the publish dir in place
    3. Zip the signed publish dir with the Compress-Archive line this
       script prints. Do NOT re-run publish.ps1 for that: it deletes the
       publish dir and rebuilds it, which throws the signatures away.

  Zips themselves can't be signed in any meaningful way -- the signed
  artifacts are the files inside.

.PARAMETER PublishDir
  Folder to sign. Default:
    ..\src\GreatEmailApp\bin\Release\net8.0-windows\win-x64\publish

.PARAMETER ArtifactPath
  Older way to point at the publish dir: the path of GreatEmailApp.exe
  inside it. Its folder is used as -PublishDir, so command lines from
  before 2026-12-17 still work (and now sign the whole folder).

.PARAMETER DryRun
  List which files would be signed and stop. Needs no Azure sign-in and
  no signtool, so it is safe on any PC -- e.g. against an unzipped
  release to see what it shipped unsigned.

.PARAMETER EndpointSlug
  Trusted Signing account "endpoint". Resolution order:
  -EndpointSlug arg > $env:GREATEMAIL_TS_ENDPOINT > project default
  (`cus.codesigning.azure.net`).

.PARAMETER AccountName
  Trusted Signing account name. Resolution order:
  -AccountName arg > $env:GREATEMAIL_TS_ACCOUNT > project default
  (`Fiksdit-Signing`).

.PARAMETER CertificateProfile
  Cert profile under the account. Trusted Signing Basic tier caps at
  one Public Trust cert profile per account, so the Email Bin reuses
  the shared `PrintMaestro` profile (CN=FIKS'D IT). Resolution order:
  -CertificateProfile arg > $env:GREATEMAIL_TS_PROFILE > project default
  (`PrintMaestro`).

.PARAMETER SignToolPath
  Override location of signtool.exe.

.PARAMETER SkipAzLogin
  Don't run `az login` -- assumes the session is already authenticated.

.NOTES
  Requires:
    - Azure CLI (winget Microsoft.AzureCLI)
    - Windows SDK signtool.exe (winget Microsoft.WindowsSDK.10.0.22621)
    - Microsoft Trusted Signing account configured at Azure portal
    - Publisher verification completed (one-time, ~3 days)

  See scripts/SIGNING.md for the full account / cert-profile values
  and the rationale for sharing PrintMaestro across all 5DLS apps.

.EXAMPLE
  # Sign after publish.ps1 has produced the publish dir.
  PS> .\scripts\publish.ps1
  PS> .\scripts\release.ps1
  PS> # Then run the Compress-Archive line it prints.

.EXAMPLE
  # See what an unzipped release shipped unsigned (no Azure, no signtool).
  PS> .\scripts\release.ps1 -PublishDir C:\Users\me\Desktop\GreatEmailApp-v0.14.0 -DryRun
#>

[CmdletBinding()]
param(
  [string]$PublishDir,
  [string]$ArtifactPath,
  [string]$EndpointSlug    = $env:GREATEMAIL_TS_ENDPOINT,
  [string]$AccountName     = $env:GREATEMAIL_TS_ACCOUNT,
  [string]$CertificateProfile = $env:GREATEMAIL_TS_PROFILE,
  [string]$Tenant          = $env:GREATEMAIL_TS_TENANT,
  [string]$SubscriptionId  = $env:GREATEMAIL_TS_SUBSCRIPTION,
  [string]$SignToolPath,
  [switch]$SkipAzLogin,
  [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)

# Trusted Signing project defaults: discovered from the Fiksdit-Signing
# account (Central US, Basic tier). See scripts/SIGNING.md for the
# full setup notes + Azure portal links. Override via -arg or env var.
# Basic tier limits the account to ONE Public Trust certificate
# profile, so the Email Bin reuses the existing PrintMaestro slot;
# the cert subject (CN=FIKS'D IT) is identical regardless of the
# Azure label.
if (-not $EndpointSlug)        { $EndpointSlug        = 'cus.codesigning.azure.net' }
if (-not $AccountName)         { $AccountName         = 'Fiksdit-Signing' }
if (-not $CertificateProfile)  { $CertificateProfile  = 'PrintMaestro' }
# Tenant + subscription pinning — see TGFO's release.ps1 for the full
# backstory on AADSTS50076. Fresh-machine `az login` without --tenant
# can MFA-fail.
if (-not $Tenant)              { $Tenant              = 'a907e5a2-c0fe-4581-b73d-70c3fcbefd79' }
if (-not $SubscriptionId)      { $SubscriptionId      = '7376ef6f-9922-4235-a540-89bcaf58618f' }

function Write-Step { param($m) Write-Host "`n>>> $m" -ForegroundColor Cyan }
function Write-Ok   { param($m) Write-Host "    [ OK ] $m" -ForegroundColor Green }
function Write-Note { param($m) Write-Host "    $m"        -ForegroundColor DarkGray }
function Write-Fail { param($m) Write-Host "    [FAIL] $m" -ForegroundColor Red }

$ScriptDir = Split-Path -Parent $PSCommandPath
$DlibDir   = Join-Path $ScriptDir 'trusted-signing-dlib'

function Resolve-Signtool {
  if ($SignToolPath -and (Test-Path $SignToolPath)) { return $SignToolPath }
  $sdkRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
  if (Test-Path $sdkRoot) {
    $versions = Get-ChildItem $sdkRoot -Directory |
      Where-Object { $_.Name -match '^10\.' } |
      Sort-Object Name -Descending
    foreach ($v in $versions) {
      $candidate = Join-Path $v.FullName 'x64\signtool.exe'
      if (Test-Path $candidate) { return $candidate }
    }
  }
  $onPath = Get-Command signtool -ErrorAction SilentlyContinue
  if ($onPath) { return $onPath.Source }
  return $null
}

function Resolve-Az {
  $az = Get-Command az -ErrorAction SilentlyContinue
  if ($az) { return $az.Source }
  return $null
}

function Ensure-TrustedSigningDlib {
  $dll = Join-Path $DlibDir 'bin\x64\Azure.CodeSigning.Dlib.dll'
  if (Test-Path $dll) { return $dll }

  Write-Note 'Resolving Microsoft.Trusted.Signing.Client latest version...'
  $indexUrl = 'https://api.nuget.org/v3-flatcontainer/microsoft.trusted.signing.client/index.json'
  $index = Invoke-RestMethod -Uri $indexUrl -UseBasicParsing -TimeoutSec 30
  $tsClientVersion = $index.versions[-1]
  Write-Note "  latest = $tsClientVersion"

  $nupkgUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.trusted.signing.client/$tsClientVersion/microsoft.trusted.signing.client.$tsClientVersion.nupkg"
  $tmp = Join-Path $env:TEMP "trusted-signing-client-$tsClientVersion.nupkg"
  Invoke-WebRequest -Uri $nupkgUrl -OutFile $tmp -UseBasicParsing
  if (-not (Test-Path $tmp)) { throw 'Trusted Signing Client download failed' }

  if (Test-Path $DlibDir) { Remove-Item -Recurse -Force $DlibDir }
  New-Item -ItemType Directory -Force -Path $DlibDir | Out-Null
  $tmpZip = "$tmp.zip"
  Copy-Item $tmp $tmpZip -Force
  Expand-Archive -Path $tmpZip -DestinationPath $DlibDir -Force
  Remove-Item $tmp, $tmpZip -ErrorAction SilentlyContinue

  if (-not (Test-Path $dll)) { throw "Dlib extract incomplete: $dll missing" }
  return $dll
}

# Every file Windows treats as code when the app loads it. Only .exe and
# .dll ship in the publish dir; .json / .pdb / .xml aren't code and
# signtool can't sign them. Recursive because of runtimes\win-x64\native\.
function Get-PeFiles {
  param([string]$Dir)
  @(Get-ChildItem -LiteralPath $Dir -Recurse -File |
    Where-Object { $_.Extension -in @('.exe', '.dll') } |
    Sort-Object FullName)
}

function Get-RelPath {
  param([string]$Full)
  $Full.Substring($PublishDir.Length).TrimStart('\')
}

# --- preflight -------------------------------------------------------------

# -PublishDir wins; else the folder of -ArtifactPath (older command
# lines pointed at the exe); else the default publish dir.
if (-not $PublishDir) {
  if ($ArtifactPath) {
    if (-not (Test-Path -LiteralPath $ArtifactPath -PathType Leaf)) {
      Write-Fail "ArtifactPath not found: $ArtifactPath"
      Write-Note 'Run scripts\publish.ps1 first to produce the publish dir.'
      exit 1
    }
    $PublishDir = Split-Path -Parent (Resolve-Path -LiteralPath $ArtifactPath).ProviderPath
  } else {
    $PublishDir = Join-Path $RepoRoot 'src\GreatEmailApp\bin\Release\net8.0-windows\win-x64\publish'
  }
}

Write-Host ''
Write-Host 'GreatEmailApp release signer (Trusted Signing)' -ForegroundColor White
Write-Host "Publish dir: $PublishDir" -ForegroundColor DarkGray

if (-not (Test-Path -LiteralPath $PublishDir -PathType Container)) {
  Write-Fail "Publish dir not found: $PublishDir"
  Write-Note 'Run scripts\publish.ps1 first to produce the publish dir.'
  exit 1
}
$PublishDir = (Resolve-Path -LiteralPath $PublishDir).ProviderPath.TrimEnd('\')

foreach ($pair in @(
  @{name='EndpointSlug';value=$EndpointSlug;env='GREATEMAIL_TS_ENDPOINT'},
  @{name='AccountName';value=$AccountName;env='GREATEMAIL_TS_ACCOUNT'},
  @{name='CertificateProfile';value=$CertificateProfile;env='GREATEMAIL_TS_PROFILE'}
)) {
  if (-not $pair.value) {
    Write-Fail "$($pair.name) not set. Pass -$($pair.name) or set $($pair.env)."
    exit 1
  }
}

# --- pick the files to sign --------------------------------------------------

Write-Step 'Find .exe / .dll files without a valid signature'
$peFiles = @(Get-PeFiles $PublishDir)
if ($peFiles.Count -eq 0) {
  Write-Fail "No .exe or .dll files in $PublishDir"
  exit 1
}
if (-not ($peFiles | Where-Object { $_.Name -eq 'GreatEmailApp.exe' })) {
  Write-Fail "GreatEmailApp.exe is not in $PublishDir -- is this the publish dir?"
  exit 1
}

$toSign = @()
foreach ($f in $peFiles) {
  $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
  $rel = Get-RelPath $f.FullName
  if ($sig.Status -eq 'Valid') {
    # Already signed by its publisher (Microsoft, etc.) -- re-signing
    # would replace their signature with ours for no benefit.
    $signer = ($sig.SignerCertificate.Subject -split ',')[0]
    Write-Note ("keep   {0}  ({1})" -f $rel, $signer)
  } else {
    $toSign += $f
    Write-Host ("    sign   {0}  ({1})" -f $rel, $sig.Status) -ForegroundColor Yellow
  }
}
Write-Ok ("{0} .exe/.dll files: {1} to sign, {2} already validly signed" -f $peFiles.Count, $toSign.Count, ($peFiles.Count - $toSign.Count))

if ($DryRun) {
  Write-Host ''
  Write-Host 'DryRun: stopping before Azure sign-in and signtool. Nothing was changed.' -ForegroundColor Yellow
  exit 0
}

$signedPaths = @($toSign | ForEach-Object { $_.FullName })

if ($toSign.Count -eq 0) {
  Write-Note 'Nothing to sign -- skipping signtool and Azure sign-in.'
} else {

  # --- 1. signtool ---------------------------------------------------------

  Write-Step 'Step 1/4: locate signtool.exe'
  $Signtool = Resolve-Signtool
  if (-not $Signtool) {
    Write-Fail 'signtool.exe not found. Install the Windows SDK (winget Microsoft.WindowsSDK.10.0.22621).'
    exit 1
  }
  Write-Ok "signtool: $Signtool"

  # --- 2. Azure auth -------------------------------------------------------

  Write-Step 'Step 2/4: Azure authentication'
  $Az = Resolve-Az
  if (-not $Az) {
    Write-Fail 'az.exe not found. Install the Azure CLI (winget Microsoft.AzureCLI).'
    exit 1
  }
  Write-Note "az: $Az"

  if ($SkipAzLogin) {
    Write-Note 'SkipAzLogin set; assuming current session is authenticated.'
  } else {
    $whoami = & $Az account show --only-show-errors 2>$null
    if ($LASTEXITCODE -eq 0) {
      Write-Note 'az session already authenticated.'
    } else {
      Write-Note "az login --tenant $Tenant (browser will open)..."
      & $Az login --tenant $Tenant --only-show-errors | Out-Null
      if ($LASTEXITCODE -ne 0) { throw 'az login failed' }
    }
    & $Az account set --subscription $SubscriptionId --only-show-errors 2>$null
  }
  Write-Ok 'authenticated'

  # --- 3. Trusted Signing dlib ---------------------------------------------

  Write-Step 'Step 3/4: ensure Trusted Signing dlib is present'
  $Dlib = Ensure-TrustedSigningDlib
  Write-Ok "dlib: $Dlib"

  $metadata = @{
    Endpoint = "https://$EndpointSlug"
    CodeSigningAccountName = $AccountName
    CertificateProfileName = $CertificateProfile
    CorrelationId = [Guid]::NewGuid().ToString()
  } | ConvertTo-Json -Depth 3
  $metadataPath = Join-Path $env:TEMP "greatemail-ts-metadata-$([Guid]::NewGuid()).json"
  # Write UTF-8 WITHOUT a BOM. PowerShell 5.1's `Set-Content -Encoding UTF8`
  # emits a BOM (`EF BB BF`) which the Trusted Signing dlib's
  # System.Text.Json parser rejects.
  [System.IO.File]::WriteAllText($metadataPath, $metadata, [System.Text.UTF8Encoding]::new($false))

  # --- 4. sign + verify ----------------------------------------------------

  try {
    Write-Step "Step 4/4: sign + verify $($toSign.Count) files"
    # signtool takes many files per call, so sign in batches: one
    # signtool run per batch instead of one per file. 25 paths keeps the
    # command line far below Windows' 32K-character limit.
    $batchSize = 25
    for ($i = 0; $i -lt $signedPaths.Count; $i += $batchSize) {
      $last  = [Math]::Min($i + $batchSize, $signedPaths.Count) - 1
      $batch = @($signedPaths[$i..$last])
      Write-Note ("signing files {0}-{1} of {2}" -f ($i + 1), ($last + 1), $signedPaths.Count)
      & $Signtool sign `
        /v `
        /debug `
        /fd SHA256 `
        /td SHA256 `
        /tr 'http://timestamp.acs.microsoft.com' `
        /dlib $Dlib `
        /dmdf $metadataPath `
        $batch
      if ($LASTEXITCODE -ne 0) { throw "signtool sign failed (exit $LASTEXITCODE)" }

      & $Signtool verify /pa $batch
      if ($LASTEXITCODE -ne 0) { throw "signtool verify failed (exit $LASTEXITCODE)" }
    }
    Write-Ok 'signed + verified'
  } finally {
    Remove-Item $metadataPath -ErrorAction SilentlyContinue
  }
}

# --- final check: nothing unsigned may ship ---------------------------------

# Smart App Control blocks ANY unsigned file the app loads, so one miss
# is enough to stop the app on those PCs. Re-read every signature rather
# than trusting signtool's exit codes. A file we signed must also carry
# a timestamp: Trusted Signing certs live ~3 days, and without the
# timestamp the signature goes invalid when the cert expires.
Write-Step 'Final check: every .exe / .dll in the publish dir'
$problems = @()
foreach ($f in Get-PeFiles $PublishDir) {
  $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
  $rel = Get-RelPath $f.FullName
  if ($sig.Status -ne 'Valid') {
    $problems += "$rel  ($($sig.Status))"
  } elseif (($signedPaths -contains $f.FullName) -and -not $sig.TimeStamperCertificate) {
    $problems += "$rel  (signed but not timestamped)"
  }
}
if ($problems.Count -gt 0) {
  Write-Fail 'These files would ship without a usable signature:'
  $problems | ForEach-Object { Write-Host "           $_" -ForegroundColor Red }
  exit 1
}
Write-Ok 'every .exe / .dll is validly signed'

$exePath    = Join-Path $PublishDir 'GreatEmailApp.exe'
$signedSize = (Get-Item -LiteralPath $exePath).Length
$signedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exePath).Hash

# Zip name follows publish.ps1: dist\GreatEmailApp-v<csproj Version>.zip
$csproj  = Join-Path $RepoRoot 'src\GreatEmailApp\GreatEmailApp.csproj'
$version = '<version>'
if (Test-Path -LiteralPath $csproj) {
  $pg = ([xml](Get-Content -LiteralPath $csproj)).Project.PropertyGroup |
    Where-Object { $_.Version } | Select-Object -First 1
  if ($pg -and $pg.Version) { $version = $pg.Version }
}
$zipPath = Join-Path $RepoRoot "dist\GreatEmailApp-v$version.zip"

Write-Host ''
Write-Host 'Release files ready.' -ForegroundColor Green
Write-Host "  Signed:  $($toSign.Count) files"
Write-Host "  File:    $exePath"
Write-Host ("  Size:    {0:N0} bytes ({1:N1} MiB)" -f $signedSize, ($signedSize/1MB))
Write-Host "  SHA-256: $signedHash"
Write-Host ''
Write-Host 'Next: zip the signed publish dir (replaces the unsigned zip publish.ps1 made):' -ForegroundColor Yellow
Write-Host "  Compress-Archive -Path '$PublishDir\*' -DestinationPath '$zipPath' -Force" -ForegroundColor Gray
Write-Host 'Do NOT re-run publish.ps1 to re-zip: it deletes the publish dir and'
Write-Host 'rebuilds it, which throws every signature away.'
Write-Host ''
Write-Host 'Heads up: SmartScreen reputation is build-up, not EV-instant.'
Write-Host 'First few hundred downloads of any new artifact still show'
Write-Host '"Windows protected your PC" until enough installs accrue.'
