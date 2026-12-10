using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;
using YongboOA.App.Platform;
using YongboOA.Core.Models;

namespace YongboOA.App.Controls;

/// <summary>永箔工作台统一视觉工厂：颜色画刷、矢量品牌徽标、状态胶囊、卡片、按钮与走势图。</summary>
public static class UiHelpers
{
    public static Color ToColor(RgbColor c, byte a = 255) => Color.FromArgb(a, c.R, c.G, c.B);
    public static Color ToColor(ArgbColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);
    public static SolidColorBrush Brush(Color c) => new(c);
    public static SolidColorBrush Brush(RgbColor c, byte a = 255) => new(ToColor(c, a));
    public static SolidColorBrush Brush(ArgbColor c) => new(ToColor(c));
    public static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

    public static LinearGradientBrush AccentGradient(ThemePalette p) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = ToColor(p.AccentHot), Offset = 0 },
            new GradientStop { Color = ToColor(p.AccentDeep), Offset = 1 }
        }
    };

    public static LinearGradientBrush NavActiveGradient(ThemePalette p) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = ToColor(p.AccentHot), Offset = 0 },
            new GradientStop { Color = ToColor(p.Accent), Offset = 1 }
        }
    };

    public static LinearGradientBrush ProgressGradient(ThemePalette p) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0),
        GradientStops =
        {
            new GradientStop { Color = ToColor(p.Accent), Offset = 0 },
            new GradientStop { Color = ToColor(p.Gold), Offset = 1 }
        }
    };

    public static FontIcon Icon(string symbol, double size = 14, Brush? foreground = null)
    {
        var fi = new FontIcon
        {
            Glyph = IconGlyphs.FromSymbol(symbol),
            FontFamily = FontCatalog.IconFont,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (foreground != null) fi.Foreground = foreground;
        return fi;
    }

    /// <summary>1:1 矢量还原原型中的永箔品牌图标（#E23B48 → #9E0F1F 渐变底 + 白色几何 Y 字纹）。</summary>
    public static FrameworkElement BrandMark(double size = 22)
    {
        var scale = size / 64.0;
        var canvas = new Canvas { Width = 64, Height = 64 };

        var p1 = MakeVectorPath("M 8,17 L 21,17 L 32.3,30.3 C 33.8,32.2 33.4,33.7 31.5,35.3 L 25.8,40.1 Z");
        var p2 = MakeVectorPath("M 30.1,27.4 L 44.3,13.2 L 53.7,13.2 L 35.4,31.5 C 34.5,32.4 33.6,32.5 32.9,31.6 Z");
        var p3 = MakeVectorPath("M 26,40.8 C 31.1,37.5 35.2,35.6 38.5,32.2 L 50.2,20 L 57,20 L 37.4,40.6 L 37.4,52.8 L 26,52.8 Z");
        canvas.Children.Add(p1);
        canvas.Children.Add(p2);
        canvas.Children.Add(p3);

        var viewbox = new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas
        };

        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(4, Math.Round(size * 0.27))),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.12, 0.06),
                EndPoint = new Point(0.91, 0.94),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(255, 226, 59, 72), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(255, 158, 15, 31), Offset = 1 }
                }
            },
            Child = viewbox
        };
    }

    private static Microsoft.UI.Xaml.Shapes.Path MakeVectorPath(string pathData)
    {
        var geometry = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), pathData);
        return new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geometry,
            Fill = new SolidColorBrush(Colors.White)
        };
    }

    public static Border AvatarBadge(string initial, double size, ThemePalette p) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2),
        Background = AccentGradient(p),
        Child = new TextBlock
        {
            Text = initial,
            FontSize = Math.Max(10, size * 0.44),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    public static Border StatusPill(string text, ThemePalette p, double fontSize = 11)
    {
        var (bg, fg) = text switch
        {
            "待审核" or "上传中" or "待复核" or "待确认" or "试用" or "待离职" or "待关注" or "部分入库" => (Brush(p.GoldBg), Brush(p.Gold)),
            "已退回" or "失败" or "待审批" or "缺成本" or "未读" or "刷单" or "高优" or "已作废" => (Brush(p.BadBg), Brush(p.Bad)),
            "已完成" or "已付款" or "完成" or "已确认" or "已审核" or "已通过" or "已发放" or "已核实" or "已入库" or "在职" or "正式" or "正常" or "已恢复" => (Brush(p.GoodBg), Brush(p.Good)),
            "设计中" or "无计件" or "提示" => (Brush(p.AccentSoft), Brush(p.AccentFg)),
            "已取消" or "已关闭" or "草稿" or "已停用" or "已离职" or "已归档" => (Brush(22, 128, 128, 128), Brush(p.Muted)),
            _ when text.EndsWith('%') => (Brush(p.GoldBg), Brush(p.Gold)),
            _ => (Brush(26, 128, 128, 128), Brush(p.Sub))
        };

        return new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Background = bg,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                Foreground = fg
            }
        };
    }

    public static Border AnchorPill(string text, ThemePalette p, double fontSize = 10.5) => new()
    {
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 2.5, 8, 2.5),
        Background = Brush(p.GoldBg),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Foreground = Brush(p.Gold)
        }
    };

    public static Border TonePill(string text, RgbColor color, double fontSize = 10.5) => new()
    {
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(7, 1.5, 7, 1.5),
        Background = Brush(32, color.R, color.G, color.B),
        BorderBrush = Brush(72, color.R, color.G, color.B),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush(color)
        }
    };

    public static Border Card(UIElement child, ThemePalette p, Thickness? padding = null, double radius = 14) => new()
    {
        CornerRadius = new CornerRadius(radius),
        Padding = padding ?? new Thickness(16, 14, 16, 14),
        Background = Brush(p.Card),
        BorderBrush = Brush(p.Line),
        BorderThickness = new Thickness(1),
        Child = child
    };

    public static Border Keycap(string text, ThemePalette p) => new()
    {
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1.5, 6, 1.5),
        Background = Brush(20, 128, 128, 128),
        BorderBrush = Brush(p.Line),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = 10.5,
            Foreground = Brush(p.Muted)
        }
    };

    /// <summary>为按钮显式绑定柔和、无闪烁的 PointerOver / Pressed 视觉态，彻底屏蔽 WinUI 默认刺眼灰底跳变。</summary>
    public static Button ApplyButtonVisualStates(
        Button btn,
        Brush hoverBg,
        Brush pressedBg,
        Brush? hoverBorder = null,
        Brush? pressedBorder = null,
        Brush? hoverFg = null,
        Brush? pressedFg = null)
    {
        SetRes(btn.Resources, "ButtonBackgroundPointerOver", hoverBg);
        SetRes(btn.Resources, "ButtonBackgroundPressed", pressedBg);
        if (hoverBorder != null) SetRes(btn.Resources, "ButtonBorderBrushPointerOver", hoverBorder);
        if (pressedBorder != null) SetRes(btn.Resources, "ButtonBorderBrushPressed", pressedBorder);
        if (hoverFg != null) SetRes(btn.Resources, "ButtonForegroundPointerOver", hoverFg);
        if (pressedFg != null) SetRes(btn.Resources, "ButtonForegroundPressed", pressedFg);
        return btn;
    }

    /// <summary>生成极柔和的表面悬停色（仅微幅提亮/压暗 4~6%，杜绝闪烁跳变）。</summary>
    public static Color SoftLift(RgbColor baseColor, bool isDark, double ratio = 0.05)
    {
        byte target = isDark ? (byte)255 : (byte)0;
        byte Mix(byte c) => (byte)Math.Clamp(Math.Round(c + (target - c) * ratio), 0, 255);
        return Color.FromArgb(255, Mix(baseColor.R), Mix(baseColor.G), Mix(baseColor.B));
    }

    /// <summary>为自定义卡片/分页/导航按钮一键绑定无闪烁悬停与按压态。</summary>
    public static Button ApplySurfaceHover(
        Button btn,
        ThemePalette p,
        bool active,
        RgbColor? idleSurface = null,
        bool transparentWhenIdle = false,
        bool bordered = false)
    {
        if (active)
        {
            var actHover = Brush(Color.FromArgb(
                (byte)Math.Min(255, p.AccentSoft.A + 16),
                p.AccentSoft.R, p.AccentSoft.G, p.AccentSoft.B));
            var border = bordered ? Brush(p.Accent) : new SolidColorBrush(Colors.Transparent);
            return ApplyButtonVisualStates(btn, actHover, Brush(p.AccentSoft), border, border);
        }

        Brush hoverBg;
        Brush pressBg;
        if (transparentWhenIdle)
        {
            hoverBg = Brush(p.IsDark ? new ArgbColor(14, 255, 255, 255) : new ArgbColor(10, 0, 0, 0));
            pressBg = Brush(p.IsDark ? new ArgbColor(22, 255, 255, 255) : new ArgbColor(16, 0, 0, 0));
        }
        else
        {
            var baseCol = idleSurface ?? p.Card;
            hoverBg = Brush(SoftLift(baseCol, p.IsDark, 0.045));
            pressBg = Brush(SoftLift(baseCol, p.IsDark, 0.02));
        }

        var hoverBorder = bordered
            ? Brush(p.IsDark ? new ArgbColor(52, 255, 255, 255) : new ArgbColor(44, 0, 0, 0))
            : new SolidColorBrush(Colors.Transparent);
        var pressBorder = bordered ? Brush(p.Line) : new SolidColorBrush(Colors.Transparent);
        return ApplyButtonVisualStates(btn, hoverBg, pressBg, hoverBorder, pressBorder);
    }

    public static Button PrimaryButton(string text, ThemePalette p, double fontSize = 13, Action? onClick = null)
    {
        var white = new SolidColorBrush(Colors.White);
        var btn = new Button
        {
            Content = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeights.SemiBold, Foreground = white },
            Padding = new Thickness(13, 6, 13, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(8),
            Background = AccentGradient(p),
            BorderThickness = new Thickness(0)
        };
        ApplyButtonVisualStates(
            btn,
            hoverBg: Brush(p.AccentHot),
            pressedBg: Brush(p.AccentDeep),
            hoverBorder: new SolidColorBrush(Colors.Transparent),
            pressedBorder: new SolidColorBrush(Colors.Transparent),
            hoverFg: white,
            pressedFg: white);
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button QuietButton(string text, ThemePalette p, double fontSize = 13, bool active = false, Action? onClick = null)
    {
        var fg = active ? Brush(p.AccentFg) : Brush(p.Fg);
        var btn = new Button
        {
            Content = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                Foreground = fg
            },
            Padding = new Thickness(12, 6, 12, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(8),
            Background = active ? Brush(p.AccentSoft) : Brush(p.Card),
            BorderBrush = active ? Brush(p.AccentLine) : Brush(p.LineStrong),
            BorderThickness = new Thickness(1)
        };
        if (active)
        {
            var actHover = Brush(Color.FromArgb(
                (byte)Math.Min(255, p.AccentSoft.A + 18),
                p.AccentSoft.R, p.AccentSoft.G, p.AccentSoft.B));
            ApplyButtonVisualStates(btn, actHover, Brush(p.AccentSoft), Brush(p.Accent), Brush(p.AccentLine), fg, fg);
        }
        else
        {
            var hoverBg = Brush(SoftLift(p.Card, p.IsDark, 0.055));
            var pressedBg = Brush(SoftLift(p.Card, p.IsDark, 0.025));
            var hoverBorder = Brush(p.IsDark ? new ArgbColor(54, 255, 255, 255) : new ArgbColor(46, 0, 0, 0));
            ApplyButtonVisualStates(btn, hoverBg, pressedBg, hoverBorder, Brush(p.LineStrong), fg, fg);
        }
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button GhostButton(string text, ThemePalette p, double fontSize = 13, Action? onClick = null)
    {
        var fg = Brush(p.AccentFg);
        var btn = new Button
        {
            Content = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeights.SemiBold, Foreground = fg },
            Padding = new Thickness(10, 5, 10, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        var hoverBg = Brush(p.IsDark ? new ArgbColor(18, 255, 255, 255) : new ArgbColor(12, 0, 0, 0));
        var pressBg = Brush(p.IsDark ? new ArgbColor(28, 255, 255, 255) : new ArgbColor(20, 0, 0, 0));
        ApplyButtonVisualStates(btn, hoverBg, pressBg, new SolidColorBrush(Colors.Transparent), new SolidColorBrush(Colors.Transparent), fg, fg);
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button DangerButton(string text, ThemePalette p, double fontSize = 13, Action? onClick = null)
    {
        var fg = Brush(p.Bad);
        var btn = new Button
        {
            Content = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeights.SemiBold, Foreground = fg },
            Padding = new Thickness(11, 6, 11, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = Brush(p.BadBg),
            BorderThickness = new Thickness(1)
        };
        ApplyButtonVisualStates(btn, Brush(p.BadBg), Brush(46, p.Bad.R, p.Bad.G, p.Bad.B), Brush(p.Bad), Brush(p.Bad), fg, fg);
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Border HairlineVertical(ThemePalette p, double height = 16) => new()
    {
        Width = 1,
        Height = height,
        Background = Brush(p.LineStrong),
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Border HairlineHorizontal(ThemePalette p) => new()
    {
        Height = 1,
        Background = Brush(p.Line),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    /// <summary>生成实底圆角 FlyoutPresenterStyle，杜绝深色皮肤下浮窗背景过透导致的文字重影。</summary>
    public static Style BuildFlyoutPresenterStyle(ThemePalette p, double padding = 12)
    {
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brush(p.Card)));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brush(p.LineStrong)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(12)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(padding)));
        return style;
    }

    private static ThemePalette? _activePalette;

    /// <summary>生成用于 ContentDialog 主按钮的品牌点睛色样式（基于 AccentButtonStyle，杜绝悬停闪灰）。</summary>
    public static Style BuildDialogPrimaryButtonStyle(ThemePalette p, bool danger = false)
    {
        var baseStyle = Application.Current?.Resources.TryGetValue("AccentButtonStyle", out var obj) == true
            ? obj as Style
            : null;
        var style = baseStyle != null ? new Style(typeof(Button)) { BasedOn = baseStyle } : new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, danger ? Brush(p.Bad) : AccentGradient(p)));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Colors.White)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        return style;
    }

    /// <summary>
    /// 将当前主题与柔和交互态同步到 WinUI 3 系统原生控件（Button / TextBox / ComboBox / CheckBox / ContentDialog）：
    /// 1) 消除深色模式下 TextBox / ComboBox 底部刺眼白线（TextControlElevationBorderBrush / ControlElevationBorderBrush）；
    /// 2) 统一柔和的按钮悬停与按压色，消除鼠标移入移出时的生硬灰底闪烁。
    /// </summary>
    public static void ApplyAccentResources(ResourceDictionary resources, ThemePalette p)
    {
        _activePalette = p;
        ApplyThemeResourcesCore(resources, p);

        // 同时写入 Dark / Light ThemeDictionary，确保优先级高于 XamlControlsResources 默认系统主题画刷
        var themeKey = p.IsDark ? "Dark" : "Light";
        if (resources.ThemeDictionaries.TryGetValue(themeKey, out var existing) && existing is ResourceDictionary td)
        {
            ApplyThemeResourcesCore(td, p);
        }
        else
        {
            var dict = new ResourceDictionary();
            ApplyThemeResourcesCore(dict, p);
            resources.ThemeDictionaries[themeKey] = dict;
        }
    }

    private static void SetRes(ResourceDictionary d, string key, object val)
    {
        if (d.ContainsKey(key)) d.Remove(key);
        d[key] = val;
    }

    private static void ApplyThemeResourcesCore(ResourceDictionary resources, ThemePalette p)
    {
        var accent = ToColor(p.Accent);
        var accentHot = ToColor(p.AccentHot);
        var accentDeep = ToColor(p.AccentDeep);

        SetRes(resources, "SystemAccentColor", accent);
        SetRes(resources, "SystemAccentColorLight1", accentHot);
        SetRes(resources, "SystemAccentColorLight2", accentHot);
        SetRes(resources, "SystemAccentColorLight3", accentHot);
        SetRes(resources, "SystemAccentColorDark1", accentDeep);
        SetRes(resources, "SystemAccentColorDark2", accentDeep);

        var accentBrush = Brush(accent);
        var hotBrush = Brush(accentHot);
        var deepBrush = Brush(accentDeep);
        var lineBrush = Brush(p.Line);
        var lineStrongBrush = Brush(p.LineStrong);
        var hoverBorderBrush = Brush(p.IsDark ? new ArgbColor(54, 255, 255, 255) : new ArgbColor(46, 0, 0, 0));
        var inputBg = Brush(p.Feed);
        var inputHoverBg = Brush(SoftLift(p.Feed, p.IsDark, 0.04));
        var inputFocusBg = Brush(p.Card);
        var btnBg = Brush(p.Card);
        var btnHoverBg = Brush(SoftLift(p.Card, p.IsDark, 0.055));
        var btnPressBg = Brush(SoftLift(p.Card, p.IsDark, 0.025));
        var fgBrush = Brush(p.Fg);

        SetRes(resources, "AccentFillColorDefaultBrush", accentBrush);
        SetRes(resources, "AccentFillColorSecondaryBrush", hotBrush);
        SetRes(resources, "AccentFillColorTertiaryBrush", deepBrush);

        // 1. 彻底消除 TextBox / PasswordBox / ComboBox 底部 1px 刺眼白线（ElevationBorder & StrongStroke）
        SetRes(resources, "TextControlElevationBorderBrush", lineStrongBrush);
        SetRes(resources, "TextControlElevationBorderFocusedBrush", accentBrush);
        SetRes(resources, "ControlElevationBorderBrush", lineBrush);
        SetRes(resources, "ControlStrokeColorDefaultBrush", lineBrush);
        SetRes(resources, "ControlStrokeColorSecondaryBrush", lineBrush);
        SetRes(resources, "ControlStrongStrokeColorDefaultBrush", lineStrongBrush);
        SetRes(resources, "TextControlBorderBrush", lineStrongBrush);
        SetRes(resources, "TextControlBorderBrushPointerOver", hoverBorderBrush);
        SetRes(resources, "TextControlBorderBrushFocused", accentBrush);
        SetRes(resources, "TextControlBackground", inputBg);
        SetRes(resources, "TextControlBackgroundPointerOver", inputHoverBg);
        SetRes(resources, "TextControlBackgroundFocused", inputFocusBg);

        // 1.5 AccentButton（含 ContentDialog 主按钮）柔和点睛色悬停/按压态
        var whiteBrush = new SolidColorBrush(Colors.White);
        var transparentBrush = new SolidColorBrush(Colors.Transparent);
        SetRes(resources, "AccentButtonBackground", AccentGradient(p));
        SetRes(resources, "AccentButtonBackgroundPointerOver", hotBrush);
        SetRes(resources, "AccentButtonBackgroundPressed", deepBrush);
        SetRes(resources, "AccentButtonBorderBrush", transparentBrush);
        SetRes(resources, "AccentButtonBorderBrushPointerOver", transparentBrush);
        SetRes(resources, "AccentButtonBorderBrushPressed", transparentBrush);
        SetRes(resources, "AccentButtonForeground", whiteBrush);
        SetRes(resources, "AccentButtonForegroundPointerOver", whiteBrush);
        SetRes(resources, "AccentButtonForegroundPressed", whiteBrush);

        // 2. ComboBox 统一样式（无白线、无跳变灰底）
        SetRes(resources, "ComboBoxBackground", inputBg);
        SetRes(resources, "ComboBoxBackgroundPointerOver", inputHoverBg);
        SetRes(resources, "ComboBoxBackgroundPressed", inputBg);
        SetRes(resources, "ComboBoxBorderBrush", lineStrongBrush);
        SetRes(resources, "ComboBoxBorderBrushPointerOver", hoverBorderBrush);
        SetRes(resources, "ComboBoxBorderBrushPressed", accentBrush);
        SetRes(resources, "ComboBoxItemPillFillBrush", accentBrush);

        // 3. 全局按钮柔和悬停态（避免 WinUI 默认亮灰底与自定义暗面剧烈反差导致闪烁）
        SetRes(resources, "ButtonBackground", btnBg);
        SetRes(resources, "ButtonBackgroundPointerOver", btnHoverBg);
        SetRes(resources, "ButtonBackgroundPressed", btnPressBg);
        SetRes(resources, "ButtonBorderBrush", lineStrongBrush);
        SetRes(resources, "ButtonBorderBrushPointerOver", hoverBorderBrush);
        SetRes(resources, "ButtonBorderBrushPressed", lineStrongBrush);
        SetRes(resources, "ButtonForeground", fgBrush);
        SetRes(resources, "ButtonForegroundPointerOver", fgBrush);
        SetRes(resources, "ButtonForegroundPressed", fgBrush);

        // 4. 系统交互控件点睛色
        SetRes(resources, "SliderTrackValueFill", accentBrush);
        SetRes(resources, "SliderTrackValueFillPointerOver", hotBrush);
        SetRes(resources, "SliderTrackValueFillPressed", deepBrush);
        SetRes(resources, "SliderThumbBackground", accentBrush);
        SetRes(resources, "SliderThumbBackgroundPointerOver", hotBrush);
        SetRes(resources, "SliderThumbBackgroundPressed", deepBrush);
        SetRes(resources, "ToggleSwitchFillOn", accentBrush);
        SetRes(resources, "ToggleSwitchFillOnPointerOver", hotBrush);
        SetRes(resources, "ToggleSwitchFillOnPressed", deepBrush);
        SetRes(resources, "CheckBoxCheckBackgroundFillChecked", accentBrush);
        SetRes(resources, "CheckBoxCheckBackgroundFillCheckedPointerOver", hotBrush);
        SetRes(resources, "CheckBoxCheckBackgroundFillCheckedPressed", deepBrush);
        SetRes(resources, "CheckBoxCheckBackgroundStrokeChecked", accentBrush);
        SetRes(resources, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", hotBrush);
        SetRes(resources, "CheckBoxCheckBackgroundStrokeCheckedPressed", deepBrush);
        SetRes(resources, "CalendarDatePickerBorderBrushFocused", accentBrush);
        SetRes(resources, "CalendarViewSelectedBorderBrush", accentBrush);
        SetRes(resources, "CalendarViewTodayBackground", accentBrush);
    }

    private static readonly SemaphoreSlim _dialogGate = new(1, 1);

    public static async Task<ContentDialogResult> ShowDialogSafeAsync(ContentDialog dialog)
    {
        if (dialog.XamlRoot == null) return ContentDialogResult.None;
        if (!await _dialogGate.WaitAsync(0)) return ContentDialogResult.None;
        try
        {
            // 自动为全应用所有 ContentDialog 注入统一主题、无白线输入框与无闪烁按钮悬停态
            if (_activePalette is { } p)
            {
                dialog.RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;
                if (dialog.Background == null) dialog.Background = Brush(p.Card);
                if (dialog.BorderBrush == null) dialog.BorderBrush = Brush(p.LineStrong);
                dialog.CornerRadius = new CornerRadius(14);
                ApplyAccentResources(dialog.Resources, p);
            }
            return await dialog.ShowAsync();
        }
        catch (Exception ex) { CrashLogger.Log("UiHelpers.ShowDialogSafe", ex); return ContentDialogResult.None; }
        finally { _dialogGate.Release(); }
    }

    /// <summary>统一在线模块状态横幅（加载中 / 403 受限 / 空态 / 错误含 TraceId）。</summary>
    public static FrameworkElement? ModuleBannerCard(
        ModuleStatusBanner? banner,
        ThemePalette p,
        double fontSize = 12.5,
        Action? onRetry = null,
        Action? onSwitchAuth = null)
    {
        if (banner == null || banner.State == ModuleAccessState.Ready) return null;

        var (icon, tint) = banner.State switch
        {
            ModuleAccessState.Loading => ("refresh", p.Accent),
            ModuleAccessState.Restricted => ("lock", p.Gold),
            ModuleAccessState.Error => ("warn", p.Bad),
            _ => ("info", p.Sub)
        };

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(Icon(icon, 16, Brush(tint)));

        var textCol = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        textCol.Children.Add(new TextBlock
        {
            Text = banner.Title,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(banner.Detail))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = banner.Detail,
                FontSize = Math.Max(11, fontSize - 1),
                Foreground = Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (!string.IsNullOrWhiteSpace(banner.TraceId))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = $"Trace ID: {banner.TraceId}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = 10.5,
                Foreground = Brush(p.Muted),
                IsTextSelectionEnabled = true
            });
        }
        Grid.SetColumn(textCol, 1);
        row.Children.Add(textCol);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (banner.State == ModuleAccessState.Restricted && onSwitchAuth != null)
            actions.Children.Add(QuietButton("切换账号/入口", p, 12, false, onSwitchAuth));
        if (banner.State is ModuleAccessState.Error or ModuleAccessState.Empty && onRetry != null)
            actions.Children.Add(QuietButton("重新拉取", p, 12, false, onRetry));
        if (actions.Children.Count > 0)
        {
            Grid.SetColumn(actions, 2);
            row.Children.Add(actions);
        }

        return Card(row, p, new Thickness(14, 11, 14, 11));
    }

    /// <summary>安全将已验证来源的远端字节流解码为 WinUI Image；失败时回退到自定义占位视图。</summary>
    public static FrameworkElement BuildRemoteImageOrFallback(byte[]? imageBytes, Func<FrameworkElement> fallbackFactory)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return fallbackFactory();

        var img = new Image { Stretch = Stretch.UniformToFill };
        _ = LoadBitmapBytesAsync(img, imageBytes);
        return img;
    }

    private static async Task LoadBitmapBytesAsync(Image img, byte[] bytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            img.Source = bmp;
        }
        catch
        {
            // 无效图片流时不崩溃
        }
    }

    // =========================================================================
    // 全局统一原生日期选择器（CalendarDatePicker）与年月 12 宫格选择器（MonthPicker）
    // =========================================================================

    /// <summary>创建统一深浅色风格与 YYYY-MM-DD 格式的 WinUI 3 原生日期选择器。</summary>
    public static CalendarDatePicker CreateDatePicker(
        string? initialDate,
        ThemePalette p,
        string? header = null,
        string placeholder = "选择日期",
        bool defaultToToday = false,
        Action<string>? onChanged = null)
    {
        var picker = new CalendarDatePicker
        {
            Header = header,
            PlaceholderText = placeholder,
            DateFormat = "{year.full}-{month.integer(2)}-{day.integer(2)}",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light
        };

        if (!string.IsNullOrWhiteSpace(initialDate) &&
            DateTimeOffset.TryParseExact(initialDate.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
        {
            picker.Date = parsed;
        }
        else if (defaultToToday)
        {
            picker.Date = DateTimeOffset.Now.Date;
        }

        if (onChanged != null)
        {
            picker.DateChanged += (_, args) =>
            {
                if (args.NewDate.HasValue)
                    onChanged(args.NewDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            };
        }

        return picker;
    }

    public static string ReadDateString(CalendarDatePicker picker, string fallback = "")
        => picker.Date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? fallback;

    /// <summary>
    /// 创建原生 12 宫格年月选择器（支持工具栏紧凑模式 + 左右快捷翻月，也支持带 Header 的表单模式）。
    /// 返回控件元素与当前选中月份读取委托（格式 YYYY-MM）。
    /// </summary>
    public static (FrameworkElement Element, Func<string> GetValue) CreateMonthPicker(
        string? initialMonth,
        ThemePalette p,
        double fontSize = 12.5,
        string? header = null,
        bool showStepArrows = true,
        Action<string>? onChanged = null)
    {
        var now = DateTime.Now;
        var selYear = now.Year;
        var selMonth = now.Month;

        if (!string.IsNullOrWhiteSpace(initialMonth))
        {
            var parts = initialMonth.Trim().Split('-');
            if (parts.Length >= 2 && int.TryParse(parts[0], out var y) && int.TryParse(parts[1], out var m) && y is >= 2000 and <= 2100 && m is >= 1 and <= 12)
            {
                selYear = y;
                selMonth = m;
            }
        }

        string FormatYm(int y, int m) => $"{y:D4}-{m:D2}";

        var labelText = new TextBlock
        {
            Text = $"{selYear}年{selMonth:D2}月",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        };

        var triggerContent = new Grid { ColumnSpacing = 8 };
        triggerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        triggerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        triggerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        triggerContent.Children.Add(Icon("clock", Math.Max(12, fontSize - 0.5), Brush(p.AccentFg)));
        Grid.SetColumn(labelText, 1);
        triggerContent.Children.Add(labelText);
        var chev = Icon("chevron.down", 10, Brush(p.Muted));
        Grid.SetColumn(chev, 2);
        triggerContent.Children.Add(chev);

        var mainBtn = new Button
        {
            Content = triggerContent,
            Padding = new Thickness(11, 6, 10, 6),
            MinHeight = 32,
            MinWidth = string.IsNullOrWhiteSpace(header) ? 132 : 0,
            HorizontalAlignment = string.IsNullOrWhiteSpace(header) ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Background = Brush(p.Card),
            BorderBrush = Brush(p.LineStrong),
            BorderThickness = new Thickness(1)
        };
        ApplySurfaceHover(mainBtn, p, false, p.Card, bordered: true);

        var flyout = new Flyout
        {
            FlyoutPresenterStyle = BuildFlyoutPresenterStyle(p, padding: 12),
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom,
            ShouldConstrainToRootBounds = true
        };

        void CommitSelection(int y, int m, bool closeFlyout)
        {
            selYear = Math.Clamp(y, 2000, 2100);
            selMonth = Math.Clamp(m, 1, 12);
            labelText.Text = $"{selYear}年{selMonth:D2}月";
            if (closeFlyout) flyout.Hide();
            onChanged?.Invoke(FormatYm(selYear, selMonth));
        }

        void BuildFlyoutBody(int displayYear)
        {
            var box = new StackPanel { Spacing = 10, Width = 248 };

            // 顶部年份切换条
            var yrBar = new Grid { ColumnSpacing = 6 };
            yrBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            yrBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            yrBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var prevYr = new Button
            {
                Content = Icon("chevron.left", 11, Brush(p.Fg)),
                Padding = new Thickness(8, 5, 8, 5),
                MinHeight = 0,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            ApplySurfaceHover(prevYr, p, false, transparentWhenIdle: true);
            prevYr.Click += (_, _) => BuildFlyoutBody(Math.Max(2000, displayYear - 1));
            yrBar.Children.Add(prevYr);

            var yrText = new TextBlock
            {
                Text = $"{displayYear} 年",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brush(p.Fg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(yrText, 1);
            yrBar.Children.Add(yrText);

            var nextYr = new Button
            {
                Content = Icon("chevron.right", 11, Brush(p.Fg)),
                Padding = new Thickness(8, 5, 8, 5),
                MinHeight = 0,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            ApplySurfaceHover(nextYr, p, false, transparentWhenIdle: true);
            nextYr.Click += (_, _) => BuildFlyoutBody(Math.Min(2100, displayYear + 1));
            Grid.SetColumn(nextYr, 2);
            yrBar.Children.Add(nextYr);
            box.Children.Add(yrBar);

            // 3 × 4 月份宫格
            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (var c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var r = 0; r < 3; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var m = 1; m <= 12; m++)
            {
                var capM = m;
                var isSelected = displayYear == selYear && m == selMonth;
                var isCurrentMonth = displayYear == now.Year && m == now.Month;

                var mBtn = new Button
                {
                    Content = new TextBlock
                    {
                        Text = $"{m}月",
                        FontSize = 12,
                        FontWeight = isSelected ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = isSelected ? new SolidColorBrush(Colors.White) : (isCurrentMonth ? Brush(p.AccentFg) : Brush(p.Fg))
                    },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(0, 7, 0, 7),
                    MinHeight = 0,
                    CornerRadius = new CornerRadius(7),
                    Background = isSelected ? AccentGradient(p) : (isCurrentMonth ? Brush(p.AccentSoft) : Brush(p.Feed)),
                    BorderBrush = isCurrentMonth && !isSelected ? Brush(p.AccentLine) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(1)
                };
                if (!isSelected) ApplySurfaceHover(mBtn, p, isCurrentMonth, p.Feed, bordered: isCurrentMonth);
                mBtn.Click += (_, _) => CommitSelection(displayYear, capM, closeFlyout: true);

                Grid.SetRow(mBtn, (m - 1) / 4);
                Grid.SetColumn(mBtn, (m - 1) % 4);
                grid.Children.Add(mBtn);
            }
            box.Children.Add(grid);

            // 底部快捷栏：本月
            box.Children.Add(HairlineHorizontal(p));
            var foot = new Grid();
            var curBtn = GhostButton($"回到本月（{now:yyyy-MM}）", p, 11.5, () => CommitSelection(now.Year, now.Month, closeFlyout: true));
            curBtn.HorizontalAlignment = HorizontalAlignment.Center;
            foot.Children.Add(curBtn);
            box.Children.Add(foot);

            flyout.Content = box;
        }

        flyout.Opening += (_, _) =>
        {
            try
            {
                if (mainBtn.XamlRoot != null)
                {
                    var pt = mainBtn.TransformToVisual(null).TransformPoint(new Point(0, 0));
                    var rootW = mainBtn.XamlRoot.Size.Width;
                    flyout.Placement = (rootW - pt.X) < 300
                        ? Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight
                        : Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft;
                }
            }
            catch { }
            BuildFlyoutBody(selYear);
        };
        flyout.Closed += (_, _) => flyout.Content = null;
        mainBtn.Flyout = flyout;

        FrameworkElement control;
        if (showStepArrows)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };

            var prevBtn = new Button
            {
                Content = Icon("chevron.left", 11, Brush(p.Sub)),
                Padding = new Thickness(8, 6, 8, 6),
                MinHeight = 32,
                CornerRadius = new CornerRadius(8),
                Background = Brush(p.Card),
                BorderBrush = Brush(p.LineStrong),
                BorderThickness = new Thickness(1)
            };
            ToolTipService.SetToolTip(prevBtn, "上个月");
            ApplySurfaceHover(prevBtn, p, false, p.Card, bordered: true);
            prevBtn.Click += (_, _) =>
            {
                var dt = new DateTime(selYear, selMonth, 1).AddMonths(-1);
                CommitSelection(dt.Year, dt.Month, closeFlyout: false);
            };

            var nextBtn = new Button
            {
                Content = Icon("chevron.right", 11, Brush(p.Sub)),
                Padding = new Thickness(8, 6, 8, 6),
                MinHeight = 32,
                CornerRadius = new CornerRadius(8),
                Background = Brush(p.Card),
                BorderBrush = Brush(p.LineStrong),
                BorderThickness = new Thickness(1)
            };
            ToolTipService.SetToolTip(nextBtn, "下个月");
            ApplySurfaceHover(nextBtn, p, false, p.Card, bordered: true);
            nextBtn.Click += (_, _) =>
            {
                var dt = new DateTime(selYear, selMonth, 1).AddMonths(1);
                CommitSelection(dt.Year, dt.Month, closeFlyout: false);
            };

            strip.Children.Add(prevBtn);
            strip.Children.Add(mainBtn);
            strip.Children.Add(nextBtn);
            control = strip;
        }
        else
        {
            control = mainBtn;
        }

        if (!string.IsNullOrWhiteSpace(header))
        {
            var wrap = new StackPanel { Spacing = 6 };
            wrap.Children.Add(new TextBlock { Text = header, FontSize = 13, Foreground = Brush(p.Fg) });
            wrap.Children.Add(control);
            return (wrap, () => FormatYm(selYear, selMonth));
        }

        return (control, () => FormatYm(selYear, selMonth));
    }
}
