// FILE: src/GreatEmailApp.Core/Services/SmtpService.cs
// Created: 2026-04-30 | Revised: 2026-12-22 | Rev: 3
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 3: connects through ServerDialer: a hung connection is dialed again (FIX-2026-12-22-004).
// Rev 2: XOAUTH2 login for Microsoft / Google accounts (P3-4).

using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Models;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace GreatEmailApp.Core.Services;

public sealed class SmtpService : ISmtpService
{
    private readonly IMailTokenSource? _tokens;

    /// <param name="tokens">Access tokens for OAuth accounts; null = password accounts only.</param>
    public SmtpService(IMailTokenSource? tokens = null) => _tokens = tokens;

    public async Task<Result<bool>> SendAsync(
        Account account, string password, MimeMessage message,
        CancellationToken ct = default)
    {
        try
        {
            using var smtp = new SmtpClient { Timeout = 30_000 };
            var sec = MapEncryption(account.SmtpEncryption);
            // Same hung-connection retry as IMAP; nothing is sent until it's connected.
            var socket = await ServerDialer.DialAsync(account.SmtpHost, account.SmtpPort, ct).ConfigureAwait(false);
            await smtp.ConnectAsync(socket, account.SmtpHost, account.SmtpPort, sec, ct).ConfigureAwait(false);

            // Most servers want the bare mailbox name (the IMAP convention) — try
            // explicit Username first, fall back to the email address.
            var user = string.IsNullOrWhiteSpace(account.Username) ? account.EmailAddress : account.Username;
            if (MailAuthMethod.IsOAuth(account.AuthMethod))
            {
                var token = await MailAuthMethod.RequireAccessTokenAsync(_tokens, account, ct).ConfigureAwait(false);
                await smtp.AuthenticateAsync(new SaslMechanismOAuth2(user, token), ct).ConfigureAwait(false);
            }
            else
            {
                await smtp.AuthenticateAsync(user, password, ct).ConfigureAwait(false);
            }

            await smtp.SendAsync(message, ct).ConfigureAwait(false);
            await smtp.DisconnectAsync(true, ct).ConfigureAwait(false);
            return Result.Ok(true);
        }
        catch (Exception ex)
        {
            return Result.Fail<bool>(Sanitize(ex.Message), ex);
        }
    }

    private static SecureSocketOptions MapEncryption(MailEncryption e) => e switch
    {
        MailEncryption.SslTls   => SecureSocketOptions.SslOnConnect,
        MailEncryption.StartTls => SecureSocketOptions.StartTls,
        _                       => SecureSocketOptions.None,
    };

    /// <summary>Strip auth headers / passwords that some servers reflect back in error text.</summary>
    private static string Sanitize(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var lower = s.ToLowerInvariant();
        if (lower.Contains("password") || lower.Contains("auth"))
        {
            // Coarse filter — keep the first sentence, drop anything after a colon
            // that might echo credentials.
            var colon = s.IndexOf(':');
            if (colon > 0 && colon < 80) return s[..colon].Trim();
        }
        return s;
    }
}
