// FILE: src/GreatEmailApp.Core/Rules/RuleOrder.cs
// Created: 2026-12-21 | Revised: 2026-12-21 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Move a rule up or down the run order (FIX-2026-12-21-001). Settings › Rules
// shows rules grouped by category, so a move steps past the next rule in the
// same group, the one the user sees beside it. The moved rule's UpdatedAt is
// bumped so the new position syncs (SyncCoordinator.MergeRules).

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Rules;

public static class RuleOrder
{
    /// <summary>
    /// Moves <paramref name="rule"/> one place up (<paramref name="up"/> true) or
    /// down within its category, or to the top / bottom of the category when
    /// <paramref name="toEnd"/> is true. Returns false when it can't move.
    /// </summary>
    public static bool Move(IList<MailRule> rules, MailRule rule, bool up, bool toEnd = false)
    {
        var from = rules.IndexOf(rule);
        if (from < 0) return false;
        var cat = rule.EffectiveCategory;
        bool Same(int i) => string.Equals(rules[i].EffectiveCategory, cat, StringComparison.OrdinalIgnoreCase);

        var target = -1;
        if (up)
        {
            for (var i = from - 1; i >= 0; i--)
                if (Same(i)) { target = i; if (!toEnd) break; }
        }
        else
        {
            for (var i = from + 1; i < rules.Count; i++)
                if (Same(i)) { target = i; if (!toEnd) break; }
        }
        if (target < 0) return false;

        rules.RemoveAt(from);
        rules.Insert(target, rule);
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        return true;
    }
}
