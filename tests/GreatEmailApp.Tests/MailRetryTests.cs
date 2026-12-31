// FILE: tests/GreatEmailApp.Tests/MailRetryTests.cs
// Created: 2026-12-30 | Revised: 2026-12-31 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// FIX-2026-12-30-007: opening a folder or an email is tried twice.
// FIX-2026-12-31-004: a slow first try is not thrown away.

using GreatEmailApp.Core.Services;
using MailKit;

namespace GreatEmailApp.Tests;

public class MailRetryTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task HungFirstTry_IsTriedAgain()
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

    [Fact]
    public async Task SlowFirstTry_KeepsGoing_AndItsAnswerIsUsed()
    {
        int n = 0;
        var firstAnswer = new TaskCompletionSource<Result<string>>();
        var secondStarted = new TaskCompletionSource();
        var secondStopped = false;
        var reading = MailRetry.ReadAsync<string>(async ct =>
        {
            if (++n == 1) return await firstAnswer.Task.WaitAsync(ct);
            using var _ = ct.Register(() => secondStopped = true);
            secondStarted.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return Result.Fail<string>("Cancelled.");
        }, firstTry: Short);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        firstAnswer.SetResult(Result.Ok("slow mail"));
        Assert.Equal("slow mail", Assert.IsType<Result<string>.Ok>(await reading).Value);
        Assert.True(secondStopped);
    }

    [Fact]
    public async Task HungFirstTry_AndFailedSecond_StillReportsTheFailure()
    {
        int n = 0;
        var r = await MailRetry.ReadAsync<string>(async ct =>
        {
            if (++n > 1) return Result.Fail<string>("no answer");
            await Task.Delay(Timeout.Infinite, ct);
            return Result.Ok("never");
        }, firstTry: Short).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("no answer", r.AsError);
    }
}
