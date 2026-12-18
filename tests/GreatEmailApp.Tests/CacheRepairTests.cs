// FILE: tests/GreatEmailApp.Tests/CacheRepairTests.cs
// Created: 2026-12-18 | Revised: 2026-12-18 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// FIX-2026-12-18-002: a damaged cache.db made every search fail and the title
// bar showed "No matches.". The cache now replaces a damaged file, at start-up
// and the first time a search hits the damage. Temp databases only.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Search;
using GreatEmailApp.Core.Services;
using Microsoft.Data.Sqlite;

namespace GreatEmailApp.Tests;

public sealed class CacheRepairTests : IDisposable
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"tgea-test-repair-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _db, _db + "-wal", _db + "-shm", _db + ".damaged", _db + ".damaged-wal", _db + ".damaged-shm" })
            try { File.Delete(f); } catch { /* temp file */ }
    }

    /// <summary>A cache with enough rows to span many pages, then every page after the first overwritten.</summary>
    private async Task MakeDamagedCacheAsync()
    {
        var cache = new SqliteMessageCache(_db);
        await cache.InitAsync();
        var msgs = Enumerable.Range(1, 300).Select(i =>
            Make.Msg("Sender " + i, $"s{i}@x.com", subject: "test subject number " + i + new string('x', 200),
                id: i.ToString())).ToList();
        await cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX", msgs);

        await using (var conn = new SqliteConnection($"Data Source={_db}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var bytes = await File.ReadAllBytesAsync(_db);
        Assert.True(bytes.Length > 4096 * 4, "test database should span several pages");
        var rng = new Random(42);
        for (int i = 4096; i < bytes.Length; i++) bytes[i] = (byte)rng.Next(256);
        await File.WriteAllBytesAsync(_db, bytes);
    }

    [Fact]
    public async Task Startup_replaces_a_damaged_cache_and_search_works_again()
    {
        await MakeDamagedCacheAsync();

        var cache = new SqliteMessageCache(_db);
        await cache.InitAsync();

        Assert.NotNull(cache.RebuiltAt);
        Assert.True(File.Exists(_db + ".damaged"), "the damaged copy is kept for diagnosis");
        var result = await cache.SearchAsync("test");
        var ok = Assert.IsType<Result<List<SearchHit>>.Ok>(result);
        Assert.Empty(ok.Value); // fresh, empty cache; refills as folders load

        // And it works as a cache again.
        await cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX",
            new[] { Make.Msg("Pat", "pat@x.com", subject: "test again", id: "1") });
        var again = Assert.IsType<Result<List<SearchHit>>.Ok>(await cache.SearchAsync("test"));
        Assert.Single(again.Value);
    }

    [Fact]
    public async Task Search_that_hits_damage_says_so_and_repairs()
    {
        await MakeDamagedCacheAsync();
        var cache = new SqliteMessageCache(_db); // no InitAsync: damage found mid-session

        var first = await cache.SearchAsync("test");
        var fail = Assert.IsType<Result<List<SearchHit>>.Fail>(first);
        Assert.Equal(SqliteMessageCache.SearchIndexRebuiltMessage, fail.Error);
        Assert.NotNull(cache.RebuiltAt);

        Assert.IsType<Result<List<SearchHit>>.Ok>(await cache.SearchAsync("test"));
    }

    [Fact]
    public async Task Healthy_cache_is_left_alone()
    {
        var cache = new SqliteMessageCache(_db);
        await cache.InitAsync();
        await cache.UpsertEnvelopesAsync("a", "a@x.com", "INBOX",
            new[] { Make.Msg("Pat", "pat@x.com", subject: "keep me", id: "1") });

        var reopened = new SqliteMessageCache(_db);
        await reopened.InitAsync();

        Assert.Null(reopened.RebuiltAt);
        Assert.False(File.Exists(_db + ".damaged"));
        var ok = Assert.IsType<Result<List<SearchHit>>.Ok>(await reopened.SearchAsync("keep"));
        Assert.Single(ok.Value);
    }
}
