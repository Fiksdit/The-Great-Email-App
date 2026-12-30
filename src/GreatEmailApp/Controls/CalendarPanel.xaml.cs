// FILE: src/GreatEmailApp/Controls/CalendarPanel.xaml.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: the day list opens with Today in view (FIX-2026-12-30-011); pop-ups on/off.

using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using GreatEmailApp.Core.Calendar;
using GreatEmailApp.ViewModels;

namespace GreatEmailApp.Controls;

public partial class CalendarPanel : UserControl
{
    public CalendarPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is CalendarViewModel old) old.FocusTitleRequested -= OnFocusTitle;
            if (e.NewValue is CalendarViewModel vm) vm.FocusTitleRequested += OnFocusTitle;
        };
    }

    private CalendarViewModel? Vm => DataContext as CalendarViewModel;

    // After layout: the panel may only just be opening.
    private void OnFocusTitle(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
    {
        TitleBox.Focus();
        TitleBox.SelectAll();
    }));

    private void Close_Click(object sender, RoutedEventArgs e) { if (Vm is { } vm) vm.IsOpen = false; }

    // WPF opens a list scrolled so the selected day (Tomorrow) is first, which hid Today.
    // Start at the top instead, then scroll only as far as the selected day needs.
    private void Day_Opened(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (sender is not ComboBox { IsDropDownOpen: true } days) return;
        (days.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement)?.BringIntoView();
        days.UpdateLayout();
        (days.ItemContainerGenerator.ContainerFromIndex(days.SelectedIndex) as FrameworkElement)?.BringIntoView();
    }));

    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Vm?.AddCommand.Execute(null);
        e.Handled = true;
    }

    // Not Click: ticking through a screen reader or voice control doesn't raise it.
    private async void Tick_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: CalendarItemViewModel item } box || Vm is not { } vm) return;
        if (box.IsChecked == item.IsDone) return; // the list filling in, not the user
        await vm.SetDoneAsync(item, box.IsChecked == true);
        // Refused, or another change was still running: show what's really there.
        box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CalendarItemViewModel item } button || Vm is not { } vm) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        if (item.CanEdit)
        {
            var today = DateTime.Today;
            for (int i = 0; i <= CalendarAgenda.DaysAhead; i++)
            {
                var day = today.AddDays(i);
                if (day == item.Item.Start.LocalDateTime.Date) continue;
                Add(menu, "Move to " + (i < 2 ? CalendarAgenda.DayName(day, today).ToLowerInvariant() : day.ToString("dddd, MMM d")),
                    () => _ = vm.MoveAsync(item, day));
            }
        }
        if (GoogleLink(item.Item.WebLink) is { } link)
        {
            if (menu.Items.Count > 0) menu.Items.Add(Line());
            Add(menu, "Open in Google Calendar", () => Open(link));
        }
        if (menu.Items.Count > 0) menu.IsOpen = true;
    }

    private void Account_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top };
        Add(menu, "Open Google Calendar", () => Open("https://calendar.google.com/"));
        var popups = new MenuItem { Header = "Show reminder pop-ups", IsCheckable = true, IsChecked = App.Settings.CalendarPopups };
        popups.Click += (_, _) => { App.Settings.CalendarPopups = popups.IsChecked; App.PersistSettings(); };
        menu.Items.Add(popups);
        menu.Items.Add(Line());
        Add(menu, "Disconnect from this PC", () => vm.DisconnectCommand.Execute(null));
        menu.IsOpen = true;
    }

    private Separator Line() => new() { Style = (Style)FindResource("MenuSeparatorStyle") };

    private static void Add(ContextMenu menu, string text, Action click)
    {
        var mi = new MenuItem { Header = text };
        mi.Click += (_, _) => click();
        menu.Items.Add(mi);
    }

    // The link comes from outside: only ever open Google's own pages.
    private static string? GoogleLink(string? link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == "google.com" || u.Host.EndsWith(".google.com", StringComparison.OrdinalIgnoreCase)) ? u.AbsoluteUri : null;

    private void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { if (Vm is { } vm) vm.Notice = $"Couldn't open the browser: {ex.Message}"; }
    }
}
