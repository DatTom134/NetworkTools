using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class ThemeServiceTests
{
    [TestMethod]
    public void CreatePalette_ReturnsDistinctPalettes_ForLightDarkAndCustom()
    {
        var light = ThemeService.CreatePalette(new AppSettings { ThemeMode = ThemeService.ModeLight });
        var dark = ThemeService.CreatePalette(new AppSettings { ThemeMode = ThemeService.ModeDark });
        var custom = ThemeService.CreatePalette(new AppSettings
        {
            ThemeMode = ThemeService.ModeCustom,
            CustomBackgroundHex = "#071A15",
            CustomSurfaceHex = "#0F2922",
            CustomAccentHex = "#10B981",
            CustomTextHex = "#ECFDF5"
        });

        Assert.IsFalse(light.IsDark);
        Assert.IsTrue(dark.IsDark);
        Assert.IsTrue(custom.IsDark);
        Assert.AreNotEqual(light.AppBackground, dark.AppBackground);
        Assert.AreNotEqual(dark.AppBackground, custom.AppBackground);
        Assert.AreNotEqual(light.TextPrimary, dark.TextPrimary);
        Assert.AreEqual(ThemeService.ColorFromHex("#10B981"), custom.Accent);
    }

    [TestMethod]
    public void ApplyToResources_UpdatesMergedDictionaryWithoutShadowingParent()
    {
        var light = ThemeService.CreateLightPalette();
        var dark = ThemeService.CreateDarkPalette();

        var merged = new ResourceDictionary
        {
            ["ThemeAppBgBrush"] = new SolidColorBrush(dark.AppBackground),
            ["ThemeTextPrimaryBrush"] = new SolidColorBrush(dark.TextPrimary)
        };
        var root = new ResourceDictionary();
        root.MergedDictionaries.Add(merged);

        ThemeService.ApplyToResources(root, light);

        Assert.IsEmpty(root.Keys, "Parent dictionary must not shadow keys owned by MergedDictionaries.");
        Assert.AreEqual(light.AppBackground, ((SolidColorBrush)merged["ThemeAppBgBrush"]).Color);
        Assert.AreEqual(light.TextPrimary, ((SolidColorBrush)root["ThemeTextPrimaryBrush"]).Color);
    }

    [TestMethod]
    public void ApplyToResources_SwitchesDarkLightCustomDark_Repeatedly()
    {
        var light = ThemeService.CreateLightPalette();
        var dark = ThemeService.CreateDarkPalette();
        var custom = ThemeService.CreatePalette(new AppSettings
        {
            ThemeMode = ThemeService.ModeCustom,
            CustomBackgroundHex = "#0F0F23",
            CustomSurfaceHex = "#1E1B4B",
            CustomAccentHex = "#818CF8",
            CustomTextHex = "#EEF2FF"
        });

        var res = new ResourceDictionary
        {
            ["AppBackgroundBrush"] = new SolidColorBrush(dark.AppBackground),
            ["GlassCardFillBrush"] = new LinearGradientBrush(dark.GlassFillTop, dark.GlassFillBottom, 45),
            ["GlassCardBorderBrush"] = new LinearGradientBrush(dark.GlassBorder, dark.Border, 45)
        };

        ThemeService.ApplyToResources(res, light);
        Assert.AreEqual(light.AppBackground, ((SolidColorBrush)res["AppBackgroundBrush"]).Color);
        Assert.AreEqual(light.GlassFillTop, ((LinearGradientBrush)res["GlassCardFillBrush"]).GradientStops[0].Color);

        ThemeService.ApplyToResources(res, custom);
        Assert.AreEqual(custom.AppBackground, ((SolidColorBrush)res["AppBackgroundBrush"]).Color);
        Assert.AreEqual(custom.GlassFillTop, ((LinearGradientBrush)res["GlassCardFillBrush"]).GradientStops[0].Color);

        ThemeService.ApplyToResources(res, dark);
        Assert.AreEqual(dark.AppBackground, ((SolidColorBrush)res["AppBackgroundBrush"]).Color);
        Assert.AreEqual(dark.GlassFillTop, ((LinearGradientBrush)res["GlassCardFillBrush"]).GradientStops[0].Color);
    }

    [TestMethod]
    public void NormalizeThemeMode_HandlesCaseWhitespaceAndUnknownValues()
    {
        Assert.AreEqual(ThemeService.ModeDark, ThemeService.NormalizeThemeMode(" dark "));
        Assert.AreEqual(ThemeService.ModeCustom, ThemeService.NormalizeThemeMode("CUSTOM"));
        Assert.AreEqual(ThemeService.ModeLight, ThemeService.NormalizeThemeMode("Light"));
        Assert.AreEqual(ThemeService.ModeLight, ThemeService.NormalizeThemeMode(null));
        Assert.AreEqual(ThemeService.ModeLight, ThemeService.NormalizeThemeMode("unknown"));
    }
}
