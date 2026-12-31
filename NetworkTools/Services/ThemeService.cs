using System;
using System.Windows;
using System.Windows.Media;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed record ThemePalette(
    Color AppBackground,
    Color BgGradStart,
    Color BgGradMid,
    Color BgGradEnd,
    Color Surface,
    Color SurfaceSubtle,
    Color SurfaceHover,
    Color GlassFillTop,
    Color GlassFillBottom,
    Color GlassBorder,
    Color Border,
    Color BorderStrong,
    Color Divider,
    Color RowAlternate,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
    Color AccentHover,
    Color AccentSoft,
    Color CaptionBarBg,
    Color CaptionBarBorder,
    Color Card,
    Color SubtleCard,
    Color InputBg,
    Color InputHover,
    Color InputFocus,
    Color BorderHover,
    Color GridBg,
    Color GridHeader,
    Color GridHeaderHover,
    Color GridRow,
    Color GridRowHover,
    Color GridRowSelected,
    Color GridLine,
    Color PopupBg,
    Color SecondaryBtnBg,
    Color SecondaryBtnHover,
    Color SecondaryBtnPressed,
    Color PillBg,
    Color PillBorder,
    bool IsDark);

public static class ThemeService
{
    public const string ModeLight = "Light";
    public const string ModeDark = "Dark";
    public const string ModeCustom = "Custom";

    public static ThemePalette CurrentPalette { get; private set; } = CreateLightPalette();

    /// <summary>Phát ra mỗi khi ApplyGlobalTheme hoàn tất cập nhật toàn bộ ResourceDictionary.</summary>
    public static event Action<ThemePalette>? ThemeChanged;

    public static string NormalizeThemeMode(string? mode) => mode?.Trim() switch
    {
        var m when string.Equals(m, ModeDark, StringComparison.OrdinalIgnoreCase) => ModeDark,
        var m when string.Equals(m, ModeCustom, StringComparison.OrdinalIgnoreCase) => ModeCustom,
        _ => ModeLight
    };

    /// <summary>
    /// Điểm áp dụng theme duy nhất (Single Source of Truth) cho toàn ứng dụng:
    /// cập nhật Application.Current.Resources (bao gồm ControlStyles.xaml trong MergedDictionaries),
    /// mọi Window đang mở, và phát ThemeChanged để các vùng gradient/canvas tự đồng bộ.
    /// </summary>
    public static ThemePalette ApplyGlobalTheme(AppSettings settings)
    {
        ThemePalette palette = CreatePalette(settings);
        CurrentPalette = palette;

        Application? app = Application.Current;
        if (app is not null)
        {
            ApplyToResources(app.Resources, palette);
            foreach (Window window in app.Windows)
            {
                if (window is not null)
                {
                    ApplyToResources(window.Resources, palette);
                }
            }
        }

        ThemeChanged?.Invoke(palette);
        return palette;
    }

    public static ThemePalette CreateLightPalette() => new(
        AppBackground: ColorFromHex("#CBE0FA"),
        BgGradStart: ColorFromHex("#BDD7F8"),
        BgGradMid: ColorFromHex("#D7E7FF"),
        BgGradEnd: ColorFromHex("#B3DFF5"),
        Surface: ColorFromHex("#E6FFFFFF"),
        SurfaceSubtle: ColorFromHex("#CCF4F8FF"),
        SurfaceHover: ColorFromHex("#B8FFFFFF"),
        GlassFillTop: ColorFromHex("#EBFFFFFF"),
        GlassFillBottom: ColorFromHex("#D6F1F7FF"),
        GlassBorder: ColorFromHex("#E6FFFFFF"),
        Border: ColorFromHex("#C5D5EA"),
        BorderStrong: ColorFromHex("#9EB6D6"),
        Divider: ColorFromHex("#80CBD5E1"),
        RowAlternate: ColorFromHex("#B3F4F8FF"),
        TextPrimary: ColorFromHex("#0F172A"),
        TextSecondary: ColorFromHex("#475569"),
        TextMuted: ColorFromHex("#64748B"),
        Accent: ColorFromHex("#2563EB"),
        AccentHover: ColorFromHex("#1D4ED8"),
        AccentSoft: ColorFromHex("#DDEAFF"),
        CaptionBarBg: ColorFromHex("#59FFFFFF"),
        CaptionBarBorder: ColorFromHex("#66FFFFFF"),
        Card: ColorFromHex("#E6FFFFFF"),
        SubtleCard: ColorFromHex("#E6F4F8FF"),
        InputBg: ColorFromHex("#E6FFFFFF"),
        InputHover: ColorFromHex("#F4F8FF"),
        InputFocus: ColorFromHex("#FFFFFF"),
        BorderHover: ColorFromHex("#93B4F4"),
        GridBg: ColorFromHex("#88FFFFFF"),
        GridHeader: ColorFromHex("#D9F4F8FF"),
        GridHeaderHover: ColorFromHex("#E8F0FE"),
        GridRow: ColorFromHex("#99FFFFFF"),
        GridRowHover: ColorFromHex("#EBF2FF"),
        GridRowSelected: ColorFromHex("#E0ECFF"),
        GridLine: ColorFromHex("#66DCE6F5"),
        PopupBg: ColorFromHex("#FFFFFF"),
        SecondaryBtnBg: ColorFromHex("#D9FFFFFF"),
        SecondaryBtnHover: ColorFromHex("#F5FFFFFF"),
        SecondaryBtnPressed: ColorFromHex("#E2E8F0"),
        PillBg: ColorFromHex("#EDF4FF"),
        PillBorder: ColorFromHex("#CFE0FA"),
        IsDark: false);

    public static ThemePalette CreateDarkPalette() => new(
        AppBackground: ColorFromHex("#0A0F1C"),
        BgGradStart: ColorFromHex("#0A0F1C"),
        BgGradMid: ColorFromHex("#0E1526"),
        BgGradEnd: ColorFromHex("#121D34"),
        Surface: ColorFromHex("#E6162036"),
        SurfaceSubtle: ColorFromHex("#CC19243D"),
        SurfaceHover: ColorFromHex("#59334155"),
        GlassFillTop: ColorFromHex("#EB131B2E"),
        GlassFillBottom: ColorFromHex("#EB18223A"),
        GlassBorder: ColorFromHex("#4094A3B8"),
        Border: ColorFromHex("#3E5270"),
        BorderStrong: ColorFromHex("#557096"),
        Divider: ColorFromHex("#4764748B"),
        RowAlternate: ColorFromHex("#FF151F35"),
        TextPrimary: ColorFromHex("#F4F8FF"),
        TextSecondary: ColorFromHex("#B8CEE8"),
        TextMuted: ColorFromHex("#8CA8CF"),
        Accent: ColorFromHex("#5CC8FF"),
        AccentHover: ColorFromHex("#7DD3FC"),
        AccentSoft: ColorFromHex("#2E38BDF8"),
        CaptionBarBg: ColorFromHex("#E60A0F1C"),
        CaptionBarBorder: ColorFromHex("#3394A3B8"),
        Card: ColorFromHex("#EB131B2E"),
        SubtleCard: ColorFromHex("#CC19243D"),
        InputBg: ColorFromHex("#FF162035"),
        InputHover: ColorFromHex("#FF1F2D49"),
        InputFocus: ColorFromHex("#FF1A2640"),
        BorderHover: ColorFromHex("#5CC8FF"),
        GridBg: ColorFromHex("#FF0F172A"),
        GridHeader: ColorFromHex("#FF17223B"),
        GridHeaderHover: ColorFromHex("#FF202F50"),
        GridRow: ColorFromHex("#FF121B30"),
        GridRowHover: ColorFromHex("#2E38BDF8"),
        GridRowSelected: ColorFromHex("#472563EB"),
        GridLine: ColorFromHex("#334F668A"),
        PopupBg: ColorFromHex("#FF192338"),
        SecondaryBtnBg: ColorFromHex("#FF1D2A44"),
        SecondaryBtnHover: ColorFromHex("#FF263759"),
        SecondaryBtnPressed: ColorFromHex("#FF30446C"),
        PillBg: ColorFromHex("#FF19243D"),
        PillBorder: ColorFromHex("#3E5270"),
        IsDark: true);

    public static ThemePalette CreatePalette(AppSettings settings)
    {
        if (string.Equals(settings.ThemeMode, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            return CreateDarkPalette();
        }

        if (string.Equals(settings.ThemeMode, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            Color bg = ColorFromHex(settings.CustomBackgroundHex, ColorFromHex("#0D1322"));
            Color surf = ColorFromHex(settings.CustomSurfaceHex, ColorFromHex("#1E293B"));
            Color accent = ColorFromHex(settings.CustomAccentHex, ColorFromHex("#38BDF8"));
            bool isDark = IsColorDark(bg);
            Color text = ColorFromHex(settings.CustomTextHex, isDark ? ColorFromHex("#F1F5F9") : ColorFromHex("#0F172A"));

            Color secText = isDark ? Blend(text, bg, 0.36) : Blend(text, bg, 0.32);
            Color cardBase = isDark ? Blend(surf, bg, 0.35) : Blend(surf, Colors.White, 0.35);
            Color inputBase = isDark ? Blend(surf, Colors.White, 0.06) : Blend(surf, Colors.White, 0.65);
            Color border = isDark ? Color.FromArgb(75, 148, 163, 184) : Blend(bg, text, 0.22);

            return new ThemePalette(
                AppBackground: bg,
                BgGradStart: Blend(bg, Colors.Black, isDark ? 0.18 : 0.04),
                BgGradMid: bg,
                BgGradEnd: Blend(bg, accent, isDark ? 0.14 : 0.12),
                Surface: Color.FromArgb(224, surf.R, surf.G, surf.B),
                SurfaceSubtle: Color.FromArgb(204, cardBase.R, cardBase.G, cardBase.B),
                SurfaceHover: Color.FromArgb(isDark ? (byte)90 : (byte)184, surf.R, surf.G, surf.B),
                GlassFillTop: Color.FromArgb(232, cardBase.R, cardBase.G, cardBase.B),
                GlassFillBottom: Color.FromArgb(215, Blend(cardBase, bg, 0.18).R, Blend(cardBase, bg, 0.18).G, Blend(cardBase, bg, 0.18).B),
                GlassBorder: isDark ? Color.FromArgb(56, 148, 163, 184) : Color.FromArgb(230, 255, 255, 255),
                Border: border,
                BorderStrong: isDark ? Color.FromArgb(115, 148, 163, 184) : Blend(bg, text, 0.35),
                Divider: Color.FromArgb(90, secText.R, secText.G, secText.B),
                RowAlternate: Color.FromArgb(isDark ? (byte)95 : (byte)160, surf.R, surf.G, surf.B),
                TextPrimary: text,
                TextSecondary: secText,
                TextMuted: secText,
                Accent: accent,
                AccentHover: Blend(accent, isDark ? Colors.White : Colors.Black, 0.15),
                AccentSoft: Color.FromArgb(isDark ? (byte)55 : (byte)45, accent.R, accent.G, accent.B),
                CaptionBarBg: Color.FromArgb(isDark ? (byte)204 : (byte)90, bg.R, bg.G, bg.B),
                CaptionBarBorder: border,
                Card: Color.FromArgb(230, cardBase.R, cardBase.G, cardBase.B),
                SubtleCard: Color.FromArgb(204, surf.R, surf.G, surf.B),
                InputBg: Color.FromArgb(230, inputBase.R, inputBase.G, inputBase.B),
                InputHover: Color.FromArgb(235, Blend(inputBase, accent, 0.10).R, Blend(inputBase, accent, 0.10).G, Blend(inputBase, accent, 0.10).B),
                InputFocus: Color.FromArgb(255, inputBase.R, inputBase.G, inputBase.B),
                BorderHover: accent,
                GridBg: Color.FromArgb(153, bg.R, bg.G, bg.B),
                GridHeader: Color.FromArgb(230, cardBase.R, cardBase.G, cardBase.B),
                GridHeaderHover: Color.FromArgb(230, surf.R, surf.G, surf.B),
                GridRow: Color.FromArgb(135, cardBase.R, cardBase.G, cardBase.B),
                GridRowHover: Color.FromArgb(46, accent.R, accent.G, accent.B),
                GridRowSelected: Color.FromArgb(75, accent.R, accent.G, accent.B),
                GridLine: Color.FromArgb(55, secText.R, secText.G, secText.B),
                PopupBg: Color.FromArgb(250, surf.R, surf.G, surf.B),
                SecondaryBtnBg: Color.FromArgb(212, inputBase.R, inputBase.G, inputBase.B),
                SecondaryBtnHover: Color.FromArgb(235, Blend(inputBase, accent, 0.12).R, Blend(inputBase, accent, 0.12).G, Blend(inputBase, accent, 0.12).B),
                SecondaryBtnPressed: Color.FromArgb(255, Blend(inputBase, bg, 0.25).R, Blend(inputBase, bg, 0.25).G, Blend(inputBase, bg, 0.25).B),
                PillBg: Color.FromArgb(204, inputBase.R, inputBase.G, inputBase.B),
                PillBorder: border,
                IsDark: isDark);
        }

        return CreateLightPalette();
    }

    public static void ApplyToResources(ResourceDictionary resources, ThemePalette p, bool animate = false)
    {
        if (resources is null) return;

        foreach (ResourceDictionary merged in resources.MergedDictionaries)
        {
            ApplyToResources(merged, p, animate);
        }

        SetBrush(resources, "AppBackgroundBrush", p.AppBackground, animate);
        SetBrush(resources, "SurfaceBrush", p.Surface, animate);
        SetBrush(resources, "SurfaceSubtleBrush", p.SurfaceSubtle, animate);
        SetBrush(resources, "SurfaceHoverBrush", p.SurfaceHover, animate);
        SetBrush(resources, "GlassBorderBrush", p.GlassBorder, animate);
        SetBrush(resources, "GlassCardBorderBrush", p.GlassBorder, animate);
        SetBrush(resources, "BorderBrush", p.Border, animate);
        SetBrush(resources, "BorderStrongBrush", p.BorderStrong, animate);
        SetBrush(resources, "DividerBrush", p.Divider, animate);
        SetBrush(resources, "RowAlternateBrush", p.RowAlternate, animate);
        SetBrush(resources, "TextPrimaryBrush", p.TextPrimary, animate);
        SetBrush(resources, "TextSecondaryBrush", p.TextSecondary, animate);
        SetBrush(resources, "AccentBrush", p.Accent, animate);
        SetBrush(resources, "AccentHoverBrush", p.AccentHover, animate);
        SetBrush(resources, "AccentSoftBrush", p.AccentSoft, animate);
        SetBrush(resources, "FocusBrush", p.AccentHover, animate);

        // Child UserControls tokens
        SetBrush(resources, "Ink", p.TextPrimary, animate);
        SetBrush(resources, "Muted", p.TextSecondary, animate);
        SetBrush(resources, "Line", p.Border, animate);
        SetBrush(resources, "Accent", p.Accent, animate);
        SetBrush(resources, "Blue", p.Accent, animate);

        // Global ControlStyles tokens
        SetBrush(resources, "ThemeAppBgBrush", p.AppBackground, animate);
        SetBrush(resources, "ThemeCardBrush", p.Card, animate);
        SetBrush(resources, "ThemeSurfaceBrush", p.Surface, animate);

        // Semantic status & alert tokens (bright, high-contrast on dark surfaces)
        SetBrush(resources, "ThemeSuccessBrush", p.IsDark ? ColorFromHex("#34D399") : ColorFromHex("#059669"), animate);
        SetBrush(resources, "ThemeWarningBrush", p.IsDark ? ColorFromHex("#FBBF24") : ColorFromHex("#B45309"), animate);
        SetBrush(resources, "ThemeDangerBrush", p.IsDark ? ColorFromHex("#FB7185") : ColorFromHex("#DC2626"), animate);
        SetBrush(resources, "ThemeInfoBrush", p.IsDark ? ColorFromHex("#38BDF8") : ColorFromHex("#0284C7"), animate);
        SetBrush(resources, "ThemeSuccessSoftBrush", p.IsDark ? ColorFromHex("#2610B981") : ColorFromHex("#E8F7F0"), animate);
        SetBrush(resources, "ThemeWarningSoftBrush", p.IsDark ? ColorFromHex("#26F59E0B") : ColorFromHex("#FEF3C7"), animate);
        SetBrush(resources, "ThemeDangerSoftBrush", p.IsDark ? ColorFromHex("#26F43F5E") : ColorFromHex("#FFE4E6"), animate);
        SetBrush(resources, "ThemeWarningBorderBrush", p.IsDark ? ColorFromHex("#66FBBF24") : ColorFromHex("#FCD34D"), animate);
        SetBrush(resources, "ThemeSuccessBorderBrush", p.IsDark ? ColorFromHex("#6634D399") : ColorFromHex("#6EE7B7"), animate);
        SetBrush(resources, "ThemeDangerBorderBrush", p.IsDark ? ColorFromHex("#66FB7185") : ColorFromHex("#FDA4AF"), animate);
        SetBrush(resources, "ThemeAccentBorderBrush", Color.FromArgb(p.IsDark ? (byte)115 : (byte)96, p.Accent.R, p.Accent.G, p.Accent.B), animate);
        SetBrush(resources, "ThemeScrollThumbBrush", p.IsDark ? ColorFromHex("#6694A3B8") : ColorFromHex("#5964748B"), animate);
        SetBrush(resources, "ThemeScrollThumbHoverBrush", p.IsDark ? ColorFromHex("#B3CBD5E1") : ColorFromHex("#99475569"), animate);
        SetBrush(resources, "ThemeScrollThumbDragBrush", p.IsDark ? ColorFromHex("#E65CC8FF") : ColorFromHex("#CC2563EB"), animate);
        SetBrush(resources, "ThemeCaptionBarBgBrush", p.CaptionBarBg, animate);
        SetBrush(resources, "ThemeCaptionBarBorderBrush", p.CaptionBarBorder, animate);
        SetBrush(resources, "ThemeCaptionHoverBgBrush", p.IsDark ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(128, 255, 255, 255), animate);

        // Keep MainWindow semantic brushes bright in Dark Theme
        SetBrush(resources, "SuccessBrush", p.IsDark ? ColorFromHex("#34D399") : ColorFromHex("#059669"), animate);
        SetBrush(resources, "DangerBrush", p.IsDark ? ColorFromHex("#FB7185") : ColorFromHex("#E11D48"), animate);
        SetBrush(resources, "WarningBrush", p.IsDark ? ColorFromHex("#FBBF24") : ColorFromHex("#D97706"), animate);
        SetBrush(resources, "InfoBrush", p.IsDark ? ColorFromHex("#38BDF8") : ColorFromHex("#0284C7"), animate);
        SetBrush(resources, "SuccessSoftBrush", p.IsDark ? ColorFromHex("#2610B981") : ColorFromHex("#D1FAE5"), animate);
        SetBrush(resources, "DangerSoftBrush", p.IsDark ? ColorFromHex("#26F43F5E") : ColorFromHex("#FFE4E6"), animate);

        Color primaryBg = p.Accent;
        Color primaryHover = p.AccentHover;
        Color primaryPressed = Blend(p.Accent, Colors.Black, 0.22);
        Color primaryBorder = Blend(p.Accent, Colors.White, 0.28);
        Color primaryFg = IsColorDark(primaryBg) ? ColorFromHex("#FFFFFF") : ColorFromHex("#0B1220");

        // SettingsWindow tokens
        SetBrush(resources, "SettingsSidebarBrush", p.IsDark ? ColorFromHex("#FF0D1424") : ColorFromHex("#F7F9FC"), animate);
        SetBrush(resources, "SettingsContentBrush", p.AppBackground, animate);
        SetBrush(resources, "SettingsSurfaceBrush", p.IsDark ? ColorFromHex("#FF162036") : ColorFromHex("#FFFFFF"), animate);
        SetBrush(resources, "SettingsBorderBrush", p.Border, animate);
        SetBrush(resources, "SettingsTextBrush", p.TextPrimary, animate);
        SetBrush(resources, "SettingsSecondaryTextBrush", p.TextSecondary, animate);
        SetBrush(resources, "SettingsAccentBrush", p.Accent, animate);
        SetBrush(resources, "SettingsPrimaryBtnBgBrush", primaryBg, animate);
        SetBrush(resources, "SettingsAccentSoftBrush", p.AccentSoft, animate);
        SetBrush(resources, "SettingsHoverBrush", p.GridRowHover, animate);
        SetBrush(resources, "ThemeSubtleCardBrush", p.SubtleCard, animate);
        SetBrush(resources, "ThemeInputBrush", p.InputBg, animate);
        SetBrush(resources, "ThemeInputHoverBrush", p.InputHover, animate);
        SetBrush(resources, "ThemeInputFocusBrush", p.InputFocus, animate);
        SetBrush(resources, "ThemeTextPrimaryBrush", p.TextPrimary, animate);
        SetBrush(resources, "ThemeTextSecondaryBrush", p.TextSecondary, animate);
        SetBrush(resources, "ThemeTextMutedBrush", p.TextMuted, animate);
        SetBrush(resources, "ThemeBorderBrush", p.Border, animate);
        SetBrush(resources, "ThemeBorderHoverBrush", p.BorderHover, animate);
        SetBrush(resources, "ThemeGridBgBrush", p.GridBg, animate);
        SetBrush(resources, "ThemeGridHeaderBrush", p.GridHeader, animate);
        SetBrush(resources, "ThemeGridHeaderHoverBrush", p.GridHeaderHover, animate);
        SetBrush(resources, "ThemeGridRowBrush", p.GridRow, animate);
        SetBrush(resources, "ThemeGridAltRowBrush", p.RowAlternate, animate);
        SetBrush(resources, "ThemeGridRowHoverBrush", p.GridRowHover, animate);
        SetBrush(resources, "ThemeGridRowSelectedBrush", p.GridRowSelected, animate);
        SetBrush(resources, "ThemeGridLineBrush", p.GridLine, animate);
        SetBrush(resources, "ThemePopupBgBrush", p.PopupBg, animate);
        Color glassBg = Color.FromArgb(p.IsDark ? (byte)188 : (byte)186, p.PopupBg.R, p.PopupBg.G, p.PopupBg.B);
        SetBrush(resources, "ThemePopupGlassBgBrush", glassBg, animate);
        SetBrush(resources, "ThemeAccentBrush", p.Accent, animate);
        SetBrush(resources, "ThemeAccentHoverBrush", p.AccentHover, animate);
        SetBrush(resources, "ThemeAccentSoftBrush", p.AccentSoft, animate);
        SetBrush(resources, "ThemePrimaryBtnBgBrush", primaryBg, animate);
        SetBrush(resources, "ThemePrimaryBtnHoverBrush", primaryHover, animate);
        SetBrush(resources, "ThemePrimaryBtnPressedBrush", primaryPressed, animate);
        SetBrush(resources, "ThemePrimaryBtnBorderBrush", primaryBorder, animate);
        SetBrush(resources, "ThemePrimaryBtnFgBrush", primaryFg, animate);
        SetBrush(resources, "ThemeSecondaryBtnBgBrush", p.SecondaryBtnBg, animate);
        SetBrush(resources, "ThemeSecondaryBtnHoverBrush", p.SecondaryBtnHover, animate);
        SetBrush(resources, "ThemeSecondaryBtnPressedBrush", p.SecondaryBtnPressed, animate);
        SetBrush(resources, "ThemePillBgBrush", p.PillBg, animate);
        SetBrush(resources, "ThemePillBorderBrush", p.PillBorder, animate);

        if (HasLocalKey(resources, "GlassCardFillBrush"))
        {
            Color mid = Blend(p.GlassFillTop, p.GlassFillBottom, 0.55);
            var fillBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            fillBrush.GradientStops.Add(new GradientStop(p.GlassFillTop, 0.0));
            fillBrush.GradientStops.Add(new GradientStop(mid, 0.55));
            fillBrush.GradientStops.Add(new GradientStop(p.GlassFillBottom, 1.0));
            resources["GlassCardFillBrush"] = fillBrush;
        }

        if (HasLocalKey(resources, "GlassCardBorderBrush"))
        {
            var borderBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            borderBrush.GradientStops.Add(new GradientStop(p.GlassBorder, 0.0));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(p.GlassBorder.A * 0.65), p.GlassBorder.R, p.GlassBorder.G, p.GlassBorder.B), 0.5));
            borderBrush.GradientStops.Add(new GradientStop(p.Border, 1.0));
            resources["GlassCardBorderBrush"] = borderBrush;
        }
    }

    private static bool HasLocalKey(ResourceDictionary resources, string key)
    {
        foreach (object localKey in resources.Keys)
        {
            if (Equals(localKey, key))
            {
                return true;
            }
        }

        return false;
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color, bool animate = false)
    {
        // Only update keys owned directly by this dictionary so replacing a key in
        // MergedDictionaries (ControlStyles.xaml) invalidates every DynamicResource
        // across all open windows without shadowing it in a parent dictionary.
        if (!HasLocalKey(resources, key))
        {
            return;
        }

        if (resources[key] is SolidColorBrush existing && existing.Color == color && !animate)
        {
            return;
        }

        // Replace with a fresh mutable SolidColorBrush so WPF immediately notifies all
        // DynamicResource bindings, ControlTemplates, Effects, and DataGrids.
        resources[key] = new SolidColorBrush(color);
    }

    public static Color ColorFromHex(string? hex, Color? fallback = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
            {
                string trimmed = hex.Trim();
                if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
                if (ColorConverter.ConvertFromString(trimmed) is Color c) return c;
            }
        }
        catch
        {
            // Fall back to default
        }

        return fallback ?? Colors.DodgerBlue;
    }

    public static bool IsColorDark(Color c)
    {
        double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        return luminance < 0.5;
    }

    private static Color Blend(Color a, Color b, double amountB)
    {
        amountB = Math.Clamp(amountB, 0, 1);
        byte r = (byte)Math.Round(a.R * (1 - amountB) + b.R * amountB);
        byte g = (byte)Math.Round(a.G * (1 - amountB) + b.G * amountB);
        byte bl = (byte)Math.Round(a.B * (1 - amountB) + b.B * amountB);
        return Color.FromArgb(a.A, r, g, bl);
    }
}
