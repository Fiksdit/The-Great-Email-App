// FILE: src/GreatEmailApp.Core/Services/EmailDarkMode.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Adapts an HTML email's own colours for the dark reading pane, the way
// Outlook's dark mode does. The pane paints a near-black page (#1f1f1f) with
// light default text, but an email that sets its own text colour inline
// (the nightly Daily Report uses color:#111) stayed near-black on near-black.
//
// What it rewrites — only colours, never layout:
//   - CSS in style="..." attributes and <style> blocks: color, background,
//     background-color, border colours.
//   - Legacy attributes: color= / text= / link= / vlink= / alink= (text) and
//     bgcolor= (background).
// Text colours that read poorly on the dark page are lightened (hue kept, so a
// purple link stays purple) until they reach 4.5:1 contrast (WCAG AA). Light
// backgrounds are darkened (white -> the page colour); mid and dark
// backgrounds are left alone. Images are never touched.
// NOTE: contrast is judged against the page colour, not the element's own
// background — good enough for email, where light-on-colour buttons keep their
// colour and their (already light) text passes untouched.

using System.Globalization;
using System.Text.RegularExpressions;

namespace GreatEmailApp.Core.Services;

public static class EmailDarkMode
{
    // The reading pane's dark page colour (MessageBodyView ThemeCss).
    private const double PageR = 0x1f / 255.0, PageG = 0x1f / 255.0, PageB = 0x1f / 255.0;
    private const double MinTextContrast = 4.5; // WCAG AA for body text

    private static readonly Regex StyleAttr = new(
        @"(\sstyle\s*=\s*)(""[^""]*""|'[^']*')",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StyleBlock = new(
        @"(<style\b[^>]*>)(.*?)(</style\s*>)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    // color: / background: / background-color: / border-*-color: declarations.
    // The value runs to the next ; } or quote.
    private static readonly Regex Declaration = new(
        @"(?<![\w-])(color|background-color|background|border(?:-top|-right|-bottom|-left)?-color|border(?:-top|-right|-bottom|-left)?)(\s*:\s*)([^;}""']+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Legacy HTML colour attributes inside a tag.
    private static readonly Regex ColorAttr = new(
        @"(\s(?:bgcolor|color|text|link|vlink|alink)\s*=\s*)(""[^""]*""|'[^']*'|[#\w]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Tag = new(@"<[a-zA-Z][^>]*>", RegexOptions.Compiled);

    // A colour token inside a CSS value: #hex, rgb()/rgba(), or a word (checked
    // against the named-colour table).
    private static readonly Regex ColorToken = new(
        @"#[0-9a-fA-F]{3,8}\b|rgba?\([^)]*\)|\b[a-zA-Z]+\b",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, (byte R, byte G, byte B)> Named =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["black"] = (0, 0, 0), ["white"] = (255, 255, 255),
            ["gray"] = (128, 128, 128), ["grey"] = (128, 128, 128),
            ["dimgray"] = (105, 105, 105), ["dimgrey"] = (105, 105, 105),
            ["darkgray"] = (169, 169, 169), ["darkgrey"] = (169, 169, 169),
            ["silver"] = (192, 192, 192), ["lightgray"] = (211, 211, 211), ["lightgrey"] = (211, 211, 211),
            ["gainsboro"] = (220, 220, 220), ["whitesmoke"] = (245, 245, 245),
            ["navy"] = (0, 0, 128), ["darkblue"] = (0, 0, 139), ["blue"] = (0, 0, 255),
            ["maroon"] = (128, 0, 0), ["darkred"] = (139, 0, 0), ["red"] = (255, 0, 0),
            ["green"] = (0, 128, 0), ["darkgreen"] = (0, 100, 0), ["purple"] = (128, 0, 128),
            ["teal"] = (0, 128, 128), ["olive"] = (128, 128, 0),
            ["ivory"] = (255, 255, 240), ["beige"] = (245, 245, 220), ["linen"] = (250, 240, 230),
            ["snow"] = (255, 250, 250), ["aliceblue"] = (240, 248, 255), ["ghostwhite"] = (248, 248, 255),
            ["lightyellow"] = (255, 255, 224), ["lightblue"] = (173, 216, 230),
        };

    /// <summary>Rewrite the email's own colours for the dark reading pane.</summary>
    public static string Adapt(string html)
    {
        if (string.IsNullOrEmpty(html)) return html ?? "";

        // 1. <style> blocks.
        html = StyleBlock.Replace(html, m =>
            m.Groups[1].Value + AdaptCss(m.Groups[2].Value) + m.Groups[3].Value);

        // 2. Tags: style="..." and legacy colour attributes.
        return Tag.Replace(html, tag =>
        {
            var t = StyleAttr.Replace(tag.Value, m =>
            {
                var quoted = m.Groups[2].Value;
                var q = quoted[0];
                return m.Groups[1].Value + q + AdaptCss(quoted[1..^1]) + q;
            });
            return ColorAttr.Replace(t, m =>
            {
                var name = m.Groups[1].Value.Trim().TrimEnd('=').Trim();
                var isBg = name.Equals("bgcolor", StringComparison.OrdinalIgnoreCase);
                var raw = m.Groups[2].Value;
                var q = raw[0] is '"' or '\'' ? raw[0].ToString() : "";
                var value = q.Length > 0 ? raw[1..^1] : raw;
                var adapted = AdaptColor(value.Trim(), isBg);
                return adapted is null ? m.Value : m.Groups[1].Value + q + adapted + q;
            });
        });
    }

    private static string AdaptCss(string css) =>
        Declaration.Replace(css, m =>
        {
            var prop = m.Groups[1].Value.ToLowerInvariant();
            bool isBg = prop.StartsWith("background", StringComparison.Ordinal);
            // Borders read like text (a line on the page): lighten dark ones.
            // url(...) parts pass through untouched ("white.png" is a file, not a colour).
            var parts = UrlPart.Split(m.Groups[3].Value);
            for (int i = 0; i < parts.Length; i++)
                if (!UrlPart.IsMatch(parts[i]))
                    parts[i] = ColorToken.Replace(parts[i], t => AdaptColor(t.Value, isBg) ?? t.Value);
            return m.Groups[1].Value + m.Groups[2].Value + string.Concat(parts);
        });

    // Capturing, so Regex.Split keeps the url(...) pieces in the output.
    private static readonly Regex UrlPart = new(@"(url\([^)]*\))", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The adapted colour as #rrggbb, or null to leave the token alone.</summary>
    internal static string? AdaptColor(string token, bool isBackground) // internal: unit tests
    {
        if (!TryParse(token, out var r, out var g, out var b, out var alpha)) return null;
        var (h, s, l) = ToHsl(r, g, b);

        if (isBackground)
        {
            // Only genuinely light backgrounds (perceived brightness > 0.4:
            // white, pale greys, pastels) go dark; a saturated button colour
            // like #3a6ff8 has high HSL lightness but isn't light, so it stays.
            // White -> the page colour (L 0.12), continuous below that.
            if (Luminance(r, g, b) <= 0.4) return null;
            l = 0.12 + (1 - l) * 0.76;
        }
        else
        {
            if (Contrast(r, g, b) >= MinTextContrast) return null;
            // Lighten, keeping hue: start from the mirror lightness, then step
            // up until the text reads on the dark page.
            l = Math.Max(l, 1 - l);
            for (int i = 0; i < 40; i++)
            {
                var (tr, tg, tb) = FromHsl(h, s, l);
                if (Contrast(tr, tg, tb) >= MinTextContrast) break;
                l = Math.Min(1, l + 0.02);
            }
        }

        var (nr, ng, nb) = FromHsl(h, s, l);
        var hex = $"#{To255(nr):x2}{To255(ng):x2}{To255(nb):x2}";
        return alpha < 1 ? $"rgba({To255(nr)},{To255(ng)},{To255(nb)},{alpha.ToString("0.##", CultureInfo.InvariantCulture)})" : hex;
    }

    private static int To255(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);

    private static bool TryParse(string token, out double r, out double g, out double b, out double alpha)
    {
        r = g = b = 0; alpha = 1;
        var t = token.Trim();
        if (t.StartsWith('#'))
        {
            var hex = t[1..];
            if (hex.Length is 3 or 4)
                hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length is not (6 or 8)) return false;
            if (!int.TryParse(hex[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
            r = ((v >> 16) & 0xff) / 255.0; g = ((v >> 8) & 0xff) / 255.0; b = (v & 0xff) / 255.0;
            if (hex.Length == 8 && int.TryParse(hex[6..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a))
                alpha = a / 255.0;
            return true;
        }
        if (t.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var open = t.IndexOf('('); var close = t.LastIndexOf(')');
            if (open < 0 || close <= open) return false;
            var parts = t[(open + 1)..close].Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;
            double Chan(string p) => p.EndsWith('%')
                ? double.Parse(p.TrimEnd('%'), CultureInfo.InvariantCulture) / 100
                : double.Parse(p, CultureInfo.InvariantCulture) / 255;
            try
            {
                r = Chan(parts[0]); g = Chan(parts[1]); b = Chan(parts[2]);
                if (parts.Length >= 4)
                    alpha = parts[3].EndsWith('%')
                        ? double.Parse(parts[3].TrimEnd('%'), CultureInfo.InvariantCulture) / 100
                        : double.Parse(parts[3], CultureInfo.InvariantCulture);
            }
            catch (FormatException) { return false; }
            return true;
        }
        if (Named.TryGetValue(t, out var n))
        {
            r = n.R / 255.0; g = n.G / 255.0; b = n.B / 255.0;
            return true;
        }
        return false;
    }

    private static double Luminance(double r, double g, double b)
    {
        static double Lin(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    private static double Contrast(double r, double g, double b)
    {
        var l1 = Luminance(r, g, b);
        var l2 = Luminance(PageR, PageG, PageB);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0)
                 : max == g ? (b - r) / d + 2
                 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s < 1e-9) return (l, l, l);
        double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
        var q2 = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p2 = 2 * l - q2;
        return (Hue(p2, q2, h + 1.0 / 3), Hue(p2, q2, h), Hue(p2, q2, h - 1.0 / 3));
    }
}
