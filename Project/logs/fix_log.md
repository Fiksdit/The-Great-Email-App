# Fix Log

Permanent record of bug-class changes per rulebook §16. Newest first.

---

## FIX-2027-01-01-002 — No Mark all as read on a folder whose unread mail is in subfolders
**Area:** FolderViewModel, MainViewModel.MarkFolderReadAsync, MailList / marking mail read
**Status:** 🔧 Fixed 2027-01-01, not released; builds, not clicked through in the app
**Priority:** P3

**Symptom**
- Owner: Gmail folders don't show Mark all as read, but Hotmail's do.

**Root cause**
- Not a Gmail difference. A collapsed folder's badge counts its subfolders (Business 4, Casino 3, both in subfolders), but the button and the right-click item looked only at the folder's own unread mail. The button was hidden and the menu item did nothing, without a word. The Hotmail folder's unread mail is its own.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- The button shows whenever the folder or a subfolder has unread mail. With unread subfolders it first asks, naming each one and its count; when the folder has its own unread mail too, No marks only that folder.
- With nothing unread, the menu item says so.

**Files changed**
- `src/GreatEmailApp/ViewModels/FolderViewModel.cs`, `src/GreatEmailApp/ViewModels/MainViewModel.cs`, `src/GreatEmailApp/Controls/MailList.xaml`

---

## FIX-2027-01-01-001 — Gmail folders still took 5 to 7 seconds
**Area:** ImapService, MainViewModel.SelectFolderAsync / opening a folder
**Status:** 🔧 Fixed 2027-01-01, not released; timed on real Gmail (read-only), not clicked through in the app
**Priority:** P2

**Symptom**
- Owner, on v0.20.1: "it is still slow on the folders". The log had Inbox 6.9 s, Casino 6.8 s, Business 6.6 s.

**Root cause**
- The preview lines: for 200 emails they take about 3 s of a 5 s load, and nothing showed until all 200 were in.
- The kept connection was handed back only after its folder was closed in the background. A read right behind another (the open folder's refresh after each new-mail check) found none and signed in again.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- A Gmail folder with no saved copy shows its newest 25 first and the rest after. An email opened meanwhile stays open.
- The connection is handed back at once with its folder open; the next read closes that folder only if it wants the same one, so new mail is still seen.
- Timed: newest 25 in 1.6 to 1.9 s (three folders), all 200 in 5.8 to 7.9 s, the same folder again 0.6 s, Inbox right after an Inbox read 0.6 s. The list is identical to a fresh sign-in's.

**Files changed**
- `src/GreatEmailApp.Core/Services/ImapService.cs`, `src/GreatEmailApp/ViewModels/MainViewModel.cs`

---

## FIX-2026-12-31-004 — A Gmail folder opened for the first time stayed empty
**Area:** MailRetry, ImapService / opening a folder or an email
**Status:** ✅ Fixed 2026-12-31, v0.20.1; unit tests, and timed on real Gmail (read-only). The owner has not confirmed it in the app yet
**Priority:** P2

**Symptom**
- Owner: the Gmail Inbox opened instantly, but another Gmail folder showed nothing in the 20 to 30 s they waited.

**Root cause**
- Gmail was delaying every command by about 2.4 s (see FIX-2026-12-31-003), and signing in alone took 10 s. A 200-email label needs about 32 s.
- MailRetry (FIX-2026-12-30-007) dropped the first try at 15 s and started again from the sign-in, so the list needed 15 s more than a single try (about 49 s, worked out, not timed).
- The Inbox shows its saved copy meanwhile. A folder never opened on this PC has none.
- The list also waited for the log-out (2.3 s) before showing.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- At 15 s a second try starts beside the first, and the first good answer wins. A hung connection is still covered.
- Opening a folder or an email closes the connection without the log-out round trip.
- A folder that takes over 5 s is logged as OPEN; before, only failures were.
- Then, at the owner's go-ahead (P1-17): one signed-in Gmail connection is kept and reused by the new-mail check, folders and emails; closed after 10 idle minutes; a dead one is replaced without an error. Timed on the real account: Inbox check 11 s with a new sign-in, 2 s kept; a never-opened 200-email label 10 s; one email 1.5 s. Lists match a fresh sign-in. The all-account lists, badge counts and body prefetch still sign in themselves.

**Files changed**
- src/GreatEmailApp.Core/Services/MailRetry.cs (Rev 2), Services/ImapService.cs (Rev 22), Services/KeptConnections.cs (new), src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 34), tests MailRetryTests.cs (Rev 2), KeptConnectionsTests.cs (new)

**Rulebook:** none

---

## FIX-2026-12-31-003 — Gmail checks went from 5 seconds to over a minute and held up every account
**Area:** NewMailPoller, ImapService (lists), unread list
**Status:** ✅ Fixed 2026-12-31, v0.20.1; unit tests, and watched on the real accounts: the Gmail check fell from 95 s to 53, 30 and 17 s in about two hours, then to 1.5 s with the kept connection (P1-17)
**Priority:** P1 (new mail and spam checks late on all accounts)

**Symptom**
- The poll of the owner's Gmail grew steadily from 4 s (12/30, 2 PM) to 95 s (12/31, noon). Accounts were polled one after another, so all of them waited.
- jreed@'s poll reported the same 15 to 18 uids as "new" every time.

**Root cause**
- The poller's seen-list keeps the 500 highest uids. Older mail still in the Inbox fell out of it and counted as new on every poll.
- Any "new" mail refreshes the all-unread list, which downloaded 2,000 Gmail rows with previews again each time, almost without a break. The poll itself fetched the same 50 previews every minute.
- Gmail answered by delaying the account: every IMAP command, even NOOP, took about 7 s.

**Tried**
- Fetching only ids and flags halved the poll (103 s to 50 s) while throttled, but no further: the rest is Gmail's delay per command.

**Fix**
- New = a uid above every one seen before. A renumbered Inbox starts over.
- MailRowCache: a message's row is downloaded once per run; lists then read only ids and flags. Covers the poll, open folder, unread / flagged / priority lists and spam-folder sweep.
- Accounts are polled side by side. A cycle waits at most 15 s for a slow one, and skips an account that is still busy.

**Files changed**
- src/GreatEmailApp.Core/Notifications/NewMailPoller.cs (Rev 5), Services/ImapService.cs (Rev 20), Services/MailRowCache.cs (new), Models/Message.cs (comment)
- tests NewMailPollerTests.cs (new)

**Rulebook:** none

---

## FIX-2026-12-31-002 — Customer email and GitHub notices went to spam
**Area:** Spam filter / SpamFilter, SpamFilterEngine
**Status:** ✅ Fixed 2026-12-31, v0.20.0; unit tests, and replayed on 12,710 real messages (read-only)
**Priority:** P2 (real mail lost in All Spam › TGEA)

**Symptom**
- The 2026-12-31 spam scan found a repair customer's follow-up from Gmail in info@'s TGEA (learned score 27, nothing else against it), and two GitHub issue notices caught as "fake Re:".

**Root cause**
- The learning filter knows few customer emails: customers write to the Inbox, which training skips (KI-6). Everyday words ("afternoon", "brought", "couple weeks") are common in pitches, so they add up.
- GitHub threads point only at GitHub's own message ids and carry the commenter's name, so they fail both the reply check and the name check (40 + 35).

**Tried**
- Nothing failed.

**Fix**
- SpamFilter.IsOwnDeviceMail: a personal mailbox (Gmail, Hotmail...) writing about "my phone / laptop / Switch...". The learning filter doesn't judge those; keywords and the blocked list still do. Replay: 3 customer emails released, no spam released.
- github.com is exempt from both checks.

**Files changed**
- src/GreatEmailApp.Core/Spam/SpamFilter.cs (Rev 7), SpamFilterEngine.cs (Rev 15), tests SpamScanTests.cs (new)

**Rulebook:** none

---

## FIX-2026-12-31-001 — Pitches and mailbox phishing just under the spam limits
**Area:** Spam filter / SpamFilter, SpamFilterEngine
**Status:** ✅ Fixed 2026-12-31, v0.20.0; unit tests, and replayed on 12,710 real messages (read-only): 18 more caught, all pitches or bulk ads
**Priority:** P2

**Symptom**
- Emails the owner marked by hand since 12/22 scored just under both limits, for example 40 of 70 on the checks and 12.6 of 16 on the learning filter. "Password Expiry Notice" from "fiksdit.com" at another domain scored 0.

**Root cause**
- The two layers never added up.
- An added Gmail account made gmail.com one of the user's "own domains", so the fake "Re:", unsigned and pitch-word checks skipped every Gmail sender, and the learning filter ignored gmail.com as a clue. Same for Hotmail.
- The name check matched "fiksdit.com" to stroelife.com on the word "com".

**Tried**
- Lower learning limit at 10 instead of 12: also took an Ingram Micro invitation. Kept 12.
- Account words plus the own domain in the subject: left out, real cPanel notices look the same.

**Fix**
- LearnedBar: three quarters of the learning limit when the checks already give 35 or more.
- OwnDomains leaves out shared mail providers.
- New checks: the user's own domain as the sender name from another address (80, decisive); "Hi ," with the name missing (40, supporting). com/net/org/www no longer count as name words.

**Files changed**
- src/GreatEmailApp.Core/Spam/SpamFilter.cs (Rev 7), SpamFilterEngine.cs (Rev 15)
- tests SpamScanTests.cs (new), ActivityLogTests.cs (Rev 2: runs alone; it failed about 1 run in 5 when other tests wrote to the shared log)

**Rulebook:** none

---

## FIX-2026-12-30-011 — "Today" hidden above the calendar panel's day list
**Area:** Calendar panel / CalendarPanel
**Status:** ✅ Fixed 2026-12-30, v0.20.0; checked in the real window (the same check fails on the old code)
**Priority:** P3

**Root cause**
- WPF opens a drop-down scrolled so the selected item is first. The day starts on Tomorrow, so Today was just above the visible part. The owner nearly missed it.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- When the day list opens, it goes to the top, then scrolls only as far as the selected day needs. The day still starts on Tomorrow.

**Files changed**
- src/GreatEmailApp/Controls/CalendarPanel.xaml, CalendarPanel.xaml.cs (Rev 2)

**Rulebook:** none

---

## FIX-2026-12-30-010 — Spam showed in the Inbox until the filter moved it
**Area:** Spam filter / SpamFilterEngine, InboxHold
**Status:** ✅ Fixed 2026-12-30, v0.19.2; unit tests, and the real list code with a made-up mailbox; not run on the real one
**Priority:** P2

**Root cause**
- The spam filter runs after the rules, and the list reloaded as soon as the rules were done, while the filter was still moving mail.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- The hold from FIX-2026-12-30-008 is now one class, InboxHold, with one instance in the rules engine and one in the spam filter. A list shows what both let through.
- The list reloads on SpamFilterEngine.PollChecked, after both have run. MessagesPolledEvent.TopUid tells the filter how far the poll went, since it only receives mail that no rule claimed.
- The same safety: a failed move shows the email, and nothing is held for more than 2 minutes. With the filter off, nothing is held.
- Known limit: spam-looking mail that a rule claims but leaves in the Inbox waits for the next mail check before it shows.

**Files changed**
- src/GreatEmailApp.Core/Notifications/InboxHold.cs (new), NewMailEvent.cs (Rev 3), Rules/RulesEngine.cs, Spam/SpamFilterEngine.cs (Rev 14), ISpamFilterEngine.cs (Rev 5), ViewModels/MainViewModel.cs, tests RulesThenSpamTests.cs

**Rulebook:** none

---

## FIX-2026-12-30-009 — Full-screen window couldn't be dragged to another monitor
**Area:** Title bar / TitleBar.xaml.cs
**Status:** ✅ Fixed 2026-12-30, v0.19.2; checked with the real window that it restores under the pointer; the mouse drag itself still needs a try by hand
**Priority:** P3

**Root cause**
- The window has no system title bar, and Windows won't move a maximized window through DragMove, so nothing happened.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- Once the pointer really moves (a click doesn't count), the window goes back to its normal size with the same spot of the title bar under the pointer, then moves. The maximize icon now follows the window state however it changes.

**Files changed**
- src/GreatEmailApp/Controls/TitleBar.xaml.cs (Rev 9)

**Rulebook:** none

---

## FIX-2026-12-30-008 — Mail a rule files away showed in the Inbox first
**Area:** Rules / RulesEngine, MainViewModel
**Status:** ✅ Fixed 2026-12-30, v0.19.2; unit tests, and the real list code with a made-up mailbox; not run on the real one
**Priority:** P2

**Root cause**
- The list reloaded on the poll itself, at the same moment as the rules started moving mail, so it often still held the email. Opening the Inbox between polls showed it too.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- The list reloads after the rules have run (PollProcessed). RulesEngine.ReadyToShow leaves out Inbox mail that a rule will move or delete, until the rules have run on it, and mail already moved. Safety: a failed move shows the email, and nothing is held for more than 2 minutes.
- Owner's rule (2026-12-30): mail must not show in the Inbox until the rules have checked it and it's staying.
- The spam filter's catches: FIX-2026-12-30-010, which also moved the hold logic into InboxHold.

**Files changed**
- src/GreatEmailApp.Core/Rules/RulesEngine.cs (Rev 14), IRulesEngine.cs (Rev 8), ViewModels/MainViewModel.cs (Rev 32), tests RulesThenSpamTests.cs (Rev 4)

**Rulebook:** none

---

## FIX-2026-12-30-007 — New MobileSentrix mail missing from its open folder; failures were silent
**Area:** MainViewModel / folder and email loading
**Status:** ✅ Fixed 2026-12-30, v0.19.2; unit tests, and the real list code with a made-up mailbox. The server and ImapService listed the real folder correctly in a read-only check
**Priority:** P2

**Root cause**
- Only the Inbox reloaded after new mail. Any other open folder stayed as it was when a rule filed mail into it.
- A folder or email that failed to load said nothing useful, and F5 still reported "up to date".
- NOT PROVEN: why the owner's F5 didn't help. The log shows F5 at 12:20:26, 21 s before the next code was sent, and no successful load of that folder after 12:18. A failed load left no trace, so the log can't say more. Failures are now logged as OPEN.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- Any open folder reloads after each poll. Folder and email loads get a second try (MailRetry, 15 s) and then say what went wrong, in the reading pane for an email. F5 reports a folder that didn't load. An email that a rule has just moved opens from its new folder.

**Files changed**
- src/GreatEmailApp.Core/Services/MailRetry.cs (new), ViewModels/MainViewModel.cs (Rev 32), MessageViewModel.cs (Rev 6), tests MailRetryTests.cs (new)

**Rulebook:** none

---

## FIX-2026-12-30-006 — Emails stayed blank after one with a picture that never loaded
**Area:** Reading pane / MessageBodyView
**Status:** ✅ Fixed 2026-12-30, v0.19.2; reproduced with a picture server that never answers: later emails stayed blank, also after clicking off and back. Now each shows in under 0.2 s
**Priority:** P1

**Root cause**
- The view queues a new email until the page before it has finished loading (FIX-2026-05-13-003), and a page only finishes when its last picture arrives. With remote images on, one dead picture blocked every later email. The owner's MobileSentrix email was saved complete on the PC at the time; this is the one cause found that matches it, but the original moment can't be replayed.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- A new email stops the page still loading, which raises NavigationCompleted and loads the new one. The queue stays, so the older race isn't back.

**Files changed**
- src/GreatEmailApp/Controls/MessageBodyView.xaml.cs (Rev 7)

**Rulebook:** none

---

## FIX-2026-12-30-005 — Create rule applied to 0 emails (KI-9)
**Area:** Rules / QuickRule.Apply, MainViewModel.AcceptFilingOffer
**Status:** ✅ Fixed in v0.19.1; covered by a unit test that fails with the old lookup
**Priority:** P3 (new mail was still filed)

**Root cause**
- A folder can have several "Folder: X" rules: AddSenders can't add a second sender to a match-all rule, so it makes a new one. Both callers then took the first such rule, not the one holding the sender, and ran it on the Inbox.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- FolderRuleBook.RuleHolding finds the rule by the sender entry. Used by Create rule and "Always file here".

**Files changed**
- src/GreatEmailApp.Core/Rules/FolderRuleBook.cs (Rev 2), QuickRule.cs (Rev 2)
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 31), tests/GreatEmailApp.Tests/QuickRuleTests.cs (Rev 2)

**Rulebook:** §8 KI-9 closed

---

## FIX-2026-12-30-004 — Scroll handle shrank to 8 px in long lists
**Area:** Scrollbars / Themes/Controls.xaml, ScrollThumb
**Status:** ✅ Fixed in v0.19.1; measured with 5,000 rows: 8 px before, 40 px after, still reaches the end
**Priority:** P3

**Root cause**
- WPF's Track shrinks the handle in proportion to the list, down to half of the system arrow-button height (17 px → 8 px). The all-unread view can hold thousands of rows.

**Tried**
- Ruled out before coding: MinHeight on the handle (Track ignores it) and a bigger arrow-button height for the whole scrollbar (the arrow buttons would grow too).

**Fix**
- ScrollThumb.MinLength (attached property, 40 in the shared ScrollBar style) puts the larger value on the Track only. The rest of the bar looks the same. Applies to every vertical scrollbar in the app; emails are drawn by WebView2 and aren't affected.

**Files changed**
- src/GreatEmailApp/Controls/ScrollThumb.cs (new), Themes/Controls.xaml (Rev 4)

**Rulebook:** none

---

## FIX-2026-12-30-003 — Mail filed by a new rule stayed in the list until Refresh
**Area:** MainViewModel.CreateRuleFromMessage, ApplyFilingAsync / RulesEngine.ApplyAsync
**Status:** ✅ Fixed in v0.19.1; checked with the real pop-up and made-up accounts
**Priority:** P3

**Root cause**
- Create rule only refreshed the badges after filing. "Always file here" reloaded the open folder, but not an all-mail view, which has no folder.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- RuleApplyResult.MovedIds lists the emails that really left the folder (a refused move isn't in it). Both paths drop exactly those rows, and their cache entries, at once (DropMovedRows).

**Files changed**
- src/GreatEmailApp.Core/Rules/RulesEngine.cs (Rev 13), IRulesEngine.cs (Rev 7)
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 31), Views/Dialogs/QuickRuleDialog.xaml.cs (Rev 2)
- tests/GreatEmailApp.Tests/RulesThenSpamTests.cs (Rev 3)

**Rulebook:** §8 KI-9 found on the way

---

## FIX-2026-12-30-002 — "Search server" did nothing in the all-mail views (KI-8)
**Area:** MainViewModel.SearchServerAsync
**Status:** ✅ Fixed in v0.19.1; checked with made-up accounts, not on real mail
**Priority:** P3

**Root cause**
- The search took its account from the selected folder. The all-mail views have none, so it returned silently.
- Found on the way: a new-mail check while the Inbox was open replaced the search results with the Inbox.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- An all-mail view searches its account, or every account together (200 each, newest 500 shown). Rows name their folder and account. An account that can't be searched is named.
- Background refreshes leave search results alone until the search box is cleared or another folder is opened. Results that arrive after moving elsewhere are dropped.

**Files changed**
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 31)

**Rulebook:** §8 KI-8 closed, KI-9 added

---

## FIX-2026-12-30-001 — Retraining would learn Needs Reviewed and Not Spam as spam (KI-5)
**Area:** Spam / SpamFilterEngine.TrainingKind
**Status:** ✅ Fixed; covered by unit tests. In v0.19.1; not run against the real mailboxes
**Priority:** P3 (would push real mail to spam after a retrain)

**Symptom**
- None seen. Found by reading the code (KI-5, 2026-12-17), and no longer harmless since 2026-12-21, when 174 emails that might be real were put in All Spam › Needs Reviewed.

**Root cause**
- TrainingKind calls every folder with "spam" anywhere in its path a spam example. Both folders sit under All Spam.

**Tried**
- Nothing else; fixed on first attempt.

**Fix**
- Training skips any folder named Needs Reviewed or Not Spam, and folders inside them. They teach neither spam nor good.
- Mark as spam / Not spam still teach from the email itself, wherever it is.
- Training only. The spam-rule sweep (junk domain extensions) still covers Needs Reviewed, on purpose (James, 2026-12-30).
- ALNW's spam-model.json was last fully trained 2026-12-18, before Needs Reviewed existed, so it needs no retrain. Other PCs not checked: one trained on or after 2026-12-21 should press Retrain once it has this fix.

**Files changed**
- src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs (Rev 13)
- tests/GreatEmailApp.Tests/SpamFilterEngineTests.cs (Rev 3; the 4 cases for these folders fail without the fix)

**Rulebook:** §8 KI-5 closed

---

## FIX-2026-12-23-001 — Unread filter hid older unread mail; badge counted mail already read
**Area:** Mail list filters and folder badges / MainViewModel, ImapService.ListFilteredAsync
**Status:** ✅ Fixed; checked in the running app
**Priority:** P2 (unread mail the filter never showed)

**Symptom**
- 2026-12-23: 3D Printer Suppliers showed a 1; its Unread filter said "1 unread in this folder, older than the messages listed here" and showed nothing (wording from FIX-2026-12-22-003).

**Root cause, two separate faults**
- Stale badge: the server had 0 unread of 89. Badges were re-read only after a rule moved mail, so mail read elsewhere (probably what happened here; not proven) stayed counted.
- Filters looked only at the newest 200 loaded. Vendor Ads had 39 unread and could show 2.
- Found on the way: a read/unread change was applied to the first account with a folder of that name, so reading mail in a second account's INBOX changed the first account's badge.

**Tried**
- FIX-2026-12-22-003 explained the gap in words instead of showing the mail. Wrong answer, and it trusted the badge.
- Adding the older matches at the end of the list: out of date order, since mail filed late can be older than rows before it. Now inserted by date.

**Fix**
- Unread, Flagged and Priority ask the server for every match in the folder (newest 500) when more than the loaded 200 may exist. All still shows just the newest 200.
- Badges: corrected from the server's own answer when a folder is opened or filtered, and re-read every 5 minutes per account.
- Read/unread changes go to the right account's badge.
- Date headings are worked out from the visible rows, so a filter or search no longer drops them.

**Files changed**
- src/GreatEmailApp.Core/Services/ImapService.cs (Rev 18), IImapService.cs (Rev 9)
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 29), MessageViewModel.cs (Rev 4)

**Rulebook:** none

---

## FIX-2026-12-22-004 — Mark as spam sometimes left the email in the folder
**Area:** ImapService / SmtpService connect, MainViewModel.MarkAsSpamOneAsync
**Status:** ✅ Fixed; the retry has recovered real hung connections overnight
**Priority:** P2 (any move, delete or mark could silently not happen)

**Symptom**
- 2026-12-22 15:15: Mark as spam on an American Express phish in Questions; it stayed. Status bar: "Couldn't move: Could not reach the server." A second click usually works.

**Root cause**
- Every action opens its own connection. About 1 in 150 to mail.fiksdit.com:993 never answers (36 of 5,519 polls), and Windows gives up after 21 s. The next connection, about a second later, nearly always works. The app never tried again.
- Why the connections hang (InMotion or the network between) is not known.

**Tried**
- 12 plain connections in a row, 1.5 s apart: all answered in under 100 ms, so it isn't a simple rate limit.

**Fix**
- New ServerDialer: drops a hung try after 4 s and dials again (then 6 s, 10 s), for IMAP and SMTP. Only the dialing repeats, before login, so nothing can be moved or sent twice. Refused connections and unknown hosts still fail at once. Logged as CONN in activity.log.
- Mark as spam moves the email first and only then blocks, logs and learns, so clicking again after a failure doesn't teach the filter twice.
- A failed move names the email and says it's still in the folder; logged as MOVE.

**Files changed**
- src/GreatEmailApp.Core/Services/ServerDialer.cs (new), ImapService.cs (Rev 17), SmtpService.cs (Rev 3)
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 28)
- tests/GreatEmailApp.Tests/ServerDialerTests.cs (new, 7 tests)

**Rulebook:** none

---

## FIX-2026-12-22-003 — Folder badge showed 1, Unread filter showed nothing
**Area:** Mail list / MainViewModel.UpdateListEmptyState, FolderViewModel, MailList.xaml
**Status:** ✅ Fixed; checked in the running app
**Priority:** P3 (confusing, no mail lost)

**Symptom**
- 2026-12-22: Federated (collapsed) had a red 1; its Unread and Flagged filters were both empty.

**Root cause**
- The count was right: a collapsed folder's badge includes its subfolders (FIX-2026-12-04-003), and the unread email was in Federated › Helpdesk. The empty Unread list was a blank pane, so the badge looked wrong. Only the badge's tooltip explained it.

**Tried**
- Nothing else; fixed on first attempt. The server's unread count per folder was read first, to rule out a stale badge.

**Fix**
- An empty Unread list now names the subfolders holding the unread mail, as links ("Helpdesk (1)"). A link opens the parents in the sidebar and then the folder. If the folder's own unread mail is older than the 200 messages listed, it says so.
- Added with it: a Priority filter beside Flagged, with a "Show priority from all folders" link when empty. The filters and folder buttons wrap to a second line in a narrow list.

**Files changed**
- src/GreatEmailApp/ViewModels/MainViewModel.cs (Rev 27), FolderViewModel.cs (Rev 7)
- src/GreatEmailApp/Controls/MailList.xaml (Rev 13)

**Rulebook:** none

---

## FIX-2026-12-22-002 — Own daily reports went to spam as "fake from yourself"
**Area:** Spam / SpamFilterEngine (IsSelfSpoof, BootstrapTrustedSendersAsync)
**Status:** ✅ Fixed; covered by a unit test, not re-tried by adding a real account
**Priority:** P2 (real mail in spam)

**Symptom**
- 2026-12-22 ~11:02: 10 "Fiks'd IT Corp — Daily Report" emails (info@ to jreed@) moved to All Spam/TGEA. spam-stats.json layer: Fake "from yourself".

**Replicate**
1. With the app running, add an account whose Sent name differs from the other accounts' (info@, "Fiks'd IT").
2. Unread mail from that address in any Inbox is judged spoofed at the next poll.

**Root cause**
- IsSelfSpoof judged as soon as ANY account's Sent names were known, not the sender account's own.
- BootstrapTrustedSendersAsync returned early once the session's scan was done, so an account added later was never read until a restart.

**Tried**
- Nothing else; fixed on first attempt. (First guess, that the reports were moved along with a marked-as-spam email, was wrong: spam-stats.json names the layer.)

**Fix**
- IsSelfSpoof returns false until that address's own Sent mail has been read (_sentNamesReadFor).
- The scan runs again while any account is unscanned.
- The Daily Reports also have a rule now (→ Fiksd IT Business › Daily Emails), and rules run before the spam filter.

**Files changed**
- src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs (Rev 12)
- tests/GreatEmailApp.Tests/SpamFilterEngineTests.cs (Rev 2), Fakes.cs

**Rulebook:** none

---

## FIX-2026-12-22-001 — Cold pitches got through the spam filter
**Area:** Spam / SpamFilter, ImapService.ListMessagesAsync, Message
**Status:** ✅ Fixed; replayed on 4,482 filed messages since June: 22 caught, all spam, no good mail
**Priority:** P2 (spam in the Inbox)

**Symptom**
- 2026-12-22 morning, jreed@ Inbox: "Re: James, quick question" (business capital, shieldsmartnetwork.co) and "your followers" (thetrendgramconnect.co). About 20 more of the same kind were already in INBOX and INBOX.Questions.

**Replicate**
1. Classify either message: no brand, no caps, no keyword, name matches the address. Score 0–25.

**Root cause**
- Cold pitches pose as nothing, so no existing check fired. What they share: no DKIM signature (Authentication-Results dkim=none), a fake "Re:" (no reply headers, or a reply only to the sender's own earlier pitch), and loan / follower pitch words. They rotate domains (mytrendgramattract.co, gotrendgramsignal.co, ...), so blocking domains doesn't hold.

**Tried**
- First version counted any In-Reply-To as a real reply. Replay missed Melissa's email: it replies to her own earlier pitch. Now a reply counts only if it points at someone else's message.

**Fix**
- ListMessagesAsync fetches References + Authentication-Results; Map sets Message.IsReply (ImapService.IsRealReply) and DkimSigned (null when unknown, so cache rows and search hits are never judged).
- SpamFilter 4l–4n, 40 each, skipped for own domains and companies the user knows: unsigned, fake "Re:" (eBay member messages exempt), pitch words in the subject (25 in the preview). Two together reach the 70 threshold.

**Files changed**
- src/GreatEmailApp.Core/Models/Message.cs (Rev 4), Services/ImapService.cs (Rev 16), Spam/SpamFilter.cs (Rev 6)
- tests/GreatEmailApp.Tests/ColdPitchSpamTests.cs (new, 13 tests)

**Rulebook:** none

---

## FIX-2026-12-21-006 — Folder name window cut off its OK and Cancel buttons
**Area:** UI / FolderNameDialog, EnterPasswordDialog, PassphraseDialog
**Status:** ✅ Fixed; New subfolder checked on screen on Nitro
**Priority:** P2 (looks broken)

**Symptom**
- New subfolder: the OK and Cancel buttons were clipped by the bottom edge of the window (owner's screenshot).

**Replicate**
1. Right-click a folder › New subfolder… at 132% display scaling.

**Root cause**
- Fixed `Height` with `ResizeMode="NoResize"`: the content (title, help text, box, error line, buttons) needs more room than the fixed height once fonts scale, and the user can't drag it bigger. EnterPassword and Passphrase windows were built the same way. FolderName and Passphrase also used `RedBrush`, which no theme defines.

**Tried**
- Nothing failed.

**Fix**
- The three windows use `SizeToContent="Height"`; error text uses `RoseBrush`.

**Files changed**
- `src/GreatEmailApp/Views/Dialogs/FolderNameDialog.xaml`, `EnterPasswordDialog.xaml`, `PassphraseDialog.xaml` (Rev 2)

**Rulebook**
- A window that can't be resized must size to its content (`SizeToContent="Height"`), never a fixed Height. Theme colours: use names that exist in Dark.xaml / Light.xaml.

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-21-005 — After Empty Trash the sidebar still showed Trash's ▸, so it looked like nothing happened
**Area:** UI / MainViewModel.EmptyFolderAsync, RunFolderOpAsync · FolderViewModel
**Status:** ✅ Fixed (caret clears at once; full reload follows). Refresh button added (P1-21)
**Priority:** P3

**Symptom**
- Empty Trash worked (server: no subfolders, folder cache without them), but Trash kept its ▸ for a while.

**Replicate**
1. Empty Trash with folders inside it; watch the sidebar while the status says "Emptied…".

**Root cause**
- The status said "Emptied" as soon as the server was done; only then did the app re-read the whole folder list (a STATUS per folder, ~150 folders, several seconds). Until that finished the old tree, with Trash's children, stayed on screen. Not reproduced on the real Trash (it would delete the owner's mail); cause inferred from the code and the server state afterwards.

**Tried**
- Nothing failed.

**Fix**
- On success, Trash's children are removed from the sidebar at once (`FolderViewModel.ClearChildren`: caret, counts); other emptied folders zero their counts. The status reads "… Refreshing folders…" until the reload ends.
- Home › Refresh (and F5): new mail on every account, every folder list and count, the open folder, and the cloud rules/settings. Checked in the app: ~15 s, "Refreshed at 2:33 PM: new mail, folders and rules are up to date."

**Files changed**
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 26), `FolderViewModel.cs` (Rev 6)
- `src/GreatEmailApp/Controls/Ribbon.xaml` (Rev 4), `MainWindow.xaml.cs` (Rev 5)

**Rulebook**
- A folder operation must update the sidebar it changed right away; don't leave it to the slow full folder reload.

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-21-004 — Empty Trash left the folders inside Trash
**Area:** Core / ImapService.EmptyFolderAsync · MainViewModel.EmptyFolderAsync
**Status:** ✅ Fixed; checked on the server with a throwaway folder. Not yet run on the real Trash
**Priority:** P3

**Symptom**
- Right-click Trash › Empty folder removed the messages, but the two folders inside Trash (Justin, 51 emails; test) stayed.

**Replicate**
1. Have a folder inside Trash. Empty Trash: the folder and its mail remain.

**Root cause**
- Empty only flagged and expunged the folder's own messages; subfolders were never part of it. Not a bug in the code, a gap: the owner expects Empty Trash to clear everything in Trash.

**Tried**
- Nothing failed.

**Fix**
- `EmptyFolderAsync(..., deleteSubfolders)`: empties and deletes every subfolder, deepest first, then empties the folder. Used only for Trash; other folders keep their subfolders. The confirmation names the folders and their email counts.
- Checked: created INBOX.tgea-selftest with a child, emptied it: child gone, parent kept; test folder removed.

**Files changed**
- `src/GreatEmailApp.Core/Services/IImapService.cs` (Rev 8), `ImapService.cs` (Rev 15)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 26)

**Rulebook**
- none

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-21-003 — Fake IRS refund email reached the Inbox as only "Suspicious"
**Area:** Core / Spam/SpamFilter.cs · check 4g'
**Status:** ✅ Fixed in code and tests (194/194). Active on Nitro after the next rebuild and restart; `@servermail.com` blocked now
**Priority:** P1 (government phishing in the Inbox)

**Symptom**
- "IRS Direct Deposit – Refund Payment Information" from `vm-jreed@servermail.com` (2026-12-21 04:10) landed in jreed@'s Inbox. spam-review.jsonl: keyword 50 (Suspicious, "Mentions the IRS and billing, but the address is at servermail.com"), learned 3.5 / 16.

**Replicate**
1. Classify a message naming the IRS with "refund payment" from a non-.gov domain: score 50, below the 70 threshold.

**Root cause**
- Government agencies were treated like any brand in the text check (+50, supporting only). The display name ("E-Doc System | fiksdit.com") claimed no brand, so the decisive name check didn't fire.

**Tried**
- Nothing failed.

**Fix**
- New `GovernmentInTextWithMoney`: the IRS or Social Security named in subject/preview with money words (refund, deposit, payment, statement, earnings, benefits, balance, penalty…) from a non-.gov sender adds 80 (decisive). A domain the user knows (trusted or plenty of filed mail, e.g. payroll) is exempt.
- Checked on real mail: no good-folder email matches by subject; the only matches were this email and a fake "Social Security Statement" already in TGEA.
- Settings › Spam: `@servermail.com` blocked (the same domain sent a fake Social Security email caught the same morning).

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilter.cs` (Rev 5)
- `tests/GreatEmailApp.Tests/SpamSenderChecksTests.cs` (4 tests)

**Rulebook**
- none

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-21-001 — Rule priority switch undone by sync; new rules always landed at the bottom
**Area:** Core / SyncCoordinator.MergeRules · new `Rules/RuleOrder.cs` · Settings › Rules
**Status:** ✅ Fixed in code and tests (7 new, 190/190). Rules re-set in the app on Nitro and pushed to the cloud. ALNW needs this build
**Priority:** P1 (Federated mail stopped getting the priority mark; a rule could never run)

**Symptom**
- ALNW stopped marking Federated mail. Nitro's 4 "flag" rules all had Value `''` (plain Flag for review), not `priority`.
- Mara Martyniuk's rule could not be added in a useful place: new rules go to the bottom, below "Federated: everything else" (stop on match), so it would never run.

**Replicate**
1. Change a rule's Value in rules.json without bumping UpdatedAt; sync from another PC: the older cloud copy wins back.
2. Add a rule on PC A, move it up (no way to), sync to PC B: B appends it at the bottom.

**Root cause**
- The 11/27 switch (FIX-2026-11-27-003, "Migration") edited the 4 rules' Value but left UpdatedAt at 11/25, so MergeRules (newer UpdatedAt wins) kept the cloud's plain-Flag copies.
- MergeRules appended cloud-only rules and kept local order; there was no way to reorder rules at all.

**Tried**
- Nothing failed. Found by comparing Nitro's rules.json with the fix log.

**Fix**
- MergeRules: a rule taken from the cloud (new, or newer) is placed right after its predecessor in the cloud list. Local-wins rules stay put.
- Settings › Rules: ▲ / ▼ per rule (within its category group; Shift+click to the top/bottom of the group). A move bumps UpdatedAt so it syncs.
- In the app on Nitro: Travis Malone, Cheryl Buist, Required Action, Missouri DOR → Mark priority (DOR renamed "(priority)"). New "Federated: Mara Martyniuk" (priority, to INBOX.Federated.Mara Martyniuk) and "Federated: Helpdesk (Quickbase)" (to INBOX.Federated.Helpdesk), both moved above "everything else". Cloud push 2026-12-21 17:17:59Z.

**Files changed**
- `src/GreatEmailApp.Core/Sync/SyncCoordinator.cs` (Rev 9), `src/GreatEmailApp.Core/Rules/RuleOrder.cs` (new)
- `src/GreatEmailApp/ViewModels/SettingsViewModel.cs` (Rev 13), `Views/Dialogs/SettingsDialog.xaml(.cs)` (Rev 9)
- `tests/GreatEmailApp.Tests/RuleOrderTests.cs` (new)

**Rulebook**
- Any change to a synced rule, by hand or by script, must bump its UpdatedAt, or sync quietly undoes it. Rule order now syncs only through UpdatedAt.
- An app started from Claude's shell runs inside Claude's private AppData copy: its local saves never reach the real files (mail-server and cloud changes do). Have the owner start the app for any local change.

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-21-002 — Rule editor's "Move to folder" box blank and untypable
**Area:** UI / Themes/Controls.xaml ComboBox template
**Status:** ✅ Fixed (checked in the app: existing folders show; typed paths saved for Mara and Helpdesk)
**Priority:** P2

**Symptom**
- Editing a rule showed an empty "Move to folder" box, so a new rule's folder couldn't be seen or typed.

**Replicate**
1. Settings › Rules › Edit on any Move-to-folder rule: the folder box is empty.

**Root cause**
- The app's ComboBox template had no `PART_EditableTextBox`, so an `IsEditable` ComboBox shows nothing. The value was still stored (Save reads `Text`), so existing rules were not damaged.

**Tried**
- Nothing failed; cancelled the first edit before saving to check the code.

**Fix**
- Template gets a borderless `PART_EditableTextBox`, shown only when `IsEditable` (content presenter hidden then).

**Files changed**
- `src/GreatEmailApp/Themes/Controls.xaml` (Rev 3)

**Rulebook**
- A custom ComboBox template must include `PART_EditableTextBox` if any ComboBox using it is editable.

**Session:** 2026-12-21
**Commit:** _pending_

---

## FIX-2026-12-18-002 — Title-bar search: typed text cut off, and every search said "No matches."

**Area:** `Controls/TitleBar.xaml(.cs)` · search box; `Search/SqliteMessageCache.cs`
**Status:** ✅ Fixed in code and tests; repair checked against a copy of the real damaged file. On-screen check pending
**Priority:** P1

**Symptom:** (James, ALNW, v0.14.0) Typing "test" in the top search box cut the word off on the right, and the results said "No matches." for anything.

**Replicate:**
1. Click the top search box and type a word.
2. The box shrinks to the typed text; results say "No matches.".

**Root cause:**
1. Clipping: the search Grid was `HorizontalAlignment="Center"`, so it sized to its content. With the placeholder hidden, it shrank to the typed text.
2. No results: `%LOCALAPPDATA%\GreatEmailApp\cache.db` on ALNW was damaged (`PRAGMA quick_check` → "*** in database main ***"; `SELECT count(*) FROM messages` → "database disk image is malformed"). Every search threw, and `RunSearch` showed a failed search as "No matches.". The cause of the damage is unknown: no log of it. A process kill can't do this to a WAL database, so suspect a disk or OS-level write problem. Shared-cache mode was also on, which SQLite advises against.

**Tried:** first fix: InitAsync check. In the app it didn't seem to run, because the debug build handed off to the already-running installed copy (single-instance guard). The logic was confirmed on a copy of the real file: quick_check flagged it, the cache was rebuilt, and search returned Ok.

**Fix:**
- Search box set to Stretch, capped at 540.
- A failed search shows its reason.
- The popup always offers "Search the server for …", which runs the mail list's IMAP search.
- `SqliteMessageCache.InitAsync` runs quick_check. On damage, or on a corruption error during search (SQLITE_CORRUPT / NOTADB), it moves `cache.db` (and -wal / -shm) to `cache.db.damaged` and makes a fresh cache. Mail is not lost; the cache refills as folders open.
- Shared-cache mode dropped.

**Files changed:** `Controls/TitleBar.xaml` (Rev 7), `Controls/TitleBar.xaml.cs` (Rev 8), `GreatEmailApp.Core/Search/SqliteMessageCache.cs` (Rev 6), `tests/.../CacheRepairTests.cs` (new, 3 tests)
**Rulebook:** none

---

## FIX-2026-12-18-001 — Settings › Appearance: Theme and Density buttons never showed the current choice

**Area:** `Converters/Converters.cs` · `StringEqualsToBoolConverter`, `StringEqualsToVisibilityConverter`
**Status:** ✅ Fixed (checked on screen 2026-12-18, Debug build on ALNW)
**Priority:** P3

**Symptom:** In Settings › Appearance none of Light / Dark / System, and none of Compact / Cozy / Comfortable, was highlighted, so you couldn't tell which was on. Found while checking v0.17.0 on screen.

**Replicate:**
1. Open Settings › Appearance.
2. Before the fix: no Theme or Density button is highlighted.

**Root cause:** The converters compared `value as string` with the parameter. Theme and Density are enums, so `as string` gave null and the comparison was always false. String bindings (ActiveTab, Filter) worked, which hid it.

**Tried:** nothing — fixed on first attempt.

**Fix:** compare `value?.ToString()`; ConvertBack parses the parameter into the enum when the target is an enum.

**Files changed:** `src/GreatEmailApp/Converters/Converters.cs` (Rev 5)
**Rulebook:** none

---

## FIX-2026-12-17-004 — Pam's fiksdit account listed twice; Add Account allowed the same address twice

**Area:** Add Account dialog (`AddAccountDialog.xaml.cs` · `Save_Click`)
**Status:** ✅ Fixed (guard added; cause on Pam's PC not confirmed)
**Priority:** P2

**Symptom:** On Pam's PC (v0.15.0 testing) her only account, her fiksdit.com address, showed twice when she went to add a new account.

**Replicate:**
1. Settings › Accounts › Add account (or the sidebar's Add account), add an address with its password.
2. Add the same address again: before this fix it saved a second account with a new Id.

**Root cause:** The password form never checked whether the address was already in the app (every new account gets a fresh GUID). The Google/Microsoft sign-in buttons already refused a known address. Sync can't duplicate on its own: a pull replaces the whole roster (SyncCoordinator), it doesn't merge.

**Tried:**
- Nothing — found by reading the code. Not ruled out without Pam's PC: (a) the same account shown twice only in Settings › Accounts (a sync pull landing as the dialog closes reloads the list, then AddAccount_Click adds the result again); (b) Microsoft's own browser account picker listing one address as both work and personal account. If (a), Settings › Remove on the copy would delete both (same Id) and the saved password.

**Fix:** `Account.FindByEmail` (case/space-insensitive). The password form refuses a known address before testing and again right before saving; the sign-in path uses the same helper.

**Files changed:**
- `src/GreatEmailApp.Core/Models/Account.cs` (Rev 3 → 4)
- `src/GreatEmailApp/Views/Dialogs/AddAccountDialog.xaml.cs` (Rev 2 → 3)
- `tests/GreatEmailApp.Tests/AccountDuplicateTests.cs` (new)

**Rulebook:** None.

**Session:** 2026-12-17
**Commit:** (this commit)

---

## FIX-2026-12-17-003 — Gmail/Hotmail: every sent email saved twice; Gmail server search shows each hit 2–3 times

**Area:** `Services/ImapService.cs` · `AppendToSentAsync`, `SearchAllFoldersAsync`
**Status:** ✅ Fixed (found in code review before Pam's Gmail/Hotmail test; not yet seen on a real account)
**Priority:** P2

**Symptom (expected):** On a Hotmail/Outlook.com account each sent message would appear twice in Sent. On Gmail, "Search server for more results" would list the same email once per label (Inbox, All Mail, Starred, Important).

**Replicate:**
1. Add a Hotmail or Gmail account (P3-4 sign-in) and send a message: Sent gets the server's copy and the app's copy.
2. On Gmail, search the server for a sender whose mail is in the Inbox: the hit comes back from INBOX and [Gmail]/All Mail.

**Root cause:** The app always IMAP-APPENDs a Sent copy after SMTP, but Gmail and Outlook.com / Microsoft 365 already file mail sent through their SMTP servers. The all-folder search deduped only by (folder, UID), and Gmail's \All / \Flagged / \Important folders hold copies of mail that is also in real folders.

**Tried:**
- Nothing — found by reading the code; Thunderbird users report the same Outlook.com duplicates (fix there: turn off "Place a copy in"). Fixed on first attempt.

**Fix:** `ServerSavesSentCopy(account)` (SMTP host smtp.gmail.com / smtp.googlemail.com / smtp-mail.outlook.com / smtp.office365.com / smtp.outlook.com) skips the append. Search runs Gmail's virtual folders last and drops a hit whose Message-ID a real folder already returned; mail that is only in All Mail (archived) still shows.

**Files changed:**
- `src/GreatEmailApp.Core/Services/ImapService.cs` (Rev 11 → 12)
- `tests/GreatEmailApp.Tests/SentCopyTests.cs` (new)

**Rulebook:** §18 Search Quality (each email once in results).

**Session:** 2026-12-17
**Commit:** (this commit)

---

## FIX-2026-12-17-002 — v0.14.0 closes silently on PCs with Smart App Control on (unsigned DLLs blocked)

**Area:** `scripts/release.ps1` (release signing) · `App.xaml.cs` startup
**Status:** ⚠️ Open — built and tested on `TAMISOFFICE` (0 errors, no new warnings, 134/134 tests pass) and pushed; not released yet. Closes when a release signed with the new `release.ps1` starts on a PC with Smart App Control on (needs-testing row 7).
**Update 2026-12-17 17:01 CT (Main PC):** the new `release.ps1` was run for real against the unzipped v0.14.0 release: 13 files signed + timestamped, 24/24 Valid inside the re-made `dist/GreatEmailApp-v0.14.0.zip`. Still open: start it on a PC with Smart App Control ON (Tami's was turned off). Details: `Project/signing-findings-2026-12-17.md`.
**Priority:** P1

**Symptom:** On Tami's PC (`TAMISOFFICE`), double-clicking `GreatEmailApp.exe` from the unzipped v0.14.0 release did nothing at all, with or without Run as administrator. No window, no error.

**Replicate:**
1. Windows 11 with Smart App Control **On** (`(Get-MpComputerStatus).SmartAppControlState`).
2. Unzip v0.14.0 and run `GreatEmailApp.exe`. The process exits within a second.
3. Event Viewer → Application: `.NET Runtime` 1026 `FileLoadException ... GreatEmailApp.Core.dll. An Application Control policy has blocked this file. (0x800711C7)` at `App.OnStartup`; `Microsoft-Windows-CodeIntegrity/Operational` 3033/3077 name the same file.

**Root cause:** `release.ps1` signed only `GreatEmailApp.exe`. 13 of the 24 `.exe`/`.dll` files in the v0.14.0 zip were unsigned (`GreatEmailApp.dll`, `GreatEmailApp.Core.dll`, MailKit, MimeKit, H.NotifyIcon ×3, Konscious ×2, SQLitePCLRaw ×3, `e_sqlite3.dll`). For a file its cloud service doesn't know, Smart App Control allows it only with a valid signature, so the signed exe started and the first unsigned DLL it loaded was blocked. The app's crash handlers only write `crash.log` (and are registered after the first Core call), so nothing reached the screen.

**Tried:**
- Tami: Run as administrator, no effect (Smart App Control is a code-integrity policy, not a permission check).
- Nothing else — diagnosed on first look from the .NET Runtime and CodeIntegrity events plus `Get-AuthenticodeSignature` on every file.
- Not done: signing on this PC. Trusted Signing needs the Azure sign-in on James's dev PC, so the real signing run is untested. `release.ps1 -DryRun` against the v0.14.0 folder picked exactly the 13 unsigned files.

**Fix:**
- `release.ps1`: signs every `.exe`/`.dll` in the publish dir whose signature isn't already Valid (Microsoft and other publisher-signed files left alone), 25 per `signtool sign` call, `signtool verify /pa` each batch, then re-reads every signature and fails if any file isn't Valid or a file it signed has no timestamp. New `-PublishDir` and `-DryRun`; `-ArtifactPath` still works (signs that exe's folder). Its "Next" text no longer says to re-run `publish.ps1` to re-zip (that rebuilds and throws the signatures away); it prints the `Compress-Archive` line instead.
- `App.xaml.cs`: `OnStartup` body moved to `StartApp` (`NoInlining`) and wrapped in a catch for HRESULT `0x800711C7` anywhere in the exception chain. It shows "The Great Email App was blocked by Windows" with the blocked file's name and how to fix it, then rethrows so the process ends as before and the .NET Runtime event is still written. The Dispatcher/AppDomain unhandled handlers show the same notice (once) for later blocks such as MailKit on first IMAP use. None of this code touches `GreatEmailApp.Core`. It can't help if `GreatEmailApp.dll` itself is blocked.
- Docs: `scripts/SIGNING.md` (every file signed, why, Smart App Control vs SmartScreen reputation, re-zip step, dry run); `Project/release-process.md` gains the sign + re-zip step and a checklist line. Preflight Step 00 "Known launch blocker" rewritten to match.

**Files changed:**
- `scripts/release.ps1` (Rev 2 → 3)
- `src/GreatEmailApp/App.xaml.cs` (Rev 18 → 19)
- `scripts/SIGNING.md` (Rev 4 → 5)
- `Project/release-process.md` (Rev 1 → 2)
- `.claude/commands/preflight.md` (Step 00 "Known launch blocker")

**Rulebook:** None. Preflight Step 00 "Known launch blocker" covers it.

**Session:** 2026-12-17
**Commit:** the commit that adds this entry, `fix(release): sign every DLL ...`

---

## FIX-2026-12-17-001 — Extra "Sent Messages" folder; TGEA's sent mail split from Outlook's (KI-3)

**Area:** `Services/ImapService.cs` · `AppendToSentAsync`
**Status:** ✅ Fixed
**Priority:** P3

**Symptom:** jreed@fiksdit.com showed two Sent folders in the sidebar. `INBOX.Sent` held Outlook/webmail sent mail (4,089); `INBOX.Sent Messages` held only mail sent from TGEA (7).

**Replicate:**
1. On a cPanel/Dovecot account (mail.fiksdit.com), send a message from TGEA.
2. The copy lands in `INBOX.Sent Messages`, not `INBOX.Sent`.

**Root cause:** `AppendToSentAsync` asked MailKit for the `\Sent` special-use folder first. The server flags both `INBOX.Sent` and `INBOX.Sent Messages` as `\Sent` (LIST confirmed), and MailKit returned `Sent Messages`.

**Tried:**
- Nothing — diagnosed from `folders-cache.json` (both folders Special=Sent, counts 4087 vs 6) plus a read-only IMAP LIST; fixed on first attempt.

**Fix:** Look the Sent folder up by name first (candidates "Sent", "Sent Items", "Sent Messages", in that order), then fall back to `\Sent` special-use. Gmail has no top-level "Sent" so it still uses special-use. Mailbox cleanup with owner approval: moved the 7 messages from `INBOX.Sent Messages` to `INBOX.Sent` (4,089 → 4,096) and deleted the empty folder; server LIST afterward shows only `INBOX.Sent`.

**Files changed:**
- `src/GreatEmailApp.Core/Services/ImapService.cs` (Rev 10 → 11)

**Rulebook:** §8 KI-3 (now fixed).

**Session:** 2026-12-17
**Commit:** see git log (`fix(imap): save sent mail to INBOX.Sent`)

---

## FIX-2026-12-04-003 — Unread badges didn't update after rules filed mail into a folder

**Area:** `Rules/RulesEngine.cs` · `Rules/IRulesEngine.cs` · `MainViewModel` · `FolderViewModel` · `Controls/Sidebar.xaml`
**Status:** ✅ Fixed — owner confirmed on screen 2026-12-04
**Priority:** P2

**Symptom**
- Cheryl Buist's emails (held up at InMotion, then delivered) were filed by the "Federated: Cheryl Buist" rule, marked priority and unread, but no unread badge showed. The server said the folder had 4 unread.

**Replicate**
1. Have a rule that moves mail from a sender into a subfolder (e.g. Federated › Cheryl Buist), with the parent folder collapsed.
2. Receive unread mail that the rule moves → no badge on the folder or its parent until restart.

**Root cause**
- Sidebar unread counts were read only once, from the folder list loaded at startup. Rule moves change counts on the server, but nothing refreshed them.
- A collapsed parent's badge showed only its own unread, so a subfolder's unread mail was invisible while subfolders start collapsed.

**Tried**
- Nothing — found on first look (server STATUS: 4 unread; app showed none).

**Fix**
- `IRulesEngine.MailMoved` (account, source, destinations), raised after a run that moved mail. `MainViewModel` re-reads that account's folder counts from the server 2 s later (debounced per account) and updates changed badges.
- `FolderViewModel.BadgeCount`: a collapsed folder's chip adds its hidden subfolders' unread (Junk subfolders only when the Junk badge setting is on), with a tooltip saying how many are in subfolders. Changes bubble to ancestors. Mark all read still uses the folder's own count.
- Not covered: moves made by the app on another PC update this PC's badges only on restart or its own next rule move.

**Files changed**
- `src/GreatEmailApp.Core/Rules/IRulesEngine.cs` (Rev 6)
- `src/GreatEmailApp.Core/Rules/RulesEngine.cs` (Rev 11)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 22)
- `src/GreatEmailApp/ViewModels/FolderViewModel.cs` (Rev 5)
- `src/GreatEmailApp/Controls/Sidebar.xaml` (Rev 10)
- `tests/GreatEmailApp.Tests/RulesThenSpamTests.cs` (MailMoved tests)

**Rulebook**
- §19 2026-12-04 "Moves the app makes must refresh what it shows".

**Session:** 2026-12-04
**Commit:** 4685e77 (committed 2026-12-17 as a 12/4 straggler)

---

## FIX-2026-12-04-002 — "Mark all as read" was slow and skipped mail past the newest 200

**Area:** `Services/ImapService.cs` · `Services/IImapService.cs` · `MainViewModel` · `Controls/MailList.xaml`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Folder right-click → Mark all as read opened one IMAP connection per unread message, so a big folder took a long time. It also only touched the messages loaded in the list (the §14 200 limit); older unread mail stayed unread on the server.

**Replicate**
1. Open a folder with more than 200 messages and many unread.
2. Right-click → Mark all as read → slow, and the sidebar count comes back above 0 after the next refresh.

**Root cause**
- `MarkFolderReadAsync` looped `SetReadStateAsync` over the loaded `Messages`.

**Tried**
- Nothing — fixed on first attempt.

**Fix**
- `ImapService.MarkAllSeenAsync`: one connection, `SEARCH UNSEEN`, then `STORE +\Seen` in chunks of 500. The VM marks the loaded rows read and sets the folder count to 0.
- A "Mark all read" button in the mail-list header for the open folder (shown while it has unread mail).
- Same session: `MarkReadDelaySeconds` now defaults to 0 (instant), at the owner's request. The setting already existed in Settings.

**Files changed**
- `src/GreatEmailApp.Core/Services/ImapService.cs` (Rev 9)
- `src/GreatEmailApp.Core/Services/IImapService.cs` (Rev 5)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 20)
- `src/GreatEmailApp/Controls/MailList.xaml` (Rev 9)
- `src/GreatEmailApp.Core/Models/AppSettings.cs` (Rev 4)

**Rulebook**
- None.

**Session:** 2026-12-04
**Commit:** 1ab1974

---

## FIX-2026-12-04-001 — Dark mode: emails that set their own text colour showed black text on the dark page

**Area:** `Controls/MessageBodyView.xaml.cs` · `Services/EmailDarkMode.cs` (new) · `Services/ThemeManager.cs`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- The nightly Daily Report (jreed@fiksdit.com) showed near-black text on the reading pane's near-black background. Outlook showed it fine.

**Replicate**
1. Dark theme. Open any HTML email with an inline dark text colour (the Daily Report uses `color:#111`).
2. The text is nearly invisible.

**Root cause**
- The reading pane always wrapped email in a fixed dark style (page `#1f1f1f`, default text light) but left the email's own inline colours alone. Outlook's dark mode rewrites them; ours didn't. The light theme also got the dark page.

**Tried**
- First version judged backgrounds by HSL lightness, which darkened saturated button colours (`#3a6ff8`); switched to perceived brightness (caught by a unit test before shipping).

**Fix**
- `EmailDarkMode.Adapt`: rewrites colours in `style=""`, `<style>` blocks and legacy `color=`/`bgcolor=` attributes. Text below 4.5:1 contrast on the page is lightened keeping its hue; light backgrounds (brightness > 0.4) are darkened, white → page colour. `url(...)` and body text untouched.
- Light theme shows email on white without rewriting. The open message re-renders on theme change (`ThemeManager.IsDark`).
- Tests: `EmailDarkModeTests` (8).

**Files changed**
- `src/GreatEmailApp.Core/Services/EmailDarkMode.cs` (Rev 1, new)
- `src/GreatEmailApp/Controls/MessageBodyView.xaml.cs` (Rev 5)
- `src/GreatEmailApp/Services/ThemeManager.cs` (Rev 2)

**Rulebook**
- None.

**Session:** 2026-12-04
**Commit:** 1ab1974

---

## FIX-2026-12-03-002 — Moved or deleted mail stayed in the local cache under its old folder

**Area:** `Search/SqliteMessageCache.cs` · `Search/IMessageCache.cs` · `MainViewModel` · `App.xaml.cs`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- After "Not spam" moved Jacob Ewing's email from All Spam/TGEA to the Inbox (2026-12-02), cache.db still listed it in TGEA. Stale rows show in a folder's instant pre-paint (until the live list replaces it) and in search results that point at the wrong folder.

**Replicate**
1. Move a message (or let a rule / the spam filter / another program move it).
2. Open the old folder → for a moment the message is still there; search still finds it in the old folder.

**Root cause**
- The cache only ever upserted envelopes. Nothing removed rows for mail that had left a folder.

**Tried**
- Nothing — fixed on first attempt.

**Fix**
- `PruneFolderAsync(account, folder, presentUids, complete)`: after a fresh server listing, delete the folder's cached rows that weren't listed. A partial listing (newest N) only judges UIDs from its lowest one up; a complete one judges all. FTS rows follow via the existing delete trigger.
- Called after opening a folder (complete when fewer than the 200 asked for came back) and after every Inbox poll (partial).
- `RemoveAsync` drops the row at once when the user moves, deletes, archives or marks spam/not spam; Empty folder clears the folder's rows.
- Tests: `MessageCachePruneTests` (5) on a temp database.

**Files changed**
- `src/GreatEmailApp.Core/Search/SqliteMessageCache.cs` (Rev 4)
- `src/GreatEmailApp.Core/Search/IMessageCache.cs` (Rev 3)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 19)
- `src/GreatEmailApp/App.xaml.cs` (Rev 17)

**Rulebook**
- None.

**Session:** 2026-12-03
**Commit:** 1f59718

---

## FIX-2026-12-03-001 — Rules and the spam filter raced on every new message (P2-1e)

**Area:** `Rules/RulesEngine.cs` · `Rules/IRulesEngine.cs` · `Spam/SpamFilterEngine.cs` · `App.xaml.cs`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Both engines subscribed to `NewMailPoller.MessagesPolled` and acted at once on separate IMAP connections. Whichever moved a message first won: the spam filter could move a message into All Spam/TGEA before a rule filed it (or deleted it permanently), and could move mail a rule had just flagged as Priority.

**Replicate**
1. A rule files mail from a sender into a folder.
2. That sender's next unread message also scores as spam → which folder it lands in depends on timing.

**Root cause**
- No ordering between the two subscribers.

**Tried**
- Nothing — fixed on first attempt.

**Fix**
- `RulesEngine` raises `PollProcessed` after it has run on a poll, carrying only the polled messages no rule matched (`RuleApplyResult.HandledIds`: matched and acted on, or already filed where the rule puts them). Raised with every message when rules can't run (no password, error).
- `SpamFilterEngine` takes an optional `IRulesEngine`; given one it listens to `PollProcessed` instead of the poller. `App` passes it. A message any rule matched — move, delete, flag, mark read — is the rule's, never the spam filter's.
- Tests: `RulesThenSpamTests` (5). Breaking the hand-off on purpose fails 3 of them.

**Files changed**
- `src/GreatEmailApp.Core/Rules/RulesEngine.cs` (Rev 7)
- `src/GreatEmailApp.Core/Rules/IRulesEngine.cs` (Rev 5)
- `src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs` (Rev 9)
- `src/GreatEmailApp/App.xaml.cs` (Rev 16)

**Rulebook**
- None.

**Session:** 2026-12-03
**Commit:** c7f6f7e

---

## FIX-2026-12-02-004 — Rule "From contains" with a comma list never matched (rule 7 "Folder: Vendor ads")

**Area:** `Rules/RulesEngine.cs` · `MatchOne`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Rule 7 "Folder: Vendor ads" ("From contains" with 21 addresses separated by commas) had never moved a message. iolo, Newegg, EaseUS and Priceline ads stayed in the Inbox; Mobile Sentrix, M360, Bambu and others fell through to later rules.

**Replicate**
1. Make a rule: From contains `a@x.com, b@y.com`.
2. Mail from a@x.com arrives → not matched.

**Root cause**
- "Contains" splits on whitespace and requires every token, so a list required all 21 addresses in one sender. Only "From ends with" knew about comma lists.

**Tried**
- Nothing — fixed on first attempt.

**Fix**
- "Contains" now splits on commas, semicolons and newlines first and matches if any entry matches. Each entry keeps the old behaviour (all words, "quoted phrases"). A value with no separators behaves exactly as before. Rule 7 is the only "contains" rule with commas.
- Verified read-only on 7,809 live messages: rule 7 now matches marketing@mobilesentrix.com, m360soft, minitool, xtool, creality, bambulab, etechparts. Because rule 7 is above those vendors' own rules and stops on match, their marketing mail now goes to Vendor Ads.

**Files changed**
- `src/GreatEmailApp.Core/Rules/RulesEngine.cs` (Rev 5)

**Rulebook**
- None. Older clients still see the list as one value and skip rule 7, same as before.

**Session:** 2026-12-02
**Commit:** 68e0d9c

---

## FIX-2026-12-02-003 — New contacts never became trusted, so the learning filter moved a client thread to spam

**Area:** `Spam/SpamFilterEngine.cs` · `SpamFilterConfig` · `ComposeViewModel.SendAsync`
**Status:** ✅ Fixed
**Priority:** P1

**Symptom**
- Five replies from Petfolk (jay.phillips@, brandon.hutson@petfolk.com, "Re: Liberty and Apollo Beach sites", 2026-12-01) were moved to All Spam/TGEA by the learning filter. Their learned scores (−9 to 29) overlap the owner's spam (13–37), so the threshold can't separate them.

**Replicate**
1. Reply to a new contact after the trusted list was first built.
2. Their next reply is judged by the learning filter on wording alone.

**Root cause**
- The trusted list was built once from the newest 500 Sent messages (`TrustedBootstrapDone`) and never again. Nothing added people the owner wrote to later.

**Tried**
- Raising the learning threshold — rejected: scores of real and spam mail overlap.

**Fix**
- After each send from the app, To/Cc/Bcc are added to `TrustedSenders` (`ISpamFilterEngine.TrustRecipients`; own addresses skipped).
- Once per launch the engine rescans Sent mail newer than the new synced `TrustedSentScanThrough` (one day of overlap), so mail sent from the phone, webmail or Outlook counts too. Null watermark (first run, or an older client dropped the property) = newest 500. No save when nothing changed and the watermark moved less than 12 h.
- A trusted address also makes its whole company domain "known" to the learning filter (`IsKnownCorrespondentDomain`), so other Petfolk staff are covered.
- Verified: rescan added brandon.hutson@petfolk.com, jay.phillips@petfolk.com, nryan@federatedservice.com in the live app. The 5 Petfolk messages were moved back to INBOX by a one-off tool.

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs` (Rev 7)
- `src/GreatEmailApp.Core/Spam/ISpamFilterEngine.cs` (Rev 3)
- `src/GreatEmailApp.Core/Spam/SpamFilterConfig.cs` (Rev 7)
- `src/GreatEmailApp/ViewModels/ComposeViewModel.cs` (Rev 3)

**Rulebook**
- None. Known downside accepted by owner: replying to an unsubscribe address trusts it.

**Session:** 2026-12-02
**Commit:** 68e0d9c

---

## FIX-2026-12-02-002 — Brand-impersonation and "from yourself" phishing reached the Inbox

**Area:** `Spam/SpamFilter.cs` (Classify step 4f) · `Spam/SpamFilterEngine.cs` (`IsSelfSpoof`)
**Status:** ✅ Fixed
**Priority:** P1

**Symptom**
- In the Inbox on 2026-12-02: "DocuSign" from shutterlyperfect.net and symbiosis1.net, "SSA Document Services" from info.net, and "Digital License Center" from the owner's own jreed@fiksdit.com. Keyword score 0 and learned scores −4.7 to 6.6, so neither layer caught them. The owner says brand impersonation is the most common spam they get.

**Replicate**
1. Mail arrives with display name "DocuSign" from a non-DocuSign domain → Clean.

**Root cause**
- No layer compared the brand in the display name with the sender's domain, and nothing checked mail claiming to be from the owner's own address.

**Tried**
- First brand list flagged real co-branded card mail (PayPal Credit and Amazon Store Card from Synchrony, Amazon Business card from US Bank) and Microsoft Teams (teams.mail.microsoft). Added those issuers and the `.microsoft` TLD.

**Fix**
- Classify step 4f: a display name naming one of ~19 brands (DocuSign, SSA, USPS, IRS, Microsoft, Amazon, PayPal, Apple ID/iCloud, Netflix, Google, Intuit, McAfee, Norton, Geek Squad, FedEx, DHL, Wells Fargo, Bank of America, Coinbase) whose address isn't at that brand's domains (or a subdomain) scores +80 — spam on its own. Trusted senders still short-circuit first. Surnames that are brands (Norton, Chase, Apple) need a second word.
- `IsSelfSpoof`: mail from one of the owner's account addresses whose display name shares no word with the names on their Sent mail ("James", "Reed", learned by the Sent scan) is spam. Off until that scan has run.
- Verified read-only on 7,809 messages in every folder of all three accounts: brand check hits only spam (9 "U.S. Postal" fakes, 2 DocuSign, SSA, "Google Review" pitches, Netflix from netfIix.com, an Amazon class-action notice). Self-spoof hits only the "Digital License Center" message. After relaunch the live app moved an unread DocuSign phish to All Spam/TGEA.
- Still missed: the "PO FOR AFLA Gmbh" phish (no brand in the name).

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilter.cs` (Rev 3)
- `src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs` (Rev 7)

**Rulebook**
- None.

**Session:** 2026-12-02
**Commit:** 68e0d9c

---

## FIX-2026-12-02-001 — Two app instances ran at once (double rule moves, split marked-mail caches) — KI-1

**Area:** App startup · new `Services/SingleInstanceGuard.cs`
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Launching the app again while it was open (taskbar click, a second shortcut, or the installed release next to the dev build) started a second process on the same `%LOCALAPPDATA%\GreatEmailApp\` state dir. Both ran rules on new INBOX mail, so messages were moved twice, and each kept its own marked-mail cache. On 2026-11-21 the second copy came up signed out with no accounts.

**Replicate**
1. Start the app.
2. Start `GreatEmailApp.exe` again → a second window and process appear.

**Root cause**
- Nothing stopped a second launch.

**Tried**
- First version called `Shutdown(); return;` in `OnStartup` for the second instance. It crashed (0xE0434352): `StartupUri` still builds `MainWindow` after `OnStartup` returns, and `MainViewModel.LoadAccounts` hit the unset services (NullReferenceException).

**Fix**
- `SingleInstanceGuard`: the first process owns the named mutex `Local\GreatEmailApp.SingleInstance` for its lifetime and waits on the named event `Local\GreatEmailApp.Activate`. A later launch calls `AllowSetForegroundWindow(ASFW_ANY)`, sets the event and exits with `Environment.Exit(0)` before any service starts.
- The first instance marshals to the UI thread and calls `TrayNotifier.BringMainWindowToFront` (now internal), which un-minimises and activates the window.
- The names don't depend on the exe path, so the installed release and the Debug build block each other. They share a state dir.
- Verified: second launch exits with code 0 and leaves one process. With the window minimised, a second launch restores it and makes it the foreground window. No new .NET Runtime crash events.

**Files changed**
- `src/GreatEmailApp/Services/SingleInstanceGuard.cs` (new, Rev 1)
- `src/GreatEmailApp/App.xaml.cs` (Rev 15)
- `src/GreatEmailApp/Services/TrayNotifier.cs` (Rev 7)

**Rulebook**
- §8 KI-1 closed. With `StartupUri`, leaving from `OnStartup` needs `Environment.Exit`, not `Shutdown()`.

**Session:** 2026-12-02
**Commit:** 43352fc

---

## FIX-2026-11-27-006 — Reading-pane Forward/Reply did nothing; Forward dropped attachments; added attachments invisible

**Area:** UI / ReadingPane, ComposeWindow · Core / ImapService.SaveAttachmentsAsync (new)
**Status:** ✅ Fixed
**Priority:** P1 (a forward to Pam went out without Travis's attachments)

**Symptom**
- Forward / Reply / Reply all in the reading pane did nothing. The ribbon and right-click versions worked.
- A forwarded message arrived without the original's attachments.
- Files added with Attach never appeared in the compose window (they were still sent).

**Replicate**
1. Open a message, click Forward above the message body → nothing happens.
2. Forward from the ribbon a message with attachments → the attachment list is empty.

**Root cause**
- `ReadingPane.OpenCompose` checked the UserControl's DataContext (MainViewModel). The buttons sit in a DockPanel bound to SelectedMessage, so the check always failed. Broken since the compose commit (98da3d7).
- `PrepareForward` only quoted the body; nothing downloaded the original's attachments.
- The attachment strip's Visibility bound to the collection object, which never raises a change when items are added.

**Tried**
- Nothing. Each was found by reproducing in the app.

**Fix**
- ReadingPane reads the clicked button's DataContext.
- New `IImapService.SaveAttachmentsAsync` downloads MIME attachments (attached .eml included) to `%LOCALAPPDATA%\GreatEmailApp\forwarded\<guid>` (folders older than 30 days pruned). Forward adds them as normal removable attachments. Send stays disabled until they're in (`IsLoadingAttachments`).
- The attachment strip binds `HasAttachments`, refreshed on CollectionChanged.
- Verified: reading-pane Forward on Travis's "Re: Petfolk docs" showed all 5 attachments (3 PDFs, PNG, XLSX); discarded without sending.

**Files changed**
- `src/GreatEmailApp/Controls/ReadingPane.xaml.cs` (Rev 3)
- `src/GreatEmailApp.Core/Services/IImapService.cs`, `ImapService.cs`
- `src/GreatEmailApp/ViewModels/ComposeViewModel.cs`, `Views/ComposeWindow.xaml(.cs)`

**Rulebook**
- Buttons inside a sub-tree bound to a different DataContext must read `(sender as FrameworkElement).DataContext`, not the UserControl's.

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-27-005 — Send asked "save as draft / discard" after sending; Forward didn't focus To; empty address book

**Area:** UI / ComposeWindow, ComposeViewModel, AddressInput · data / contacts.json
**Status:** ✅ Fixed (Send close path not exercised with a real send)
**Priority:** P1 (looked like Send was broken)

**Symptom**
- Clicking Send showed only "Save this message as a draft? / discard". The forward had in fact been sent (INBOX.Sent Messages, 14:17, to preed@).
- Forward opened with the caret in the body, not To.
- No address suggestions: contacts.json was empty.

**Replicate**
1. Forward a message, add a recipient, click Send → the draft prompt appears.

**Root cause**
- After a successful send, `Sent` → `Close()` → `OnClosing`. `HasUnsavedChanges` was still true, so the close prompt ran as if unsent.
- No initial focus was set; the WebView2 editor took it.
- Contacts only auto-collect on send from this app, which had effectively never sent.

**Tried**
- Confirmed via the Sent folder that the send succeeded before changing anything.

**Fix**
- Send success clears `HasUnsavedChanges`, and the window closes through `CloseForReal` (no prompt).
- New and Forward focus the To box after render (`AddressInput.FocusBox`); Reply keeps body focus.
- Seeded the address book with 962 contacts (AutoCollected) from every To/Cc in all Sent folders: jreed@ (4,063 messages), james@fiksdit.com (113). Backup: scratchpad contacts-backup-2026-11-27.json. Synced 20:24Z.
- Verified: Forward and New open with typing landing in To; "mich" suggests Michael Dixon, Michelle Hanson, etc.

**Files changed**
- `src/GreatEmailApp/Views/ComposeWindow.xaml.cs` (Rev 3), `ViewModels/ComposeViewModel.cs` (Rev 2), `Controls/AddressInput.xaml.cs` (Rev 2)

**Rulebook**
- none. Watch: contacts.json is now ~300 KB inside the synced settings doc (Firestore's limit is 1 MB per doc).

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-27-004 — Flagged / Priority views waited 10–15 s for a full search every time

**Area:** Core / MarkedMailCache (new) · UI / MainViewModel marked views
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Every open of Flagged or Priority re-ran an IMAP search of ~150 folders before anything showed.

**Replicate**
1. Click Flagged in the sidebar: the list is empty for 10–15 s.

**Root cause**
- No memory of previous results; the search was the only source.

**Tried**
- Nothing. Built the cache on the first attempt. One test showed "Searching…" instead of the cached list. Two app instances were running at the time (the user had opened a second copy); not reproduced with a single instance.

**Fix**
- `MarkedMailCache`: per-account Flagged / Priority lists in memory plus `marked-mail.json` (local-only, bodies stripped). Views paint from it instantly, then `RefreshAsync` re-checks the server and re-renders only if something changed, keeping the open message and its body.
- Background refreshes: 20 s after startup and every 15 min (marks changed in Outlook, webmail or the other PC); 10 s after rules flag or mark new arrivals (`RulesEngine.MarksApplied`, only new UIDs or a manual run); 5 s after a marked message is moved or deleted.
- Local flag/priority toggles patch the cache at once. Edits made during a refresh (10 s margin) are replayed over its result, so an in-flight search can't undo a click.
- Verified: fresh start, Priority (9) and Flagged (17) appeared in under 1 s with "checking the server for changes…".

**Files changed**
- `src/GreatEmailApp.Core/Services/MarkedMailCache.cs` (new), `Storage/AppPaths.cs`
- `src/GreatEmailApp.Core/Rules/IRulesEngine.cs`, `RulesEngine.cs`
- `src/GreatEmailApp/App.xaml.cs`, `ViewModels/MainViewModel.cs`

**Rulebook**
- none

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-27-003 — Flag clicks slow and sometimes ignored; rule flags mixed with the user's own review flags

**Area:** UI / MainViewModel mark commands · Core / IMAP marks, RulesEngine, MailRule
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Clicking the flag reacted slowly. A second click within ~2 s (another row, or the menu) did nothing.
- Rules flagged Federated mail with the same flag the user uses for "review later", so clearing rule flags would also wipe the user's own.

**Replicate**
1. Click a row's flag, then quickly click another row's flag: the second click is dropped.

**Root cause**
- `ToggleFlagAsync` waited for a fresh IMAP connect + STORE (1–2 s) before changing the icon.
- CommunityToolkit `[RelayCommand]` async commands refuse to run again while the previous run is still in progress, so clicks during that window were silently ignored.

**Tried**
- What looked like a second bug (icon not reappearing after re-marking from the menu) was a screenshot taken before the closing menu redrew. Confirmed with a trace that the same row object was updated and the server got the change.

**Fix**
- Optimistic toggle: the icon flips immediately and reverts with a status message if the server refuses. Mark commands allow concurrent runs. Server writes are serialized through `_markGate` so they land in click order.
- New **Priority** mark: IMAP keyword `Priority` (`MailMarks`), separate from \Flagged. Rule action "Mark priority (alert)" is stored as Flag + Value "priority" (sync-compat: older clients degrade to a plain Flag). A new arrival marked by such a rule raises `PriorityMailArrived` → its own tray alert, shown even when ordinary new-mail notifications are off.
- Sidebar "Priority · all folders" view, an amber "!" on rows (click to clear), and a "Mark / Clear priority" menu item. "Unflag all" / "Clear all priority" button in the marked views, with a confirmation and one connection per account (`SetMarkBulkAsync`).
- Migration: the 4 rule Flag actions (3 Federated + Missouri DOR) switched to Mark priority; 9 November Federated messages moved from \Flagged to Priority. Older DOR flags (2014, June 2026) left alone as the user's own. Backup: scratchpad rules-backup-2026-11-27.json.
- Verified: two rows unflagged then re-flagged in quick succession, each instant; menu clear/mark checked against the server; Priority view lists 9; Clear-all confirmation, then Cancel, changed nothing. The priority tray alert was not tested live (it needs new Federated mail to arrive).

**Files changed**
- `src/GreatEmailApp.Core/Models/MailMarks.cs` (new), `Message.cs`, `MailRule.cs` (Rev 4)
- `src/GreatEmailApp.Core/Services/IImapService.cs`, `ImapService.cs`
- `src/GreatEmailApp.Core/Rules/IRulesEngine.cs`, `RulesEngine.cs` (Rev 4)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs`, `MessageViewModel.cs` (Rev 2)
- `src/GreatEmailApp/Controls/MailList.xaml(.cs)`, `Sidebar.xaml(.cs)`
- `src/GreatEmailApp/Services/TrayNotifier.cs` (Rev 6), `App.xaml.cs`
- `src/GreatEmailApp/Views/Dialogs/RuleEditorDialog.xaml.cs`, `Converters/Converters.cs`

**Rulebook**
- Per-row toggle commands that hit IMAP must be optimistic and use `AllowConcurrentExecutions = true`, or fast clicks get dropped.

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-27-002 — Sync sign-in lost after a restart; empty Flagged list gave no explanation

**Area:** Core / FirebaseAuthService · UI / MailList empty state
**Status:** ✅ Fixed (sign-in cause inferred, not reproduced)
**Priority:** P1 (losing sign-in means re-doing Google sign-in; sync stops until then)

**Symptom**
- After closing and reopening the app, the user had to sign in to Google again and unlock passwords.
- "Flagged" showed nothing.

**Replicate**
- Not reproduced: two later restarts restored the sign-in silently. The code path below causes it whenever Google can't be reached at the moment of the check.
- Flagged (reproduced): click sidebar "Flagged · all folders" right after startup. The startup folder load finishes mid-search and clears IsBusy, so the list read "No flagged messages" (previously just blank) for the 10–15 s before results arrived. A late folder load could also auto-select INBOX over the Flagged view.

**Root cause**
- `TryRestoreAsync` deleted auth.dat on ANY failed refresh, including 5xx and malformed replies. A network exception threw out of it, so startup gave up, leaving the user signed out until they signed in again.
- `GetValidIdTokenAsync` signed the user out on any failed hourly refresh.
- At the time, the status bar also showed "Could not reach the server" for another account, which points to a shaky network.

**Tried**
- Checked file times: vault.dat unchanged since 11/21; auth.dat kept. Two relaunches restored fine.

**Fix**
- Only 400/401/403, or a lookup with no user, count as a real rejection and clear the saved sign-in. Network errors, timeouts and 5xx are retried at startup (0/3/10/30/60 s) and never delete auth.dat. The hourly refresh no longer signs out on those.
- Mail list shows an explanation when empty. In the Flagged view: "No flagged messages in any folder", or which account couldn't be searched or has no saved password. On a folder's Flagged pill: "No flagged messages in this folder" plus a "Show flagged from all folders" link.
- Flagged view has its own loading flag (not IsBusy) and shows "Searching every folder for flagged messages…" until results arrive. LoadFoldersAsync no longer auto-selects INBOX while the Flagged view is open.
- Verified: relaunch restored sign-in (auth.dat rewritten); empty Inbox Flagged pill showed the text and link; the link opened 29 flagged. Clicking Flagged 4 s after launch showed "Searching…" at 2 s and 6 s, then 29 messages, staying on the Flagged view.

**Files changed**
- `src/GreatEmailApp.Core/Auth/FirebaseAuthService.cs` (Rev 2)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 17)
- `src/GreatEmailApp/Controls/MailList.xaml`

**Rulebook**
- Only a definite server rejection may delete a saved credential or token. Network or 5xx failures retry and keep it.

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-27-001 — Clicking the flag in the message list did nothing; no way to see all flagged mail

**Area:** UI / MailList · Sidebar · MainViewModel; Core / ImapService search
**Status:** ✅ Fixed
**Priority:** P2 (flagged priority mail, e.g. Federated, is the user's main triage list)

**Symptom**
- The flag icon in a list row was a plain TextBlock, so clicking it did nothing. Unflagging needed the right-click menu.
- The "Flagged" pill only filters the current folder. Rule-flagged mail is filed into many folders, so there was no single place to see it.

**Replicate**
1. Click the red flag on a flagged row: nothing happens.
2. Pick the Flagged pill in INBOX: Federated mail filed to subfolders doesn't show.

**Root cause**
- The row icon had no click handling. There was no cross-folder flagged view.

**Tried**
- Nothing. Fixed on the first attempt.

**Fix**
- The row flag is now a Button: a filled flag when flagged, an outline flag on row hover when not; one click toggles (server first, then icon).
- New sidebar "Flagged · all folders" entry: IMAP SEARCH FLAGGED in every selectable folder of every account (Trash/Junk skipped), accounts in parallel, newest first. Ribbon Refresh reloads it; picking a folder leaves it.
- SearchAccountAsync and SearchFlaggedAsync share one SearchAllFoldersAsync loop.
- Verified in the app: 29 flagged messages across folders; unflag/re-flag from the list worked.

**Files changed**
- `src/GreatEmailApp.Core/Services/IImapService.cs`, `ImapService.cs` (Rev 7)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 17)
- `src/GreatEmailApp/Controls/MailList.xaml`, `MailList.xaml.cs` (Rev 11)
- `src/GreatEmailApp/Controls/Sidebar.xaml`, `Sidebar.xaml.cs` (Rev 6)

**Rulebook**
- none

**Session:** 2026-11-27
**Commit:** _pending_

---

## FIX-2026-11-25-003 — Rules, spam settings and contacts saved while the app was closed never synced

**Area:** Core / SyncMetadata · HasUnpushedLocalChanges
**Status:** ✅ Fixed
**Priority:** P1 (changes silently stay on one PC)

**Symptom**
- Five rules added to rules.json (app closed) were still missing from the cloud after relaunch. sync-meta LastSyncedAt stayed at 2026-11-22.

**Replicate**
1. Change rules.json, spam-filter.json or contacts.json while the app is closed, or have the debounced push fail.
2. Start the app: startup pull sees the cloud UpdatedAt ≤ LastSyncedAt, so it counts as "already applied" and returns. No push.

**Root cause**
- `NewestLocalDataMtime` only checked accounts.json and settings.json (written before rules, spam and contacts sync existed). Newer files in the other synced stores never counted as unpushed.

**Tried**
- Read-only pull with the app's own sign-in: auth and Firestore were fine; the cloud just had 1 rule.

**Fix**
- Count contacts.json, rules.json, rules-deleted.json and spam-filter.json too. Verified: on relaunch the app pushed; cloud now lists all 6 rules (2026-11-25 21:35Z).

**Files changed**
- `src/GreatEmailApp.Core/Sync/SyncMetadata.cs` (Rev 3)

**Rulebook**
- A new synced store must be added to SyncMetadata's mtime list, as well as to the snapshot and the updateMask.

**Session:** 2026-11-25
**Commit:** _pending_

---

## FIX-2026-11-25-002 — Folders created in the app didn't appear in Outlook or webmail

**Area:** Core / ImapService · CreateFolderAsync, RenameFolderAsync, DeleteFolderAsync, MoveToNamedPathAsync
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- A folder made in the app showed in every copy of the app, but not in Outlook or the host's webmail.

**Replicate**
1. Right-click a folder → New subfolder.
2. Open Outlook or webmail: the folder is missing.

**Root cause**
- The folder WAS created on the server (the app lists all folders). Outlook and webmail list only SUBSCRIBED folders, and `CreateFolderAsync` never sent SUBSCRIBE. Read-only check found INBOX.All Spam.TGEA, INBOX.test and Credit Cards.Capital One on jreed@ unsubscribed.

**Tried**
- Nothing — LIST vs LSUB comparison showed it directly.

**Fix**
- Create and rename now subscribe the folder; rename and delete unsubscribe the old name. Moves into the spam destination re-subscribe it on every move, so it self-heals. Best-effort helpers that log and never fail the operation.
- One-off: subscribed the 3 folders on the server 2026-11-25. Left james@fixlogic.co INBOX.Junk unsubscribed (server folder, likely deliberate).

**Files changed**
- `src/GreatEmailApp.Core/Services/ImapService.cs` (Rev 6)

**Rulebook**
- Every IMAP folder create/rename must SUBSCRIBE, or other clients won't show it.

**Session:** 2026-11-25
**Commit:** _pending_

---

## FIX-2026-11-25-001 — Learning spam filter flagged a client's reply; would learn good mail from "All Spam" as spam

**Area:** Core / SpamFilterEngine · learning layer and training folder selection
**Status:** ✅ Fixed
**Priority:** P1 (good work mail sent to spam)

**Symptom**
- Owner saw ~100 good emails (Amazon orders, Federated Service work orders and ACH notice, FedEx) in `INBOX.All Spam` and suspected our filter.
- Separately, the learning filter scored a reply from cwalentowski@federatedservice.com ("Re: Urgent WO226682 petfolk") at 27.3, over the 16 cutoff.

**Replicate**
1. A message from a not-yet-trusted address at a company the owner corresponds with, with conversational wording ("told", "going", "just", "they").
2. Learning score > 16 → moved to All Spam/TGEA.

**Root cause**
- All Spam mail itself was NOT ours: our catches go to TGEA, marked read, within seconds. The All Spam mail was 95/108 unread, and its IMAP SAVEDATE was minutes to an hour after arrival, in batches. Another mail program's rule moved it there. The owner fixed that rule on 2026-11-25.
- Learning layer: everyday words lean spam in the owner's mail, and the sender-domain token (104 good / 1 spam) adds only about −3, so wording outweighed a well-known domain.
- Training took spam examples from every folder whose path contains "spam", including the container `All Spam`. That folder now held ~100 good messages, so a Retrain would have taught the model that Amazon and clients are spam.

**Tried**
- Read-only scoring of every All Spam message with the current filter: only 3 of 108 flagged, which proved the bulk came from elsewhere. Header check showed no server X-Spam headers; SAVEDATE vs INTERNALDATE identified client-side moves.

**Fix**
- `SpamFilterEngine.IsKnownCorrespondentDomain`: the learning layer skips senders whose domain has a trusted address, or ≥10 filed messages with good ≥ 10× spam. Never applies to own domains or shared providers (gmail, outlook, etc.). Keyword filter and blocked list still apply.
- `TrainingKind`: a spam-named folder that has subfolders (and isn't the server's \Junk) is skipped as a training source.
- Checked read-only on the live mailbox: All Spam learned flags 2 → 1 (Federated reply cleared); TGEA, Mixed, Specific Domain, Subject, Body Filter and server spam folders unchanged (0 real spam lost).

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs` (Rev 5)
- `src/GreatEmailApp.Core/Spam/SpamLearningModel.cs` (Rev 2): `DomainCounts`

**Rulebook**
- To tell who moved mail on Dovecot, compare SAVEDATE with INTERNALDATE. Delivery-time filters save at arrival; client moves save later.

**Session:** 2026-11-25
**Commit:** _pending_

---

## FIX-2026-11-21-005 — Pasting into a rule condition could crash the app

**Area:** UI / RuleEditorDialog · condition value paste handler
**Status:** ✅ Fixed
**Priority:** P1 (crash, unsaved rule lost)

**Symptom**
- The app closed while text was being pasted into a rule's condition box.

**Replicate**
1. Open a rule, click the condition value box.
2. Paste at a moment another program holds the clipboard open (clipboard managers, remote-desktop tools and automation do this briefly).

**Root cause**
- The paste handler added on 2026-11-21 (joins pasted lines with commas) called `DataObject.GetData` with no error handling. It threw `COMException 0x800401D0 CLIPBRD_E_CANT_OPEN`, which was unhandled on the UI thread and ended the process (Event Viewer: .NET Runtime, 6:00 PM).

**Tried**
- Nothing — stack trace pointed at the line; fixed on first attempt.

**Fix**
- Wrap the read in try/catch for `COMException`; on failure the normal paste runs unchanged.

**Files changed**
- `src/GreatEmailApp/Views/Dialogs/RuleEditorDialog.xaml.cs` (Rev 3)

**Rulebook**
- Any clipboard read must tolerate the clipboard being locked.

**Session:** 2026-11-21
**Commit:** _pending_

---

## FIX-2026-11-21-004 — A PC running an older version wiped every rule on the other PCs

**Area:** Core / SyncCoordinator · rules sync
**Status:** ✅ Fixed (for PCs on this version or later)
**Priority:** P0 (silent data loss — a permanent-delete spam rule vanished)

**Symptom**
- Settings → Rules showed "No rules yet". `rules.json` was `[]`, rewritten at 17:47 together with accounts.json and contacts.json (a sync pull), right after the owner opened the app on another PC.

**Replicate**
1. PC A creates a rule; it syncs to the cloud.
2. PC B (v0.12.5, never had the rule) saves any setting, or launches with local files newer than its last sync → it pushes its whole snapshot, including its empty rule list.
3. PC A pulls → rule list replaced with `[]`.

**Root cause**
- Sync is last-write-wins for the whole document, and the rules list was replaced wholesale on pull. A PC that simply hadn't received a rule yet was indistinguishable from one that deleted it.

**Tried**
- Nothing — diagnosed from file mtimes + v0.12.5's FirestoreSyncService (it does push `rules_json`); fixed on first attempt.

**Fix**
- Rules now MERGE by rule id on both pull and push (`SyncCoordinator.MergeRules`): union of both sides, newer `UpdatedAt` wins, a rule missing on one side is kept.
- Deletions are recorded (`rules-deleted.json`, synced as a new `rules_deleted_json` field that older clients don't touch) so a deleted rule stays deleted.
- Push pulls and merges first; a pull that finds local rules the cloud lacks pushes the merged list back, so the cloud self-heals after an old client overwrites it.
- Rule restored by re-creating it in the rule editor (same 36 extensions, delete permanently, all accounts).

**Known limit**
- Until every PC runs this version, a v0.12.5 PC can still upload an empty list. Newer PCs restore it on their next pull. A rule deleted ON a v0.12.5 PC won't stay deleted. Fix: update the other PCs (cut a release).

**Files changed**
- `src/GreatEmailApp.Core/Sync/SyncCoordinator.cs` (Rev 8), `SyncSnapshot.cs` (Rev 3), `FirestoreSyncService.cs` (Rev 4)
- `src/GreatEmailApp.Core/Services/IRulesStore.cs`, `JsonRulesStore.cs` (Rev 2)
- `src/GreatEmailApp.Core/Storage/AppPaths.cs` (Rev 7)

**Rulebook**
- Same family as FIX-2026-04-30-002: "absent on the other side" must never be read as "deleted". Lists of user-created items need per-item merge, not whole-list replacement.

**Session:** 2026-11-21
**Commit:** _pending_

---

## FIX-2026-11-21-003 — Spam filter's trusted-senders list stayed empty forever

**Area:** Core / SpamFilterEngine · trusted-from-Sent bootstrap
**Status:** ✅ Fixed
**Priority:** P1 (no protection against false positives for anyone the owner has emailed)

**Symptom**
- Settings → Spam → trusted senders: 0 entries, yet `spam-filter.json` had `TrustedBootstrapDone: true`. The owner has 4,000+ sent messages.

**Replicate**
1. New PC: sign in, accounts sync down, passwords not yet restored (vault still locked).
2. App starts → bootstrap runs → every account has no credentials → nothing scanned.
3. List saved empty, `TrustedBootstrapDone = true`; never runs again. The empty list then syncs to every PC.

**Root cause**
- `BootstrapTrustedSendersAsync` `continue`d past accounts with no password / failed IMAP calls, then unconditionally set `TrustedBootstrapDone = true` ("save even if added=0"). It only ran once, at `Start()`, which on a new PC is always before the vault unlock.
- Secondary: it saved the config object it loaded at the start of a multi-second scan (would clobber concurrent edits), and it trusted the user's own addresses (spoofed self-sent phishing would bypass the filter).

**Tried**
- Nothing — diagnosed from the config file + code; fixed on first attempt.

**Fix**
- Done is set only when every account was actually scanned; partial results are still merged and saved.
- Retries on every poll until complete (Interlocked guard; accounts already scanned this session are skipped).
- `NeedsBootstrap`: "done but empty" counts as not done → existing broken installs self-heal.
- Re-loads config right before save and unions into it.
- Excludes the user's own account addresses.
- Verified: list went 0 → 139 within 10s of launch; own addresses absent; synced.

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs` (Rev 2 → 3)

**Rulebook**
- §2 Surgical Change Rule — bootstrap method + trigger only; classifier untouched.
- Same family as FIX-2026-04-30-002: first-run code on a new PC must not treat "nothing available yet" as a final answer.

**Session:** 2026-11-21
**Commit:** _pending_

---


## FIX-2026-11-21-002 — New PC: accounts showed no folders/mail with no hint that passwords were missing

**Area:** Sidebar / MainViewModel.LoadFoldersAsync · AccountViewModel status · StatusBar
**Status:** ✅ Fixed
**Priority:** P1 (fresh PC looked broken — empty sidebar, grey dots, status bar claiming "Connected")

**Symptom**
- New PC, signed in to sync: all accounts appear in the sidebar but no folders or mail ever load. Account dots stay grey. Status bar says "Connected · All folders are up to date · Last sync 2 min ago".

**Replicate**
1. Fresh PC (no `GreatEmailApp:{accountId}` entries in Credential Manager), sign in → cloud pull restores accounts.json.
2. Sidebar shows the accounts; nothing loads; nothing says why.

**Root cause**
- Expected on a new PC until the password vault is unlocked (rulebook §7C: Settings → Sync → Unlock with passphrase restores all passwords). But three UI bugs hid the state, and the app never pointed at the vault:
  1. `LoadFoldersAsync` set `StatusMessage = "No password stored… Re-add the account."` — then `LoadAccounts` immediately overwrote it with "Loaded N account(s)". And `StatusMessage` wasn't bound anywhere in the main window anyway.
  2. `AccountViewModel.StatusBrush` was computed once in the ctor, so `Model.Status = Error` never repainted the dot (stayed grey).
  3. `StatusBar.xaml` status text + green dot were a hardcoded literal — same anti-pattern as FIX-2026-05-13-001 / FIX-2026-05-07-001.
- There was also no way to enter a password for an existing account short of removing and re-adding it.

**Tried**
- Nothing — diagnosed by reading Credential Manager (`cmdkey /list`: no `GreatEmailApp:` targets) and the load path; fixed on first attempt.

**Fix**
- `AccountViewModel`: `NeedsPassword` flag; `StatusBrush` computed on read; `SetStatus()` raises change notifications.
- `MainViewModel`: missing creds → `NeedsPassword = true` + Error status; "Loaded N" no longer overwrites the warning; `OnPasswordEntered()` reloads folders; `ConnectionBrush` (rose/amber/green/grey) for the status bar; all status writes go through `SetAccountStatus`.
- New `EnterPasswordDialog`: tests the login with `TestConnectionAsync`, then saves to Credential Manager (§7).
- `Sidebar.xaml`: "Password needed · Enter password" button under the account header — placed outside the header Border because the header's `PreviewMouseLeftButtonDown` would swallow the click.
- `StatusBar.xaml`: bound to `StatusMessage` + `ConnectionBrush` instead of the literal.
- Settings → Sync → Unlock with passphrase (vault) still works and already calls `ReloadAccounts`, which clears the flag.

**Files changed**
- `src/GreatEmailApp/ViewModels/AccountViewModel.cs` (Rev 1 → 2)
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 13 → 14)
- `src/GreatEmailApp/Views/Dialogs/EnterPasswordDialog.xaml(.cs)` (new, Rev 1)
- `src/GreatEmailApp/Controls/Sidebar.xaml` (Rev 5 → 6), `Sidebar.xaml.cs` (Rev 3 → 4)
- `src/GreatEmailApp/Controls/StatusBar.xaml` (Rev 1 → 2)

**Rulebook**
- §10 — never let visible literals advertise state not bound to a real source (third instance of this anti-pattern).
- §7 — passwords only ever go to Credential Manager.

**Session:** 2026-11-21
**Commit:** _pending_

---

## FIX-2026-11-21-001 — Account monograms showed "JC" for every account

**Area:** Core / account + sender initials
**Status:** ✅ Fixed
**Priority:** P3 (cosmetic, but wrong on every account)

**Symptom**
- Sidebar and Settings → Accounts showed "JC" for jreed@fiksdit.com, james@fiksdit.com and james@fixlogic.co.

**Replicate**
1. Add an account with no display name (display name defaults to the email address).
2. Avatar shows first letter of the local part + first letter of the TLD ("com" / "co").

**Root cause**
- `AddAccountViewModel.MakeInitials` (and an identical copy in `ImapService` for senders) split on `' ', '.', '-', '_'` but not `'@'`: "jreed@fiksdit.com" → ["jreed@fiksdit", "com"] → "JC". The bad value was then persisted in accounts.json and synced to Firestore, so it followed the user to every PC.

**Tried**
- Nothing — fixed on first attempt.

**Fix**
- New `Core/Models/Monogram.cs`: single initials helper; uses only the part before '@' for email addresses ("jreed@…" → "JR", "james@…" → "JA").
- `AddAccountViewModel` and `ImapService` delegate to it.
- `JsonAccountStore` + `FirestoreSyncService` DTO → Account mappings recompute `Initials` (derived, never user-set), so existing bad values self-heal on load and are corrected in the cloud on the next push.

**Files changed**
- `src/GreatEmailApp.Core/Models/Monogram.cs` (new, Rev 1)
- `src/GreatEmailApp.Core/Services/JsonAccountStore.cs` (Rev 2 → 3)
- `src/GreatEmailApp.Core/Sync/FirestoreSyncService.cs` (Rev 2 → 3)
- `src/GreatEmailApp.Core/Services/ImapService.cs` (Rev 4 → 5)
- `src/GreatEmailApp/ViewModels/AddAccountViewModel.cs` (Rev 2 → 3)

**Rulebook**
- §2 Surgical Change Rule — one helper, call sites delegate.

**Session:** 2026-11-21
**Commit:** _pending_

---


## FIX-2026-06-12-001 — Removed built-in spam keyword reappeared on next launch

**Area:** Core / JsonSpamConfigStore + SpamFilterConfig · default-keyword merge
**Status:** ✅ Fixed
**Priority:** P2 (spam keyword editor couldn't permanently remove a default)

**Symptom**
- Settings → Spam → remove a built-in keyword (e.g. "ebitda"), click Done. It's gone from the list. Reopen Settings (or wait for the next poll) and the keyword is back.

**Replicate**
1. Settings → Spam, remove any keyword that ships as a default.
2. Close and reopen the dialog → the keyword has returned.

**Root cause**
- `JsonSpamConfigStore.Load` merges every `SpamFilterConfig.BuiltInKeywords` entry missing from the user's file, so a shipped keyword expansion reaches existing installs. But the merge had no notion of an *intentional* removal — a deleted default was simply "missing," so it got re-added on the very next load. This was a documented Phase-1 limitation (the store's own header earmarked a "RemovedDefaults" list for Phase 2); the spam-keyword editor (T3, this sprint) made it user-reachable, so it had to be closed.

**Tried**
- Nothing — the limitation was already diagnosed and documented in the store's header comment. Implemented the earmarked fix directly.

**Fix**
- `SpamFilterConfig`: added `RemovedDefaults` (List<string>) — built-ins the user explicitly removed.
- `JsonSpamConfigStore.Load`: the default-merge now skips any built-in present in `RemovedDefaults`, so removals stick.
- `SettingsViewModel.SaveSpamConfig`: recomputes `RemovedDefaults` = built-ins not currently in the keyword list on every save, so removing re-adds to the set and re-adding (or "Restore default keywords") clears it.
- Rides the existing `spam_json` Firestore sync, so removals propagate across PCs.

**Files changed**
- `src/GreatEmailApp.Core/Spam/SpamFilterConfig.cs` (Rev 4 → 5)
- `src/GreatEmailApp.Core/Services/JsonSpamConfigStore.cs` (Rev 2 → 3)
- `src/GreatEmailApp/ViewModels/SettingsViewModel.cs` (Rev 6)

**Rulebook**
- §2 Surgical Change Rule — merge logic + one VM method; classifier untouched.
- Completes the Phase-2 follow-up the Phase-1 store header explicitly deferred.

**Session:** 2026-06-12
**Commit:** _pending_

---

## FIX-2026-05-15-001 — New-mail notification toggle silently disabled the entire polling subsystem

**Area:** Notifications / NewMailPoller + TrayNotifier · poll cycle gating
**Status:** ✅ Fixed in v0.12.5
**Priority:** P1 (turning off one checkbox bricked search index, spam filter, rules, and auto-refresh)

**Symptom**
- Settings → Notifications → "New-mail notifications" off → balloons stop (expected) **and** the search indexer, spam filter, rules engine, and mail-list auto-refresh all go dormant (not expected). The only visible symptom was "no balloons"; the actual blast radius was the whole background subsystem.

**Replicate**
1. Turn off new-mail notifications in Settings.
2. Receive new mail. No cache update, no spam routing, no rules, no auto-refresh — nothing fires until the toggle is turned back on.

**Root cause**
- `NewMailPoller.PollOnceAsync` had an early return gated on `App.Settings.EnableNewMailNotifications`. With it false, the poll bailed before raising `MessagesPolled` / `NewMailDetected`, so every downstream subscriber (cache writer, `RulesEngine`, `SpamFilterEngine`, `MainViewModel` auto-refresh) was starved of events. The toggle was wired to the wrong layer — it gated the *poll*, not the *balloon*.
- Side effect: the Phase-1 spam filter built earlier the same session had genuinely never run on incoming mail, because the poller bailed before `SpamFilterEngine`'s `MessagesPolled` handler could fire.

**Tried**
- Nothing — diagnosed on first read of `PollOnceAsync`. The early-return-on-a-notification-flag was the obvious mismatch against the design intent "app open implies polling on."

**Fix**
- `NewMailPoller`: dropped the early return. Polling now always runs while the app is open; subscribers get events on every cycle.
- `TrayNotifier.OnNewMail`: now gates on `App.Settings.EnableNewMailNotifications` before buffering the event, so balloon behavior is unchanged from the user's perspective — the gate just moved to the correct (balloon-only) layer.

**Files changed**
- `src/GreatEmailApp.Core/Notifications/NewMailPoller.cs` — removed poll-gating early return.
- `src/GreatEmailApp/Services/TrayNotifier.cs` — gate balloon on the notification setting.

**Rulebook**
- §2 Surgical Change Rule — only the two responsible files touched; subscriber wiring left alone.
- Decision-log candidate: "A user-facing toggle must gate the narrowest behavior it names. A 'notifications' switch controls notifications, never the data pipeline they observe."

**Session:** 2026-05-15
**Commit:** 70e024f

---

## FIX-2026-05-15-002 — Mail list briefly showed weeks-old ("May 6") mail because the cache sorted display strings, not dates

**Area:** Search / SqliteMessageCache · envelope sort order
**Status:** ✅ Fixed in v0.12.5
**Priority:** P1 (wrong mail on top every time a folder repaints from cache)

**Symptom**
- Reopen the Inbox and, for a flash, weeks-old messages (e.g. dated "May 6") sit above today's mail before the live IMAP fetch corrects it. The cache-paint's top 25 reliably returned Tuesday-dated mail ahead of today's.

**Replicate**
1. Open a folder (paints from cache instantly).
2. Watch the first ~25 rows before the IMAP round-trip completes — order is non-chronological.

**Root cause**
- `SqliteMessageCache` stored `sent_at` as the human-display `FullTime` string (`"Wed, May 13, 2026, 3:22 PM"`), then `SELECT ... ORDER BY sent_at DESC` sorted **lexicographically**. The day-of-week prefix dominated: "Wed" > "Tue" > "Thu" > … — completely independent of the actual date.

**Tried**
- Nothing — diagnosed on first read. The `ORDER BY sent_at DESC` over a column holding `"Wed, May 13…"` strings was self-evidently a lexicographic-vs-chronological bug.

**Fix**
- Added `Message.SentAt` (`DateTimeOffset?`) sourced from MailKit's envelope `Date`.
- `UpsertEnvelopesAsync` now writes ISO 8601 UTC to `sent_at`; `GetEnvelopesAsync` reads it back, repopulates `SentAt` + display strings, and filters its `SELECT` to ISO rows only (`WHERE sent_at LIKE '____-__-__T%'`) so legacy display-format rows are skipped until the next poll rewrites them. **No migration needed — the cache self-heals** on the next poll.

**Files changed**
- `src/GreatEmailApp.Core/Models/Message.cs` — `SentAt` property.
- `src/GreatEmailApp.Core/Search/SqliteMessageCache.cs` — ISO write/read + ISO-only SELECT filter.
- `src/GreatEmailApp.Core/Services/ImapService.cs` — populate `SentAt` from envelope `Date`.

**Rulebook**
- §2 Surgical Change Rule — cache + model only; UI untouched.
- §14 — any ordered list query must sort on a sortable key, never a localized display string.

**Session:** 2026-05-15
**Commit:** 0e81369

---

## FIX-2026-05-15-003 — Mail list didn't reset to the top when switching folders

**Area:** Controls / MailList · ScrollViewer offset on folder change
**Status:** ✅ Fixed in v0.12.5
**Priority:** P2 (navigation annoyance)

**Symptom**
- Click a folder and the list keeps the scroll position from the folder you just left, instead of showing the newest message at the top.

**Replicate**
1. Scroll halfway down folder A.
2. Click folder B → list opens mid-scroll rather than at the top.

**Root cause**
- The `ScrollViewer` wrapping the mail-list `ItemsControl` had no signal to reset its vertical offset when the `Messages` collection was rebuilt via Clear + Add. WPF preserved the prior offset across the rebuild.

**Tried**
- Nothing — diagnosed alongside FIX-2026-05-15-002 (same commit); the missing scroll-reset on collection rebuild was clear from the control wiring.

**Fix**
- `MainViewModel` raises `FolderLoaded` after `SelectFolderAsync` finishes its live IMAP fetch. `MailList.xaml.cs` subscribes via `DataContextChanged` and calls `MessageScroll.ScrollToTop()` on the named `ScrollViewer`.
- Deliberately **not** raised from `RefreshCurrentFolderAsync` (auto-refresh on poll) — preserving the user's scroll position is correct there; a background poll shouldn't yank them away from what they're reading.

**Files changed**
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` — `FolderLoaded` event after folder fetch.
- `src/GreatEmailApp/Controls/MailList.xaml` + `MailList.xaml.cs` — named `ScrollViewer` + `ScrollToTop()` on `FolderLoaded`.

**Rulebook**
- §2 Surgical Change Rule — scoped to folder-switch path; refresh path intentionally excluded.

**Session:** 2026-05-15
**Commit:** 0e81369

---

## FIX-2026-05-15-004 — Reading pane went blank on the selected message after a background auto-refresh

**Area:** ViewModels / MainViewModel + Controls / MessageBodyView · body preservation across refresh
**Status:** ✅ Fixed in v0.12.5
**Priority:** P1 (current message blanks out while reading)

**Symptom**
- While reading a message, the 5-minute poll fires the new auto-refresh and the reading pane for the currently-selected message goes blank.

**Replicate**
1. Open and read a message.
2. Wait for (or trigger) a background poll that refreshes the visible folder.
3. The body pane blanks even though the same message is still selected.

**Root cause**
- `RefreshCurrentFolderAsync` calls `Messages.Clear()` and rebuilds every VM from fresh IMAP envelopes. Envelopes carry headers/preview but **not** `BodyHtml`/`BodyPlain` (those are fetched separately by `SelectMessageAsync`). The reading pane then bound to a brand-new VM with an empty body.

**Tried**
- Nothing — diagnosed on first read. The Clear-and-rebuild in the refresh path dropping the separately-fetched body was the obvious cause; this is the auto-refresh-era sibling of FIX-2026-05-12-001.

**Fix**
- Snapshot `SelectedMessage`'s `BodyHtml` + `BodyPlain` before the clear; copy them onto the new VM during selection-restore; fire `OnBodyLoaded` so `MessageBodyView`'s `PropertyChanged` subscription (FIX-2026-05-12-001) re-renders. The displayed message stays visible across refreshes.

**Files changed**
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` — body snapshot + restore in `RefreshCurrentFolderAsync`.

**Rulebook**
- §2 Surgical Change Rule — refresh path only.
- §10 — when a collection rebuild discards async-fetched state, carry that state forward explicitly; don't assume the new VM has it.

**Session:** 2026-05-15
**Commit:** e3ca017

---

## FIX-2026-05-15-005 — "Auto Send/Receive" said "0 = manual only" but the poller silently clamped 0 to 1 minute

**Area:** Settings / SettingsViewModel + SettingsDialog · sync-interval honesty
**Status:** ✅ Fixed in v0.12.5
**Priority:** P2 (UI promised an off-switch that doesn't exist)

**Symptom**
- Settings → Send/Receive row read "0 = manual only", but entering 0 still polled every minute. `NewMailPoller` force-clamps via `Math.Max(1, SyncIntervalMinutes)`, so 0 was identical to 1.

**Replicate**
1. Set the Auto Send/Receive interval to 0 expecting manual-only.
2. Observe the app keeps polling once a minute.

**Root cause**
- The poller's `Math.Max(1, …)` clamp was correct defensive code, but the Settings description advertised a manual-only mode that was never implemented, and 0 was being persisted (and synced to Firestore) even though it could never take effect.

**Tried**
- Nothing — the mismatch between the description literal and the poller's clamp was a direct read. Owner chose "make the description honest" over "build a real manual-only mode" (the latter left as a separate future change: drop the clamp in `Reschedule` and gate `Start()` on non-zero).

**Fix**
- Description now reads "Check for new mail at this interval. Minimum 1 minute."
- `SettingsViewModel.OnSyncIntervalMinutesChanged` clamps to `>= 1` before writing to `AppSettings`, so the persisted (and synced) value matches what the poller actually runs.

**Files changed**
- `src/GreatEmailApp/ViewModels/SettingsViewModel.cs` — clamp on change.
- `src/GreatEmailApp/Views/Dialogs/SettingsDialog.xaml` — honest description text.

**Rulebook**
- §2 Surgical Change Rule — no behavior change to the poller; only the VM clamp + label.
- Sibling of the spirit behind FIX-2026-05-13-001: never let a visible literal advertise behavior the code doesn't deliver.

**Session:** 2026-05-15
**Commit:** e2d5579

---

## FIX-2026-05-15-006 — Search-box placeholder stayed visible after clicking in, hiding only on first keystroke

**Area:** Controls / TitleBar + MailList · search placeholder focus behavior
**Status:** ✅ Fixed in v0.12.5
**Priority:** P3 (polish; no focus cue against the dark background)

**Symptom**
- Click into the title-bar search box (or the mail-list one) and the placeholder text stays put, only disappearing on the first keystroke. With no clear cursor cue against the dark background, the user can't tell whether the box has focus.

**Replicate**
1. Click into a search box without typing.
2. Placeholder remains; no obvious focus indication.

**Root cause**
- Placeholder visibility was driven by imperative `TextChanged` handlers that only flipped on text content, never on focus.

**Tried**
- Nothing — straightforward: the placeholder needed to react to focus, not just text.

**Fix**
- Both placeholders are now driven by a `MultiDataTrigger` on the parent `TextBlock`'s `Style`: visible only when `Text == ""` **AND** the `TextBox` is not keyboard-focused. Clicking in immediately collapses the placeholder; clicking out with no text restores it. The prior imperative `TextChanged` handlers were removed.

**Files changed**
- `src/GreatEmailApp/Controls/TitleBar.xaml` + `TitleBar.xaml.cs` — `MultiDataTrigger` style; `SearchBox_TextChanged` no longer sets Visibility.
- `src/GreatEmailApp/Controls/MailList.xaml` + `MailList.xaml.cs` — same treatment; `ListSearchBox_TextChanged` handler removed.

**Rulebook**
- §2 Surgical Change Rule — declarative trigger replaces imperative handlers; no other behavior touched.
- §10 — prefer declarative XAML triggers for visual state that depends on focus/content.

**Session:** 2026-05-15
**Commit:** 99bfaab

---

## FIX-2026-05-13-001 — Title-bar "Sync on" chip lied about sync state before sign-in

**Area:** Controls / TitleBar · sync status chip
**Status:** ✅ Fixed
**Priority:** P2 (misleading UI; sync mechanics already worked)

**Symptom**
- Fresh install on a new PC, app launched from desktop shortcut: title-bar chip showed a green dot + "Sync on" before the user had signed into Firebase. Implied that settings/accounts/rules were syncing when nothing was — the user reasonably read it as "sync is not live yet" since sign-in hadn't happened.

**Replicate**
1. Fresh install (no `auth.dat`), launch app.
2. Look at the top-right title bar — green chip says "Sync on" with no qualifier.
3. There is no IMAP account or Firebase session yet.

**Root cause**
- [TitleBar.xaml:159](src/GreatEmailApp/Controls/TitleBar.xaml:159) had a hardcoded `<TextBlock Text="Sync on" />` and a green `<Ellipse Fill="{DynamicResource GreenBrush}" />` — pure visual decoration with no binding to auth or sync state.
- Spiritual sibling of FIX-2026-05-07-001 (avatar pretended a user was signed in when they weren't). That fix repaired the avatar code-behind but missed the visible chip literal in the title-bar XAML.

**Tried**
- Nothing — diagnosed on first read. Grep for `"Sync.{0,5}[Oo]n"` immediately surfaced the hardcoded literal in TitleBar.xaml; cross-checked with SettingsViewModel/SyncCoordinator confirmed sync wiring itself was already correct.

**Fix**
- `MainViewModel`: added `SyncIndicatorVisible` / `SyncIndicatorText` / `SyncIndicatorBrush` / `SyncIndicatorTooltip` observable properties, plus `UpdateSyncIndicator(SyncEvent?)` driven by `App.Auth.SessionChanged` AND `App.SyncCoordinator.StateChanged`. Computes state from `IsSignedIn` + latest `SyncEventKind`.
- `TitleBar`: added 4 matching `SyncChip*` DPs following the existing `AccountInitial`/`AccountEmail` pattern. XAML chip's `Visibility`, `Ellipse.Fill`, `TextBlock.Text`, and `ToolTip` now bind to these DPs. Local `BoolVis` converter declared in `UserControl.Resources`.
- `MainWindow.xaml`: wired MainViewModel's `SyncIndicator*` properties into TitleBar's `SyncChip*` DPs.
- Sync mechanics (SyncCoordinator, FirestoreSyncService, push/pull paths, vault) — untouched. Pure visual binding fix.

**Behavior now:**
| Auth | Coordinator | Chip |
|------|-------------|------|
| Signed-out | — | hidden |
| Signed-in | Idle / Pushed / Applied | green · "Sync on" · "Firebase sync is live. Settings, accounts, contacts, and rules sync across PCs." |
| Signed-in | Pushing / Pulling | accent · "Syncing…" |
| Signed-in | Failed | red · "Sync error" + detail tooltip |

**Files changed**
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 6 → 7)
- `src/GreatEmailApp/Controls/TitleBar.xaml.cs` (Rev 4 → 5)
- `src/GreatEmailApp/Controls/TitleBar.xaml` (Rev 1 → 2)
- `src/GreatEmailApp/MainWindow.xaml` (Rev 2 → 3)

**Rulebook**
- §2 Surgical Change Rule — only the 4 binding-related files touched; sync pipeline left alone.
- §10 (Components & UI/UX) — reinforces: never let visible literals advertise state that isn't bound to a real source of truth. Same anti-pattern as FIX-2026-05-07-001 (avatar).

**Session:** 2026-05-13
**Commit:** _pending_

---

## FIX-2026-05-13-002 — "Look for an app in the Microsoft Store" popup after sign-in (mailto:/non-http schemes from email bodies)

**Area:** Controls / MessageBodyView + RichTextEditor · WebView2 link handoff
**Status:** ✅ Fixed
**Priority:** P1 (visible on every email with a mailto: or non-http URI)

**Symptom**
- Windows dialog: "Your PC doesn't have an app that can open this link. Try looking for a compatible app in the Microsoft Store."
- Pops up autonomously after sign-in on a fresh install. Also observed on a second PC running the app yesterday.
- No new-mail balloon visible at the same time. Disabling new-mail notifications in Settings did NOT stop the popup.

**Replicate**
1. Sign in with an account that has HTML emails containing `mailto:` / `tel:` / `webcal:` / tracking-scheme links (any typical marketing email).
2. Select a message in the reading pane, OR let one with `<meta http-equiv="refresh">` auto-fire `OnNavigationStarting`.
3. Popup appears.

**Root cause**
- [MessageBodyView.xaml.cs:225 + :237](src/GreatEmailApp/Controls/MessageBodyView.xaml.cs:225) called `Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true })` for **any** URI WebView2 hands them — no scheme validation. Email-controlled URIs with no registered Windows handler (mailto: without a default mail app, tel:, webcal:, outlook:, tracking schemes) fall back to the shell's "Look for an app in the Microsoft Store" dialog.
- [RichTextEditor.xaml.cs:78](src/GreatEmailApp/Controls/RichTextEditor.xaml.cs:78) had the same hole in the compose-window editor.
- Same bonus security issue: blindly shelling out email-controlled URIs lets a malicious sender invoke any registered scheme handler (`javascript:`, `file:`, custom schemes) via `UseShellExecute=true`.

**Tried**
- **Hypothesis A — modern toast activator (per FIX-2026-05-12-002's wording).** Added `Services/ToastAumid.cs`: `SetCurrentProcessExplicitAppUserModelID("Fiksdit.TheGreatEmailApp")` + writes a Start-menu .lnk with `PKEY_AppUserModel_ID`. Wired from `App.OnStartup`. Build clean, shortcut created at `%APPDATA%\Microsoft\Windows\Start Menu\Programs\The Great Email App.lnk`. Popup still appeared. **Hypothesis rejected** — modern toasts on H.NotifyIcon weren't the trigger.
- **Hypothesis B — Windows toast pipeline regardless of visibility.** Asked user to toggle off new-mail notifications and reproduce. Popup still appeared with notifications fully off. Toast pipeline definitively ruled out.
- Then grep for `Process.Start.*UseShellExecute` surfaced the MessageBodyView call sites; HTML email auto-refresh / mailto: handoff was the obvious match for "autonomous + no visible balloon."

**Fix**
- `MessageBodyView.xaml.cs`: extracted `OpenExternal(string? uri)` helper that whitelists `http`/`https` only. Drops other schemes silently. Both `OnNavigationStarting` and `OnNewWindowRequested` route through it.
- `RichTextEditor.xaml.cs`: inline scheme whitelist in the `NewWindowRequested` handler.
- `Services/ToastAumid.cs` and the `App.OnStartup` call are **kept** as defense-in-depth — they're correct shell hygiene for future toast click-to-open work, even though they weren't the popup's actual fix.

**Behavior change (acceptable, per owner):** `mailto:` links inside email bodies now silently no-op instead of trying to launch a system mail client. Follow-up: route mailto: into an in-app Compose window (separate task).

**Files changed**
- `src/GreatEmailApp/Controls/MessageBodyView.xaml.cs` (Rev 2 → 3) — scheme whitelist
- `src/GreatEmailApp/Controls/RichTextEditor.xaml.cs` (Rev 1 → 2) — scheme whitelist
- `src/GreatEmailApp/Services/ToastAumid.cs` (new) — AUMID + Start-menu .lnk (defense-in-depth)
- `src/GreatEmailApp/App.xaml.cs` (Rev 10 → 11) — calls `ToastAumid.EnsureRegistered()` early in OnStartup

**Rulebook**
- §2 Surgical Change Rule — diagnosis ruled out toast pipeline before code changes landed in MessageBodyView; AUMID work that did land is kept as legitimate hygiene rather than reverted.
- §5 Routes & Security — `UseShellExecute=true` on attacker-controlled URIs is now scoped to http(s) only.
- §11 Error Handling — non-http schemes drop silently; never crash on a link click.
- Spiritual update to FIX-2026-05-12-002's diagnosis: that entry blamed the toast-activation URI handler under crash conditions. With the crash gone, autonomous popups had a different (and previously unknown) cause: the MessageBodyView shell-out path.

**Session:** 2026-05-13
**Commit:** _pending_

---

## FIX-2026-05-12-002 — Tray notifier still crashed on cold start; added ForceCreate on top of FIX-2026-05-10-002

**Area:** Services / TrayNotifier · NewMailPoller balloon delivery
**Status:** ✅ Fixed
**Priority:** P1 (crashes the process on idle)

**Context**
- FIX-2026-05-10-002 wrapped `ShowNotification` in try/catch so the throw stopped killing the process. But the native tray slot was *still* never being registered — H.NotifyIcon's WPF `TaskbarIcon` defers `Shell_NotifyIcon` creation to its Loaded event, and we instantiate the icon from code with no XAML host. So toasts were being silently swallowed AND no tray icon ever appeared in the system tray.

**Symptom (still observed today, even with FIX-2026-05-10-002 deployed locally)**
- `%LOCALAPPDATA%\GreatEmailApp\crash.log` between 10:53 and 11:04 on 2026-05-12 had three identical stacks:
  ```
  System.InvalidOperationException: TrayIcon is not created.
    at H.NotifyIcon.Core.TrayIcon.EnsureCreated()
    at H.NotifyIcon.TaskbarIcon.ShowNotification(...)
    at GreatEmailApp.Services.TrayNotifier.ShowBalloon(...)
  ```
- Windows then surfaced "Look for an app in the Microsoft Store to open this link" — the .NET crash recovery path falling through to the toast-activation URI handler that has no registered protocol for this raw (non-MSIX, no AppUserModelID) EXE.

**Tried**
- Nothing — diagnosed straight from the crash.log stacks plus the H.NotifyIcon source pointer in the trace.

**Fix**
- `TrayNotifier` ctor now calls `_icon.ForceCreate()` immediately after configuring icon + menu, wrapped in try/catch with a `crash.log` append. This proactively registers the native tray slot at startup instead of waiting on a never-firing Loaded event, so subsequent `ShowNotification` calls find a created icon. The catch path keeps the constructor unkillable.
- `ShowBalloon` already had the `try / catch (InvalidOperationException) / catch (Exception)` from FIX-2026-05-10-002 — kept in place as belt-and-suspenders.

**Files changed**
- `src/GreatEmailApp/Services/TrayNotifier.cs` (Rev 3 → 4)

**Rulebook**
- §11 (Error Handling) — toast/balloon delivery is non-critical I/O; never propagate to a process-killing exception.
- §2 Surgical Change Rule — only TrayNotifier touched.

**Session:** 2026-05-12

---

## FIX-2026-05-12-001 — Reading pane stayed blank when switching emails in list view

**Area:** Controls / MessageBodyView · Reading pane body render
**Status:** ✅ Fixed
**Priority:** P1 (core reading flow)

**Symptom**
- Click a message in the middle pane → headers, avatar, subject, To: line all update — but the body area in the WebView2 stays blank (or shows the previously rendered body for a flash, then goes blank).
- Workaround discovered by users: click away to a different message and back; sometimes works on the third try. Inconsistent.

**Replicate**
1. Open Inbox, click message A. Body renders fine (first selection after launch).
2. Click message B. Headers swap to B. Body pane is blank.
3. Click message A again. Sometimes A's body comes back, sometimes blank.

**Root cause**
- `SelectMessageAsync` sets `SelectedMessage = B` first → WPF re-binds `ReadingPane`'s inner DataContext → `MessageBodyView.Message` DP changes → `OnMessageChanged` fires → `Render()` runs **synchronously** reading `B.BodyHtml`/`B.BodyPlain`, both still empty at this point → WebView2 renders the empty wrapper doc.
- THEN `_imap.FetchBodyAsync(B, …)` returns ~200 ms later → assigns the strings on the model → calls `B.OnBodyLoaded()` which fires `PropertyChanged` for `BodyHtml`, `BodyPlain`, `BodyDisplay`.
- **Nothing in `MessageBodyView` listened for those events.** Its only render trigger was the `Message` DP changed callback — and the DP value (the `MessageViewModel` reference) was unchanged.
- `MainViewModel` tried to nudge things with `OnPropertyChanged(nameof(SelectedMessage))`, but the binding's new value reference-equals the old, so WPF's DP system short-circuits and `OnMessageChanged` isn't re-invoked.

**Tried**
- Nothing — diagnosed on first read of `MessageBodyView.Render()` + `OnMessageChanged` + the body-fetch tail of `SelectMessageAsync`. The control's `Refresh()` method existed but was never called, which was the tell.

**Fix**
- `MessageBodyView` now tracks `_subscribedMessage` and subscribes to `INotifyPropertyChanged.PropertyChanged` on the bound `MessageViewModel`. When `BodyHtml`/`BodyPlain`/`BodyDisplay` fires, it re-calls `Render()`. Switching messages detaches the previous subscription first to prevent leaks.

**Files changed**
- `src/GreatEmailApp/Controls/MessageBodyView.xaml.cs` (Rev 1 → 2)

**Rulebook**
- §2 Surgical Change Rule — touched only the file with the missing wiring.
- §10 (Components & UI/UX) → reinforces: DP-only re-render is a trap when the model behind the DP mutates async. Listen to `PropertyChanged` on the model when its inner state can change after the DP is set.

**Session:** 2026-05-12

---


## FIX-2026-05-10-002 — App crashed on first launch, ran fine on second (concurrent settings write + tray race)

**Area:** SyncCoordinator + JsonSettingsStore + TrayNotifier
**Status:** ✅ Fixed in v0.11.11
**Priority:** P1 — visible to every user on every cold start

**Symptom**
- Launch app → process exits silently within seconds.
- Reopen → fine.
- Manually close → next cold launch crashes again. Loop.

**Root cause — two independent crashes both fired during startup**

1. **Concurrent settings.json writes.** `App.RestoreAndStartSyncAsync()` ran two paths back-to-back:
   - `await Auth.TryRestoreAsync()` raised `SessionChanged` → kicked off `PullOrSeedAsync` on a worker thread.
   - Then `await SyncCoordinator.StartAsync()` called `PullOrSeedAsync` *again* because auth was now signed in.
   - Both `ApplyRemote` paths reached `JsonSettingsStore.Save()` simultaneously. They share the same `settings.json.tmp` filename, so `File.WriteAllText(tmp, …)` on the second one threw `IOException: file in use`. Unhandled → process death.

2. **Tray balloon before tray was realized.** `TrayNotifier.ShowBalloon` ran from a `MailPoller.NewMailDetected` dispatch. On first launch the H.NotifyIcon `Shell_NotifyIcon` registration hadn't completed yet, so `ShowNotification` threw `InvalidOperationException: TrayIcon is not created.` Unhandled → process death.

The reason "second launch is fine": the cloud snapshot was already up-to-date by then (the partial first-run had pushed local), and the poller had no fresh mail to balloon.

**Tried**
- Nothing — diagnosed straight from `crash.log` (which had captured both stack traces from prior runs).

**Fix**
- `SyncCoordinator`: added `SemaphoreSlim _gate (1,1)`. Public `PushAsync` / `PullAsync` / `PullOrSeedAsync` acquire it and delegate to private `*CoreAsync` variants. Internal callers (e.g. `PullCore` falling back to push when local prefers) call the Core variants directly to avoid re-entrant deadlock. Disposed in Dispose.
- `JsonSettingsStore.Save`: wrapped the `.tmp + Move` in `lock (_saveLock)` for belt-and-suspenders against any other concurrent caller.
- `TrayNotifier.ShowBalloon`: wrapped `ShowNotification` in `try/catch (InvalidOperationException) / catch (Exception)`. Notifications are best-effort.

**Files changed**
- `src/GreatEmailApp.Core/Sync/SyncCoordinator.cs` — Rev 5: gate + Core split.
- `src/GreatEmailApp.Core/Services/JsonSettingsStore.cs` — Rev 3: save lock.
- `src/GreatEmailApp/Services/TrayNotifier.cs` — Rev 3: swallow tray-not-created.
- `src/GreatEmailApp/GreatEmailApp.csproj` — version 0.11.11.

**Verified**
- Cold start: alive, no crash.log written.
- Kill + relaunch cycle: both runs alive, no crash.log written.

**Rulebook**
- No new rule needed; existing §16 applies. Decision-log candidate: "Any code path that runs both at app-startup and from an event handler that startup itself raises must be safe to run concurrently — prefer a coordinator-level gate over per-callsite ordering."

---

## FIX-2026-05-10-001 — Sync silently flipped pulls into pushes; new PCs got zero accounts

**Area:** Sync / SyncCoordinator + SyncMetadata
**Status:** ✅ Fixed in v0.11.5
**Priority:** P0 — silent data divergence between PCs

**Symptom**
- New PC signed into Firebase, expecting 3 accounts to pull down from cloud. Got nothing — only the 1 account already present locally stayed. Settings → Sync → "Sync now" reported success.
- On a PC that had successfully pulled once, every subsequent pull was actually pushing the local roster to the cloud, overwriting whatever the other PC had pushed.

**Root cause**
Two compounding bugs in the FIX-2026-04-30-002 guard:

1. `SyncMetadata.HasUnpushedLocalChanges()` used `threshold.AddSeconds(-2)` for filesystem-mtime slop. That widens "has unpushed changes" instead of narrowing it — any file mtime within 2s of LastSyncedAt counted as unpushed. Wrong direction.
2. `SyncCoordinator.ApplyRemote()` set `_meta.LastSyncedAt = remote.UpdatedAt` (the snapshot's earlier server-side timestamp). But `ApplyRemote` had just written `accounts.json`, so its mtime = "now", which is later than `remote.UpdatedAt`. Combined with bug #1, this made every just-pulled device permanently look "unpushed" → next pull triggered `ShouldPreferLocalOver` → push the stale local data instead of applying remote.

User's symptom: PC A had 3 accounts, PC B had 1. Both kept pushing their own list and ignoring remote. Whichever PC last synced won the cloud doc — so PC B's recent activity had clobbered PC A's roster.

**Tried**
- Nothing — diagnosed directly from `sync-meta.json` mtime vs `accounts.json` mtime on the user's machine: file mtime `15:27:50.000`, LastSyncedAt `15:27:50.523`. With `-2s` slop, file looks newer; bug confirmed by inspection.

**Fix**
- `SyncMetadata.HasUnpushedLocalChanges`: slop direction inverted — `threshold.AddSeconds(+2)`. Only files clearly newer than baseline count as unpushed.
- `SyncCoordinator.ApplyRemote`: `_meta.LastSyncedAt = DateTimeOffset.UtcNow` after the local Save calls complete, so the new baseline is strictly later than any file we just wrote.
- FIX-2026-04-30-002's empty-cloud guard (clause 2 of `ShouldPreferLocalOver`) is unchanged — that protection was independent of the timestamp comparison and still blocks empty cloud from clobbering local.

**Files changed**
- `src/GreatEmailApp.Core/Sync/SyncMetadata.cs` — Rev 2: slop direction.
- `src/GreatEmailApp.Core/Sync/SyncCoordinator.cs` — Rev 3: ApplyRemote baseline timestamp.
- `src/GreatEmailApp/GreatEmailApp.csproj` — version 0.11.5.

**Recovery for the user**
1. Install 0.11.5 on **both** PCs (built-in updater, or copy install dir).
2. On the PC that has the 3 accounts: Settings → Sync → Sync now (push).
3. On the other PC: Settings → Sync → Sync now (pull). Roster appears.

**Rulebook**
- No new rule needed; existing §16 applies. Decision-log entry in roadmap may want a one-liner that timestamp slop in sync guards must always be in the conservative direction (treat near-equal as in-sync).

---

## FIX-2026-05-07-001 — Avatar pretended a user was signed in when they weren't

**Area:** TitleBar / Avatar button
**Status:** ✅ Fixed
**Priority:** P2

**Symptom**
- Top-right avatar always showed "JR" with a tooltip of `coolman0804@outlook.com`, regardless of whether anyone was actually signed into Firebase. Clicking it showed a `MessageBox` reading "Signed in: coolman0804@outlook.com / Sync: on".
- Misleading: implied an active account where none existed. Worse, the only path to actually sign in was buried in Settings → Sync — the avatar gave no hint of that.

**Replicate**
1. Fresh install (no `auth.dat`), launch app.
2. Hover top-right avatar → tooltip "coolman0804@outlook.com".
3. Click avatar → popup claims you're signed in.

**Root cause**
- `MainViewModel.AccountInitial` and `AccountEmail` were hardcoded literals (`"JR"`, `"coolman0804@outlook.com"`) — leftover sample-data from Phase 1 that never got reconnected to the real `IAuthService` when Phase 4 auth landed.
- `TitleBar.AvatarButton_Click` showed a placeholder `MessageBox` with no signed-out branch.

**Tried**
- Nothing — fixed on first attempt. Root cause was visible in a 3-line grep for `coolman` in the source tree.

**Fix**
- `MainViewModel.AccountInitial` / `AccountEmail` / `IsSignedIn` now derive from `App.Auth.Current`. Signed-out → initial `?`, tooltip `"Sign in"`.
- Subscribed to `App.Auth.SessionChanged` in the VM ctor so the avatar repaints on sign-in / sign-out / silent restore (dispatched onto the UI thread).
- `TitleBar.AvatarButton_Click` now branches on `App.Auth?.IsSignedIn`: when signed-out, opens `SettingsDialog` directly on the **Sync** tab via `OpenOnTab("Sync")`. When signed-in, keeps the lightweight info popup (Phase-4 placeholder line removed).

**Files changed**
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` (Rev 2 → 3)
- `src/GreatEmailApp/Controls/TitleBar.xaml.cs` (Rev 2 → 3)

**Rulebook**
- §2 Surgical Change Rule — touched only the two responsible files, no XAML or auth-service changes.
- Spiritual sibling of FIX-2026-04-30-002: same "fake data masquerading as real" anti-pattern, different surface (avatar instead of message list).

**Session:** 2026-05-07
**Commit:** _pending_

---

## FIX-2026-04-30-002 — Auto-sync wiped local accounts on first 0.4.0 launch

**Symptom**
- After installing 0.4.0 (which added auto-pull on startup), user's `accounts.json` was rewritten to `[]` and the sidebar fell back to sample data.
- The cloud document had been seeded with an empty accounts array on the very first sign-in (before any real account was added). Every subsequent startup pulled that stale empty snapshot and clobbered local state.

**Tried**
- Nothing — caught on first user report. Root cause was clear from `accounts.json`'s mtime matching the SyncCoordinator's pull-on-start window.

**Fix**
- New `SyncMetadata` (`%LOCALAPPDATA%\GreatEmailApp\sync-meta.json`) tracks `LastSyncedAt`. Local-only, never pushed.
- `SyncCoordinator.ShouldPreferLocalOver(remote)` returns true when:
  1. Local files were modified after `LastSyncedAt` (unpushed edits exist), OR
  2. Local has accounts but remote does not, AND remote isn't strictly newer than `LastSyncedAt`.
- When that fires, the coordinator **pushes local instead of applying remote**.
- Removed sample-data fallback from `MainViewModel.LoadAccounts` so an empty roster is just an empty UI ("No accounts yet — click Add account") instead of fake data masquerading as real.

**Files changed**
- `src/GreatEmailApp.Core/Storage/AppPaths.cs` — `SyncMetaJson` path.
- `src/GreatEmailApp.Core/Sync/SyncMetadata.cs` — new.
- `src/GreatEmailApp.Core/Sync/SyncCoordinator.cs` — wires metadata into Push + Pull + PullOrSeed; `ShouldPreferLocalOver` decision; updates `_meta.LastSyncedAt` on every push and apply-pull.
- `src/GreatEmailApp/ViewModels/MainViewModel.cs` — empty-state replaces SampleData fallback; dead `LoadSampleMessages` removed.
- `src/GreatEmailApp.Core/Sample/SampleData.cs` — deleted.

**Rulebook**
- Existing decision log entry "Last-write-wins for settings sync conflicts" still holds. The fix layers a "did we already see that write?" check on top: a remote with a timestamp older than our last sync is treated as stale relative to subsequent local edits.

---

## FIX-2026-04-30-001 — White-window on launch (WPF hardware rendering broken)

**Symptom**
- App launches and reaches `MainWindow.ContentRendered` cleanly, no exceptions.
- Window chrome + entire client area paint as **pure white**. Mouse cursor changes to a pointer over interactive zones (so the visual tree is hit-testing correctly), but nothing draws.
- Reproduced on a fresh Win11 box. Same code on the user's other PC renders correctly.

**Tried**
- Cleaned `bin/`, `obj/`, full rebuild — no change.
- Verified `Themes/Dark.xaml` loads (30 keys present in `Application.Current.Resources.MergedDictionaries[1]`).
- `TryFindResource("AppBackgroundBrush")` returns `#FF1F1F1F` — brushes are resolvable, the data is correct.
- Skipped `ThemeManager.Apply()` entirely, relying on App.xaml's parse-time merged dictionaries. Still pure white. So Apply() wasn't to blame.
- `RenderCapability.Tier >> 16` reports **Tier 2** (full hardware acceleration available) but the GPU pipeline produces a blank surface.

**Fix**
Force `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly` at the very top of `App.OnStartup`, before `base.OnStartup(e)`. WPF's software rasterizer is plenty fast for an email-client UI and removes a whole class of GPU-driver-dependent rendering bugs.

**Files changed**
- `src/GreatEmailApp/App.xaml.cs` (Rev 7) — set `ProcessRenderMode` first thing in `OnStartup`.

**Rulebook**
- New §17 (Rendering) added: "WPF process render mode is SoftwareOnly. Don't change without testing on every supported PC."
- Preflight Step 00 updated with the symptom signature so it's recognized on the next fresh-PC bringup instead of being re-debugged.
