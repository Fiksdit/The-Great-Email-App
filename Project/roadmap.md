# The Great Email App — Master Roadmap
**Created:** 2026-04-29 | **Updated:** 2026-12-31
**Stack:** WPF + .NET 8 (C#) + MailKit + SQLite + Firebase
**Owner:** James Reed (coolman0804@outlook.com)
**Vision:** A clean, fast, native-Windows IMAP email client with Outlook's familiar ribbon UX, dark/light theming, and Firebase-backed settings sync across multiple PCs.

---

## Vision Statement

The Great Email App (TGEA) is a focused desktop email client for power users who run multiple IMAP accounts and want Outlook's familiar ribbon-and-folder layout without the bloat of full calendar/tasks/teams modules (a small Google Calendar side panel is the exception, owner decision 2026-12-30). Settings sync via Firebase so installing on a new PC restores all account configs (passwords stay local, in Windows Credential Manager). Built for fiksdit.com IMAP first, but works with any IMAP server.

### What this app is *really* about

**Search and notifications.** Every other feature serves these two:

1. **The world's best email search.** Years of mail, scanned in milliseconds, with **zero false positives**. No remembering query syntax. No typing `from:` `subject:` `before:`. Just type what you mean and pick what you're searching across — sender, subject, body, date — and the program does the rest. Partial matches by default; an "exact" toggle when you need it. The underlying index lives locally; disk size is not a constraint. Old data can be cleaned up on demand, but the default is to keep everything searchable forever.

2. **Important mail surfaced fast.** Real-time notifications for senders and subjects that matter, learned from the user's actual reading behavior — not from heuristics that flag every newsletter. Ads, marketing, and routine junk are demoted; people you reply to and threads you read are promoted. The user shouldn't have to configure rules to make this work.

These two principles set the bar for every roadmap item: if a change makes search slower, less accurate, or makes notifications noisier, it does not ship.

---

## Priority Tiers

- 🔴 **P0 — Launch Blockers** (must ship before first real user)
- 🟠 **P1 — High Impact** (core email workflow)
- 🟡 **P2 — Competitive Parity** (matches Outlook features)
- 🟢 **P3 — Differentiators** (where TGEA pulls ahead)

---

## 🔴 P0 — Launch Blockers

| ID | Feature | Status | Notes |
|----|---------|--------|-------|
| P0-1 | WPF shell — title bar, ribbon, three-pane layout, status bar | 🔧 IN PROGRESS | Phase 1 |
| P0-2 | Light/dark theme + accent color, tokens from design | 🔧 IN PROGRESS | Phase 1 |
| P0-3 | Resizable panes (sidebar 200–380, mail list 300–560) | 🔧 IN PROGRESS | Phase 1 |
| P0-4 | Add Account dialog with IMAP/SMTP fields + Test Connection | 📋 PLANNED | Phase 2 |
| P0-5 | Windows Credential Manager integration for passwords | 📋 PLANNED | Phase 2 |
| P0-6 | IMAP connection (MailKit) — list folders, fetch messages | 📋 PLANNED | Phase 2 |
| P0-7 | Local SQLite cache for messages | 📋 PLANNED | Phase 2 |
| P0-8 | Send mail via SMTP | 📋 PLANNED | Phase 2 |
| P0-9 | Settings dialog (General, Accounts, Appearance, Sync) | 📋 PLANNED | Phase 3 |
| P0-10 | Settings persistence (`settings.json` in `%LOCALAPPDATA%`) | 📋 PLANNED | Phase 3 |
| P0-11 | Google sign-in (Firebase Auth) | 📋 PLANNED | Phase 4 |
| P0-12 | Firestore settings sync (push/pull on change + on launch) | 📋 PLANNED | Phase 4 |
| P0-13 | First-run sign-in screen with skip path | 📋 PLANNED | Phase 4 |
| P0-14 | **Encrypted IMAP-password sync via passphrase-gated Firestore vault** | ✅ DONE | 2026-05-07. Argon2id + AES-256-GCM. Settings → Sync → "Set up password sync" / "Unlock with passphrase" / "Resync passwords". Replaces the original "passwords never leave the device" rule — see rulebook §7C and decision log. |

**Status key:** `📋 PLANNED` · `🔧 IN PROGRESS` · `⚠️ PARTIAL` · `✅ DONE`

---

## 🟠 P1 — High Impact

Core email workflow that makes the app actually usable.

| ID | Feature | Status | Notes |
|----|---------|--------|-------|
| P1-1 | Compose window (new email, reply, reply all, forward) | ⚠️ PARTIAL | Send closes cleanly (verified live 2026-11-27); New/Forward focus To; contacts autocomplete (963 seeded from Sent). Remaining: address-book UI. |
| P1-2 | Attachment handling (download, preview, attach to outgoing) | ⚠️ PARTIAL | Forward now carries the original's attachments (2026-11-27). Remaining: preview. |
| P1-3 | Mark read/unread, flag, archive, delete | ⚠️ PARTIAL | 2026-11-27: clickable flag toggle, separate Priority mark (rule alerts), all-folders Flagged/Priority views served from a background cache, Clear all. |
| P1-4 | Move-to-folder | ⚠️ PARTIAL | Right-click → Move to (nested submenus, v0.11.7) works. **Toolbar Move button wired up** (T11, 2026-06-12) — opens the same folder picker via shared `Controls/FolderMoveMenu.cs`, targeting the selected message. Remaining: (b) honor multi-select once P1-12 lands. |
| P1-4b | Drag-and-drop email → folder | ⚠️ PARTIAL | **Single message done 2026-12-04** (`1ab1974`, shipped v0.15.0): drag a MailList row onto a Sidebar folder (accent outline on the target), same account only; MoveToFolder refuses a cross-account folder. Not yet checked on screen ([needs-testing.md](needs-testing.md) row 4). Remaining: multi-select drag (P1-12), Shift+drag = copy. |
| P1-5 | Basic in-folder search (sender / email / subject only — strict) | ⚠️ PARTIAL | v0.12.0 wires up the in-list search box, scoped to current folder, matching sender display name + sender email + subject. Body is **deliberately excluded** to avoid false positives. Case-insensitive contains. See Search Roadmap below for the rest of the journey. |
| P1-5a | **Advanced search builder** (toolbar dialog) | 📋 PLANNED | A dialog/flyout with a row per criterion the user picks: *date range*, *sender name*, *sender email*, *subject*, *body*, *folder scope*, *has attachment*, *flagged*, *read state*. Each row defaults to **partial match**, with an **"Exact"** toggle. Multiple rows AND together; an "Any of these" group switches to OR. No query syntax to memorize. Replaces the legacy `from:foo subject:bar` formula. |
| P1-5b | Local full-text index (Lucene.NET or SQLite FTS5) | 📋 PLANNED | Index every message body the user is likely to search. Built incrementally on poll; rebuildable from cache. Disk usage **not a constraint** — accuracy and speed first. Indexing happens off the UI thread; results stream back. See "Search & Index Strategy" below. |
| P1-5c | Cross-folder + cross-account search | ⚠️ PARTIAL | v0.12.5 ships cross-folder server search within the current account (Outlook-style "Search server for more results" link, runs IMAP SEARCH FromContains OR SubjectContains across all selectable folders). Cross-account search and local-FTS-first remain. |
| P1-5d | Junk/marketing demotion in default search scope | 📋 PLANNED | Search excludes Junk + folders the user never opens (read-frequency learning, P1-5e) by default. Toggle "Include all" reveals them. Cuts the "8 million false positives" problem at the source. |
| P1-5e | **Read-frequency learning** | 📋 PLANNED | Per-folder, per-sender open/read counters update on every Open and OnReadStateChanged. The signal feeds: (a) search-scope demotion (P1-5d), (b) notification prioritization (P1-7b), (c) a future "Important" view. Stored locally in SQLite — never synced (per-PC behavior). |
| P1-6 | Auto sync interval (configurable polling per account) | 📋 PLANNED | |
| P1-7 | IMAP IDLE for real-time push where supported | 📋 PLANNED | **Tester ask (Tami, 2026-12-17):** "poor refresh rate". New mail is found by NewMailPoller every SyncIntervalMinutes (default 5). IDLE on the Inbox would show new mail within seconds |
| P1-7b | **Smart notification prioritization** | 📋 PLANNED | Notifications fire instantly for senders/threads with a positive read-frequency signal (P1-5e). Ads/marketing/auto-replies are silently delivered without a balloon. User-tunable "always notify" + "never notify" lists in Settings → Notifications. |
| P1-6 | Auto sync interval (configurable polling per account) | 📋 PLANNED | |
| P1-7 | IMAP IDLE for real-time push where supported | 📋 PLANNED | |
| P1-8 | New mail notifications (Windows toast) | 📋 PLANNED | |
| P1-9 | HTML email rendering with remote-image gating | 📋 PLANNED | WebView2 surface; off when Settings.ShowHtml=false |
| P1-10 | Backstage view (File tab) | 📋 PLANNED | |
| P1-11 | Keyboard shortcuts (Ctrl+R reply, Ctrl+Enter send, Del delete, F5 send/receive, Ctrl+Shift+M new) | ⚠️ PARTIAL | All five wired 2026-06-12 (T7–T9): MainWindow.KeyDown for Del (focus-guarded) / F5 / Ctrl+R / Ctrl+Shift+M; ComposeWindow Ctrl+Enter. **Code-complete, not yet runtime-tested** — needs the T12 smoke pass. |
| P1-12 | Multi-select in mail list (Ctrl+click, Shift+click) + batch archive/delete/move | ✅ v0.16.0 (2026-12-17) | **Tester ask (Tami, 2026-12-17):** "ability to shift to select all". Today the list is an ItemsControl with one SelectedMessage; needs a selection set, Ctrl/Shift/Ctrl+A, then Delete/Move/Mark read on the set |
| P1-13 | First-run onboarding when launched with zero accounts | 📋 PLANNED | Replaces sample data with a guided Add Account flow |
| P1-14 | App icon + branded taskbar/installer presence | 📋 PLANNED | .ico + AppxManifest fields |
| P1-15 | Brand the Google OAuth consent screen | ⛔ REQUIRED before sharing the app beyond the current testers | Currently shows the GCP project ID (`project-6464…`) during sign-in. Set **App name = "The Great Email App"**, support email, logo, privacy/TOS URLs in GCP → APIs & Services → OAuth consent screen. If publishing status is "In production," any change re-triggers Google verification (days). Easier while still in "Testing." No code/rebuild needed. **Owner ask (2026-12-30):** show a company address and name instead of his personal email. The email is the User support email (Google Auth Platform › Branding): it must be the signed-in Google account or a Google Group that account manages, so make a Google account for the company address, add it to the project as Owner or Editor, and pick it there. Per Google's help, the app name shows only after verification. |
| P1-16 | **Built-in spam filter** (keyword + heuristic) | ⚠️ PARTIAL | Phase 1 (v0.12.5): classifier, ~70 keywords, auto-route ≥70 to Junk, Sent-folder trusted bootstrap. **Phases 2–4 done 2026-06-12** (T2–T6, T10): Settings → Spam tab (enable/threshold/junk-badge + keyword/blocked/trusted editors with validation + restore-defaults & RemovedDefaults ledger), right-click Mark-as-spam/Not-spam, Firestore sync of `spam-filter.json`. **Distinct from P3-AI-7** (ML ads/marketing classifier). Phase 5 done 2026-12-03: Settings → Spam "What the filter has caught" — counts by layer (learning, brand, keywords, blocked, from-yourself), your Not spam / Mark as spam corrections, last 20 catches, Reset (local `spam-stats.json`). Checked on screen 2026-12-03. **2026-12-17:** 14 senders blocked and 7 trusted from a review of unread mail, 35 good emails refiled out of spam folders, filter retrained (934 spam / 3,612 good). Open: KI-5, KI-6. |
| P1-17 | **Fast email preview** | ✅ v0.15.2 (2026-12-17) — saved bodies + prefetch of the newest 50 (under 2 MB each). Gmail only: one signed-in connection kept for checks, folders and emails (v0.20.1, 2026-12-31). Not yet: the other accounts | **Tester ask (Tami, 2026-12-17):** "slow to load when you open an email". Every click opens a new IMAP connection, logs in and fetches the body (SelectMessageAsync → FetchBodyAsync); nothing is cached for the next click. Plan: keep opened bodies (HTML too) in cache.db and show them instantly; prefetch the newest ~50 bodies of the open folder in the background over one connection; keep one warm connection per account for clicks |
| P1-18 | **Delete all** in a folder | ✅ v0.16.0 (2026-12-17) | **Tester ask (Tami, 2026-12-17):** "needs a delete all button". Button over the list (with a confirm showing the count) that moves every message in the folder to Trash; in Trash/Junk it empties. P1-12 Ctrl+A + Delete covers the same need for part of a folder |
| P1-19 | **Easier pane splitters** | ✅ v0.17.0 (2026-12-18) | **Owner ask (2026-12-18):** the grab area was 1px. Now 9px (still a 1px line; turns accent-coloured on hover). Pane widths are now saved and restored (AppSettings.SidebarWidth / MailListWidth existed but were never used) |
| P1-20 | **Appearance choices** (Settings › Appearance) | ✅ v0.17.0 (2026-12-18) | **Owner ask (2026-12-18)**, before Pam's design pass. Colour palettes (Default = original design, Ocean, Forest, Plum, Rose, Amber, Graphite: accent + faint background tint); accent swatches incl. **Windows accent colour**; Light/Dark/System now follows Windows live; **Density** now works (it was saved but did nothing); **Email text size** (and the status-bar zoom slider, which was never connected). Not done, possible next: reading pane below the list or off, app font size, sender pictures on/off |
| P1-21 | **Refresh button** (Home tab, F5) | ✅ v0.18.0 (2026-12-22) | **Owner ask (2026-12-21):** "a refresh or sync button to the app itself, so we can manually refresh and or pull data from the accounts". One click: new mail on every account, every account's folder list and counts, the open folder, and rules/settings from the cloud; label reads "Refreshing…" while it runs. F5 does the same (was Send/Receive only). |
| P1-23 | **All-mail views** (Unread, Priority, Flagged) | ✅ v0.19.0 (2026-12-23) | **Owner ask (2026-12-23):** one list per status, for one account or all of them. Sidebar "All accounts" rows with counts; an icon row under each account. Unread leaves out Spam, Trash, Sent and Drafts, keeps up to 2,000 per account, and opens no email by itself. Rows name their folder. Filters and folder buttons over the list are icons with tooltips. `MarkViewModel`, `MarkedMailCache`. |
| P1-24 | **No Delete or Rename on special folders** | ✅ v0.19.1 (2026-12-30) | **Owner ask (2026-12-30).** Right-click on Inbox, Drafts, Outbox, Sent, Archive, Junk or Trash no longer offers Rename or Delete (both were already refused after the click). `FolderViewModel.CanRenameOrDelete`. |

---

## 🟡 P2 — Competitive Parity

| ID | Feature | Status | Notes |
|----|---------|--------|-------|
| P2-1 | Rules / filters | ⚠️ PARTIAL | Core engine (RulesEngine): From/To/Subject/Body conditions, Move/Mark read/Flag/Move to Trash actions, per-rule account scope, suggestions banner. Runs on every poll against the latest 50 inbox messages + "Run rules now" (all inboxes). **2026-11-21:** Delete permanently (skip Trash) action; "From ends with" takes a comma list (block whole domain extensions); per-rule "new incoming mail only"; Pause/Resume, Edit, Delete per rule; suggestions labeled as suggestions. Sync-compat rule: never add `MailRule` enum values (see MailRule.cs header). Owner's roadmap for the rest: P2-1a–g. |
| P2-1a | **Run rules now — choose scope** | ✅ DONE 2026-11-21 | RunRulesDialog: all accounts or one; inbox only, all folders (minus Sent/Drafts/Trash) or picked folders; all rules or one category; newest 50–1000 per folder. Also on a folder's right-click menu. Rules never move mail onto the folder it's already in. |
| P2-1b | **Rule categories** (Spam / Organizing / custom) | ✅ DONE 2026-11-21 | `MailRule.Category` (string); old rules shown by guess (delete actions → Spam). Settings → Rules grouped by category; picking Spam sets all accounts, Organizing one account. Original notes: | Group rules in Settings → Rules by category so they're easy to find and edit — something Outlook and Gmail don't offer. Spam rules default to **all accounts**; Organizing rules default to **one account**. Stored as a new property (NOT an enum value — sync compat). |
| P2-1c | **Folder-centric rules ("folder rules")** | ✅ DONE 2026-11-21 | Right-click folder → "Senders filed here": add/remove addresses or domains, one-click add from senders already in the folder (grouped by main domain). Stored as one "Folder: X" rule (Match Any, From contains …). Original notes: | Right-click a folder (e.g. Ads) → see and edit every sender address and domain routed into it (@walmart, @bambu…), add or remove with one click. Replaces one-rule-per-sender for organizing. Backed by one rule per folder whose condition is a list ("From ends with" list already supports this). |
| P2-1d | Rules on folders other than INBOX | ✅ DONE 2026-12-03 | Spam-category rules sweep every leaf spam folder (server "spam", "All Spam/…", TGEA, Junk), newest 200 each, on the first poll after start and then every 30 min per account (`RulesEngine.SweepSpamFoldersAsync`). Dry run 2026-12-03: ~195 junk-TLD messages, all spam. Original notes: Spam that the host's server filter already put in its own spam folder (e.g. InMotion "spam" / "All Spam") is never seen by rules today. Let spam rules sweep those folders too. |
| P2-1e | Coordinate RulesEngine + SpamFilterEngine | ✅ DONE 2026-12-03 (FIX-2026-12-03-001) | Spam filter now listens to `IRulesEngine.PollProcessed` and gets only mail no rule matched. Original notes: Both subscribe to the same poll and race on separate IMAP connections — the spam filter can move a message to Junk before a Delete-permanently rule removes it. Run rules first, then the spam filter on what's left. |
| P2-1g | **Turn "Delete permanently" back on** | ⏸ PAUSED 2026-12-04 | Owner, while mail from Brevo was going missing: nothing is expunged automatically. `RuleActionItem.PermanentDeletePaused = true` (MailRule.cs) makes "Delete permanently" rules and the 30-min spam-folder sweep move mail to Trash; rules keep their setting and the editor shows "(paused: goes to Trash)". The Brevo cause turned out to be an InMotion allow-list filter set to stop processing, not the app. To resume: owner says so, set the flag to false. ([needs-testing.md](needs-testing.md) question 2) |
| P2-1h | **Learn rules automatically** | ✅ v0.18.0 (2026-12-22) | **Owner ask (2026-12-21):** setting up rules is the most tedious part of email. (1) Settings › Rules › **Learn from my folders…**: reads the sender of the newest 500 messages in every folder (`ImapService.ListFolderSendersAsync`, one connection per account) and proposes sender → folder for senders with 3+ filed and 90%+ in one folder and no rule yet (`FolderRuleLearner`); company domain, or the address for gmail-type and own domains or when a company is split across folders; Inbox-heavy first; ticked ones go into each folder's "Folder: X" rule (`FolderRuleBook.AddSenders`), then optionally run on the Inbox. First run on Nitro: 53 proposals. (2) **Learn as you go**: after 2 emails from one sender are moved into one folder, a banner over the mail list asks "Always file its mail there?" (Yes / Not now / Never), `FilingLearner`, local filing-learn.json. After Yes, a second banner offers to file the sender's existing mail: **From the Inbox** / **From all folders** (Sent, Drafts, Trash, Archive, spam and the folder itself skipped) / No thanks (owner, 2026-12-21). |
| P2-1i | **Create rule from an email (quick pop-up)** | ✅ v0.18.0 (2026-12-22) | **Owner ask (2026-12-21).** Right-click an email › Create rule…: which emails = this sender / everyone at its domain (not offered for your own domain or gmail-type ones) / subject contains (cleaned of Re:/Fw:, dates, times and ids; pieces joined by "…"; optional "only from this sender"); what to do = move to folder (guessed from an existing rule or where the sender's mail already is; New folder…), mark priority, flag for review, mark read, move to Trash; "also apply to emails like this in the Inbox". A plain sender/domain move joins the folder's "Folder: X" rule; anything else is its own rule placed above the first rule that already catches the email (`QuickRule`). Full rule editor… still one click away. |
| P2-1f | Single-instance app guard | ✅ DONE 2026-12-02 (FIX-2026-12-02-001) | A second launch (e.g. clicking the taskbar icon while open) starts a second process sharing the same state dir; it came up signed out with no accounts on 2026-11-21. Second launch should focus the existing window instead. |
| P2-2 | Signatures (per account, per reply-vs-new) | ⚠️ PARTIAL 2026-12-03 | Plain text done: Settings → Accounts → Signature (new emails / replies and forwards), synced with the account; compose adds it under the first line, above the quote, and swaps it when From changes (`Services/Signatures.cs`). Remaining: HTML signatures (bold, links, logo) like Outlook. Settings UI seen on screen; insertion into a real email not yet seen. |
| P2-3 | Conversation view (threading) | 📋 PLANNED | |
| P2-4 | Drafts auto-save | ✅ DONE 2026-12-03 | Compose auto-saves every 30 s when something changed (`DraftAutoSaver`). Closing still asks; "No" undoes auto-saves (restores the last saved draft, or removes a never-saved one). Checked on screen 2026-12-03. |
| P2-5 | Address book / contacts | 📋 PLANNED | |
| P2-6 | Print preview + print | 📋 PLANNED | |
| P2-7 | Import from .pst / .mbox | 📋 PLANNED | |
| P2-8 | Export to .eml | 📋 PLANNED | |
| P2-9 | Multiple identities per account (alias send-as) | 📋 PLANNED | |
| P2-10 | Density options (Compact / Cozy / Comfortable) | 📋 PLANNED | Setting exists; needs row-template adjustment |
| P2-11 | Drag-and-drop — message → folder, file → compose | ⚠️ PARTIAL | Message → folder done (P1-4b, 2026-12-04). File → compose still to do. |
| P2-12 | Conversation/threading view | 📋 PLANNED | Group reply chains by Message-ID/References |
| P2-13 | Folder operations (real) — New/Rename/Delete/Empty via MailKit | 📋 PLANNED | UI stubs already present in folder context menu |
| P2-14 | Backup & restore — export/import accounts.json + settings.json | 📋 PLANNED | Useful pre-Firebase-sync, also covers users who skip Firebase |
| P2-15 | Account import from existing Outlook profile | 📋 PLANNED | Read HKCU registry under Office/Outlook/Profiles, pre-fill IMAP/SMTP. Big "wow" for migrators. |
| P2-16 | **Aggressive local message cache** | 📋 PLANNED | Pull as much from IMAP as the server allows (envelopes always; bodies on first open or background) and store locally in SQLite for **offline + searchable forever**. Disk usage is not a constraint by design — see vision statement. Cache is keyed `(accountId, folder, uid)`; survives folder rename via UIDVALIDITY tracking. |
| P2-17 | **Data cleanup / retention controls** | 📋 PLANNED | Settings → Storage panel: per-account "Keep messages from the last [N] years / months / forever," "Clear cached bodies older than X" (envelopes/index entries kept), "Drop folder X from cache." Index re-builds on demand. Default = keep everything. |
| P2-18 | **Google Calendar** | ✅ Side panel and pop-ups shipped 2026-12-31 (v0.20.0); owner tested both on the real Google Calendar. Workers' calendars later | **Owner ask (2026-12-30)**, for him and his workers. Changes the original "no calendar" vision. Step 1, done: with the app's own Google client, a test program listed 7 calendars, read the next 7 days and added an event. Calendar API is on in `tgea-9a34a`; permissions `calendar.events` and `calendar.calendarlist.readonly`. The test asked for them on their own and saved nothing, so the app must ask again and keep the sign-in. Step 2, built (owner picked a side panel over a full calendar page): Home › Calendar. Unfinished reminders from the last 30 days, today and the next 7 days; add, move, tick off; right-click an email › Remind me about this…. Main calendar only. Meetings with other people are view-only. Done puts a ✓ before the title in Google; nothing is ever deleted. Its own sign-in (`calendar.events`, `mail-tokens/googlecalendar.dat`), per PC, separate from Gmail. `GoogleCalendarService`, `CalendarAgenda`, `CalendarViewModel`. The app shows its own pop-up when a timed reminder is due (owner yes, 2026-12-30: Google's need its calendar open in a browser): bottom right, stays until answered, Done / Again in 10 minutes, up to 24 h late, while the app runs; on/off in the panel's ⋯ menu, per PC. Not for meetings or all-day items. `CalendarAlerts`, `CalendarPopups`, `ReminderWindow`. Later: add events and reminders to workers' calendars, which each worker has to allow. Limits: Google test users only until the app is verified, and sign-ins may expire after 7 days while in Testing. |

### Technical Debt
| ID | Item | Status | Notes |
|----|------|--------|-------|
| P2-TD-1 | Unit tests for Core (services, parsers) | ⚠️ PARTIAL 2026-12-03 | 44 tests: rule matching, spam filter + brand check, engine trust/rescan/self-spoof/apply. Remaining: stores, sync, parsers. xUnit. Bare minimum: round-trip JsonAccountStore / JsonSettingsStore / WindowsCredentialStore. |
| P2-TD-2 | UI tests (Appium / FlaUI) for critical flows | 📋 PLANNED | Add Account, send, receive, archive |
| P2-TD-3 | Crash reporting (Sentry or similar) | 📋 PLANNED | |
| P2-TD-4 | Auto-update mechanism (Velopack preferred over Squirrel) | 📋 PLANNED | |
| P2-TD-5 | Replace `Console.Error.WriteLine` with `Microsoft.Extensions.Logging` per rulebook §11 | 📋 PLANNED | |
| P2-TD-6 | CI build check — `.github/workflows/build.yml` runs `dotnet build` on push | 📋 PLANNED | Catches broken builds before merge |
| P2-TD-7 | Code signing for the installer | ✅ DONE 2026-05-28 | `scripts/release.ps1` signs `GreatEmailApp.exe` via Microsoft Trusted Signing using the shared `Fiksdit-Signing` / `PrintMaestro` cert (same cert covers PrintMaestro / TGFF / TGFO / TGFR). See `scripts/SIGNING.md`. Reputation note: SmartScreen warning persists for the first ~few hundred downloads of each new artifact, then clears. |
| P2-TD-8 | Tests project skeleton at `tests/GreatEmailApp.Tests/` | ✅ DONE 2026-12-03 | xUnit, in the solution under "tests". Fakes for stores + DispatchProxy IImapService. |
| P2-TD-9 | MailKit transitive BouncyCastle advisory (GHSA-9j88-vvj5-vhgr) | 📋 PLANNED | Currently a build warning. Track upstream fix in MailKit 4.14+. |

---

## 🟢 P3 — Differentiators

| ID | Feature | Status | Notes |
|----|---------|--------|-------|
| P3-1 | Per-sender remote-image trust list (synced) | 📋 PLANNED | |
| P3-2 | Quick filters (unread/flagged/has-attachment) as global hotkeys | 📋 PLANNED | |
| P3-3 | Markdown compose mode | 📋 PLANNED | |
| P3-4 | OAuth2 IMAP (Google, Microsoft) for accounts that require it | 🔨 BUILT, not released | Code 2026-12-04 (`8abaa72`). Microsoft needs the Azure registration and Google needs test users first: [docs/mail-signin-setup.md](../docs/mail-signin-setup.md). Ships in v0.15.0 |
| P3-5 | End-to-end encrypted notes attached to messages (local-only) | 📋 PLANNED | |
| P3-6 | Plugin/extension API | 📋 PLANNED | |

### AI / Automation

| ID | Feature | Status | Notes |
|----|---------|--------|-------|
| P3-AI-1 | **Rules engine** — user-defined IF/THEN rules (sender / subject / body / has-attachment → move / flag / mark read / forward / run-rule) | 📋 PLANNED | Server-side IMAP filters where possible, client-side fallback. UI: Rules dialog with rule list + builder. |
| P3-AI-2 | **Ollama integration** — local LLM helps prioritize and sort the inbox throughout the day | 📋 PLANNED | Background service polls Inbox at the SyncInterval, asks a local Ollama model (e.g. `llama3.1:8b` or `qwen2.5:7b`) to score importance / category. Writes a per-message metadata sidecar (priority 1-5, suggested folder, summary). UI surfaces priority badge in mail list + a "Triage" view. |
| P3-AI-3 | **AI-suggested replies** — Ollama drafts a reply the user can edit | 📋 PLANNED | Reply button gets an AI dropdown alongside the regular send. Draft sits in the compose window for review — never auto-sent. |
| P3-AI-4 | **AI summarization** — long thread → 3-bullet summary in reading pane | 📋 PLANNED | Lazy: only when user clicks "Summarize". Cached per message id. |
| P3-AI-5 | **Privacy-first AI settings** — Ollama endpoint / model picker / opt-in per feature | 📋 PLANNED | All AI off by default. Endpoint defaults to `http://localhost:11434`. Each feature has its own toggle. No data leaves the LAN unless user explicitly points at a remote endpoint. |
| P3-AI-6 | **Semantic search** — Ollama embeddings over indexed bodies | 📋 PLANNED | Builds on P1-5b. "Find emails about the office relocation" hits messages that don't literally contain those words. Off by default; opt-in. Embedding cache lives next to the FTS index. |
| P3-AI-7 | **Auto-classify ads / marketing / transactional** — train a tiny local classifier from the user's read-frequency signal | 📋 PLANNED | Feeds into search-scope demotion (P1-5d) and notification suppression (P1-7b). Self-improving as the user reads more. Reset / retrain button in Settings. |

---

## Search & Index Strategy (deep dive)

This section drives the order and constraints for P1-5*, P2-16, P2-17, and the AI search items.

### Principles
1. **Strict by default.** Basic search matches **only** sender display name, sender email, and subject. The user has to opt into body search via Advanced Search. Empty queries return all messages — no surprise hidden filtering.
2. **No syntax to memorize.** The advanced search is a builder UI, not a query language. The phrase `from:foo subject:bar` belongs to other clients; ours uses fields and toggles.
3. **Partial match by default; "Exact" is a toggle, not a quote convention.** Quotes in the search box mean a literal substring containing a quote — they are not a query operator.
4. **Disk size is not a constraint.** Index everything the user is likely to search. Cleanup is opt-in (P2-17), not automatic.
5. **Indexing happens off the UI thread; results stream.** A search returning 50,000 messages must show the first hundred immediately and keep filling.
6. **Junk and learned-noise folders are excluded from default scope.** "Include all" toggle reveals them. This is the answer to "no more 8 million false positives when I search for sentrix."
7. **Search never modifies server state.** Read flags, flagging, etc. flow only from explicit user actions, not from search-touch.

### Phases
- **Phase 1 (shipped v0.12.0):** strict in-folder basic search across sender / email / subject. No body, no index. Filters in-memory off the already-loaded message list.
- **Phase 2 (P1-5b):** local FTS index over message bodies + headers. SQLite FTS5 is the default candidate (fits the existing SQLite cache, no external dependency); Lucene.NET is the fallback if FTS5 ranking proves insufficient. Index updates incrementally on poll. Rebuildable from the message cache (P2-16) without re-fetching from IMAP.
- **Phase 3 (P1-5a):** Advanced Search builder dialog, opens from the toolbar. Field rows AND together; an "Any of these" group switches to OR. Each row has a per-field Exact toggle.
- **Phase 4 (P1-5d, P1-5e, P3-AI-7):** read-frequency learning + folder demotion. Default scope filters out folders the user almost never opens, junk, and a learned classifier's "marketing" bucket.
- **Phase 5 (P3-AI-6):** semantic search over the same index, gated behind P3-AI-5 privacy toggles.

### Storage layout (target)
- `%LOCALAPPDATA%\GreatEmailApp\cache.db` — existing message envelope/body cache (P2-16 expands its retention).
- `%LOCALAPPDATA%\GreatEmailApp\search.db` — FTS5 virtual table over `(account_id, folder_path, uid, subject, sender_name, sender_email, body_text, received_at)`. Plus `search_meta` for read-frequency counters. Local-only; never synced.
- Both DBs honor P2-17 cleanup actions atomically.

### Non-goals
- Cross-machine search index sync. Indexes are per-PC by design — the local cost is high and the win is small (cloud snapshot already syncs accounts/settings).
- Server-side IMAP SEARCH as the primary path. Used only as a last-resort fallback when the local index is missing data (e.g. during initial backfill). IMAP SEARCH is too slow and too server-dependent to drive a UX promise.

---

## Recommended Execution Order

### Phase 1 — Shell (this sprint)
P0-1, P0-2, P0-3 — visuals match the design with dummy data.

### Phase 2 — IMAP (next)
P0-4 → P0-8 — accounts can be added, mail flows.

### Phase 3 — Settings
P0-9, P0-10 — user can configure everything.

### Phase 4 — Firebase sync
P0-11 → P0-13 — multi-PC parity.

### Phase 5 — P1 polish
Compose, search, notifications, HTML rendering.

---

## Decision Log

| Decision | Context | Made By | Date | Status |
|----------|---------|---------|------|--------|
| Stack: WPF + .NET 8 vs Electron | Windows-native look, MailKit polish, smaller install | James Reed | 2026-04-29 | DECIDED |
| Passwords stay local (WCM), settings sync via Firebase | Avoids storing creds in cloud; passwords don't leave the IMAP transaction | James Reed | 2026-04-29 | DECIDED |
| Firebase Auth via Google sign-in only (v1) | Simplest OAuth path; no user-management surface to maintain | James Reed | 2026-04-29 | DECIDED |
| Last-write-wins for settings sync conflicts | Single user across multiple PCs; CRDT overkill | James Reed | 2026-04-29 | DECIDED |
| Ribbon style: pro/Outlook-like (vs flat toolbar) | User preference for traditional Outlook look | James Reed | 2026-04-29 | DECIDED |
| **Encrypted password sync via Firestore** (reverses original "passwords stay local, period") | Re-typing 6–7 IMAP passwords on every new PC was real friction. Reviewed the threat model: an IMAP password unlocks data already exposed by any host-side breach, so "absolute zero cloud touch" was the wrong proportional choice. Mitigation: per-user random data key, wrapped by an Argon2id-derived KEK from a user-chosen master passphrase; AES-256-GCM for both wrap and per-account ciphertexts; separate `users/{uid}/vault/passwords` Firestore doc; unwrapped data key DPAPI-cached locally so the passphrase prompts only on first PC + on resync. See rulebook §7C. | James Reed | 2026-05-07 | DECIDED |

---

## Known Tech Debt Backlog

| Item | Why Deferred | Target |
|------|-------------|--------|
| _(none yet)_ | — | — |

---

## Site / App Health Tracker

| Category | Count | Notes |
|----------|-------|-------|
| 🔴 Critical | 0 | |
| 🟠 High | 0 | |
| 🟡 Medium | 0 | |
| ⚪ Low | 0 | |
| **Total open** | **0** | |

---

## Competitive Analysis

| Competitor | What they do well | Our advantage |
|------------|------------------|--------------|
| Microsoft Outlook (classic) | Mature ribbon, calendar integration, Exchange | We're focused: email only, no bloat, free, IMAP-first |
| Mozilla Thunderbird | OSS, extensible, IMAP-native | We're more polished, Windows-native, ribbon UX |
| Mailbird | Modern look, multi-account | We sync settings via Firebase, free, no subscription |
| eM Client | Pro features | We're focused on a single use case, lighter |

---

## What's New (customer-facing changelog)

Customer-readable release notes. Newest first. Surfaced in **Settings → About → What's new** and on the GitHub Releases page. Internal `FIX-YYYY-MM-DD-NNN` IDs map to entries in `Project/logs/fix_log.md` for engineering context — this section is the user-friendly view.

> **Maintenance rule:** every release that ships a user-visible change adds a row here **before** the build is published. Pure internal refactors with no user impact may be omitted. Keep entries short, plain-English, and free of file paths or class names.

### v0.20.2 — 2027-01-01
**Fixed**
- **Gmail folders show up sooner.** A folder you haven't opened before shows its newest emails first, usually in about 2 seconds, and fills in the rest after.
- **Mark all as read covers subfolders.** The button now shows when the unread mail is in a subfolder. It lists those subfolders and asks first.

### v0.20.1 — 2026-12-31
**Fixed**
- **Gmail is fast again.** The app was downloading the same Gmail messages over and over, so Google slowed the account down. It now downloads each one once and stays signed in.
- A slow account no longer holds up new mail on the others.
- A Gmail folder opened for the first time no longer stays blank for a long time.

### v0.20.0 — 2026-12-31
**What's new**
- **Google Calendar beside your mail.** Home › Calendar shows unfinished reminders, today and the next 7 days. Add, move and tick off reminders; changes show in Google Calendar too.
- **Reminder pop-ups.** When a reminder is due, a small window shows at the bottom right until you press Done or Again in 10 minutes. The app has to be running.
- **Remind me about this…** Right-click an email to come back to it later.

**Fixed**
- The spam filter catches more sales pitches, and fake "password expired" emails that pose as your own company.
- Emails from customers asking about their own phone or computer, and GitHub notices, are less likely to go to spam.
- Adding a Gmail or Hotmail account no longer makes the spam filter easier on everyone who uses Gmail or Hotmail.

### v0.19.2 — 2026-12-30
**What's new**
- **Mail that's going somewhere else no longer shows in the Inbox first.** New email appears once your rules and the spam filter have checked it. If a check can't finish within 2 minutes, the email shows anyway.
- **An open folder updates by itself** when a rule files new mail into it.
- **Drag a full-screen window** by its title bar to move it to another monitor.

**Fixed**
- One picture that never loaded could leave every email after it blank.
- An email that a rule has just moved still opens when you click it.
- If a folder or email can't load, the app tries again, then tells you why. Refresh no longer says "up to date" when the open folder didn't load.

### v0.19.1 — 2026-12-30
**What's new**
- **Trash, Inbox, Sent and the other built-in folders can't be deleted or renamed by mistake.** Those choices are gone from their right-click menu.
- **"Search server for more results" works in the Unread, Priority and Flagged lists**, across every folder and account. Each result shows where it came from.
- **Longer scroll handle.** It no longer shrinks to a sliver in long lists.

**Fixed**
- Emails filed by Create rule or "Always file here" leave the list right away.
- Create rule files the emails already in your Inbox, even when the folder had an older rule.
- A new-mail check no longer replaces your server search results.
- When the spam filter retrains, it no longer treats mail in Needs Reviewed or Not Spam as spam.

### v0.19.0 — 2026-12-23
**What's new**
- **All your mail in one list.** The top of the sidebar has Unread, Priority and Flagged for all accounts together, each with a count. Each account has its own three as small icons under its name. Every email shows which folder it's in. Unread leaves out Spam, Trash, Sent and Drafts, and doesn't open anything until you click it.
- **Priority filter** above the email list, next to Unread and Flagged.
- **Icons above the email list** instead of words, on one line. Hover for the name.

**Fixed**
- The Unread, Flagged and Priority filters find matching emails of any age, not just among the newest 200 in the folder.
- Folder badges correct themselves when mail is read on your phone or another PC.
- If a folder has no unread mail but its subfolders do, the Unread filter links to them.
- Mark as spam, moves and other actions no longer fail when the mail server doesn't answer the first time. The app tries again by itself.
- The spam filter catches more cold sales pitches, including fake "Re:" replies.
- Your own emails are no longer mistaken for spoofed ones on a newly added account.
- The email list no longer shifts while you're reading it.

### v0.18.0 — 2026-12-22
**What's new**
- **Right-click an email > Create rule...** A quick pop-up: move this sender, their whole domain, or emails with this subject. Mark priority, flag for review, mark read or send to Trash. It guesses the folder and adds to the folder rule you already have.
- **Learn from my folders.** Settings > Rules > Learn from my folders... looks at where you've already filed mail and suggests a rule for each sender.
- **Learn as you go.** Move two emails from the same sender into a folder and the app offers to always file them there, then offers to file the ones already in your Inbox or anywhere in the account.
- **Refresh button** (Home tab, or F5): checks every account for new mail, reloads the folders and pulls your synced settings.
- **Empty Trash** now deletes the folders inside Trash too, and the folder list updates straight away.
- Rules you move up or down (new arrows on each rule) keep their order on every PC.

**Fixed**
- Rules switched to priority no longer switch back after a sync.
- The folder box in the rule editor shows its text again.
- Fake IRS and Social Security emails about money from non-government addresses go to spam.
- The Folder name, Enter password and Passphrase windows no longer cut off their OK and Cancel buttons.

### v0.17.1 — 2026-12-18
**Fixed**
- **Search at the top works again.** Typed words are no longer cut off. If the app's saved copy of your mail gets damaged, the app now notices and starts a fresh one by itself (your mail is safe on the server); before, search just said "No matches." The results now also offer **Search the server for …** to look through every folder.

### v0.17.0 — 2026-12-18
**What's new**
- **Easier to resize the panes.** The dividers between the folder list, the email list and the reading pane are much easier to grab, light up when you're on them, and the app now remembers where you left them.
- **Settings › Appearance** has more choices: **color palettes** (Default is the look you know), an accent color that can **follow Windows**, **Density** for tighter or roomier email rows (this setting did nothing before), and **Email text size**. The zoom slider at the bottom right now zooms the email too. **System** theme now switches as soon as Windows does.

**Fixed**
- The Theme and Density buttons in Settings now show which one is chosen.

### v0.16.0 — 2026-12-17
**What's new**
- **Select several emails** the usual Windows way: **Ctrl+click** to pick them one by one, **Shift+click** for everything between two emails, **Ctrl+A** for the whole list. Delete, Archive, Junk, Mark as spam, Not spam, Move to and dragging onto a folder then act on all of them. Only emails you can see count: if the Unread filter or a search is hiding some, they're left alone.
- **Delete all** button above the list moves every email in the folder to Trash, after asking. In Trash the button says **Empty Trash** and deletes for good, also after asking.

### v0.15.2 — 2026-12-17
**What's new**
- **Emails open faster.** An email you've opened before shows instantly, and the newest 50 emails in the folder you're looking at are downloaded in the background, so clicking one shows it straight away. New mail that arrives is downloaded the same way. Nothing is marked read until you open it.

### v0.15.1 — 2026-12-17
**Bug fixes**
- Fixed: the same email address could be added twice, which listed one mailbox twice. Add Account now says the address is already in the app.

### v0.15.0 — 2026-12-17
**What's new**
- **Sign in with Google or Microsoft** when adding an account: Gmail, Hotmail, Outlook.com and Live accounts connect through your browser, with no app password. (Gmail sign-in works for invited testers until Google approves the app.)
- Drag a message onto a folder to move it.
- **Mark all as read** in one click, from the button above the message list.
- The spam filter catches more fakes: a sender name that doesn't match the address, greetings using your email name ("Hi jreed"), "Dear Customer" mail and billing scams posing as known brands.
- Unread counts update right after your rules move mail, and a collapsed folder shows the unread mail in its subfolders.
- For now, rules and the spam sweep set to "delete permanently" move mail to Trash instead, so nothing is lost while they are checked. Your rule settings are kept.

**Bug fixes**
- Fixed: in dark mode some emails' dark text was unreadable.
- Fixed: sent mail went to a second "Sent Messages" folder on some servers instead of the Sent folder Outlook uses.
- Gmail and Hotmail accounts: sent mail is saved to Sent once (those services keep their own copy), and server search shows each Gmail email once instead of once per label.
- Fixed: on PCs with Windows Smart App Control turned on, the app could close straight away with no message. Every file in the download is now signed, and if Windows still blocks one the app says so.

### v0.14.0 — 2026-12-04
**What's new**
- **Priority and Flagged views** for all folders, opening instantly. Rules can mark mail as Priority (with an immediate tray alert), separate from your own "flag for review" flags. Click a flag or priority marker in the list to clear it; Clear all in each view.
- Forward now includes the original attachments.
- Marking a message as spam records why the filter missed it, so misses can be fixed.
- The spam filter catches **brand impersonation** (a "DocuSign", "SSA" or "U.S. Postal" sender name from someone else's domain) and fake mail "from yourself".
- Everyone you write to is **trusted automatically**, including mail you send from your phone or webmail.
- Sent mail shows **who it went to** ("To: …") in the list instead of your own name.
- Spam rules now also **clean up your server's spam folders**, not just the Inbox.
- Settings → Spam shows **what the filter has caught**, by kind, plus the latest catches.
- Emails you are writing are **saved automatically every 30 seconds**, so a crash or power cut can't lose them.
- **Signatures** per account (Settings → Accounts), one for new emails and one for replies and forwards.

**Bug fixes**
- Fixed: opening the app a second time started a second copy; it now brings the open window forward.
- Fixed: a "From contains" rule with a list of addresses never matched.
- Fixed: mail rules and the spam filter could both grab the same new email; rules now always go first.
- Fixed: moved or deleted mail briefly reappeared in its old folder and in search.
- Fixed: Send asked to save a draft instead of closing.
- Fixed: Forward and Reply buttons in the reading pane sometimes did nothing.
- Fixed: a network hiccup at startup could force you to sign in again.
- Fixed: folders created in the app didn't show in Outlook / webmail.
- Fixed: settings changed while the app was closed didn't sync.

### v0.13.0 — 2026-11-21
**What's new**
- **Learning spam filter** trained on your own spam and filed mail; catches go to their own folder (All Spam › TGEA). Settings → Spam tab; right-click Mark as spam / Not spam (both teach the filter).
- **Rules:** categories (Spam / Organizing / your own); Run rules now with a chosen scope (accounts, folders, category); folder rules (right-click a folder → *Senders filed here*); Delete permanently; "From ends with" lists; new-incoming-only; Pause / Edit / Delete.
- **New-PC setup callout** (sign in, then unlock passwords) and an *Enter password* prompt on accounts missing one.
- Keyboard shortcuts and more working ribbon buttons (including Move).

**Bug fixes**
- Fixed: a PC that didn't have a rule yet could erase every other PC's rules when it synced. Rules now merge per rule (older versions can still overwrite — update every PC).
- Fixed: trusted-senders list could stay empty forever on a new PC.
- Fixed: account icons showed the wrong initials.
- Fixed: pasting into a rule condition could crash the app.
- Removed the unused *Mentions* filter.

### v0.12.5 — 2026-05-15
**What's new**
- **Built-in spam filter.** Auto-classifies incoming mail and quietly routes spam to the Junk folder, marking it read so the unread badge stays clean. Ships with ~70 default keyword patterns across pharma / lottery / phishing / investor cold-outreach / business-acquisition / overseas-manufacturer pitches / mailbox-quota fraud. Per-account trusted-sender list bootstraps from everyone you've ever emailed (your Sent folder) so legitimate correspondents are never caught. Config lives at `%LOCALAPPDATA%\GreatEmailApp\spam-filter.json` — Settings UI coming in a later release.
- **"Search server for more results."** Outlook-style link at the bottom of the message list. Type in the search box; if local results miss something (or the message is in a different folder), click the link and the app runs an IMAP SEARCH across every folder of the current account. Clearing the search restores the normal view.
- **Auto-refreshing message list.** When new mail arrives in the background, the visible list now updates in place instead of waiting for you to click a folder to refresh.

**Bug fixes**
- Fixed: the **new-mail notifications toggle** silently disabled the entire polling subsystem when turned off — not just balloons. With it off, the search index, future spam filter, mail rules, and auto-refresh all went dormant. Toggle now only controls the balloon; polling always runs while the app is open.
- Fixed: the message list briefly showed weeks-old mail when you re-opened the Inbox. The local cache was sorting display strings alphabetically by day-of-week ("Wed" > "Tue" > "Thu"), surfacing Tuesday-dated mail above today's mail. Now uses proper chronological order — the cache also self-heals old entries on the next sync.
- Fixed: clicking a folder doesn't always scroll back to the top. The mail list now resets to the newest message on every folder switch.
- Fixed: the reading pane briefly went blank when a background refresh fired while you were reading a message. The current message's body is now preserved across refreshes.
- Fixed: Settings → Send/Receive said "0 = manual only" but the app silently treated 0 as 1 minute. Description corrected and value clamped to ≥ 1.

**Polish**
- Search box placeholder text now disappears the moment you click into the box, not just on the first keystroke — so you can tell whether the search box has focus.
- Selected message in the list now has a clear accent border so it's visually distinct from an unread row (they used to share the same tint).
- Junk folder unread badge is hidden by default — flip on in Settings if you want to see how much was caught.
- Multi-account setups deterministically land on the first account's inbox at startup instead of racing on whichever IMAP server answered first.
- Sync chip tooltip now wraps cleanly and includes a green/amber/red legend so the chip's color always tells the whole story.

### v0.12.1 — 2026-05-10
**Bug fixes**
- Fixed: the **new-mail notifications toggle** in Settings → Notifications wasn't syncing across PCs. The HTML rendering and remote-images security toggles already synced correctly, but the notification toggle was being pushed to the cloud and silently dropped when the other PC pulled. All settings now share a single sync path so future toggles can't be forgotten.


**Bug fixes**
- Fixed: read vs unread messages now look obviously different — unread rows have a tinted background and bright bold text; read rows are dim and regular weight.
- Fixed: filter pills (All / Unread / Flagged / Mentions) no longer get stuck with two highlighted at once. Clicking one clears the others.

**What's new**
- The **search box** above the message list now actually searches. Strict matching against **sender name, sender email, and subject only** — no body matching, so searching for "sentrix" no longer hits thousands of newsletter false positives. Case-insensitive partial match. Combines with the filter pills (e.g. *Unread + "invoice"*).
- The bigger picture: see the new **Search & Index Strategy** section in `roadmap.md`. Advanced search builder, local full-text index, junk/marketing demotion, and read-frequency learning are all on the way.

### v0.11.12 — 2026-05-10
**Bug fixes**
- Fixed: the **All / Unread / Flagged** filter pills above the message list looked clickable but didn't actually filter anything. They now hide read or unflagged messages as expected. *Mentions* is a pass-through until that feature lands.

### v0.11.11 — 2026-05-10
**Bug fixes**
- Fixed: app would sometimes crash on first launch and only run on the second try. *(FIX-2026-05-10-002)*
- Fixed: a brief startup race where new-mail notifications could crash the app instead of showing the balloon. *(FIX-2026-05-10-002)*

### v0.11.10 — 2026-05-10
**What's new**
- Folder unread badges restyled in vibrant orange-red on white for higher contrast in the sidebar.

### v0.11.9 — 2026-05-10
**What's new**
- Folder unread badges are tighter, bolder, and easier to read at a glance.

### v0.11.8 — 2026-05-10
**Bug fixes**
- Fixed: leaving the app idle for a few minutes would clear the message list, the preview pane, and the selected folder when you came back. The app now stays exactly where you left it.

### v0.11.7 — 2026-05-10
**What's new**
- Sidebar: subfolders are now collapsed by default. Click the chevron next to a parent folder to expand its children. Stops the sidebar from blowing past screen height when you have a heavily-foldered account.
- Right-click → **Move to**: subfolders now nest under their parent as a real submenu (hover to open) instead of a flat indented list that ran off the screen. The parent folder remains directly clickable to move into the parent itself.

### v0.11.6 — 2026-05-10
**Bug fixes**
- Same sync fix as v0.11.5 — re-released so the in-app updater offered the fix to PCs already on a build labelled 0.11.5.

### v0.11.5 — 2026-05-10
**Bug fixes**
- **Major sync fix.** Account lists were silently being overwritten between PCs: clicking *Sync now* claimed success but actually pushed the local roster to the cloud, clobbering accounts that another PC had pushed. Sync now correctly applies remote changes when the cloud has new data and pushes only when there are real local edits. *(FIX-2026-05-10-001)*

  > **If you lost accounts on a PC**: install 0.11.5+ on **both** PCs. On the PC that has the full account list, open Settings → Sync → Sync now (push). Then on the other PC, do the same (pull). Order matters.

---

## Shipped Log (engineering)

Internal milestone log — feature ships rolled into the master roadmap. The customer-facing notes live in **What's New** above.

| ID | Feature | Shipped | Notes |
|----|---------|---------|-------|
| P2-18 | Google Calendar side panel, reminder pop-ups, Remind me about this | 2026-12-31 (v0.20.0) | `8758a03`, `9cfbd94`, `40be5c5`. |
| P1-16 (scan) | Two near-misses add up, own-domain phishing, "Hi ,", shared providers never "own", customers' own-device mail and GitHub spared | 2026-12-31 (v0.20.0) | FIX-2026-12-31-001, -002. |
| P1-17 (Gmail) | New Gmail folders show their newest 25 first; Mark all as read covers subfolders | 2027-01-01 (v0.20.2) | FIX-2027-01-01-001, -002. `9bb9b68`. |
| P1-17 (Gmail) | Gmail speed: rows downloaded once, accounts checked side by side, one connection kept signed in | 2026-12-31 (v0.20.1) | FIX-2026-12-31-003, -004. |
| — | Emails no longer blank behind a stuck picture; open folders follow new mail; filed mail and spam stay out of the Inbox list; full-screen drag | 2026-12-30 (v0.19.2) | FIX-2026-12-30-006 to -010. `a0d908b`. |
| P1-24 | No Delete or Rename on special folders | 2026-12-30 (v0.19.1) | `4499689`. |
| — | Spam training skips review folders; server search in all-mail views; filed rows drop at once; 40 px scroll handle; Create rule runs the right rule | 2026-12-30 (v0.19.1) | FIX-2026-12-30-001 to -005. `feb49bf`, `eb26905`. |
| P1-23 | All-mail Unread / Priority / Flagged views; icon buttons over the list | 2026-12-23 (v0.19.0) | `MarkViewModel`, `MarkedMailCache`, `dcdbefa`. Priority and Flagged lists not clicked through (needs-testing row 20). |
| P1-16 (cold pitches) | Unsigned mail, fake "Re:", pitch words; own mail not judged before its Sent is read | 2026-12-23 (v0.19.0) | FIX-2026-12-22-001, -002. `589180c`, `3e30fbc`. |
| — | Hung server connections dialed again | 2026-12-23 (v0.19.0) | `ServerDialer`, FIX-2026-12-22-004, `244f6f2`. |
| P1-21 | Refresh button (Home, F5) | 2026-12-22 (v0.18.0) | `f89e38c`. |
| KI-3 | Sent mail saved to `INBOX.Sent`, the folder Outlook uses; extra `Sent Messages` folder merged and removed | 2026-12-17 (v0.15.0) | FIX-2026-12-17-001, `fa4bfd5`. Sending not yet checked by the owner (needs-testing row 4). |
| — | Unread badges refresh after rules move mail; collapsed folders roll up subfolder unread | 2026-12-04 (v0.15.0) | FIX-2026-12-04-003, `4685e77`. Checked on screen (Cheryl Buist folder). |
| — | Activity log of polls, rule actions and spam sweeps | 2026-12-04 (v0.15.0) | `Services/ActivityLog.cs`, `%LOCALAPPDATA%\GreatEmailApp\logs\activity.log` (1 MB roll). `8abaa72`. |
| P2-1g | Permanent delete paused (to Trash) | 2026-12-04 (v0.15.0) | `RuleActionItem.PermanentDeletePaused`. `8abaa72`. |
| P2-1h | Learn rules from my folders + learn as you go | 2026-12-22 (v0.18.0) | `FolderRuleLearner`, `FilingLearner`, `FolderRuleBook`, `LearnRulesDialog`, `ListFolderSendersAsync`. |
| P2-1i | Right-click › Create rule… quick pop-up | 2026-12-22 (v0.18.0) | `QuickRule`, `QuickRuleDialog`, `RulesEngine.Matches`. |
| P3-4 | Sign in with Microsoft / Google for mail | 2026-12-04 (code), v0.15.0 | `MailOAuthService`, XOAUTH2, `Account.AuthMethod`. `8abaa72`. |
| P1-4b | Drag a message onto a folder | 2026-12-04 (v0.15.0) | `1ab1974`. |
| P1-16 (sender checks) | Name-vs-address, "Hi jreed", "Dear Customer", brand billing in text, HTML-cleaned previews | 2026-12-04 (v0.15.0) | `SpamText`, `SpamContext`; tokenizer v2 auto-retrain. 5-fold: 733/853 spam caught, 58/10,943 good flagged. `1ab1974`. |
| P2-2 (plain) | Plain-text signatures per account, synced | 2026-12-03 (pending release) | `Services/Signatures.cs`; Account.SignatureNew/Reply in both account DTOs. HTML signatures still to do. |
| P2-4 | Draft auto-save every 30 s | 2026-12-03 (pending release) | `DraftAutoSaver`; close still asks, No undoes auto-saves. Checked on screen. |
| P1-16 (Phase 5) | Spam stats in Settings → Spam | 2026-12-03 (pending release) | `SpamStatsStore` (spam-stats.json, local). Checked on screen. |
| — | Cache prunes moved/deleted mail | 2026-12-03 (pending release) | FIX-2026-12-03-002. |
| P2-1d | Spam rules sweep the spam folders | 2026-12-03 (pending release) | `RulesEngine.SweepSpamFoldersAsync`, every 30 min; first run removed ~180 junk-TLD messages. |
| P2-1e | Rules run before the spam filter | 2026-12-03 (pending release) | `IRulesEngine.PollProcessed`. FIX-2026-12-03-001. |
| P2-TD-8 | xUnit test project | 2026-12-03 | `tests/GreatEmailApp.Tests`, 76 tests, Core only. |
| P1-16 (brand) | Brand impersonation, self-spoof, auto-trust recipients, rule contains-lists | 2026-12-02 (pending release) | FIX-2026-12-02-002..004. |
| P2-1f | Single-instance guard; Sent list shows "To:" | 2026-12-02 (pending release) | FIX-2026-12-02-001; `MessageViewModel.ListName`. |
| P1-3 (marks) | Priority vs Flagged marks, all-folders views + cache, priority tray alert | 2026-11-27 (pending release) | `MailMarks`, `MarkedMailCache` (marked-mail.json, 15-min background refresh), `SetMarkBulkAsync`, rule action `Flag` + Value "priority". FIX-2026-11-27-001..004. |
| P1-1 / P1-2 | Compose fixes: Send closes, To focus, Forward attachments | 2026-11-27 (pending release) | FIX-2026-11-27-005/006. |
| P1-16 (review) | Spam review log for manual Mark-as-spam | 2026-11-27 (pending release) | `SpamFilterEngine.Explain` + `spam-review.jsonl`. |
| P1-16 (Phases 2–4) | Spam filter UI + mark/not-spam + config sync | 2026-06-12 (pending release) | Settings → Spam tab; right-click Mark-as-spam/Not-spam (MainViewModel commands + ImapService INBOX resolve); `spam_json` Firestore sync; `RemovedDefaults` ledger so deleted built-in keywords stick. |
| P1-11 (T7–T9) | Keyboard shortcuts — Del / F5 / Ctrl+R / Ctrl+Shift+M / Ctrl+Enter | 2026-06-12 (pending release) | Single MainWindow.KeyDown (bubbling, Delete focus-guarded) + ComposeWindow Ctrl+Enter. Code-complete, untested. |
| P1-4 (toolbar) | Ribbon Move button → folder picker | 2026-06-12 (pending release) | Extracted shared `Controls/FolderMoveMenu.cs`; right-click + ribbon now share one builder. |
| — | Ribbon easy-win wiring | 2026-06-12 (pending release) | Send/Receive (big), Update Folder, Rules, Account Settings wired to existing surfaces. Feature-less buttons left inert by design. |
| P1-16 (Phase 1) | Built-in spam filter — classifier + auto-route to Junk + trusted-sender bootstrap from Sent | 2026-05-15 (v0.12.5) | 9 new files in `Core/Spam/` + `Core/Services/`. ~70 default keywords. JSON-merge-on-load preserves user customizations across keyword expansions. |
| P1-5c (partial) | Cross-folder server search ("Search server for more results" link) | 2026-05-15 (v0.12.5) | IMAP SEARCH FromContains OR SubjectContains across all selectable folders of the current account. Per-folder cap 50, total cap 200, sorted by SentAt desc. |
| — | Mail-list auto-refresh on poll | 2026-05-15 (v0.12.5) | MainViewModel subscribes to `MessagesPolled` and refreshes Messages in place when the polled folder matches the visible folder. Preserves SelectedMessage's BodyHtml/BodyPlain across the rebuild. |
| — | Decoupled poller from notification toggle | 2026-05-15 (v0.12.5) | `EnableNewMailNotifications` no longer gates the entire poll. `TrayNotifier.OnNewMail` now gates the balloon; cache/indexer/rules/spam/auto-refresh all keep running. |
| — | ISO 8601 cache sort (sent_at) | 2026-05-15 (v0.12.5) | Replaces lexicographic-on-display-string sort that surfaced Tuesday-dated mail above today's. `Message.SentAt` (DateTimeOffset?) added; cache self-heals legacy rows on next poll. |
