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

## Other 5DLS apps (checked the same day)

| App | Signing today | Action | Microsoft registration? |
|---|---|---|---|
| Print Maestro | Electron signs inner files + installer; installer verified FIKS'D IT 2026-05-15 | Verify every file on next build | No |
| The Great File Finder | `release.ps1` signs ONE file | Port every-file signing before next release | No |
| The Great File Organizer | `release.ps1` signs ONE file; installed leftovers on Main PC all unsigned | Port every-file signing | No |
| The Great File Restorer | `release.ps1` signs ONE file | Port every-file signing | No |
| The Great Email App | Fixed (every file) | Release v0.15.0 signed with Rev 3 | **Yes, done 2026-12-17** |

Each app has its own `Project/signing-check-2026-12-17.md` with these steps. ## Two different Azure things (do not mix them up)

| | **Code signing** | **Microsoft app registration** |
|---|---|---|
| What it's for | Proves the program came from FIKS'D IT, so Windows (SmartScreen, Smart App Control) trusts it | Only for an app with a **"Sign in with Microsoft"** button (Hotmail / Outlook.com login) |
| Where in Azure | Artifact Signing account **Fiksdit-Signing** → certificate profile **PrintMaestro** | Entra ID → App registrations |
| Shared? | **One profile signs every 5DLS app.** "PrintMaestro" is only the profile's name in Azure; Windows shows the publisher as **FIKS'D IT** on all of them. The Basic plan allows a limited number of profiles, so there is no need for (and no paying for) a second one | One registration per app that has the button. Free. Today only **The Great Email App** has one (client ID `3a1ad304-a992-4df2-9258-f63b29ae8719`, registered 2026-12-17) |
| Shows in the portal | Certificate profiles list | App registrations → **All applications** (NOT "Owned applications": James's login is a guest-type account in that directory, so "Owned" looks empty even when it worked) |

## The lesson from the email app (2026-12-17)

Its release script signed **only the main .exe**. Windows 11 **Smart App Control** then blocked the first **unsigned DLL** and the app closed silently on Tami's PC. Fix = sign **every .exe and .dll** in the release folder, then verify none is left unsigned. The working script: `B:\The-Great-Email-App\scripts\release.ps1` (Rev 3, FIX-2026-12-17-002) with `-PublishDir` and `-DryRun`. Full story: `B:\The-Great-Email-App\Project\signing-findings-2026-12-17.md`.

Account-wide items (same for every app): certificate profile shows **expiry 2026-12-19** (check before the next signing run after that date); Azure shows **updated artifact-signing terms waiting for James to accept**; the `az` sign-in for signing lapses after 90 days unused (`az login --tenant a907e5a2-c0fe-4581-b73d-70c3fcbefd79 --scope "https://codesigning.azure.net/.default"`). Signing only works on James's main desktop (B:), where the tools are installed.


## 2026-12-18 update (Main PC)
- Updated Microsoft Terms of Use for Artifact Signing (dated 2026-05-04) ACCEPTED in the Azure portal (Fiksdit-Signing -> Identity validations banner), on James's instruction. Banner gone.
- Certificate profile PrintMaestro: Active, expiry now shows 12/20/2026. It is a short-lived, self-renewing certificate, so that date moves forward every day; it is not a real expiry. Identity validation valid to 8/3/2028.
- Hotmail + Gmail sign-in tested OK by Pam and Tami (needs-testing row 9).
