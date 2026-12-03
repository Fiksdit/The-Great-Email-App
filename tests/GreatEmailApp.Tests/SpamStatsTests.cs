// FILE: tests/GreatEmailApp.Tests/SpamStatsTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Spam stats for Settings → Spam (P1-16 phase 5): which layer caught what,
// and the user's corrections. In-memory store only.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class SpamStatsTests
{
    private static readonly Account Acct = Make.Account("jreed@fiksdit.com");

    private static SpamFilterEngine Engine(SpamFilterConfig cfg)
    {
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["SetSeenAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        fake.Handlers["MoveToNamedPathAsync"] = _ => Task.FromResult<Result<string>>(Result.Ok("INBOX.All Spam.TGEA"));
        return new SpamFilterEngine(new MemSpamStore(cfg), new SpamFilter(), new MemAccountStore(Acct),
            new MemCredentialStore(), svc, new IdlePoller(),
            Path.Combine(Path.GetTempPath(), $"tgea-test-model-{Guid.NewGuid():N}.json"));
    }

    [Fact]
    public async Task Apply_RecordsTheLayerThatCaughtEachMessage()
    {
        var engine = Engine(new SpamFilterConfig
        {
            TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" }, BlockedSenders = { "@blocked.tk" },
        });
        await engine.ApplyAsync(Acct, "INBOX", new[]
        {
            Make.Msg("DocuSign", "support@symbiosis1.net", id: "1"),
            Make.Msg("Bob", "bob@blocked.tk", id: "2"),
            Make.Msg("Elissa", "e@fund.com", subject: "Family office actively investing", id: "3"),
            Make.Msg("Jay", "jay@petfolk.com", subject: "Re: sites", id: "4"), // clean
        });
        var s = engine.Stats;
        Assert.Equal(1, s.CaughtBy(SpamLayer.Brand));
        Assert.Equal(1, s.CaughtBy(SpamLayer.BlockedList));
        Assert.Equal(1, s.CaughtBy(SpamLayer.Keywords));
        Assert.Equal(3, s.TotalCaught);
        Assert.Equal("Family office actively investing", s.Recent[0].Subject); // newest first
        Assert.Equal("jreed@fiksdit.com", s.Recent[0].Account);
    }

    [Fact]
    public void Learn_CountsUserCorrections()
    {
        var engine = Engine(new SpamFilterConfig());
        engine.Learn(Make.Msg("A", "a@x.com"), isSpam: false);
        engine.Learn(Make.Msg("B", "b@x.com"), isSpam: true);
        engine.Learn(Make.Msg("C", "c@x.com"), isSpam: true);
        Assert.Equal(1, engine.Stats.MarkedNotSpam);
        Assert.Equal(2, engine.Stats.MarkedSpam);
    }

    [Fact]
    public void Store_KeepsOnlyTheNewestCatches_AndResets()
    {
        var store = new SpamStatsStore(null);
        int changes = 0;
        store.Changed += (_, _) => changes++;
        for (int i = 0; i < SpamStats.RecentLimit + 5; i++)
            store.RecordCatch(Acct, Make.Msg("S", "s@x.com", subject: "n" + i), SpamLayer.Learning);
        var s = store.Snapshot();
        Assert.Equal(SpamStats.RecentLimit, s.Recent.Count);
        Assert.Equal("n" + (SpamStats.RecentLimit + 4), s.Recent[0].Subject);
        Assert.Equal(SpamStats.RecentLimit + 5, s.CaughtBy(SpamLayer.Learning));
        Assert.Equal(SpamStats.RecentLimit + 5, changes);

        store.Reset();
        Assert.Equal(0, store.Snapshot().TotalCaught);
        Assert.Empty(store.Snapshot().Recent);
    }

    [Fact]
    public void Store_PersistsToItsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tgea-test-stats-{Guid.NewGuid():N}.json");
        try
        {
            new SpamStatsStore(path).RecordCatch(Acct, Make.Msg("S", "s@x.com"), SpamLayer.SelfSpoof);
            Assert.Equal(1, new SpamStatsStore(path).Snapshot().CaughtBy(SpamLayer.SelfSpoof));
        }
        finally { File.Delete(path); }
    }
}
