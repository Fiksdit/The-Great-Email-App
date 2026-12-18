// FILE: tests/GreatEmailApp.Tests/ListSelectionTests.cs
// Created: 2026-12-17 | Revised: 2026-12-17 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Mail-list multi-select rules (P1-12): click, Ctrl+click, Shift+click,
// Ctrl+Shift+click, the way Windows lists behave.

using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class ListSelectionTests
{
    private static int[] Sorted(HashSet<int> s) => s.OrderBy(i => i).ToArray();

    [Fact]
    public void PlainClick_SelectsOnlyThatRow()
    {
        var (sel, anchor) = ListSelection.Click(new[] { 1, 2, 3 }, 1, 5, ctrl: false, shift: false);
        Assert.Equal(new[] { 5 }, Sorted(sel));
        Assert.Equal(5, anchor);
    }

    [Fact]
    public void CtrlClick_AddsThenRemoves()
    {
        var (sel, anchor) = ListSelection.Click(new[] { 1 }, 1, 4, ctrl: true, shift: false);
        Assert.Equal(new[] { 1, 4 }, Sorted(sel));
        Assert.Equal(4, anchor);
        (sel, _) = ListSelection.Click(sel, anchor, 1, ctrl: true, shift: false);
        Assert.Equal(new[] { 4 }, Sorted(sel));
    }

    [Fact]
    public void ShiftClick_SelectsRangeFromAnchor_EitherDirection()
    {
        Assert.Equal(new[] { 2, 3, 4, 5 }, Sorted(ListSelection.Click(new[] { 2 }, 2, 5, false, true).Selected));
        Assert.Equal(new[] { 0, 1, 2 }, Sorted(ListSelection.Click(new[] { 2 }, 2, 0, false, true).Selected));
    }

    [Fact]
    public void ShiftClick_KeepsAnchor_SoASecondShiftClickReAims()
    {
        var (sel, anchor) = ListSelection.Click(new[] { 3 }, 3, 6, false, true);
        Assert.Equal(3, anchor);
        (sel, _) = ListSelection.Click(sel, anchor, 1, false, true);
        Assert.Equal(new[] { 1, 2, 3 }, Sorted(sel));
    }

    [Fact]
    public void CtrlShiftClick_AddsRangeToExistingSelection()
    {
        var (sel, _) = ListSelection.Click(new[] { 0, 8 }, 8, 6, ctrl: true, shift: true);
        Assert.Equal(new[] { 0, 6, 7, 8 }, Sorted(sel));
    }

    [Fact]
    public void ShiftClick_WithNoAnchor_SelectsJustThatRow()
    {
        var (sel, anchor) = ListSelection.Click(Array.Empty<int>(), null, 4, false, true);
        Assert.Equal(new[] { 4 }, Sorted(sel));
        Assert.Equal(4, anchor);
    }
}
