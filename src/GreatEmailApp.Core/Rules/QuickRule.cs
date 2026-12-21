// FILE: src/GreatEmailApp.Core/Rules/QuickRule.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Right-click an email → "Create rule…" (P2-1i). Turns a few choices — this
// sender / its domain / a subject line (optionally only from this sender),
// and move / priority / flag / mark read / Trash — into a rule:
//   * a plain "move this sender or domain" joins the folder's "Folder: X"
//     rule (FolderRuleBook), like Learn from my folders;
//   * anything else is its own rule, placed just ABOVE the first rule that
//     already catches this email, so it actually runs (a catch-all such as
//     "Federated: everything else" would otherwise stop it).
// Subjects are cleaned of Re:/Fw:, dates and numbers; what's left is kept as
// "pieces" that must all appear, so tomorrow's "Daily Report … December 14"
// matches too.

using System.Text.RegularExpressions;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Rules;

public enum QuickWho { Sender, Domain, Subject }

/// <param name="SubjectText">Cleaned subject as shown to the user; " … " separates pieces.</param>
/// <param name="MoveToFolder">Folder path, or null for no move.</param>
public sealed record QuickRuleChoice(QuickWho Who, string SubjectText, bool SubjectOnlyFromSender,
    string? MoveToFolder, bool Priority, bool Flag, bool MarkRead, bool Trash);

/// <param name="RuleId">The rule that now handles this email (new or the folder rule).</param>
/// <param name="Summary">One line for the status bar.</param>
public sealed record QuickRuleResult(string RuleId, bool JoinedFolderRule, string Summary);

public static class QuickRule
{
    public const string PieceSeparator = " … ";

    /// <summary>The sender's address, lower case.</summary>
    public static string SenderEntry(Message m) => (m.SenderEmail ?? "").Trim().TrimEnd('>').ToLowerInvariant();

    /// <summary>The sender's company domain ("send.store.creality.com" → "creality.com").</summary>
    public static string DomainEntry(Message m) => FolderRuleBook.BaseDomain(FolderRuleBook.DomainOf(m.SenderEmail));

    // ----------------------------------------------------------------- //
    // Subject cleaning
    // ----------------------------------------------------------------- //

    private static readonly Regex Prefix = new(@"^\s*((re|fw|fwd|aw|sv)\s*(\[\d+\])?\s*:|\[(external|ext)\])\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string Month = @"(jan(uary)?|feb(ruary)?|mar(ch)?|apr(il)?|may|june?|july?|aug(ust)?|sep(t(ember)?)?|oct(ober)?|nov(ember)?|dec(ember)?)";
    private const string Weekday = @"(mon|tues?|wed(nes)?|thu(rs)?|fri|sat(ur)?|sun)(day)?";

    // Order matters: whole dates before bare numbers.
    private static readonly Regex[] Variable =
    {
        new($@"\b{Weekday}\b,?", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new($@"\b{Month}\.?\s+\d{{1,2}}(st|nd|rd|th)?(,?\s+\d{{2,4}})?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new($@"\b\d{{1,2}}(st|nd|rd|th)?\s+{Month}\.?(,?\s+\d{{2,4}})?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b\d{1,4}[/.-]\d{1,2}([/.-]\d{1,4})?\b", RegexOptions.Compiled),
        new(@"\b\d{1,2}:\d{2}(:\d{2})?\s*([ap]\.?m\.?)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"#?[A-Za-z]*\d[\w-]*", RegexOptions.Compiled), // ids: 10447, #226544, WO#2264, BS0144707
    };

    private static readonly Regex EdgeWords = new(@"^(on|for|at|of|from|to|by|and|the|is|-|–|—|:|#|\|)\s+|\s+(on|for|at|of|from|to|by|and|the|is|-|–|—|:|#|\|)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Subject without Re:/Fw:, dates, times and ids, as pieces joined by
    /// " … " ("Invoice #: … Received on … by FSS"). Falls back to the plain
    /// subject (prefix removed) when nothing meaningful is left.
    /// </summary>
    public static string CleanSubject(string? subject)
    {
        var s = subject ?? "";
        while (Prefix.IsMatch(s)) s = Prefix.Replace(s, "", 1);
        var plain = s.Trim();

        foreach (var rx in Variable) s = rx.Replace(s, "\u0001");
        // Commas and quotes can't sit inside a rule value (list / phrase syntax).
        s = s.Replace(',', '\u0001').Replace('"', '\u0001').Replace(';', '\u0001');

        var pieces = s.Split('\u0001')
            .Select(p => Regex.Replace(p, @"\s+", " ").Trim())
            .Select(TrimEdges)
            .Where(p => p.Count(char.IsLetter) >= 2)
            .ToList();
        if (pieces.Count == 0 || pieces.Sum(p => p.Length) < 4)
            return Regex.Replace(plain.Replace(',', ' ').Replace('"', ' ').Replace(';', ' '), @"\s+", " ").Trim();
        return string.Join(PieceSeparator, pieces);
    }

    private static string TrimEdges(string p)
    {
        string prev;
        do { prev = p; p = EdgeWords.Replace(p, "").Trim(' ', '-', '–', '—', ':', '|', '(', ')', '[', ']', '.'); }
        while (p != prev);
        return p;
    }

    /// <summary>The rule value for the user's (possibly edited) subject text:
    /// each " … " piece becomes a quoted phrase that must appear.</summary>
    public static string SubjectValue(string subjectText) =>
        string.Join(" ", (subjectText ?? "")
            .Split(new[] { "…", "..." }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Replace("\"", "").Replace(",", " ").Replace(";", " ").Trim())
            .Where(p => p.Length > 0)
            .Select(p => p.Contains(' ') ? $"\"{p}\"" : p));

    // ----------------------------------------------------------------- //
    // Building the rule
    // ----------------------------------------------------------------- //

    /// <summary>Index of the first enabled rule for this account that already matches the email; -1 if none.</summary>
    public static int FirstMatchIndex(IReadOnlyList<MailRule> rules, Message m)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            if (!r.IsEnabled) continue;
            if (!string.IsNullOrEmpty(r.AccountId) && r.AccountId != m.AccountId) continue;
            if (RulesEngine.Matches(r, m)) return i;
        }
        return -1;
    }

    /// <summary>Apply the choices to <paramref name="all"/> (caller saves).</summary>
    public static QuickRuleResult Apply(List<MailRule> all, Message m, QuickRuleChoice c)
    {
        var move = c.Trash ? null : (string.IsNullOrWhiteSpace(c.MoveToFolder) ? null : c.MoveToFolder.Trim());
        if (move is null && !c.Trash && !c.Priority && !c.Flag && !c.MarkRead)
            throw new ArgumentException("Pick at least one thing for the rule to do.");

        var entry = c.Who switch
        {
            QuickWho.Sender => SenderEntry(m),
            QuickWho.Domain => DomainEntry(m),
            _ => "",
        };
        var subjectValue = c.Who == QuickWho.Subject ? SubjectValue(c.SubjectText) : "";
        if (c.Who != QuickWho.Subject && entry.Length == 0) throw new ArgumentException("This email has no sender address.");
        if (c.Who == QuickWho.Subject && subjectValue.Length == 0) throw new ArgumentException("Type the words the subject should contain.");

        var firstMatch = FirstMatchIndex(all, m);
        var onlyMove = move is not null && !c.Priority && !c.Flag && !c.MarkRead && c.Who != QuickWho.Subject;

        // Plain "file this sender/domain": join the folder's rule when it runs
        // before anything else that catches this email.
        if (onlyMove)
        {
            var folderRuleIdx = all.FindIndex(r => FolderRuleBook.TargetsFolder(r, m.AccountId, move!)
                                                   && FolderRuleBook.IsSenderList(r) && r.AccountId == m.AccountId
                                                   && r.Name.StartsWith("Folder:", StringComparison.Ordinal));
            if (firstMatch < 0 || (folderRuleIdx >= 0 && folderRuleIdx <= firstMatch))
            {
                FolderRuleBook.AddSenders(all, m.AccountId, move!, new[] { entry });
                var fr = all.First(r => FolderRuleBook.TargetsFolder(r, m.AccountId, move!) && FolderRuleBook.IsSenderList(r)
                                        && r.Name.StartsWith("Folder:", StringComparison.Ordinal));
                return new QuickRuleResult(fr.Id, true, $"Mail from {entry} will be filed in {Display(move!)}.");
            }
        }

        var rule = new MailRule
        {
            Id = Guid.NewGuid().ToString("N"),
            AccountId = string.IsNullOrEmpty(m.AccountId) ? null : m.AccountId,
            Category = MailRule.OrganizingCategory,
            Match = RuleMatch.All,
            StopOnMatch = move is not null || c.Trash,
        };
        if (c.Who == QuickWho.Subject)
        {
            rule.Conditions.Add(new RuleCondition { Field = RuleField.Subject, Op = RuleOp.Contains, Value = subjectValue });
            if (c.SubjectOnlyFromSender && SenderEntry(m).Length > 0)
                rule.Conditions.Add(new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = SenderEntry(m) });
        }
        else rule.Conditions.Add(new RuleCondition { Field = RuleField.From, Op = RuleOp.Contains, Value = entry });

        // Marks first, then the move: a mark after the move would hit a message
        // that's no longer where the rule found it.
        if (c.Priority) rule.Actions.Add(new RuleActionItem { Type = RuleAction.Flag, Value = RuleActionItem.PriorityValue });
        if (c.Flag) rule.Actions.Add(new RuleActionItem { Type = RuleAction.Flag, Value = "" });
        if (c.MarkRead) rule.Actions.Add(new RuleActionItem { Type = RuleAction.MarkRead, Value = "" });
        if (c.Trash) rule.Actions.Add(new RuleActionItem { Type = RuleAction.Delete, Value = "" });
        else if (move is not null) rule.Actions.Add(new RuleActionItem { Type = RuleAction.MoveToFolder, Value = move });

        var who = c.Who == QuickWho.Subject
            ? $"Subject: {c.SubjectText.Trim()}" + (c.SubjectOnlyFromSender ? $" (from {SenderEntry(m)})" : "")
            : entry;
        var what = string.Join(", ", new[]
        {
            c.Priority ? "priority" : null, c.Flag ? "flag" : null, c.MarkRead ? "mark read" : null,
            c.Trash ? "Trash" : move is not null ? Display(move) : null,
        }.Where(x => x is not null));
        rule.Name = $"{who} → {what}";

        if (firstMatch >= 0) all.Insert(firstMatch, rule); else all.Add(rule);
        return new QuickRuleResult(rule.Id, false, $"New rule: {rule.Name}.");
    }

    /// <summary>"INBOX.Vendors.Valor" → "Vendors › Valor".</summary>
    public static string Display(string path)
    {
        var p = path.StartsWith("INBOX.", StringComparison.OrdinalIgnoreCase) || path.StartsWith("INBOX/", StringComparison.OrdinalIgnoreCase)
            ? path[6..] : path;
        return p.Replace(".", " › ").Replace("/", " › ");
    }
}
