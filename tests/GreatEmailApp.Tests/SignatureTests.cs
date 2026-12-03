// FILE: tests/GreatEmailApp.Tests/SignatureTests.cs
// Created: 2026-12-03 | Revised: 2026-12-03 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Signatures (P2-2): plain text → HTML block, placed under the blank first
// line and above the quoted email; swapped when the From account changes.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class SignatureTests
{
    private const string Quote = "<div class=\"quote\"><b>From:</b> Jay</div>";

    [Fact]
    public void ToHtml_KeepsLineBreaks_AndEscapes()
    {
        Assert.Equal("<div class=\"tgea-signature\">James Reed<br>Fiks&#39;d IT &amp; Repair<br>&lt;555&gt;</div>",
            Signatures.ToHtml("James Reed\r\nFiks'd IT & Repair\n<555>\n\n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n ")]
    public void BlankSignature_AddsNothing(string? text)
    {
        Assert.Equal("", Signatures.ToHtml(text));
        Assert.Equal(Signatures.BlankLine + Quote, Signatures.Insert(Signatures.BlankLine + Quote, Signatures.ToHtml(text)));
    }

    [Fact]
    public void NewEmail_SignatureUnderABlankLine()
    {
        var sig = Signatures.ToHtml("James");
        Assert.Equal(Signatures.BlankLine + Signatures.BlankLine + sig, Signatures.Insert("", sig));
    }

    [Fact]
    public void Reply_SignatureAboveTheQuote()
    {
        var sig = Signatures.ToHtml("James");
        var body = Signatures.Insert(Signatures.BlankLine + Quote, sig);
        Assert.True(body.IndexOf(sig, StringComparison.Ordinal) < body.IndexOf(Quote, StringComparison.Ordinal));
        Assert.StartsWith(Signatures.BlankLine, body, StringComparison.Ordinal);
        Assert.EndsWith(Quote, body, StringComparison.Ordinal);
    }

    [Fact]
    public void Replace_SwapsOnlyTheSignature()
    {
        var typed = "<p>Hi Jay, sounds good.</p>";
        var body = typed + Signatures.ToHtml("James\nFiks'd IT") + Quote;
        var swapped = Signatures.Replace(body, Signatures.ToHtml("James\nFixLogic"));
        Assert.Equal(typed + Signatures.ToHtml("James\nFixLogic") + Quote, swapped);
        Assert.Equal(typed + Quote, Signatures.Replace(body, ""));       // account with no signature
    }

    [Fact]
    public void Replace_WithoutABlock_Inserts()
    {
        var sig = Signatures.ToHtml("James");
        Assert.Equal(Signatures.Insert(Signatures.BlankLine + Quote, sig), Signatures.Replace(Signatures.BlankLine + Quote, sig));
    }

    [Fact]
    public void TextFor_PicksNewOrReply()
    {
        var a = Make.Account("jreed@fiksdit.com");
        a.SignatureNew = "new";
        a.SignatureReply = "reply";
        Assert.Equal("new", Signatures.TextFor(a, reply: false));
        Assert.Equal("reply", Signatures.TextFor(a, reply: true));
        Assert.Equal("", Signatures.TextFor(null, reply: true));
    }
}
