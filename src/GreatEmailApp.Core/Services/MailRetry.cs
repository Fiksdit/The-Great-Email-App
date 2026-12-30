// FILE: src/GreatEmailApp.Core/Services/MailRetry.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Reads that the user is waiting for (open a folder, open an email) get a second
// try on a new connection when the first one hangs or drops (FIX-2026-12-30-007).
// Reads only: never wrap a move, delete or send in this.

using MailKit;
using MailKit.Security;

namespace GreatEmailApp.Core.Services;

public static class MailRetry
{
    /// <summary>The first try is given up after this. The second has no limit, so a big
    /// email on a slow line still opens.</summary>
    public static readonly TimeSpan FirstTry = TimeSpan.FromSeconds(15);

    public static async Task<Result<T>> ReadAsync<T>(Func<CancellationToken, Task<Result<T>>> read,
        CancellationToken ct = default, TimeSpan? firstTry = null)
    {
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(firstTry ?? FirstTry);
            var first = await read(limit.Token).ConfigureAwait(false);
            // A wrong password or an email that isn't there won't change on a second try.
            if (first is not Result<T>.Fail f || ct.IsCancellationRequested
                || f.Inner is AuthenticationException || IsGone(first)) return first;
        }
        return await read(ct).ConfigureAwait(false);
    }

    /// <summary>The server answered, but that email is no longer in that folder.</summary>
    public static bool IsGone<T>(Result<T> result) => result is Result<T>.Fail { Inner: MessageNotFoundException };
}
