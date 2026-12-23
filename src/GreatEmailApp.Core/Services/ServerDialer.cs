// FILE: src/GreatEmailApp.Core/Services/ServerDialer.cs
// Created: 2026-12-22 | Revised: 2026-12-22 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Opens the TCP connection to a mail server, giving up on a hung try early and
// dialing again (FIX-2026-12-22-004). About 1 connection in 150 to the InMotion
// server never answers; Windows waits 21 s before saying so, while a new one a
// second later works. Only the dialing is repeated, before any login or command,
// so a retry can never move, delete or send anything twice.

using System.Net;
using System.Net.Sockets;

namespace GreatEmailApp.Core.Services;

public static class ServerDialer
{
    /// <summary>How long each try may take. 4 s leaves room for Windows' own two resends (at 1 s and 3 s).</summary>
    private static readonly TimeSpan[] DefaultWaits =
        { TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(10) };

    /// <summary>A connected socket. The caller owns it (MailKit closes it with the client).</summary>
    public static async Task<Socket> DialAsync(string host, int port, CancellationToken ct = default)
    {
        // An unknown host name throws here at once: dialing again wouldn't help.
        var addresses = AlternateFamilies(await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false));
        return await DialAsync(addresses.Count, DefaultWaits, async (i, token) =>
        {
            var socket = new Socket(addresses[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses[i], port, token).ConfigureAwait(false);
                return socket;
            }
            catch { socket.Dispose(); throw; }
        }, $"{host}:{port}", ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The retry rule, apart from the network so it can be tested. Tries go round
    /// the server's addresses, each at least once. A hung try is repeated; a try the
    /// server refuses moves on to the next address, and isn't repeated.
    /// </summary>
    internal static async Task<T> DialAsync<T>(int addressCount, IReadOnlyList<TimeSpan> waits,
        Func<int, CancellationToken, Task<T>> connect, string label, CancellationToken ct)
    {
        if (addressCount == 0) throw new SocketException((int)SocketError.HostNotFound);
        var refused = new HashSet<int>();
        Exception? last = null;
        int tries = Math.Max(waits.Count, addressCount);
        for (int n = 0; n < tries && refused.Count < addressCount; n++)
        {
            int address = n % addressCount;
            if (refused.Contains(address)) continue;

            var wait = waits[Math.Min(n, waits.Count - 1)];
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(wait);
            try
            {
                var result = await connect(address, limit.Token).ConfigureAwait(false);
                if (n > 0) ActivityLog.Write("CONN", $"{label}: connected on try {n + 1}");
                return result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                last = new SocketException((int)SocketError.TimedOut);
                ActivityLog.Write("CONN", $"{label}: try {n + 1} got no answer in {wait.TotalSeconds:0.#} s");
            }
            catch (SocketException ex)
            {
                last = ex;
                if (ex.SocketErrorCode != SocketError.TimedOut) refused.Add(address);
            }
        }
        throw last!;
    }

    /// <summary>IPv6 and IPv4 by turns, so a PC with broken IPv6 reaches IPv4 on the second try.</summary>
    internal static IReadOnlyList<IPAddress> AlternateFamilies(IReadOnlyList<IPAddress> found)
    {
        if (found.Count < 2) return found;
        var first = found.Where(a => a.AddressFamily == found[0].AddressFamily).ToList();
        var second = found.Where(a => a.AddressFamily != found[0].AddressFamily).ToList();
        var mixed = new List<IPAddress>();
        for (int i = 0; i < Math.Max(first.Count, second.Count); i++)
        {
            if (i < first.Count) mixed.Add(first[i]);
            if (i < second.Count) mixed.Add(second[i]);
        }
        return mixed;
    }
}
