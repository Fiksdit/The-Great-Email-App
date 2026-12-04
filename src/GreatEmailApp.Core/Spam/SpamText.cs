// FILE: src/GreatEmailApp.Core/Spam/SpamText.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Text clean-up shared by the keyword filter and the learning model.
// Some previews arrive as raw HTML ("<!DOCTYPE html> <html lang=..." — about
// 1% of the owner's mail, e.g. the "Prime Store" spam), so the filter matched
// keywords against markup. Most previews starting with '<' are NOT HTML but
// plain text opening with a bracketed link ("<https://www.zoom.us/...>"); those
// links are kept. Marketing mail also pads its preview with invisible
// characters (U+034F, U+200C, U+00AD ...) to push the real text out of view.

using System.Net;
using System.Text.RegularExpressions;

namespace GreatEmailApp.Core.Spam;

public static class SpamText
{
    private static readonly Regex HiddenBlocks = new(
        @"<(style|script|head|title)\b[^>]*>.*?(</\1\s*>|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Comments = new(@"<!--.*?(-->|$)", RegexOptions.Singleline | RegexOptions.Compiled);
    // A real tag: name then whitespace, '/', '>' or end. NOT "<https://...>":
    // plain-text previews of HTML mail start with bracketed links (~3,900 of the
    // owner's good messages), and the domain words in them are strong
    // good-mail signals — stripping them doubled the learning filter's false alarms.
    private static readonly Regex Tags = new(@"<[!/?]?[a-zA-Z][a-zA-Z0-9-]*(?=[\s/>]|$)[^>]*(>|$)", RegexOptions.Compiled);
    private static readonly Regex Space = new(@"\s+", RegexOptions.Compiled);

    // Zero-width and padding characters spammers and marketers stuff into previews.
    private static readonly Regex Invisible = new(
        @"[\u034F\u00AD\u180E\u200B-\u200F\u2028-\u202F\u205F-\u206F\uFEFF\u2800\u3164\uFFA0]",
        RegexOptions.Compiled);

    private static readonly Regex HtmlStart = new(@"^\s*<(!doctype|html|head|body|div|table|meta|p|span|style|!--)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>True when the preview is markup rather than text (starts with a tag).</summary>
    public static bool LooksLikeHtml(string? preview) => HtmlStart.IsMatch(preview ?? "");

    /// <summary>
    /// Readable text of a preview: HTML tags, style/script blocks and
    /// comments removed, entities decoded, invisible padding dropped,
    /// whitespace collapsed. Plain previews pass through (only padding and
    /// whitespace change).
    /// </summary>
    public static string CleanPreview(string? preview)
    {
        var s = preview ?? "";
        if (s.Length == 0) return s;
        if (s.Contains('<'))
        {
            s = Comments.Replace(s, " ");
            s = HiddenBlocks.Replace(s, " ");
            s = Tags.Replace(s, " ");
        }
        if (s.Contains('&')) s = WebUtility.HtmlDecode(s);
        s = Invisible.Replace(s, "");
        return Space.Replace(s, " ").Trim();
    }
}
