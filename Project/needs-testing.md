# Needs James — tests and answers

**Updated:** 2026-12-30 (EOD for the 2026-12-21 to 12-23 session on Nitro)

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
| 1 | Every PC on v0.19.2 | On each PC except Nitro: Settings › About › Check for updates › Download & install. (Nitro runs its own build of the same code) | Each shows 0.19.2. The in-app update to 0.19.1 worked on Alienware on 2026-12-30; to this version it has not been tried yet. Older than 0.14.0 drops the signature settings when it syncs | v0.19.2 | 2026-12-03 |
| 2 | Signatures | Add one in Settings › Accounts, start a new email, then reply to one | It shows in the new email, and above the quoted text in the reply | v0.14.0 | 2026-12-03 |
| 3 | Spam stats and Sent list | After a day of mail, open Settings › Spam stats, then the Sent folder | The numbers look reasonable, and Sent rows show "To:" and the recipient | v0.14.0 | 2026-12-03 |
| 4 | Changes made after v0.14.0 | On v0.15.0 or later, try: a message with dark text in dark mode, dragging a message to a folder, Mark all as read, and sending a message. (Unread counts after rules move mail: **passed 2026-12-04**, Cheryl Buist folder) | Dark text is readable, the drag moves the message, the counts match, and sent mail lands in the same Sent folder Outlook uses | FIX-2026-12-04-001, -002, -003; FIX-2026-12-17-001 | 2026-12-04 |
| 6 | Tami trying the app on her PC (`TAMISOFFICE`) | Tami runs v0.14.0 from the release zip on her Desktop with her fiksdit.com account. Ask her how it went after a few days. Smart App Control was turned off on that PC 2026-12-17 so the app could start | Her mail loads, she can send and reply, and it hasn't crashed | preflight Step 00 | 2026-12-17 |
| 7 | Next release signs every file | On your dev PC, cut the next release with the new `scripts/release.ps1` (steps in `Project/release-process.md`), then run it on a PC with Smart App Control on | `release.ps1` ends with "every .exe / .dll is validly signed" (**done 2026-12-17 for a re-signed v0.14.0, 24/24 Valid**), and the app starts with Smart App Control on (**still to do**, on a PC that still has it on) | FIX-2026-12-17-002 | 2026-12-17 |
| 9 | Gmail and Hotmail: sent mail and search | **Sign-in works** (James, 2026-12-17): Pam signed in to Hotmail and Gmail, Tami to Gmail; Google's "not verified" warning is expected. Still to check: send a test email from each, it shows **once** in Sent; a server search on Gmail lists each email once | Both | FIX-2026-12-17-003 | 2026-12-04 |
| 10 | Pam's fiksdit account showing twice | Ask Pam where she saw two: the main window's sidebar, Settings › Accounts, or the Microsoft sign-in page in the browser. Don't click Remove on either copy until we know. From v0.15.1, adding an address that's already there says "already in the app" | We know which it was; if the sidebar has two, remove the extra one together | FIX-2026-12-17-004 | 2026-12-17 |
| 11 | Emails open faster (Tami's ask) | On v0.15.2, open a folder, wait a few seconds, then click down the newest emails. Also re-open one you read earlier | They show at once instead of after a pause; the newest emails are still unread until opened | P1-17 | 2026-12-17 |
| 12 | Multi-select and Delete all (Tami's asks) | On v0.16.0, in a folder you don't mind changing: Ctrl+click three emails, then Shift+click to select a run, then Ctrl+A. Press Delete with several selected, and drag a selection onto a folder. Try **Delete all** in a junk folder | The selection highlights; Delete and drag move every selected email; Delete all asks first and moves everything to Trash; nothing hidden by the Unread filter or search is touched | P1-12, P1-18 | 2026-12-17 |
| 13 | Spam filter after the 12/17 training | After a few days of mail, look through All Spam › TGEA and the Inbox. If something is wrong, use **Not spam** or **Mark as spam** on it | No real mail in TGEA, and fewer loan pitches and cold sales emails in the Inbox. (Good mail in the plain `spam` folder was put there by the iPhone or Outlook, not this app) | P1-16 | 2026-12-17 |
| 14 | Splitters and Appearance | On v0.17.0: drag both pane dividers, close and reopen the app. Then Settings › Appearance: try each palette in Dark and Light, the Windows accent swatch (last one), Density, and Email text size; drag the zoom slider at the bottom right with an email open | The dividers are easy to grab and keep their place after a restart; palettes tint the backgrounds slightly and Default looks exactly like before; Density changes row spacing; the email grows and shrinks | P1-19, P1-20 | 2026-12-18 |
| 15 | Top search box | On v0.17.1, type a word in the search box at the top. Then click **Search the server for …** | The whole word shows; results appear (or a clear reason why not); the server search fills the list. Clearing the list's search box brings the folder back | FIX-2026-12-18-002 | 2026-12-18 |
| 16 | Priority rules and rule order | Start the app on Nitro from the Start menu (it pulls the new rules). Settings › Rules: Travis, Cheryl, Required Action and Missouri DOR say **Mark priority**; Mara and Helpdesk sit above Federated: everything else; ▲ / ▼ move a rule; Edit shows the folder in **Move to folder**. On ALNW after updating: if Mara or Helpdesk is at the bottom of the Federated group, press ▲ on it until it's above everything else | New mail from Mara files to Federated › Mara Martyniuk with the amber ! and a tray alert | FIX-2026-12-21-001, -002 | 2026-12-21 |
| 17 | Automatic rules (Learn from my folders, learn as you go) | Settings › Rules › **Learn from my folders…**: untick anything wrong, Add rules. Then in the Inbox, drag two emails from the same sender (one with no rule) into the same folder | The list makes sense (each sender → the folder you'd pick); after Add, those senders' Inbox mail moves; the second drag shows "Always file its mail there?" and Yes adds it to that folder's rule (right-click the folder › Senders filed here) | P2-1h | 2026-12-21 |
| 18 | Right-click › Create rule… | Right-click a few emails › Create rule…: try a sender move (folder guessed?), a subject rule on a Daily Report or an FSS invoice notice, and priority on a person | The folder guess is right or empty; the rule shows in Settings › Rules (subject/priority rules sit above any catch-all); "also apply" files the matching Inbox mail; the next day's email follows the rule | P2-1i | 2026-12-21 |
| 19 | Refresh and Empty Trash | Click Home › Refresh (or F5). Later, put a folder inside Trash and right-click Trash › Empty folder | Refresh ends with "Refreshed at … up to date" and new mail/folders from the phone show; the Empty warning names the folder inside Trash, and Trash's ▸ disappears as soon as it says Emptied | P1-21, FIX-2026-12-21-004, -005 | 2026-12-21 |
| 20 | All-mail lists and icons | At the top of the sidebar click Unread, then Priority, then Flagged; then the small icons under one account. Hover the icons above the email list | Each list shows the emails its count promises, each with its folder; nothing opens by itself; the tooltips name each icon. (Checked here: counts and Unread. **Not clicked through: Priority and Flagged**) | P1-23 | 2026-12-23 |
| 21 | All Spam › Needs Reviewed | Go through the 174 emails set aside on 12/21 (164 in jreed@, 10 in james@). Press **Not spam** on real ones, delete the rest | The folder is empty | spam cleanup 2026-12-21 | 2026-12-21 |
| 22 | Spam checks for cold pitches | After a few days of mail, look at the Inbox and All Spam › TGEA | Fewer loan and follower pitches in the Inbox, and no real mail in TGEA | FIX-2026-12-22-001, -002 | 2026-12-22 |
| 23 | Mark as spam on the first click | Use Mark as spam and moves as usual | The email leaves the first time. If one stays, the status bar names it; say so, and roughly when | FIX-2026-12-22-004 | 2026-12-22 |
| 24 | List and menu fixes (v0.19.1) | 1) Open Unread for all accounts, type a word in the list's search box, click **Search server for more results**. 2) Right-click an Inbox email › Create rule…, file its sender. 3) Scroll a long list. 4) Right-click Trash | 1) Results from every account, each with its folder; clearing the box brings the list back. 2) The filed emails leave the list at once. 3) The scroll handle is easy to grab. 4) No Rename or Delete | FIX-2026-12-30-002, -003, -004; P1-24 | 2026-12-30 |
| 25 | Dragging, opening emails, filed mail and spam (v0.19.2) | 1) Full screen: drag the title bar to the other monitor. 2) Click quickly through emails with pictures. 3) Keep the Mobile Sentrix folder open and ask for a sign-in code. 4) Do the same with the Inbox open, and watch it for spam | 1) The window shrinks under the pointer and follows it. 2) Each one shows right away. 3) The new email appears by itself within about a minute and opens. 4) Neither the code nor the spam shows in the Inbox | FIX-2026-12-30-006 to -010 | 2026-12-30 |

---

## Questions for James

Each one has a recommendation; "go with your recommendations" settles them all.

| # | Question | Recommendation | Since |
|---|----------|----------------|-------|
| 1 | Heartland Lenders ("LOC Status") and Delta Dental mail goes to spam. Is it real mail you want? | If you do business with them, press **Not spam** on one of each and the filter learns. Otherwise leave it | 2026-12-03 |
| 2 | Turn "Delete permanently" back on? Since 2026-12-04 those rules ("Delete junk domain extensions") and the spam-folder sweep move mail to Trash instead. The Brevo problem that prompted it was the InMotion allow-list filter, not the app | Leave it paused a little longer and empty Trash yourself now and then; say "turn permanent delete back on" when you're comfortable (roadmap P2-1g) | 2026-12-04 |
