// FILE: tests/GreatEmailApp.Tests/MessageCachePruneTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// SqliteMessageCache.PruneFolderAsync / RemoveAsync — cached rows for mail
// that has left a folder are dropped (FIX-2026-12-03-002). Temp database only.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Search;
using GreatEmailApp.Core.Services;
using Microsoft.Data.Sqlite;

namespace GreatEmailApp.Tests;

public sealed class MessageCachePruneTests : IAsyncLifetime
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"tgea-test-cache-{Guid.NewGuid():N}.db");
    private SqliteMessageCache _cache = null!;

    public async Task InitializeAsync()
    {
        _cache = new SqliteMessageCache(_db);
        await _cache.InitAsync();
        var msgs = Enumerable.Range(1, 10).Select(i =>
            Make.Msg("S" + i, $"s{i}@x.com", subject: "Subject " + i, id: (i * 10).ToString(),
                sentAt: DateTimeOffset.UtcNow.AddMinutes(i))).ToList(); // uids 10..100
        await _cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX", msgs);
        await _cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX.Other", msgs.Take(2));
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" })
            try { File.Delete(f); } catch { /* temp file */ }
        return Task.CompletedTask;
    }

    private async Task<List<uint>> Uids(string folder = "INBOX") =>
        ((Result<List<Message>>.Ok)await _cache.GetEnvelopesAsync("a", folder, 100))
            .Value.Select(m => uint.Parse(m.Id)).OrderBy(u => u).ToList();

    [Fact]
    public async Task PartialListing_DropsOnlyMissingUidsInItsRange()
    {
        // Listing of the newest few: 60, 80, 100 (70 and 90 have left the folder).
        var r = (Result<int>.Ok)await _cache.PruneFolderAsync("a", "INBOX", new uint[] { 60, 80, 100 }, complete: false);
        Assert.Equal(2, r.Value);
        Assert.Equal(new uint[] { 10, 20, 30, 40, 50, 60, 80, 100 }, await Uids()); // below 60: not judged
    }

    [Fact]
    public async Task CompleteListing_DropsEverythingMissing()
    {
        await _cache.PruneFolderAsync("a", "INBOX", new uint[] { 30, 100 }, complete: true);
        Assert.Equal(new uint[] { 30, 100 }, await Uids());
    }

    [Fact]
    public async Task EmptyIncompleteListing_RemovesNothing()
    {
        await _cache.PruneFolderAsync("a", "INBOX", Array.Empty<uint>(), complete: false);
        Assert.Equal(10, (await Uids()).Count);
    }

    [Fact]
    public async Task EmptyCompleteListing_ClearsFolderOnly()
    {
        await _cache.PruneFolderAsync("a", "INBOX", Array.Empty<uint>(), complete: true);
        Assert.Empty(await Uids());
        Assert.Equal(2, (await Uids("INBOX.Other")).Count);
    }

    [Fact]
    public async Task Remove_DropsOneRow_AndSearchStopsFindingIt()
    {
        Assert.Contains(((Result<List<SearchHit>>.Ok)await _cache.SearchAsync("Subject")).Value, h => h.Uid == 50 && h.FolderPath == "INBOX");
        await _cache.RemoveAsync("a", "INBOX", 50);
        Assert.DoesNotContain(50u, await Uids());
        Assert.DoesNotContain(((Result<List<SearchHit>>.Ok)await _cache.SearchAsync("Subject")).Value, h => h.Uid == 50 && h.FolderPath == "INBOX");
    }
}
