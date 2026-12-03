// FILE: src/GreatEmailApp.Core/Services/Signatures.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Email signatures (roadmap P2-2). Plain text per account — one for new mail,
// one for replies/forwards — turned into HTML for the compose editor. The
// signature sits in its own <div class="tgea-signature"> right under the
// blank first line, above any quoted email (like Outlook), so switching the
// From account can swap it without touching what the user typed. HTML
// signatures can come later; this keeps the same marker.

using System.Net;
using System.Text.RegularExpressions;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Services;

public static class Signatures
{
    public const string BlankLine = "<p><br></p>";
    private const string Open = "<div class=\"tgea-signature\">";

    // The signature block. Our own HTML has no nested <div>, so the first
    // </div> closes it.
    private static readonly Regex Block = new(
        "<div class=\"tgea-signature\">.*?</div>", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>The plain-text signature for this account and kind of email ("" if none).</summary>
    public static string TextFor(Account? account, bool reply) =>
        account is null ? "" : (reply ? account.SignatureReply : account.SignatureNew) ?? "";

    /// <summary>Signature block HTML, or "" when the text is blank.</summary>
    public static string ToHtml(string? plain)
    {
        var text = (plain ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n', ' ', '\t');
        if (text.Length == 0) return "";
        var lines = text.Split('\n').Select(l => WebUtility.HtmlEncode(l.TrimEnd()));
        return Open + string.Join("<br>", lines) + "</div>";
    }

    /// <summary>
    /// Body for a fresh compose: <paramref name="body"/> is "" (new email) or
    /// a blank line + quoted original (reply/forward). The signature goes after
    /// the blank line, above the quote.
    /// </summary>
    public static string Insert(string? body, string signatureHtml)
    {
        body ??= "";
        if (signatureHtml.Length == 0) return body;
        var rest = body.StartsWith(BlankLine, StringComparison.Ordinal) ? body[BlankLine.Length..] : body;
        return BlankLine + BlankLine + signatureHtml + rest;
    }

    /// <summary>
    /// Swap the signature block in an edited body (From account changed). With
    /// no block yet, inserts one; with a blank new signature, removes it.
    /// </summary>
    public static string Replace(string? body, string signatureHtml)
    {
        body ??= "";
        var m = Block.Match(body);
        if (!m.Success) return Insert(body, signatureHtml);
        return body[..m.Index] + signatureHtml + body[(m.Index + m.Length)..];
    }
}
