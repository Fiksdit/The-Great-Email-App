<!-- FILE: scripts/SIGNING.md
     Created: 2026-05-28 | Revised: 2026-12-17 | Rev: 5
     Changed by: Claude Opus 5.5 on behalf of James Reed -->

# GreatEmailApp release signing

Code-signing pipeline for **every `.exe` and `.dll`** in the publish dir
produced by `publish.ps1`. Closes the **P2-TD-7 "Code signing for the
installer"** roadmap item.

> **Every file, not just the exe (FIX-2026-12-17-002).** Until v0.14.0
> only `GreatEmailApp.exe` was signed. Windows 11 **Smart App Control**
> checks every file a process loads; for a file Microsoft's cloud
> service doesn't know yet (every new build), it allows it only if it
> has a valid signature, with no "run anyway" button. On Tami's PC
> (2026-12-17) the signed exe started, the unsigned
> `GreatEmailApp.Core.dll` was blocked (`0x800711C7`), and the app
> closed without a window. `release.ps1` now signs every `.exe`/`.dll`
> that isn't already validly signed (third-party ones such as MailKit
> included; an Authenticode signature doesn't touch a .NET strong
> name) and fails if anything in the folder is left unsigned.

The setup is identical to TGFF/TGFR/TGFO by design — the same Azure
Trusted Signing account, certificate profile, and CN are reused
across all 5DLS apps (PrintMaestro, TGFF, TGFO, TGFR, Email Bin).
See [Why the cert profile is named PrintMaestro](#why-the-cert-profile-is-named-printmaestro).

## One-time tooling install

```powershell
winget install Microsoft.AzureCLI                 # ~500 MB
winget install Microsoft.WindowsSDK.10.0.22621    # ~6 GB
```

These install once per machine and are then shared across every 5DLS
app that needs to sign. If you've already done this for any other
5DLS app, you're done — `release.ps1` finds them automatically.

> **✅ Tooling status on James's main desktop (`B:`) — installed 2026-05-28:**
> - Azure CLI 2.86.0 at `C:\Program Files\Microsoft SDKs\Azure\CLI2\`
> - Windows SDK 10.0.26100.0 at `C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe`
> - `Artifact Signing Certificate Profile Signer` role granted to
>   `jreed_fiksdit.com#EXT#@jreedfiksdit.onmicrosoft.com` on the
>   `PrintMaestro` cert profile.
>
> No further per-machine or per-account setup needed on this box.
> Same applies to every other 5DLS repo — they all use the same shared
> tooling. First-ever successful sign was TGFO.App.exe on 2026-05-28
> 18:12 — see TGFO commit `e0ee7bb` for the SHA-256 + signed-at timestamp.

> **⚠️ signtool hangs with no output? The Azure sign-in has expired (found 2026-12-04, v0.14.0).**
> Azure drops the CLI's refresh token after **90 days unused**
> (`AADSTS700082`). `az account show` still succeeds from the cached
> account, so `release.ps1`'s "already authenticated" check passes and
> `signtool sign` then waits forever for a token. Check before signing:
>
> ```powershell
> az account get-access-token --resource https://codesigning.azure.net --tenant a907e5a2-c0fe-4581-b73d-70c3fcbefd79 --query expiresOn -o tsv
> ```
>
> If that errors, sign in again (opens a Windows account dialog — check
> the taskbar if you don't see it), then rerun `release.ps1`:
>
> ```powershell
> az login --tenant a907e5a2-c0fe-4581-b73d-70c3fcbefd79 --scope "https://codesigning.azure.net/.default"
> ```

## First-time per-Azure-account setup (one-time per signing identity)

The first user to sign with a given Azure account against the
`PrintMaestro` cert profile needs to grant themselves the **Artifact
Signing Certificate Profile Signer** role on that profile. Generic
Subscription Owner doesn't cover it — the Trusted Signing API checks
for that specific role and fails with `SignerSign() failed` /
`0x80004005` if it's missing.

Run once per Azure user account, after `az login` succeeds:

```powershell
$me = az ad signed-in-user show --query id -o tsv
$profileScope = "/subscriptions/7376ef6f-9922-4235-a540-89bcaf58618f/resourceGroups/trusted-signing/providers/Microsoft.CodeSigning/codeSigningAccounts/Fiksdit-Signing/certificateProfiles/PrintMaestro"
az role assignment create `
  --role "Artifact Signing Certificate Profile Signer" `
  --assignee $me `
  --scope $profileScope
```

Wait ~60s for the role to propagate, then run `release.ps1`.

> **Heads up about the role name:** the role used to be called
> `Trusted Signing Certificate Profile Signer`. Microsoft renamed
> the entire product Trusted Signing → Artifact Signing at some point;
> documentation predating ~mid-2026 still uses the old name and
> **will fail** with `Role 'Trusted Signing Certificate Profile Signer'
> doesn't exist.`

## Build → sign → ship

The recommended flow:

```powershell
# 1. Build the publish dir (existing flow — produces the .exe inside,
#    no zip yet if you stop before the Compress-Archive step).
pwsh scripts/publish.ps1

# 2. Sign every unsigned .exe/.dll in place inside the publish dir.
pwsh scripts/release.ps1

# 3. Zip the signed publish dir with the Compress-Archive line that
#    release.ps1 prints, e.g.
Compress-Archive -Path 'src\GreatEmailApp\bin\Release\net8.0-windows\win-x64\publish\*' `
  -DestinationPath 'dist\GreatEmailApp-v<version>.zip' -Force
```

**Don't re-run `publish.ps1` to re-zip.** It deletes the publish dir
and rebuilds it, which throws every signature away, and the zip it
makes is unsigned again.

To see what an unzipped release shipped unsigned, on any PC (no Azure,
no signtool):

```powershell
pwsh scripts/release.ps1 -PublishDir <unzipped folder> -DryRun
```

Zips can't be signed in any meaningful way — the signed artifacts are
the files inside the zip. SmartScreen checks the `.exe` you open; Smart
App Control checks every `.exe` and `.dll` the app loads.

## What the script does

1. Lists every `.exe`/`.dll` in the publish dir (`runtimes\` included)
   and picks the ones whose signature isn't already Valid. Files
   already signed by their publisher (Microsoft's WebView2 / Sqlite /
   `System.*`, BouncyCastle, ...) are left alone. `-DryRun` stops here.
2. Locates `signtool.exe` under the Windows SDK.
3. Opens a browser for `az login` (one-time per shell session).
4. Downloads `Microsoft.Trusted.Signing.Client` from NuGet into
   `scripts/trusted-signing-dlib/` (cached after first run; about
   10 MB, gitignored).
5. Calls `signtool sign /dlib ... /dmdf <metadata>.json <files>`
   against the Trusted Signing endpoint, 25 files per call, then
   `signtool verify /pa` on them.
6. Re-reads every `.exe`/`.dll` signature in the folder and fails if
   any isn't Valid, or if a file it signed has no timestamp (Trusted
   Signing certs last ~3 days; without the timestamp the signature
   dies with the cert).
7. Prints the SHA-256 of `GreatEmailApp.exe` for release notes, and the
   Compress-Archive line for the zip.

`-ArtifactPath <publish dir>\GreatEmailApp.exe` (the pre-2026-12-17
way to call it) still works and now signs that exe's whole folder.

## Trusted Signing account values

| Param | Env var | Default |
|-------|---------|---------|
| `-EndpointSlug` | `GREATEMAIL_TS_ENDPOINT` | `cus.codesigning.azure.net` (Central US) |
| `-AccountName` | `GREATEMAIL_TS_ACCOUNT` | `Fiksdit-Signing` |
| `-CertificateProfile` | `GREATEMAIL_TS_PROFILE` | `PrintMaestro` |

Resolution order per value: `-arg` > env var > project default.

## Why the cert profile is named `PrintMaestro`

The `Fiksdit-Signing` account was originally set up for the
print-maestro project. **Trusted Signing Basic tier caps the account
at one Public Trust certificate profile per account**, so every 5DLS
app reuses the existing `PrintMaestro` slot rather than creating
separate profiles per app. The Azure resource name is just a label —
the cert that ships in every signed installer has:

```
Subject: CN=FIKS'D IT, O=FIKS'D IT, L=Sedalia, S=Missouri, C=US
```

That's the **Publisher** value Windows displays regardless of which
app is being signed. Upgrading to Premium tier would unlock a second
cert profile if per-app isolation becomes important later.

## Reference Azure values

| Value | What |
|-------|------|
| Subscription friendly name | `5DLS` |
| Subscription ID | `7376ef6f-9922-4235-a540-89bcaf58618f` |
| Resource group | `trusted-signing` |
| Tenant friendly name | `jreedfiksdit.onmicrosoft.com` (a.k.a. `Default Directory`) |
| **Tenant ID** | `a907e5a2-c0fe-4581-b73d-70c3fcbefd79` |
| Identity validation ID | `b410387b-0fc3-45c7-850b-7e4381f6b666` (CN: `FIKS'D IT`) |
| Account name (cert account) | `Fiksdit-Signing` |
| Cert profile name | `PrintMaestro` |
| Cert profile EKU | `1.3.6.1.5.5.7.3.3` (code signing) |
| Leaf cert rotation | Auto — Microsoft issues a fresh short-lived cert per ~3 days; the `signtool /td` timestamp pins each signature to a valid-at-the-time chain. |

Direct portal links:
- [Fiksdit-Signing account overview](https://portal.azure.com/#@/resource/subscriptions/7376ef6f-9922-4235-a540-89bcaf58618f/resourceGroups/trusted-signing/providers/Microsoft.CodeSigning/codeSigningAccounts/Fiksdit-Signing/overview)
- [Certificate profiles list](https://portal.azure.com/#@/resource/subscriptions/7376ef6f-9922-4235-a540-89bcaf58618f/resourceGroups/trusted-signing/providers/Microsoft.CodeSigning/codeSigningAccounts/Fiksdit-Signing/certificateProfiles)

## Code-signing reputation note

Microsoft Trusted Signing (Basic tier) issues OV-equivalent certs.
That means the first few hundred downloads of any new artifact will
trigger SmartScreen's "Windows protected your PC" warning even with a
valid signature. The warning goes away as the artifact's reputation
builds (Microsoft's opaque metric, typically days-to-weeks of normal
download volume). EV-tier certs skip the warning instantly but cost
significantly more and aren't planned for the MVP.

That reputation is a **SmartScreen** thing only: a warning on
downloaded files that the user can click past (More info → Run
anyway). **Smart App Control** is separate: for files it doesn't know,
a valid signature is enough, whatever the download count, and an
unsigned file is blocked with no way past. That's why every file must
be signed (see the note at the top).
