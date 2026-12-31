// FILE: src/GreatEmailApp.Core/Services/MailRetry.cs
// Created: 2026-12-30 | Revised: 2026-12-31 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: a slow first try keeps going beside the second (FIX-2026-12-31-004).
// Reads that the user is waiting for (open a folder, open an email) get a second
// try on a new connection when the first one hangs or drops (FIX-2026-12-30-007).
// Reads only: never wrap a move, delete or send in this.

using MailKit;
using MailKit.Security;

namespace GreatEmailApp.Core.Services;

public static class MailRetry
{
    /// <summary>The second try starts after this. The first isn't dropped: on a server that
    /// answers slowly, starting over would only take longer. The first good answer wins.</summary>
    public static readonly TimeSpan FirstTry = TimeSpan.FromSeconds(15);

    public static async Task<Result<T>> ReadAsync<T>(Func<CancellationToken, Task<Result<T>>> read,
        CancellationToken ct = default, TimeSpan? firstTry = null)
    {
        var wait = firstTry ?? FirstTry;
        // A wrong password or an email that isn't there won't change on a second try.
        bool Settled(Result<T> r) => r is not Result<T>.Fail f || ct.IsCancellationRequested
            || f.Inner is AuthenticationException || IsGone(r);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var first = read(stop.Token);
            await Task.WhenAny(first, Task.Delay(wait, stop.Token)).ConfigureAwait(false);
            if (first.IsCompleted || ct.IsCancellationRequested)
            {
                var answer = await first.ConfigureAwait(false);
                return Settled(answer) ? answer : await read(stop.Token).ConfigureAwait(false);
            }

            var second = read(stop.Token);
            var done = await Task.WhenAny(first, second).ConfigureAwait(false);
            var result = await done.ConfigureAwait(false);
            if (Settled(result)) return result;
            if (done == first) return await second.ConfigureAwait(false);

            // The second failed. The first may be slow or may hang for good, so it gets one more wait.
            await Task.WhenAny(first, Task.Delay(wait, stop.Token)).ConfigureAwait(false);
            return first.IsCompleted ? await first.ConfigureAwait(false) : result;
        }
        finally { stop.Cancel(); } // whichever try is still running isn't needed
    }

    /// <summary>The server answered, but that email is no longer in that folder.</summary>
    public static bool IsGone<T>(Result<T> result) => result is Result<T>.Fail { Inner: MessageNotFoundException };
}
