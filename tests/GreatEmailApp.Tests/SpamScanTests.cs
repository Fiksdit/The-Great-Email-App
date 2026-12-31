// FILE: tests/GreatEmailApp.Tests/SpamScanTests.cs
// Created: 2026-12-31 | Revised: 2026-12-31 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// FIX-2026-12-31-001: what the 2026-12-31 spam scan found. Own-domain phishing,
// "Hi ," mass mail, a Gmail account making gmail.com "the user's own company",
// and two filter layers that each nearly caught the same email.
// FIX-2026-12-31-002: a customer's email and GitHub notices went to spam.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class SpamScanTests
{
    private static readonly SpamFilter Filter = new();

    private static SpamContext Ctx(params string[] knownDomains) => new(
        new HashSet<string> { "jreed@fiksdit.com", "someone@gmail.com" },
        new HashSet<string> { "fiksdit.com", "gmail.com" },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "james", "reed" },
        d => knownDomains.Contains(d));

    private static SpamVerdict Judge(Message m, params string[] known) =>
        Filter.Classify(m, new SpamFilterConfig(), Ctx(known));

    // ----- The user's own domain as the sender name ----- //

    [Theory]
    [InlineData("fiksdit.com", "edna@stroelife.com")]
    [InlineData("Office Teams | fiksdit.com", "officeteams-info@vermail.com")]
    public void OwnDomainAsName_FromElsewhere_IsSpam(string name, string email) =>
        Assert.Equal(SpamKind.Spam, Judge(Make.Msg(name, email, "Password notice", "Keep your current one")).Kind);

    [Theory]
    [InlineData("fiksdit.com", "orders@fiksdit.com")]         // really from there
    [InlineData("fiksdit.com", "noreply@repairshopr.com")]    // a service that sends for companies
    [InlineData("Fiks'd IT", "news@somewhere.example")]       // the business name isn't the domain
    [InlineData("notfiksdit.com", "a@notfiksdit.com")]        // a different domain
    [InlineData("pat@gmail.com", "pat@pats-shop.example")]    // a shared provider is nobody's own domain
    public void OwnDomainCheck_LeavesOthersAlone(string name, string email) =>
        Assert.DoesNotContain(Judge(Make.Msg(name, email, "Hello", "Text")).Reasons, r => r.StartsWith("Sender name claims"));

    [Fact]
    public void OwnDomainAsName_FromAKnownCompany_IsNotFlagged() =>
        Assert.NotEqual(SpamKind.Spam, Judge(Make.Msg("fiksdit.com", "alerts@myhost.example", "Backup done", "Text"), "myhost.example").Kind);

    [Fact]
    public void DotComInTheName_DoesNotMatchEveryDotComAddress()
    {
        Assert.Contains(Judge(Make.Msg("Bargains.com", "edna@stroelife.com", "Hello", "Text")).Reasons,
            r => r.StartsWith(SpamFilter.NameMismatchReasonPrefix));
        Assert.DoesNotContain(Judge(Make.Msg("Newegg.com", "info@newegg.com", "Shipped", "Text")).Reasons,
            r => r.StartsWith(SpamFilter.NameMismatchReasonPrefix));
    }

    // ----- "Hi ," ----- //

    [Fact]
    public void BlankGreeting_Unsigned_IsSpam()
    {
        var m = Make.Msg("Priscilla Quillman", "priscilla.quillman@pearlmont.co", "Approval Granted",
            "Hi , Would it be possible for me to send over the total amount and terms?");
        m.DkimSigned = false;
        Assert.Equal(SpamKind.Spam, Judge(m).Kind);
    }

    [Theory]
    [InlineData("Hi , quick question", true)]
    [InlineData("Hi, quick question", false)]
    [InlineData("Hi James, quick question", false)]
    [InlineData("I said hi , then left", false)]
    public void BlankGreeting_OnlyAMissingNameCounts(string preview, bool flagged)
    {
        var v = Judge(Make.Msg("Pat Shop", "pat@shop.example", "Question", preview));
        Assert.Equal(flagged, v.Reasons.Any(r => r.StartsWith("Greeting has no name")));
        Assert.NotEqual(SpamKind.Spam, v.Kind); // supporting only
    }

    [Fact]
    public void BlankGreeting_FromAKnownCompany_IsIgnored() =>
        Assert.Equal(SpamKind.Clean, Judge(Make.Msg("Pat Shop", "pat@shop.example", "Question", "Hi , quick question"), "shop.example").Kind);

    // ----- Good mail that was caught ----- //

    [Fact]
    public void GitHubThread_IsNotSpam()
    {
        var m = Make.Msg("BambulabRobot", "notifications@github.com", "Re: [bambulab/BambuStudio] Slow Updating (Issue #9546)", "Closed");
        m.IsReply = false;
        Assert.Equal(SpamKind.Clean, Judge(m).Kind);
    }

    [Theory]
    [InlineData("pat@gmail.com", "A couple weeks ago I brought in my Nintendo Switch OLED", true)]
    [InlineData("pat@hotmail.com", "I got a notification that the part was in for my phone repair", true)]
    [InlineData("pat@gmail.com", "If my iPad 2's charging port is broken, can you fix that?", true)]
    [InlineData("pat@gmail.com", "I built a new version of your site in the last week", false)]
    [InlineData("pat@agency.example", "I love my phone, and I sell ads", false)]  // not a personal mailbox
    public void OwnDeviceMail_IsPeopleOnPersonalMailboxes(string email, string preview, bool customer) =>
        Assert.Equal(customer, SpamFilter.IsOwnDeviceMail(Make.Msg("Pat", email, "Question", preview)));

    // ----- Engine ----- //

    private static (SpamFilterEngine Engine, IImapService Imap, string Path) Engine(SpamLearningModel? model, params Account[] accounts)
    {
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["SetSeenAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        fake.Handlers["MoveToNamedPathAsync"] = _ => Task.FromResult<Result<string>>(Result.Ok("INBOX.All Spam.TGEA"));
        var path = Path.Combine(Path.GetTempPath(), $"tgea-test-model-{Guid.NewGuid():N}.json");
        model?.Save(path);
        var store = new MemSpamStore(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } });
        return (new SpamFilterEngine(store, new SpamFilter(), new MemAccountStore(accounts),
            new MemCredentialStore(), svc, new IdlePoller(), path), svc, path);
    }

    private static async Task<int> Caught(SpamFilterEngine engine, Account account, Message m) =>
        ((Result<SpamFilterResult>.Ok)await engine.ApplyAsync(account, "INBOX", new[] { m })).Value.Filtered;

    [Fact]
    public async Task AddingAGmailAccount_DoesNotExemptEveryGmailSender()
    {
        var work = Make.Account("jreed@fiksdit.com");
        Message Pitch()
        {
            var m = Make.Msg("Some Lender", "pitch@gmail.com", "Re: your line of credit", "Quick one", id: "7");
            m.IsReply = false;
            return m;
        }
        Assert.Equal(1, await Caught(Engine(null, work).Engine, work, Pitch()));
        Assert.Equal(1, await Caught(Engine(null, work, Make.Account("someone@gmail.com")).Engine, work, Pitch()));
    }

    [Fact]
    public void LearnedBar_IsLowerOnlyForMailTheKeywordChecksSuspect()
    {
        var cfg = new SpamFilterConfig { LearningThreshold = 16 };
        Assert.Equal(16, SpamFilterEngine.LearnedBar(cfg, 0));
        Assert.Equal(16, SpamFilterEngine.LearnedBar(cfg, 34));
        Assert.Equal(12, SpamFilterEngine.LearnedBar(cfg, 35));
    }

    [Fact]
    public async Task TwoNearMisses_TogetherAreSpam()
    {
        // Three words seen only in spam: 3 x ln(100.5 / 0.5) = 15.9, between 12 and 16.
        var own = new HashSet<string> { "fiksdit.com" };
        var model = new SpamLearningModel();
        for (var i = 0; i < 100; i++)
        {
            model.Learn(Make.Msg("", "a@one.example", "alpha bravo charlie", ""), true, own);
            model.Learn(Make.Msg("", "b@two.example", "invoice parts order", ""), false, own);
        }
        model.MarkTrained();
        var work = Make.Account("jreed@fiksdit.com");
        var (engine, imap, path) = Engine(model, work);
        try
        {
            var plain = Make.Msg("Newshop", "info@newshop.test", "alpha bravo charlie", "", id: "1");
            var suspect = Make.Msg("Newshop", "info@newshop.test", "alpha bravo charlie", "", id: "2");
            suspect.DkimSigned = false; // 40 points: suspicious on its own
            Assert.InRange(engine.Explain(plain).LearnedScore!.Value, 12.1, 15.99);
            Assert.Equal(0, await Caught(engine, work, plain));
            Assert.Equal(1, await Caught(engine, work, suspect));
            Assert.Equal(12, engine.Explain(suspect).LearnedThreshold);

            // A customer's own device: the learning filter stays out of it.
            model.Learn(Make.Msg("", "a@one.example", "delta echo", ""), true, own, weight: 100);
            model.Save(path);
            var again = new SpamFilterEngine(new MemSpamStore(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } }),
                new SpamFilter(), new MemAccountStore(work), new MemCredentialStore(), imap, new IdlePoller(), path);
            Assert.Equal(1, await Caught(again, work, Make.Msg("Pat", "pat@gmail.com", "alpha bravo charlie delta echo", "", id: "3")));
            Assert.Equal(0, await Caught(again, work, Make.Msg("Pat", "pat@gmail.com", "alpha bravo charlie delta echo", "my phone", id: "4")));
        }
        finally { File.Delete(path); }
    }
}
