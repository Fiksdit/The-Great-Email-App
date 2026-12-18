// FILE: tests/GreatEmailApp.Tests/AppearanceTests.cs
// Created: 2026-12-18 | Revised: 2026-12-18 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 1: palettes, accent resolution and colour mixing (Settings › Appearance).

using System.Linq;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using Xunit;

namespace GreatEmailApp.Tests;

public class AppearanceTests
{
    [Fact]
    public void Default_palette_is_first_and_keeps_the_original_design()
    {
        var p = Appearance.Palettes[0];
        Assert.Equal("Default", p.Name);
        Assert.Equal("#3A6FF8", p.Accent);
        Assert.Equal(0, p.TintStrengthDark);
        Assert.Equal(0, p.TintStrengthLight);
        // New installs start on it.
        Assert.Equal("Default", new AppSettings().Palette);
        Assert.Equal("#3A6FF8", new AppSettings().Accent);
    }

    [Fact]
    public void Default_palette_leaves_every_surface_unchanged()
    {
        var p = Appearance.FindPalette("Default");
        Assert.Equal("#262626", Appearance.Mix("#262626", p.Tint, p.TintStrengthDark));
        Assert.Equal("#FFFFFF", Appearance.Mix("#FFFFFF", p.Tint, p.TintStrengthLight));
    }

    [Theory]
    [InlineData("ocean", "Ocean")]
    [InlineData("Forest", "Forest")]
    [InlineData("no-such-palette", "Default")]
    [InlineData(null, "Default")]
    [InlineData("", "Default")]
    public void FindPalette_ignores_case_and_falls_back_to_default(string? name, string expected) =>
        Assert.Equal(expected, Appearance.FindPalette(name).Name);

    [Fact]
    public void Palette_names_are_unique()
    {
        var names = Appearance.Palettes.Select(p => p.Name.ToLowerInvariant()).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Mix_moves_toward_the_tint_by_the_amount()
    {
        Assert.Equal("#808080", Appearance.Mix("#000000", "#FFFFFF", 0.5023)); // 128 each
        Assert.Equal("#FFFFFF", Appearance.Mix("#000000", "#FFFFFF", 1));
        Assert.Equal("#FFFFFF", Appearance.Mix("#000000", "#FFFFFF", 5)); // clamped
        Assert.Equal("#123456", Appearance.Mix("#123456", "#FFFFFF", 0));
    }

    [Fact]
    public void Mix_keeps_base_alpha_and_reads_wpf_colour_strings()
    {
        // WPF Color.ToString() gives #AARRGGBB.
        Assert.Equal("#262626", Appearance.Mix("#FF262626", "#000000", 0));
        Assert.Equal("#80FFFFFF", Appearance.Mix("#80000000", "#FFFFFF", 1));
    }

    [Fact]
    public void Mix_returns_base_untouched_when_tint_is_bad()
    {
        Assert.Equal("#262626", Appearance.Mix("#262626", "not-a-colour", 0.5));
        Assert.Equal("garbage", Appearance.Mix("garbage", "#FFFFFF", 0.5));
    }

    [Theory]
    [InlineData("#14a37f", null, "#14A37F")]
    [InlineData("windows", "#0078D4", "#0078D4")]
    [InlineData("Windows", "#0078d4", "#0078D4")]
    [InlineData("windows", null, "#3A6FF8")]      // Windows gave nothing → default
    [InlineData("not-a-colour", null, "#3A6FF8")]
    [InlineData(null, null, "#3A6FF8")]
    public void ResolveAccent(string? stored, string? windows, string expected) =>
        Assert.Equal(expected, Appearance.ResolveAccent(stored, windows));

    [Fact]
    public void FromAbgr_reads_the_registry_byte_order()
    {
        // Windows default blue #0078D4 stored as 0xFFD47800 (A B G R).
        Assert.Equal("#0078D4", Appearance.FromAbgr(0xFFD47800));
    }

    [Fact]
    public void Palette_syncs_between_pcs()
    {
        var target = new AppSettings();
        target.CopySyncableFrom(new AppSettings { Palette = "Plum", Accent = "windows" });
        Assert.Equal("Plum", target.Palette);
        Assert.Equal("windows", target.Accent);

        // A cloud copy from an older version has no palette → Default.
        target.CopySyncableFrom(new AppSettings { Palette = null! });
        Assert.Equal("Default", target.Palette);
    }
}
