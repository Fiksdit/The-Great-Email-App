// FILE: tests/GreatEmailApp.Tests/ServerDialerTests.cs
// Created: 2026-12-22 | Revised: 2026-12-22 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// A hung connection is dropped and dialed again (FIX-2026-12-22-004).

using System.Net;
using System.Net.Sockets;
using GreatEmailApp.Core.Services;
using Xunit;

namespace GreatEmailApp.Tests;

public class ServerDialerTests
{
    private static readonly TimeSpan[] Short = Enumerable.Repeat(TimeSpan.FromMilliseconds(40), 3).ToArray();

    private static async Task<int> Hang(CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return 0; }

    [Fact]
    public async Task HungTry_IsDroppedAndDialedAgain()
    {
        int calls = 0;
        var got = await ServerDialer.DialAsync(1, Short, (_, ct) => ++calls == 1 ? Hang(ct) : Task.FromResult(7), "test", default);
        Assert.Equal(7, got);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task EveryTryHangs_ReportsTimeoutAfterThree()
    {
        int calls = 0;
        var ex = await Assert.ThrowsAsync<SocketException>(() =>
            ServerDialer.DialAsync(1, Short, (_, ct) => { calls++; return Hang(ct); }, "test", default));
        Assert.Equal(SocketError.TimedOut, ex.SocketErrorCode);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Refused_FailsAtOnce()
    {
        int calls = 0;
        await Assert.ThrowsAsync<SocketException>(() => ServerDialer.DialAsync<int>(1, Short, (_, _) =>
        { calls++; throw new SocketException((int)SocketError.ConnectionRefused); }, "test", default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CallerCancels_StopsWithoutAnotherTry()
    {
        int calls = 0;
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServerDialer.DialAsync(1,
            new[] { TimeSpan.FromSeconds(30) }, (_, ct) => { calls++; cts.Cancel(); return Hang(ct); }, "test", cts.Token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task HungFirstAddress_SecondIsTriedNext()
    {
        var got = await ServerDialer.DialAsync(2, Short, (i, ct) => i == 0 ? Hang(ct) : Task.FromResult(i), "test", default);
        Assert.Equal(1, got);
    }

    [Fact]
    public void Addresses_AlternateBetweenIPv6AndIPv4()
    {
        var a = ServerDialer.AlternateFamilies(new[] { "::1", "::2", "10.0.0.1" }.Select(IPAddress.Parse).ToList());
        Assert.Equal(new[] { "::1", "10.0.0.1", "::2" }, a.Select(x => x.ToString()));
    }

    [Fact]
    public async Task RealSocket_Connects()
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            using var s = await ServerDialer.DialAsync("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port);
            Assert.True(s.Connected);
        }
        finally { server.Stop(); }
    }
}
