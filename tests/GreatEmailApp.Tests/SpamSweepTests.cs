// FILE: tests/GreatEmailApp.Tests/SpamSweepTests.cs
// Created: 2026-12-03 | Revised: 2026-12-04 | Rev: 2
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// P2-1d: Spam-category rules sweep the spam folders that polling never reads.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class SpamSweepTests
{
    private static readonly Account Acct = Make.Account("jreed@fiksdit.com");

    private static readonly MailRule JunkTlds = new()
    {
        Id = "spam1", Name = "Delete junk domain extensions", // no Category: Delete → counts as Spam
        Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.EndsWith, Value = ".garden, .lol" } },
        Actions = { new RuleActionItem { Type = RuleAction.Delete, Value = RuleActionItem.PermanentDeleteValue } },
    };

    private static readonly MailRule Organizing = new()
    {
        Id = "org1", Name = "Folder: Vendor", Category = MailRule.OrganizingCategory,
        Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = ".garden" } },
        Actions = { new RuleActionItem { Type = RuleAction.MoveToFolder, Value = "INBOX.Vendor" } },
    };

    private static Folder F(string path, SpecialFolder sp = SpecialFolder.None, params Folder[] kids) =>
        new() { Id = path, Name = path.Split('.').Last(), FullPath = path, Special = sp, Children = kids.ToList() };

    private static (RulesEngine Engine, FakeImap Imap, IdlePoller Poller) Build(params MailRule[] rules)
    {
        var (svc, fake) = FakeImap.Create();
        var tree = new List<Folder>
        {
            F("INBOX", SpecialFolder.Inbox,
                F("INBOX.spam"),
                F("INBOX.All Spam", SpecialFolder.None, F("INBOX.All Spam.TGEA"), F("INBOX.All Spam.Subject Filter")),
                F("INBOX.Vendor"),
                F("INBOX.Sent", SpecialFolder.Sent)),
            F("Junk", SpecialFolder.Junk),
        };
        fake.Handlers["ListFoldersAsync"] = _ => Task.FromResult<Result<List<Folder>>>(Result.Ok(tree));
        fake.Handlers["ListMessagesAsync"] = a => Task.FromResult<Result<List<Message>>>(Result.Ok(new List<Message>
        {
            Make.Msg("Melissa", "m@typically.garden", id: "10", unread: false),
            Make.Msg("Real", "r@company.com", id: "11", unread: false),
        }));
        fake.Handlers["DeletePermanentlyAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        fake.Handlers["MoveToSpecialAsync"] = _ => Task.FromResult<Result<string>>(Result.Ok("INBOX.Trash"));
        fake.Handlers["MoveToFolderAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        var poller = new IdlePoller();
        var engine = new RulesEngine(new MemRulesStore(rules), new MemAccountStore(Acct), new MemCredentialStore(), svc, poller);
        return (engine, fake, poller);
    }

    [Fact]
    public async Task Sweep_ReadsLeafSpamFoldersAndJunk_NotContainersOrOthers()
    {
        var (engine, imap, _) = Build(JunkTlds);
        await engine.SweepSpamFoldersAsync(Acct);
        var read = imap.Calls.Where(c => c.Method == "ListMessagesAsync").Select(c => (string)c.Args[2]!).ToList();
        Assert.Equal(new[] { "INBOX.spam", "INBOX.All Spam.TGEA", "INBOX.All Spam.Subject Filter", "Junk" }, read);
        Assert.All(imap.Calls.Where(c => c.Method == "ListMessagesAsync"), c => Assert.Equal(RulesEngine.SpamSweepLimit, (int)c.Args[3]!));
    }

    [Fact]
    public async Task Sweep_DeletesOnlyMatchingSpam_InEachFolder()
    {
        var (engine, imap, _) = Build(JunkTlds);
        var r = (Result<RuleApplyResult>.Ok)await engine.SweepSpamFoldersAsync(Acct);
        // While RuleActionItem.PermanentDeletePaused, "Delete permanently" goes to Trash.
        var method = RuleActionItem.PermanentDeletePaused ? "MoveToSpecialAsync" : "DeletePermanentlyAsync";
        var deletes = imap.Calls.Where(c => c.Method == method).ToList();
        Assert.Equal(4, deletes.Count);                       // one .garden message per spam folder
        Assert.All(deletes, c => Assert.Equal(10u, (uint)c.Args[3]!));
        if (RuleActionItem.PermanentDeletePaused)
            Assert.DoesNotContain(imap.Calls, c => c.Method == "DeletePermanentlyAsync");
        Assert.Equal(4, r.Value.Matched);
    }

    [Fact]
    public async Task Sweep_IgnoresOrganizingRules()
    {
        var (engine, imap, _) = Build(Organizing, JunkTlds);
        await engine.SweepSpamFoldersAsync(Acct);
        Assert.DoesNotContain(imap.Calls, c => c.Method == "MoveToFolderAsync");
    }

    [Fact]
    public async Task Sweep_NoSpamRules_DoesNotTouchServer()
    {
        var (engine, imap, _) = Build(Organizing);
        await engine.SweepSpamFoldersAsync(Acct);
        Assert.Empty(imap.Calls);
    }

    [Fact]
    public async Task Poll_SweepsFirstTime_ThenWaitsForInterval()
    {
        var (engine, imap, poller) = Build(JunkTlds);
        var now = DateTimeOffset.UtcNow;
        engine.Now = () => now;
        engine.Start();

        async Task Poll()
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void H(object? s, MessagesPolledEvent e) => done.TrySetResult();
            engine.PollProcessed += H;
            poller.Raise(new MessagesPolledEvent(Acct, "INBOX", Array.Empty<Message>()));
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
            engine.PollProcessed -= H;
            await Task.Delay(100); // the sweep runs right after PollProcessed
        }
        int Lists() => imap.Calls.Count(c => c.Method == "ListFoldersAsync");

        await Poll();
        Assert.Equal(1, Lists());
        now += TimeSpan.FromMinutes(10);
        await Poll();
        Assert.Equal(1, Lists());                              // too soon
        now += RulesEngine.SpamSweepInterval;
        await Poll();
        Assert.Equal(2, Lists());
        engine.Stop();
    }
}
