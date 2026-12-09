using Microsoft.UI;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 一体化建筑画报风登录页：
/// 左侧为纯几何箔艺视觉画幅（零宣传废话、零服务器探测），右侧为精工一体化交互表单
/// （内嵌明文密码切换、DPAPI 自动登录、按需展开的轻量连接设置），完整联动全皮肤/点睛色/字体缩放。
/// </summary>
public sealed class AuthLandingView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ScrollViewer _scroller = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly Grid _canvasHost = new();

    private TextBox? _urlBox;
    private TextBox? _userBox;
    private PasswordBox? _passBox;
    private Border? _userShell;
    private Border? _passShell;
    private Button? _revealBtn;
    private FontIcon? _revealIcon;
    private CheckBox? _autoLoginCheck;
    private Button? _loginBtn;
    private ProgressRing? _loginSpinner;
    private TextBlock? _loginBtnText;
    private FontIcon? _loginArrow;
    private Border? _errorHost;
    private TextBlock? _errorText;
    private Border? _advancedPanel;
    private TextBlock? _advancedToggleLabel;
    private FontIcon? _advancedToggleChevron;
    private Button? _oaModeBtn;
    private Button? _mainModeBtn;
    private TextBlock? _modeHint;

    private ApiAuthMode _selectedMode;
    private string _draftUrl;
    private string _draftUser;
    private string _draftPass = "";
    private bool _showPassword;
    private bool _autoLogin;
    private bool _advancedOpen;
    private bool _narrow;
    private bool _animatedOnce;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public AuthLandingView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        _selectedMode = _store.Settings.ApiAuthMode == ApiAuthMode.MainBearer
            ? ApiAuthMode.MainBearer
            : ApiAuthMode.UnifiedOaCookie;
        _draftUrl = string.IsNullOrWhiteSpace(_store.Settings.ApiBaseUrl)
            ? "https://oa.yongbo.cloud"
            : _store.Settings.ApiBaseUrl;
        _draftUser = _store.Settings.LastLoginUsername;
        _autoLogin = _store.Settings.AutoLoginEnabled;

        _scroller.Content = _canvasHost;
        Children.Add(_scroller);

        SizeChanged += (_, e) =>
        {
            var nextNarrow = e.NewSize.Width > 0 && e.NewSize.Width < 860;
            if (nextNarrow != _narrow)
            {
                _narrow = nextNarrow;
                Rebuild(animate: false);
            }
        };

        _store.PropertyChanged += OnStorePropertyChanged;
        _store.Settings.PropertyChanged += OnSettingsPropertyChanged;
        _store.MustChangePasswordRequested += OnMustChangePasswordRequested;
        Unloaded += (_, _) =>
        {
            _store.PropertyChanged -= OnStorePropertyChanged;
            _store.Settings.PropertyChanged -= OnSettingsPropertyChanged;
            _store.MustChangePasswordRequested -= OnMustChangePasswordRequested;
        };

        Rebuild(animate: true);
    }

    private void OnMustChangePasswordRequested(string username, string displayName)
    {
        UiDispatch.Run(_dq, "AuthLandingView.MustChangePassword", () => _ = ShowMustChangePasswordDialogAsync(username, displayName));
    }

    private async Task ShowMustChangePasswordDialogAsync(string username, string displayName)
    {
        if (XamlRoot == null) return;
        var p = _store.Settings.CurrentPalette;
        var newPassBox = new PasswordBox { Header = "新密码（至少 8 位）", PlaceholderText = "请输入您的新登录密码" };
        var confirmBox = new PasswordBox { Header = "确认新密码", PlaceholderText = "请再次输入新密码" };
        var errText = new TextBlock { FontSize = 12, Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = $"欢迎加入永箔，{displayName}（{username}）！\n您正在使用管理员发放的一次性初始密码，按安全规范须立即设置新密码后方可进入工作台。",
            FontSize = 12.5,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(newPassBox);
        body.Children.Add(confirmBox);
        body.Children.Add(errText);

        while (true)
        {
            var dlg = YongboDialog.Create(p, XamlRoot, "首次登录 · 修改初始密码", body, DialogSize.Compact, primaryText: "保存新密码并进入", closeText: "取消", icon: "lock");
            if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary)
                return;

            var np = newPassBox.Password ?? "";
            var cp = confirmBox.Password ?? "";
            if (np.Length < 8)
            {
                errText.Text = "新密码长度不能少于 8 位。";
                errText.Visibility = Visibility.Visible;
                continue;
            }
            if (!string.Equals(np, cp, StringComparison.Ordinal))
            {
                errText.Text = "两次输入的新密码不一致。";
                errText.Visibility = Visibility.Visible;
                continue;
            }

            var (ok, err) = await _store.ChangeInitialPasswordAndReloginAsync(np);
            if (ok)
            {
                if (_passBox != null) _passBox.Password = "";
                return;
            }

            errText.Text = err ?? "修改密码失败，请稍后重试。";
            errText.Visibility = Visibility.Visible;
        }
    }

    private void OnStorePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceStore.IsConnecting)
            or nameof(WorkspaceStore.IsAutoLoggingIn)
            or nameof(WorkspaceStore.LoginErrorMessage))
        {
            UiDispatch.Run(_dq, "AuthLandingView.SyncLiveState", SyncLiveState);
        }
    }

    private void OnSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.Accent) or nameof(AppSettings.Skin) or nameof(AppSettings.Font) or nameof(AppSettings.UiScalePercent))
        {
            UiDispatch.Run(_dq, "AuthLandingView.Rebuild", () => Rebuild(animate: false));
        }
        else if (e.PropertyName == nameof(AppSettings.AutoLoginEnabled))
        {
            UiDispatch.Run(_dq, "AuthLandingView.SyncAutoLogin", () =>
            {
                _autoLogin = _store.Settings.AutoLoginEnabled;
                if (_autoLoginCheck != null && _autoLoginCheck.IsChecked != _autoLogin)
                    _autoLoginCheck.IsChecked = _autoLogin;
            });
        }
    }

    private void Rebuild(bool animate)
    {
        var p = _store.Settings.CurrentPalette;
        var accent = UiHelpers.ToColor(p.Accent);
        var gold = UiHelpers.ToColor(p.Gold);
        var isDark = _store.Settings.Skin == AppSkin.Dark;

        Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = UiHelpers.ToColor(p.Main), Offset = 0 },
                new GradientStop { Color = UiHelpers.ToColor(p.Bg), Offset = 1 }
            }
        };

        if (_urlBox != null) _draftUrl = _urlBox.Text;
        if (_userBox != null) _draftUser = _userBox.Text;
        if (_passBox != null) _draftPass = _passBox.Password;

        _canvasHost.Children.Clear();
        _canvasHost.Padding = new Thickness(28, 24, 28, 28);
        _canvasHost.HorizontalAlignment = HorizontalAlignment.Stretch;
        _canvasHost.VerticalAlignment = VerticalAlignment.Stretch;

        // 外围环境氛围双色柔光（衬托中央悬浮双拼面板）
        var ambientLayer = new Grid { IsHitTestVisible = false };
        ambientLayer.Children.Add(new Border
        {
            Width = 640,
            Height = 460,
            CornerRadius = new CornerRadius(320),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-260, -140, 0, 0),
            Background = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)34 : (byte)22, accent.R, accent.G, accent.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 1 }
                }
            }
        });
        ambientLayer.Children.Add(new Border
        {
            Width = 540,
            Height = 400,
            CornerRadius = new CornerRadius(270),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(260, 160, 0, 0),
            Background = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)22 : (byte)16, gold.R, gold.G, gold.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(0, gold.R, gold.G, gold.B), Offset = 1 }
                }
            }
        });
        _canvasHost.Children.Add(ambientLayer);

        // 中央一体化双拼主面板
        var shell = BuildUnifiedShell(p, isDark);
        _canvasHost.Children.Add(shell);

        SyncLiveState();
        FontCatalog.ApplyToElementTree(this, _store.Settings.Font);

        if (animate || !_animatedOnce)
        {
            _animatedOnce = true;
            MotionHelper.AnimateEntrance(shell, offsetY: 20f, fromScale: 0.975f, durationMs: 300);
        }
    }

    private Border BuildUnifiedShell(ThemePalette p, bool isDark)
    {
        var split = new Grid();
        if (_narrow)
        {
            split.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            split.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var compactBanner = BuildCompactBrandBanner(p, isDark);
            var formPane = BuildFormPane(p, isDark);
            Grid.SetRow(compactBanner, 0);
            Grid.SetRow(formPane, 1);
            split.Children.Add(compactBanner);
            split.Children.Add(formPane);
        }
        else
        {
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(388) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(452) });

            var accent = UiHelpers.ToColor(p.Accent);
            var artPane = new Border
            {
                CornerRadius = new CornerRadius(19, 0, 0, 19),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    GradientStops =
                    {
                        new GradientStop
                        {
                            Color = isDark
                                ? Color.FromArgb(255, (byte)(18 + accent.R / 10), (byte)(15 + accent.G / 14), (byte)(18 + accent.B / 14))
                                : Color.FromArgb(255, (byte)Math.Min(255, 248 + accent.R / 40), (byte)Math.Min(255, 245 + accent.G / 45), (byte)Math.Min(255, 244 + accent.B / 45)),
                            Offset = 0
                        },
                        new GradientStop
                        {
                            Color = UiHelpers.ToColor(p.Feed),
                            Offset = 1
                        }
                    }
                },
                Child = BuildArtBrandPane(p, isDark)
            };
            var divider = new Border
            {
                Width = 1,
                Background = UiHelpers.Brush(p.Line),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            var formPane = BuildFormPane(p, isDark);

            Grid.SetColumn(artPane, 0);
            Grid.SetColumn(divider, 1);
            Grid.SetColumn(formPane, 2);
            split.Children.Add(artPane);
            split.Children.Add(divider);
            split.Children.Add(formPane);
        }

        var shellBorder = new Border
        {
            Width = _narrow ? 408 : 841,
            MinHeight = _narrow ? 0 : 504,
            CornerRadius = new CornerRadius(20),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.LineStrong),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = split
        };
        return shellBorder;
    }

    /// <summary>
    /// 左侧纯几何箔艺品牌画幅：以永箔印艺裁切线、半透明箔片切面与大号几何水印营造建筑画报质感，零多余废话。
    /// </summary>
    private Grid BuildArtBrandPane(ThemePalette p, bool isDark)
    {
        var accent = UiHelpers.ToColor(p.Accent);
        var gold = UiHelpers.ToColor(p.Gold);
        var fg = UiHelpers.ToColor(p.Fg);

        var root = new Grid();

        // 1. 几何箔片光影与制版参考线层（Canvas 原生矢量绘制，严格裁切在左侧画幅内）
        var artCanvas = new Canvas
        {
            Width = 388,
            Height = 504,
            IsHitTestVisible = false,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, 388, 504) }
        };

        // 柔和径向主光晕
        var orb1 = new Ellipse
        {
            Width = 320,
            Height = 320,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)64 : (byte)36, accent.R, accent.G, accent.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 1 }
                }
            }
        };
        Canvas.SetLeft(orb1, -70);
        Canvas.SetTop(orb1, 80);
        artCanvas.Children.Add(orb1);

        var orb2 = new Ellipse
        {
            Width = 260,
            Height = 260,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)42 : (byte)28, gold.R, gold.G, gold.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(0, gold.R, gold.G, gold.B), Offset = 1 }
                }
            }
        };
        Canvas.SetLeft(orb2, 165);
        Canvas.SetTop(orb2, -45);
        artCanvas.Children.Add(orb2);

        // 极细建筑坐标网格线（克制低透明度）
        var lineAlpha = isDark ? (byte)15 : (byte)16;
        var gridStroke = new SolidColorBrush(Color.FromArgb(lineAlpha, fg.R, fg.G, fg.B));
        foreach (var x in new[] { 34.0, 194.0, 354.0 })
        {
            artCanvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = 504, Stroke = gridStroke, StrokeThickness = 1 });
        }
        foreach (var y in new[] { 92.0, 252.0, 412.0 })
        {
            artCanvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = 388, Y2 = y, Stroke = gridStroke, StrokeThickness = 1 });
        }

        // 三层错落几何箔片（呼应“永箔”品牌材质与设计制版）
        var foilBorderStroke = new SolidColorBrush(Color.FromArgb(isDark ? (byte)42 : (byte)38, accent.R, accent.G, accent.B));
        var foil1 = new Border
        {
            Width = 176,
            Height = 224,
            CornerRadius = new CornerRadius(18),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)36 : (byte)26, accent.R, accent.G, accent.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)10 : (byte)8, gold.R, gold.G, gold.B), Offset = 1 }
                }
            },
            BorderBrush = foilBorderStroke,
            BorderThickness = new Thickness(1),
            RenderTransform = new RotateTransform { Angle = -11 }
        };
        Canvas.SetLeft(foil1, 148);
        Canvas.SetTop(foil1, 96);
        artCanvas.Children.Add(foil1);

        var foil2 = new Border
        {
            Width = 152,
            Height = 192,
            CornerRadius = new CornerRadius(16),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.1, 0),
                EndPoint = new Point(0.9, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)26 : (byte)22, fg.R, fg.G, fg.B), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)6 : (byte)6, fg.R, fg.G, fg.B), Offset = 1 }
                }
            },
            BorderBrush = new SolidColorBrush(Color.FromArgb(isDark ? (byte)30 : (byte)24, fg.R, fg.G, fg.B)),
            BorderThickness = new Thickness(1),
            RenderTransform = new RotateTransform { Angle = 7 }
        };
        Canvas.SetLeft(foil2, 186);
        Canvas.SetTop(foil2, 134);
        artCanvas.Children.Add(foil2);

        // 精细印艺十字准星（+ Registration Marks）
        AddCrosshair(artCanvas, 34, 92, Color.FromArgb(isDark ? (byte)65 : (byte)55, accent.R, accent.G, accent.B));
        AddCrosshair(artCanvas, 354, 92, Color.FromArgb(isDark ? (byte)45 : (byte)40, fg.R, fg.G, fg.B));
        AddCrosshair(artCanvas, 354, 412, Color.FromArgb(isDark ? (byte)55 : (byte)45, gold.R, gold.G, gold.B));

        // 居中大号暗纹 Y 箔标（作为空间雕塑感主体）
        var watermark = new Border
        {
            Opacity = isDark ? 0.14 : 0.12,
            RenderTransform = new RotateTransform { Angle = 7 },
            Child = UiHelpers.BrandMark(112)
        };
        Canvas.SetLeft(watermark, 206);
        Canvas.SetTop(watermark, 174);
        artCanvas.Children.Add(watermark);

        root.Children.Add(artCanvas);

        // 2. 前景极简画报排印层（顶部徽标铭牌 + 底部大字与印艺色标条）
        var overlay = new Grid { Padding = new Thickness(34, 32, 34, 32) };
        overlay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        overlay.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        overlay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 左上角铭牌
        var topBadge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, VerticalAlignment = VerticalAlignment.Center };
        topBadge.Children.Add(UiHelpers.BrandMark(34));
        var badgeMeta = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        badgeMeta.Children.Add(new TextBlock
        {
            Text = "YONGBO",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11),
            FontWeight = FontWeights.Bold,
            CharacterSpacing = 120,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        badgeMeta.Children.Add(new TextBlock
        {
            Text = "DESKTOP · OA",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(9.5),
            CharacterSpacing = 80,
            Foreground = UiHelpers.Brush(p.Muted)
        });
        topBadge.Children.Add(badgeMeta);
        overlay.Children.Add(topBadge);

        // 左下角画报式主标题 + 极简印艺色标
        var bottomBlock = new StackPanel { Spacing = 12 };
        var dateTag = new TextBlock
        {
            Text = DateTime.Now.ToString("yyyy · MM · dd"),
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11),
            CharacterSpacing = 90,
            Foreground = UiHelpers.Brush(p.AccentFg)
        };
        bottomBlock.Children.Add(dateTag);

        bottomBlock.Children.Add(new TextBlock
        {
            Text = "永箔工作台",
            FontSize = S(28),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            LineHeight = S(36)
        });

        bottomBlock.Children.Add(new TextBlock
        {
            Text = "DESIGN · SUPPLY · WORKSPACE",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(10),
            CharacterSpacing = 110,
            Foreground = UiHelpers.Brush(p.Muted)
        });

        // 印艺三段式箔带色标
        var swatchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        swatchRow.Children.Add(new Border { Width = 32, Height = 3.5, CornerRadius = new CornerRadius(2), Background = UiHelpers.Brush(p.Accent) });
        swatchRow.Children.Add(new Border { Width = 14, Height = 3.5, CornerRadius = new CornerRadius(2), Background = UiHelpers.Brush(p.Gold) });
        swatchRow.Children.Add(new Border { Width = 8, Height = 3.5, CornerRadius = new CornerRadius(2), Background = UiHelpers.Brush(p.LineStrong) });
        bottomBlock.Children.Add(swatchRow);

        Grid.SetRow(bottomBlock, 2);
        overlay.Children.Add(bottomBlock);
        root.Children.Add(overlay);

        return root;
    }

    private static void AddCrosshair(Canvas canvas, double cx, double cy, Color color)
    {
        var brush = new SolidColorBrush(color);
        canvas.Children.Add(new Line { X1 = cx - 5, Y1 = cy, X2 = cx + 5, Y2 = cy, Stroke = brush, StrokeThickness = 1 });
        canvas.Children.Add(new Line { X1 = cx, Y1 = cy - 5, X2 = cx, Y2 = cy + 5, Stroke = brush, StrokeThickness = 1 });
    }

    private Border BuildCompactBrandBanner(ThemePalette p, bool isDark)
    {
        var accent = UiHelpers.ToColor(p.Accent);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(UiHelpers.BrandMark(34));
        var col = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(new TextBlock { Text = "永箔工作台", FontSize = S(16.5), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        col.Children.Add(new TextBlock { Text = "YONGBO · WORKSPACE", FontFamily = FontCatalog.MonospaceFont, FontSize = S(9.5), CharacterSpacing = 90, Foreground = UiHelpers.Brush(p.Muted) });
        row.Children.Add(col);

        return new Border
        {
            Padding = new Thickness(28, 18, 28, 16),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(isDark ? (byte)36 : (byte)22, accent.R, accent.G, accent.B), Offset = 0 },
                    new GradientStop { Color = UiHelpers.ToColor(p.Feed), Offset = 1 }
                }
            },
            Child = row
        };
    }

    /// <summary>右侧精工表单区：一体化内嵌图标输入框 + 内置明文密码切换 + 自动登录 + 轻量按需连接设置。</summary>
    private Grid BuildFormPane(ThemePalette p, bool isDark)
    {
        var root = new Grid
        {
            Padding = new Thickness(_narrow ? 28 : 42, _narrow ? 26 : 38, _narrow ? 28 : 42, _narrow ? 26 : 34)
        };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var body = new StackPanel
        {
            Spacing = 18,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 精简问候标题
        var greeting = DateTime.Now.Hour switch
        {
            < 11 => "上午好",
            < 14 => "中午好",
            < 18 => "下午好",
            _ => "晚上好"
        };
        var head = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(new TextBlock
        {
            Text = $"{greeting}，请登录",
            FontSize = S(22),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        head.Children.Add(new TextBlock
        {
            Text = "使用永箔账号进入工作台",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Muted)
        });
        body.Children.Add(head);

        // 1. 一体化账号输入槽
        var userGroup = new StackPanel { Spacing = 7 };
        userGroup.Children.Add(new TextBlock
        {
            Text = "账号",
            FontSize = S(12),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Sub)
        });

        _userBox = new TextBox
        {
            PlaceholderText = "用户名或工号",
            Text = _draftUser,
            FontSize = S(13.5),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 8, 8, 8)
        };
        StripInputChrome(_userBox);
        AutomationProperties.SetName(_userBox, "账号");
        _userBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                _passBox?.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
        };

        var userInner = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 2, 6, 2) };
        userInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        userInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        userInner.Children.Add(new FontIcon
        {
            Glyph = "\uE77B",
            FontFamily = FontCatalog.IconFont,
            FontSize = S(14),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(_userBox, 1);
        userInner.Children.Add(_userBox);

        _userShell = CreateInputShell(p, isDark, userInner);
        _userBox.GotFocus += (_, _) => SetShellFocus(_userShell, true);
        _userBox.LostFocus += (_, _) => SetShellFocus(_userShell, false);
        userGroup.Children.Add(_userShell);
        body.Children.Add(userGroup);

        // 2. 一体化密码输入槽（内置明文/密文切换眼睛按钮）
        var passGroup = new StackPanel { Spacing = 7 };
        passGroup.Children.Add(new TextBlock
        {
            Text = "密码",
            FontSize = S(12),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Sub)
        });

        _passBox = new PasswordBox
        {
            PlaceholderText = "输入登录密码",
            Password = _draftPass,
            PasswordRevealMode = _showPassword ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden,
            FontSize = S(13.5),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 8, 4, 8)
        };
        StripInputChrome(_passBox);
        AutomationProperties.SetName(_passBox, "密码");
        _passBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                _ = SubmitAsync();
                e.Handled = true;
            }
        };

        _revealIcon = new FontIcon
        {
            Glyph = _showPassword ? "\uED1A" : "\uE7B3",
            FontFamily = FontCatalog.IconFont,
            FontSize = S(14.5),
            Foreground = UiHelpers.Brush(_showPassword ? p.AccentFg : p.Muted)
        };
        _revealBtn = new Button
        {
            Content = _revealIcon,
            Width = 34,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        UpdateRevealVisuals(p);
        _revealBtn.Click += (_, _) =>
        {
            _showPassword = !_showPassword;
            if (_passBox != null)
            {
                _passBox.PasswordRevealMode = _showPassword ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
                _passBox.Focus(FocusState.Programmatic);
            }
            UpdateRevealVisuals(_store.Settings.CurrentPalette);
        };

        var passInner = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 2, 5, 2) };
        passInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        passInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        passInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        passInner.Children.Add(new FontIcon
        {
            Glyph = "\uE72E",
            FontFamily = FontCatalog.IconFont,
            FontSize = S(14),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(_passBox, 1);
        passInner.Children.Add(_passBox);
        Grid.SetColumn(_revealBtn, 2);
        passInner.Children.Add(_revealBtn);

        _passShell = CreateInputShell(p, isDark, passInner);
        _passBox.GotFocus += (_, _) => SetShellFocus(_passShell, true);
        _passBox.LostFocus += (_, _) => SetShellFocus(_passShell, false);
        passGroup.Children.Add(_passShell);
        body.Children.Add(passGroup);

        // 3. 选项行：左侧「自动登录」，右侧极轻量「连接设置」开关
        var optRow = new Grid { Margin = new Thickness(0, -4, 0, 0) };
        optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _autoLoginCheck = new CheckBox
        {
            Content = new TextBlock
            {
                Text = "自动登录",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Sub)
            },
            IsChecked = _autoLogin,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(_autoLoginCheck, "自动登录");
        _autoLoginCheck.Checked += (_, _) => _autoLogin = true;
        _autoLoginCheck.Unchecked += (_, _) =>
        {
            _autoLogin = false;
            _store.DisableAutoLogin();
        };
        optRow.Children.Add(_autoLoginCheck);

        _advancedToggleLabel = new TextBlock
        {
            Text = "连接设置",
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        _advancedToggleChevron = new FontIcon
        {
            Glyph = _advancedOpen ? "\uE70E" : "\uE70D",
            FontFamily = FontCatalog.IconFont,
            FontSize = S(9.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        var advToggleBtn = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children = { _advancedToggleLabel, _advancedToggleChevron }
            },
            Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(advToggleBtn, "连接设置");
        advToggleBtn.Click += (_, _) =>
        {
            _advancedOpen = !_advancedOpen;
            if (_advancedPanel != null)
                _advancedPanel.Visibility = _advancedOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_advancedToggleChevron != null)
                _advancedToggleChevron.Glyph = _advancedOpen ? "\uE70E" : "\uE70D";
        };
        Grid.SetColumn(advToggleBtn, 1);
        optRow.Children.Add(advToggleBtn);
        body.Children.Add(optRow);

        // 按需展开的连接设置抽屉（默认完全隐藏，零视觉冗余）
        var advContent = new StackPanel { Spacing = 10 };
        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _oaModeBtn = UiHelpers.QuietButton("统一 OA", p, S(11.5), _selectedMode == ApiAuthMode.UnifiedOaCookie, () => SelectMode(ApiAuthMode.UnifiedOaCookie));
        _mainModeBtn = UiHelpers.QuietButton("主站直连", p, S(11.5), _selectedMode == ApiAuthMode.MainBearer, () => SelectMode(ApiAuthMode.MainBearer));
        modeRow.Children.Add(_oaModeBtn);
        modeRow.Children.Add(_mainModeBtn);
        advContent.Children.Add(modeRow);

        _urlBox = new TextBox
        {
            PlaceholderText = "https://oa.yongbo.cloud",
            Text = _draftUrl,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(12)
        };
        AutomationProperties.SetName(_urlBox, "服务端地址");
        advContent.Children.Add(_urlBox);

        _modeHint = new TextBlock { FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap };
        advContent.Children.Add(_modeHint);

        _advancedPanel = new Border
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 11, 12, 11),
            Visibility = _advancedOpen ? Visibility.Visible : Visibility.Collapsed,
            Child = advContent
        };
        body.Children.Add(_advancedPanel);

        // 4. 错误提示（按需出现）
        _errorText = new TextBlock
        {
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Bad),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        _errorHost = new Border
        {
            Background = UiHelpers.Brush(p.BadBg),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Visibility = Visibility.Collapsed,
            Child = _errorText
        };
        body.Children.Add(_errorHost);

        // 5. 品牌主登录按钮
        _loginSpinner = new ProgressRing
        {
            Width = 15,
            Height = 15,
            IsActive = false,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Colors.White)
        };
        _loginBtnText = new TextBlock
        {
            Text = "进入工作台",
            FontSize = S(13.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            VerticalAlignment = VerticalAlignment.Center
        };
        _loginArrow = new FontIcon
        {
            Glyph = "\uE72A",
            FontFamily = FontCatalog.IconFont,
            FontSize = S(12),
            Foreground = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var btnContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _loginSpinner, _loginBtnText, _loginArrow }
        };
        _loginBtn = new Button
        {
            Content = btnContent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Height = 44,
            CornerRadius = new CornerRadius(11),
            Background = UiHelpers.AccentGradient(p),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 4, 0, 0)
        };
        AutomationProperties.SetName(_loginBtn, "进入工作台");
        _loginBtn.Click += (_, _) => _ = SubmitAsync();
        body.Children.Add(_loginBtn);

        UpdateModeVisuals();

        Loaded += (_, _) =>
        {
            if (_store.IsConnecting || _store.IsAutoLoggingIn) return;
            if (string.IsNullOrWhiteSpace(_userBox?.Text)) _userBox?.Focus(FocusState.Programmatic);
            else _passBox?.Focus(FocusState.Programmatic);
        };

        root.Children.Add(body);
        return root;
    }

    private static void StripInputChrome(Control input)
    {
        var transparent = new SolidColorBrush(Colors.Transparent);
        input.Background = transparent;
        input.BorderThickness = new Thickness(0);
        input.Resources["TextControlBackground"] = transparent;
        input.Resources["TextControlBackgroundPointerOver"] = transparent;
        input.Resources["TextControlBackgroundFocused"] = transparent;
        input.Resources["TextControlBackgroundDisabled"] = transparent;
        input.Resources["TextControlBorderBrush"] = transparent;
        input.Resources["TextControlBorderBrushPointerOver"] = transparent;
        input.Resources["TextControlBorderBrushFocused"] = transparent;
        input.Resources["TextControlBorderBrushDisabled"] = transparent;
    }

    private static Border CreateInputShell(ThemePalette p, bool isDark, UIElement child)
    {
        var bg = isDark ? UiHelpers.Brush(p.Main) : UiHelpers.Brush(p.Feed);
        return new Border
        {
            MinHeight = 42,
            CornerRadius = new CornerRadius(10),
            Background = bg,
            BorderBrush = UiHelpers.Brush(p.LineStrong),
            BorderThickness = new Thickness(1),
            Child = child
        };
    }

    private void SetShellFocus(Border? shell, bool focused)
    {
        if (shell == null) return;
        var p = _store.Settings.CurrentPalette;
        shell.BorderBrush = focused ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.LineStrong);
    }

    private void UpdateRevealVisuals(ThemePalette p)
    {
        if (_revealIcon != null)
        {
            _revealIcon.Glyph = _showPassword ? "\uED1A" : "\uE7B3";
            _revealIcon.Foreground = UiHelpers.Brush(_showPassword ? p.AccentFg : p.Muted);
        }
        if (_revealBtn != null)
        {
            var label = _showPassword ? "隐藏密码" : "显示密码";
            ToolTipService.SetToolTip(_revealBtn, label);
            AutomationProperties.SetName(_revealBtn, label);
            _revealBtn.Background = _showPassword ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent);
        }
    }

    private void SelectMode(ApiAuthMode mode)
    {
        _selectedMode = mode;
        var cur = _urlBox?.Text.Trim() ?? _draftUrl;
        if (mode == ApiAuthMode.UnifiedOaCookie && (string.IsNullOrEmpty(cur) || (cur.Contains("yongbo.cloud", StringComparison.OrdinalIgnoreCase) && !cur.Contains("oa.yongbo.cloud", StringComparison.OrdinalIgnoreCase))))
        {
            _draftUrl = "https://oa.yongbo.cloud";
            if (_urlBox != null) _urlBox.Text = _draftUrl;
        }
        else if (mode == ApiAuthMode.MainBearer && (string.IsNullOrEmpty(cur) || cur.Contains("oa.yongbo.cloud", StringComparison.OrdinalIgnoreCase)))
        {
            _draftUrl = "https://yongbo.cloud";
            if (_urlBox != null) _urlBox.Text = _draftUrl;
        }
        UpdateModeVisuals();
    }

    private void UpdateModeVisuals()
    {
        var p = _store.Settings.CurrentPalette;
        var isOa = _selectedMode == ApiAuthMode.UnifiedOaCookie;
        if (_oaModeBtn != null)
        {
            _oaModeBtn.Background = isOa ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Card);
            _oaModeBtn.BorderBrush = isOa ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.LineStrong);
        }
        if (_mainModeBtn != null)
        {
            _mainModeBtn.Background = !isOa ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Card);
            _mainModeBtn.BorderBrush = !isOa ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.LineStrong);
        }
        if (_modeHint != null)
        {
            _modeHint.Text = isOa
                ? "默认：https://oa.yongbo.cloud（完整 OA 工作台）"
                : "主站：https://yongbo.cloud（任务与资产工作台）";
        }
    }

    private void SyncLiveState()
    {
        var busy = _store.IsConnecting || _store.IsAutoLoggingIn;

        if (_loginBtn != null) _loginBtn.IsEnabled = !busy;
        if (_userBox != null) _userBox.IsEnabled = !busy;
        if (_passBox != null) _passBox.IsEnabled = !busy;
        if (_revealBtn != null) _revealBtn.IsEnabled = !busy;
        if (_autoLoginCheck != null) _autoLoginCheck.IsEnabled = !busy;
        if (_urlBox != null) _urlBox.IsEnabled = !busy;
        if (_loginSpinner != null)
        {
            _loginSpinner.IsActive = busy;
            _loginSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_loginArrow != null)
            _loginArrow.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        if (_loginBtnText != null)
            _loginBtnText.Text = _store.IsAutoLoggingIn ? "正在自动登录..." : (busy ? "正在登录..." : "进入工作台");

        if (_errorHost != null && _errorText != null)
        {
            var err = _store.LoginErrorMessage;
            _errorText.Text = err;
            _errorHost.Visibility = string.IsNullOrWhiteSpace(err) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private async Task SubmitAsync()
    {
        if (_store.IsConnecting) return;
        var url = _urlBox?.Text.Trim() ?? _draftUrl;
        var user = _userBox?.Text.Trim() ?? "";
        var pass = _passBox?.Password ?? "";
        var remember = _autoLoginCheck?.IsChecked == true;
        _draftUrl = url;
        _draftUser = user;
        _draftPass = pass;
        _autoLogin = remember;

        var ok = await _store.LoginToServerAsync(url, _selectedMode, user, pass, rememberAutoLogin: remember);
        if (ok && _passBox != null)
        {
            _draftPass = "";
            _passBox.Password = "";
        }
    }
}
