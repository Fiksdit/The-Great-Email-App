# Needs James — tests and answers

**Updated:** 2026-12-17

The one list of finished work that only James can check or do, and questions only James can answer. Passing automated tests doesn't take an item off this list.

**Rules for the AI**
- **Add** a row in the same commit as anything that still needs James. Say what to do and what right looks like, in plain words.
- **Remove** a row only when James says it's done or worked, and note the result and date in the roadmap. If it failed, add a fix-log entry and leave the row here with the FIX id.
- Preflight reads this list; `/eod` updates it.

> Started 2026-12-17 from session summary 2026-12-03 and the commits after it. James may have done some of these already; ask before treating a row as open work.

---

## To test or do, in this order

| # | What | Do this | It's right if | Ref | Since |
|---|------|---------|---------------|-----|-------|
| 1 | Both PCs on v0.14.0 or later | Settings › About on each PC (v0.14.0 came out 2026-12-04) | Both show 0.14.0 or later. An older version drops the signature settings when it syncs | v0.14.0 | 2026-12-03 |
| 2 | Signatures | Add one in Settings › Accounts, start a new email, then reply to one | It shows in the new email, and above the quoted text in the reply | v0.14.0 | 2026-12-03 |
| 3 | Spam stats and Sent list | After a day of mail, open Settings › Spam stats, then the Sent folder | The numbers look reasonable, and Sent rows show "To:" and the recipient | v0.14.0 | 2026-12-03 |
| 4 | Changes made after v0.14.0 | Needs the next release or a dev build. Try: a message with dark text in dark mode, dragging a message to a folder, Mark all as read, unread counts after rules move mail, and sending a message | Dark text is readable, the drag moves the message, the counts match, and sent mail lands in the same Sent folder Outlook uses | FIX-2026-12-04-001, -002; FIX-2026-12-17-001 | 2026-12-04 |
| 5 | Register the app with Microsoft, for Hotmail sign-in | Part A of [docs/mail-signin-setup.md](../docs/mail-signin-setup.md), then send Claude the Application (client) ID | Claude puts the ID in the app and v0.15.0 can be released. **Registration DONE 2026-12-17, ID in `appsettings.json` (client ID `3a1ad304-…8719`). James has nothing left to do here; remaining: release v0.15.0 and test a Hotmail sign-in.** Note: the registration shows under App registrations → *All applications* (not *Owned*), because James's login is a guest-type account in that directory | P3-4 | 2026-12-17 |
| 6 | Tami trying the app on her PC (`TAMISOFFICE`) | Tami runs v0.14.0 from the release zip on her Desktop with her fiksdit.com account. Ask her how it went after a few days. Smart App Control was turned off on that PC 2026-12-17 so the app could start | Her mail loads, she can send and reply, and it hasn't crashed | preflight Step 00 | 2026-12-17 |
| 7 | Next release signs every file | On your dev PC, cut the next release with the new `scripts/release.ps1` (steps in `Project/release-process.md`), then run it on a PC with Smart App Control on | `release.ps1` ends with "every .exe / .dll is validly signed" (**done 2026-12-17 for a re-signed v0.14.0, 24/24 Valid**), and the app starts with Smart App Control on (**still to do**, on a PC that still has it on) | FIX-2026-12-17-002 | 2026-12-17 |
| 8 | Add Pam (and you) as Gmail test users | Part B of [docs/mail-signin-setup.md](../docs/mail-signin-setup.md) | Her address is listed under Test users in Google Cloud | P3-4 | 2026-12-17 |
| 9 | Gmail and Hotmail sign-in, before Pam tests | Update to v0.15.0 (Settings › About › Check for updates), then: Add Account › Sign in with Google, then Sign in with Microsoft, with one of your own accounts each | Each account connects without a password, shows its mail, and sends a test email to yourself. The sent email shows **once** in Sent; a server search on Gmail lists each email once | P3-4; FIX-2026-12-17-003 | 2026-12-04 | **PASSED 2026-12-17 (James, in chat): Pam signed in with Hotmail AND Gmail; Tami signed in with Gmail. Google shows its "unverified app" warning (app is in testing mode); users click through it. Accepted by James: "better than nothing even with the warning". Removing the warning = Google app verification (restricted Gmail scope, paid security assessment); not planned.** |
| 10 | Pam's fiksdit account showing twice | Ask Pam where she saw two: the main window's sidebar, Settings › Accounts, or the Microsoft sign-in page in the browser. Don't click Remove on either copy until we know. From v0.15.1, adding an address that's already there says "already in the app" | We know which it was; if the sidebar has two, remove the extra one together | FIX-2026-12-17-004 | 2026-12-17 |

---

## Questions for James

Each one has a recommendation; "go with your recommendations" settles them all.

| # | Question | Recommendation | Since |
|---|----------|----------------|-------|
| 1 | Heartland Lenders ("LOC Status") and Delta Dental mail goes to spam. Is it real mail you want? | If you do business with them, press **Not spam** on one of each and the filter learns. Otherwise leave it | 2026-12-03 |
