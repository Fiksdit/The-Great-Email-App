// FILE: src/GreatEmailApp.Core/Rules/FolderRuleBook.cs
// Created: 2026-12-21 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: RuleHolding (FIX-2026-12-30-005).
//
// Folder rules (P2-1c) as shared code: "a folder owns a list of senders",
// stored as one ordinary "Folder: X" MailRule (Match Any, one From-contains
// condition per entry, one Move action). Moved out of FolderRulesDialog so
// rule learning (P2-1h: "Learn from my folders", "always file X here") adds
// senders exactly the same way.

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Rules;

public static class FolderRuleBook
{
    /// <summary>True when the rule moves mail into <paramref name="folderPath"/> for this account.</summary>
    public static bool TargetsFolder(MailRule r, string accountId, string folderPath) =>
        (string.IsNullOrEmpty(r.AccountId) || r.AccountId == accountId)
        && r.Actions.Any(a => a.Type == RuleAction.MoveToFolder
                              && string.Equals(a.Value?.Trim(), folderPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>A rule whose senders can be listed and edited one by one:
    /// only From conditions, OR-ed together (or just one), and the only
    /// action is the move.</summary>
    public static bool IsSenderList(MailRule r) =>
        r.Conditions.Count > 0
        && r.Conditions.All(c => c.Field == RuleField.From && c.Op is RuleOp.Contains or RuleOp.EndsWith or RuleOp.Equals)
        && (r.Match == RuleMatch.Any || r.Conditions.Count == 1)
        && r.Actions.Count == 1;

    /// <summary>"From ends with" holds a comma list (see RulesEngine); other
    /// operators hold one value.</summary>
    public static IEnumerable<string> SplitEntries(RuleCondition c) =>
        c.Op == RuleOp.EndsWith
            ? c.Value.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : new[] { c.Value.Trim() };

    /// <summary>Last segment of a folder path ("INBOX.Vendors.Valor" → "Valor").</summary>
    public static string FolderName(string folderPath)
    {
        var p = (folderPath ?? "").TrimEnd('.', '/');
        var i = p.LastIndexOfAny(new[] { '.', '/' });
        return i >= 0 ? p[(i + 1)..] : p;
    }

    /// <summary>
    /// Add <paramref name="entries"/> (addresses or domains) to the folder's
    /// "Folder: X" rule in <paramref name="all"/>, creating it if needed.
    /// Entries already listed are skipped. Bumps UpdatedAt so the change syncs.
    /// Returns the entries actually added. Caller saves the list.
    /// </summary>
    public static List<string> AddSenders(List<MailRule> all, string accountId, string folderPath, IEnumerable<string> entries)
    {
        var existing = all.Where(r => TargetsFolder(r, accountId, folderPath) && IsSenderList(r))
            .SelectMany(r => r.Conditions.SelectMany(SplitEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = entries.Select(e => e.Trim()).Where(e => e.Length > 1 && existing.Add(e)).ToList();
        if (wanted.Count == 0) return wanted;

        var rule = all.FirstOrDefault(r => TargetsFolder(r, accountId, folderPath) && IsSenderList(r)
                                           && r.AccountId == accountId && r.Match == RuleMatch.Any
                                           && r.Name.StartsWith("Folder:", StringComparison.Ordinal));
        if (rule is null)
        {
            rule = new MailRule
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = $"Folder: {FolderName(folderPath)}",
                Category = MailRule.OrganizingCategory,
                AccountId = accountId,
                Match = RuleMatch.Any,
                StopOnMatch = true,
                Actions = new List<RuleActionItem> { new() { Type = RuleAction.MoveToFolder, Value = folderPath } },
            };
            all.Add(rule);
        }
        foreach (var w in wanted)
            rule.Conditions.Add(new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = w });
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        return wanted;
    }

    /// <summary>
    /// The rule that files <paramref name="entry"/> into this folder. Look it up here
    /// after AddSenders: a folder can have several "Folder: X" rules, and taking the
    /// first one ran the wrong rule (FIX-2026-12-30-005).
    /// </summary>
    public static MailRule? RuleHolding(IEnumerable<MailRule> all, string accountId, string folderPath, string entry) =>
        all.FirstOrDefault(r => TargetsFolder(r, accountId, folderPath) && IsSenderList(r)
                                && r.Conditions.SelectMany(SplitEntries).Contains(entry.Trim(), StringComparer.OrdinalIgnoreCase));

    // --------------------------------------------------------------------- //
    // Sender matching (same From logic as RulesEngine, From conditions only)
    // --------------------------------------------------------------------- //

    /// <summary>True when the rule's From conditions match this sender.
    /// Rules with no From condition never match here.</summary>
    public static bool RuleMatchesSender(MailRule r, string? senderName, string? senderEmail)
    {
        var hay = $"{senderName} {senderEmail}";
        var addr = (senderEmail ?? "").Trim().TrimEnd('>');
        bool One(RuleCondition c) => c.Field == RuleField.From && c.Op switch
        {
            RuleOp.Contains => c.Value.Split(',', ';').Select(v => v.Trim()).Where(v => v.Length > 0)
                .Any(v => v.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .All(t => hay.Contains(t.Trim('"'), StringComparison.OrdinalIgnoreCase))),
            RuleOp.Equals => hay.Equals(c.Value.Trim(), StringComparison.OrdinalIgnoreCase)
                             || addr.Equals(c.Value.Trim(), StringComparison.OrdinalIgnoreCase),
            RuleOp.StartsWith => hay.StartsWith(c.Value.Trim(), StringComparison.OrdinalIgnoreCase),
            RuleOp.EndsWith => SplitEntries(c).Any(e => addr.EndsWith(e, StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
        var fromConds = r.Conditions.Where(c => c.Field == RuleField.From).ToList();
        if (fromConds.Count == 0) return false;
        // A Match-All rule with non-From conditions (e.g. "Required Action":
        // From + Subject) only catches some of a sender's mail: not a cover.
        if (r.Match == RuleMatch.All && fromConds.Count != r.Conditions.Count) return false;
        return r.Match == RuleMatch.Any ? fromConds.Any(One) : fromConds.All(One);
    }

    /// <summary>The first enabled rule for this account that files every
    /// email from this sender somewhere (has a Move or Delete action), or null.</summary>
    public static MailRule? CoveringRule(IEnumerable<MailRule> rules, string accountId, string? senderName, string? senderEmail) =>
        rules.FirstOrDefault(r => r.IsEnabled
            && (string.IsNullOrEmpty(r.AccountId) || r.AccountId == accountId)
            && r.Actions.Any(a => a.Type is RuleAction.MoveToFolder or RuleAction.Delete)
            && RuleMatchesSender(r, senderName, senderEmail));

    // --------------------------------------------------------------------- //
    // Domains
    // --------------------------------------------------------------------- //

    public static string DomainOf(string? email)
    {
        var e = (email ?? "").Trim().TrimEnd('>');
        var at = e.LastIndexOf('@');
        return at < 0 ? "" : e[(at + 1)..].ToLowerInvariant();
    }

    private static readonly HashSet<string> CountrySecondLevels =
        new(StringComparer.OrdinalIgnoreCase) { "co", "com", "org", "net", "ac", "gov", "edu", "ne", "or" };

    /// <summary>"send.store.creality.com" → "creality.com" so one entry covers
    /// every subdomain a company mails from; "shop.co.uk" keeps three labels.</summary>
    public static string BaseDomain(string domain)
    {
        var parts = (domain ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return domain ?? "";
        var take = parts[^1].Length == 2 && CountrySecondLevels.Contains(parts[^2]) ? 3 : 2;
        return string.Join('.', parts[^Math.Min(take, parts.Length)..]);
    }
}
