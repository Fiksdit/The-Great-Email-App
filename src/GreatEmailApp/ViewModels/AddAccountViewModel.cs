// FILE: src/GreatEmailApp/ViewModels/AddAccountViewModel.cs
// Created: 2026-04-29 | Revised: 2026-12-04 | Rev: 4
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 4: Sign in with Microsoft / Google (P3-4); Gmail + Outlook.com server autofill.

using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.ViewModels;

public enum TestStatus { Idle, Testing, Ok, Failed }

public sealed record EncryptionOption(MailEncryption Value, string Label);

public partial class AddAccountViewModel : ObservableObject
{
    private readonly IImapService _imap;

    [ObservableProperty] private string displayName = "";
    [ObservableProperty] private string emailAddress = "";

    [ObservableProperty] private string imapHost = "";
    [ObservableProperty] private int imapPort = 993;
    [ObservableProperty] private MailEncryption imapEncryption = MailEncryption.SslTls;

    [ObservableProperty] private string smtpHost = "";
    [ObservableProperty] private int smtpPort = 465;
    [ObservableProperty] private MailEncryption smtpEncryption = MailEncryption.SslTls;

    [ObservableProperty] private string username = "";

    /// <summary>"" = password; set by <see cref="ApplySignIn"/> for Microsoft / Google.</summary>
    public string AuthMethod { get; private set; } = MailAuthMethod.Password;

    // NOTE: ComboBox.SelectedValue + SelectedValuePath proved fragile across XAML init
    // ordering (the dropdowns rendered blank). Switched to SelectedItem on a wrapper
    // record; setting the wrapper updates the underlying enum, and on construction we
    // pre-select the option matching the default enum value.
    [ObservableProperty] private EncryptionOption? selectedImapOption;
    [ObservableProperty] private EncryptionOption? selectedSmtpOption;

    partial void OnSelectedImapOptionChanged(EncryptionOption? value)
    {
        if (value is not null) ImapEncryption = value.Value;
    }
    partial void OnSelectedSmtpOptionChanged(EncryptionOption? value)
    {
        if (value is not null) SmtpEncryption = value.Value;
    }
    // NOTE: password is NOT stored on this VM beyond the dialog's lifetime.
    // The dialog reads it from a PasswordBox at save-time and hands it to the
    // credential store, then clears it. See rulebook §7.

    [ObservableProperty] private bool syncSettings = true;
    [ObservableProperty] private TestStatus testStatus = TestStatus.Idle;
    [ObservableProperty] private string testMessage = "";

    // NOTE: track which fields the user has manually edited so we can keep
    // refreshing the auto-fill from the email address as they type, but stop
    // overwriting once they've taken control of a field.
    private bool _autoFilling;
    private bool _userEditedDisplayName;
    private bool _userEditedUsername;
    private bool _userEditedImapHost;
    private bool _userEditedSmtpHost;

    public IReadOnlyList<EncryptionOption> EncryptionOptions { get; } = new[]
    {
        new EncryptionOption(MailEncryption.SslTls,   "SSL/TLS"),
        new EncryptionOption(MailEncryption.StartTls, "STARTTLS"),
        new EncryptionOption(MailEncryption.None,     "None"),
    };

    public AddAccountViewModel(IImapService imap)
    {
        _imap = imap;
        SelectedImapOption = EncryptionOptions.First(o => o.Value == ImapEncryption);
        SelectedSmtpOption = EncryptionOptions.First(o => o.Value == SmtpEncryption);
    }

    /// <summary>Auto-populate IMAP/SMTP/username/display name from the email
    /// domain on every keystroke — until the user manually edits a field.</summary>
    partial void OnEmailAddressChanged(string value)
    {
        var at = value.IndexOf('@');
        if (at <= 0 || at == value.Length - 1) return;
        var domain = value[(at + 1)..].Trim();
        if (string.IsNullOrEmpty(domain)) return;

        _autoFilling = true;
        try
        {
            if (!_userEditedUsername)    Username = value;
            // Both IMAP and SMTP live on mail.{domain} for our hosting (fiksdit.com
            // and most cPanel-style providers). Gmail and Outlook.com have their own
            // servers; anything else the user edits — _userEditedXHost stops the autofill.
            var known = KnownServers(domain);
            if (!_userEditedImapHost)    ImapHost = known?.Imap ?? $"mail.{domain}";
            if (!_userEditedSmtpHost)
            {
                SmtpHost = known?.Smtp ?? $"mail.{domain}";
                if (known is not null) SetSmtp(known.Value.SmtpPort, known.Value.SmtpEnc);
            }
            if (!_userEditedDisplayName) DisplayName = char.ToUpper(value[0]) + value[1..at];
        }
        finally { _autoFilling = false; }
    }

    partial void OnDisplayNameChanged(string value) { if (!_autoFilling) _userEditedDisplayName = true; }
    partial void OnUsernameChanged(string value)    { if (!_autoFilling) _userEditedUsername = true; }
    partial void OnImapHostChanged(string value)    { if (!_autoFilling) _userEditedImapHost = true; }
    partial void OnSmtpHostChanged(string value)    { if (!_autoFilling) _userEditedSmtpHost = true; }

    public async Task<Result<bool>> TestAsync(string password, CancellationToken ct = default)
    {
        TestStatus = TestStatus.Testing;
        TestMessage = "Connecting…";

        var account = ToAccount();
        var result = await _imap.TestConnectionAsync(account, password, ct);

        if (result is Result<bool>.Ok)
        {
            TestStatus = TestStatus.Ok;
            TestMessage = "Connection OK";
        }
        else if (result is Result<bool>.Fail f)
        {
            TestStatus = TestStatus.Failed;
            TestMessage = f.Error;
        }
        return result;
    }

    /// <summary>Public mail services whose servers aren't mail.{domain}.</summary>
    internal static (string Imap, string Smtp, int SmtpPort, MailEncryption SmtpEnc)? KnownServers(string domain) =>
        domain.ToLowerInvariant() switch
        {
            "gmail.com" or "googlemail.com" =>
                ("imap.gmail.com", "smtp.gmail.com", 465, MailEncryption.SslTls),
            "outlook.com" or "hotmail.com" or "live.com" or "msn.com" =>
                ("outlook.office365.com", "smtp-mail.outlook.com", 587, MailEncryption.StartTls),
            _ => null,
        };

    private void SetSmtp(int port, MailEncryption enc)
    {
        SmtpPort = port;
        SelectedSmtpOption = EncryptionOptions.First(o => o.Value == enc);
    }

    /// <summary>
    /// Fill the form from a completed Microsoft / Google sign-in: the address it
    /// was for, that provider's servers, and the OAuth login method.
    /// </summary>
    public void ApplySignIn(MailSignInResult signIn)
    {
        AuthMethod = signIn.Method;
        EmailAddress = signIn.EmailAddress;   // runs the autofill above
        if (!_userEditedDisplayName && !string.IsNullOrWhiteSpace(signIn.DisplayName))
        {
            _autoFilling = true;
            try { DisplayName = signIn.DisplayName!; } finally { _autoFilling = false; }
        }
        Username = signIn.EmailAddress;
        if (signIn.Method == MailAuthMethod.Microsoft)
        {
            // Covers Microsoft 365 work addresses too, not only outlook.com.
            ImapHost = "outlook.office365.com";
            SmtpHost = "smtp-mail.outlook.com";
            SetSmtp(587, MailEncryption.StartTls);
        }
        else
        {
            ImapHost = "imap.gmail.com";
            SmtpHost = "smtp.gmail.com";
            SetSmtp(465, MailEncryption.SslTls);
        }
        ImapPort = 993;
        SelectedImapOption = EncryptionOptions.First(o => o.Value == MailEncryption.SslTls);
    }

    /// <summary>Back to a password account after a sign-in that didn't work out.</summary>
    public void ClearSignIn() => AuthMethod = MailAuthMethod.Password;

    public Account ToAccount()
    {
        var initials = MakeInitials(string.IsNullOrWhiteSpace(DisplayName) ? EmailAddress : DisplayName);
        return new Account
        {
            Id = string.IsNullOrEmpty(EmailAddress) ? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N"),
            DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? EmailAddress : DisplayName,
            EmailAddress = EmailAddress,
            Initials = initials,
            Color = "#3A6FF8",
            Status = AccountStatus.Offline,
            ImapHost = ImapHost,
            ImapPort = ImapPort,
            ImapEncryption = ImapEncryption,
            SmtpHost = SmtpHost,
            SmtpPort = SmtpPort,
            SmtpEncryption = SmtpEncryption,
            Username = string.IsNullOrWhiteSpace(Username) ? EmailAddress : Username,
            SyncSettings = SyncSettings,
            AuthMethod = AuthMethod,
        };
    }

    private static string MakeInitials(string s) => Monogram.From(s);
}
