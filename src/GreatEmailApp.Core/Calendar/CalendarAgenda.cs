// FILE: src/GreatEmailApp.Core/Calendar/CalendarAgenda.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// What the calendar panel lists and under which heading, and the date arithmetic
// for adding and moving items. No Google here, so it's all unit tested.

using System.Globalization;
using System.Text.RegularExpressions;

namespace GreatEmailApp.Core.Calendar;

public sealed record AgendaDay(string Heading, bool Overdue, IReadOnlyList<CalendarItem> Items);

public static partial class CalendarAgenda
{
    /// <summary>Days shown after today.</summary>
    public const int DaysAhead = 7;
    /// <summary>How far back an unfinished reminder is still brought up.</summary>
    public const int DaysBack = 30;

    public static (DateTimeOffset From, DateTimeOffset To) Range(DateTime now) =>
        (Local(now.Date.AddDays(-DaysBack)), Local(now.Date.AddDays(DaysAhead + 1)));

    /// <summary>
    /// "Not finished" (reminders from earlier days that aren't done), then Today (always,
    /// even when empty), then each later day that has something.
    /// </summary>
    public static List<AgendaDay> Build(IEnumerable<CalendarItem> items, DateTime now)
    {
        var today = now.Date;
        var overdue = new List<CalendarItem>();
        var days = new SortedDictionary<DateTime, List<CalendarItem>> { [today] = new() };
        foreach (var i in items.OrderByDescending(i => i.AllDay).ThenBy(i => i.Start))
        {
            var start = i.Start.LocalDateTime.Date;
            // Over before today began. A zero-length item ends when it starts.
            if (start < today && i.End.LocalDateTime <= today)
            {
                if (i is { IsReminder: true, Done: false }) overdue.Add(i);
                continue;
            }
            if (start > today.AddDays(DaysAhead)) continue;
            var day = start < today ? today : start; // still running from an earlier day
            if (!days.TryGetValue(day, out var list)) days[day] = list = new();
            list.Add(i);
        }

        var result = new List<AgendaDay>();
        if (overdue.Count > 0) result.Add(new AgendaDay("Not finished", true, overdue.OrderBy(i => i.Start).ToList()));
        result.AddRange(days.Select(d => new AgendaDay(DayName(d.Key, today), false, d.Value)));
        return result;
    }

    public static string DayName(DateTime day, DateTime today) =>
        day == today ? "Today"
        : day == today.AddDays(1) ? "Tomorrow"
        : day.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);

    /// <summary>
    /// Where an item lands when moved to <paramref name="day"/>: same time of day, or the
    /// next half hour if that has already passed.
    /// </summary>
    public static DateTimeOffset MovedTo(CalendarItem item, DateTime day, DateTime now)
    {
        if (item.AllDay) return Local(day.Date);
        var at = day.Date + item.Start.LocalDateTime.TimeOfDay;
        return Local(at > now ? at : NextHalfHour(now));
    }

    public static DateTime NextHalfHour(DateTime now)
    {
        var half = TimeSpan.FromMinutes(30).Ticks;
        return new DateTime((now.Ticks / half + 1) * half, now.Kind);
    }

    /// <summary>A wall-clock time on this PC, with the offset that applies on that date.</summary>
    public static DateTimeOffset Local(DateTime wallClock) =>
        new(DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified),
            TimeZoneInfo.Local.GetUtcOffset(DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified)));

    [GeneratedRegex(@"^(\d{1,2})(?::?(\d{2}))?\s*([ap])?\.?\s*(?:m\.?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TimePattern();

    /// <summary>
    /// A typed time: "10:30 AM", "3pm", "1430", "9". Without am/pm, 1 to 6 means the
    /// afternoon. Null when it isn't a time.
    /// </summary>
    public static TimeSpan? ParseTime(string? text)
    {
        var m = TimePattern().Match((text ?? "").Trim());
        if (!m.Success) return null;
        int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (min > 59) return null;
        if (m.Groups[3].Success)
        {
            if (h is < 1 or > 12) return null;
            h = h % 12 + (char.ToLowerInvariant(m.Groups[3].Value[0]) == 'p' ? 12 : 0);
        }
        else if (h is >= 1 and <= 6 && m.Groups[1].Length == 1) h += 12;
        return h > 23 ? null : new TimeSpan(h, min, 0);
    }
}
