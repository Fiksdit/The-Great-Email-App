---
name: preflight
description: "TRIGGER THIS SKILL before starting ANY task on The Great Email App. Call it when: the user says 'preflight', 'check yourself', 'read the instructions', 'follow the rulebook', 'start fresh', or at the beginning of any new session. This skill enforces the AI Session Start Checklist from the rulebook and prevents Claude from guessing, assuming, or working on the wrong files."
---

# Pre-Flight Checklist — The Great Email App

## Purpose

This skill exists because AI sessions start blank. Without this checklist the AI will skip reading files before editing them, assume things that aren't true, and make multiple failed attempts instead of verifying fundamentals first. This is the hard stop that prevents that.

**Complete every step below before writing ANY code or file output.**

---

## Step -1: Name the Session (PC + date + ACT/ARCH)

The owner works on several PCs, and the Claude app lists every PC's sessions together. Same format as the owner's other apps (from the fiksdit app, adopted here 2026-12-17).

**Format:** `<BOX> <MM/DD>[ <Nth>] ACT · TGEA[ · <brief>]`

| PC (`hostname`) | BOX |
|---|---|
| `XPS_Laptop` | `XPS` |
| `OG_Dell_Laptop` | `OG` |
| `Main_PC` | `MAIN` |
| `Workstation` / `DELL_WKSTN1` | `WKSN` |
| `POS1` | `POS` |
| `Nitro` | `NTRO` |
| `Alienware_PC` | `ALNW` |
| `TAMISOFFICE` (Tami's office PC) | `TAMI` |
| anything else | **ask the owner**, then add the row here. Don't invent one |

- **`<MM/DD>`**: the local date the session started, from PowerShell `Get-Date -Format "MM/dd"`. It doesn't change if the session runs into another day.
- **`<Nth>`**: only for the 2nd or later session on this PC that day. Call `mcp__ccd_session_mgmt__list_sessions` with `include_archived: true` and `limit: 50` (it leaves out the current session) and count titles starting `<BOX> <MM/DD>`, **in every project folder**: none → no ordinal, 1 → `2nd`, 2 → `3rd`.
- **`ACT`**: active. `/eod` Step 6.5 changes it to `ARCH`. If the owner carries on in a session after its EOD, change it back to `ACT`.
- **`TGEA`**: this app, so sessions from different apps can be told apart.
- **`· <brief>`**: a few words on the main work, added once the task is known and updated as the day goes. Never drop or reorder the PC, date, `ACT`/`ARCH` or app.
- **How:** `mcp__ccd_session_mgmt__set_session_title` with `session_id: "self"` (load both tools with ToolSearch if deferred). If the owner typed a title himself, the app asks him to approve the change; that's expected. If the tools don't exist (Claude Code in a terminal), skip this step and say so.

Examples: `XPS 12/17 ACT · TGEA` · `NTRO 12/17 2nd ARCH · TGEA · spam checks`

**Output:** "Session title: `<title>`."

---

## Step 00: New-PC Setup (run once per machine)

Skip if `dotnet --list-sdks` already shows an 8.0.x SDK. Otherwise this is the bootstrap to make the repo buildable on a fresh Windows box.

**Required toolchain**
- .NET 8 SDK (the runtime alone is NOT enough — `dotnet build` needs the SDK).
- Git (assumed; the repo is already cloned if you're reading this).
- Windows 10/11 with WPF support — this app is `net8.0-windows` WPF, **Windows-only**.

**Install via winget (preferred — no admin prompt for current user):**
```bash
winget install Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements --silent
```
After install, `dotnet` lives at `C:\Program Files\dotnet\dotnet.exe`. In a fresh Git Bash session it may not be on PATH yet — either restart the shell or prepend it for the current session:
```bash
export PATH="/c/Program Files/dotnet:$PATH"
```

**Verify, restore, build, run:**
```bash
cd "<repo>/src"
dotnet --version              # expect 8.0.x
dotnet restore GreatEmailApp.sln
dotnet build   GreatEmailApp.sln -c Debug
# launch the built exe (do NOT use `dotnet run` for a WPF WinExe target)
( cd GreatEmailApp/bin/Debug/net8.0-windows && start "" GreatEmailApp.exe )
```

**Expected first build:** 0 errors, ~30 warnings (CA1822 / CA1861 / CA1001 / NU1902 MailKit advisory). Warnings are pre-existing — do not "fix" them as part of setup.

**No "How is Claude doing this session?" survey, on any PC (James, 2026-12-17: "i don't ever want to see it again"):** the repo's `.claude/settings.json` turns it off for sessions in this project. For every other folder on the PC, make sure `~/.claude/settings.json` has `"feedbackSurveyRate": 0` and `"CLAUDE_CODE_DISABLE_FEEDBACK_SURVEY": "1"` under `env`; add them if missing (merge, never replace the file). Sessions already open keep showing it until the Claude app is fully quit from the tray and reopened. Don't add `DISABLE_TELEMETRY` unless James asks: it also turns off usage data and can disable Remote Control.

**Per-machine state that does NOT live in the repo:**
- IMAP/SMTP passwords are stored in **Windows Credential Manager** (per rulebook auth pattern). Each new PC needs accounts re-added through the in-app Add Account dialog — credentials don't sync across machines.
- `auth.dat` (DPAPI-encrypted Firebase refresh token) is keyed to the Windows user — it doesn't roam.
- `sync-meta.json` (last-pushed timestamp, see FIX-2026-04-30-002) is local-only and intentionally never synced. Don't ship it across machines.
- User settings persist locally; first-launch defaults on a new box pull the cloud snapshot down via Firebase Auth, see "Fast path" below.

**Fast path for a new user PC (no rebuild needed)** — the user almost never wants to clone + build on every PC. The shipping path is:
1. Download the latest release zip from https://github.com/Fiksdit/The-Great-Email-App/releases (look for `GreatEmailApp-vX.Y.Z.zip`).
2. Extract anywhere; run `GreatEmailApp.exe`. Requires the .NET 8 Desktop Runtime (winget: `Microsoft.DotNet.DesktopRuntime.8`). The zip is the app itself, not an installer. On Windows 11 with Smart App Control on, v0.14.0 and earlier close with no message at all, even with Run as administrator, because their DLLs are unsigned (`release.ps1` signed only the exe). See "Known launch blocker" below. Hit on `TAMISOFFICE` 2026-12-17; it ran once Smart App Control was off.
3. Settings → Sync → Sign in with Google. The SyncCoordinator pulls the user's accounts/settings from Firestore automatically (`users/{uid}/settings/profile`).
4. Settings → Sync → **Unlock with passphrase** (password vault, rulebook §7C) — restores every IMAP password to Credential Manager. Only if the vault was never set up (or the passphrase is lost) re-enter each password via the sidebar "Enter password" link.
5. Future code updates land via Settings → About → Check for updates → Download & install.

**A PC for someone other than James** (e.g. Tami on `TAMISOFFICE`, set up 2026-12-17): skip steps 3–4. Signing in to Sync with James's Google account copies James's mail accounts onto their PC. Use the sidebar **Add account** instead. Typing a fiksdit.com address fills in everything else: `mail.fiksdit.com`, IMAP 993 SSL/TLS, SMTP 465 SSL/TLS, and the full address as the username. They type only their display name (the From name people see) and their password, then Test Connection → Add Account. A forgotten password is reset in InMotion cPanel → Email Accounts → Manage.

Only build from source when actively developing.

**Output:** ".NET 8 SDK [installed / already present]. Build: [N errors / N warnings]. App launched: [PID]."

**Known launch blocker — Smart App Control (Windows 11):** if the exe exits within seconds and Event Viewer → Application shows `.NET Runtime` `FileLoadException ... An Application Control policy has blocked this file (0x800711C7)` on one of our DLLs (`GreatEmailApp.Core.dll`, `GreatEmailApp.dll`, `MailKit.dll`, ...), Smart App Control is blocking an unsigned file. `Microsoft-Windows-CodeIntegrity/Operational` events 3033/3077 name the same file. Smart App Control allows a file it doesn't know only if it has a valid signature; there's no reputation wait and no "run anyway". Check which files are unsigned with `scripts/release.ps1 -PublishDir <app folder> -DryRun` (read-only, no Azure needed). Local Debug builds are never signed, so they're always blocked. Releases up to v0.14.0 signed only the exe, so they're blocked too. From FIX-2026-12-17-002 on, `release.ps1` signs every `.exe`/`.dll` and refuses to finish if one is left unsigned, and the app shows a "blocked by Windows" message naming the file instead of closing silently. Check read-only with `(Get-MpComputerStatus).SmartAppControlState`. It's a system security setting — never change it yourself; tell the owner to turn it off at Windows Security → App & browser control → Smart App Control settings, or install a release signed with the new `release.ps1`. Hit on the jreed PC 2026-11-21 and `TAMISOFFICE` 2026-12-17; turned off on both.

**Known launch symptom — pure-white window:** if the launched app shows a pure-white client area with no chrome but the cursor turns to a pointer over interactive zones, this is a WPF hardware-rendering pipeline bug — already mitigated. The `RenderOptions.ProcessRenderMode = SoftwareOnly` line at the top of `App.OnStartup` is the fix; do not remove it. See FIX-2026-04-30-001 in `Project/logs/fix_log.md`.

**Known sync hazard — never push an empty roster to seed:** if the user signs in before adding accounts, the cloud document gets seeded with `accounts: []`. With auto-sync on, every later device launch could overwrite local edits. Mitigated by `SyncCoordinator.ShouldPreferLocalOver` + `sync-meta.json`. See FIX-2026-04-30-002 in `Project/logs/fix_log.md`. Do NOT bypass these guards "just to make sync simpler" — they exist because the simpler version cost the user real data.

---

## Step 0.1: Which build is the user actually running?

Critical on any machine where both a release install and a source checkout exist (this is the default on James's main desktop). Skipping this causes hours of "my fix didn't appear" confusion that the user has already lived through once — see session log 2026-05-12.

**Check both locations:**
- Installed release: `C:\Users\<user>\AppData\Local\Programs\GreatEmailApp\GreatEmailApp.exe`
- Dev Debug build: `<repo>\src\GreatEmailApp\bin\Debug\net8.0-windows\GreatEmailApp.exe`

Compare timestamps with `Get-Item` (PowerShell) on both paths. If both exist they are **two separate apps writing to the same** `%LOCALAPPDATA%\GreatEmailApp\` state directory.

**Then ask explicitly which one the user is launching from their shortcut / taskbar.** Do not assume the Debug build is the one being tested just because it's the freshest binary. James's normal workflow on this PC is the **installed release**, updated in-app via Settings → About → Check for updates (pulls the latest GitHub release).

**Delivery flow for a fix to reach the installed app:**
1. Commit + push to GitHub.
2. On the dev PC (where releases are cut), pull, build a release, tag, and push.
3. In the installed app, click Settings → About → Check for updates.

Until step 3 runs, fixes in `bin\Debug\` are invisible to the user's normal workflow. The `/relaunch` skill targets the Debug build — only invoke it when the user has explicitly said "test the dev build" or you've agreed to verify a fix at the source level. Otherwise, just commit and let the release flow do its job.

**Output:** "Installed release: [path · mtime / not present]. Dev Debug build: [path · mtime / not present]. User confirmed launching from: [installed / debug]."

---

## Step 0: Session Log

Before anything else, make sure today's session log exists.

1. Check for `Project/sessions/session-YYYY-MM-DD.md` (today's date — replace with actual date).
2. If missing, create it with this header:
   ```md
   # Session Log — YYYY-MM-DD
   Raw shorthand notes. Local only (gitignored). EOD summary lives in session-summary-YYYY-MM-DD.md.
   ```
3. Append one line after every meaningful unit of work throughout the session:
   - Fix applied → `HH:MM  FIX-YYYY-MM-DD-NNN  <one-line summary>`
   - Finding → `HH:MM  INVESTIGATE  <what you found>`
   - Blocker → `HH:MM  BLOCKER  <what's blocking>`
   - Commit → `HH:MM  COMMIT  <sha>  <subject>`
   - Decision → `HH:MM  DECISION  <what was decided>`
4. The EOD skill consumes this file. If it doesn't exist, the end-of-day summary will be missing half the work.
5. **Bug fixes go in two places.** The session log gets the one-line `FIX-YYYY-MM-DD-NNN` shorthand. The structured entry — symptom, what was tried, what worked, files moved — goes in `Project/logs/fix_log.md` via `/log-fix` (see rulebook §16 Fix Log Protocol). The session log is short-term memory; the fix log is the permanent audit trail.

**Output:** "Session log: Project/sessions/session-YYYY-MM-DD.md — [created / exists, will append]."

---

## Step 1: Git Sync

1. Run `git status` — are there uncommitted files from a previous session?
2. If yes: commit stragglers with a `chore:` message before starting new work. Never leave files between sessions.
3. Run `git pull origin main` — ensure local is up to date.
4. Run `git config core.hooksPath .githooks`. This turns on the check before each push (build + tests, `.githooks/pre-push`) on this PC; safe to repeat. Never push with `--no-verify` unless the owner says so.

**Output:** "Git: [clean / N straggler files committed]. Up to date with origin."

---

## Step 1.5: Pick Up Where the Last Session Stopped

Do this after the pull, so a summary from another PC is included.

1. **Last handoff.** Open the newest summary **by filename**, not by file time (a pull restamps every file): `ls Project/sessions/session-summary-*.md | sort | tail -1`. Read **Next Session Must Do First**, **Blockers** and **Bugs Discovered (Open)**. If there are no summaries yet, use the roadmap and `git log`.
2. **`Project/needs-testing.md`**: what's waiting for the owner to test, do or answer.
3. **`Project/owner-requests.md`**: how the owner likes to work (applies to this whole session), and requests that haven't gone anywhere yet.
4. Check anything you're about to call open against the roadmap and `git log`; a later session may have finished it.

**Then:** if the owner gave a task, do that task and mention the handoff in one line. If not, recommend the top handoff item that doesn't need the owner, and list what does. When the owner asks for something new, record it in `owner-requests.md` **before** starting it.

**Output:** "Last session [date]: next up [item]. Waiting for the owner: [N] tests, [N] questions."

---

## Step 2: Read the Rulebook

Read `Project/rulebook.md`. Focus on sections relevant to the current task:
- **§1** — AI Session Start Checklist (follow literally)
- **§2** — Surgical Change Rule (if it works, don't touch it)
- **§8** — Known Issues (is this already diagnosed?)
- **§9** — CRUD Standards (return shapes, validation, limits)
- **§14** — Query & Data Limits (every list query needs an explicit limit)
- Any section specifically relevant to today's task

**Output:** "Rulebook read. Relevant sections: [list them]."

---

## Step 3: Check Known Issues + Fix Log

Two places to check before assuming this task is fresh ground:

1. **Rulebook §8 Known Issues table** — is the current task already listed there?
2. **`Project/logs/fix_log.md`** — search for any prior `FIX-YYYY-MM-DD-NNN` entry on the same file, area, or symptom. If one exists:
   - Read its **Tried** field — **do not repeat a failed approach**
   - Read its **Fix** field — the bug may already be solved and your job is to verify it didn't regress
   - Read its **Files changed** + **Rulebook** fields for context

This is the single highest-leverage step in the whole preflight. The fix log exists specifically so future sessions don't re-run debugging paths that already failed. Skipping it means burning hours rediscovering things that are already documented.

**Output:** "Known Issues: [relevant § entry / none]. Fix log: [matching FIX-NNN if found / no prior entries on this area]."

---

## Step 3.5: Protected File Check ⛔

Before identifying files, check whether the task involves ANY protected file. **This is a hard stop.**

Protected files are any file with a `🔒 LAYOUT` or `🔒 PROTECTED` banner in its header, plus any file listed in the rulebook's Layout File Protection section.

**If the task modifies any protected file:**

1. **STOP.** Do not proceed.
2. State: "⛔ This task touches a protected file: [path]. Explicit owner approval required."
3. Describe exactly what the change would be and why.
4. **Wait for James Reed to approve before proceeding.**

**Output:** "Protected file check: [no protected files involved / ⛔ BLOCKED — [path] is protected, awaiting owner approval]."

---

## Step 4: Identify the Files

Before touching ANY file:

1. **What file am I modifying?** State the exact path.
2. **Is that file actually used where I think it is?** Grep to verify it's imported:
   ```bash
   grep -r "ComponentName\|functionName" src/ --include="*.ts" --include="*.tsx"
   ```
3. **What is the current rev?** Read the file header.
4. **Does this file have tests?** If yes, note them — changes must not break them.

**Output:** "File: [path] · Rev [N] · Imported by [file(s)] · Tests: [yes/no/none]"

---

## Step 5: Verify the Database (if DB-touching code)

If the task involves any database read or write:

1. Check the actual schema — column names, types, constraints, NOT NULL, defaults
2. Check existing query patterns in the codebase before writing new ones
3. Never invent business rules, filters, or exclusions the owner didn't request

**Output:** "Schema verified for [table]. Key columns: [list]. Constraints: [list]."

If not DB-touching: "No DB changes — skipping schema verification."

---

## Step 6: State the Plan

Before writing a single line of code:

1. **What exactly am I changing?** List specific files and specific changes.
2. **What am I NOT changing?** Explicitly state what stays untouched.
3. **What format?** Full file output or CCCP?
4. **What's the risk?** Could this break anything else?

**Output:** The plan, in a few plain lines. **Then start; don't wait for a go-ahead** (owner, 2026-12-17).

**Stop and ask first only when the work:**
- could delete, move or send the owner's real mail, or overwrite synced settings or the account list
- cuts a release
- adds a library, a network connection or an outside account
- changes a decision in the roadmap Decision Log, or a screen or behavior the owner already approved, beyond what was asked
- touches a protected file
- is ambiguous, or is a choice only the owner can make
- goes beyond the request (a new screen, table or folder it doesn't call for)

Ask with a recommendation, and keep working on whatever doesn't depend on the answer. A yes covers that piece of work; don't ask again for each step of it.

---

## Step 7: Verify After First Attempt

If a fix doesn't work on the first try:

1. **STOP.** Do not try a second variation of the same approach.
2. Re-verify: is the component actually rendered on the affected page?
3. Re-verify: is the file you edited actually imported where you think?
4. State what you found before proposing anything new.
5. After 3 failed attempts: stop and ask the user to provide the file directly.

**Never do more than 2 attempts without re-verifying fundamentals.**

---

## Quick Reference: Code Standards

- Read the file before modifying it — always
- File header: Created / Revised / Rev / Changed-by on every AI-touched file
- Correct auth pattern: `IMAP/SMTP via MailKit (passwords in Windows Credential Manager); Firebase Auth via Google sign-in for settings sync (Phase 4)`
- Return shape: `{ success: true, data } | { success: false, error }`
- All list queries: explicit `.limit()` — see §14
- No `useEffect` for data fetching (if using React)
- No placeholders, stubs, or TODOs
- TypeScript: no `as any` — use proper types

---

## Exact Replication Protocol

When the user says "do the same thing on [file B]" or "apply this fix to [other files]":

1. **Re-read the file you just changed** — get the exact diff (before vs after).
2. **Read the target file** — find the corresponding section.
3. **Apply the identical pattern** — same structure, same naming convention, same approach. Do not "improve" or "adapt" it.
4. **Diff-check yourself** — verify the structural change is identical between files (adjusted only for inherently different names).

**Why:** AI repeatedly applies the same fix differently across sibling files in the same session. This creates inconsistency and wastes time re-doing the work.

---

## The Golden Rule

**If you don't have the file, don't guess.** Read it. If you can't find it, use grep or glob. You have the tools — use them. Never assume a file's contents, a component's location, or a database column's name.
