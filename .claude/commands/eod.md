---
name: eod
description: "TRIGGER THIS SKILL at the end of any The Great Email App work session. Call it when: the user says 'EOD', 'end of day', 'wrap up', 'session summary', 'what did we do today', or 'save progress'. Generates a structured session summary, updates the rulebook and roadmap with anything new discovered, and prepares the handoff for the next session."
---

# End of Day — Session Summary Generator

## Purpose

Generate a clean session summary at the end of every work session. This file becomes the handoff document between this session and the next. Chat memory is wiped between sessions — this file is not.

The summary captures:
1. What was changed (files, DB, config)
2. What was discovered (bugs found, decisions made, patterns learned)
3. What was resolved vs what remains open
4. What the next session must do first

---

## Step 1: Review the Session Log

Read `Project/sessions/session-YYYY-MM-DD.md` for today's session.

If the log is empty or missing — reconstruct from conversation history:
- Every file created or modified (path + rev)
- Every database change (SQL run, migrations applied)
- Every bug found and fixed
- Every bug found and NOT fixed
- Every feature built
- Every decision made
- Every rulebook violation encountered

---

## Step 2: Flush Outstanding Log Entries

Before generating the summary, make sure anything that happened after the last log append is captured:

- Last fix or change made → `HH:MM  FIX/COMMIT/DECISION  <summary>`
- Any open blocker → `HH:MM  BLOCKER  <description>`

Append these to the session log first, then proceed.

---

## Step 3: Update the Rulebook

If any new patterns, lessons, or rules emerged this session:

1. Open `Project/rulebook.md`
2. Add to §19 Lessons Learned (or the appropriate section)
3. If a Known Issue was resolved → update §8 status to `✅ Fixed YYYY-MM-DD`
4. If a new Known Issue was discovered → add it to §8
5. Bump the rulebook revision number and update the date in the header

Do not add verbose prose — keep rulebook entries concise and actionable.

---

## Step 4: Update the Roadmap

If any roadmap items changed status this session:

1. Open `Project/roadmap.md`
2. Mark completed items `✅ DONE YYYY-MM-DD`
3. Mark newly started items `🔧 IN PROGRESS`
4. Add any new items discovered this session
5. Move completed items to the Shipped Log section
6. Update the roadmap date in the header

---

## Step 4.5: Update the Owner Lists

1. **`Project/needs-testing.md`**: add a row for anything built this session that only the owner can check. Remove a row only if the owner said it worked, and note that in its roadmap row. Add any question still unanswered, with a recommendation. Update the date.
2. **`Project/owner-requests.md`**: go through the conversation. Every request is there in the owner's words, with where it went. Add any new preference to "How James likes to work".

---

## Step 5: Generate the Session Summary File

**Pull first** — another PC (or session) may have pushed today, including its own summary for the same date:

```bash
git pull --rebase --autostash origin main
```

If `Project/sessions/session-summary-YYYY-MM-DD.md` already exists after the pull, another PC ran EOD today. **Never overwrite it**: add this session as a new section in the same file (`## <PC name> session`) and merge the "Next Session Must Do First" and "Blockers" lists. Otherwise create it with these sections:

```markdown
# Session Summary — YYYY-MM-DD
**Project:** The Great Email App
**Duration:** ~X hours
**Engineer:** James Reed + Claude Opus 4.7

---

## What Was Done

| # | Item | Files Changed | Status |
|---|------|--------------|--------|
| 1 | (description) | path/to/file.ts (Rev N→N+1) | ✅ Done |
| 2 | (description) | — | ✅ Done |

---

## Commits Pushed

| SHA | Message |
|-----|---------|
| xxxxxxx | commit subject |

---

## Bugs Fixed

| Fix ID | Description | Root Cause |
|--------|-------------|-----------|
| FIX-YYYY-MM-DD-001 | (description) | (root cause) |

---

## Bugs Discovered (Open)

| # | Description | Priority | Next Step |
|---|-------------|---------|-----------|
| 1 | (description) | P1/P2/P3 | (what to do) |

---

## Decisions Made

| Decision | Rationale |
|----------|-----------|
| (decision) | (why) |

---

## Rulebook Changes

- §X updated: (what changed)
- §8 Known Issues: (what was added/resolved)

---

## Roadmap Changes

- (item ID) marked ✅ DONE
- (new item) added as (P1/P2/P3)

---

## Next Session Must Do First

1. (highest priority item for next session)
2. (second priority)
3. (third priority)

---

## Blockers

| Blocker | Waiting On |
|---------|-----------|
| (description) | (person / external / decision) |
```

---

## Step 6: Commit, Sync with GitHub, Push

```bash
git add Project/sessions/session-summary-YYYY-MM-DD.md Project/rulebook.md Project/roadmap.md Project/logs/fix_log.md Project/needs-testing.md Project/owner-requests.md
git commit -m "docs(eod): session summary YYYY-MM-DD — [one-line summary of main work]"
git pull --rebase origin main      # take anything another PC pushed since Step 5
git push origin main
```

- **Pull conflict** (two PCs edited the same file): merge both sides by hand, keeping every change from each PC. Never take one side wholesale. Then `git rebase --continue` and push.
- **Push stopped by the pre-push check** (build + tests failed): fix the cause and push again. Don't use `--no-verify`.
- **Push rejected** ("fetch first" / "non-fast-forward"): another PC pushed in between. Pull with rebase again, then push again. **A rejected push is a failed EOD**, not a warning to read past.

The session log itself (`session-YYYY-MM-DD.md`) is gitignored — do not commit it.

### Synced-with-GitHub gate ⚠ MANDATORY

A clean working tree does **not** mean the work reached GitHub: a commit whose push was rejected leaves the tree clean but sits only on this PC. (It happened on the Nitro PC in The Great Accountant, 2026-12-03.) After the push:

```bash
git fetch origin
git rev-list --left-right --count origin/main...HEAD
```

It must print `0	0`. If not, pull with rebase, push, and check again.

### Clean-tree gate ⚠ MANDATORY

```bash
git status --porcelain
```

It must print nothing. For each file that's left, decide:
- **Finished + verified work** → commit and push it.
- **In progress** → commit to a named branch and push it, and put the branch name and next step in its roadmap row and in the summary's "Next Session Must Do First".
- **Unwanted** → discard it explicitly and say so. If it isn't from this session, ask the owner first.

Repeat until both gates pass. That is the definition of "EOD done."

---

## Step 6.4: Close What This Session Started

1. Stop every dev server, background command, Monitor and scheduled wakeup **this session** started, and check that none is still listed as running.
2. Leave everything else alone: other sessions' processes, and The Great Email App's own window if the owner may be using it. Say it's still open.
3. Don't start anything again after this step.

---

## Step 6.5: Mark the Session ARCH ⚠ MANDATORY

Only after both gates pass and Step 6.4 is done, change `ACT` to `ARCH` in this session's title and keep everything else (format: preflight Step -1):

`XPS 12/17 ACT · TGEA` → `XPS 12/17 ARCH · TGEA · spam checks`

- Keep the PC, date, ordinal and app exactly as they are. Add or refresh the brief with the day's main items in a few words.
- Read the current title with `mcp__ccd_session_mgmt__get_session`, change it with `mcp__ccd_session_mgmt__set_session_title`, both with `session_id: "self"` (load with ToolSearch if deferred). If the title isn't in the format, rebuild it, using the day the session **started**.
- Don't archive the session in the app (`archive_session`). That's the owner's choice; this step only changes the title.

---

## Step 7: Output to User

Tell the user:
1. What the summary file is named and where it was saved, and that GitHub matches this PC (the gate's `0	0`). If it doesn't, say so plainly: EOD is not done.
2. The 3 most important things that happened this session (bullet points)
3. The top priority for the next session
4. What's waiting for the owner: blockers, and the top of `Project/needs-testing.md`
5. The session's final title (Step 6.5)

Keep it short — the file has the detail. The verbal summary is the headline.
