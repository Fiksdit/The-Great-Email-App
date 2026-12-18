// FILE: src/GreatEmailApp.Core/Services/Appearance.cs
// Created: 2026-12-18 | Revised: 2026-12-18 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 1: colour palettes, accent choices and the colour maths behind them
// (Settings › Appearance). Kept free of WPF so it can be unit-tested.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GreatEmailApp.Core.Services;

/// <summary>
/// A named colour palette: an accent plus a faint tint laid over the app's
/// background surfaces. <see cref="TintStrengthDark"/> / <see cref="TintStrengthLight"/>
/// are how far (0–1) each surface moves toward <see cref="Tint"/>; 0 leaves
/// the theme's own greys untouched.
/// </summary>
public sealed record AppearancePalette(
    string Name,
    string Accent,
    string Tint,
    double TintStrengthDark,
    double TintStrengthLight);

public static class Appearance
{
    /// <summary>Stored in AppSettings.Accent to mean "use the Windows accent colour".</summary>
    public const string WindowsAccent = "windows";

    public const string DefaultPalette = "Default";
    public const string DefaultAccent = "#3A6FF8";

    /// <summary>
    /// The palettes offered in Settings › Appearance. "Default" is the owner's
    /// original design (blue accent, neutral greys) and must stay first.
    /// </summary>
    public static IReadOnlyList<AppearancePalette> Palettes { get; } = new[]
    {
        new AppearancePalette(DefaultPalette, DefaultAccent, DefaultAccent, 0,    0),
        new AppearancePalette("Ocean",    "#0EA5E9", "#0EA5E9", 0.07, 0.045),
        new AppearancePalette("Forest",   "#14A37F", "#14A37F", 0.07, 0.045),
        new AppearancePalette("Plum",     "#8A5CF5", "#8A5CF5", 0.07, 0.045),
        new AppearancePalette("Rose",     "#D4406B", "#D4406B", 0.06, 0.04),
        new AppearancePalette("Amber",    "#D29014", "#D29014", 0.06, 0.045),
        new AppearancePalette("Graphite", "#64748B", "#64748B", 0.06, 0.05),
    };

    /// <summary>Accent swatches. The Windows accent is offered separately.</summary>
    public static IReadOnlyList<(string Name, string Hex)> Accents { get; } = new[]
    {
        ("Blue",   "#3A6FF8"),
        ("Green",  "#14A37F"),
        ("Purple", "#8A5CF5"),
        ("Sky",    "#0EA5E9"),
        ("Amber",  "#D29014"),
        ("Rose",   "#D4406B"),
        ("Slate",  "#64748B"),
    };

    /// <summary>The background brushes a palette tints. Text, borders and status colours are left alone.</summary>
    public static IReadOnlyList<string> TintedSurfaceKeys { get; } = new[]
    {
        "AppBackgroundBrush", "TitleBarBackgroundBrush", "SidebarBackgroundBrush",
        "PaneBackgroundBrush", "Pane2BackgroundBrush", "ElevatedBackgroundBrush",
        "InputBackgroundBrush",
    };

    /// <summary>The palette with this name, or Default when it's unknown/empty.</summary>
    public static AppearancePalette FindPalette(string? name) =>
        Palettes.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? Palettes[0];

    /// <summary>
    /// The accent hex to actually paint with: the Windows accent when asked for
    /// (falling back to the default if Windows gave none), otherwise the stored
    /// hex if it parses, otherwise the default.
    /// </summary>
    public static string ResolveAccent(string? stored, string? windowsAccentHex)
    {
        if (string.Equals(stored, WindowsAccent, StringComparison.OrdinalIgnoreCase))
            return TryParseHex(windowsAccentHex, out _) ? Normalize(windowsAccentHex!) : DefaultAccent;
        return TryParseHex(stored, out _) ? Normalize(stored!) : DefaultAccent;
    }

    /// <summary>
    /// Mix <paramref name="baseHex"/> toward <paramref name="tintHex"/> by
    /// <paramref name="amount"/> (0–1). Keeps the base colour's alpha.
    /// Accepts #RGB, #RRGGBB or #AARRGGBB.
    /// </summary>
    public static string Mix(string baseHex, string tintHex, double amount)
    {
        if (!TryParseHex(baseHex, out var b)) return baseHex;
        if (!TryParseHex(tintHex, out var t) || amount <= 0) return Format(b);
        amount = Math.Min(1, amount);
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        return Format((b.A, M(b.R, t.R), M(b.G, t.G), M(b.B, t.B)));
    }

    /// <summary>
    /// The Windows accent is stored in the registry as a DWORD in ABGR order
    /// (HKCU\Software\Microsoft\Windows\DWM\AccentColor). Returns #RRGGBB.
    /// </summary>
    public static string FromAbgr(uint abgr)
    {
        byte r = (byte)(abgr & 0xFF);
        byte g = (byte)((abgr >> 8) & 0xFF);
        byte b = (byte)((abgr >> 16) & 0xFF);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public static bool TryParseHex(string? hex, out (byte A, byte R, byte G, byte B) c)
    {
        c = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length == 6) s = "FF" + s;
        if (s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        c = ((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    private static string Normalize(string hex)
    {
        TryParseHex(hex, out var c);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private static string Format((byte A, byte R, byte G, byte B) c) =>
        c.A == 0xFF ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
