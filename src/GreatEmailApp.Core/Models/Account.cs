// FILE: src/GreatEmailApp.Core/Models/Account.cs
// Created: 2026-04-29 | Revised: 2026-12-04 | Rev: 3
// Changed by: Claude Opus 5.5 on behalf of James Reed

namespace GreatEmailApp.Core.Models;

public enum AccountStatus
{
    Connected,
    Syncing,
    Error,
    Offline
}

public enum MailEncryption
{
    None,
    SslTls,
    StartTls
}

public sealed class Account
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string EmailAddress { get; init; }
    public string Initials { get; set; } = "";
    public string Color { get; set; } = "#3A6FF8";
    public AccountStatus Status { get; set; } = AccountStatus.Offline;
    public bool IsPrimary { get; set; }

    // IMAP
    public string ImapHost { get; set; } = "";
    public int ImapPort { get; set; } = 993;
    public MailEncryption ImapEncryption { get; set; } = MailEncryption.SslTls;

    // SMTP
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public MailEncryption SmtpEncryption { get; set; } = MailEncryption.StartTls;

    // Auth
    public string Username { get; set; } = "";
    // NOTE: password never lives on this model — stored in Windows Credential Manager
    // keyed by Account.Id. See §7 Auth Flow.

    /// <summary>
    /// How this account logs in: "" = password, "microsoft" / "google" = OAuth
    /// (see Auth/MailAuthMethod). A string because synced enums are frozen.
    /// Synced; an older client that saves accounts.json drops it.
    /// </summary>
    public string AuthMethod { get; set; } = "";

    public List<Folder> Folders { get; set; } = new();

    // Sync
    public bool SyncSettings { get; set; } = true;

    // Signatures (P2-2) — plain text, line breaks kept; empty = none. Synced with
    // the account roster. An older client that saves accounts.json drops these,
    // so update every PC together. See Services/Signatures.cs.
    /// <summary>Added to new emails from this account.</summary>
    public string SignatureNew { get; set; } = "";
    /// <summary>Added above the quoted email on replies and forwards.</summary>
    public string SignatureReply { get; set; } = "";
}
