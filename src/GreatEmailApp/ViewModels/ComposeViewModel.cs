// FILE: src/GreatEmailApp/ViewModels/ComposeViewModel.cs
// Created: 2026-04-30 | Revised: 2026-12-03 | Rev: 5
// Changed by: Claude Opus 5.5 on behalf of James Reed

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using MimeKit;

namespace GreatEmailApp.ViewModels;

public enum ComposeMode { New, Reply, ReplyAll, Forward }

public sealed class ComposeAttachment
{
    public required string FilePath { get; init; }
    public string FileName => System.IO.Path.GetFileName(FilePath);
    public long SizeBytes { get; init; }
    public string SizeText =>
        SizeBytes < 1024 ? $"{SizeBytes} B" :
        SizeBytes < 1024 * 1024 ? $"{SizeBytes / 1024} KB" :
        $"{SizeBytes / 1024.0 / 1024.0:0.#} MB";
}

public partial class ComposeViewModel : ObservableObject
{
    private readonly ISmtpService _smtp;
    private readonly IImapService _imap;
    private readonly ICredentialStore _creds;
    private readonly IContactsStore _contacts;
    private readonly IDraftStore _drafts;

    /// <summary>Stable id for this compose session — matches the draft row
    /// if the user saves. Lets us update vs. create on every Save.</summary>
    public string DraftId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// True when the in-memory draft differs from what's persisted (or nothing
    /// has been persisted yet). Cleared by SaveAsDraft and by LoadDraft; set
    /// by any field-level OnXxxChanged hook below.
    /// </summary>
    public bool HasUnsavedChanges { get; private set; } = true;

    public ObservableCollection<Account> AvailableAccounts { get; } = new();
    [ObservableProperty] private Account? fromAccount;

    [ObservableProperty] private string toAddresses = "";
    [ObservableProperty] private string ccAddresses = "";
    [ObservableProperty] private string bccAddresses = "";
    [ObservableProperty] private bool ccBccVisible;
    [ObservableProperty] private string subject = "";

    /// <summary>
    /// HTML body. Authored in the WebView2 editor. The plain-text alternative
    /// is generated from this at send time via the editor's innerText readback.
    /// Initial value carries the quoted-reply / forward header HTML.
    /// </summary>
    public string BodyHtml { get; set; } = "";

    /// <summary>
    /// Cached innerText of the editor — kept fresh by ComposeWindow on
    /// every editor change. Used for Send.CanExecute and the multipart text
    /// alternative.
    /// </summary>
    [ObservableProperty] private string bodyText = "";

    public ObservableCollection<ComposeAttachment> Attachments { get; } = new();
    public bool HasAttachments => Attachments.Count > 0;

    [ObservableProperty] private bool isSending;
    [ObservableProperty] private string statusMessage = "";

    /// <summary>If non-null, send will set In-Reply-To / References headers
    /// from this Message-Id so the conversation threads correctly.</summary>
    public string? InReplyToMessageId { get; set; }

    public IAsyncRelayCommand SendCommand { get; }
    public IRelayCommand AddAttachmentCommand { get; }
    public IRelayCommand<ComposeAttachment> RemoveAttachmentCommand { get; }
    public IRelayCommand ToggleCcBccCommand { get; }

    public event EventHandler? Sent;

    public ComposeViewModel(
        ISmtpService smtp,
        IImapService imap,
        ICredentialStore creds,
        IContactsStore contacts,
        IDraftStore drafts,
        IEnumerable<Account> accounts,
        Account? defaultAccount = null)
    {
        _smtp = smtp;
        _imap = imap;
        _creds = creds;
        _contacts = contacts;
        _drafts = drafts;

        foreach (var a in accounts) AvailableAccounts.Add(a);
        // Find the matching account *inside* AvailableAccounts so ComboBox
        // SelectedItem actually binds (defaultAccount may be a different
        // instance with the same Id from a fresh LoadAll()).
        fromAccount = (defaultAccount is not null
                ? AvailableAccounts.FirstOrDefault(a => a.Id == defaultAccount.Id)
                : null)
            ?? AvailableAccounts.FirstOrDefault(a => a.IsPrimary)
            ?? AvailableAccounts.FirstOrDefault();

        SendCommand = new AsyncRelayCommand(SendAsync, CanSend);
        // The attachment strip binds HasAttachments: binding the collection itself
        // never re-evaluated, so files added after open (Attach, Forward) were
        // attached but invisible.
        Attachments.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasAttachments));
        AddAttachmentCommand = new RelayCommand(AddAttachment);
        RemoveAttachmentCommand = new RelayCommand<ComposeAttachment>(RemoveAttachment);
        ToggleCcBccCommand = new RelayCommand(() => CcBccVisible = !CcBccVisible);
    }

    partial void OnFromAccountChanged(Account? value)
    {
        HasUnsavedChanges = true;
        SendCommand.NotifyCanExecuteChanged();
        // Before the editor has loaded, BodyHtml is still the source (the window
        // swaps it in the editor afterwards).
        if (SignatureApplied) BodyHtml = Signatures.Replace(BodyHtml, CurrentSignatureHtml());
    }
    partial void OnToAddressesChanged(string value)   { HasUnsavedChanges = true; SendCommand.NotifyCanExecuteChanged(); }
    partial void OnCcAddressesChanged(string value)   => HasUnsavedChanges = true;
    partial void OnBccAddressesChanged(string value)  => HasUnsavedChanges = true;
    partial void OnSubjectChanged(string value)       => HasUnsavedChanges = true;
    partial void OnBodyTextChanged(string value)      => HasUnsavedChanges = true;
    partial void OnIsSendingChanged(bool value)       => SendCommand.NotifyCanExecuteChanged();

    /// <summary>True while Forward is still downloading the original's attachments.</summary>
    [ObservableProperty] private bool isLoadingAttachments;
    partial void OnIsLoadingAttachmentsChanged(bool value) => SendCommand.NotifyCanExecuteChanged();

    // Send waits for forwarded attachments — otherwise a quick Send would go
    // out without them (FIX-2026-11-27-006).
    private bool CanSend() =>
        !IsSending && !IsLoadingAttachments && FromAccount is not null && !string.IsNullOrWhiteSpace(ToAddresses);

    /// <summary>
    /// Forward: download the original message's attachments from the server
    /// into a per-forward folder under %LOCALAPPDATA%\GreatEmailApp\forwarded
    /// and add them to this message. They stay removable like any attachment.
    /// Folders older than 30 days are cleaned up here.
    /// </summary>
    public async Task LoadForwardAttachmentsAsync(Message original)
    {
        // No early-out on original.Attachments: list rows loaded from a cache
        // may not carry attachment metadata. The server knows.
        var account = AvailableAccounts.FirstOrDefault(a => a.Id == original.AccountId);
        var creds = account is null ? null : _creds.Read(account.Id);
        if (account is null || creds is null || !uint.TryParse(original.Id, out var uid))
        {
            StatusMessage = "Couldn't add the original attachments (no saved password for that account).";
            return;
        }

        IsLoadingAttachments = true;
        StatusMessage = "Adding the original attachments…";
        try
        {
            var root = System.IO.Path.Combine(GreatEmailApp.Core.Storage.AppPaths.Root, "forwarded");
            CleanOldForwardFolders(root);
            var dir = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"));
            var res = await _imap.SaveAttachmentsAsync(account, creds.Value.Password, original.FolderId, uid, dir);
            if (res is Result<List<string>>.Ok ok)
            {
                foreach (var path in ok.Value)
                    Attachments.Add(new ComposeAttachment { FilePath = path, SizeBytes = new System.IO.FileInfo(path).Length });
                StatusMessage = ok.Value.Count == 0 ? "" : $"{ok.Value.Count} attachment(s) added from the original.";
            }
            else StatusMessage = $"Couldn't add the original attachments: {res.AsError}";
        }
        finally { IsLoadingAttachments = false; }
    }

    private static void CleanOldForwardFolders(string root)
    {
        try
        {
            if (!System.IO.Directory.Exists(root)) return;
            foreach (var d in System.IO.Directory.GetDirectories(root))
                if (System.IO.Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-30))
                    System.IO.Directory.Delete(d, recursive: true);
        }
        catch { /* best-effort housekeeping */ }
    }

    // --------------------------------------------------------------------- //
    // Pre-populate factories — call after construction.
    // --------------------------------------------------------------------- //

    public void PrepareReply(Message original, bool replyAll)
    {
        InReplyToMessageId = original.Id;
        Subject = PrefixSubject(original.Subject, "Re: ");

        ToAddresses = string.IsNullOrWhiteSpace(original.SenderEmail)
            ? original.Sender : original.SenderEmail;

        if (replyAll)
        {
            var ours = (FromAccount?.EmailAddress ?? "").ToLowerInvariant();
            var extras = new List<string>();
            extras.AddRange(SplitAddresses(original.To));
            extras.AddRange(SplitAddresses(original.Cc));
            extras = extras
                .Where(x => !string.Equals(x, ours, StringComparison.OrdinalIgnoreCase))
                .Where(x => !string.Equals(x, original.SenderEmail, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            CcAddresses = string.Join(", ", extras);
            CcBccVisible = !string.IsNullOrWhiteSpace(CcAddresses);
        }

        BodyHtml = "<p><br></p>" + QuoteForReplyHtml(original);
    }

    public void PrepareForward(Message original)
    {
        InReplyToMessageId = null;
        Subject = PrefixSubject(original.Subject, "Fwd: ");
        ToAddresses = "";
        BodyHtml = "<p><br></p>" + QuoteForForwardHtml(original);
    }

    // ----- Signatures (P2-2) ----- //

    private bool _signatureIsReply;

    /// <summary>True once a fresh compose has had its signature added (not for drafts).</summary>
    public bool SignatureApplied { get; private set; }

    /// <summary>Signature HTML for the current From account and kind of email.</summary>
    public string CurrentSignatureHtml() => Signatures.ToHtml(Signatures.TextFor(FromAccount, _signatureIsReply));

    /// <summary>Add the From account's signature to a fresh compose: under the
    /// blank first line, above any quoted email. Not used for opened drafts.</summary>
    public void ApplySignature(bool reply)
    {
        _signatureIsReply = reply;
        SignatureApplied = true;
        BodyHtml = Signatures.Insert(BodyHtml, CurrentSignatureHtml());
    }

    private static string PrefixSubject(string subject, string prefix)
    {
        if (string.IsNullOrWhiteSpace(subject)) return prefix.TrimEnd();
        return subject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? subject : prefix + subject;
    }

    private static IEnumerable<string> SplitAddresses(string raw) =>
        (raw ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0);

    private static string QuoteForReplyHtml(Message m)
    {
        var who = string.IsNullOrWhiteSpace(m.SenderEmail) ? m.Sender : $"{m.Sender} &lt;{m.SenderEmail}&gt;";
        var when = string.IsNullOrWhiteSpace(m.FullTime) ? m.Time : m.FullTime;
        var inner = !string.IsNullOrEmpty(m.BodyHtml) ? m.BodyHtml : Escape(m.BodyPlain).Replace("\n", "<br>");
        return
            $"<div>On {System.Net.WebUtility.HtmlEncode(when)}, {who} wrote:</div>" +
            $"<blockquote style=\"margin:0 0 0 .8ex;border-left:3px solid #3a3a3a;padding-left:1ex;\">{inner}</blockquote>";
    }

    private static string QuoteForForwardHtml(Message m)
    {
        var inner = !string.IsNullOrEmpty(m.BodyHtml) ? m.BodyHtml : Escape(m.BodyPlain).Replace("\n", "<br>");
        var when = string.IsNullOrEmpty(m.FullTime) ? m.Time : m.FullTime;
        return
            "<div>---------- Forwarded message ----------</div>" +
            $"<div><b>From:</b> {Escape(m.Sender)} &lt;{Escape(m.SenderEmail)}&gt;</div>" +
            $"<div><b>Date:</b> {Escape(when)}</div>" +
            $"<div><b>Subject:</b> {Escape(m.Subject)}</div>" +
            $"<div><b>To:</b> {Escape(m.To)}</div>" +
            (string.IsNullOrEmpty(m.Cc) ? "" : $"<div><b>Cc:</b> {Escape(m.Cc)}</div>") +
            "<br>" +
            inner;
    }

    private static string Escape(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    // --------------------------------------------------------------------- //
    // Send
    // --------------------------------------------------------------------- //

    private async Task SendAsync()
    {
        var account = FromAccount;
        if (account is null) return;
        var creds = _creds.Read(account.Id);
        if (creds is null)
        {
            StatusMessage = "No password stored for this account. Re-add it in Settings → Accounts.";
            return;
        }

        IsSending = true;
        StatusMessage = "Sending…";
        try
        {
            var mime = BuildMimeMessage(account);
            var send = await _smtp.SendAsync(account, creds.Value.Password, mime);
            if (send is Result<bool>.Fail f)
            {
                StatusMessage = $"Send failed: {f.Error}";
                return;
            }

            // Best-effort copy to Sent. Don't fail the send if it doesn't work —
            // the message has already left the building.
            _ = Task.Run(async () => await _imap.AppendToSentAsync(account, creds.Value.Password, mime));

            // Auto-collect: any recipient address that isn't already in the
            // contacts roster gets added as AutoCollected. Quiet by design —
            // the user can review/clean these in Settings → Contacts.
            try { AutoCollectRecipients(); } catch { /* contacts is best-effort */ }

            // Anyone the user writes to is trusted by the spam filter, so their
            // replies never land in spam (FIX-2026-12-02-003).
            try
            {
                var recipients = new[] { ToAddresses, CcAddresses, BccAddresses }
                    .SelectMany(SplitAddresses)
                    .Select(a => MailboxAddress.TryParse(a, out var p) ? p.Address : "")
                    .Where(a => a.Length > 0);
                App.SpamFilterEngine?.TrustRecipients(recipients);
            }
            catch { /* trust list is best-effort */ }

            // Send succeeded — clean up any draft row this compose was working from.
            try { _drafts.Delete(DraftId); } catch { /* best-effort */ }

            StatusMessage = "Sent.";
            HasUnsavedChanges = false; // nothing left to save — no draft prompt on close
            Sent?.Invoke(this, EventArgs.Empty);
        }
        finally { IsSending = false; }
    }

    private MimeMessage BuildMimeMessage(Account from)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(
            string.IsNullOrWhiteSpace(from.DisplayName) ? from.EmailAddress : from.DisplayName,
            from.EmailAddress));
        AddTo(msg.To,  ToAddresses);
        AddTo(msg.Cc,  CcAddresses);
        AddTo(msg.Bcc, BccAddresses);
        msg.Subject = Subject ?? "";

        if (!string.IsNullOrEmpty(InReplyToMessageId))
        {
            msg.InReplyTo = InReplyToMessageId;
            msg.References.Add(InReplyToMessageId);
        }

        // Build multipart/alternative — text/plain for old clients, text/html for everyone else.
        var builder = new BodyBuilder
        {
            TextBody = string.IsNullOrEmpty(BodyText) ? "" : BodyText,
            HtmlBody = string.IsNullOrEmpty(BodyHtml) ? "" : WrapHtmlForSend(BodyHtml),
        };
        foreach (var a in Attachments)
        {
            try { builder.Attachments.Add(a.FilePath); }
            catch { /* skip files that disappeared between picker and send */ }
        }
        msg.Body = builder.ToMessageBody();
        return msg;
    }

    /// <summary>
    /// Wrap the editor's innerHTML in a minimal HTML document. We don't ship a
    /// dark theme to recipients — they'll have their own client styling.
    /// </summary>
    private static string WrapHtmlForSend(string innerHtml) =>
        $"<!doctype html><html><head><meta charset=\"utf-8\"></head><body>{innerHtml}</body></html>";

    private void AutoCollectRecipients()
    {
        var existingEmails = _contacts.LoadAll()
            .Select(c => c.EmailAddress)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in new[] { ToAddresses, CcAddresses, BccAddresses })
        {
            foreach (var addr in SplitAddresses(raw))
            {
                if (!MailboxAddress.TryParse(addr, out var parsed)) continue;
                if (existingEmails.Contains(parsed.Address)) continue;
                _contacts.AddOrGet(new Contact
                {
                    Id = Guid.NewGuid().ToString("N"),
                    EmailAddress = parsed.Address,
                    DisplayName = parsed.Name ?? "",
                    AutoCollected = true,
                });
                existingEmails.Add(parsed.Address);
            }
        }
    }

    /// <summary>
    /// Returns up to <paramref name="limit"/> contacts whose name or email
    /// starts with / contains the partial token. Used by the To/Cc/Bcc autocomplete.
    /// </summary>
    public IReadOnlyList<Contact> SuggestContacts(string partial, int limit = 8)
    {
        if (string.IsNullOrWhiteSpace(partial)) return Array.Empty<Contact>();
        var p = partial.Trim();
        return _contacts.LoadAll()
            .Where(c => c.EmailAddress.Contains(p, StringComparison.OrdinalIgnoreCase)
                     || (c.DisplayName ?? "").Contains(p, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => Starts(c.EmailAddress, p) || Starts(c.DisplayName ?? "", p))
            .ThenByDescending(c => !c.AutoCollected) // prefer manually entered
            .ThenBy(c => c.DisplayName)
            .Take(limit)
            .ToList();
    }

    private static bool Starts(string s, string p) => s.StartsWith(p, StringComparison.OrdinalIgnoreCase);

    private static void AddTo(InternetAddressList list, string raw)
    {
        foreach (var addr in SplitAddresses(raw))
        {
            if (MailboxAddress.TryParse(addr, out var parsed)) list.Add(parsed);
        }
    }

    // --------------------------------------------------------------------- //
    // Attachment commands
    // --------------------------------------------------------------------- //

    private void AddAttachment()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Attach files",
        };
        if (dlg.ShowDialog() != true) return;
        foreach (var path in dlg.FileNames)
        {
            try
            {
                var fi = new System.IO.FileInfo(path);
                Attachments.Add(new ComposeAttachment { FilePath = fi.FullName, SizeBytes = fi.Length });
            }
            catch { /* skip unreadable */ }
        }
    }

    private void RemoveAttachment(ComposeAttachment? a)
    {
        if (a is null) return;
        Attachments.Remove(a);
    }

    // --------------------------------------------------------------------- //
    // Drafts
    // --------------------------------------------------------------------- //

    /// <summary>True if there's anything worth persisting / asking the user about.</summary>
    public bool HasContent =>
        !string.IsNullOrWhiteSpace(ToAddresses) ||
        !string.IsNullOrWhiteSpace(CcAddresses) ||
        !string.IsNullOrWhiteSpace(BccAddresses) ||
        !string.IsNullOrWhiteSpace(Subject) ||
        !string.IsNullOrWhiteSpace(BodyText) ||
        Attachments.Count > 0;

    public void SaveAsDraft()
    {
        var draft = BuildDraft();
        _drafts.Save(draft);
        _autoSaver.MarkUserSaved(draft);
        HasUnsavedChanges = false;
        StatusMessage = $"Draft saved at {DateTime.Now:t}.";
    }

    // ----- Auto-save (P2-4) — bookkeeping in Core's DraftAutoSaver ----- //

    private DraftAutoSaver? _autoSaverField;
    private DraftAutoSaver _autoSaver => _autoSaverField ??= new DraftAutoSaver(_drafts);

    /// <summary>
    /// Called every 30 s by the compose window: write the draft if anything
    /// changed since the last write, so a crash or power cut loses at most
    /// that much. Unlike Save it leaves <see cref="HasUnsavedChanges"/> set,
    /// so closing still asks. Returns true if it wrote.
    /// </summary>
    public bool AutoSave()
    {
        if (IsSending || !HasContent || !HasUnsavedChanges) return false;
        if (!_autoSaver.TryAutoSave(BuildDraft())) return false;
        StatusMessage = $"Draft auto-saved at {DateTime.Now:t}.";
        return true;
    }

    /// <summary>"Don't save" on close: undo auto-saves (restore the user's last
    /// saved draft, or remove a draft they never saved).</summary>
    public void DiscardUnsavedChanges() => _autoSaver.DiscardUnsaved(DraftId);

    private Draft BuildDraft()
    {
        return new Draft
        {
            Id = DraftId,
            AccountId = FromAccount?.Id ?? "",
            To = ToAddresses ?? "",
            Cc = CcAddresses ?? "",
            Bcc = BccAddresses ?? "",
            Subject = Subject ?? "",
            BodyHtml = BodyHtml ?? "",
            BodyText = BodyText ?? "",
            InReplyToMessageId = InReplyToMessageId,
            AttachmentPaths = Attachments.Select(a => a.FilePath).ToList(),
            CreatedAt = _autoSaver.CreatedAt ?? DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>Populate this VM from an existing Draft row.</summary>
    public void LoadDraft(Draft d)
    {
        DraftId = d.Id;
        var matchingAccount = AvailableAccounts.FirstOrDefault(a => a.Id == d.AccountId);
        if (matchingAccount is not null) FromAccount = matchingAccount;
        ToAddresses  = d.To  ?? "";
        CcAddresses  = d.Cc  ?? "";
        BccAddresses = d.Bcc ?? "";
        if (!string.IsNullOrWhiteSpace(CcAddresses) || !string.IsNullOrWhiteSpace(BccAddresses))
            CcBccVisible = true;
        Subject = d.Subject ?? "";
        BodyHtml = d.BodyHtml ?? "";
        BodyText = d.BodyText ?? "";
        InReplyToMessageId = d.InReplyToMessageId;
        Attachments.Clear();
        foreach (var path in d.AttachmentPaths)
        {
            try
            {
                var fi = new System.IO.FileInfo(path);
                Attachments.Add(new ComposeAttachment
                {
                    FilePath = fi.FullName,
                    SizeBytes = fi.Exists ? fi.Length : 0,
                });
            }
            catch
            {
                Attachments.Add(new ComposeAttachment { FilePath = path, SizeBytes = 0 });
            }
        }
        // Just-loaded matches what's on disk → no unsaved changes.
        HasUnsavedChanges = false;
        _autoSaver.MarkUserSaved(d);
    }

    /// <summary>Remove this compose session's draft row, if any.</summary>
    public void DeleteDraft()
    {
        try { _drafts.Delete(DraftId); } catch { }
    }
}
