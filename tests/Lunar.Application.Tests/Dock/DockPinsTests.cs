using Lunar.Application.Dock;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Xunit;

namespace Lunar.Application.Tests.Dock;

public sealed class DockPinsTests
{
    [Fact]
    public void ReadsWhatItWrote()
    {
        var pins = DockPins.From(["Chrome", @"C:\Tools\app, two.exe", "Maker.App_x1!Main"]);

        Assert.Equal(["Chrome", @"C:\Tools\app, two.exe", "Maker.App_x1!Main"], DockPins.Parse(pins.Text).Keys);
        Assert.Empty(DockPins.Parse(null).Keys);
        Assert.Equal("", DockPins.Parse("").Text);
    }

    [Fact]
    public void DropsEmptyRepeatedAndUnusableNames()
    {
        Assert.Equal(["Chrome", "b"], DockPins.Parse("Chrome|| chrome |b\u0001c|" + new string('x', 261) + "|b").Keys);
        Assert.Equal(DockPins.Max, DockPins.From(Enumerable.Range(0, 50).Select(i => "app" + i)).Keys.Count);
    }

    [Fact]
    public void AddsAtTheEndAndOnlyOnce()
    {
        var pins = DockPins.Parse("a|b");

        Assert.Equal("a|b|c", pins.Add("c").Text);
        Assert.Same(pins, pins.Add("A"));
        Assert.Same(pins, pins.Add("x|y"));
        Assert.Same(pins, pins.Add(" "));
        var full = DockPins.From(Enumerable.Range(0, DockPins.Max).Select(i => "app" + i));
        Assert.Same(full, full.Add("one more"));
    }

    [Fact]
    public void RemovesWhateverTheCase()
    {
        Assert.Equal("a|c", DockPins.Parse("a|b|c").Remove("B").Text);
        Assert.Equal("", DockPins.Parse("a").Remove("a").Text);
    }

    [Theory]
    [InlineData("a", 2, "b|c|a")]
    [InlineData("c", 0, "c|a|b")]
    [InlineData("b", 1, "a|b|c")]
    [InlineData("b", 99, "a|c|b")]
    [InlineData("b", -5, "b|a|c")]
    [InlineData("x", 0, "a|b|c")]
    public void MovesInsideTheRow(string key, int to, string expected) => Assert.Equal(expected, DockPins.Parse("a|b|c").Move(key, to).Text);

    [Theory]
    [InlineData(-1, 60)]
    [InlineData(101, 60)]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    public void TheSettingsRepairTheTransparency(int stored, int expected)
    {
        var settings = SettingsRules.Normalize(new LunarSettings { Dock = new DockSettings { Transparency = stored, Pins = " a |a" } }, out var changed);

        Assert.Equal(expected, settings.Dock.Transparency);
        Assert.Equal("a", settings.Dock.Pins);
        Assert.True(changed);
    }

    [Fact]
    public void NoPinsYetIsNotTheSameAsNoPinsLeft()
    {
        Assert.Null(SettingsRules.Normalize(new LunarSettings(), out _).Dock.Pins);
        Assert.Equal("", SettingsRules.Normalize(new LunarSettings { Dock = new DockSettings { Pins = "" } }, out _).Dock.Pins);
    }
}
