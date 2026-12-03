# Session Summary — 2026-12-03 (covers 2026-12-02 and 2026-12-03)
**Project:** The Great Email App
**Duration:** ~2 days, one continuous session (12/2 from 12:00, 12/3 10:45–13:35)
**Engineer:** James Reed + Claude Opus 5.5

---

## What Was Done

| # | Item | Files Changed | Status |
|---|------|--------------|--------|
| 1 | Single-instance guard (KI-1): a second launch focuses the open window | `Services/SingleInstanceGuard.cs` (new, Rev 1), `App.xaml.cs` (Rev 15), `Services/TrayNotifier.cs` (Rev 7) | ✅ Done |
| 2 | Sent mail lists "To: <recipients>" instead of your own name | `Message.cs` (Rev 3), `ImapService.cs` (Rev 8), `MarkedMailCache.cs` (Rev 2), `MessageViewModel.cs` (Rev 3), `MainViewModel.cs` (Rev 18), `MailList.xaml` (Rev 8) | ✅ Done (not seen on screen) |
| 3 | Read-only review of rules + spam filter against live mail (~440 msgs, then 7,809) | scratchpad tools only | ✅ Done |
| 4 | Brand-impersonation check (+80) and fake "from yourself" check | `Spam/SpamFilter.cs` (Rev 3), `Spam/SpamFilterEngine.cs` | ✅ Done |
| 5 | Trust everyone you write to: on send + Sent rescan each launch (`TrustedSentScanThrough`) | `SpamFilterEngine.cs`, `ISpamFilterEngine.cs`, `SpamFilterConfig.cs` (Rev 7), `ComposeViewModel.cs` | ✅ Done |
| 6 | Rule "contains" with a comma list = any entry (rule 7 Vendor ads now works) | `Rules/RulesEngine.cs` | ✅ Done |
| 7 | Mail cleanup: 5 Petfolk messages back to Inbox; 4 old phish moved to All Spam/TGEA | server only (one-off scratchpad tools) | ✅ Done |
| 8 | Preflight names the session "Preflight TGEA M/D" | `.claude/commands/preflight.md` | ✅ Done |
| 9 | xUnit test project (76 tests, Core only, in-memory fakes) | `tests/GreatEmailApp.Tests/*` (new), `GreatEmailApp.Core.csproj` (InternalsVisibleTo), `GreatEmailApp.sln` | ✅ Done |
| 10 | Rules run before the spam filter (P2-1e) | `RulesEngine.cs` (Rev 8), `IRulesEngine.cs` (Rev 5), `SpamFilterEngine.cs`, `App.xaml.cs` (Rev 16) | ✅ Done |
| 11 | Spam rules sweep the spam folders every 30 min (P2-1d) | `RulesEngine.cs` (Rev 8) | ✅ Done — live, first run removed ~180 junk-TLD messages |
| 12 | Cache drops rows for moved/deleted mail | `SqliteMessageCache.cs` (Rev 4), `IMessageCache.cs` (Rev 3), `MainViewModel.cs` (Rev 19), `App.xaml.cs` (Rev 17) | ✅ Done |
| 13 | Spam stats in Settings → Spam (P1-16 phase 5) | `Spam/SpamStats.cs` (new), `SpamFilterEngine.cs` (Rev 10), `ISpamFilterEngine.cs` (Rev 4), `AppPaths.cs` (Rev 8), `SettingsViewModel.cs`, `SettingsDialog.xaml(.cs)` | ✅ Done, seen on screen |
| 14 | Draft auto-save every 30 s (P2-4) | `Services/DraftAutoSaver.cs` (new), `ComposeViewModel.cs`, `ComposeWindow.xaml.cs` | ✅ Done, seen on screen |
| 15 | Plain-text signatures per account, synced (P2-2) | `Services/Signatures.cs` (new), `Account.cs` (Rev 2), `JsonAccountStore.cs` (Rev 4), `FirestoreSyncService.cs` (Rev 5), `ComposeViewModel.cs` (Rev 5), `ComposeWindow.xaml.cs` (Rev 5), `SettingsViewModel.cs` (Rev 10), `SettingsDialog.xaml` (Rev 7), `SettingsDialog.xaml.cs` (Rev 7) | ✅ Done — Settings UI seen; not yet seen in a real email |
| 16 | Turned off the Claude Code feedback survey | `~/.claude/settings.json` (user file, not in repo) | ✅ Done — confirm after app restart |

---

## Commits Pushed

| SHA | Message |
|-----|---------|
| 43352fc | fix: single-instance guard so a second launch focuses the open window (KI-1, FIX-2026-12-02-001) |
| a3d22f7 | feat(mail-list): show "To: <recipients>" for mail you sent |
| 68e0d9c | fix(spam): catch brand impersonation and self-spoofs, trust recipients, fix rule "contains" lists |
| f497af5 | chore(preflight): name each session "Preflight TGEA M/D" |
| 4b535b3 | test: add xUnit project covering rules matching and the spam filter |
| c7f6f7e | fix(rules): run mail rules before the spam filter on each poll (P2-1e) |
| 7e9d729 | feat(rules): Spam-category rules sweep the spam folders (P2-1d) |
| 1f59718 | fix(cache): drop cached rows for mail that has left a folder |
| bd6b1f6 | feat(spam): Settings → Spam shows what the filter has caught (P1-16 phase 5) |
| 6980dca | feat(compose): auto-save drafts every 30 seconds (P2-4) |
| ca44681 | feat(compose): plain-text email signatures per account (P2-2) |

All pushed to origin/main. Not yet released.

---

## Bugs Fixed

| Fix ID | Description | Root Cause |
|--------|-------------|-----------|
| FIX-2026-12-02-001 | Two app instances could run at once | No single-instance guard; `Shutdown()` in OnStartup crashes with StartupUri → `Environment.Exit` |
| FIX-2026-12-02-002 | Brand-impersonation and "from yourself" phish reached the Inbox | No layer compared display-name brand with sender domain |
| FIX-2026-12-02-003 | New contacts (Petfolk) never trusted; learning filter moved client mail to spam | Trusted list built once from Sent and never again |
| FIX-2026-12-02-004 | "From contains" comma lists never matched (rule 7) | Contains required every token |
| FIX-2026-12-03-001 | Rules and spam filter raced on new mail | Both subscribed to the same poll event, no ordering |
| FIX-2026-12-03-002 | Moved/deleted mail lingered in the cache under its old folder | Cache only upserted, never removed |

---

## Bugs Discovered (Open)

| # | Description | Priority | Next Step |
|---|-------------|---------|-----------|
| 1 | Phish with no brand in the name (e.g. "PO FOR AFLA Gmbh" from hrbjindun.com) still gets through | P3 | Watch spam-review.jsonl; consider a purchase-order/invoice phish pattern |
| 2 | Heartland Lenders "LOC Status" and Delta Dental sit in All Spam/TGEA — possible false positives | P3 | Owner to judge; "Not spam" if real |
| 3 | Sent "To:" list view never confirmed on screen | P3 | Glance at the Sent folder |

---

## Decisions Made

| Decision | Rationale |
|----------|-----------|
| Rule 1 stays a permanent delete; no trust for smile.io | Owner doesn't want spam kept |
| "Not spam" does not restore unread | You've read it to judge it |
| Auto-trust every recipient (accepting unsubscribe replies get trusted) | Keeps new client threads out of spam |
| Spam-folder sweep runs Spam-category rules every 30 min | Owner OK'd after a dry run showed ~195 matches, all spam |
| Signatures: plain text now, HTML later; above the quote; synced | Speed now, Outlook parity later |
| Tests reference Core only | Running app locks the WPF bin; see rulebook §19 |
| Preflight names sessions "Preflight TGEA M/D" | Easier to see when a session started |

---

## Rulebook Changes

- Rev 4 → 5.
- §3: tests live in `tests/GreatEmailApp.Tests`, run before committing Core changes, fakes only.
- §8 KI-1 marked fixed (12/2).
- §19 Lessons: tests reference Core only; break a fix once to trust its tests; Account fields need both DTOs; dry-run before automated bulk deletes.

---

## Roadmap Changes

- ✅ DONE: P2-1d, P2-1e, P2-1f, P2-4, P2-TD-8, P1-16 phase 5.
- ⚠️ PARTIAL: P2-2 (plain text done, HTML to do), P2-TD-1 (76 tests).
- Shipped Log and the customer-facing Unreleased notes updated.

---

## Next Session Must Do First

1. Build and tag a release (v0.14.0) on the release PC, then update BOTH PCs together (signature fields drop on an older build).
2. Add a signature in Settings → Accounts and check it appears in a new email and above the quote in a reply.
3. Check Settings → Spam stats after a day of mail, and look at the Sent folder's "To:" rows.

---

## Blockers

| Blocker | Waiting On |
|---------|-----------|
| Release v0.14.0 | Owner — build/tag on the release PC |
| Heartland / Delta Dental in TGEA | Owner decision |
