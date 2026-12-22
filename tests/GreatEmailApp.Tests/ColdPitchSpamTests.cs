// FILE: tests/GreatEmailApp.Tests/ColdPitchSpamTests.cs
// Created: 2026-12-22 | Revised: 2026-12-22 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// FIX-2026-12-22-001: cold pitches that pose as nothing. Unsigned mail from an
// unknown company, a fake "Re:", and loan / follower pitch words each add 40;
// two together are spam. The first two cases reached the owner's Inbox.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class ColdPitchSpamTests
{
    private static readonly SpamFilter Filter = new();

    private static SpamContext Ctx(params string[] knownDomains) => new(
        new HashSet<string> { "jreed@fiksdit.com" },
        new HashSet<string> { "fiksdit.com" },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "james", "reed" },
        d => knownDomains.Contains(d));

    private static Message M(string name, string email, string subject, string preview,
        bool? reply, bool? dkim)
    {
        var m = Make.Msg(name, email, subject, preview);
        m.IsReply = reply;
        m.DkimSigned = dkim;
        return m;
    }

    [Fact]
    public void FakeReply_CapitalPitch_Unsigned_IsSpam()
    {
        var m = M("Melissa Whitmore", "h.melissa.hartley@shieldsmartnetwork.co", "Re: James, quick question",
            "James, does your business need capital? I can send over what you qualify for.", reply: false, dkim: false);
        var v = Filter.Classify(m, new SpamFilterConfig(), Ctx());
        Assert.Equal(SpamKind.Spam, v.Kind);
        Assert.Contains(v.Reasons, r => r.Contains("isn't a reply"));
        Assert.Contains(v.Reasons, r => r.Contains("no DKIM"));
    }

    [Fact]
    public void FollowersPitch_Unsigned_IsSpam()
    {
        var m = M("Paisley Delgado", "paisley.delgado@thetrendgramconnect.co", "your followers",
            "Hi, loving the content you're putting out on your instagram.", reply: false, dkim: false);
        Assert.Equal(SpamKind.Spam, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void LineOfCredit_Unsigned_IsSpam()
    {
        var m = M("Brad Cruz", "brad.cruz@myweebusiness.co", "Access your line of credit !", "", reply: false, dkim: false);
        Assert.Equal(SpamKind.Spam, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void UnsignedAlone_IsOnlySuspicious()
    {
        var m = M("Jim Parts", "jim@batterynetwork.org", "Quote for 12 batteries", "Here is the quote you asked for.",
            reply: false, dkim: false);
        Assert.Equal(SpamKind.Suspicious, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void KnownCompany_Unsigned_FakeReply_IsClean()
    {
        // Federated mail is often unsigned; they're a company the user knows.
        var m = M("Mara Martyniuk", "mmartyniuk@federatedservice.com", "Re: Technician needed", "",
            reply: false, dkim: false);
        Assert.Equal(SpamKind.Clean, Filter.Classify(m, new SpamFilterConfig(), Ctx("federatedservice.com")).Kind);
    }

    [Fact]
    public void EbayMemberRe_NoReplyHeaders_NotFakeReply()
    {
        var m = M("buyer", "usak22_kr3228rafg@members.ebay.com", "Re: fiksdit sent a message about New Dell Inspiron",
            "", reply: false, dkim: true);
        Assert.DoesNotContain(Filter.Classify(m, new SpamFilterConfig(), Ctx()).Reasons, r => r.Contains("isn't a reply"));
    }

    [Fact]
    public void OwnDomain_IsExempt()
    {
        var m = M("Fiks'd IT", "info@fiksdit.com", "Re: your repair request", "", reply: false, dkim: false);
        Assert.Equal(SpamKind.Clean, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void Unknown_HeadersNotFetched_NoChecks()
    {
        // Cache rows and search hits have null: the checks must not guess.
        var m = M("Someone", "a@newco.co", "Re: hello", "", reply: null, dkim: null);
        var reasons = Filter.Classify(m, new SpamFilterConfig(), Ctx()).Reasons;
        Assert.DoesNotContain(reasons, r => r.Contains("isn't a reply") || r.Contains("no DKIM"));
    }

    [Fact]
    public void RealReply_WithHeaders_NotFakeReply()
    {
        var m = M("Customer", "pat@someplace.com", "Re: your quote", "", reply: true, dkim: true);
        Assert.Equal(SpamKind.Clean, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    // ---- what counts as a real reply (ImapService.IsRealReply) ----

    [Fact]
    public void ReplyToOwnEarlierPitch_IsNotARealReply() =>
        Assert.False(GreatEmailApp.Core.Services.ImapService.IsRealReply(
            "<01a29905-040d-76ee-9093-051abfd11dd2@shieldsmartnetwork.co>",
            "<01a29905-040d-76ee-9093-051abfd11dd2@shieldsmartnetwork.co>",
            "h.melissa.hartley@shieldsmartnetwork.co"));

    [Fact]
    public void ReplyToUsersMessage_IsARealReply() =>
        Assert.True(GreatEmailApp.Core.Services.ImapService.IsRealReply(
            "<abc123@mail.fiksdit.com>", null, "pat@someplace.com"));

    [Fact]
    public void ThreadWithAnotherParty_IsARealReply() =>
        Assert.True(GreatEmailApp.Core.Services.ImapService.IsRealReply(
            "<x1@someplace.com>", "<y2@mail.gmail.com> <x1@someplace.com>", "pat@someplace.com"));

    [Fact]
    public void NoReplyHeaders_IsNotARealReply() =>
        Assert.False(GreatEmailApp.Core.Services.ImapService.IsRealReply(null, null, "pat@someplace.com"));
}
