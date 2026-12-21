// FILE: tests/GreatEmailApp.Tests/RuleOrderTests.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// FIX-2026-12-21-001: rules run in list order, so a rule's position has to be
// movable and has to survive sync. A new "Federated: Mara" rule landed below
// "Federated: everything else" (stop on match) and could never run.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Sync;

namespace GreatEmailApp.Tests;

public class RuleOrderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);

    private static MailRule R(string id, string cat = MailRule.OrganizingCategory, int minutes = 0) =>
        new() { Id = id, Name = id, Category = cat, UpdatedAt = T0.AddMinutes(minutes) };

    private static string Ids(IEnumerable<MailRule> rules) => string.Join(",", rules.Select(r => r.Id));

    private static (List<MailRule> Rules, Dictionary<string, DateTimeOffset> Deleted) Merge(
        List<MailRule> local, List<MailRule> remote) =>
        SyncCoordinator.MergeRules(local, remote, new Dictionary<string, DateTimeOffset>(), null);

    [Fact]
    public void Move_Up_SkipsRulesOfOtherCategories()
    {
        var list = new List<MailRule> { R("a"), R("spam", MailRule.SpamCategory), R("b") };
        Assert.True(RuleOrder.Move(list, list[2], up: true));
        Assert.Equal("b,a,spam", Ids(list));
    }

    [Fact]
    public void Move_UpToEnd_GoesToTopOfCategory()
    {
        var list = new List<MailRule> { R("spam", MailRule.SpamCategory), R("a"), R("b"), R("c") };
        Assert.True(RuleOrder.Move(list, list[3], up: true, toEnd: true));
        Assert.Equal("spam,c,a,b", Ids(list));
    }

    [Fact]
    public void Move_BumpsUpdatedAt_AndRefusesPastTheEnd()
    {
        var list = new List<MailRule> { R("a"), R("b") };
        Assert.False(RuleOrder.Move(list, list[0], up: true));
        Assert.Equal(T0, list[0].UpdatedAt);
        Assert.True(RuleOrder.Move(list, list[0], up: false));
        Assert.Equal("b,a", Ids(list));
        Assert.True(list[1].UpdatedAt > T0);
    }

    [Fact]
    public void Merge_NewCloudRule_LandsAfterItsCloudPredecessor_NotAtBottom()
    {
        var local = new List<MailRule> { R("travis"), R("everythingElse"), R("dor") };
        var remote = new List<MailRule> { R("travis"), R("mara", minutes: 5), R("everythingElse"), R("dor") };
        Assert.Equal("travis,mara,everythingElse,dor", Ids(Merge(local, remote).Rules));
    }

    [Fact]
    public void Merge_NewerCloudCopy_TakesItsCloudPosition()
    {
        // Moved up on the other PC (UpdatedAt bumped by the move).
        var local = new List<MailRule> { R("a"), R("b"), R("c") };
        var remote = new List<MailRule> { R("c", minutes: 5), R("a"), R("b") };
        Assert.Equal("c,a,b", Ids(Merge(local, remote).Rules));
    }

    [Fact]
    public void Merge_LocalCopyWins_KeepsLocalPosition()
    {
        var local = new List<MailRule> { R("c", minutes: 9), R("a"), R("b") };
        var remote = new List<MailRule> { R("a"), R("b"), R("c", minutes: 5) };
        Assert.Equal("c,a,b", Ids(Merge(local, remote).Rules));
    }

    [Fact]
    public void Merge_RuleOnlyLocal_IsKept()
    {
        var local = new List<MailRule> { R("a"), R("mine"), R("b") };
        var remote = new List<MailRule> { R("a"), R("b") };
        Assert.Equal("a,mine,b", Ids(Merge(local, remote).Rules));
    }
}
