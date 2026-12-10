using Microsoft.UI;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.App.Views;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App;

/// <summary>永箔工作台 Windows 主窗口（第二版导航与查数/审批工作区 + 全宽可拖拽标题栏 + 线程安全调度防护）。</summary>
public sealed partial class MainWindow : Window
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly TaskbarBadgeHelper _badge;
    private readonly Win32WindowHelper.MinSizeConstraint _minSize;
    private readonly WindowsNotifier _notifier;
    private readonly SystemTrayHelper _tray;
    private readonly WindowsUpdater _updater;
    private readonly SidebarView _sidebarView;
    private readonly TabStripView _tabStripView;
    private readonly OverlaysLayerView _overlaysView;
    private readonly Flyout _appearanceFlyout = new();
    private SettingsWindow? _settingsWindow;
    private bool _forceExit;
    private bool _hasShownTrayHint;
    private bool _autoHideSidebar;
    private bool _inSizeChanged;
    private bool _sidebarCurrentlyHidden;
    private bool _lastAuthConnected;
    private string _lastRenderedTabKey = "";
    private OaModule? _lastRenderedModule;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _windowChangeDebounce;
    private int _lastAppliedRefreshHz;

    public MainWindow(WorkspaceStore store, TaskbarBadgeHelper badge)
    {
        _store = store;
        _badge = badge;
        _dq = DispatcherQueue.GetForCurrentThread();
        InitializeComponent();

        Title = "永箔工作台";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleDragArea);

        Win32WindowHelper.SetWindowIcon(AppWindow);
        Win32WindowHelper.ApplyDefaultOrSavedBounds(this);
        ApplyDisplayAndRenderProfile();
        _minSize = Win32WindowHelper.InstallMinSizeConstraint(this);

        FontCatalog.ApplyGlobalResource(_store.Settings.Font);

        _sidebarView = new SidebarView(_store);
        SidebarHost.Child = _sidebarView;

        _tabStripView = new TabStripView(_store);
        TabStripHost.Content = _tabStripView;

        _overlaysView = new OverlaysLayerView(_store);
        OverlaysHost.Content = _overlaysView;

        _appearanceFlyout.Opening += (_, _) =>
        {
            var p = _store.Settings.CurrentPalette;
            _appearanceFlyout.FlyoutPresenterStyle = UiHelpers.BuildFlyoutPresenterStyle(p, padding: 0);
            _appearanceFlyout.Content = new AppearanceFlyoutView(_store, () => _appearanceFlyout.Hide());
        };
        _appearanceFlyout.Closed += (_, _) => _appearanceFlyout.Content = null;
        AppearanceBtn.Flyout = _appearanceFlyout;

        _notifier = new WindowsNotifier(action =>
        {
            UiDispatch.Enqueue(_dq, "Notifier.Click", () =>
            {
                _tray?.RestoreFromTray();
                _store.IsConcealed = false;
                Win32WindowHelper.BringToFront(Win32WindowHelper.GetHwnd(this));
                if (_store.IsLiveConnected)
                    _store.OpenModule(action == "tasks" ? OaModule.Tasks : OaModule.Inbox);
            });
        });

        _updater = new WindowsUpdater(_store.Settings, action => UiDispatch.Enqueue(_dq, "Updater.Ui", action));
        _updater.PropertyChanged += OnUpdaterPropertyChanged;
        _updater.ForceUpdateDetected += manifest =>
        {
            var reason = string.IsNullOrWhiteSpace(manifest.ForceReason) ? "管理员已推送强制热更新，请立即升级。" : manifest.ForceReason!;
            _notifier.ShowNotice($"永箔工作台需强制升级至 v{manifest.Version}", reason, "inbox");
            RestoreFromTray();
            SyncUpdateOverlay();
        };
        _updater.PreparingForRestart += () =>
        {
            _forceExit = true;
            try { _tray?.Dispose(); } catch { }
            try { _badge?.Dispose(); } catch { }
        };
        Program.ExternalExitRequested += () => UiDispatch.Enqueue(_dq, "App.ExternalExit", () =>
        {
            _forceExit = true;
            try { _tray?.Dispose(); } catch { }
            try { _badge?.Dispose(); } catch { }
            Close();
        });

        _tray = new SystemTrayHelper(
            Win32WindowHelper.GetHwnd(this),
            onToggleVisibility: () => UiDispatch.Enqueue(_dq, "Tray.Toggle", () =>
            {
                if (_tray != null && _tray.IsHiddenToTray) _tray.RestoreFromTray();
                else _tray?.HideToTray();
            }),
            onOpenTasks: () => UiDispatch.Enqueue(_dq, "Tray.OpenTasks", () => _store.OpenModule(OaModule.Tasks)),
            onOpenInbox: () => UiDispatch.Enqueue(_dq, "Tray.OpenInbox", () => _store.OpenModule(OaModule.Inbox)),
            onExitRequested: () => UiDispatch.Enqueue(_dq, "Tray.Exit", () =>
            {
                _forceExit = true;
                Close();
            }),
            onCheckUpdate: () => UiDispatch.Enqueue(_dq, "Tray.CheckUpdate", () =>
            {
                RestoreFromTray();
                _updater.CheckFromUser();
            }));

        _store.TabsChanged += OnTabsChanged;
        _store.ModuleDataChanged += OnModuleDataChanged;
        _store.ChromeChanged += () => UiDispatch.Run(_dq, "MainWindow.ChromeChanged", () => { RebuildFooter(); UpdateBellState(); });
        _store.UploadsTicked += () => UiDispatch.Run(_dq, "MainWindow.UploadsTicked", RebuildFooter);
        _store.DownloadsTicked += () => UiDispatch.Run(_dq, "MainWindow.DownloadsTicked", RebuildFooter);
        _store.PropertyChanged += OnStorePropertyChanged;
        _store.Settings.PropertyChanged += OnSettingsPropertyChanged;
        _store.OpenSettingsRequested += OpenOrFocusSettings;
        _store.LocalFolderPickRequested += () => _ = PickLocalFolderAsync();
        _store.LocalFilesPickRequested += () => _ = PickLocalFilesAsync();
        _store.NativePreviewRequested += req => UiDispatch.Run(_dq, "MainWindow.NativePreview", () =>
        {
            if (Content?.XamlRoot != null)
                _ = NativeMediaPreviewDialog.ShowAsync(_store, Content.XamlRoot, req);
        });
        _store.SystemNotificationRequested += (title, body) => _notifier.ShowNotice(title, body, "inbox");
        _store.NewNotificationArrived += _ => UiDispatch.Run(_dq, "MainWindow.BellRing", () =>
        {
            UpdateBellState();
            PlayBellRingAnimation();
        });
        _store.BadgeCountChanged += count => UiDispatch.Run(_dq, "MainWindow.BadgeCount", () =>
        {
            _badge.SetBadgeCount(Win32WindowHelper.GetHwnd(this), count);
            _tray.UpdateTooltip(count > 0 ? $"永箔工作台（{count} 条未读通知）" : "永箔工作台");
            UpdateBellState();
        });

        SidebarHost.SizeChanged += (_, e) =>
        {
            if (!_store.IsSidebarHidden && !_store.IsFocusMode && !_autoHideSidebar && e.NewSize.Width >= 180 && e.NewSize.Width <= 300)
                _store.Settings.SidebarWidth = Math.Round(e.NewSize.Width);
        };

        TitleBarHost.Loaded += (_, _) => UpdateTitleBarDragRegions();
        _windowChangeDebounce = _dq.CreateTimer();
        _windowChangeDebounce.Interval = TimeSpan.FromMilliseconds(140);
        _windowChangeDebounce.IsRepeating = false;
        _windowChangeDebounce.Tick += (_, _) =>
        {
            ApplyDisplayAndRenderProfile();
            _badge.RefreshForDpi(Win32WindowHelper.GetHwnd(this));
            UpdateTitleBarDragRegions();
        };
        AppWindow.Changed += (_, args) =>
        {
            if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
            {
                // 防抖合并拖拽缩放/移动过程中的高频事件，避免每帧触发 DWM Backdrop 与非客户区重算导致掉帧
                _windowChangeDebounce?.Stop();
                _windowChangeDebounce?.Start();
            }
        };

        AppWindow.Closing += (_, args) =>
        {
            if (!_forceExit && _store.Settings.MinimizeToTrayOnClose && !(_updater.IsForceUpdate && _updater.IsSheetPresented))
            {
                args.Cancel = true;
                _tray.HideToTray();
                if (!_hasShownTrayHint)
                {
                    _hasShownTrayHint = true;
                    _notifier.ShowNotice("永箔工作台已收起到系统托盘", "上传队列与未读提醒仍在后台运行，单击托盘图标可随时回到主窗口。", "inbox");
                }
            }
        };

        Closed += (_, _) =>
        {
            _windowChangeDebounce?.Stop();
            _updater.PropertyChanged -= OnUpdaterPropertyChanged;
            _updater.Dispose();
            _store.Dispose();
            Win32WindowHelper.SaveWindowBounds(AppWindow);
            _tray.Dispose();
            _minSize.Dispose();
            _badge.Dispose();
            _notifier.Dispose();
            try { _settingsWindow?.Close(); } catch { }
        };

        ApplyGlobalTheme();
        SyncAuthStage(animate: false);
        _store.AttachDispatcher(_dq);
        _updater.Start();
    }

    public void RestoreFromTray()
    {
        _tray.RestoreFromTray();
        Win32WindowHelper.BringToFront(Win32WindowHelper.GetHwnd(this));
    }

    public void HideToTrayOnAutoStart()
    {
        _tray.HideToTray();
    }

    private void OnUpdaterPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => UiDispatch.Run(_dq, "MainWindow.UpdaterChanged", () =>
        {
            if (e.PropertyName is nameof(WindowsUpdater.IsSheetPresented) or nameof(WindowsUpdater.IsForceUpdate))
                SyncUpdateOverlay();
            if (e.PropertyName is nameof(WindowsUpdater.HasUpdate) or nameof(WindowsUpdater.Manifest) or nameof(WindowsUpdater.Phase) or nameof(WindowsUpdater.IsForceUpdate))
                RebuildFooter();
        });

    private void SyncUpdateOverlay()
    {
        if (_updater.IsSheetPresented)
        {
            if (UpdateOverlayHost.Content is not UpdateDialogView)
            {
                UpdateOverlayHost.Content = new UpdateDialogView(
                    _store.Settings,
                    _updater,
                    onClose: () => _updater.DismissSheet(),
                    onForceExit: () =>
                    {
                        _forceExit = true;
                        Close();
                    });
            }
            UpdateOverlayHost.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateOverlayHost.Visibility = Visibility.Collapsed;
            UpdateOverlayHost.Content = null;
        }
    }

    private void OnTabsChanged() => UiDispatch.Run(_dq, "MainWindow.TabsChanged", () =>
    {
        if (_store.IsLiveConnected)
            SwitchOrRebuildActiveView(forceRecreate: false);
        UpdateBellState();
    });

    private void OnModuleDataChanged(OaModule module) => UiDispatch.Run(_dq, "MainWindow.ModuleDataChanged", () =>
    {
        if (!_store.IsLiveConnected) return;
        if (_store.ActiveTab.Module != module) return;
        if (!_store.CanAccessModule(module))
        {
            SwitchOrRebuildActiveView(forceRecreate: true, animate: false);
            return;
        }

        if (ModuleViewHost.Content is PersonnelView people && module == OaModule.People) { people.Reload(); return; }
        if (ModuleViewHost.Content is TaskCenterView tv && module == OaModule.Tasks) { tv.RefreshQueueAndDetail(); return; }
        if (ModuleViewHost.Content is ApproveSplitView apv && module == OaModule.Approve) { apv.RefreshData(); return; }
        if (ModuleViewHost.Content is OrdersLookupView ov && module == OaModule.Orders) { ov.Rebuild(); return; }
        if (ModuleViewHost.Content is ReconLookupView rv && module == OaModule.Recon) { rv.Rebuild(); return; }
        if (ModuleViewHost.Content is SupplyChainView scv && module == OaModule.Goods) { scv.Rebuild(); return; }
        if (ModuleViewHost.Content is HomeWorkbenchView hv && module == OaModule.Work) { hv.Rebuild(); return; }
        if (ModuleViewHost.Content is AssetWorkbenchView av && (module == OaModule.Assets || module == OaModule.Delivery)) { av.Rebuild(); return; }
        if (ModuleViewHost.Content is SettlementWorkbenchView sv && module == OaModule.Settle) { sv.Rebuild(); return; }
        SwitchOrRebuildActiveView(forceRecreate: true, animate: false);
    });

    private void OnStorePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => UiDispatch.Run(_dq, "MainWindow.StoreChanged", () =>
        {
            if (e.PropertyName == nameof(WorkspaceStore.IsLiveConnected))
            {
                SyncAuthStage(animate: true);
                RebuildFooter();
                UpdateBellState();
            }
            if (e.PropertyName is nameof(WorkspaceStore.IsSidebarHidden) or nameof(WorkspaceStore.IsFocusMode))
            {
                UpdatePaneVisibility(animate: true);
                if (_store.IsLiveConnected && ModuleViewHost.Content is TaskCenterView tv)
                    tv.Rebuild();
            }
            if (e.PropertyName == nameof(WorkspaceStore.Lightbox))
            {
                var eff = _store.Lightbox != null
                    ? ElementTheme.Dark
                    : (_store.Settings.CurrentPalette.IsDark ? ElementTheme.Dark : ElementTheme.Light);
                Win32WindowHelper.SyncTitleBarTheme(AppWindow, eff, Win32WindowHelper.GetHwnd(this));
            }
            if (e.PropertyName == nameof(WorkspaceStore.IsRefreshingLive))
            {
                RebuildFooter();
            }
        });

    private void OnSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => UiDispatch.Run(_dq, "MainWindow.SettingsChanged", () =>
        {
            if (e.PropertyName is nameof(AppSettings.Accent) or nameof(AppSettings.Skin) or nameof(AppSettings.Font) or nameof(AppSettings.UiScalePercent))
            {
                ApplyGlobalTheme();
                if (_store.IsLiveConnected) SwitchOrRebuildActiveView(forceRecreate: true, animate: false);
                _settingsWindow?.ApplyGlobalTheme();
                UpdateTitleBarDragRegions();
            }
            if (e.PropertyName == nameof(AppSettings.RenderMode))
            {
                ApplyDisplayAndRenderProfile();
                _settingsWindow?.ApplyGlobalTheme();
                RebuildFooter();
            }
        });

    private void SyncAuthStage(bool animate)
    {
        var connected = _store.IsLiveConnected;
        var changed = connected != _lastAuthConnected;
        _lastAuthConnected = connected;

        var authedVis = connected ? Visibility.Visible : Visibility.Collapsed;
        TitleHairline.Visibility = authedVis;
        ToggleRailBtn.Visibility = authedVis;
        ToggleFocusBtn.Visibility = authedVis;
        SearchTriggerBtn.Visibility = authedVis;
        BellBtn.Visibility = authedVis;

        if (connected)
        {
            void ShowShell()
            {
                AuthLandingHost.Visibility = Visibility.Collapsed;
                AuthLandingHost.Content = null;
                ShellGrid.Visibility = Visibility.Visible;
                MotionHelper.ResetVisual(ShellGrid);
                UpdatePaneVisibility(animate: false);
                _lastRenderedTabKey = "";
                _lastRenderedModule = null;
                SwitchOrRebuildActiveView(forceRecreate: true, animate: false);
                if (animate) MotionHelper.AnimatePageSwitch(ShellGrid);
            }

            if (animate && changed && AuthLandingHost.Visibility == Visibility.Visible)
                MotionHelper.AnimateExit(AuthLandingHost, () => UiDispatch.Enqueue(_dq, "MainWindow.ShowShell", ShowShell), offsetY: -10f, toScale: 0.985f, durationMs: 170);
            else
                ShowShell();
        }
        else
        {
            void ShowAuth()
            {
                ShellGrid.Visibility = Visibility.Collapsed;
                ModuleViewHost.Content = null;
                AuthLandingHost.Content = new AuthLandingView(_store);
                AuthLandingHost.Visibility = Visibility.Visible;
                MotionHelper.ResetVisual(AuthLandingHost);
            }

            if (animate && changed && ShellGrid.Visibility == Visibility.Visible)
                MotionHelper.AnimateExit(ShellGrid, () => UiDispatch.Enqueue(_dq, "MainWindow.ShowAuth", ShowAuth), offsetY: 10f, toScale: 0.985f, durationMs: 160);
            else
                ShowAuth();
        }

        UiDispatch.Enqueue(_dq, "MainWindow.SyncDragRegions", UpdateTitleBarDragRegions);
    }

    private void ApplyDisplayAndRenderProfile()
    {
        var hwnd = Win32WindowHelper.GetHwnd(this);
        var hz = Win32WindowHelper.GetMonitorRefreshRateHz(hwnd);
        if (hz != _lastAppliedRefreshHz)
        {
            _lastAppliedRefreshHz = hz;
            MotionHelper.Configure(hz, _store.Settings.RenderMode);
        }
        Win32WindowHelper.ApplyRenderMode(this, _store.Settings.RenderMode);
    }

    private void ApplyGlobalTheme()
    {
        var s = _store.Settings;
        var p = s.CurrentPalette;
        var eff = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;

        RootGrid.RequestedTheme = eff;
        UiHelpers.ApplyAccentResources(RootGrid.Resources, p);
        if (Application.Current?.Resources is { } appRes)
            UiHelpers.ApplyAccentResources(appRes, p);
        _appearanceFlyout.FlyoutPresenterStyle = UiHelpers.BuildFlyoutPresenterStyle(p, padding: 0);
        Win32WindowHelper.SyncTitleBarTheme(AppWindow, _store.Lightbox != null ? ElementTheme.Dark : eff, Win32WindowHelper.GetHwnd(this));

        FontCatalog.ApplyGlobalResource(s.Font);

        RootGrid.Background = UiHelpers.Brush(p.Bg);
        TitleBarHost.Background = UiHelpers.Brush(p.Bg);
        TitleBarHost.BorderBrush = UiHelpers.Brush(p.Line);
        TitleHairline.Background = UiHelpers.Brush(p.LineStrong);

        SidebarHost.Background = UiHelpers.Brush(p.Bg);
        SidebarHost.BorderBrush = UiHelpers.Brush(p.Line);
        StageGrid.Background = UiHelpers.Brush(p.Main);

        FooterHost.Background = UiHelpers.Brush(p.Bg);
        FooterHost.BorderBrush = UiHelpers.Brush(p.Line);

        RebuildTitleBarControls(p);
        RebuildFooter();
        UpdateBellState();
        FontCatalog.ApplyToElementTree(RootGrid, s.Font);
    }

    private void RebuildTitleBarControls(ThemePalette p)
    {
        BrandHost.Children.Clear();
        BrandHost.Children.Add(UiHelpers.BrandMark(22));
        BrandHost.Children.Add(new TextBlock
        {
            Text = "永箔工作台",
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });

        ToggleRailBtn.Content = UiHelpers.Icon("panel", 14, UiHelpers.Brush(p.Sub));
        ToggleFocusBtn.Content = UiHelpers.Icon("focus", 14, UiHelpers.Brush(p.Sub));

        SearchTriggerBtn.Background = p.IsDark ? UiHelpers.Brush(12, 255, 255, 255) : UiHelpers.Brush(115, 255, 255, 255);
        SearchTriggerBtn.BorderBrush = UiHelpers.Brush(p.LineStrong);
        SearchTriggerBtn.BorderThickness = new Thickness(1);

        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.Children.Add(UiHelpers.Icon("search", 13, UiHelpers.Brush(p.Muted)));

        var placeholder = new TextBlock
        {
            Text = "查订单、单据、店铺、同事",
            FontSize = 12.5,
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(placeholder, 1);
        searchRow.Children.Add(placeholder);

        var kbd = UiHelpers.Keycap("Ctrl K", p);
        Grid.SetColumn(kbd, 2);
        searchRow.Children.Add(kbd);
        SearchTriggerBtn.Content = searchRow;

        AppearanceBtnText.Foreground = UiHelpers.Brush(p.Sub);
        BellIconHost.Content = UiHelpers.Icon("bell", 15, UiHelpers.Brush(_store.UnreadNotificationCount > 0 ? p.Fg : p.Sub));
        BellUnreadBadge.Background = UiHelpers.Brush(p.Bad);
    }

    private void TitleBarHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 统一走防抖定时器，不在拖动缩放的每一帧同步调用 SetRegionRects
        if (_windowChangeDebounce != null)
        {
            _windowChangeDebounce.Stop();
            _windowChangeDebounce.Start();
        }
        else
        {
            UpdateTitleBarDragRegions();
        }
    }

    private void UpdateTitleBarDragRegions()
    {
        try
        {
            if (TitleBarHost.XamlRoot == null) return;
            var scale = TitleBarHost.XamlRoot.RasterizationScale;
            if (scale <= 0) scale = 1.0;

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var rightInset = Math.Max(138.0, AppWindow.TitleBar.RightInset / scale);
                if (Math.Abs(CaptionInsetCol.Width.Value - rightInset) > 1.0)
                    CaptionInsetCol.Width = new GridLength(rightInset);
            }

            var nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            var interactiveControls = new FrameworkElement[]
            {
                ToggleRailBtn, ToggleFocusBtn, SearchTriggerBtn, AppearanceBtn, BellBtn
            };

            var rects = new List<RectInt32>();
            foreach (var ctrl in interactiveControls)
            {
                if (ctrl.Visibility != Visibility.Visible || ctrl.ActualWidth <= 0 || ctrl.ActualHeight <= 0)
                    continue;
                var transform = ctrl.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Rect(0, 0, ctrl.ActualWidth, ctrl.ActualHeight));
                rects.Add(new RectInt32(
                    (int)Math.Floor(bounds.X * scale),
                    (int)Math.Floor(bounds.Y * scale),
                    (int)Math.Ceiling(bounds.Width * scale),
                    (int)Math.Ceiling(bounds.Height * scale)));
            }

            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch (Exception ex)
        {
            CrashLogger.Log("MainWindow.UpdateTitleBarDragRegions", ex);
        }
    }

    private Storyboard? _bellRingStoryboard;
    private int _lastBellBadgeCount;

    private void UpdateBellState()
    {
        var count = _store.IsLiveConnected ? _store.UnreadNotificationCount : 0;
        var increased = count > _lastBellBadgeCount && count > 0;
        _lastBellBadgeCount = count;

        var hasUnread = count > 0;
        BellUnreadBadge.Visibility = hasUnread ? Visibility.Visible : Visibility.Collapsed;
        if (hasUnread)
            BellUnreadText.Text = count > 99 ? "99+" : count.ToString();
        var p = _store.Settings.CurrentPalette;
        BellIconHost.Content = UiHelpers.Icon("bell", 15, UiHelpers.Brush(hasUnread ? p.Fg : p.Sub));
        ToolTipService.SetToolTip(BellBtn, hasUnread ? $"通知中心（{count} 条未读）" : "通知中心");

        if (increased)
            PlayBellRingAnimation();
    }

    private void PlayBellRingAnimation()
    {
        try
        {
            _bellRingStoryboard?.Stop();
            var sb = new Storyboard();

            // 铃铛围绕顶部挂钩左右摇摆（0° → +18° → -16° → +12° → -8° → +4° → 0°）
            var rot = new DoubleAnimationUsingKeyFrames();
            Storyboard.SetTarget(rot, BellTransform);
            Storyboard.SetTargetProperty(rot, "Rotation");
            (int Ms, double Deg)[] keyframes =
            [
                (0, 0), (85, 18), (180, -16), (280, 12), (380, -8), (480, 4), (600, 0)
            ];
            foreach (var (ms, deg) in keyframes)
                rot.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Value = deg });
            sb.Children.Add(rot);

            // 角标伴随轻微弹性缩放脉冲（1.0 → 1.28 → 0.96 → 1.0）
            foreach (var prop in new[] { "ScaleX", "ScaleY" })
            {
                var scale = new DoubleAnimationUsingKeyFrames();
                Storyboard.SetTarget(scale, BellBadgeTransform);
                Storyboard.SetTargetProperty(scale, prop);
                scale.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0)), Value = 1.0 });
                scale.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)), Value = 1.28 });
                scale.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)), Value = 0.96 });
                scale.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460)), Value = 1.0 });
                sb.Children.Add(scale);
            }

            _bellRingStoryboard = sb;
            sb.Begin();
        }
        catch { }
    }

    private void RebuildFooter()
    {
        var s = _store.Settings;
        var p = s.CurrentPalette;
        FooterLeft.Children.Clear();
        FooterRight.Children.Clear();

        if (_store.IsLiveConnected)
        {
            FooterLeft.Children.Add(FooterActionButton(
                _store.IsRefreshingLive ? "同步中..." : "刷新当前页",
                UiHelpers.Brush(p.AccentFg),
                () => { _ = _store.RefreshActiveModuleAsync(); _store.ShowToast("正在刷新当前页面...", "refresh"); }));
            FooterLeft.Children.Add(UiHelpers.HairlineVertical(p, 12));
        }

        FooterLeft.Children.Add(new TextBlock
        {
            Text = $"{s.Accent.Label()} · {s.Skin.Label()} · {s.Font.Label()} {s.UiScalePercent}%",
            FontSize = 11.5,
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });

        var (run, bad, _) = _store.UploadSummary;
        if (_store.IsLiveConnected && (run > 0 || bad > 0))
        {
            FooterLeft.Children.Add(UiHelpers.HairlineVertical(p, 12));
            var upBtn = FooterActionButton(
                run > 0 ? $"文件上传中 {run} 项" : $"上传失败 {bad} 项",
                bad > 0 && run == 0 ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Gold),
                OpenAssetsOrDelivery);
            FooterLeft.Children.Add(upBtn);
        }

        var (dlRun, dlBad, _) = _store.DownloadSummary;
        if (_store.IsLiveConnected && (dlRun > 0 || dlBad > 0))
        {
            FooterLeft.Children.Add(UiHelpers.HairlineVertical(p, 12));
            FooterLeft.Children.Add(FooterActionButton(
                dlRun > 0 ? $"下载中 {dlRun} 项" : $"下载失败 {dlBad} 项",
                dlBad > 0 && dlRun == 0 ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.AccentFg),
                OpenAssetsOrDelivery));
        }

        if (_store.IsLiveConnected && _store.Settings.LanMediaAccelerationEnabled)
        {
            FooterLeft.Children.Add(UiHelpers.HairlineVertical(p, 12));
            FooterLeft.Children.Add(FooterActionButton(
                _store.LanMediaStatusText,
                _store.LanMediaStatusText.Contains("已就绪", StringComparison.Ordinal) ? UiHelpers.Brush(p.Good) : UiHelpers.Brush(p.Muted),
                OpenAssetsOrDelivery));
        }

        if (_updater.HasUpdate && _updater.Manifest != null)
        {
            var updText = _updater.IsForceUpdate
                ? $"必须升级 v{_updater.Manifest.Version}"
                : $"发现新版本 v{_updater.Manifest.Version}";
            FooterRight.Children.Add(FooterActionButton(
                updText,
                _updater.IsForceUpdate ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.AccentFg),
                () => _updater.PresentAvailableUpdate()));
        }
        else
        {
            FooterRight.Children.Add(FooterActionButton(
                $"v{WindowsUpdater.CurrentVersion}",
                UiHelpers.Brush(p.Muted),
                () => _updater.CheckFromUser()));
        }
        FooterRight.Children.Add(FooterActionButton("快捷键", UiHelpers.Brush(p.Sub), () => _store.IsShortcutsOpen = true));
        if (_store.IsLiveConnected)
            FooterRight.Children.Add(FooterActionButton("偏好设置", UiHelpers.Brush(p.Sub), () => _store.OpenSettings(SettingsTab.Workspace)));
    }

    private static Button FooterActionButton(string text, Brush fg, Action onClick)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = text, FontSize = 11.5, Foreground = fg },
            MinHeight = 22,
            Height = 22,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OpenAssetsOrDelivery()
    {
        if (_store.CanAccessModule(OaModule.Assets))
            _store.OpenModule(OaModule.Assets);
        else if (_store.CanAccessModule(OaModule.Delivery))
            _store.OpenModule(OaModule.Delivery);
    }

    private void SwitchOrRebuildActiveView(bool forceRecreate, bool animate = true)
    {
        if (!_store.IsLiveConnected) return;
        var tab = _store.ActiveTab;
        if (!_store.CanAccessModule(tab.Module))
        {
            if (tab.Module != OaModule.Work)
                _store.OpenModule(OaModule.Work);
            return;
        }

        var mod = tab.Module;
        var tabChanged = _lastRenderedTabKey != tab.Key || _lastRenderedModule != mod;

        if (!forceRecreate && !tabChanged && ModuleViewHost.Content != null)
            return;

        if (!forceRecreate && mod == OaModule.Tasks && ModuleViewHost.Content is TaskCenterView existingTaskView)
        {
            _lastRenderedTabKey = tab.Key;
            _lastRenderedModule = mod;
            existingTaskView.RefreshQueueAndDetail();
            return;
        }

        _lastRenderedTabKey = tab.Key;
        _lastRenderedModule = mod;

        UIElement view = mod switch
        {
            OaModule.Work => new HomeWorkbenchView(_store),
            OaModule.Orders => new OrdersLookupView(_store),
            OaModule.Recon => new ReconLookupView(_store),
            OaModule.Goods => new SupplyChainView(_store),
            OaModule.Approve => new ApproveSplitView(_store),
            OaModule.Tasks => new TaskCenterView(_store),
            OaModule.Assets => new AssetWorkbenchView(_store, AssetWorkbenchMode.MaterialLibrary),
            OaModule.Delivery => new AssetWorkbenchView(_store, AssetWorkbenchMode.CustomDelivery),
            OaModule.People => new PersonnelView(_store),
            OaModule.Settle => new SettlementWorkbenchView(_store, Win32WindowHelper.GetHwnd(this)),
            OaModule.Dash => OperationsViews.BuildDashView(_store),
            OaModule.Im => new ImView(_store),
            OaModule.Inbox => OperationsViews.BuildInboxView(_store),
            _ => new HomeWorkbenchView(_store)
        };

        ModuleViewHost.Content = view;
        if (animate && tabChanged)
            MotionHelper.AnimatePageSwitch(view);
    }

    private void ShellGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_inSizeChanged) return;
        var w = e.NewSize.Width;
        if (w <= 0) return;
        _inSizeChanged = true;
        try
        {
            var nextAutoHide = w < 860;
            var nextSearchWidth = w < 720 ? 120.0 : w < 960 ? 180.0 : 280.0;
            if (Math.Abs(SearchTriggerBtn.MinWidth - nextSearchWidth) > 0.5)
            {
                SearchTriggerBtn.MinWidth = nextSearchWidth;
                UiDispatch.Enqueue(_dq, "MainWindow.SearchResizeDrag", UpdateTitleBarDragRegions);
            }

            if (nextAutoHide != _autoHideSidebar)
            {
                _autoHideSidebar = nextAutoHide;
                UpdatePaneVisibility(animate: true);
            }
        }
        finally
        {
            _inSizeChanged = false;
        }
    }

    private void UpdatePaneVisibility(bool animate = false)
    {
        var hideSidebar = _store.IsFocusMode || _store.IsSidebarHidden || _autoHideSidebar;
        ToggleRailBtn.Opacity = hideSidebar ? 0.42 : 1.0;
        ToggleFocusBtn.Opacity = _store.IsFocusMode ? 1.0 : 0.65;

        if (!animate || hideSidebar == _sidebarCurrentlyHidden)
        {
            ApplySidebarColumnState(hideSidebar);
            _sidebarCurrentlyHidden = hideSidebar;
            return;
        }

        _sidebarCurrentlyHidden = hideSidebar;
        if (hideSidebar)
        {
            // 直接折叠列宽并隐藏侧栏，确保内容区立即扩展，绝不残留空白黑柱
            ApplySidebarColumnState(true);
        }
        else
        {
            ApplySidebarColumnState(false);
            MotionHelper.AnimateSidebarShow(SidebarHost);
        }
    }

    private void ApplySidebarColumnState(bool hideSidebar)
    {
        SidebarCol.MinWidth = hideSidebar ? 0 : 180;
        SidebarCol.Width = hideSidebar ? new GridLength(0) : new GridLength(Math.Clamp(_store.Settings.SidebarWidth, 180, 300));
        SplitCol.Width = hideSidebar ? new GridLength(0) : new GridLength(4);
        SidebarHost.Visibility = hideSidebar ? Visibility.Collapsed : Visibility.Visible;
        SidebarSplitter.Visibility = hideSidebar ? Visibility.Collapsed : Visibility.Visible;
        if (!hideSidebar) MotionHelper.ResetVisual(SidebarHost);
    }

    private async Task PickLocalFolderAsync()
    {
        if (!_store.IsLiveConnected) return;
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            picker.SuggestedStartLocation = PickerLocationId.Desktop;
            InitializeWithWindow.Initialize(picker, Win32WindowHelper.GetHwnd(this));

            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            var (valid, skipped) = DriveUploadPlanner.EnumerateLocalFolderRecursive(folder.Path);
            if (valid.Count == 0)
                _store.ShowToast($"「{folder.Name}」目录及子目录内没有可上传的有效文件", "warn");
            else
                _store.QueueLocalCandidatesForUploadAndSubmit(folder.Name, valid, skipped);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("MainWindow.PickLocalFolder", ex);
            _store.ShowToast($"无法读取所选目录：{ex.Message}", "warn");
        }
    }

    private async Task PickLocalFilesAsync()
    {
        if (!_store.IsLiveConnected) return;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add("*");
            picker.SuggestedStartLocation = PickerLocationId.Desktop;
            InitializeWithWindow.Initialize(picker, Win32WindowHelper.GetHwnd(this));

            var files = await picker.PickMultipleFilesAsync();
            if (files == null || files.Count == 0) return;

            var (valid, skipped) = DriveUploadPlanner.EnumerateLocalPaths(files.Select(f => f.Path));
            if (valid.Count == 0)
                _store.ShowToast("所选文件均被系统安全规则过滤", "warn");
            else
                _store.QueueLocalCandidatesForUploadAndSubmit($"本地选取 ({valid.Count} 项)", valid, skipped);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("MainWindow.PickLocalFiles", ex);
            _store.ShowToast($"无法读取所选文件：{ex.Message}", "warn");
        }
    }

    private void OpenOrFocusSettings(SettingsTab tab)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(
                _store,
                _updater,
                tab,
                AppWindow,
                onConcealRequested: () => _store.IsConcealed = true,
                onTestNotifyRequested: () =>
                {
                    var ok = _notifier.ShowNotice("永箔工作台 · 通知测试", "Windows 原生通知已就绪。收到新审稿意见或上传完成时将提醒你。", "inbox");
                    _store.ShowToast(ok ? "已发送 Windows 系统通知" : "系统通知当前不可用", "bell");
                });
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Activate();
            Win32WindowHelper.BringToFront(Win32WindowHelper.GetHwnd(_settingsWindow));
        }
        else
        {
            _settingsWindow.SelectTab(tab);
            _settingsWindow.CenterOnOwner(AppWindow);
            _settingsWindow.Activate();
            Win32WindowHelper.BringToFront(Win32WindowHelper.GetHwnd(_settingsWindow));
        }
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_updater.IsSheetPresented)
        {
            if (_updater.IsForceUpdate)
            {
                e.Handled = true;
                return;
            }
            if (e.Key == VirtualKey.Escape && _updater.CanDismissSheet)
            {
                _updater.DismissSheet();
                e.Handled = true;
                return;
            }
        }

        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

        if (ctrl && (int)e.Key == 188) { OpenOrFocusSettings(SettingsTab.Appearance); e.Handled = true; return; }
        if (ctrl && (int)e.Key == 191) { _store.IsShortcutsOpen = !_store.IsShortcutsOpen; e.Handled = true; return; }
        if (ctrl && ((int)e.Key == 187 || e.Key == VirtualKey.Add)) { _store.Settings.AdjustScale(5); _store.ShowToast($"界面缩放 {_store.Settings.UiScalePercent}%", "text"); e.Handled = true; return; }
        if (ctrl && ((int)e.Key == 189 || e.Key == VirtualKey.Subtract)) { _store.Settings.AdjustScale(-5); _store.ShowToast($"界面缩放 {_store.Settings.UiScalePercent}%", "text"); e.Handled = true; return; }
        if (ctrl && (e.Key == VirtualKey.Number0 || e.Key == VirtualKey.NumberPad0)) { _store.Settings.UiScalePercent = 100; _store.ShowToast("界面缩放已恢复 100%", "text"); e.Handled = true; return; }

        if (_store.IsLiveConnected)
        {
            if (ctrl && !shift && e.Key == VirtualKey.K) { _store.OpenPalette(); e.Handled = true; return; }
            if (ctrl && shift && e.Key == VirtualKey.B) { _store.ToggleSidebar(); e.Handled = true; return; }
            if (ctrl && shift && e.Key == VirtualKey.F) { _store.ToggleFocusMode(); e.Handled = true; return; }
            if (ctrl && !shift && e.Key == VirtualKey.W && _store.Tabs.Count > 1) { _store.CloseActiveTab(); e.Handled = true; return; }
            if (ctrl && e.Key == VirtualKey.Tab && _store.Tabs.Count > 1) { _store.SwitchAdjacentTab(shift ? -1 : +1); e.Handled = true; return; }
            if (ctrl && !shift && e.Key is >= VirtualKey.Number1 and <= VirtualKey.Number9)
            {
                var idx = (int)e.Key - (int)VirtualKey.Number1;
                if (idx >= 0 && idx < OaModuleCatalog.All.Count)
                {
                    var target = OaModuleCatalog.All[idx].Module;
                    if (_store.CanAccessModule(target))
                        _store.OpenModule(target);
                    e.Handled = true;
                    return;
                }
            }

            // 审批分栏键盘流（↑↓ 切换 · A 通过 · R 退回）
            var anyOverlay = _store.IsPaletteOpen || _store.IsProfileOpen || _store.IsGuideOpen || _store.IsShortcutsOpen || _store.IsLoginOpen || _store.Lightbox != null || _store.IsConcealed;
            var inTextInput = e.OriginalSource is TextBox or PasswordBox or RichEditBox;
            if (!ctrl && !shift && !anyOverlay && !inTextInput
                && ModuleViewHost.Content is ApproveSplitView approveView
                && e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.A or VirtualKey.R)
            {
                approveView.HandleKeyboardShortcut(e.Key);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == VirtualKey.Escape)
        {
            if (_store.Lightbox != null) { _store.CloseLightbox(); e.Handled = true; return; }
            if (_store.IsProfileOpen) { _store.CloseProfile(); e.Handled = true; return; }
            if (_store.IsLoginOpen && !_store.IsConnecting) { _store.IsLoginOpen = false; e.Handled = true; return; }
            if (_store.IsPaletteOpen) { _store.ClosePalette(); e.Handled = true; return; }
            if (_store.IsGuideOpen) { _store.IsGuideOpen = false; e.Handled = true; return; }
            if (_store.IsShortcutsOpen) { _store.IsShortcutsOpen = false; e.Handled = true; return; }
            if (_store.IsConcealed) { _store.IsConcealed = false; e.Handled = true; return; }
            if (_store.IsFocusMode) { _store.IsFocusMode = false; e.Handled = true; return; }
        }
    }

    private void OnToggleRail(object sender, RoutedEventArgs e) => _store.ToggleSidebar();
    private void OnToggleFocus(object sender, RoutedEventArgs e) => _store.ToggleFocusMode();
    private void OnOpenCommandPalette(object sender, RoutedEventArgs e) => _store.OpenPalette();
    private void OnOpenInbox(object sender, RoutedEventArgs e) => _store.OpenModule(OaModule.Inbox);
}
