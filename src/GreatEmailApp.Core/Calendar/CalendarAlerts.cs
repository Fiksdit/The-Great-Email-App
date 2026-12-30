// FILE: src/GreatEmailApp.Core/Calendar/CalendarAlerts.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Decides when a calendar reminder is due for a pop-up on this PC (P2-18).
// Google's own pop-ups need its calendar open in a browser tab, so the app shows
// its own. Each reminder is brought up once, again after a snooze, and again if
// it's moved. What was shown is remembered on this PC, so a restart doesn't repeat it.

using System.Globalization;
using System.Text.Json;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Calendar;

/// <param name="LostConnection">Google dropped the sign-in: say so, or reminders just stop.</param>
public sealed record AlertCheck(IReadOnlyList<CalendarItem> Due, bool LostConnection);

public sealed class CalendarAlerts
{
    /// <summary>How late a pop-up may still come, after the app was closed or the PC asleep.</summary>
    public static readonly TimeSpan LateLimit = TimeSpan.FromHours(24);
    private static readonly TimeSpan ReloadEvery = TimeSpan.FromMinutes(2);

    private readonly ICalendarService _calendar;
    private readonly string _statePath;
    // Reminder → don't show before. MaxValue once it has been shown.
    private readonly Dictionary<string, DateTimeOffset> _quietUntil;
    private IReadOnlyList<CalendarItem> _items = Array.Empty<CalendarItem>();
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;
    private bool _loaded, _wasConnected;
    private volatile bool _stale = true;

    public CalendarAlerts(ICalendarService calendar, string statePath)
    {
        _calendar = calendar;
        _statePath = statePath;
        _quietUntil = LoadState(statePath);
        _wasConnected = calendar.IsConnected;
        calendar.Changed += (_, _) => { _stale = true; _wasConnected = calendar.IsConnected; };
    }

    /// <summary>Call every few seconds, one call at a time. Google is asked every 2 minutes,
    /// after a change made in the app, and right before anything is shown.</summary>
    public async Task<AlertCheck> CheckAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        if (_calendar.IsConnected && (_stale || now - _loadedAt >= ReloadEvery || now < _loadedAt)) await ReloadAsync(now, ct);
        // It may have been ticked off or moved on the phone since the last look.
        else if (_calendar.IsConnected && FindDue(now).Count > 0) await ReloadAsync(now, ct);

        if (!_calendar.IsConnected)
        {
            bool lost = _wasConnected;
            _wasConnected = _loaded = false;
            _items = Array.Empty<CalendarItem>();
            return new AlertCheck(_items, lost);
        }

        var due = FindDue(now);
        if (due.Count > 0)
        {
            foreach (var i in due) _quietUntil[Key(i)] = DateTimeOffset.MaxValue;
            SaveState(now);
        }
        return new AlertCheck(due, false);
    }

    public void Snooze(CalendarItem item, DateTimeOffset until)
    {
        _quietUntil[Key(item)] = until;
        SaveState(until);
    }

    /// <summary>True when a reminder on screen has since been done, moved or deleted.</summary>
    public bool IsSettled(CalendarItem item) =>
        _loaded && !_items.Any(i => i.Id == item.Id && i.Start == item.Start && !i.Done);

    private List<CalendarItem> FindDue(DateTimeOffset now) => _items
        .Where(i => i is { IsReminder: true, Done: false, AllDay: false } && i.Start <= now
            && (_quietUntil.TryGetValue(Key(i), out var until) ? until <= now : i.Start > now - LateLimit))
        .OrderBy(i => i.Start).ToList();

    private async Task ReloadAsync(DateTimeOffset now, CancellationToken ct)
    {
        _stale = false;
        _loadedAt = now;
        var (from, to) = CalendarAgenda.Range(now.LocalDateTime);
        // On failure keep the last list: a dropped connection mustn't lose a reminder.
        if (await _calendar.ListAsync(from, to, ct) is Result<CalendarPage>.Ok ok)
        {
            _items = ok.Value.Items;
            _loaded = _wasConnected = true;
        }
    }

    private static string Key(CalendarItem i) => $"{i.Start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}|{i.Id}";

    private static Dictionary<string, DateTimeOffset> LoadState(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            ActivityLog.Write("CAL", $"Couldn't read shown reminders: {ex.Message}");
        }
        return new();
    }

    private void SaveState(DateTimeOffset now)
    {
        // Shown and past the late limit: can't come up again anyway.
        var old = (now - LateLimit - TimeSpan.FromDays(1)).ToUnixTimeSeconds();
        foreach (var k in _quietUntil.Where(p => p.Value == DateTimeOffset.MaxValue
                     && (!long.TryParse(p.Key.Split('|')[0], out var start) || start < old)).Select(p => p.Key).ToList())
            _quietUntil.Remove(k);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_quietUntil));
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ActivityLog.Write("CAL", $"Couldn't save shown reminders: {ex.Message}");
        }
    }
}
