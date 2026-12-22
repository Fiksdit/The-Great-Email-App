// FILE: src/GreatEmailApp.Core/Models/Message.cs
// Created: 2026-04-29 | Revised: 2026-12-22 | Rev: 4
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 4: IsReply / DkimSigned for the spam filter's fake-reply and unsigned checks.

namespace GreatEmailApp.Core.Models;

public sealed class Attachment
{
    public required string Name { get; init; }
    public required string Size { get; init; }
    public string Extension { get; init; } = "";
    public string Color { get; init; } = "#3A6FF8";
}

public sealed class Message
{
    public required string Id { get; init; }
    public string AccountId { get; set; } = "";
    public string FolderId { get; set; } = "";
    public string Group { get; set; } = "";  // "Today", "Yesterday", "Last Week", etc.

    public required string Sender { get; init; }
    public string SenderEmail { get; set; } = "";
    public string Avatar { get; set; } = "";   // initials
    public string Color { get; set; } = "#3A6FF8";

    public required string Subject { get; init; }
    public string Preview { get; set; } = "";
    public string Time { get; set; } = "";     // short: "9:14 AM", "Yesterday", "Apr 21"
    public string FullTime { get; set; } = ""; // long: "Tue, Apr 28, 2026, 9:14 AM"

    /// <summary>
    /// Structured received-date for chronological ordering. Comes from the IMAP
    /// envelope's Date header. Stored in the cache as ISO 8601 so it sorts
    /// correctly — Time/FullTime are display-only strings whose lexicographic
    /// order makes no chronological sense ("Wed" sorts before "Tue" sorts
    /// before "Thu", etc.). Null when the IMAP envelope had no parseable date.
    /// </summary>
    public DateTimeOffset? SentAt { get; set; }

    public bool Unread { get; set; }
    public bool Flagged { get; set; }

    /// <summary>
    /// Set by "Mark priority" rules via the IMAP keyword
    /// <see cref="MailMarks.PriorityKeyword"/>. Separate from <see cref="Flagged"/>,
    /// which is the user's own "review later" flag (and Outlook's flag).
    /// </summary>
    public bool Priority { get; set; }
    public bool Important { get; set; }

    public string To { get; set; } = "";
    public string Cc { get; set; } = "";

    /// <summary>
    /// To recipients as display names (address when a mailbox has no name),
    /// comma-joined. Display only — the mail list shows it in place of the
    /// sender for mail the user sent. <see cref="To"/> stays addresses-only
    /// because rules match on it. Not in the SQLite cache, so cache-painted
    /// rows have it empty until the IMAP refresh lands.
    /// </summary>
    public string ToNames { get; set; } = "";

    public List<Attachment> Attachments { get; set; } = new();

    public string BodyHtml { get; set; } = "";
    public string BodyPlain { get; set; } = "";

    /// <summary>
    /// True when the message carries In-Reply-To or References (a real reply),
    /// false when it has neither, null when not fetched (cache rows, search hits).
    /// The spam filter skips its fake-"Re:" check on null.
    /// </summary>
    public bool? IsReply { get; set; }

    /// <summary>
    /// From the receiving server's Authentication-Results: true when DKIM passed,
    /// false when the message wasn't signed at all (dkim=none), null when
    /// unknown (header not fetched or not present, or another DKIM result).
    /// </summary>
    public bool? DkimSigned { get; set; }
}
