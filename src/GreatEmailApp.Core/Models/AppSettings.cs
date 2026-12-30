// FILE: src/GreatEmailApp.Core/Models/AppSettings.cs
// Created: 2026-04-29 | Revised: 2026-12-30 | Rev: 6
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 4: MarkReadDelaySeconds defaults to 0 (mark read immediately).
// Rev 5: Palette (Settings › Appearance colour palette); Accent may be "windows".
// Rev 6: ShowCalendar / CalendarWidth / CalendarPopups, per PC (P2-18).

namespace GreatEmailApp.Core.Models;

public enum AppTheme
{
    Light,
    Dark,
    System
}

public enum RibbonStyle
{
    Simplified,
    Classic
}

public enum DensityMode
{
    Compact,
    Cozy,
    Comfortable
}

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    /// <summary>Accent hex, or "windows" to follow the Windows accent colour.</summary>
    public string Accent { get; set; } = "#3A6FF8";
    /// <summary>Colour palette name (Appearance.Palettes). "Default" = the original design.</summary>
    public string Palette { get; set; } = "Default";
    public RibbonStyle Ribbon { get; set; } = RibbonStyle.Simplified;
    public DensityMode Density { get; set; } = DensityMode.Cozy;

    // Pane widths (px)
    public double SidebarWidth { get; set; } = 264;
    public double MailListWidth { get; set; } = 380;

    // Calendar panel (P2-18). PER-PC: its Google sign-in is per PC too.
    public bool ShowCalendar { get; set; } = false;
    public double CalendarWidth { get; set; } = 270;
    public bool CalendarPopups { get; set; } = true;

    public int Zoom { get; set; } = 100;

    // Reading
    /// <summary>Render HTML email bodies in WebView2. False falls back to plain text.</summary>
    public bool ShowHtml { get; set; } = true;

    /// <summary>
    /// Allow remote http(s) resources (images, CSS, fonts) referenced by HTML email
    /// bodies. Default OFF for privacy — most "remote images" are tracking pixels
    /// that confirm to senders that the message was opened. The user can flip this
    /// in Settings → Security.
    /// </summary>
    public bool AllowRemoteImages { get; set; } = false;
    /// <summary>Wait this many seconds before marking a message as read after
    /// it's selected. 0 = mark immediately; -1 = never auto-mark.</summary>
    public int MarkReadDelaySeconds { get; set; } = 0; // 2026-12-04: instant by default (owner preference); was 2

    // Send / Receive
    /// <summary>Auto Send/Receive interval in minutes. 0 = manual only.
    /// Also drives the new-mail poller (NewMailPoller) for desktop notifications.</summary>
    public int SyncIntervalMinutes { get; set; } = 5;

    /// <summary>Show a Windows balloon when the new-mail poller detects unseen messages.</summary>
    public bool EnableNewMailNotifications { get; set; } = true;

    /// <summary>
    /// Show the orange unread-count badge on the Junk folder in the sidebar.
    /// Default OFF — once spam is auto-classified into Junk the user usually
    /// doesn't want a constant nag pulling their attention there. Flip on if
    /// you want to see at-a-glance how much was caught.
    /// </summary>
    public bool ShowJunkUnreadBadge { get; set; } = false;

    // Sync (Firebase — Phase 4). PER-PC, never copied on apply.
    public bool SyncEnabled { get; set; } = false;
    public string? SignedInEmail { get; set; }

    /// <summary>
    /// Copy every <b>syncable</b> property from <paramref name="other"/> into
    /// this instance, in place. Anything that should NOT sync between PCs
    /// (per-PC sign-in state, machine-local widths the user wants distinct,
    /// etc.) must be excluded here explicitly — the default for any new
    /// AppSettings property is "syncs across PCs." Centralizing this keeps
    /// SyncCoordinator from having a hand-maintained property list that
    /// silently drops new settings (the bug that hid
    /// EnableNewMailNotifications from sync until 2026-05-10).
    /// </summary>
    public void CopySyncableFrom(AppSettings other)
    {
        if (other is null) return;

        // Appearance
        Theme         = other.Theme;
        Accent        = other.Accent;
        Palette       = string.IsNullOrEmpty(other.Palette) ? "Default" : other.Palette;
        Ribbon        = other.Ribbon;
        Density       = other.Density;

        // Layout — pane widths and zoom currently sync (matches user
        // expectation that the app "looks the same" across machines).
        // Move to the per-PC exclusion list below if that ever changes.
        SidebarWidth  = other.SidebarWidth;
        MailListWidth = other.MailListWidth;
        Zoom          = other.Zoom;

        // Reading
        ShowHtml             = other.ShowHtml;
        AllowRemoteImages    = other.AllowRemoteImages;
        MarkReadDelaySeconds = other.MarkReadDelaySeconds;

        // Send / Receive
        SyncIntervalMinutes        = other.SyncIntervalMinutes;
        EnableNewMailNotifications = other.EnableNewMailNotifications;
        ShowJunkUnreadBadge        = other.ShowJunkUnreadBadge;

        // Explicitly NOT copied (per-PC):
        //   SyncEnabled     — sign-in state of THIS machine
        //   SignedInEmail   — Firebase identity of THIS machine
        //   ShowCalendar, CalendarWidth, CalendarPopups — the calendar is connected per PC
        // If a new property must be per-PC, leave it out here AND add a
        // one-line comment naming the reason.
    }
}
