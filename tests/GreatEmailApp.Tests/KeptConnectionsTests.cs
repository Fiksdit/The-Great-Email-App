// FILE: tests/GreatEmailApp.Tests/KeptConnectionsTests.cs
// Created: 2026-12-31 | Revised: 2026-12-31 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
//
// P1-17: one signed-in connection per account is kept and reused.

using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class KeptConnectionsTests
{
    private sealed class Conn : IDisposable
    {
        public readonly TaskCompletionSource Closed = new();
        public bool IsClosed => Closed.Task.IsCompleted;
        public void Dispose() => Closed.TrySetResult();
    }

    private static readonly TimeSpan Long = TimeSpan.FromMinutes(5);

    [Fact]
    public void KeptConnection_IsHandedToOneCallerOnly()
    {
        var kept = new KeptConnections<Conn>(Long);
        var c = new Conn();
        kept.Keep("gmail", c);
        Assert.Same(c, kept.Take("gmail"));
        Assert.Null(kept.Take("gmail"));
        Assert.False(c.IsClosed);
    }

    [Fact]
    public void AnotherAccount_DoesNotGetIt()
    {
        var kept = new KeptConnections<Conn>(Long);
        kept.Keep("gmail", new Conn());
        Assert.Null(kept.Take("other"));
    }

    [Fact]
    public void SecondConnection_IsClosed_AndTheFirstStays()
    {
        var kept = new KeptConnections<Conn>(Long);
        Conn a = new(), b = new();
        kept.Keep("gmail", a);
        kept.Keep("gmail", b);
        Assert.True(b.IsClosed);
        Assert.Same(a, kept.Take("gmail"));
        Assert.False(a.IsClosed);
    }

    [Fact]
    public async Task UnusedConnection_IsClosed()
    {
        var kept = new KeptConnections<Conn>(TimeSpan.FromMilliseconds(100));
        var c = new Conn();
        kept.Keep("gmail", c);
        await c.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(kept.Take("gmail"));
    }
}
