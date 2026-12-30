// FILE: src/GreatEmailApp/Views/ReminderWindow.xaml.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GreatEmailApp.Core.Calendar;
using GreatEmailApp.Services;
using GreatEmailApp.ViewModels;

namespace GreatEmailApp.Views;

public sealed record ReminderRow(CalendarItem Item, string When)
{
    public string Title => Item.Title;
}

public partial class ReminderWindow : Window
{
    private static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(10);
    private readonly ICalendarService _calendar;
    private readonly CalendarAlerts _alerts;
    private readonly ObservableCollection<ReminderRow> _rows = new();

    public ReminderWindow(ICalendarService calendar, CalendarAlerts alerts)
    {
        InitializeComponent();
        _calendar = calendar;
        _alerts = alerts;
        List.ItemsSource = _rows;
        SizeChanged += (_, _) => Place();
    }

    public void Add(CalendarItem item)
    {
        foreach (var old in _rows.Where(r => r.Item.Id == item.Id).ToList()) _rows.Remove(old); // moved, or back from a snooze
        var at = item.Start.LocalDateTime;
        _rows.Add(new ReminderRow(item, at.Date == DateTime.Today ? $"Due {at:t}" : $"Due {at:ddd, MMM d}, {at:t}"));
    }

    public void SayDisconnected() =>
        Say("Google Calendar needs you to connect again. Until then, reminders won't pop up here.");

    /// <summary>Show it, or bring it back up, with a sound.</summary>
    public void Present()
    {
        if (!IsVisible) Show();
        Place();
        System.Media.SystemSounds.Exclamation.Play();
    }

    /// <summary>Drop reminders that were done, moved or deleted somewhere else.</summary>
    public void RemoveSettled(Func<CalendarItem, bool> settled)
    {
        foreach (var r in _rows.Where(r => settled(r.Item)).ToList()) Remove(r);
    }

    private void Remove(ReminderRow row)
    {
        if (_rows.Remove(row) && _rows.Count == 0 && NoticeText.Visibility != Visibility.Visible) Close();
    }

    private void Say(string text)
    {
        NoticeText.Text = text;
        NoticeText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = Math.Max(area.Top, area.Bottom - ActualHeight - 16);
    }

    private async void Done_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ReminderRow row } button) return;
        button.IsEnabled = false;
        var r = await _calendar.SetDoneAsync(row.Item, true);
        button.IsEnabled = true;
        Say(r.IsOk ? "" : r.AsError!);
        if (r.IsOk) Remove(row);
    }

    private void Snooze_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ReminderRow row }) return;
        _alerts.Snooze(row.Item, DateTimeOffset.Now + SnoozeFor);
        Say("");
        Remove(row);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        TrayNotifier.BringMainWindowToFront();
        if (Application.Current.MainWindow?.DataContext is MainViewModel vm) vm.Calendar.IsOpen = true;
        if (_rows.Count == 0) Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
