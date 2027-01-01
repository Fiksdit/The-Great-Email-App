# Owner Requests and Preferences

**Created:** 2026-12-17

What James asked for, in James's own words, and how James likes to work. Committed, because session logs stay on one PC and Claude's memory does too. The idea comes from the fiksdit app, where a feature was asked for repeatedly over months and never written down anywhere.

---

## How James likes to work

These apply on every PC. If Claude's memory on a PC says something different, this file wins. The same list is in James's other apps; a general change should be made in all of them.

1. **Every question carries a recommendation.** Number the questions, keep them short and easy to answer by voice, so "go with your recommendations" settles them all.
2. **Commit and push each finished piece** to `main` once its checks pass. Add what still needs James to [needs-testing.md](needs-testing.md) and say so.
3. **Keep going; don't stop to ask for a go-ahead.** The only reasons to stop are in preflight Step 6.
4. **Use what James already told you.** Don't add caveats that contradict it or ask for steps a code fix could have avoided.
5. **"The screen" means the built-in Browser pane** in the Claude app, not a screenshot file. Look at what it shows now.
6. **A screenshot James mentions** is in `C:\Users\jreed\OneDrive\Pictures\Screenshots`; read the newest few.
7. **Ship test builds as real GitHub releases**, not zips to unzip by hand. Pam and Tami are testers; they update from Settings › About only when it's easy, and each one still chooses whether to install. Publish once the build and tests pass; don't hold a release back for James to test from a local zip first.
7. **Never show the "How is Claude doing this session?" survey.** It's off in this repo's `.claude/settings.json`; on each PC, preflight Step 00 also turns it off in `~/.claude/settings.json`.
8. **Do mid-task requests in the same session.** Don't offer to start a new session for something James raises while work is going on ("why would we start a new session to fix what is displaying wrong in our app?", 2026-12-04).
9. **Let the app's own filter decide what is spam.** For a spam clean-up, run the real filter and move what it flags; don't hand-pick messages ("just let the filter do its job", 2026-12-04).
10. **Close, rebuild and reopen the app yourself; never ask James to.** Start it through Windows (computer use, the Start-menu app), not from Claude's shell, which runs it in Claude's private AppData copy ("it just wastes time when I step away to find out it is not done", 2026-12-21).
11. **Icons with tooltips over words** where space is tight (2026-12-23).
12. **Rules only need to run on one PC.** IMAP shows the result everywhere; don't ask for a build just to get rules onto another PC (2026-12-21).
13. **A release doesn't need signing** to go on GitHub (2026-12-22).

Add a line when James states a new preference; change one only when James changes it.

---

## Requests (append-only)

**When James asks for something, write it here in the same turn, before doing the work:** the actual words, and where it went (roadmap ID, Decision Log, commit). Never edit or delete an entry; add a follow-up line under it. Skip one-off questions and corrections to work in progress. Earlier requests are in the roadmap and its Decision Log.

### 2027-01-01 — Gmail folders: still slow, no Mark all as read
> "so i updated my local version of the app, and it is still slow on the folders, don't know if we can do anything about those, but also i notice it doesn't show the mark all as read in the folders either yet hotmail does"

- **Went to:** FIX-2027-01-01-001, -002. Not released yet.

### 2026-12-31 — Scan the spam filter, then publish
> "alerts worked today too, so calendar seems to be working. go ahead and publish the changes after doing another scan of the spam filter and making any fixes necessary"

- **Went to:** FIX-2026-12-31-001, -002; v0.20.0 with the calendar (P2-18).

### 2026-12-30 — No personal email shown, before the app goes to more people
> "it's not important right now with just my 2 or 3 employees testing the app. But, later, if I want to share the app with more people, I would definitely not want my personal email address shared with everybody. So make sure that's changed before we publish it to more people."

- **Rule:** when he talks about sharing the app beyond the current testers, raise this first. Not before.
- **Do then:** a company address as Google's support email (roadmap P1-15), and decide what to do about the personal address on this public repo's commits.
- **Went to:** roadmap P1-15, release-process.md checklist.

### 2026-12-30 — Google Calendar in the app
> "we could build a calendar functionality into the app itself, as this is for more than just me, and this is so my workers too can sync their gmail accounts, and perhaps for a future piece I can add items to their calendars or reminders to their calendars [...] let's first see if we can even get Google Calendar in there. And then we can always expand [...] But first, let me start by adding my Gmail."

- **Order:** 1) James adds his Gmail. 2) Prove the app can read and add Google Calendar events. 3) Expand; workers' calendars later.
- **Chose (2026-12-30):** "Side panel / Today and the next 7 days beside your mail, plus adding, moving and finishing items".
- **Also (2026-12-30):** the 4:00 test alert never showed, so "Yes, add pop-ups" from the app itself on the PC.
- **Went to:** roadmap P2-18.

### 2026-12-30 — Hide spam too, then release v0.19.2
> "Hide spam too, release / Also keep spam out of the Inbox list until it's checked, then publish"

- **Went to:** FIX-2026-12-30-010, in v0.19.2 with FIX-2026-12-30-006 to -009.

### 2026-12-30 — Dragging, blank emails, mail in the Inbox before the rules
> "when it is in full screen and you want to drag it to another monitor, it won't let you drag it like other apps will." A MobileSentrix email "didn't load even after I clicked off of it and back on", and new ones weren't in the folder after a refresh. "it should be opening instantly no matter where it's at". "It should not show in the inbox if it's going to be moved to the folder [...] until it's been processed by the rule, and the rule says it's not going to be moved."

- **Went to:** FIX-2026-12-30-006 to -009, in v0.19.2.
- Microsoft To Do from Claude: on hold (James, 2026-12-30: "i don't use it regularly and we have google calendar, which is about the same"). Use Google Calendar for reminders. Don't bring it up again.

### 2026-12-30 — Release v0.19.1
> "Fix it, then release. Fix the Create rule count bug, then publish everything as v0.19.1" (picked from the choices offered)

- **Went to:** FIX-2026-12-30-005, v0.19.1.

### 2026-12-31 — Stay signed in to Gmail
> "Stay signed in. Keep one Gmail connection open, test it, then restart your test version once" (picked from the choices offered)

- **Why:** a Gmail folder opened for the first time showed nothing for 20 to 30 s (FIX-2026-12-31-004).
- **Went to:** roadmap P1-17, v0.20.1.

### 2026-12-31 — Gmail speed
> "Fix Gmail speed"

- **Went to:** FIX-2026-12-31-003, v0.20.1.

### 2026-12-30 — The three list bugs
> "Fix list bugs. Fix the three small list and search bugs; still no release" (picked from the choices offered)

- **Went to:** FIX-2026-12-30-002, -003, -004. Go out with the next release.

### 2026-12-30 — No Delete on folders like Trash
> "so certain folders should not have the option to be deleted, like trash, can we remove that option from the right click context menu?"

- **Went to:** roadmap P1-24, done 2026-12-30. Rename is hidden on the same folders.

### 2026-12-30 — Junk domain rules apply everywhere, Needs Reviewed included
> "the junk domain extensions should not end up in my needs reviewed as they are junk domain extensions and i don't want to see those emails ever at this point, so unless i remove a domain, that is exactly how it should work!"

- **Meaning:** Spam-category rules keep running on Needs Reviewed. Don't exempt that folder; a domain is spared only when James takes it off the list.
- **Went to:** no code change; `RulesEngine.SweepSpamFoldersAsync` already works this way.

### 2026-12-30 — Stop the spam filter learning from review folders
> "Fix spam learning. Stop learning Needs Reviewed and Not Spam as spam, with tests; no release" (picked from the preflight choices)

- **Went to:** FIX-2026-12-30-001. Goes out with the next release.

### 2026-12-23 — All unread / priority / flagged in one list; icons over the list
> "do we have a "master" view all unread, priority, or flagged option that shows all the messages from one account that match this status, and second can one be built in that shows all the messages from all of my accounts at once"
> "can we get icons for the ones in the list view, as the wording takes up to much room, if we can use icons and then just a tool tip when hovered over that would be great"

- **Went to:** roadmap P1-23, done 2026-12-23.
- **How the owner likes it:** icons with tooltips over words where space is tight.

### 2026-12-23 — Unread filter must show the unread email
> "it says 1 unread in this folder older than the messages listed here, and doesn't show the unread message"

- **Went to:** FIX-2026-12-23-001.

### 2026-12-23 — Publish
> "Publish it"

- **Went to:** v0.19.0, published 2026-12-23 (`94b359b`).

### 2026-12-22 — Mark as spam sometimes needs a second click
> "sometimes when i click mark as spam the message stays in the inbox or folder, and I have to click it again to get it to move"

- **Went to:** FIX-2026-12-22-004.

### 2026-12-22 — Priority filter; badge with nothing behind it
> "it appears i can show flagged messages in the message view list, but not priority messages, also, federated is showing a "1" badge yet no unread or flagged messages show when i click on the filters"

- **Went to:** FIX-2026-12-22-003.

### 2026-12-22 — Push the changes out; missed spam; Daily Reports folder (added at EOD)
> "if all of the changes are live, lets push the changes out so we can pull the updates on all the devices"

> "look through and see what spam is missed so far this morning" → "Yes, add them"

> "the report should have its own folder and rule to move the report there" → "Fix it"

- **Went to:** v0.18.0; FIX-2026-12-22-001 (26 old pitches moved to All Spam); Daily Reports rule and Fiksd IT Business › Daily Emails (59 reports filed); FIX-2026-12-22-002.

### 2026-12-21 — Samsara (added at EOD)
> "samsara itself is not an important email to me, as it was required i sign up to them for some work i performed for federated, just as an fyi"

- **Went to:** noted. Don't make Samsara mail priority.

### 2026-12-21 — Padding issues (added at EOD)
> "i am still seeing padding issues and running through the items, to see what else we can fix before rolling this out"

- **Went to:** FIX-2026-12-21-006.

### 2026-12-21 — Learn as you go: also file existing mail
> "i created a folder called business ideas, and moved 2 emails there and the suggestion worked great, only issue i see is it creates the rule, but does not offer to run the rule on existing items either in the inbox or on the whole account"

- **Went to:** P2-1h follow-up: after "Yes, always", From the Inbox / From all folders / No thanks.

### 2026-12-21 — Empty Trash takes its folders; sidebar refresh; Refresh button
> "i right clicked on trash and hit empty folder, but the two folders that were in the trash stayed there, im guessing they should go with the empty trash, if not by design, lets make it this way."

> "it emptied, but the > symbol in the view of > Trash remained making me think it didn't, so I am guessing we need the view to refresh after the folder empties, we also might want to add a "refresh" or "sync" button to the app itself, so we can manually refresh and or pull data from the accounts"

- **Went to:** FIX-2026-12-21-004, FIX-2026-12-21-005, roadmap P1-21.

### 2026-12-21 — Right-click › Create rule pop-up
> "we also might want to have a right click and create rule function on the email from the list view, it would open a pop up that states a few options, such as move this sender, move this senders domain, flag and priority options, for sender or senders domain, that should be a good start for now, any other suggestions?  go off subject lines?"

> "yes, build it with all of those" (subject lines, sender + subject, mark as read, move to Trash, folder guess, add to the existing folder rule)

- **Went to:** roadmap P2-1i, done 2026-12-21.

### 2026-12-21 — Spam folder cleanup; automatic rule building
> "do a quick scan through both the spam folder and the "all spam" folders and look for anything that might not be spam and lets move it to a folder under the all spam folder now called needs reviewed, and anything that is clearly spam can you just delete it from those folders"

> "I also want to see if we can create an automatic system for the user to create rules to move items to folders, so it might be a good time to try and build that, as that is one of the most tedious parts of email setting up all the "rules" to get everything sorted into folders."

- **Went to:** cleanup done 2026-12-21 (174 to All Spam › Needs Reviewed, 802 to Trash, all 9 spam folders emptied). Automatic rules: built, roadmap P2-1h, v0.18.0.

### 2026-12-21 — Rules mark priority, not flag; Mara and other Federated folders; spam review
> "nothing should be flagged with a rule, only marked priority, so those all still need changed, Then we need to do our normal analysis of the spam emails, as there were a few that were still getting through this morning, and set Mara as a priority flag, with the others."

> "A the code fix, but also add a folder for Mara, and move messages there as well, any federated account that we have had 5 or more messages from in the last 2 months can probably have its own folder if any of them don't already have it besides mara."

> On keeping "Flag for review" as a rule action: "never is more a right now while we set things up, but I might add the flagged rules to messages that are not priority, but I should review at some point, for example amazon and ebay orders ... or a bank statement would be another good example, but something like a past due notice would be priority"

- **Meaning:** Priority = look at it now (e.g. a past-due notice). Flagged = review at some point, not urgent (e.g. Amazon/eBay orders, bank statements). For now no rule plain-flags.
- **Went to:** the 4 flag rules (Travis Malone, Cheryl Buist, Required Action, Missouri DOR) switched to Mark priority. The 11/27 switch (FIX-2026-11-27-003) had been undone by sync because UpdatedAt wasn't bumped. Rules list gets Move up / Move down, and sync keeps a rule's position.
- Follow-up: folders made for Mara (14 emails moved) and Helpdesk / Quickbase (1,079 moved), the only two Federated senders with 5+ in 2 months and no folder. James: the catch-all is for people who send 1 or 2 emails.

### 2026-12-18 — Easier splitters; Appearance choices before Pam's design pass
> "the drag to resize the account, list and preview windows has a very narrow "grab" area ... can we make it so it has a larger space to grab"

> "give it a "cosmetic" section ... allowing the user to choose different palette's for their preferences, like other apps have, and window has, so a few basic color choices to start, as well as the light/dark, or use windows setting option. If you have any other basic cosmetic suggestions ... feel free to add them too, just keep my color design as default for now."

- **Went to:** roadmap P1-19 (splitters), P1-20 (Appearance). Pam will do design edits after this.

### 2026-12-17 — Spam folder: Outlook and iPhone (added at EOD)
> "you already know all spam filters are turned off on the host side"

> "outlook i try not to open ... we know it sends to the spam box so anything there is outlook....oh yeah, i forgot about iphone, they have filters on too ... which is why we move ours to a different folder"

> "yes jreed is installed on the iphone mail app, and not going anywhere, so we will have to live with its filter and ours for now, all outlook session are off though for now"

- **Went to:** rulebook §19 (2026-12-17, "Who moved this email?") and KI-6. No change to the phone or the host.

### 2026-12-17 — Train the spam filter (added at EOD)
> "ok, train the spam filter" → "Drive the app for me" → "Yes, move and retrain"

- **Went to:** Settings › Spam (14 blocked, 7 trusted); 35 emails refiled; filter retrained; roadmap P1-16; [needs-testing.md](needs-testing.md) row 13.

### 2026-12-16 — Review unread mail for spam mistakes; extra Sent folder (added at EOD)
> "first we need to go through all the emails that are not read, and look for spam emails that are not spam and perhaps emails marked as spam that should not be, also, for some reason we have an extra folder named sent messages in the app that is not needed"

- **Went to:** read-only scan of 937 unread emails, 5 moved with James's OK; FIX-2026-12-17-001 (`fa4bfd5`).

### 2026-12-17 — Session names and setup, from The Great Accountant
> "then I will have you go through my other apps and make changes to them to have them also use the session naming style or make them better once this one has been updated."

- **Went to:** preflight Steps -1, 1.5 and 6; refresh; EOD Steps 4.5, 5, 6 to 6.5; this file; [needs-testing.md](needs-testing.md) rows 5, 8 and 9.

### 2026-12-17 — Folder cleanup
> "check this folder real quick and see what the zip folder is ... i think it is just the files used to design the layout, and probably is not needed anymore, also check the rest of the app folder, and look for redundant or unnecessary files, but make sure you sync changes with github first"

- **Went to:** removed `Great Email App.zip` (identical copy of `docs/design/`, already listed in `.gitignore`); rest of the audit reported in chat.

### 2026-12-17 — Release DLLs signed, blocked start explained (from TAMISOFFICE)
> "Yes, both"

Answering: sign every DLL in a release, and show a message when Windows blocks one. v0.14.0 closed silently on Tami's PC because Smart App Control blocked the unsigned `GreatEmailApp.Core.dll`.

- **Went to:** `scripts/release.ps1`, `src/GreatEmailApp/App.xaml.cs`, `scripts/SIGNING.md`, preflight Step 00, fix log.
- Follow-up: fix log ID is FIX-2026-12-17-002 (001 was already taken). Also `Project/release-process.md` (sign + re-zip step) and [needs-testing.md](needs-testing.md) row 7.

### 2026-12-17 — Update the repo from Tami's PC
> "can you find this app in the github repository? you should have access, as it is not currently connected to the repository on this pc, if so you can update the app and notes there about this install"

- **Went to:** preflight Step 00 "Fast path" (Smart App Control note, setup for someone other than James); [needs-testing.md](needs-testing.md) row 6 and question 2.
- Follow-up: James answered question 2 with "Yes, TAMI". `TAMISOFFICE` → `TAMI` added to the preflight Step -1 PC table; question removed.

### 2026-12-17 — Gmail and Hotmail for Pam
> "did the functionality get built for checking hotmail and gmail accounts, as Pam is getting ready to test the app, and those are her main accounts she uses for personal mail." Then: "Yes, prep it" (setup steps for Microsoft and Google sign-in, and a release with it).

- **Went to:** [mail-signin-setup.md](../docs/mail-signin-setup.md); roadmap P3-4; [needs-testing.md](needs-testing.md) rows 5, 8 and 9.

### 2026-12-17 — No feedback survey, on every PC (from TAMISOFFICE)
> "i thought you turned off the how is claude doing question, you are annoying my life fix it now i don't ever want to see it again"

Then, asked whether to cover his other PCs too: "Yes, all PCs".

- **Went to:** `~/.claude/settings.json` on `TAMISOFFICE`; new repo `.claude/settings.json` (`CLAUDE_CODE_DISABLE_FEEDBACK_SURVEY=1`, `feedbackSurveyRate: 0`); preflight Step 00 per-PC check; preference 7 above.

### 2026-12-17 — Publish v0.15.0 instead of testing from a zip
> "yes, publishing it is still the easier alternative and it is all in testing phase, that is why it is on pams and tami's pc's, for them to test, so it only makes sense to make these changes to them easy to get and install, if not they won't update the app at all and or give me their feed back without me forcing them to."

- **Went to:** preference 7 above; v0.15.0 published on GitHub Releases.

### 2026-12-17 — Tami's first suggestions (tester, TAMISOFFICE)
> Tami: "Slow to load when you open an email, poor refresh rate, needs a delete all button, that's all for now, more later. One more, ability to shift to select all"
>
> James: "im guessing the last one is the ability to hold ctrl and shift to select multiple items like other things in windows do, the slow loading is when the email is clicked on and loading in the preview window, so maybe more caching of new items that have arrived, or items listed in the window, so that if they are clicked on they load quicker. i am sure you have ideas"

- **Went to:** roadmap P1-17 (fast preview), P1-7 (refresh / IDLE), P1-18 (Delete all), P1-12 (multi-select).

### 2026-12-04 — Obvious spam left in the Inbox (added at EOD 2026-12-17)
> "first we need to do the spam analyzer, as some very obvious spam is sitting in my inbox, which both this app and outlook apparently missed"

> "...does it even come close to matching the company norton on that email? ... most email at least contains the sending companies name in the email address, also most emails addressed to generic names such as jreed or sir, are spam, all addressed to jreed would be spam, as that is not my name..."

> "...we will keep running the spam on the inbox until i don't see any spam in it, and like you said yesterday, we will hit outlook's spam folder as well" / "just let the filter do its job, so if the filter is going to move them and not you then yes move the spam"

- **Went to:** `1ab1974` (sender-vs-address, "Hi jreed", "Dear Customer", brand billing, HTML-cleaned previews); one Inbox pass with the real filter (27 moved); roadmap P1-16. Outlook's spam folder pass: not done that day.

### 2026-12-04 — Dark mode text
> "in dark mode the page is not displaying correctly, if you look at the daily report email from today in jreed@fiksdit.com you will see the words are still black and not white." / "it displays fine in outlook, so it is our app"

- **Went to:** FIX-2026-12-04-001, `1ab1974`.

### 2026-12-04 — Drag and drop, mark read, sharing
> "we need to add in the ability to drag and drop emails from the list view to a folder"

> "...outlook has a delay option of where you have to stay 1-5 seconds or instant, we need that option eventually, but for now i need it to be instant ... and we need a way to bulk mark files as read"

> "I want to share this software with someone to have them try it, what do i need to share with them so they can install it themselves all in one go like a normal .msi file or .exe file"

- **Went to:** P1-4b; FIX-2026-12-04-002 (Mark all read, delay default 0; the delay setting already exists in Settings); sharing answered in chat (GitHub release zip + .NET 8 Desktop Runtime; a one-file installer is not built).

### 2026-12-04 — Gmail and Hotmail
> "i know gmail can't be checked by outlook anymore is there anyway we can make this app check gmail or hotmail?" → "Yes, start it" → "Yes, build it"

- **Went to:** roadmap P3-4, `8abaa72`.

### 2026-12-04 — No automatic permanent deletes for now
> "on the auto deleting side, let's turn that off for now, and have it send those to the trash instead, just to be safe about emails i am currently not getting"

- **Went to:** roadmap P2-1g, `8abaa72`; [needs-testing.md](needs-testing.md) question 2. Follow-up: James found the missing Brevo mail was an InMotion allow-list filter set to stop processing.

### 2026-12-04 — Trace slow filing; missing badge
> "Yes, add the log" (a log of what rules move, and when)

> "all of cheryls emails ... are showing as priority and unread, but there is no badge showing i have emails from her"

- **Went to:** ActivityLog (`8abaa72`); FIX-2026-12-04-003 (`4685e77`). James confirmed the badge shows.
