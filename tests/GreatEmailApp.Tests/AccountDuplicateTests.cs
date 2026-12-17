// FILE: tests/GreatEmailApp.Tests/AccountDuplicateTests.cs
// Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// One account per email address (FIX-2026-12-17-004): Add Account looks the
// address up with Account.FindByEmail before saving.

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Tests;

public class AccountDuplicateTests
{
    private static readonly Account[] Roster =
    {
        new() { Id = "a1", DisplayName = "Pam", EmailAddress = "pam@fiksdit.com" },
        new() { Id = "a2", DisplayName = "Pam Gmail", EmailAddress = "pam@gmail.com" },
    };

    [Theory]
    [InlineData("pam@fiksdit.com")]
    [InlineData("PAM@Fiksdit.com")]
    [InlineData("  pam@fiksdit.com ")]
    public void FindByEmail_MatchesSameAddress_IgnoringCaseAndSpaces(string typed) =>
        Assert.Equal("a1", Account.FindByEmail(Roster, typed)?.Id);

    [Theory]
    [InlineData("pam@hotmail.com")]
    [InlineData("pam@fiksdit.co")]
    [InlineData("")]
    [InlineData(null)]
    public void FindByEmail_NoMatch_ForOtherOrEmptyAddress(string? typed) =>
        Assert.Null(Account.FindByEmail(Roster, typed));
}
