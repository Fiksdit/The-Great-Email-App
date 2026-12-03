// FILE: tests/GreatEmailApp.Tests/RulesMatchTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// RulesEngine.MatchOne — how a single rule condition reads a message.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;

namespace GreatEmailApp.Tests;

public class RulesMatchTests
{
    private static bool Match(RuleField field, RuleOp op, string value, Message m) =>
        RulesEngine.MatchOne(new RuleCondition { Field = field, Op = op, Value = value }, m);

    [Theory]
    [InlineData("newsletters@audible.com")]
    [InlineData("promo@email.newegg.com")]
    public void FromContains_CommaList_MatchesAnyEntry(string sender)
    {
        // FIX-2026-12-02-004: rule 7 "Folder: Vendor ads" never matched.
        var list = "marketing@mobilesentrix.com, newsletters@audible.com; promo@email.newegg.com";
        Assert.True(Match(RuleField.From, RuleOp.Contains, list, Make.Msg("Ads", sender)));
    }

    [Fact]
    public void FromContains_CommaList_NoEntryMatches_False() =>
        Assert.False(Match(RuleField.From, RuleOp.Contains, "a@x.com, b@y.com", Make.Msg("C", "c@z.com")));

    [Fact]
    public void Contains_WithoutCommas_StillNeedsEveryWord()
    {
        Assert.True(Match(RuleField.Subject, RuleOp.Contains, "order shipped",
            Make.Msg("S", "s@x.com", subject: "Your order has shipped")));
        Assert.False(Match(RuleField.Subject, RuleOp.Contains, "order shipped",
            Make.Msg("S", "s@x.com", subject: "Your order is confirmed")));
    }

    [Fact]
    public void Contains_QuotedPhrase_IsExact()
    {
        Assert.True(Match(RuleField.Subject, RuleOp.Contains, "\"order shipped\"",
            Make.Msg("S", "s@x.com", subject: "Your order shipped today")));
        Assert.False(Match(RuleField.Subject, RuleOp.Contains, "\"order shipped\"",
            Make.Msg("S", "s@x.com", subject: "Your order has shipped")));
    }

    [Fact]
    public void Contains_ListEntryWithSpaces_NeedsAllItsWords()
    {
        var list = "mobile sentrix, iolo";
        Assert.True(Match(RuleField.From, RuleOp.Contains, list, Make.Msg("Mobile Sentrix", "m@ms.com")));
        Assert.False(Match(RuleField.From, RuleOp.Contains, list, Make.Msg("Mobile World", "m@mw.com")));
    }

    [Theory]
    [InlineData("spammer@weird.garden", true)]
    [InlineData("person@company.com", false)]
    public void FromEndsWith_CommaList(string sender, bool expected) =>
        Assert.Equal(expected, Match(RuleField.From, RuleOp.EndsWith, ".garden, .space, .lol", Make.Msg("X", sender)));
}
