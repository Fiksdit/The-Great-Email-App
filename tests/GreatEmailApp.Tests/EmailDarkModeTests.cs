// FILE: tests/GreatEmailApp.Tests/EmailDarkModeTests.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// EmailDarkMode: an email's own colours made readable on the dark reading pane.
// The Daily Report (inline color:#111) rendered black on near-black before.

using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Tests;

public class EmailDarkModeTests
{
    [Fact]
    public void DailyReport_NearBlackText_BecomesLight()
    {
        var html = "<div style=\"font-family:Arial,sans-serif;font-size:14px;color:#111\">Daily Report</div>";
        var outHtml = EmailDarkMode.Adapt(html);
        Assert.DoesNotContain("color:#111", outHtml);
        Assert.Contains("font-family:Arial,sans-serif;font-size:14px;color:#", outHtml);
        var hex = outHtml.Split("color:#")[1][..6];
        Assert.True(Convert.ToInt32(hex[..2], 16) > 0xc0, $"expected light text, got #{hex}");
    }

    [Fact]
    public void ColouredLink_KeepsItsHue_ButGetsLighter()
    {
        var c = EmailDarkMode.AdaptColor("#4f46e5", isBackground: false)!;
        var r = Convert.ToInt32(c[1..3], 16); var g = Convert.ToInt32(c[3..5], 16); var b = Convert.ToInt32(c[5..7], 16);
        Assert.True(b > r && b > g, $"still blue-purple: {c}");
        Assert.True(r > 0x4f, $"lighter than the original: {c}");
    }

    [Fact]
    public void LightText_IsLeftAlone() =>
        Assert.Null(EmailDarkMode.AdaptColor("#ffffff", isBackground: false));

    [Fact]
    public void WhiteBackground_BecomesThePageColour() =>
        Assert.Equal("#1f1f1f", EmailDarkMode.AdaptColor("#fff", isBackground: true));

    [Fact]
    public void DarkOrMidBackground_IsLeftAlone()
    {
        Assert.Null(EmailDarkMode.AdaptColor("#000080", isBackground: true));
        Assert.Null(EmailDarkMode.AdaptColor("#3a6ff8", isBackground: true));
    }

    [Fact]
    public void LegacyAttributes_AreAdapted()
    {
        var outHtml = EmailDarkMode.Adapt("<table bgcolor=\"#FFFFFF\"><tr><td><font color=black>Hi</font></td></tr></table>");
        Assert.Contains("bgcolor=\"#1f1f1f\"", outHtml);
        Assert.DoesNotContain("color=black", outHtml);
    }

    [Fact]
    public void StyleBlocks_AreAdapted_ButUrlsAndText_AreNot()
    {
        var html = "<style>.x{background:url(img/white.png) #ffffff no-repeat;color:rgb(0,0,0)}</style>" +
                   "<p>Pick a white or black case.</p>";
        var outHtml = EmailDarkMode.Adapt(html);
        Assert.Contains("url(img/white.png)", outHtml);
        Assert.Contains("#1f1f1f no-repeat", outHtml);
        Assert.DoesNotContain("rgb(0,0,0)", outHtml);
        Assert.Contains("<p>Pick a white or black case.</p>", outHtml); // body text untouched
    }

    [Fact]
    public void UnknownWords_AndTransparent_AreLeftAlone()
    {
        var html = "<td style=\"background:transparent;border:1px solid;color:inherit\">x</td>";
        Assert.Equal(html, EmailDarkMode.Adapt(html));
    }
}
