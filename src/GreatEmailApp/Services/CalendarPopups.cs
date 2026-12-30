// FILE: src/GreatEmailApp/Services/CalendarPopups.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Shows the reminder pop-up when a calendar reminder is due, while the app runs,
// whether or not the calendar panel is open (P2-18).

using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using GreatEmailApp.Core.Calendar;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Views;

namespace GreatEmailApp.Services;

public sealed class CalendarPopups
{
    private readonly ICalendarService _calendar;
    private readonly CalendarAlerts _alerts;
    private readonly DispatcherTimer _timer;
    private ReminderWindow? _window;
    private bool _checking;

    public CalendarPopups(ICalendarService calendar, string statePath)
    {
        _calendar = calendar;
        _alerts = new CalendarAlerts(calendar, statePath);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += (_, _) => _ = CheckAsync();
    }

    public void Start() => _timer.Start();

    internal async System.Threading.Tasks.Task CheckAsync()
    {
        if (_checking || !App.Settings.CalendarPopups) return;
        _checking = true;
        try
        {
            var r = await _alerts.CheckAsync(DateTimeOffset.Now);
            _window?.RemoveSettled(_alerts.IsSettled);
            if (r.Due.Count == 0 && !r.LostConnection) return;
            var w = Window();
            if (w is null) return;
            foreach (var i in r.Due)
            {
                ActivityLog.Write("CAL", $"Reminder pop-up, due {i.Start.LocalDateTime:g}");
                w.Add(i);
            }
            if (r.LostConnection) w.SayDisconnected();
            w.Present();
        }
        catch (Exception ex) { ActivityLog.Write("CAL", $"Reminder check failed: {ex.Message}"); } // the next tick tries again
        finally { _checking = false; }
    }

    private ReminderWindow? Window()
    {
        if (_window is not null) return _window;
        // The app ends when its last window closes, so a pop-up must not outlive the main one.
        if (Application.Current?.MainWindow is not { } main) return null;
        var w = new ReminderWindow(_calendar, _alerts);
        void MainClosed(object? s, EventArgs e) { _timer.Stop(); w.Close(); }
        main.Closed += MainClosed;
        w.Closed += (_, _) => { main.Closed -= MainClosed; if (_window == w) _window = null; };
        return _window = w;
    }
}
