// FILE: tests/GreatEmailApp.Tests/SpamFilterEngineTests.cs
// Created: 2026-12-03 | Revised: 2026-12-30 | Rev: 3
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 3: which folders training learns from (FIX-2026-12-30-001).
// Rev 2: an account added mid-session (FIX-2026-12-22-002).
//
// SpamFilterEngine — trusting recipients and the Sent-folder rescan
// (FIX-2026-12-02-003), the from-yourself spoof check (FIX-2026-12-02-002),
// and what ApplyAsync does on the server.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class SpamFilterEngineTests
{
    private const string Own = "jreed@fiksdit.com";
    private static readonly Account OwnAccount = Make.Account(Own);

    private sealed record Rig(SpamFilterEngine Engine, MemSpamStore Store, FakeImap Imap, string ModelPath);

    private static Rig Build(SpamFilterConfig? cfg = null, IEnumerable<Message>? sent = null)
    {
        var store = new MemSpamStore(cfg);
        var (svc, fake) = FakeImap.Create();
        var sentFolder = new Folder { Id = "s", Name = "Sent", FullPath = "INBOX.Sent", Special = SpecialFolder.Sent };
        fake.Handlers["ListFoldersAsync"] = _ => Task.FromResult<Result<List<Folder>>>(Result.Ok(new List<Folder> { sentFolder }));
        fake.Handlers["ListMessagesAsync"] = _ => Task.FromResult<Result<List<Message>>>(Result.Ok((sent ?? Array.Empty<Message>()).ToList()));
        fake.Handlers["SetSeenAsync"] = _ => Task.FromResult<Result<bool>>(Result.Ok(true));
        fake.Handlers["MoveToNamedPathAsync"] = _ => Task.FromResult<Result<string>>(Result.Ok("INBOX.All Spam.TGEA"));
        var modelPath = Path.Combine(Path.GetTempPath(), $"tgea-test-model-{Guid.NewGuid():N}.json"); // only created if a test trains: starts untrained
        var engine = new SpamFilterEngine(store, new SpamFilter(), new MemAccountStore(OwnAccount),
            new MemCredentialStore(), svc, new IdlePoller(), modelPath);
        return new Rig(engine, store, fake, modelPath);
    }

    private static Message SentMail(string name, string to, DateTimeOffset at, string cc = "") =>
        Make.Msg(name, Own, subject: "Re: work", unread: false, sentAt: at, to: to, cc: cc);

    // ----- TrustRecipients ----- //

    [Fact]
    public void TrustRecipients_AddsLowercase_SkipsOwnAndJunk()
    {
        var rig = Build(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "old@x.com" } });
        rig.Engine.TrustRecipients(new[] { "Jay.Phillips@Petfolk.com", Own, "not-an-address", " " });
        Assert.Contains("jay.phillips@petfolk.com", rig.Store.Config.TrustedSenders);
        Assert.DoesNotContain(rig.Store.Config.TrustedSenders, s => s.Equals(Own, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, rig.Store.Config.TrustedSenders.Count);
    }

    [Fact]
    public void TrustRecipients_NothingNew_DoesNotSave()
    {
        var rig = Build(new SpamFilterConfig { TrustedSenders = { "a@b.com" } });
        rig.Engine.TrustRecipients(new[] { "A@B.com" });
        Assert.Equal(0, rig.Store.Saves);
    }

    // ----- Sent scan ----- //

    [Fact]
    public async Task FirstRun_TrustsToAndCc_AndSetsWatermark()
    {
        var rig = Build(sent: new[] { SentMail("James", "Jay <jay@petfolk.com>", DateTimeOffset.UtcNow, cc: "brandon@petfolk.com") });
        await rig.Engine.BootstrapTrustedSendersAsync();
        Assert.Contains("jay@petfolk.com", rig.Store.Config.TrustedSenders);
        Assert.Contains("brandon@petfolk.com", rig.Store.Config.TrustedSenders);
        Assert.True(rig.Store.Config.TrustedBootstrapDone);
        Assert.NotNull(rig.Store.Config.TrustedSentScanThrough);
    }

    [Fact]
    public async Task Rescan_OnlyAddsMailNewerThanWatermarkMinusADay()
    {
        var mark = DateTimeOffset.UtcNow.AddDays(-10);
        var cfg = new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" }, TrustedSentScanThrough = mark };
        var rig = Build(cfg, new[]
        {
            SentMail("James", "new@client.com", mark.AddHours(2)),
            SentMail("James", "overlap@client.com", mark.AddHours(-12)),   // inside the one-day overlap
            SentMail("James", "removed@client.com", mark.AddDays(-5)),     // before it: a manual removal sticks
        });
        await rig.Engine.BootstrapTrustedSendersAsync();
        Assert.Contains("new@client.com", rig.Store.Config.TrustedSenders);
        Assert.Contains("overlap@client.com", rig.Store.Config.TrustedSenders);
        Assert.DoesNotContain("removed@client.com", rig.Store.Config.TrustedSenders);
        Assert.True(rig.Store.Config.TrustedSentScanThrough > mark);
    }

    [Fact]
    public async Task Rescan_RunsOncePerSession()
    {
        var cfg = new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } };
        var rig = Build(cfg, new[] { SentMail("James", "a@client.com", DateTimeOffset.UtcNow) });
        await rig.Engine.BootstrapTrustedSendersAsync();
        var listCalls = rig.Imap.Calls.Count(c => c.Method == "ListMessagesAsync");
        await rig.Engine.BootstrapTrustedSendersAsync();
        Assert.Equal(listCalls, rig.Imap.Calls.Count(c => c.Method == "ListMessagesAsync"));
    }

    // ----- Self-spoof ----- //

    [Fact]
    public void SelfSpoof_IsOffUntilSentNamesAreKnown() =>
        Assert.False(Build().Engine.IsSelfSpoof(Make.Msg("Digital License Center", Own)));

    [Theory]
    [InlineData("Digital License Center", Own, true)]
    [InlineData("James Reed", Own, false)]
    [InlineData("James", Own, false)]
    [InlineData(Own, Own, false)]            // bare address as the name
    [InlineData("", Own, false)]
    [InlineData("Digital License Center", "someone@else.com", false)]
    public async Task SelfSpoof_JudgesNamesAgainstSentMail(string name, string email, bool spoof)
    {
        var rig = Build(sent: new[]
        {
            SentMail("James Reed", "a@client.com", DateTimeOffset.UtcNow),
            SentMail("James", "b@client.com", DateTimeOffset.UtcNow),
        });
        await rig.Engine.BootstrapTrustedSendersAsync();
        Assert.Equal(spoof, rig.Engine.IsSelfSpoof(Make.Msg(name, email)));
    }

    [Fact]
    public async Task SelfSpoof_AccountAddedMidSession_WaitsForItsOwnSentMail()
    {
        // FIX-2026-12-22-002: info@ was added after the session's Sent scan, and
        // its "Fiks'd IT" daily reports to jreed@ went to spam as spoofed.
        const string info = "info@fiksdit.com";
        var accounts = new MemAccountStore(OwnAccount);
        var (svc, fake) = FakeImap.Create();
        fake.Handlers["ListFoldersAsync"] = _ => Task.FromResult<Result<List<Folder>>>(Result.Ok(new List<Folder>
            { new() { Id = "s", Name = "Sent", FullPath = "INBOX.Sent", Special = SpecialFolder.Sent } }));
        fake.Handlers["ListMessagesAsync"] = args => Task.FromResult<Result<List<Message>>>(Result.Ok(new List<Message>
        {
            ((Account)args[0]!).EmailAddress == info
                ? Make.Msg("Fiks'd IT Corp", info, to: "a@client.com")
                : Make.Msg("James Reed", Own, to: "b@client.com"),
        }));
        var engine = new SpamFilterEngine(new MemSpamStore(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } }),
            new SpamFilter(), accounts, new MemCredentialStore(), svc, new IdlePoller(),
            Path.Combine(Path.GetTempPath(), $"tgea-test-model-{Guid.NewGuid():N}.json"));

        await engine.BootstrapTrustedSendersAsync();
        accounts.Add(Make.Account(info));
        Assert.False(engine.IsSelfSpoof(Make.Msg("Fiks'd IT", info)));                 // not read yet: don't judge
        Assert.True(engine.IsSelfSpoof(Make.Msg("Digital License Center", Own)));      // jreed@ still protected

        await engine.BootstrapTrustedSendersAsync();                                   // next poll reads info@'s Sent
        Assert.False(engine.IsSelfSpoof(Make.Msg("Fiks'd IT", info)));
        Assert.True(engine.IsSelfSpoof(Make.Msg("Digital License Center", info)));     // and now info@ is protected too
    }

    // ----- Which folders training learns from ----- //

    [Theory]
    [InlineData("INBOX.All Spam.Needs Reviewed", 0, 0)]        // not judged yet
    [InlineData("INBOX.All Spam.Not Spam", 0, 0)]              // good mail in a spam-named folder
    [InlineData("All Spam/needs reviewed", 0, 0)]              // '/' servers, any case
    [InlineData("INBOX.All Spam.Needs Reviewed.Banks", 0, 0)]  // a folder inside it
    [InlineData("INBOX.All Spam.TGEA", 1, 0)]                  // still learned as spam
    [InlineData("INBOX.spam", 1, 0)]
    [InlineData("INBOX.Clients", 0, 1)]                        // still learned as good
    public async Task Retrain_LearnsOnlyFromDecidedFolders(string path, int spam, int good)
    {
        // FIX-2026-12-30-001: 174 emails waiting for review counted as spam examples.
        var rig = Build(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } });
        var folder = new Folder { Id = "f", Name = path.Split('.', '/')[^1], FullPath = path };
        rig.Imap.Handlers["ListFoldersAsync"] = _ => Task.FromResult<Result<List<Folder>>>(Result.Ok(new List<Folder> { folder }));
        rig.Imap.Handlers["ListMessagesAsync"] = _ => Task.FromResult<Result<List<Message>>>(
            Result.Ok(new List<Message> { Make.Msg("Valor", "news@valor.example") }));
        try
        {
            var status = ((Result<SpamModelStatus>.Ok)await rig.Engine.RetrainAsync()).Value;
            Assert.Equal((spam, good), (status.SpamExamples, status.GoodExamples));
        }
        finally { File.Delete(rig.ModelPath); } // training saves the model
    }

    // ----- ApplyAsync ----- //

    [Fact]
    public async Task Apply_MovesUnreadBrandPhishToTgea()
    {
        var rig = Build(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "x@y.com" } });
        var r = await rig.Engine.ApplyAsync(OwnAccount, "INBOX", new[] { Make.Msg("DocuSign", "support@symbiosis1.net", id: "42") });
        Assert.Equal(1, ((Result<SpamFilterResult>.Ok)r).Value.Filtered);
        var move = rig.Imap.Calls.Single(c => c.Method == "MoveToNamedPathAsync");
        Assert.Equal(new[] { "All Spam", "TGEA" }, (IReadOnlyList<string>)move.Args[4]!);
        // Seen is set before the move (the move changes the UID).
        Assert.True(rig.Imap.Calls.FindIndex(c => c.Method == "SetSeenAsync")
                  < rig.Imap.Calls.FindIndex(c => c.Method == "MoveToNamedPathAsync"));
    }

    [Fact]
    public async Task Apply_LeavesReadMailAndTrustedSendersAlone()
    {
        var rig = Build(new SpamFilterConfig { TrustedBootstrapDone = true, TrustedSenders = { "support@symbiosis1.net" } });
        await rig.Engine.ApplyAsync(OwnAccount, "INBOX", new[]
        {
            Make.Msg("DocuSign", "support@symbiosis1.net", id: "1"),                // trusted
            Make.Msg("DocuSign", "support@shutterlyperfect.net", id: "2", unread: false), // already read
        });
        Assert.DoesNotContain(rig.Imap.Calls, c => c.Method == "MoveToNamedPathAsync");
    }
}
