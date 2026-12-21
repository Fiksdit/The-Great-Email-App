// FILE: tests/GreatEmailApp.Tests/RuleLearningTests.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// P2-1h: learn "sender → folder" rules from where the owner already files
// mail (FolderRuleLearner), learn as you go (FilingLearner), and the shared
// folder-rule code both use (FolderRuleBook).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class RuleLearningTests
{
    private const string Acct = "a1";
    private static readonly HashSet<string> Own = new(StringComparer.OrdinalIgnoreCase) { "fiksdit.com" };

    private static IEnumerable<FolderSender> N(int n, string folder, string email, string name = "") =>
        Enumerable.Range(0, n).Select(_ => new FolderSender(folder, name, email));

    private static MailRule MoveRule(string folder, params string[] froms) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Name = "r", AccountId = Acct, Match = RuleMatch.Any,
        Conditions = froms.Select(f => new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = f }).ToList(),
        Actions = new() { new() { Type = RuleAction.MoveToFolder, Value = folder } },
    };

    // ---- FolderRuleLearner ----

    [Fact]
    public void SenderFiledInOneFolder_IsProposed_AsCompanyDomain()
    {
        var s = N(5, "INBOX.Vendors.Creality", "news@send.store.creality.com", "Creality")
            .Concat(N(2, "INBOX", "news@send.store.creality.com"));
        var p = Assert.Single(FolderRuleLearner.Propose(Acct, s, new List<MailRule>(), Own));
        Assert.Equal("creality.com", p.Entry);
        Assert.Equal("INBOX.Vendors.Creality", p.FolderPath);
        Assert.Equal(5, p.FiledCount);
        Assert.Equal(2, p.InboxCount);
    }

    [Fact]
    public void TooFew_OrSpreadAcrossFolders_NotProposed()
    {
        var few = N(2, "INBOX.A", "x@few.com");
        var spread = N(3, "INBOX.A", "y@spread.com").Concat(N(3, "INBOX.B", "y@spread.com"));
        Assert.Empty(FolderRuleLearner.Propose(Acct, few.Concat(spread), new List<MailRule>(), Own));
    }

    [Fact]
    public void AlreadyCoveredByARule_NotProposed()
    {
        var s = N(4, "INBOX.Vendors.Valor", "lily@valorcomm.com");
        var rules = new List<MailRule> { MoveRule("INBOX.Vendors.Valor", "valorcomm.com") };
        Assert.Empty(FolderRuleLearner.Propose(Acct, s, rules, Own));
    }

    [Fact]
    public void RuleWithSubjectCondition_DoesNotCountAsCover()
    {
        // "Federated: Required Action" (From + Subject) only catches some mail.
        var r = MoveRule("INBOX.Federated.Required Action", "federatedservice.com");
        r.Match = RuleMatch.All;
        r.Conditions.Add(new RuleCondition { Field = RuleField.Subject, Op = RuleOp.Contains, Value = "required action" });
        Assert.Null(FolderRuleBook.CoveringRule(new[] { r }, Acct, "", "x@federatedservice.com"));
    }

    [Fact]
    public void GmailAndOwnDomain_ProposedPerAddress()
    {
        var s = N(3, "INBOX.Family", "mom@gmail.com").Concat(N(3, "INBOX.Friends", "bob@gmail.com"))
            .Concat(N(3, "INBOX.Reports", "info@fiksdit.com"));
        var entries = FolderRuleLearner.Propose(Acct, s, new List<MailRule>(), Own).Select(p => p.Entry).ToList();
        Assert.Contains("mom@gmail.com", entries);
        Assert.Contains("bob@gmail.com", entries);
        Assert.Contains("info@fiksdit.com", entries);
        Assert.DoesNotContain("gmail.com", entries);
    }

    [Fact]
    public void CompanySplitAcrossFolders_FallsBackToEachAddress()
    {
        var s = N(4, "INBOX.Federated.Travis", "tmalone@fed.com").Concat(N(4, "INBOX.Federated.Cheryl", "cbuist@fed.com"));
        var entries = FolderRuleLearner.Propose(Acct, s, new List<MailRule>(), Own).Select(p => p.Entry).ToList();
        Assert.Equal(new[] { "cbuist@fed.com", "tmalone@fed.com" }, entries.OrderBy(e => e));
    }

    [Fact]
    public void SpamSentTrashAndReviewFolders_AreIgnored()
    {
        var s = N(5, "INBOX.All Spam.TGEA", "x@junk.com").Concat(N(5, "INBOX.Sent", "y@a.com"))
            .Concat(N(5, "INBOX.Trash", "z@b.com")).Concat(N(5, "INBOX.All Spam.Needs Reviewed", "w@c.com"));
        Assert.Empty(FolderRuleLearner.Propose(Acct, s, new List<MailRule>(), Own));
    }

    [Fact]
    public void SendersWithInboxMail_ListedFirst()
    {
        var s = N(9, "INBOX.A", "a@big.com").Concat(N(3, "INBOX.B", "b@small.com")).Concat(N(1, "INBOX", "b@small.com"));
        var list = FolderRuleLearner.Propose(Acct, s, new List<MailRule>(), Own);
        Assert.Equal("small.com", list[0].Entry);
    }

    // ---- FolderRuleBook.AddSenders ----

    [Fact]
    public void AddSenders_CreatesOneFolderRule_ThenAppendsToIt()
    {
        var all = new List<MailRule>();
        FolderRuleBook.AddSenders(all, Acct, "INBOX.Vendors.Valor", new[] { "valorcomm.com" });
        var added = FolderRuleBook.AddSenders(all, Acct, "INBOX.Vendors.Valor", new[] { "valorcomm.com", "valor.net" });
        var r = Assert.Single(all);
        Assert.Equal("Folder: Valor", r.Name);
        Assert.Equal(new[] { "valor.net" }, added);
        Assert.Equal(2, r.Conditions.Count);
        Assert.True(r.StopOnMatch);
        Assert.True(FolderRuleBook.RuleMatchesSender(r, "Lily", "lily@valorcomm.com"));
    }

    // ---- FilingLearner ----

    private static FilingLearner NewLearner() =>
        new(Path.Combine(Path.GetTempPath(), "tgea-filing-" + Guid.NewGuid().ToString("N") + ".json"));

    [Fact]
    public void SecondFiling_Offers_AndNeverStopsIt()
    {
        var l = NewLearner();
        var rules = new List<MailRule>();
        var sender = new[] { ("Creality", "news@creality.com") };
        Assert.Null(l.NoteFiled(Acct, "INBOX.Vendors.Creality", sender, rules, Own));
        var offer = l.NoteFiled(Acct, "INBOX.Vendors.Creality", sender, rules, Own);
        Assert.NotNull(offer);
        Assert.Equal("creality.com", offer!.Entry);

        l.Never(offer);
        Assert.Null(l.NoteFiled(Acct, "INBOX.Vendors.Creality", sender, rules, Own));
        Assert.Null(l.NoteFiled(Acct, "INBOX.Vendors.Creality", sender, rules, Own));
    }

    [Fact]
    public void NotNow_StartsCountAgain_AndTrashIsNeverLearned()
    {
        var l = NewLearner();
        var rules = new List<MailRule>();
        var two = new[] { ("A", "a@x.com"), ("A", "a@x.com") };
        var offer = l.NoteFiled(Acct, "INBOX.X", two, rules, Own);
        Assert.NotNull(offer);
        l.Reset(offer!);
        Assert.Null(l.NoteFiled(Acct, "INBOX.X", new[] { ("A", "a@x.com") }, rules, Own));
        Assert.Null(l.NoteFiled(Acct, "INBOX.Trash", two, rules, Own));
    }

    [Fact]
    public void CoveredSender_NeverOffered()
    {
        var l = NewLearner();
        var rules = new List<MailRule> { MoveRule("INBOX.X", "x.com") };
        Assert.Null(l.NoteFiled(Acct, "INBOX.X", new[] { ("A", "a@x.com"), ("A", "a@x.com") }, rules, Own));
    }
}
