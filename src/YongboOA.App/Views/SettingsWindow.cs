using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>独立偏好设置窗口（参考 CHH Verge SettingsWindow：自绘标题栏、居中主窗口、三栏皮肤/点睛色/字体实时联动）。</summary>
public sealed class SettingsWindow : Window
{
    private const int DefaultLogicalWidth = 660;
    private const int DefaultLogicalHeight = 620;

    private readonly WorkspaceStore _store;
    private readonly WindowsUpdater _updater;
    private readonly Action _onConcealRequested;
    private readonly Action _onTestNotifyRequested;
    private readonly Grid _root = new();
    private readonly StackPanel _tabBar = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(12, 6, 12, 10) };
    private readonly ScrollViewer _bodyScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Win32WindowHelper.MinSizeConstraint _minSize;
    private SettingsTab _activeTab;
    private bool _isClosed;

    public SettingsWindow(WorkspaceStore store, WindowsUpdater updater, SettingsTab initialTab, AppWindow? ownerAppWindow, Action onConcealRequested, Action onTestNotifyRequested)
    {
        _store = store;
        _updater = updater;
        _activeTab = initialTab;
        _onConcealRequested = onConcealRequested;
        _onTestNotifyRequested = onTestNotifyRequested;

        Title = "偏好设置 — 永箔工作台";
        ExtendsContentIntoTitleBar = true;

        Win32WindowHelper.SetWindowIcon(AppWindow);
        Win32WindowHelper.TryEnableMica(this);
        _minSize = Win32WindowHelper.InstallMinSizeConstraint(this, 560, 480);

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titleBarGrid = new Grid
        {
            Height = 38,
            Padding = new Thickness(14, 0, 148, 0),
            Background = new SolidColorBrush(Colors.Transparent)
        };
        var titleLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        titleLeft.Children.Add(UiHelpers.BrandMark(18));
        titleLeft.Children.Add(new TextBlock { Text = "偏好设置 — 永箔工作台", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        titleBarGrid.Children.Add(titleLeft);
        SetTitleBar(titleBarGrid);
        _root.Children.Add(titleBarGrid);

        var topWrap = new StackPanel();
        topWrap.Children.Add(_tabBar);
        topWrap.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(22, 128, 128, 128) });
        Grid.SetRow(topWrap, 1);
        _root.Children.Add(topWrap);

        Grid.SetRow(_bodyScroller, 2);
        _root.Children.Add(_bodyScroller);
        Content = _root;

        var scale = Win32WindowHelper.GetScaleFactor(Win32WindowHelper.GetHwnd(this));
        AppWindow.Resize(new SizeInt32(
            (int)Math.Round(DefaultLogicalWidth * scale),
            (int)Math.Round(DefaultLogicalHeight * scale)));
        CenterOnOwner(ownerAppWindow);

        Closed += (_, _) =>
        {
            _isClosed = true;
            _minSize.Dispose();
        };

        ApplyGlobalTheme();
        SelectTab(initialTab);
    }

    public void CenterOnOwner(AppWindow? ownerAppWindow) => Win32WindowHelper.CenterOnOwner(AppWindow, ownerAppWindow);

    public void ApplyGlobalTheme()
    {
        if (_isClosed) return;
        var p = _store.Settings.CurrentPalette;
        var eff = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        _root.RequestedTheme = eff;
        UiHelpers.ApplyAccentResources(_root.Resources, p);
        _root.Background = UiHelpers.Brush(p.Bg);
        Win32WindowHelper.SyncTitleBarTheme(AppWindow, eff, Win32WindowHelper.GetHwnd(this));
        SelectTab(_activeTab);
    }

    public void SelectTab(SettingsTab tab)
    {
        if (_isClosed) return;
        _activeTab = tab;
        RebuildTabBar();
        _bodyScroller.ChangeView(null, 0, null, true);
        var content = tab switch
        {
            SettingsTab.Appearance => BuildAppearanceTab(),
            SettingsTab.Workspace => BuildWorkspaceTab(),
            SettingsTab.Shortcuts => BuildShortcutsTab(),
            SettingsTab.About => BuildAboutTab(),
            _ => BuildAppearanceTab()
        };
        _bodyScroller.Content = content;
        FontCatalog.ApplyToElementTree(_root, _store.Settings.Font);
        MotionHelper.AnimatePageSwitch(content);
    }

    private void RebuildTabBar()
    {
        _tabBar.Children.Clear();
        var p = _store.Settings.CurrentPalette;
        var tabs = new (SettingsTab Tab, string Title, string Icon)[]
        {
            (SettingsTab.Appearance, "外观与排版", "text"),
            (SettingsTab.Workspace, "工作台与通知", "gear"),
            (SettingsTab.Shortcuts, "快捷键", "keyboard"),
            (SettingsTab.About, "关于永箔", "info")
        };

        foreach (var (tab, title, icon) in tabs)
        {
            var active = tab == _activeTab;
            var btn = new Button
            {
                Padding = new Thickness(12, 6, 12, 6),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(0),
                Background = active ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        UiHelpers.Icon(icon, 13, active ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Sub)),
                        new TextBlock { Text = title, FontSize = 12.5, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, Foreground = active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg) }
                    }
                }
            };
            var captured = tab;
            btn.Click += (_, _) => SelectTab(captured);
            _tabBar.Children.Add(btn);
        }
    }

    private StackPanel BuildAppearanceTab()
    {
        var s = _store.Settings;
        var p = s.CurrentPalette;
        var sp = PageStack();

        sp.Children.Add(new TextBlock
        {
            Text = "点睛色、皮肤、字体和缩放也可以随时从主窗口右上角 Aa 浮窗里调整。业务数据仍以服务端为准，这里只保存这台电脑的阅读偏好。",
            FontSize = 12.5,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        sp.Children.Add(SectionCard("点睛色", p, card =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var a in Enum.GetValues<AccentTheme>())
            {
                var captured = a;
                row.Children.Add(UiHelpers.QuietButton(a.Label(), p, 12.5, s.Accent == a, () => s.Accent = captured));
            }
            card.Children.Add(row);
        }));

        sp.Children.Add(SectionCard("皮肤（全窗口三栏联动）", p, card =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var sk in Enum.GetValues<AppSkin>())
            {
                var captured = sk;
                row.Children.Add(UiHelpers.QuietButton(sk.Label(), p, 12.5, s.Skin == sk, () => s.Skin = captured));
            }
            card.Children.Add(row);
        }));

        sp.Children.Add(SectionCard("字体与全局缩放", p, card =>
        {
            var fontCombo = new ComboBox { Width = 240 };
            var fonts = Enum.GetValues<AppFont>();
            foreach (var f in fonts)
            {
                fontCombo.Items.Add(new ComboBoxItem
                {
                    Content = new TextBlock { Text = FontCatalog.ResolveDisplayLabel(f), FontFamily = FontCatalog.Resolve(f), Tag = FontCatalog.KeepFontTag, FontSize = 13 },
                    Tag = f
                });
            }
            fontCombo.SelectedIndex = Math.Max(0, Array.IndexOf(fonts, s.Font));
            fontCombo.SelectionChanged += (_, _) =>
            {
                if (fontCombo.SelectedItem is ComboBoxItem { Tag: AppFont af }) s.Font = af;
            };
            card.Children.Add(SettingRow("全局字体", fontCombo, p));

            var slider = new Slider { Header = $"界面缩放：{s.UiScalePercent}%", Minimum = 85, Maximum = 125, StepFrequency = 5, Value = s.UiScalePercent };
            slider.ValueChanged += (_, e) =>
            {
                var v = (int)Math.Round(e.NewValue);
                s.UiScalePercent = v;
                slider.Header = $"界面缩放：{v}%";
            };
            card.Children.Add(slider);

            card.Children.Add(UiHelpers.QuietButton("恢复默认外观", p, 12.5, false, () => s.ResetAppearance()));
        }));

        return sp;
    }

    private StackPanel BuildWorkspaceTab()
    {
        var s = _store.Settings;
        var p = s.CurrentPalette;
        var sp = PageStack();

        sp.Children.Add(SectionCard("当前账号", p, card =>
        {
            card.Children.Add(SettingRow("姓名与部门", new TextBlock
            {
                Text = $"{s.CurrentUserName} · {s.CurrentUserDept}",
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Fg)
            }, p));

            var connRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            if (_store.IsLiveConnected)
            {
                connRow.Children.Add(UiHelpers.PrimaryButton("打开个人中心", p, 12, () =>
                {
                    Close();
                    _store.OpenProfile();
                }));
                connRow.Children.Add(UiHelpers.QuietButton("刷新当前页面", p, 12, false, () =>
                {
                    _ = _store.RefreshActiveModuleAsync();
                    _store.ShowToast("正在刷新当前页面数据...", "refresh");
                }));
                connRow.Children.Add(UiHelpers.DangerButton("退出登录", p, 12, () =>
                {
                    Close();
                    _ = _store.LogoutAsync();
                }));
            }
            card.Children.Add(connRow);
        }));

        sp.Children.Add(SectionCard("显示与渲染加速", p, card =>
        {
            var hwnd = Win32WindowHelper.GetHwnd(this);
            var hz = Win32WindowHelper.GetMonitorRefreshRateHz(hwnd);
            var scalePct = (int)Math.Round(Win32WindowHelper.GetScaleFactor(hwnd) * 100);
            card.Children.Add(SettingRow("当前屏幕参数", new TextBlock
            {
                Text = $"{hz} Hz · DPI 缩放 {scalePct}%",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Sub)
            }, p));

            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var (mode, label) in new[]
            {
                (RenderPerformanceMode.Auto, "自动自适应"),
                (RenderPerformanceMode.Hardware, "硬件加速 (GPU)"),
                (RenderPerformanceMode.Software, "软件省电 (CPU)")
            })
            {
                var active = s.RenderMode == mode;
                modeRow.Children.Add(UiHelpers.QuietButton(label, p, 12, active, () =>
                {
                    s.RenderMode = mode;
                    Win32WindowHelper.ApplyRenderMode(this, mode);
                    SelectTab(SettingsTab.Workspace);
                }));
            }
            card.Children.Add(SettingRow("图形渲染策略", modeRow, p));
            card.Children.Add(new TextBlock
            {
                Text = "自动模式会按显示器刷新率（60Hz / 120Hz+）自适应动画节奏；软件模式关闭云母材质与 GPU 动画，适合远程桌面或低功耗核显。",
                FontSize = 11.5,
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }));

        sp.Children.Add(SectionCard("系统托盘与通知", p, card =>
        {
            card.Children.Add(ToggleRow("关闭主窗口时最小化到系统托盘（上传与消息提醒继续运行）", s.MinimizeToTrayOnClose, v => s.MinimizeToTrayOnClose = v));
            card.Children.Add(ToggleRow("上传完成或有新审稿提醒时发送系统通知", s.SystemNotificationsEnabled, v => s.SystemNotificationsEnabled = v));
            card.Children.Add(ToggleRow("自动检查软件更新", s.AutoCheckUpdates, v => _updater.AutoCheck = v));

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btnRow.Children.Add(UiHelpers.QuietButton("发送测试通知", p, 12, false, _onTestNotifyRequested));
            btnRow.Children.Add(UiHelpers.QuietButton("检查更新", p, 12, false, () => { Close(); _updater.CheckFromUser(); }));
            btnRow.Children.Add(UiHelpers.DangerButton("收起工作台", p, 12, () => { Close(); _onConcealRequested(); }));
            card.Children.Add(btnRow);
        }));

        sp.Children.Add(SectionCard("本地缓存", p, card =>
        {
            var (thumbBytes, thumbCount, previewBytes, previewCount) = LocalMediaCache.GetCacheSummary();
            card.Children.Add(SettingRow("缩略图缓存", new TextBlock
            {
                Text = thumbCount > 0 ? $"{WorkspaceStore.FormatBytes(thumbBytes)}（{thumbCount} 个文件）" : "暂无缓存",
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Sub)
            }, p));
            card.Children.Add(SettingRow("预览文件缓存", new TextBlock
            {
                Text = previewCount > 0 ? $"{WorkspaceStore.FormatBytes(previewBytes)}（{previewCount} 个文件）" : "暂无缓存",
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Sub)
            }, p));
            card.Children.Add(new TextBlock
            {
                Text = "已看过的缩略图、图片与 PDF 会保存在本机，再次查看直接秒开且不重复消耗服务器带宽，超过上限自动清理。",
                FontSize = 11.5,
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });

            var cacheRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            cacheRow.Children.Add(UiHelpers.QuietButton("清理本地缓存", p, 12, false, () =>
            {
                var freed = LocalMediaCache.ClearAllCache();
                _store.InvalidateAssetsBrowseCache(includeMeta: true);
                _store.Api.Transfer.ClearPreviewCache();
                _store.ShowToast(freed > 0 ? $"已清理本地缓存，释放 {WorkspaceStore.FormatBytes(freed)}" : "本地缓存已清空", "checkmark");
                SelectTab(SettingsTab.Workspace);
            }));
            cacheRow.Children.Add(UiHelpers.QuietButton("打开缓存目录", p, 12, false, () =>
            {
                try { Directory.CreateDirectory(LocalMediaCache.CacheRootDir); } catch { }
                Win32WindowHelper.RevealInExplorer(LocalMediaCache.CacheRootDir);
            }));
            card.Children.Add(cacheRow);
        }));

        return sp;
    }

    private StackPanel BuildShortcutsTab()
    {
        var p = _store.Settings.CurrentPalette;
        var sp = PageStack();

        var pairs = new (string K, string V)[]
        {
            ("Ctrl+K", "打开全局命令面板（搜索模块与任务）"),
            ("Ctrl+Shift+B", "收起 / 展开左侧导航栏"),
            ("Ctrl+Shift+F", "切换专注模式（隐藏导航栏与任务队列）"),
            ("Ctrl+Tab / Ctrl+Shift+Tab", "切换下一个 / 上一个标签页"),
            ("Ctrl+W / 中键点击标签", "关闭标签页"),
            ("Ctrl+1 ~ Ctrl+9", "快速切换业务模块"),
            ("审批页 ↑↓ / A / R", "切换单据 / 快速通过 / 填写理由退回"),
            ("Ctrl+Enter", "发送审稿讨论意见"),
            ("Ctrl++ / Ctrl+- / Ctrl+0", "放大 / 缩小 / 重置全局缩放"),
            ("Ctrl+,", "打开偏好设置窗口"),
            ("Esc", "关闭命令面板、灯箱或退出专注模式")
        };

        sp.Children.Add(SectionCard("常用快捷键", p, card =>
        {
            foreach (var (k, v) in pairs)
                card.Children.Add(SettingRow(v, UiHelpers.Keycap(k, p), p));
        }));

        return sp;
    }

    private StackPanel BuildAboutTab()
    {
        var p = _store.Settings.CurrentPalette;
        var sp = PageStack();

        var brandRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        brandRow.Children.Add(UiHelpers.BrandMark(46));
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        col.Children.Add(new TextBlock { Text = "永箔工作台", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        col.Children.Add(new TextBlock { Text = $"版本 v{WindowsUpdater.CurrentVersion}", FontSize = 12, Foreground = UiHelpers.Brush(p.Sub) });
        brandRow.Children.Add(col);
        sp.Children.Add(UiHelpers.Card(brandRow, p));

        sp.Children.Add(SectionCard("软件更新", p, card =>
        {
            var statusText = _updater.HasUpdate && _updater.Manifest != null
                ? $"发现新版本 v{_updater.Manifest.Version}{(_updater.IsForceUpdate ? "（必须升级）" : "")}"
                : "当前已是最新版本";
            card.Children.Add(SettingRow(
                statusText,
                UiHelpers.PrimaryButton(_updater.HasUpdate ? "立即更新" : "检查更新", p, 12, () =>
                {
                    Close();
                    _updater.CheckFromUser();
                }),
                p));
        }));

        sp.Children.Add(SectionCard("快捷方式", p, card =>
        {
            var hasDesktop = File.Exists(Win32WindowHelper.DesktopShortcutPath);
            var hasStart = File.Exists(Win32WindowHelper.StartMenuShortcutPath);

            card.Children.Add(SettingRow("桌面快捷方式", UiHelpers.QuietButton(hasDesktop ? "移除桌面快捷方式" : "创建桌面快捷方式", p, 12, false, () =>
            {
                if (hasDesktop) Win32WindowHelper.RemoveShortcut(Win32WindowHelper.DesktopShortcutPath);
                else Win32WindowHelper.CreateShortcut(Win32WindowHelper.DesktopShortcutPath);
                SelectTab(SettingsTab.About);
            }), p));

            card.Children.Add(SettingRow("开始菜单快捷方式", UiHelpers.QuietButton(hasStart ? "从开始菜单移除" : "添加到开始菜单", p, 12, false, () =>
            {
                if (hasStart) Win32WindowHelper.RemoveShortcut(Win32WindowHelper.StartMenuShortcutPath);
                else Win32WindowHelper.CreateShortcut(Win32WindowHelper.StartMenuShortcutPath);
                SelectTab(SettingsTab.About);
            }), p));
        }));

        sp.Children.Add(SectionCard("故障排查", p, card =>
        {
            var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            acts.Children.Add(UiHelpers.QuietButton("打开本地目录", p, 12, false, () => Win32WindowHelper.RevealInExplorer(AppPaths.DataDirectory)));
            acts.Children.Add(UiHelpers.QuietButton("查看运行日志", p, 12, false, () =>
            {
                try { Directory.CreateDirectory(CrashLogger.LogDir); } catch { }
                Win32WindowHelper.RevealInExplorer(File.Exists(CrashLogger.LogFile) ? CrashLogger.LogFile : CrashLogger.LogDir);
            }));
            card.Children.Add(acts);
        }));

        return sp;
    }

    private static StackPanel PageStack() => new() { Spacing = 14, Padding = new Thickness(22, 18, 22, 24) };

    private static Border SectionCard(string title, ThemePalette p, Action<StackPanel> fill)
    {
        var inner = new StackPanel { Spacing = 10 };
        inner.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Accent) });
        fill(inner);
        return UiHelpers.Card(inner, p);
    }

    private static Grid SettingRow(string label, FrameworkElement control, ThemePalette p)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    private static ToggleSwitch ToggleRow(string label, bool initial, Action<bool> onChanged)
    {
        var ts = new ToggleSwitch { Header = label, IsOn = initial, OnContent = "开", OffContent = "关" };
        ts.Toggled += (_, _) => onChanged(ts.IsOn);
        return ts;
    }
}
