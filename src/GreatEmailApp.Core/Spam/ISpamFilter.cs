// FILE: src/GreatEmailApp.Core/Spam/ISpamFilter.cs
// Created: 2026-05-15 | Revised: 2026-12-04 | Rev: 2
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 2: optional SpamContext (own domains, own name words, known companies)
// for the sender-name and greeting checks.

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Spam;

public interface ISpamFilter
{
    /// <summary>
    /// Score a single message against the supplied config. Pure function —
    /// no IO, no IMAP. Safe to call on a hot loop. Verdict.Kind drives the
    /// engine's action (move to Junk + mark read for Kind = Spam).
    /// </summary>
    SpamVerdict Classify(Message message, SpamFilterConfig config);

    /// <summary>
    /// Same, with what the engine knows about the user (see SpamContext).
    /// Without a context the sender-name and greeting checks are skipped.
    /// </summary>
    SpamVerdict Classify(Message message, SpamFilterConfig config, SpamContext? context) =>
        Classify(message, config);
}

/// <summary>
/// What the filter needs to know about the user to judge sender names and
/// greetings. Built by SpamFilterEngine for each batch.
/// </summary>
/// <param name="OwnAddresses">The user's own email addresses.</param>
/// <param name="OwnDomains">Domains of those addresses.</param>
/// <param name="OwnNameWords">Words of the names the user sends under ("james", "reed"), from Sent mail.</param>
/// <param name="IsKnownCompanyDomain">True for a domain the user trusts or files plenty of good mail from.</param>
public sealed record SpamContext(
    IReadOnlySet<string> OwnAddresses,
    IReadOnlySet<string> OwnDomains,
    IReadOnlySet<string> OwnNameWords,
    Func<string, bool> IsKnownCompanyDomain);
