// FILE: src/GreatEmailApp.Core/Calendar/CalendarItem.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// One calendar entry, and what the side panel needs from a calendar (roadmap P2-18).

using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Calendar;

/// <param name="End">For an all-day item: midnight after the last day.</param>
/// <param name="IsReminder">Something to do rather than a meeting: stays listed until it's done.</param>
/// <param name="CanEdit">False for meetings with other people and entries Google made itself.</param>
public sealed record CalendarItem(
    string Id, string Title, DateTimeOffset Start, DateTimeOffset End,
    bool AllDay, bool Done, bool IsReminder, bool CanEdit, string? WebLink);

/// <param name="Name">Whose calendar this is (the Google address).</param>
public sealed record CalendarPage(string Name, IReadOnlyList<CalendarItem> Items);

public interface ICalendarService
{
    /// <summary>True when this PC holds a calendar sign-in.</summary>
    bool IsConnected { get; }

    /// <summary>Connected, disconnected, or an item changed through this app. Any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Browser sign-in. Returns the address signed in with.</summary>
    Task<Result<string>> ConnectAsync(string? loginHint, CancellationToken ct = default);

    /// <summary>Remove the calendar sign-in from this PC. The calendar itself isn't touched.</summary>
    void Disconnect();

    Task<Result<CalendarPage>> ListAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    /// <summary>Add a reminder: 15 minutes, shown as free, with a pop-up when it starts.
    /// With <paramref name="allDay"/> only the date of <paramref name="start"/> counts.</summary>
    Task<Result<bool>> AddAsync(string title, DateTimeOffset start, bool allDay, string? notes, CancellationToken ct = default);

    /// <summary>Move to a new start, keeping its length.</summary>
    Task<Result<bool>> MoveAsync(CalendarItem item, DateTimeOffset newStart, CancellationToken ct = default);

    /// <summary>Mark done (or not done). Nothing is deleted: Google shows the title with a tick.</summary>
    Task<Result<bool>> SetDoneAsync(CalendarItem item, bool done, CancellationToken ct = default);
}
