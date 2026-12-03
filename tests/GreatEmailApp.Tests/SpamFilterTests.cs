// FILE: tests/GreatEmailApp.Tests/SpamFilterTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// SpamFilter.Classify — keyword/heuristic layer, including the
// brand-impersonation check (FIX-2026-12-02-002).

using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class SpamFilterTests
{
    private static readonly SpamFilter Filter = new();

    [Theory]
    [InlineData("DocuSign", "support@shutterlyperfect.net")]
    [InlineData("SSA Document Services", "AccountOnlineSevice@info.net")]
    [InlineData("U.S. Postal", "postal@btrzt.com")]
    [InlineData("Google Review - Black Friday 24 Hours", "x@mails.renppl.co")]
    [InlineData("Netflix", "info@netfIix.com")]
    public void BrandFromWrongDomain_IsSpam(string name, string email)
    {
        var v = Filter.Classify(Make.Msg(name, email), new SpamFilterConfig());
        Assert.Equal(SpamKind.Spam, v.Kind);
        Assert.Contains(v.Reasons, r => r.StartsWith("Sender name claims", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Microsoft 365", "Microsoft365@emailnotifications.microsoft.com")]
    [InlineData("Microsoft Teams", "noreply@teams.mail.microsoft")]
    [InlineData("Amazon.com", "shipment-tracking@amazon.com")]
    [InlineData("Amazon.com Store Card Customer Service", "x@mail.synchronybank.com")]
    [InlineData("PayPal Credit", "x@emails.synchrony.com")]
    [InlineData("Amazon Business World Elite Mastercard", "x@feedback.usbank.com")]
    [InlineData("USPS Discover", "uspsdiscover@getmore.usps.com")]
    [InlineData("FedEx Tracking", "TrackingUpdates@fedex.com")]
    public void BrandFromOwnDomain_IsNotImpersonation(string name, string email) =>
        Assert.Null(SpamFilter.ImpersonatedBrand(Make.Msg(name, email)));

    [Theory]
    [InlineData("Jim Norton", "jim@norton-plumbing.com")]
    [InlineData("Chase Miller", "chase@miller.com")]
    [InlineData("Applebee's", "news@applebees.com")]
    [InlineData("Melissa Harris", "m@example.com")]
    public void NamesThatOnlyLookLikeBrands_AreIgnored(string name, string email) =>
        Assert.Null(SpamFilter.ImpersonatedBrand(Make.Msg(name, email)));

    [Fact]
    public void TrustedSender_ShortCircuitsBrandCheck()
    {
        var cfg = new SpamFilterConfig { TrustedSenders = { "support@shutterlyperfect.net" } };
        Assert.Equal(SpamKind.Clean, Filter.Classify(Make.Msg("DocuSign", "support@shutterlyperfect.net"), cfg).Kind);
    }

    [Fact]
    public void TrustedDomainEntry_Matches()
    {
        var cfg = new SpamFilterConfig { TrustedSenders = { "@petfolk.com" } };
        Assert.True(SpamFilter.IsTrustedSender("jay.phillips@petfolk.com", cfg));
        Assert.False(SpamFilter.IsTrustedSender("jay@notpetfolk.org", cfg));
    }

    [Fact]
    public void BlockedSender_IsSpam100() =>
        Assert.Equal(100, Filter.Classify(Make.Msg("X", "bad@spam.tk"),
            new SpamFilterConfig { BlockedSenders = { "@spam.tk" } }).Score);

    [Fact]
    public void PlainBusinessMail_IsNotSpam() =>
        Assert.NotEqual(SpamKind.Spam, Filter.Classify(
            Make.Msg("Jay Phillips", "jay.phillips@petfolk.com", subject: "Re: Liberty and Apollo Beach sites"),
            new SpamFilterConfig()).Kind);

    [Fact]
    public void TwoSubjectKeywords_CrossThreshold() =>
        Assert.Equal(SpamKind.Spam, Filter.Classify(
            Make.Msg("Elissa", "e@fund.com", subject: "Family office actively investing"), new SpamFilterConfig()).Kind);
}
