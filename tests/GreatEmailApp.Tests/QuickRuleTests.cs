// FILE: tests/GreatEmailApp.Tests/QuickRuleTests.cs
// Created: 2026-12-21 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: two "Folder: X" rules for one folder (FIX-2026-12-30-005).
//
// P2-1i: right-click → Create rule. Subject cleaning, where the rule lands,
// and that the rule built really matches the email (and its siblings).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;

namespace GreatEmailApp.Tests;

public class QuickRuleTests
{
    private static Message Msg(string email, string subject, string name = "N") =>
        new() { Id = "1", AccountId = "a1", FolderId = "INBOX", Sender = name, SenderEmail = email, Subject = subject };

    [Theory]
    [InlineData("Daily Report for Fiks'd IT on December 13, 2026", "Daily Report for Fiks'd IT")]
    [InlineData("RE: Fw: Daily Report for Fiks'd IT on December 13, 2026", "Daily Report for Fiks'd IT")]
    [InlineData("Invoice #: 10447 Received on 12-17-2026 by FSS", "Invoice … Received … FSS")]
    [InlineData("Your MobileSentrix sign-in code", "Your MobileSentrix sign-in code")]
    public void CleanSubject_DropsPrefixesDatesAndIds(string subject, string expected) =>
        Assert.Equal(expected, QuickRule.CleanSubject(subject));

    [Fact]
    public void SubjectRule_MatchesTomorrowsEmail_NotOthers()
    {
        var all = new List<MailRule>();
        var m = Msg("noreply@joinhomebase.com", "Daily Report for Fiks'd IT on December 13, 2026");
        var c = new QuickRuleChoice(QuickWho.Subject, QuickRule.CleanSubject(m.Subject), false,
            "INBOX.Homebase", false, false, true, false);
        QuickRule.Apply(all, m, c);
        var rule = Assert.Single(all);
        Assert.True(RulesEngine.Matches(rule, Msg("x@y.com", "Daily Report for Fiks'd IT on December 14, 2026")));
        Assert.False(RulesEngine.Matches(rule, Msg("x@y.com", "Weekly Report for Fiks'd IT")));
        Assert.Equal(RuleAction.MarkRead, rule.Actions[0].Type);   // marks before the move
        Assert.Equal(RuleAction.MoveToFolder, rule.Actions[^1].Type);
    }

    [Fact]
    public void InvoiceSubject_PiecesMatchAnyInvoiceNumber()
    {
        var all = new List<MailRule>();
        var m = Msg("notify@quickbase.com", "Invoice #: 10447 Received on 12-17-2026 by FSS");
        QuickRule.Apply(all, m, new QuickRuleChoice(QuickWho.Subject, QuickRule.CleanSubject(m.Subject), true,
            null, true, false, false, false));
        var rule = Assert.Single(all);
        Assert.True(RulesEngine.Matches(rule, Msg("notify@quickbase.com", "Invoice #: 10512 Received on 01-02-2027 by FSS")));
        Assert.False(RulesEngine.Matches(rule, Msg("other@x.com", "Invoice #: 10512 Received on 01-02-2027 by FSS"))); // only from this sender
    }

    [Fact]
    public void PlainMoveOfDomain_JoinsFolderRule()
    {
        var all = new List<MailRule>();
        var r = QuickRule.Apply(all, Msg("orders@mail.ebay.com", "Your order"),
            new QuickRuleChoice(QuickWho.Domain, "", false, "INBOX.Orders", false, false, false, false));
        Assert.True(r.JoinedFolderRule);
        var rule = Assert.Single(all);
        Assert.Equal("Folder: Orders", rule.Name);
        Assert.Equal("ebay.com", rule.Conditions.Single().Value);
    }

    [Fact]
    public void PlainMove_ReturnsTheRuleHoldingTheSender_NotAnotherForThatFolder()
    {
        // FIX-2026-12-30-005: a match-all "Folder: Ads" rule can't take a second
        // sender, so a new rule is made; its id must come back, not the old one's.
        var all = new List<MailRule> { new() { Id = "old", Name = "Folder: Ads", AccountId = "a1", Match = RuleMatch.All,
            Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = "nobody@z.com" } },
            Actions = { new RuleActionItem { Type = RuleAction.MoveToFolder, Value = "INBOX.Ads" } } } };
        var m = Msg("ads@vendor.com", "Sale");
        var r = QuickRule.Apply(all, m, new QuickRuleChoice(QuickWho.Sender, "", false, "INBOX.Ads", false, false, false, false));
        Assert.True(RulesEngine.Matches(all.Single(x => x.Id == r.RuleId), m));
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void NewRule_GoesAboveTheCatchAllThatWouldStopIt()
    {
        var catchAll = new MailRule
        {
            Id = "c", Name = "Federated: everything else", AccountId = "a1", Match = RuleMatch.Any, StopOnMatch = true,
            Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.EndsWith, Value = "@federatedservice.com" } },
            Actions = { new RuleActionItem { Type = RuleAction.MoveToFolder, Value = "INBOX.Federated" } },
        };
        var all = new List<MailRule> { new() { Id = "x", Name = "other", AccountId = "a1",
            Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = "nobody@z.com" } },
            Actions = { new RuleActionItem { Type = RuleAction.MarkRead } } }, catchAll };
        var m = Msg("mmartyniuk@federatedservice.com", "Technician Needed");
        QuickRule.Apply(all, m, new QuickRuleChoice(QuickWho.Sender, "", false,
            "INBOX.Federated.Mara Martyniuk", true, false, false, false));
        Assert.Equal(new[] { "x", all[1].Id, "c" }, all.Select(r => r.Id));
        Assert.Equal(0, QuickRule.FirstMatchIndex(all.Skip(1).ToList(), m)); // the new rule now catches it first
    }

    [Fact]
    public void Trash_OverridesMove_AndNothingChosen_Throws()
    {
        var all = new List<MailRule>();
        QuickRule.Apply(all, Msg("a@b.com", "s"), new QuickRuleChoice(QuickWho.Sender, "", false, "INBOX.X", false, false, false, true));
        Assert.Equal(RuleAction.Delete, all.Single().Actions.Single().Type);
        Assert.Throws<ArgumentException>(() => QuickRule.Apply(all, Msg("a@b.com", "s"),
            new QuickRuleChoice(QuickWho.Sender, "", false, null, false, false, false, false)));
    }
}
