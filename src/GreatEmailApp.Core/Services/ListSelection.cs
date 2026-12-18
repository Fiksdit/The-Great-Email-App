// FILE: src/GreatEmailApp.Core/Services/ListSelection.cs
// Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Multi-select rules for the mail list (P1-12), the way Windows lists work:
//   click            → just that row; it becomes the anchor
//   Ctrl+click       → add or remove that row; it becomes the anchor
//   Shift+click      → every row from the anchor to that row (replaces the rest)
//   Ctrl+Shift+click → adds that range to what's already selected
// Rows are list positions, so the view model maps them back to messages.

namespace GreatEmailApp.Core.Services;

public static class ListSelection
{
    /// <param name="selected">Positions selected now.</param>
    /// <param name="anchor">Position of the last plain or Ctrl click; null = none.</param>
    /// <param name="clicked">Position just clicked.</param>
    /// <returns>The new selection and the new anchor.</returns>
    public static (HashSet<int> Selected, int Anchor) Click(
        IReadOnlyCollection<int> selected, int? anchor, int clicked, bool ctrl, bool shift)
    {
        if (shift)
        {
            int from = anchor ?? clicked;
            var range = Enumerable.Range(Math.Min(from, clicked), Math.Abs(from - clicked) + 1);
            var result = ctrl ? new HashSet<int>(selected) : new HashSet<int>();
            result.UnionWith(range);
            return (result, from);   // the anchor stays put, so Shift+clicks can re-aim
        }
        if (ctrl)
        {
            var result = new HashSet<int>(selected);
            if (!result.Remove(clicked)) result.Add(clicked);
            return (result, clicked);
        }
        return (new HashSet<int> { clicked }, clicked);
    }
}
