// FILE: src/GreatEmailApp.Core/Spam/SpamFilterConfig.cs
// Created: 2026-05-15 | Revised: 2026-12-04 | Rev: 8
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 8: six keywords from Inbox spam that got through (cloud storage, health cure, fake invoice).

namespace GreatEmailApp.Core.Spam;

/// <summary>
/// Persisted to %LOCALAPPDATA%\GreatEmailApp\spam-filter.json. Syncs via the
/// same Firestore pipeline as the rules store so block/trust lists travel
/// between PCs. NOT to be confused with AppSettings.ShowJunkUnreadBadge —
/// that's a UI concern; this is filter behavior.
/// </summary>
public sealed class SpamFilterConfig
{
    /// <summary>Master switch. False = engine is wired but classifies nothing.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>0–100. Messages scoring at or above this get moved to Junk.</summary>
    public int ThresholdScore { get; set; } = 70;

    /// <summary>
    /// Where this app's filter moves the spam it catches, as folder names from
    /// the account root separated by '/' (e.g. "All Spam/TGEA"). Created on any
    /// account that lacks it. Kept separate from the server's own junk folder so
    /// the owner can tell this app's catches apart from InMotion's / Outlook's.
    /// Empty = the server's Junk special-use folder (old behavior).
    /// Default is the owner's chosen folder rather than "" ON PURPOSE: older
    /// clients that save spam-filter.json drop unknown properties, and a missing
    /// property must fall back to TGEA, not silently revert to the shared Junk.
    /// </summary>
    public string DestinationFolder { get; set; } = DefaultDestinationFolder;

    public const string DefaultDestinationFolder = "All Spam/TGEA";

    /// <summary>
    /// Use the learning filter (SpamLearningModel) in addition to keywords.
    /// Defaults true; a missing property (older client saved the file) keeps it on.
    /// </summary>
    public bool LearningEnabled { get; set; } = true;

    /// <summary>
    /// Learning-filter strictness: the log-odds a message must exceed to count
    /// as spam. Higher = fewer false alarms but misses more. Tested on the
    /// owner's mail: 8 → 95% caught / 1.5% good flagged; 12 → 92% / 0.8%;
    /// 16 → 91% / 0.6% (default — at 12 a live preview caught an LCSC "order shipped"
    /// notice and a Mobile Sentrix support reply, both scoring 12–14).
    /// </summary>
    public double LearningThreshold { get; set; } = DefaultLearningThreshold;

    public const double DefaultLearningThreshold = 16;

    /// <summary>
    /// Phrases that, if found in subject or preview, contribute to the score
    /// (subject hit = +40, preview hit = +25). Case-insensitive substring match.
    /// User can edit via Settings → Spam (future Phase 2).
    /// </summary>
    public List<string> SubjectKeywords { get; set; } = new()
    {
        // Pharma spam
        "viagra", "cialis", "levitra",
        // Lottery / 419
        "lottery winner", "claim your prize", "you have won", "nigerian prince",
        "inheritance fund", "beneficiary of",
        // BEC / wire-fraud
        "wire transfer urgent", "urgent payment required", "transfer funds immediately",
        // Crypto scams
        "crypto airdrop", "free bitcoin", "free ethereum", "double your crypto",
        // Health spam
        "weight loss miracle", "lose weight fast", "miracle cure",
        // MLM / work-from-home
        "work from home", "make money fast", "earn $$$",
        // Phishing
        "account suspended", "verify your account", "password expired",
        "click here to verify", "urgent action required", "account locked",
        "unusual sign-in activity",
        // Replicas
        "replica watches", "replica handbags",
        // Adult / gambling
        "casino bonus", "gambling winnings",
        // Financial / investor cold-outreach. The app owner does not receive
        // banking or investment correspondence at this address, so any of these
        // patterns is high-signal spam. Each is rare in legitimate mail. Two
        // hits in the same message reliably clears the default 70 threshold.
        "family office", "actively investing", "growth equity", "private equity firm",
        "this week or next", "regarding your business", "discuss your business",
        "portfolio companies", "deal flow", "managing director, investments",
        "investor relations", "venture capital firm", "buy-side opportunity",
        "interested in your company",
        // Business-acquisition cold outreach ("we represent buyers who want to
        // purchase your small business"). Patterns from the GoExio / Doug
        // Miller class of email — strong specific phrases, rare in legit mail.
        "qualified buyers", "considered selling", "buyers are paying",
        "worth a private chat", "zero obligation", "what buyers are paying",
        "ebitda", "ask us to find", "deals closed at",
        // Overseas-manufacturer cold outreach (ITZR-style). Mostly Chinese
        // contract manufacturers cold-pitching laptops/PCBs/SMT services.
        "iso-compliant", "smt lines", "low moq", "monthly capacity",
        "could we arrange a brief discussion", "convenient time",
        "tailored to specific requirements", "global clients",
        // Phishing / fake-corporate notification language.
        "complete the process at", "verify your identity", "view request",
        "respond to a line of credit",
        // Mailbox-quota / IT-impersonation phishing. Pretends to be from
        // the user's own mail provider ("your mailbox needs attention,
        // click here to avoid suspension"). The user's mailbox admin is
        // their own domain — these never come from outside legitimately.
        "mailbox requires attention", "mailbox status", "resolve mailbox",
        "update your mailbox", "verify your mailbox", "mailbox quota",
        "messages may be temporarily held", "mailbox suspended",
        "use the link below", "to avoid suspension", "to avoid interruption",
        "kindly verify",
        // 2026-12-04, from spam that reached the owner's Inbox. Each matched its
        // spam message and none of 10,943 filed good messages.
        // "Cloud storage full" scams:
        "cloud storage", "storage plan",
        // Health-cure spam:
        "memory loss", "remedy",
        // Fake antivirus / subscription invoices ("Dear Norton Life-Lock Service User"):
        "billing invoice", "service user",
    };

    /// <summary>
    /// Built-in default keyword list. Used by the config store to merge new
    /// shipping defaults into an existing user file so users upgrading don't
    /// miss freshly-added patterns. Kept in sync with the field initializer
    /// above — if you add a keyword there, add it here too. The load-time merge
    /// skips any built-in listed in <see cref="RemovedDefaults"/> so an explicit
    /// removal sticks instead of reappearing on the next launch.
    /// </summary>
    public static IReadOnlyList<string> BuiltInKeywords => new SpamFilterConfig().SubjectKeywords;

    /// <summary>
    /// Built-in keywords the user has explicitly removed in Settings → Spam.
    /// The config store's default-merge skips these, so a removed default
    /// doesn't get re-added on the next load. Re-adding the keyword (or
    /// "Restore default keywords") clears it from this list. Custom (non-default)
    /// keywords aren't tracked here — they're simply absent from
    /// <see cref="SubjectKeywords"/> and never re-merged.
    /// </summary>
    public List<string> RemovedDefaults { get; set; } = new();

    /// <summary>
    /// Sender email addresses (exact match) or domains (leading "@", e.g.
    /// "@spam-domain.tk") that are ALWAYS classified as spam.
    /// </summary>
    public List<string> BlockedSenders { get; set; } = new();

    /// <summary>
    /// Sender email addresses or domains that are NEVER classified as spam.
    /// Bootstrapped from each account's Sent folder on first run (anyone the
    /// user has emailed becomes trusted). User can edit via Settings → Spam.
    /// </summary>
    public List<string> TrustedSenders { get; set; } = new();

    /// <summary>
    /// One-shot flag: false until SpamFilterEngine has finished its first-run
    /// Sent-folder scan to seed TrustedSenders. Avoids rescanning on every
    /// launch and avoids burying the user's manual edits if they cleared the
    /// list intentionally.
    /// </summary>
    public bool TrustedBootstrapDone { get; set; } = false;

    /// <summary>
    /// Sent mail up to this time has had its recipients added to
    /// <see cref="TrustedSenders"/>. Each launch rescans Sent from here (minus a
    /// day of overlap) so people the user writes to from any program — the
    /// phone, webmail, Outlook — become trusted too, not just those mailed from
    /// this app. Null = scan the newest 500 Sent messages (first run, or an
    /// older client dropped the property on save).
    /// </summary>
    public DateTimeOffset? TrustedSentScanThrough { get; set; }
}
