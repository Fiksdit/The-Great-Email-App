// FILE: tests/GreatEmailApp.Tests/MarkedMailCacheTests.cs
// Created: 2026-12-23 | Revised: 2026-12-23 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// The lists behind the sidebar's Unread / Priority / Flagged views (P1-23).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Storage;
using Xunit;

namespace GreatEmailApp.Tests;

public sealed class MarkedMailCacheTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"marked-{Guid.NewGuid():N}.json");
    public void Dispose() { try { File.Delete(_file); } catch { /* still being written */ } }

    private static MemAccountStore TwoAccounts() => new(
        new Account { Id = "a", DisplayName = "A", EmailAddress = "a@x.com" }, new Account { Id = "b", DisplayName = "B", EmailAddress = "b@x.com" });

    private static Message Msg(string account, string folder, string id, int minute, bool flagged = false) => new()
    {
        AccountId = account, FolderId = folder, Id = id, Sender = "S", Subject = "T", Unread = true, Flagged = flagged,
        SentAt = new DateTimeOffset(2026, 12, 23, 9, minute, 0, TimeSpan.Zero),
    };

    private async Task<(MarkedMailCache Cache, FakeImap Fake)> Loaded()
    {
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["SearchMarkedAsync"] = args =>
        {
            var id = ((Account)args[0]!).Id;
            var list = (MailMark)args[2]! switch
            {
                MailMark.Unread => id == "a"
                    ? new List<Message> { Msg("a", "INBOX", "1", 1, flagged: true), Msg("a", "INBOX.Ads", "1", 3) }
                    : new List<Message> { Msg("b", "INBOX", "1", 2) },
                MailMark.Flagged when id == "a" => new List<Message> { Msg("a", "INBOX", "1", 1, flagged: true) },
                _ => new List<Message>(),
            };
            return Task.FromResult<Result<List<Message>>>(Result.Ok(list));
        };
        var cache = new MarkedMailCache(svc, TwoAccounts(), new MemCredentialStore(), _file);
        await cache.RefreshAllAsync();
        return (cache, fake);
    }

    [Fact]
    public async Task All_accounts_together_newest_first_or_just_one()
    {
        var (cache, _) = await Loaded();
        Assert.Equal(new[] { "a INBOX.Ads", "b INBOX", "a INBOX" },
            cache.Get(MailMark.Unread).Select(m => $"{m.AccountId} {m.FolderId}"));
        Assert.Equal("b", Assert.Single(cache.Get(MailMark.Unread, "b")).AccountId);
        Assert.Equal((3, 2, 1), (cache.Count(MailMark.Unread), cache.Count(MailMark.Unread, "a"), cache.Count(MailMark.Unread, "b")));
    }

    [Fact]
    public async Task Reading_a_message_drops_only_that_one_and_updates_its_flagged_copy()
    {
        var (cache, _) = await Loaded();
        cache.SetMarked(Msg("a", "INBOX", "1", 1, flagged: true), MailMark.Unread, false);
        Assert.Equal(1, cache.Count(MailMark.Unread, "a"));
        Assert.Equal(1, cache.Count(MailMark.Unread, "b"));   // same folder name and number, other account
        Assert.False(Assert.Single(cache.Get(MailMark.Flagged)).Unread);
    }

    [Fact]
    public async Task Marking_unread_adds_it_but_not_in_a_spam_folder()
    {
        var (cache, _) = await Loaded();
        cache.SetMarked(Msg("b", "INBOX.Bills", "9", 9), MailMark.Unread, true);
        cache.SetMarked(Msg("b", "INBOX.All Spam.TGEA", "8", 8), MailMark.Unread, true);
        Assert.Equal(new[] { "INBOX.Bills", "INBOX" }, cache.Get(MailMark.Unread, "b").Select(m => m.FolderId));
    }

    [Fact]
    public async Task A_folder_marked_read_leaves_the_rest()
    {
        var (cache, _) = await Loaded();
        cache.FolderRead("a", "INBOX");
        Assert.Equal(new[] { "INBOX.Ads", "INBOX" }, cache.Get(MailMark.Unread).Select(m => m.FolderId));
    }

    [Fact]
    public void One_local_change_before_the_first_search_does_not_pass_for_the_whole_list()
    {
        var (svc, _) = FakeImap.Create();
        var cache = new MarkedMailCache(svc, TwoAccounts(), new MemCredentialStore(), _file);
        cache.SetMarked(Msg("a", "INBOX", "1", 1), MailMark.Unread, false);
        Assert.False(cache.HasData(MailMark.Unread));
    }

    [Theory]
    [InlineData("INBOX", false)]
    [InlineData("INBOX.Vendor Ads", false)]
    [InlineData("INBOX.Fiksd IT Business.Sentinel", false)]
    [InlineData("INBOX.spam", true)]
    [InlineData("INBOX.All Spam.Needs Reviewed", true)]
    [InlineData("INBOX.Trash.Old", true)]
    [InlineData("INBOX.Sent", true)]
    [InlineData("INBOX.Drafts", true)]
    [InlineData("[Gmail]/Sent Mail", true)]
    public void Folders_left_out_of_all_unread(string path, bool hidden) =>
        Assert.Equal(hidden, MailMarks.HiddenFromUnread(path));
}
