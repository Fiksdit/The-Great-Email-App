// FILE: src/GreatEmailApp.Core/Models/MailMarks.cs
// Created: 2026-11-27 | Revised: 2026-12-23 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: Unread, for the all-mail views and the filter pills; HiddenFromUnread.
//
// The per-message states the user triages with:
//   Flagged  — the standard IMAP \Flagged flag. The user's own "look at this
//              later / follow up" marker; also shows as a flag in Outlook.
//   Priority — an IMAP keyword set by "Mark priority" rules (e.g. Federated
//              mail). Lets rule-marked mail be cleared in bulk without
//              touching the user's review flags. Outlook doesn't show it.
//   Unread   — no IMAP \Seen flag.

namespace GreatEmailApp.Core.Models;

public enum MailMark { Flagged, Priority, Unread }

public static class MailMarks
{
    /// <summary>IMAP keyword stored on the server for <see cref="MailMark.Priority"/>.</summary>
    public const string PriorityKeyword = "Priority";

    /// <summary>
    /// Folders left out of the "all unread" views: spam (the server's, and the app's
    /// "All Spam" folders, which carry no \Junk flag), Trash, Sent and Drafts, with
    /// everything inside them. Mail there isn't waiting to be read.
    /// </summary>
    public static bool HiddenFromUnread(string folderPath) =>
        folderPath.Split('.', '/').Any(part =>
            part.Contains("spam", StringComparison.OrdinalIgnoreCase)
            || part.Contains("junk", StringComparison.OrdinalIgnoreCase)
            || part.ToLowerInvariant() is "trash" or "deleted" or "deleted items" or "deleted messages"
                or "sent" or "sent items" or "sent messages" or "sent mail" or "drafts" or "outbox");
}
