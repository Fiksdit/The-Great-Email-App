// FILE: src/GreatEmailApp.Core/Storage/AppPaths.cs
// Created: 2026-04-29 | Revised: 2026-12-30 | Rev: 10
// Changed by: Claude Opus 5.6 on behalf of James Reed

namespace GreatEmailApp.Core.Storage;

/// <summary>
/// Centralized paths for app-local data. Everything lives under
/// %LOCALAPPDATA%\GreatEmailApp\ so it's per-user, not roamed.
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreatEmailApp");

    public static string AccountsJson => Path.Combine(Root, "accounts.json");
    public static string ContactsJson => Path.Combine(Root, "contacts.json");
    public static string RulesJson    => Path.Combine(Root, "rules.json");
    /// <summary>Rule id → deletion time, so sync merges don't resurrect deleted rules (FIX-2026-11-21-004).</summary>
    public static string RulesDeletedJson => Path.Combine(Root, "rules-deleted.json");
    /// <summary>Spam filter config — enabled flag, threshold, keyword list,
    /// blocked + trusted sender lists. Synced across PCs.</summary>
    public static string SpamConfigJson => Path.Combine(Root, "spam-filter.json");
    public static string FoldersCacheJson => Path.Combine(Root, "folders-cache.json");
    public static string DraftsJson    => Path.Combine(Root, "drafts.json");

    /// <summary>
    /// Domains the user has explicitly dismissed from rule suggestions.
    /// Local-only — per-PC noise preferences shouldn't roam.
    /// </summary>
    public static string DismissedSuggestionsJson => Path.Combine(Root, "dismissed-suggestions.json");
    public static string SettingsJson => Path.Combine(Root, "settings.json");
    public static string CacheDb     => Path.Combine(Root, "cache.db");
    public static string LogsFolder  => Path.Combine(Root, "logs");

    /// <summary>
    /// Encrypted Firebase Auth refresh token (DPAPI, current-user scope).
    /// Written by IAuthService after a successful Google sign-in. Per rulebook §7A.
    /// </summary>
    public static string AuthDat     => Path.Combine(Root, "auth.dat");

    /// <summary>
    /// DPAPI-encrypted refresh tokens for "Sign in with Microsoft / Google" mail
    /// accounts, one {accountId}.dat each. Local-only, never synced (P3-4).
    /// </summary>
    public static string MailTokensFolder => Path.Combine(Root, "mail-tokens");

    /// <summary>
    /// SyncCoordinator's local bookkeeping (last-pushed timestamp, etc).
    /// Used to detect "local has unpushed changes" so a stale cloud pull
    /// doesn't clobber edits the user just made — see FIX-2026-04-30-002.
    /// </summary>
    public static string SyncMetaJson => Path.Combine(Root, "sync-meta.json");

    /// <summary>
    /// Per-account "last-seen UID" snapshot for the new-mail poller.
    /// Local-only — knowing which messages this PC has already notified about
    /// is per-machine state, not synced.
    /// </summary>
    public static string NotificationsStateJson => Path.Combine(Root, "notifications-state.json");

    /// <summary>
    /// DPAPI-encrypted local copy of the unwrapped per-user vault data key
    /// (the AES-256 key that decrypts IMAP passwords pulled from the Firestore
    /// vault doc). Written once after the user enters the master passphrase
    /// the first time on a PC so subsequent launches don't re-prompt.
    /// Per rulebook §7A: the unwrapped data key never leaves the device.
    /// </summary>
    public static string VaultDat => Path.Combine(Root, "vault.dat");

    /// <summary>Learning spam filter model (token counts). Local-only, never synced —
    /// each PC trains from the same server folders.</summary>
    public static string SpamModelJson => Path.Combine(Root, "spam-model.json");

    /// <summary>What the spam filter caught, by layer, for Settings → Spam. Local-only.</summary>
    public static string SpamStatsJson => Path.Combine(Root, "spam-stats.json");

    /// <summary>Last known Flagged / Priority messages per account, so those views
    /// open instantly. Local-only cache, rebuilt from the server in the background.</summary>
    public static string MarkedMailJson => Path.Combine(Root, "marked-mail.json");

    /// <summary>Calendar reminders already shown on this PC, and snoozed ones (P2-18). Local-only.</summary>
    public static string CalendarAlertsJson => Path.Combine(Root, "calendar-alerts.json");

    /// <summary>Ensures the root folder exists. Safe to call repeatedly.</summary>
    public static void EnsureRoot()
    {
        if (!Directory.Exists(Root))
            Directory.CreateDirectory(Root);
    }
}
