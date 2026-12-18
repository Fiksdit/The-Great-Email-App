// FILE: src/GreatEmailApp/Services/ThemeManager.cs
// Created: 2026-04-29 | Revised: 2026-12-18 | Rev: 3
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 2: IsDark (resolved theme) for the reading pane's email colours.
// Rev 3: Apply(AppSettings) — colour palettes (surface tint), Windows accent,
// message-list density, live follow of Windows light/dark + accent changes,
// and no re-apply (or email re-render) when nothing visible changed.

using System;
using System.Windows;
using System.Windows.Media;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using Microsoft.Win32;

namespace GreatEmailApp.Services;

/// <summary>
/// Swaps the theme dictionary at runtime and overlays palette + accent colours.
/// The brush keys (AccentBrush, PaneBackgroundBrush, etc.) stay stable;
/// only their values change. All consumers must use {DynamicResource ...}.
/// Overrides are written to Application.Resources itself, which wins over the
/// merged Dark/Light dictionary.
/// </summary>
public sealed class ThemeManager
{
    public AppTheme CurrentTheme { get; private set; } = AppTheme.Dark;

    /// <summary>The theme actually showing (System resolved to Dark or Light). Read by MessageBodyView.</summary>
    public bool IsDark { get; private set; } = true;
    public string CurrentAccent { get; private set; } = Appearance.DefaultAccent;

    public event EventHandler? ThemeChanged;

    private AppSettings? _last;
    private string? _appliedKey;
    private ResourceDictionary? _themeDict;
    private bool _listeningToWindows;

    public void Apply(AppSettings settings)
    {
        _last = settings;
        ListenToWindows();

        var resolved = settings.Theme;
        if (resolved == AppTheme.System)
            resolved = IsSystemDark() ? AppTheme.Dark : AppTheme.Light;

        var accent = Appearance.ResolveAccent(settings.Accent, ReadWindowsAccent());
        var palette = Appearance.FindPalette(settings.Palette);

        // Nothing visible changed (e.g. PersistSettings after a splitter drag) —
        // don't rebuild brushes or make the reading pane re-render the email.
        var key = $"{resolved}|{palette.Name}|{accent}|{settings.Density}";
        if (key == _appliedKey && _themeDict is not null) return;
        _appliedKey = key;

        LoadThemeDictionary(resolved);

        CurrentTheme = settings.Theme;
        IsDark = resolved == AppTheme.Dark;
        CurrentAccent = accent;

        ApplyPalette(palette, IsDark);
        ApplyAccent(accent);
        ApplyDensity(settings.Density);

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LoadThemeDictionary(AppTheme resolved)
    {
        var dictUri = resolved == AppTheme.Dark
            ? new Uri("Themes/Dark.xaml", UriKind.Relative)
            : new Uri("Themes/Light.xaml", UriKind.Relative);

        var newDict = new ResourceDictionary { Source = dictUri };
        var merged = Application.Current.Resources.MergedDictionaries;

        // Remove any existing theme dictionary (Dark or Light).
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            var src = merged[i].Source?.OriginalString ?? "";
            if (src.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }
        // Insert after Tokens.xaml (index 0) so Controls.xaml still merges last.
        int insertAt = 1;
        if (merged.Count < 1) insertAt = merged.Count;
        merged.Insert(insertAt, newDict);
        _themeDict = newDict;
    }

    /// <summary>
    /// Tint each background surface toward the palette colour. Always written
    /// (Default = strength 0 = the theme's own grey), so switching back to
    /// Default needs no special "remove the override" path.
    /// </summary>
    private void ApplyPalette(AppearancePalette palette, bool dark)
    {
        if (_themeDict is null) return;
        var strength = dark ? palette.TintStrengthDark : palette.TintStrengthLight;
        foreach (var key in Appearance.TintedSurfaceKeys)
        {
            if (_themeDict[key] is not SolidColorBrush baseBrush) continue;
            var mixed = Appearance.Mix(baseBrush.Color.ToString(System.Globalization.CultureInfo.InvariantCulture), palette.Tint, strength);
            Application.Current.Resources[key] = Frozen(Parse(mixed));
        }
    }

    private static void ApplyAccent(string hex)
    {
        var c = Parse(hex);
        var hover = Lighten(c, 0.12);
        var pressed = Darken(c, 0.12);
        var soft = Color.FromArgb((byte)(0.18 * 255), c.R, c.G, c.B);
        var softer = Color.FromArgb((byte)(0.10 * 255), c.R, c.G, c.B);

        Application.Current.Resources["AccentBrush"] = new SolidColorBrush(c);
        Application.Current.Resources["AccentHoverBrush"] = new SolidColorBrush(hover);
        Application.Current.Resources["AccentPressedBrush"] = new SolidColorBrush(pressed);
        Application.Current.Resources["AccentSoftBrush"] = new SolidColorBrush(soft);
        Application.Current.Resources["AccentSofterBrush"] = new SolidColorBrush(softer);
    }

    /// <summary>
    /// Message-list row spacing. MailList.xaml reads these with DynamicResource.
    /// Cozy matches the original layout exactly.
    /// </summary>
    private static void ApplyDensity(DensityMode density)
    {
        double v = density switch
        {
            DensityMode.Compact => 4,
            DensityMode.Comfortable => 12,
            _ => 8,
        };
        var r = Application.Current.Resources;
        r["MailRowAvatarMargin"] = new Thickness(6, v, 10, v);
        r["MailRowBodyMargin"] = new Thickness(0, v, 8, v);
        r["MailRowAvatarSize"] = density == DensityMode.Compact ? 28.0 : 32.0;
    }

    // --- Windows light/dark + accent ------------------------------------- //

    /// <summary>
    /// Follow Windows while the app is open: when the user flips Windows
    /// between light and dark, or changes the Windows accent colour, re-apply
    /// if we're set to "System" / "Windows accent". The Apply key check keeps
    /// this a no-op for every other preference change Windows reports.
    /// </summary>
    private void ListenToWindows()
    {
        if (_listeningToWindows) return;
        _listeningToWindows = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color
                or UserPreferenceCategory.VisualStyle)) return;
            var s = _last;
            if (s is null) return;
            if (s.Theme != AppTheme.System &&
                !string.Equals(s.Accent, Appearance.WindowsAccent, StringComparison.OrdinalIgnoreCase)) return;
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(s)));
        };
    }

    /// <summary>The Windows accent colour as #RRGGBB, or null if it can't be read.</summary>
    public static string? ReadWindowsAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            var val = key?.GetValue("AccentColor");
            if (val is int i) return Appearance.FromAbgr(unchecked((uint)i));
        }
        catch { }
        return null;
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i) return i == 0;
        }
        catch { }
        return true; // default to dark on failure
    }

    // --- Colour helpers --------------------------------------------------- //

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color Parse(string hex)
    {
        Appearance.TryParseHex(hex, out var c);
        return Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    private static Color Lighten(Color c, double amt)
    {
        byte F(byte x) => (byte)Math.Round(x + (255 - x) * amt);
        return Color.FromRgb(F(c.R), F(c.G), F(c.B));
    }

    private static Color Darken(Color c, double amt)
    {
        byte F(byte x) => (byte)Math.Round(x * (1 - amt));
        return Color.FromRgb(F(c.R), F(c.G), F(c.B));
    }
}
