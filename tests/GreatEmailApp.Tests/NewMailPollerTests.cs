// FILE: tests/GreatEmailApp.Tests/NewMailPollerTests.cs
// Created: 2026-12-31 | Revised: 2026-12-31 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// What counts as new mail, and what a list may skip downloading (FIX-2026-12-31-003).

using System.Text.Json;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public sealed class NewMailPollerTests : IDisposable
{
    private static readonly Account Acct = new()
    {
        Id = "a1", EmailAddress = "me@example.com", DisplayName = "Me",
        ImapHost = "imap.example.com", SmtpHost = "smtp.example.com", Username = "me@example.com",
    };

    private readonly string _state = Path.Combine(Path.GetTempPath(), $"tgea-poll-{Guid.NewGuid():N}.json");
    private uint[] _inbox = Array.Empty<uint>();
    private readonly List<MessagesPolledEvent> _polls = new();
    private readonly List<string> _alerts = new();

    public void Dispose() => File.Delete(_state);

    private NewMailPoller Poller()
    {
        var (imap, fake) = FakeImap.Create();
        fake.Handlers["ListMessagesAsync"] = _ => Task.FromResult<Result<List<Message>>>(Result.Ok(_inbox
            .Select(u => new Message { Id = u.ToString(), Sender = "S", Subject = "Hi", Unread = true }).ToList()));
        var poller = new NewMailPoller(new AppSettings(), new MemAccountStore(Acct), new MemCredentialStore(), imap, _state);
        poller.MessagesPolled += (_, e) => _polls.Add(e);
        poller.NewMailDetected += (_, e) => _alerts.Add(e.Message.Id);
        return poller;
    }

    private void Seen(IEnumerable<uint> uids) => File.WriteAllText(_state,
        JsonSerializer.Serialize(new Dictionary<string, List<uint>> { [Acct.Id] = uids.ToList() }));

    [Fact]
    public async Task OldMailTrimmedFromTheSeenList_IsNotNewAgain()
    {
        // 500 newer uids have come through; uid 100 is still in the Inbox.
        Seen(Enumerable.Range(1000, 500).Select(i => (uint)i));
        _inbox = new uint[] { 1499, 100 };
        using var poller = Poller();

        await poller.PollOnceAsync();
        await poller.PollOnceAsync();

        Assert.Equal(2, _polls.Count);
        Assert.All(_polls, p => Assert.Empty(p.NewUids!));
        Assert.Empty(_alerts);
    }

    [Fact]
    public async Task Arrival_IsNewOnce()
    {
        Seen(new uint[] { 10, 11 });
        _inbox = new uint[] { 12, 11, 10 };
        using var poller = Poller();

        await poller.PollOnceAsync();
        await poller.PollOnceAsync();

        Assert.Equal(new uint[] { 12 }, _polls[0].NewUids);
        Assert.Empty(_polls[1].NewUids!);
        Assert.Equal(new[] { "12" }, _alerts);
    }

    [Fact]
    public async Task RenumberedInbox_StartsOver_ThenFindsNewMail()
    {
        Seen(new uint[] { 5000, 5001 });
        _inbox = new uint[] { 1, 2 };
        using var poller = Poller();

        await poller.PollOnceAsync();
        _inbox = new uint[] { 1, 2, 3 };
        await poller.PollOnceAsync();

        Assert.Null(_polls[0].NewUids);
        Assert.Equal(new uint[] { 3 }, _polls[1].NewUids);
        Assert.Equal(new[] { "3" }, _alerts);
    }

    [Fact]
    public async Task SlowAccount_DoesNotHoldUpTheOthers()
    {
        var slow = new Account
        {
            Id = "slow", EmailAddress = "slow@example.com", DisplayName = "Slow",
            ImapHost = "imap.example.com", SmtpHost = "smtp.example.com", Username = "slow@example.com",
        };
        var release = new TaskCompletionSource();
        var slowCalls = 0;
        var (imap, fake) = FakeImap.Create();
        async Task<Result<List<Message>>> List(Account a)
        {
            if (a.Id == "slow") { Interlocked.Increment(ref slowCalls); await release.Task; }
            return Result.Ok(new List<Message> { new() { Id = "1", Sender = "S", Subject = "Hi" } });
        }
        fake.Handlers["ListMessagesAsync"] = a => List((Account)a[0]!);
        using var poller = new NewMailPoller(new AppSettings(), new MemAccountStore(slow, Acct), new MemCredentialStore(), imap, _state)
        { SlowAccountWait = TimeSpan.FromMilliseconds(50) };
        var slowDone = new TaskCompletionSource();
        poller.MessagesPolled += (_, e) => { _polls.Add(e); if (e.Account.Id == "slow") slowDone.TrySetResult(); };

        await poller.PollOnceAsync();
        await poller.PollOnceAsync();

        Assert.Equal(new[] { "a1", "a1" }, _polls.Select(p => p.Account.Id));
        Assert.Equal(1, slowCalls); // not asked again while the first check is still running

        release.SetResult();
        await slowDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static Dictionary<uint, string> Rows(params uint[] uids) => uids.ToDictionary(u => u, u => "row" + u);

    [Fact]
    public void RowCache_ReturnsOnlyThatFoldersRows()
    {
        var cache = new MailRowCache<string>();
        cache.Add("a1", "INBOX", 7, Rows(1, 2));

        Assert.Equal(new uint[] { 2 }, cache.Get("a1", "INBOX", 7, new uint[] { 2, 3 }).Keys);
        Assert.Empty(cache.Get("a1", "Ads", 7, new uint[] { 1, 2 }));
        Assert.Empty(cache.Get("a2", "INBOX", 7, new uint[] { 1, 2 }));
    }

    [Fact]
    public void RowCache_RenumberedFolder_ForgetsOldRows()
    {
        var cache = new MailRowCache<string>();
        cache.Add("a1", "INBOX", 7, Rows(1, 2));

        Assert.Empty(cache.Get("a1", "INBOX", 8, new uint[] { 1, 2 }));
        cache.Add("a1", "INBOX", 8, Rows(2));
        Assert.Equal(new uint[] { 2 }, cache.Get("a1", "INBOX", 8, new uint[] { 1, 2 }).Keys);
    }

    [Fact]
    public void RowCache_KeepsTheNewestWhenFull()
    {
        var cache = new MailRowCache<string>();
        var all = Enumerable.Range(1, MailRowCache<string>.PerFolderLimit + 10).Select(i => (uint)i).ToArray();
        cache.Add("a1", "INBOX", 7, Rows(all));

        var kept = cache.Get("a1", "INBOX", 7, all).Keys;
        Assert.Equal(MailRowCache<string>.PerFolderLimit, kept.Count);
        Assert.DoesNotContain(10u, kept);
        Assert.Contains(11u, kept);
    }
}
