// FILE: src/GreatEmailApp/ViewModels/CalendarViewModel.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// The calendar side panel (P2-18): unfinished reminders, today and the next 7 days,
// with adding, moving and finishing. Google Calendar holds everything; nothing is
// stored on this PC but the sign-in.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GreatEmailApp.Core.Calendar;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.ViewModels;

public sealed record CalendarDayChoice(string Label, DateTime Day)
{
    public override string ToString() => Label;
}

public sealed class CalendarDayViewModel
{
    public required string Heading { get; init; }
    public bool Overdue { get; init; }
    public required IReadOnlyList<CalendarItemViewModel> Items { get; init; }
    public bool IsEmpty => Items.Count == 0;
}

public sealed partial class CalendarItemViewModel : ObservableObject
{
    public CalendarItemViewModel(CalendarItem item, bool overdue)
    {
        Item = item;
        IsDone = item.Done;
        var start = item.Start.LocalDateTime;
        var time = item.AllDay ? "" : start.ToString("t");
        When = overdue ? (start.ToString("ddd, MMM d") + (time.Length > 0 ? ", " + time : "")) : time.Length > 0 ? time : "All day";
    }
    public CalendarItem Item { get; }
    public string Title => Item.Title;
    public string When { get; }
    public bool CanEdit => Item.CanEdit;
    [ObservableProperty] private bool isDone;
}

public sealed partial class CalendarViewModel : ObservableObject
{
    private readonly ICalendarService? _calendar;
    private readonly Func<string?> _loginHint;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<CalendarItem> _items = Array.Empty<CalendarItem>();
    private DateTime _loadedAt;
    private CancellationTokenSource? _signIn;
    private string? _notes;

    // Test seam.
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public CalendarViewModel(ICalendarService? calendar, Func<string?> loginHint)
    {
        _calendar = calendar;
        _loginHint = loginHint;
        IsConnected = calendar?.IsConnected == true;
        // Ticked off in a reminder pop-up: show it here too. Our own changes reload themselves.
        if (calendar is not null)
        {
            var ui = Dispatcher.CurrentDispatcher;
            calendar.Changed += (_, _) => ui.BeginInvoke(new Action(() => { if (IsOpen && !IsBusy && IsConnected) _ = RefreshAsync(); }));
        }
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        for (var t = TimeSpan.FromHours(6); t < TimeSpan.FromHours(22); t += TimeSpan.FromMinutes(30))
            Times.Add(DateTime.Today.Add(t).ToString("t"));
        FillDays();
        ResetForm();
    }

    public ObservableCollection<CalendarDayViewModel> Days { get; } = new();
    public ObservableCollection<CalendarDayChoice> DayChoices { get; } = new();
    public ObservableCollection<string> Times { get; } = new() { NoTime };
    public const string NoTime = "No time";

    [ObservableProperty] private bool isOpen;
    [ObservableProperty] private bool isConnected;
    [ObservableProperty] private bool isBusy;
    /// <summary>Whose calendar is shown.</summary>
    [ObservableProperty] private string accountName = "";
    /// <summary>What went wrong, or what the user should do. Empty when all is well.</summary>
    [ObservableProperty] private string notice = "";
    [ObservableProperty] private string newTitle = "";
    [ObservableProperty] private CalendarDayChoice? newDay;
    [ObservableProperty] private string newTime = "";

    /// <summary>The panel should put the cursor in the "what" box.</summary>
    public event EventHandler? FocusTitleRequested;

    partial void OnIsOpenChanged(bool value)
    {
        if (value) { _timer.Start(); _ = RefreshAsync(); }
        else _timer.Stop();
    }

    // ----- Loading ----- //

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(clearNotice: true);

    /// <summary>The user came back to the window: reload if the list is over a minute old.</summary>
    public void RefreshIfStale()
    {
        if (IsOpen && Now() - _loadedAt > TimeSpan.FromMinutes(1)) _ = RefreshAsync();
    }

    private int _load;

    private async Task LoadAsync(bool clearNotice)
    {
        FillDays();
        if (_calendar is null || !_calendar.IsConnected) { ShowDisconnected(clearNotice ? "" : Notice); return; }
        IsConnected = true;
        int mine = ++_load;
        _loadedAt = Now();
        var (from, to) = CalendarAgenda.Range(Now());
        var r = await _calendar.ListAsync(from, to);
        if (mine != _load) return; // a newer load is on its way
        if (r is Result<CalendarPage>.Ok ok)
        {
            _items = ok.Value.Items;
            AccountName = ok.Value.Name;
            if (clearNotice) Notice = "";
            Rebuild();
        }
        else Failed(r.AsError!); // keep showing what we had
    }

    private void Rebuild()
    {
        Days.Clear();
        foreach (var d in CalendarAgenda.Build(_items, Now()))
            Days.Add(new CalendarDayViewModel
            {
                Heading = d.Heading, Overdue = d.Overdue,
                Items = d.Items.Select(i => new CalendarItemViewModel(i, d.Overdue)).ToList(),
            });
    }

    private void Failed(string why)
    {
        ActivityLog.Write("CAL", why);
        if (_calendar?.IsConnected == true) Notice = why;
        else ShowDisconnected(why);
    }

    private void ShowDisconnected(string why)
    {
        _load++;
        IsConnected = false;
        AccountName = "";
        _items = Array.Empty<CalendarItem>();
        Days.Clear();
        Notice = why;
    }

    // ----- Connecting ----- //

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (_calendar is null) return;
        // A second click starts over: the first browser tab may have been closed.
        _signIn?.Cancel();
        var cts = _signIn = new CancellationTokenSource();
        Notice = "Waiting for you to allow it in your browser…";
        var r = await _calendar.ConnectAsync(_loginHint(), cts.Token);
        if (cts != _signIn) return;
        _signIn = null;
        if (r is Result<string>.Fail f) { Failed(f.Error); return; }
        await LoadAsync(clearNotice: true);
    }

    [RelayCommand]
    private void Disconnect()
    {
        _calendar?.Disconnect();
        ShowDisconnected("");
    }

    // ----- Adding ----- //

    private void FillDays()
    {
        var today = Now().Date;
        if (DayChoices.Count > 0 && DayChoices[0].Day == today) return;
        var keep = NewDay?.Day;
        DayChoices.Clear();
        for (int i = 0; i <= 14; i++)
        {
            var d = today.AddDays(i);
            DayChoices.Add(new CalendarDayChoice(i < 2 ? CalendarAgenda.DayName(d, today) : d.ToString("ddd, MMM d"), d));
        }
        NewDay = DayChoices.FirstOrDefault(c => c.Day == keep) ?? DayChoices[1];
    }

    private void ResetForm()
    {
        NewTitle = "";
        _notes = null;
        NewDay = DayChoices[1];
        NewTime = DateTime.Today.AddHours(10).ToString("t");
    }

    /// <summary>Start a reminder about an email. The user picks the day and presses Add.</summary>
    public void RemindAbout(string subject, string from)
    {
        ResetForm();
        NewTitle = string.IsNullOrWhiteSpace(subject) ? $"Email from {from}" : subject.Trim();
        _notes = $"About an email from {from}: {subject}";
        IsOpen = true;
        FocusTitleRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_calendar is null || IsBusy) return;
        if (string.IsNullOrWhiteSpace(NewTitle)) { Notice = "Type what to remember first."; return; }
        if (NewDay is null) return;
        bool allDay = string.IsNullOrWhiteSpace(NewTime) || NewTime.Trim().Equals(NoTime, StringComparison.OrdinalIgnoreCase);
        var time = allDay ? TimeSpan.Zero : CalendarAgenda.ParseTime(NewTime);
        if (time is null) { Notice = $"\"{NewTime}\" isn't a time. Try 10:30 AM."; return; }
        var at = NewDay.Day + time.Value;
        if (!allDay && at <= Now()) { Notice = "That time has already passed. Pick a later one."; return; }

        if (await RunAsync(() => _calendar.AddAsync(NewTitle, CalendarAgenda.Local(at), allDay, _notes)))
            ResetForm();
    }

    // ----- Changing ----- //

    public Task SetDoneAsync(CalendarItemViewModel item, bool done) =>
        _calendar is null ? Task.CompletedTask : RunAsync(() => _calendar.SetDoneAsync(item.Item, done));

    public Task MoveAsync(CalendarItemViewModel item, DateTime day) =>
        _calendar is null ? Task.CompletedTask : RunAsync(() => _calendar.MoveAsync(item.Item, CalendarAgenda.MovedTo(item.Item, day, Now())));

    // One change at a time, then the list as Google now has it.
    private async Task<bool> RunAsync(Func<Task<Result<bool>>> change)
    {
        if (IsBusy) return false;
        IsBusy = true;
        try
        {
            var r = await change();
            if (r is Result<bool>.Fail f) Failed(f.Error); else Notice = "";
            await LoadAsync(clearNotice: r.IsOk);
            return r.IsOk;
        }
        finally { IsBusy = false; }
    }
}
