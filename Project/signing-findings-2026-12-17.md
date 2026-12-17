<!-- FILE: Project/signing-findings-2026-12-17.md
     Created: 2026-12-17 | Rev: 1
     Changed by: Claude Opus 5.5 on behalf of James Reed (Main PC / Alienware_PC, Firebase coordinator session) -->

# Code-signing findings: 2026-12-17

James asked for this after another session reported the app "not signed," when he knew it had been signed months ago.

## Short answer

**The app was signed. Only part of it was.** Since the Trusted Signing setup (commit `224ecd9`, May 2026) the release script signed **only `GreatEmailApp.exe`**. The other 13 program files in the release (the app's own DLLs and its libraries) were never signed. Windows 11 **Smart App Control** on Tami's PC (`TAMISOFFICE`) allowed the signed exe, then blocked the first unsigned DLL (`GreatEmailApp.Core.dll`), so the app closed with no window. Full diagnosis: `Project/logs/fix_log.md` → FIX-2026-12-17-002.

## What exists in Azure (checked in the portal today)

| Item | Value |
|---|---|
| Signing account | **Fiksdit-Signing** (Artifact Signing Account, formerly "Trusted Signing"), Basic tier, Central US, resource group `trusted-signing`, subscription **5DLS** (`7376ef6f-…618f`), the only subscription |
| Identity validation | FIKS'D IT, Public, **Completed**, valid until **2028-08-03** |
| Certificate profile | **PrintMaestro**, Public Trust, subject `CN=FIKS'D IT, O=FIKS'D IT, L=Sedalia, S=Missouri, C=US`, **Active**, portal shows **expiry 2026-12-19** (meaning not confirmed; see open items) |
| Other directories on the login | "Lowe's Companies Inc" and "Voyager" are Teams guest invites, no subscription, nothing to do with signing |

**"PrintMaestro" is only the profile's name inside Azure.** Windows shows the publisher as **FIKS'D IT** on every app signed through it (verified on `GreatEmailApp.exe` with `Get-AuthenticodeSignature`). One profile covers all the 5DLS apps (Print Maestro, The Great File Finder / Organizer / Restorer, The Great Email App); no extra profiles are needed.

**Azure does not list signed apps by name.** It only records signing requests if diagnostic logging is enabled on the account (not enabled today), and even then as file fingerprints. The list of what is signed lives in each repo's `release.ps1`.

## What was done today

1. **Signed the existing v0.14.0 release in full** (no code changes; same build Tami has). On Main PC (`Alienware_PC`, the box with the signing tooling): unzipped `dist/GreatEmailApp-v0.14.0.zip` to `dist/v0.14.0-resign/`, ran `scripts/release.ps1 -PublishDir dist/v0.14.0-resign` (the FIX-2026-12-17-002 version that signs every file). Result: **13 files signed + timestamped, final check "every .exe / .dll is validly signed."**
2. Re-zipped as **`dist/GreatEmailApp-v0.14.0.zip`** (2026-12-17 17:01 CT, SHA-256 `11E2749DCEC7B0BE33A3DD2A2F300D9ADE8CDD5D63BBF65C655368D6121C4208`). Re-checked inside the zip: **24 of 24 files Valid** (14 FIKS'D IT, the rest Microsoft / .NET / other publishers' own signatures). Exe SHA-256 `D2E1FF30…909B78`.
3. Kept the old zip as `dist/GreatEmailApp-v0.14.0-ORIGINAL-exe-only-signed.zip` (exe-only signing, do not hand out).
4. `dist/` is gitignored, so the zips live only on this PC.

## Open items

- **Copy the new zip to Tami's PC** and replace her v0.14.0 folder. Smart App Control was turned **off** on `TAMISOFFICE` on 2026-12-17 to let the app start; Microsoft documents that it can't be turned back on without reinstalling Windows, so her PC no longer proves the fix. **Needs-testing row 7** (start a fully signed release on a PC with Smart App Control **on**) still needs a different PC.
- **Certificate profile shows "Expiry 2026-12-19"** (two days out). Not yet confirmed whether signing stops on that date or the profile renews from the portal; identity validation is good to 2028. Check before the next signing run after 12-19.
- **Azure banner:** "The Microsoft terms of use for artifact signing have been updated. Review and accept." Unaccepted terms may block signing later; accepting is James's click.
- **Azure sign-in for signing** (`az` token for `codesigning.azure.net`) was valid until 18:16 today; it lapses after 90 days unused (see `scripts/SIGNING.md`).
- **Next release (v0.15.0):** build with `publish.ps1`, sign with `release.ps1` (every file), zip with the line it prints. Never re-run `publish.ps1` to re-zip.
- The other 5DLS apps (TGFF, TGFO, TGFR, Print Maestro) may have the same exe-only gap; worth running `release.ps1 -DryRun`-style checks on their latest releases.
