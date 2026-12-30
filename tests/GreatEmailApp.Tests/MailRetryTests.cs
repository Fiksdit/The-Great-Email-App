// FILE: tests/GreatEmailApp.Tests/MailRetryTests.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// FIX-2026-12-30-007: opening a folder or an email is tried twice.

using GreatEmailApp.Core.Services;
using MailKit;

namespace GreatEmailApp.Tests;

public class MailRetryTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task HungFirstTry_IsGivenUp_AndTriedAgain()
    {
        int n = 0;
        var r = await MailRetry.ReadAsync<string>(async ct =>
        {
            if (++n > 1) return Result.Ok("mail");
            try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { }
            return Result.Fail<string>("Cancelled.");
        }, firstTry: Short);
        Assert.Equal("mail", Assert.IsType<Result<string>.Ok>(r).Value);
        Assert.Equal(2, n);
    }

    [Fact]
    public async Task EmailThatIsGone_IsNotTriedAgain()
    {
        int n = 0;
        var r = await MailRetry.ReadAsync<string>(_ =>
        {
            n++;
            return Task.FromResult<Result<string>>(Result.Fail<string>("gone", new MessageNotFoundException("gone")));
        });
        Assert.True(MailRetry.IsGone(r));
        Assert.Equal(1, n);
    }

    [Fact]
    public async Task UserMovedOn_IsNotTriedAgain()
    {
        int n = 0;
        using var cts = new CancellationTokenSource();
        await MailRetry.ReadAsync<string>(_ => { n++; cts.Cancel(); return Task.FromResult<Result<string>>(Result.Fail<string>("Cancelled.")); }, cts.Token);
        Assert.Equal(1, n);
    }
}
