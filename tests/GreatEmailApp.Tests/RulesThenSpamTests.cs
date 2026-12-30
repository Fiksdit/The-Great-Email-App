// FILE: tests/GreatEmailApp.Tests/RulesThenSpamTests.cs
// Created: 2026-12-03 | Revised: 2026-12-30 | Rev: 4
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 4: ReadyToShow (FIX-2026-12-30-008).
// Rev 3: MovedIds (FIX-2026-12-30-003).
//
// P2-1e: on each poll the rules run first; the spam filter only gets the
// messages no rule matched (IRulesEngine.PollProcessed).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Rules;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class RulesThenSpamTests
{
    private static readonly Account Acct = Make.Account("jreed@fiksdit.com");

    private static MailRule VendorRule(bool moves = true) => new()
    {
        Id = "r1", Name = "Folder: Vendor", StopOnMatch = true,
        Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = "ads@vendor.com" } },
        Actions = { moves
            ? new RuleActionItem { Type = RuleAction.MoveToFolder, Value = "INBOX.Vendor" }
            : new RuleActionItem { Type = RuleAction.Flag } },
    };

    private static (RulesEngine Rules, IdlePoller Poller, FakeImap Imap) BuildRules(bool hasPassword = true, params MailRule[] rules)
    {
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["MoveToFolderAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        fake.Handlers["SetFlaggedAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        var poller = new IdlePoller();
        var engine = new RulesEngine(new MemRulesStore(rules), new MemAccountStore(Acct),
            new MemCredentialStore { HasPassword = hasPassword }, svc, poller);
        engine.Start();
        return (engine, poller, fake);
    }

    private static async Task<MessagesPolledEvent> PollAndWait(RulesEngine rules, IdlePoller poller, params Message[] msgs)
    {
        var done = new TaskCompletionSource<MessagesPolledEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        rules.PollProcessed += (_, ev) => done.TrySetResult(ev);
        poller.Raise(new MessagesPolledEvent(Acct, "INBOX", msgs));
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(true)]   // rule moves the message
    [InlineData(false)]  // rule only flags it — still the rule's message
    public async Task PollProcessed_CarriesOnlyMessagesNoRuleMatched(bool moves)
    {
        var (rules, poller, _) = BuildRules(true, VendorRule(moves));
        var ev = await PollAndWait(rules, poller,
            Make.Msg("Vendor", "ads@vendor.com", id: "1"),
            Make.Msg("DocuSign", "support@symbiosis1.net", id: "2"));
        Assert.Equal(new[] { "2" }, ev.Messages.Select(m => m.Id));
        Assert.Equal("INBOX", ev.FolderPath);
    }

    [Theory]
    [InlineData(true, true, 1)]    // filed: the row can go
    [InlineData(true, false, 0)]   // the server refused the move: still in the folder
    [InlineData(false, true, 0)]   // only flagged: still in the folder
    public async Task Apply_MovedIds_AreOnlyMailThatLeftTheFolder(bool moves, bool serverMoves, int moved)
    {
        // FIX-2026-12-30-003: the list drops exactly these rows after a rule runs.
        var (rules, _, imap) = BuildRules(true, VendorRule(moves));
        if (!serverMoves) imap.Handlers["MoveToFolderAsync"] = _ => Task.FromResult<Result<bool>>(Result.Fail<bool>("no such folder"));
        var r = (Result<RuleApplyResult>.Ok)await rules.ApplyAsync(Acct, "INBOX", new[]
            { Make.Msg("Vendor", "ads@vendor.com", id: "1"), Make.Msg("X", "x@y.com", id: "2") });
        Assert.Equal(moved == 1 ? new[] { "1" } : Array.Empty<string>(), r.Value.MovedIds);
        Assert.Equal(1, r.Value.Matched);
    }

    [Fact]
    public async Task PollProcessed_RulesCannotRun_PassesEverything()
    {
        var (rules, poller, _) = BuildRules(hasPassword: false, VendorRule());
        var ev = await PollAndWait(rules, poller, Make.Msg("Vendor", "ads@vendor.com", id: "1"), Make.Msg("X", "x@y.com", id: "2"));
        Assert.Equal(2, ev.Messages.Count);
    }

    [Fact]
    public async Task ApplyAsync_ReportsHandledIds()
    {
        var (rules, _, _) = BuildRules(true, VendorRule());
        var r = (Result<RuleApplyResult>.Ok)await rules.ApplyAsync(Acct, "INBOX", new[]
        {
            Make.Msg("Vendor", "ads@vendor.com", id: "7"), Make.Msg("X", "x@y.com", id: "8"),
        });
        Assert.Equal(new[] { "7" }, r.Value.HandledIds);
    }

    [Fact]
    public async Task ApplyAsync_RaisesMailMoved_WithDestinations()
    {
        var (rules, _, _) = BuildRules(true, VendorRule(moves: true));
        MailMovedEvent? seen = null;
        rules.MailMoved += (_, e) => seen = e;
        await rules.ApplyAsync(Acct, "INBOX", new[] { Make.Msg("Vendor", "ads@vendor.com", id: "7") });
        Assert.NotNull(seen);
        Assert.Equal("INBOX", seen!.SourceFolder);
        Assert.Equal(new[] { "INBOX.Vendor" }, seen.Destinations);
    }

    [Fact]
    public async Task ApplyAsync_NoMove_NoMailMoved()
    {
        var (rules, _, _) = BuildRules(true, VendorRule(moves: false));
        bool raised = false;
        rules.MailMoved += (_, _) => raised = true;
        await rules.ApplyAsync(Acct, "INBOX", new[] { Make.Msg("Vendor", "ads@vendor.com", id: "7") });
        Assert.False(raised);
    }

    [Fact]
    public async Task PermanentDeleteRule_WhilePaused_MovesToTrashInstead()
    {
        Assert.True(RuleActionItem.PermanentDeletePaused);
        var rule = new MailRule
        {
            Id = "r2", Name = "Delete junk domain extensions",
            Conditions = { new RuleCondition { Field = RuleField.From, Op = RuleOp.EndsWith, Value = ".xyz" } },
            Actions = { new RuleActionItem { Type = RuleAction.Delete, Value = RuleActionItem.PermanentDeleteValue } },
        };
        var (rules, _, imap) = BuildRules(true, rule);
        imap.Handlers["MoveToSpecialAsync"] = _ => Task.FromResult<Result<string>>(Result.Ok("INBOX.Trash"));
        imap.Handlers["DeletePermanentlyAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));

        await rules.ApplyAsync(Acct, "INBOX", new[] { Make.Msg("Junk", "a@junk.xyz", id: "9") });

        Assert.DoesNotContain(imap.Calls, c => c.Method == "DeletePermanentlyAsync");
        var trash = Assert.Single(imap.Calls, c => c.Method == "MoveToSpecialAsync");
        Assert.Equal(SpecialFolder.Deleted, trash.Args[4]);
    }

    [Fact]
    public async Task SpamFilter_GivenRules_ListensToRulesNotPoller()
    {
        var (rules, poller, _) = BuildRules(true, VendorRule());
        var (svc, spamImap) = FakeImap.Create();
        spamImap.Handlers["SetSeenAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        var moved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        spamImap.Handlers["MoveToNamedPathAsync"] = a => { moved.TrySetResult((string)a[2]!); return Task.FromResult<Result<string>>(Result.Ok("INBOX.All Spam.TGEA")); };
        // Background scans at Start/poll: no Sent folder here.
        spamImap.Handlers["ListFoldersAsync"] = _ => Task.FromResult<Result<List<Folder>>>(Result.Ok(new List<Folder>()));

        int before = poller.Subscribers; // the rules engine
        var spam = new SpamFilterEngine(new MemSpamStore(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } }),
            new SpamFilter(), new MemAccountStore(Acct), new MemCredentialStore(), svc, poller,
            Path.Combine(Path.GetTempPath(), $"tgea-test-model-{Guid.NewGuid():N}.json"), rules);
        spam.Start();
        Assert.Equal(before, poller.Subscribers); // not racing the rules on the poller

        // A brand phish the vendor rule doesn't claim → spam filter moves it.
        poller.Raise(new MessagesPolledEvent(Acct, "INBOX", new[]
        {
            Make.Msg("Amazon Deals", "ads@vendor.com", id: "1"),        // brand-looking, but the rule owns it
            Make.Msg("DocuSign", "support@symbiosis1.net", id: "2"),
        }));
        Assert.Equal("INBOX", await moved.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.Delay(200); // let any second (wrong) move land
        var moves = spamImap.Calls.Where(c => c.Method == "MoveToNamedPathAsync").Select(c => (uint)c.Args[3]!).ToList();
        Assert.Equal(new uint[] { 2 }, moves);
        spam.Stop();
    }

    // ----- What the Inbox list may show (FIX-2026-12-30-008) ----- //

    private static Message Mail(string id, string from = "ads@vendor.com", string folder = "INBOX")
    {
        var m = Make.Msg("x", from, id: id);
        m.AccountId = Acct.Id; m.FolderId = folder;
        return m;
    }

    private static string Shown(RulesEngine r, params Message[] msgs) =>
        string.Join(",", r.ReadyToShow(msgs).Select(m => m.Id));

    [Fact]
    public async Task ReadyToShow_HoldsMailARuleWillFile_AndNeverShowsItOnceMoved()
    {
        var (rules, poller, _) = BuildRules(true, VendorRule());
        Assert.Equal("2", Shown(rules, Mail("1"), Mail("2", "pat@client.com")));
        Assert.Equal("1", Shown(rules, Mail("1", folder: "INBOX.Vendor")));
        await PollAndWait(rules, poller, Mail("1"));
        Assert.Equal("", Shown(rules, Mail("1")));          // moved; a list read during the move still had it
        Assert.Equal("", Shown(rules, Mail("5")));          // the next arrival is held too
        Assert.Equal("INBOX.Vendor", rules.FilesInto(Mail("1")));
        Assert.Null(rules.FilesInto(Mail("2", "pat@client.com")));
    }

    [Fact]
    public async Task ReadyToShow_ShowsMailWhoseMoveFailed()
    {
        var (rules, poller, imap) = BuildRules(true, VendorRule());
        imap.Handlers["MoveToFolderAsync"] = _ => Task.FromResult<Result<bool>>(Result.Fail<bool>("refused"));
        await PollAndWait(rules, poller, Mail("1"));
        Assert.Equal("1", Shown(rules, Mail("1")));
    }

    [Fact]
    public void ReadyToShow_ShowsMailWhenTheRulesNeverGetToIt()
    {
        var (rules, _, _) = BuildRules(true, VendorRule());
        var now = DateTimeOffset.UtcNow;
        rules.Now = () => now;
        Assert.Equal("", Shown(rules, Mail("1")));
        now += RulesEngine.HoldLimit;
        Assert.Equal("1", Shown(rules, Mail("1")));
    }

    [Fact]
    public void ReadyToShow_ARuleThatOnlyFlags_HoldsNothing() =>
        Assert.Equal("1", Shown(BuildRules(true, VendorRule(moves: false)).Rules, Mail("1")));
}
