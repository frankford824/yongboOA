namespace YongboOA.Core.Models;

public readonly record struct RgbColor(byte R, byte G, byte B);
public readonly record struct ArgbColor(byte A, byte R, byte G, byte B);

public enum AccentTheme
{
    Red,
    Blue,
    Ink
}

public enum AppSkin
{
    Light,
    Dark,
    Paper,
    EInk,
    Night,
    Ink
}

public enum AppFont
{
    Hei,
    Song,
    Kai,
    Yuan
}

/// <summary>渲染与硬件/软件加速模式：自动（按设备与刷新率自适应）、硬件加速（GPU 材质+高刷动画）、软件省电（纯平面零重绘开销）。</summary>
public enum RenderPerformanceMode
{
    Auto,
    Hardware,
    Software
}

public enum SettingsTab
{
    Appearance,
    Workspace,
    Shortcuts,
    About
}

public sealed record ThemePalette(
    bool IsDark,
    RgbColor Bg,
    RgbColor Feed,
    RgbColor Main,
    RgbColor Card,
    RgbColor Fg,
    RgbColor Sub,
    RgbColor Muted,
    ArgbColor Line,
    ArgbColor LineStrong,
    RgbColor Accent,
    RgbColor AccentDeep,
    RgbColor AccentHot,
    RgbColor AccentFg,
    ArgbColor AccentSoft,
    ArgbColor AccentLine,
    RgbColor Gold,
    ArgbColor GoldBg,
    ArgbColor GoldLine,
    RgbColor Good,
    ArgbColor GoodBg,
    RgbColor Bad,
    ArgbColor BadBg,
    RgbColor ArtboardBg,
    ArgbColor ArtboardGrid);

public static class ThemeExtensions
{
    public static string Label(this AccentTheme a) => a switch
    {
        AccentTheme.Red => "绯红",
        AccentTheme.Blue => "钴蓝",
        AccentTheme.Ink => "墨色",
        _ => "绯红"
    };

    public static RgbColor SwatchRgb(this AccentTheme a) => a switch
    {
        AccentTheme.Red => new(219, 41, 56),
        AccentTheme.Blue => new(29, 91, 214),
        AccentTheme.Ink => new(42, 41, 40),
        _ => new(219, 41, 56)
    };

    public static string Label(this AppSkin s) => s switch
    {
        AppSkin.Light => "浅色",
        AppSkin.Dark => "深色",
        AppSkin.Paper => "宣纸",
        AppSkin.EInk => "水墨",
        AppSkin.Night => "夜读",
        AppSkin.Ink => "墨黑",
        _ => "浅色"
    };

    public static RgbColor SwatchRgb(this AppSkin s) => s switch
    {
        AppSkin.Light => new(244, 243, 241),
        AppSkin.Dark => new(27, 27, 30),
        AppSkin.Paper => new(231, 220, 200),
        AppSkin.EInk => new(228, 227, 223),
        AppSkin.Night => new(23, 26, 33),
        AppSkin.Ink => new(7, 7, 8),
        _ => new(244, 243, 241)
    };

    public static bool IsDark(this AppSkin s) => s is AppSkin.Dark or AppSkin.Night or AppSkin.Ink;

    public static bool IsPaperStyle(this AppSkin s) => s is AppSkin.Paper or AppSkin.EInk;

    public static string Label(this AppFont f) => f switch
    {
        AppFont.Hei => "黑体",
        AppFont.Song => "宋体",
        AppFont.Kai => "楷体",
        AppFont.Yuan => "圆体",
        _ => "黑体"
    };

    public static IReadOnlyList<string> FontCandidates(this AppFont f) => f switch
    {
        AppFont.Hei => ["Microsoft YaHei UI", "Segoe UI Variable", "Microsoft YaHei", "Noto Sans SC", "SimHei"],
        AppFont.Song => ["Noto Serif SC", "Source Han Serif SC", "Source Han Serif CN", "STZhongsong", "SimSun", "NSimSun"],
        AppFont.Kai => ["LXGW WenKai Screen", "LXGW WenKai", "KaiTi", "STKaiti", "FangSong"],
        AppFont.Yuan => ["Resource Han Rounded SC", "YouYuan", "DengXian", "Microsoft YaHei UI"],
        _ => ["Microsoft YaHei UI", "Segoe UI"]
    };

    public static string FallbackFontName(this AppFont f) => f switch
    {
        AppFont.Hei => "Microsoft YaHei UI",
        AppFont.Song => "SimSun",
        AppFont.Kai => "KaiTi",
        AppFont.Yuan => "DengXian",
        _ => "Microsoft YaHei UI"
    };

    public static string ResolveFontFamilyName(this AppFont f, IReadOnlySet<string>? installedFonts)
    {
        if (installedFonts is { Count: > 0 })
        {
            foreach (var candidate in f.FontCandidates())
            {
                if (installedFonts.Contains(candidate))
                    return candidate;
            }
        }
        return f.FallbackFontName();
    }

    /// <summary>精确还原原型中 6 种皮肤 × 3 种点睛色的完整色板。</summary>
    public static ThemePalette BuildPalette(AppSkin skin, AccentTheme accent)
    {
        var dark = skin.IsDark();

        var (bg, feed, main, card, fg, sub, muted, line, lineStrong) = skin switch
        {
            AppSkin.Dark => (
                new RgbColor(20, 20, 22), new RgbColor(25, 25, 28), new RgbColor(30, 30, 34), new RgbColor(38, 38, 43),
                new RgbColor(241, 240, 238), new RgbColor(183, 180, 174), new RgbColor(142, 139, 134),
                new ArgbColor(20, 255, 255, 255), new ArgbColor(36, 255, 255, 255)),
            AppSkin.Night => (
                new RgbColor(18, 20, 26), new RgbColor(23, 26, 33), new RgbColor(28, 32, 40), new RgbColor(36, 41, 52),
                new RgbColor(230, 232, 238), new RgbColor(174, 180, 194), new RgbColor(132, 139, 156),
                new ArgbColor(36, 150, 160, 180), new ArgbColor(62, 150, 160, 180)),
            AppSkin.Ink => (
                new RgbColor(7, 7, 8), new RgbColor(12, 12, 14), new RgbColor(0, 0, 0), new RgbColor(18, 18, 20),
                new RgbColor(228, 228, 230), new RgbColor(166, 166, 172), new RgbColor(122, 122, 130),
                new ArgbColor(21, 255, 255, 255), new ArgbColor(42, 255, 255, 255)),
            AppSkin.Paper => (
                new RgbColor(231, 224, 210), new RgbColor(241, 233, 219), new RgbColor(246, 240, 228), new RgbColor(251, 246, 238),
                new RgbColor(44, 38, 31), new RgbColor(110, 98, 86), new RgbColor(154, 140, 124),
                new ArgbColor(31, 92, 68, 42), new ArgbColor(56, 92, 68, 42)),
            AppSkin.EInk => (
                new RgbColor(230, 229, 225), new RgbColor(240, 239, 236), new RgbColor(246, 245, 242), new RgbColor(252, 252, 250),
                new RgbColor(22, 22, 22), new RgbColor(85, 85, 85), new RgbColor(136, 136, 136),
                new ArgbColor(26, 30, 30, 30), new ArgbColor(46, 30, 30, 30)),
            _ => (
                new RgbColor(243, 242, 241), new RgbColor(247, 246, 245), new RgbColor(251, 250, 249), new RgbColor(255, 255, 255),
                new RgbColor(28, 27, 26), new RgbColor(94, 90, 86), new RgbColor(138, 132, 124),
                new ArgbColor(21, 40, 32, 28), new ArgbColor(36, 40, 32, 28))
        };

        var (acc, accDeep, accHot, accFgLight, accSoft, accLine) = accent switch
        {
            AccentTheme.Blue => (
                new RgbColor(29, 91, 214), new RgbColor(20, 62, 154), new RgbColor(59, 116, 230), new RgbColor(26, 78, 190),
                new ArgbColor(dark ? (byte)42 : (byte)26, 29, 91, 214), new ArgbColor(76, 29, 91, 214)),
            AccentTheme.Ink => (
                new RgbColor(42, 41, 40), new RgbColor(20, 19, 18), new RgbColor(58, 56, 54), new RgbColor(42, 41, 40),
                new ArgbColor(dark ? (byte)54 : (byte)22, dark ? (byte)220 : (byte)28, dark ? (byte)216 : (byte)27, dark ? (byte)212 : (byte)26),
                new ArgbColor(dark ? (byte)80 : (byte)56, dark ? (byte)200 : (byte)28, dark ? (byte)196 : (byte)27, dark ? (byte)192 : (byte)26)),
            _ => (
                new RgbColor(219, 41, 56), new RgbColor(158, 15, 31), new RgbColor(224, 52, 67), new RgbColor(180, 35, 50),
                new ArgbColor(dark ? (byte)44 : (byte)26, 219, 41, 56), new ArgbColor(78, 219, 41, 56))
        };

        var accFg = dark
            ? accent switch
            {
                AccentTheme.Blue => new RgbColor(147, 184, 255),
                AccentTheme.Ink => new RgbColor(224, 222, 218),
                _ => new RgbColor(255, 179, 184)
            }
            : accFgLight;

        var gold = dark ? new RgbColor(228, 201, 138) : new RgbColor(154, 120, 64);
        var goldBg = dark ? new ArgbColor(36, 214, 174, 96) : new ArgbColor(46, 214, 174, 96);
        var goldLine = dark ? new ArgbColor(102, 228, 201, 138) : new ArgbColor(115, 167, 132, 70);

        var good = dark ? new RgbColor(125, 220, 158) : new RgbColor(30, 138, 69);
        var goodBg = dark ? new ArgbColor(42, 36, 184, 89) : new ArgbColor(32, 36, 184, 89);

        var bad = dark ? new RgbColor(255, 142, 152) : new RgbColor(196, 35, 50);
        var badBg = dark ? new ArgbColor(42, 224, 52, 67) : new ArgbColor(26, 219, 41, 56);

        var artBg = dark ? new RgbColor(23, 23, 26) : new RgbColor(231, 225, 214);
        var artGrid = dark ? new ArgbColor(14, 255, 255, 255) : new ArgbColor(16, 90, 70, 50);

        return new ThemePalette(
            dark, bg, feed, main, card, fg, sub, muted, line, lineStrong,
            acc, accDeep, accHot, accFg, accSoft, accLine,
            gold, goldBg, goldLine, good, goodBg, bad, badBg, artBg, artGrid);
    }
}
