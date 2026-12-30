<!-- FILE: docs/mail-signin-setup.md
     Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
     Changed by: Claude Opus 5.5 on behalf of James Reed -->

# Setting up "Sign in with Microsoft / Google" (roadmap P3-4)

Hotmail, Outlook.com and Live accounts no longer accept a plain password from mail apps. Gmail
only accepts one as an "app password". The app's **Sign in with Microsoft** and **Sign in with
Google** buttons (Add Account) avoid passwords, but each provider has to know about the app first.
These are one-time steps for James. Users like Pam never see them.

| Provider | State on 2026-12-17 | What's left |
|---|---|---|
| Google (Gmail) | Uses the Google client the app already has for settings sync | Add each tester's Gmail address as a test user (Part B) |
| Microsoft (Hotmail / Outlook.com) | **DONE 2026-12-17** (Main PC session, James watching): registered in Azure as "The Great Email App" (directory `jreedfiksdit` / tenant `a907e5a2-…`), all Microsoft account types, redirect `http://localhost` (mobile & desktop), public client flows ON. Client ID `3a1ad304-a992-4df2-9258-f63b29ae8719` is in `appsettings.json`. Optional step 5 (API permissions) skipped; users consent at sign-in | Release v0.15.0 (Part C), then a real Hotmail sign-in test |

---

## Part A — Register the app with Microsoft (about 10 minutes, free)

1. Go to **https://entra.microsoft.com** (or portal.azure.com) and sign in with your Microsoft
   account. If it asks you to create a directory/tenant, the free default one is fine.
2. **Applications → App registrations → New registration.**
   - **Name:** `The Great Email App`
   - **Supported account types:** *Accounts in any organizational directory and personal Microsoft
     accounts* (the one that mentions Skype/Xbox). The app signs in through the shared `common`
     address, which needs this option; it covers Hotmail, Outlook.com, Live and work accounts.
   - **Redirect URI:** platform **Public client/native (mobile & desktop)**, value `http://localhost`
     (exactly that: no port, no slash. Microsoft ignores the port for localhost, so the app's random
     port matches).
   - Click **Register**.
3. On the app's **Overview** page copy the **Application (client) ID** (a GUID). That is the only
   value the app needs. There is no secret.
4. **Authentication** (left menu) → **Advanced settings** → **Allow public client flows: Yes** → Save.
5. Optional but tidy: **API permissions → Add a permission → APIs my organization uses →**
   search **Office 365 Exchange Online** → **Delegated permissions** → tick
   `IMAP.AccessAsUser.All` and `SMTP.Send` → Add. (Personal accounts are asked to agree to these at
   sign-in anyway; listing them just makes the consent screen match.) Don't use the *Application
   permissions* — those are for servers, not this app.
6. Give the ID to Claude, or put it in `src/GreatEmailApp/appsettings.json` yourself:
   ```json
   "MicrosoftOAuth": {
     "ClientId": "<the Application (client) ID>"
   }
   ```
   The ID is public by design (like the Google client ID already in that file), so it's fine in
   GitHub. Then build a release (Part C).

**If sign-in fails afterwards:** the browser page shows an `AADSTS…` code. `AADSTS50011` = the
redirect URI in step 2 doesn't say exactly `http://localhost` under *Mobile and desktop*.
`AADSTS50194` or "not configured for personal accounts" = wrong account type in step 2 (change it
under **Manifest** or **Authentication → Supported account types**).

---

## Part B — Let a tester use Gmail sign-in (2 minutes per person)

Google hasn't verified the app for full Gmail access (that's a paid security review), so only
people on its test-user list can sign in. Up to 100 test users are allowed.

1. **https://console.cloud.google.com** → pick the project **tgea-9a34a**.
2. **Google Auth Platform → Audience** (older menus: *APIs & Services → OAuth consent screen*).
3. Under **Test users → Add users**, enter the tester's Gmail address → Save.

What the tester will see:
- A **"Google hasn't verified this app"** page. Click **Advanced** if the link isn't showing, then
  **Go to project-750393303372 (unsafe)**. Google shows the project number, not "The Great Email
  App" (seen 2026-12-30), and names the support email as the developer.
- Then **"project-750393303372 wants additional access to your Google Account"**, listing "Read,
  compose, send, and permanently delete all your email from Gmail". Scroll down and allow it. The
  app needs this to read, send, move and delete mail. Both warnings are expected for test users.
- While the app's publishing status is **Testing**, Google may end the sign-in after **7 days**;
  the sidebar then shows "Sign in again" under the account and one click fixes it.

**The calendar panel** asks for its own permission the same way, once per PC. The person must be on the same
test-user list. Google Calendar API is on in **tgea-9a34a** (2026-12-30).

**Gmail fallback without the test-user list:** turn on 2-Step Verification on the Google account,
create an **app password** (myaccount.google.com → Security → App passwords), and add the account
the normal way with server `imap.gmail.com` / `smtp.gmail.com` and that app password. There is no
equivalent fallback for Hotmail.

---

## Part C — Release with the Microsoft ID (on the dev PC)

Follow [Project/release-process.md](../Project/release-process.md), including the step that signs every file with `scripts/release.ps1` (Pam's PC may have Smart App Control on). Version **0.15.0**; the draft
notes are under *What's New → v0.15.0* in [Project/roadmap.md](../Project/roadmap.md). Change its
heading to the release date when you publish.

Before sending it to Pam, try one Gmail and one Hotmail account yourself
([Project/needs-testing.md](../Project/needs-testing.md)): add each with the sign-in button, read a
message, send one to yourself.
