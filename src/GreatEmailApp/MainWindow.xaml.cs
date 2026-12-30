// FILE: src/GreatEmailApp/MainWindow.xaml.cs
// Created: 2026-04-29 | Revised: 2026-12-30 | Rev: 6
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 6: calendar panel (P2-18); FitPanes.
// Rev 5: F5 runs the full Refresh (was Send/Receive only).
// Rev 3: Ctrl+A selects every message in the list (P1-12).
// Rev 4: pane widths restored at start and saved when a splitter drag ends.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using GreatEmailApp.Core.Models;
using GreatEmailApp.ViewModels;
using GreatEmailApp.Views;

namespace GreatEmailApp;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        StateChanged += OnStateChanged;
        // Pull-on-focus: whenever the user comes back to the window, ask the
        // coordinator if there's anything new on Firestore. Cooldown lives in
        // the coordinator so this is safe to fire on every activation.
        Activated += (_, _) => App.SyncCoordinator?.OnWindowActivated();
        // Global keyboard shortcuts. Bubbling KeyDown (not Preview) so an
        // editable control — the search box, compose fields — consumes keys
        // like Delete first; we only act on keys that reach the window unhandled.
        KeyDown += OnKeyDown;
        FitPanes();

        var calendar = ((MainViewModel)DataContext).Calendar;
        calendar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CalendarViewModel.IsOpen)) return;
            FitPanes();
            if (App.Settings.ShowCalendar == calendar.IsOpen) return;
            App.Settings.ShowCalendar = calendar.IsOpen;
            App.PersistSettings();
        };
        Activated += (_, _) => calendar.RefreshIfStale();
        calendar.IsOpen = App.Settings.ShowCalendar;
    }

    // --- Pane widths ------------------------------------------------------ //

    // AppSettings.SidebarWidth / MailListWidth existed but were never read or
    // written, so the panes reset every launch. The column Min/MaxWidth still
    // clamp whatever is stored.
    // With the calendar open the saved widths may not all fit. The mail list gives way
    // first, then the sidebar, then the calendar; the saved widths come back with the room.
    private double _fitSide, _fitList, _fitCalendar;

    private void FitPanes()
    {
        const double readingWithCalendar = 180, calendarMin = 200, calendarMax = 420;
        var s = App.Settings;
        bool open = (DataContext as MainViewModel)?.Calendar.IsOpen == true;
        double side = Math.Clamp(s.SidebarWidth > 0 ? s.SidebarWidth : 264, SidebarColumn.MinWidth, SidebarColumn.MaxWidth);
        double list = Math.Clamp(s.MailListWidth > 0 ? s.MailListWidth : 380, MailListColumn.MinWidth, MailListColumn.MaxWidth);
        double cal = Math.Clamp(s.CalendarWidth, calendarMin, calendarMax);

        if (open && Body.ActualWidth > 0)
        {
            double over = side + list + readingWithCalendar + cal + 4 - Body.ActualWidth; // 4: the splitters' lines
            void Give(ref double width, double min)
            {
                var cut = Math.Clamp(over, 0, width - min);
                width -= cut;
                over -= cut;
            }
            Give(ref list, MailListColumn.MinWidth);
            Give(ref side, SidebarColumn.MinWidth);
            Give(ref cal, calendarMin);
        }

        ReadingColumn.MinWidth = open ? readingWithCalendar : 320;
        SidebarColumn.Width = new GridLength(_fitSide = Math.Round(side));
        MailListColumn.Width = new GridLength(_fitList = Math.Round(list));
        CalendarColumn.MinWidth = open ? calendarMin : 0;
        CalendarColumn.MaxWidth = open ? calendarMax : 0;
        CalendarColumn.Width = new GridLength(open ? _fitCalendar = Math.Round(cal) : 0);
        CalendarSplitter.Visibility = CalendarPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Body_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && CalendarPane.Visibility == Visibility.Visible) FitPanes();
    }

    private void Splitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var s = App.Settings;
        var side = Math.Round(SidebarColumn.ActualWidth);
        var list = Math.Round(MailListColumn.ActualWidth);
        var calendar = Math.Round(CalendarColumn.ActualWidth);
        // Save only what the user dragged, not a width FitPanes squeezed.
        bool sideMoved = side != _fitSide, listMoved = list != _fitList;
        bool calendarMoved = CalendarPane.Visibility == Visibility.Visible && calendar != _fitCalendar;
        if (!sideMoved && !listMoved && !calendarMoved) return;
        if (sideMoved) s.SidebarWidth = _fitSide = side;
        if (listMoved) s.MailListWidth = _fitList = list;
        if (calendarMoved) s.CalendarWidth = _fitCalendar = calendar;
        App.PersistSettings();
    }

    // --- Keyboard shortcuts (P1-11) ------------------------------------- //

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        switch (e.Key)
        {
            // F5 — refresh everything: new mail, folders, open folder, cloud rules.
            case Key.F5:
                vm.RefreshAllCommand.Execute(null);
                e.Handled = true;
                break;

            // Delete — move the selected message to Trash. Explicitly bail when
            // a text box has focus: an empty search box doesn't mark Delete as
            // handled, so without this guard a stray Delete while editing could
            // nuke the selected mail.
            case Key.Delete:
                if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) break;
                if (vm.SelectedMessage is not null)
                {
                    vm.DeleteCommand.Execute(vm.SelectedMessage);
                    e.Handled = true;
                }
                break;

            // Ctrl+A — select every message in the list (P1-12). Text boxes keep
            // their own Ctrl+A (select all text).
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) break;
                vm.SelectAllMessages();
                e.Handled = true;
                break;

            // Ctrl+R — reply to the selected message.
            case Key.R when Keyboard.Modifiers == ModifierKeys.Control:
                OpenReply(vm);
                e.Handled = true;
                break;

            // Ctrl+Shift+M — new message.
            case Key.M when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                OpenNewMessage(vm);
                e.Handled = true;
                break;
        }
    }

    private void OpenReply(MainViewModel vm)
    {
        if (vm.SelectedMessage?.Model is not Message msg) return;
        var accounts = App.Accounts.LoadAll();
        if (accounts.Count == 0) return;
        var win = ComposeWindow.OpenReply(accounts, DefaultAccount(accounts, msg.AccountId), msg, replyAll: false);
        win.Owner = this;
        win.Show();
    }

    private void OpenNewMessage(MainViewModel vm)
    {
        var accounts = App.Accounts.LoadAll();
        if (accounts.Count == 0)
        {
            vm.StatusMessage = "Add an account before composing.";
            return;
        }
        var win = ComposeWindow.OpenNew(accounts, DefaultAccount(accounts, vm.SelectedMessage?.Model.AccountId));
        win.Owner = this;
        win.Show();
    }

    // Mirror Ribbon.DefaultAccount: prefer the message's own account, then the
    // primary, then whatever's first.
    private static Account? DefaultAccount(IReadOnlyList<Account> accounts, string? preferAccountId)
    {
        if (!string.IsNullOrEmpty(preferAccountId))
        {
            var match = accounts.FirstOrDefault(a => a.Id == preferAccountId);
            if (match is not null) return match;
        }
        return accounts.FirstOrDefault(a => a.IsPrimary) ?? accounts.FirstOrDefault();
    }

    // NOTE: with WindowStyle=None, Windows still wants the chrome metrics. Hooking WM_GETMINMAXINFO
    // ensures Maximize doesn't cover the taskbar. Standard Windows pattern.
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        // When maximized with WindowStyle=None, add a small inset so the window
        // doesn't extend past monitor edges.
        if (WindowState == WindowState.Maximized)
        {
            BorderThickness = new Thickness(7);
        }
        else
        {
            BorderThickness = new Thickness(0);
        }
    }

    private const int WM_GETMINMAXINFO = 0x0024;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            WmGetMinMaxInfo(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);
    [DllImport("user32")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private const int MONITOR_DEFAULTTONEAREST = 0x00000002;

    private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (mon != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(mon, ref mi);
            var rcWork = mi.rcWork;
            var rcMon = mi.rcMonitor;
            mmi.ptMaxPosition.X = Math.Abs(rcWork.left - rcMon.left);
            mmi.ptMaxPosition.Y = Math.Abs(rcWork.top - rcMon.top);
            mmi.ptMaxSize.X = Math.Abs(rcWork.right - rcWork.left);
            mmi.ptMaxSize.Y = Math.Abs(rcWork.bottom - rcWork.top);
            Marshal.StructureToPtr(mmi, lParam, true);
        }
    }
}
