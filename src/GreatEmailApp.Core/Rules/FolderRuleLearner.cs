// FILE: src/GreatEmailApp.Core/Rules/FolderRuleLearner.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// "Learn rules from my folders" (P2-1h). The owner's folders already say
// where each sender's mail belongs; setting up rules by hand is the tedious
// part. Given the sender of every message in every folder, propose
// "sender → folder" for each sender whose filed mail sits (almost) all in one
// folder and that no rule handles yet. Accepted proposals go into that
// folder's "Folder: X" rule (FolderRuleBook.AddSenders).
//
// A sender is a whole company domain (creality.com covers send.store.creality.com)
// unless the domain is a shared mailbox (gmail.com) or the user's own, or the
// company's mail is split across folders — then each address on its own.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Core.Rules;

/// <param name="Entry">What goes in the rule: a domain ("creality.com") or an address.</param>
/// <param name="FiledCount">Emails from this sender in <paramref name="FolderPath"/>.</param>
/// <param name="InboxCount">Emails from this sender still in the Inbox (the rule would file new ones).</param>
/// <param name="SampleName">A display name the sender uses, to recognise it.</param>
public sealed record RuleProposal(string AccountId, string Entry, string FolderPath, int FiledCount,
    int InboxCount, string SampleName);

public static class FolderRuleLearner
{
    /// <summary>At least this many filed emails before a sender is proposed.</summary>
    public const int MinFiled = 3;
    /// <summary>Share of the sender's filed mail that must be in one folder.</summary>
    public const double MinShare = 0.9;

    /// <summary>True for folders that say nothing about where a sender belongs.</summary>
    public static bool IsNonFilingFolder(string folderPath)
    {
        var p = (folderPath ?? "").ToLowerInvariant();
        var name = FolderRuleBook.FolderName(p);
        return p == "inbox"
               || name is "sent" or "sent messages" or "sent items" or "drafts" or "outbox" or "trash"
                   or "deleted items" or "deleted messages" or "archive" or "junk" or "spam" or "needs reviewed"
               || p.Contains("spam") || p.Contains("junk");
    }

    public static List<RuleProposal> Propose(string accountId, IEnumerable<FolderSender> senders,
        IReadOnlyList<MailRule> rules, IReadOnlySet<string> ownDomains)
    {
        var all = senders.Where(s => !string.IsNullOrWhiteSpace(s.SenderEmail) && s.SenderEmail.Contains('@')).ToList();
        var inbox = all.Where(s => string.Equals(s.FolderPath, "INBOX", StringComparison.OrdinalIgnoreCase)).ToList();
        var filed = all.Where(s => !IsNonFilingFolder(s.FolderPath)).ToList();

        bool PerAddress(string domain) => IsPerAddressDomain(domain, ownDomains);

        var proposals = new List<RuleProposal>();
        var byDomain = filed.GroupBy(s => FolderRuleBook.BaseDomain(FolderRuleBook.DomainOf(s.SenderEmail)),
            StringComparer.OrdinalIgnoreCase);
        foreach (var dg in byDomain)
        {
            if (dg.Key.Length == 0) continue;
            var groups = PerAddress(FolderRuleBook.DomainOf(dg.First().SenderEmail))
                ? dg.GroupBy(s => s.SenderEmail, StringComparer.OrdinalIgnoreCase).Select(g => (Entry: g.Key, Items: g.ToList()))
                : new[] { (Entry: dg.Key, Items: dg.ToList()) };

            foreach (var (entry, items) in groups)
            {
                var p = TryPropose(accountId, entry, items, inbox, rules);
                if (p is not null) { proposals.Add(p); continue; }
                // Company split across folders: each address may still have one home.
                if (entry == dg.Key && items.Select(i => i.SenderEmail).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                    foreach (var ag in items.GroupBy(i => i.SenderEmail, StringComparer.OrdinalIgnoreCase))
                        if (TryPropose(accountId, ag.Key, ag.ToList(), inbox, rules) is { } ap) proposals.Add(ap);
            }
        }
        return proposals
            .OrderByDescending(p => p.InboxCount > 0)
            .ThenByDescending(p => p.InboxCount)
            .ThenByDescending(p => p.FiledCount)
            .ThenBy(p => p.Entry, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Shared mailboxes (gmail.com) and the user's own domain say
    /// nothing about who the sender is: rule on the address there.</summary>
    public static bool IsPerAddressDomain(string domain, IReadOnlySet<string> ownDomains) =>
        SpamFilter.SharedMailDomains.Contains(domain) || ownDomains.Contains(domain)
        || ownDomains.Contains(FolderRuleBook.BaseDomain(domain));

    /// <summary>What a rule for this sender lists: the company domain, or the
    /// address for a shared mailbox / own domain.</summary>
    public static string EntryFor(string senderEmail, IReadOnlySet<string> ownDomains)
    {
        var email = (senderEmail ?? "").Trim().ToLowerInvariant();
        var domain = FolderRuleBook.DomainOf(email);
        if (domain.Length == 0) return email;
        return IsPerAddressDomain(domain, ownDomains) ? email : FolderRuleBook.BaseDomain(domain);
    }

    private static RuleProposal? TryPropose(string accountId, string entry, List<FolderSender> items,
        List<FolderSender> inbox, IReadOnlyList<MailRule> rules)
    {
        if (items.Count < MinFiled) return null;
        var top = items.GroupBy(i => i.FolderPath, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).First();
        if (top.Count() < MinFiled || top.Count() < MinShare * items.Count) return null;

        // Already handled: a rule files this sender's mail (anywhere) — leave it.
        var sample = items[0];
        if (FolderRuleBook.CoveringRule(rules, accountId, sample.SenderName, sample.SenderEmail) is not null) return null;

        bool Matches(FolderSender s) => entry.Contains('@')
            ? string.Equals(s.SenderEmail, entry, StringComparison.OrdinalIgnoreCase)
            : string.Equals(FolderRuleBook.BaseDomain(FolderRuleBook.DomainOf(s.SenderEmail)), entry, StringComparison.OrdinalIgnoreCase);

        var name = items.Select(i => i.SenderName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "";
        return new RuleProposal(accountId, entry, top.Key, top.Count(), inbox.Count(Matches), name);
    }
}
