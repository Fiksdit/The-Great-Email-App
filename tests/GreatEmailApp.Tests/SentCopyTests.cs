// FILE: tests/GreatEmailApp.Tests/SentCopyTests.cs
// Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Gmail and Outlook.com / Microsoft 365 file sent mail themselves, so the app
// must not append a second copy to Sent; every other server still gets one.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class SentCopyTests
{
    private static Account WithSmtp(string host) => new()
    {
        Id = "a1", DisplayName = "Test", EmailAddress = "test@example.com", SmtpHost = host,
    };

    [Theory]
    [InlineData("smtp.gmail.com")]
    [InlineData("SMTP.Gmail.com")]
    [InlineData("smtp-mail.outlook.com")]
    [InlineData("smtp.office365.com")]
    [InlineData(" smtp.gmail.com. ")]
    public void ServerSavesSentCopy_True_ForGmailAndMicrosoft(string host) =>
        Assert.True(ImapService.ServerSavesSentCopy(WithSmtp(host)));

    [Theory]
    [InlineData("mail.fiksdit.com")]
    [InlineData("smtp.mail.yahoo.com")]
    [InlineData("")]
    public void ServerSavesSentCopy_False_ForOtherServers(string host) =>
        Assert.False(ImapService.ServerSavesSentCopy(WithSmtp(host)));
}
