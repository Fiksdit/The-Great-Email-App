// FILE: tests/GreatEmailApp.Tests/BodyCacheTests.cs
// Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Saved email bodies for instant preview (P1-17): save/read round trip, only
// shown for the email they came from, removed when the email leaves the folder.
// Temp database only.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Search;
using Microsoft.Data.Sqlite;

namespace GreatEmailApp.Tests;

public sealed class BodyCacheTests : IAsyncLifetime
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"tgea-test-bodies-{Guid.NewGuid():N}.db");
    private SqliteMessageCache _cache = null!;
    private static readonly DateTimeOffset Sent = new(2026, 12, 17, 15, 30, 0, TimeSpan.FromHours(-6));

    public async Task InitializeAsync()
    {
        _cache = new SqliteMessageCache(_db);
        await _cache.InitAsync();
        var msgs = new[] { 10, 20, 30 }.Select(u =>
            Make.Msg("S", "s@x.com", subject: "Subject " + u, id: u.ToString(), sentAt: Sent)).ToList();
        await _cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX", msgs);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" })
            try { File.Delete(f); } catch { /* temp file */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SavedBody_ReadsBack_WithHtml()
    {
        await _cache.SaveBodyAsync("a", "INBOX", 10, "Subject 10", Sent, "hello", "<p>hello</p>");
        var b = await _cache.GetBodyAsync("a", "INBOX", 10);
        Assert.NotNull(b);
        Assert.Equal("hello", b!.PlainText);
        Assert.Equal("<p>hello</p>", b.Html);
        Assert.True(b.Matches(Make.Msg("S", "s@x.com", subject: "Subject 10", id: "10", sentAt: Sent)));
    }

    [Fact]
    public async Task NoSavedBody_ReturnsNull() =>
        Assert.Null(await _cache.GetBodyAsync("a", "INBOX", 20));

    [Fact]
    public async Task SavedBody_DoesNotMatch_ADifferentEmailWithTheSameUid()
    {
        await _cache.SaveBodyAsync("a", "INBOX", 10, "Subject 10", Sent, "hello", "");
        var b = await _cache.GetBodyAsync("a", "INBOX", 10);
        Assert.False(b!.Matches(Make.Msg("S", "s@x.com", subject: "Something else", id: "10", sentAt: Sent)));
        Assert.False(b.Matches(Make.Msg("S", "s@x.com", subject: "Subject 10", id: "10", sentAt: Sent.AddDays(1))));
    }

    [Fact]
    public async Task SavedBodyUids_ListsOnlyThatFolder()
    {
        await _cache.SaveBodyAsync("a", "INBOX", 10, "Subject 10", Sent, "x", "");
        await _cache.SaveBodyAsync("a", "INBOX", 30, "Subject 30", Sent, "x", "");
        await _cache.SaveBodyAsync("a", "INBOX.Other", 20, "Other", Sent, "x", "");
        Assert.Equal(new uint[] { 10, 30 }, (await _cache.GetSavedBodyUidsAsync("a", "INBOX")).OrderBy(u => u));
    }

    [Fact]
    public async Task RemovingTheEmail_RemovesItsSavedBody()
    {
        await _cache.SaveBodyAsync("a", "INBOX", 20, "Subject 20", Sent, "x", "");
        await _cache.RemoveAsync("a", "INBOX", 20);
        Assert.Null(await _cache.GetBodyAsync("a", "INBOX", 20));
    }

    [Fact]
    public async Task Prune_RemovesBodiesOfEmailsNoLongerInTheFolder_EvenWithoutAnEnvelope()
    {
        await _cache.SaveBodyAsync("a", "INBOX", 30, "Subject 30", Sent, "x", "");
        await _cache.SaveBodyAsync("a", "INBOX", 99, "No envelope", Sent, "x", "");   // orphan
        await _cache.PruneFolderAsync("a", "INBOX", new uint[] { 10, 20 }, complete: true);
        Assert.Null(await _cache.GetBodyAsync("a", "INBOX", 30));
        Assert.Null(await _cache.GetBodyAsync("a", "INBOX", 99));
    }
}
