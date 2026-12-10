using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>同一套三栏文件管理器挂到两个模块上时的界面模式。</summary>
public enum AssetWorkbenchMode
{
    /// <summary>成品素材库，挂在 <see cref="OaModule.Assets"/>。</summary>
    MaterialLibrary,
    /// <summary>定制交稿台，挂在 <see cref="OaModule.Delivery"/>。</summary>
    CustomDelivery
}

/// <summary>
/// 三栏桌面文件管理器：左侧目录、中间缩略图网格/列表、右侧详情与传输中心。
/// <see cref="AssetWorkbenchMode.MaterialLibrary"/> 只浏览成品素材；
/// <see cref="AssetWorkbenchMode.CustomDelivery"/> 保留交稿目录、上传与台账。
/// </summary>
public sealed class AssetWorkbenchView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly AssetWorkbenchMode _mode;
    private readonly DispatcherQueue _dq;

    // ---- 三栏宿主 ----
    private readonly Border _sidebarHost = new();
    private readonly Grid _centerHost = new();
    private readonly Border _detailHost = new();
    private StackPanel? _transferItemsStack;

    // ---- 视图状态 ----
    private TextBlock? _dockSummaryText;
    private string _dockTab = "upload"; // upload | download
    private string _viewMode = "grid"; // grid | list
    private string _rightPanelMode = "transfer"; // transfer | detail
    private bool _rightPanelOpen; // 默认收起右侧面板，让中间文件浏览区最大化展示
    private bool _stacked; // 窄屏单栏回退

    // ---- 右侧检查器选中状态 ----
    private WorkbenchDriveFileFullDto? _inspectedDriveFile;
    private SystemAssetRowDto? _inspectedMaterial;
    private ClientMaterialRowDto? _inspectedClientMaterial;

    // ---- 缩略图异步加载 ----
    private readonly List<(Image Img, WorkbenchDriveFileFullDto File)> _pendingDriveThumbs = [];
    private readonly List<(Image Img, SystemAssetRowDto Material)> _pendingMaterialThumbs = [];
    private readonly List<(Image Img, ClientMaterialRowDto ClientMat)> _pendingClientMaterialThumbs = [];
    private readonly List<(Image Img, string Url)> _pendingUrlThumbs = [];
    private CancellationTokenSource? _thumbCts;
    private double _centerContentWidth = 600;

    // ---- 布局常量 ----
    private const double SidebarWidth = 236;
    private const double DetailPanelWidth = 340;
    private const double CardW = 162;
    private const double CardH = 184;
    private const double CardGap = 8;
    private const double ThumbH = 114;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    private int _lastGridCols = 3;
    private bool _rebuildQueued;
    private readonly DispatcherQueueTimer _resizeDebounceTimer;

    private void CancelAndDisposeThumbCts()
    {
        var old = Interlocked.Exchange(ref _thumbCts, null);
        if (old != null)
        {
            try { old.Cancel(); } catch { }
            try { old.Dispose(); } catch { }
        }
    }

    private void ClearPendingThumbs()
    {
        _pendingDriveThumbs.Clear();
        _pendingMaterialThumbs.Clear();
        _pendingClientMaterialThumbs.Clear();
        _pendingUrlThumbs.Clear();
    }

    private static bool IsDescendantOf(DependencyObject? child, DependencyObject ancestor)
    {
        var cur = child;
        while (cur != null)
        {
            if (ReferenceEquals(cur, ancestor)) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        _dq.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        });
    }

    private void ScheduleResizeRebuild()
    {
        _resizeDebounceTimer.Stop();
        _resizeDebounceTimer.Start();
    }

    public AssetWorkbenchView(WorkspaceStore store, AssetWorkbenchMode mode = AssetWorkbenchMode.MaterialLibrary)
    {
        _store = store;
        _mode = mode;
        _dq = DispatcherQueue.GetForCurrentThread();
        _resizeDebounceTimer = _dq.CreateTimer();
        _resizeDebounceTimer.Interval = TimeSpan.FromMilliseconds(160);
        _resizeDebounceTimer.IsRepeating = false;
        _resizeDebounceTimer.Tick += (_, _) => QueueRebuild();

        SizeChanged += (_, e) =>
        {
            var nextStacked = e.NewSize.Width > 0 && e.NewSize.Width < 820;
            if (nextStacked != _stacked)
            {
                _stacked = nextStacked;
                ScheduleResizeRebuild();
            }
        };

        _centerHost.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0) return;
            var widthChanged = Math.Abs(e.NewSize.Width - _centerContentWidth) >= 12;
            _centerContentWidth = e.NewSize.Width;
            if (!widthChanged) return;
            if (_store.AssetsActiveTab == "drive" && _viewMode == "grid")
            {
                var nextCols = ComputeGridCols(_centerContentWidth);
                if (nextCols != _lastGridCols)
                {
                    _lastGridCols = nextCols;
                    // 拖拽窗口缩放过程中不打断 GPU 硬件等比缩放，停顿/松手 160ms 后一次性对齐网格列数
                    ScheduleResizeRebuild();
                }
            }
        };

        _store.UploadsTicked += OnTransferTicked;
        _store.DownloadsTicked += OnTransferTicked;
        _store.MonthRolloverConfirmRequested += OnMonthRolloverRequested;
        Unloaded += (_, _) =>
        {
            _resizeDebounceTimer.Stop();
            CancelAndDisposeThumbCts();
            ClearPendingThumbs();
            ClearInspection();
            _store.UploadsTicked -= OnTransferTicked;
            _store.DownloadsTicked -= OnTransferTicked;
            _store.MonthRolloverConfirmRequested -= OnMonthRolloverRequested;
        };

        Rebuild();
    }

    private static int ComputeGridCols(double width) => Math.Max(1, (int)((width - 40 + CardGap) / (CardW + CardGap)));

    private bool CanGovernClientMaterials =>
        string.Equals(_store.GetAppAccessLevel(AppGrantCodes.MaterialLibrary), AppGrantLevels.Manage, StringComparison.OrdinalIgnoreCase)
        || _store.CanPublishClientMaterials;

    /// <summary>
    /// 把共享 Tab/分区收回到当前模式。状态有变化时推迟到本轮布局结束后刷新一次。
    /// </summary>
    private void NormalizeModeToSurface()
    {
        var tab = _store.AssetsActiveTab;
        var zone = _store.AssetsDriveZone;
        if (_mode == AssetWorkbenchMode.MaterialLibrary)
            _store.EnsureMaterialLibraryMode();
        else
            _store.EnsureCustomDeliveryMode();
        if (string.Equals(tab, _store.AssetsActiveTab, StringComparison.Ordinal)
            && string.Equals(zone, _store.AssetsDriveZone, StringComparison.Ordinal))
            return;
        _dq.TryEnqueue(() => _ = _store.RefreshActiveAssetsTabAsync());
    }

    private void ActivateLibraryDriveZone(string zone)
    {
        _store.SetAssetsDriveZone(zone);
        _store.SetAssetsActiveTab("drive");
    }

    private void OnTransferTicked() => UiDispatch.Run(_dq, "AssetWorkbenchView.RefreshTransferList", RefreshTransferList);

    private void OnMonthRolloverRequested(string expectedMonth, List<UploadedSessionItem> sessions, string? diff, string? orderNo, string? notes)
    {
        UiDispatch.Run(_dq, "AssetWorkbenchView.MonthRollover", () =>
        {
            if (XamlRoot != null)
                _ = AssetWorkbenchDialogs.ShowMonthRolloverConfirmAsync(_store, XamlRoot, expectedMonth, sessions, diff, orderNo, notes);
        });
    }

    // =========================================================================
    // 主布局编排
    // =========================================================================
    public void Rebuild()
    {
        NormalizeModeToSurface();
        CancelAndDisposeThumbCts();
        ClearPendingThumbs();
        _lastGridCols = ComputeGridCols(_centerContentWidth);

        var p = _store.Settings.CurrentPalette;
        _sidebarHost.Child = null;
        _detailHost.Child = null;
        _transferItemsStack = null;
        _dockSummaryText = null;
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();

        if (_stacked)
        {
            // 窄屏：传统 2 行布局
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(280) });
            BuildCenterPanel(p);
            BuildTransferDock(p);
            Grid.SetColumn(_centerHost, 0);
            Grid.SetColumn(_detailHost, 0);
            Grid.SetRow(_centerHost, 0);
            Grid.SetRow(_detailHost, 1);
            Children.Add(_centerHost);
            Children.Add(_detailHost);
        }
        else
        {
            // 宽屏三栏：侧栏 + 中间内容 + 可折叠右侧面板
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SidebarWidth) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (_rightPanelOpen)
                ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            BuildSidebar(p);
            BuildCenterPanel(p);

            Grid.SetRow(_sidebarHost, 0);
            Grid.SetRow(_centerHost, 0);
            Grid.SetColumn(_sidebarHost, 0);
            Grid.SetColumn(_centerHost, 1);

            Children.Add(_sidebarHost);
            Children.Add(_centerHost);

            if (_rightPanelOpen)
            {
                BuildRightPanel(p);
                Grid.SetRow(_detailHost, 0);
                Grid.SetColumn(_detailHost, 2);
                Children.Add(_detailHost);
            }
        }

        // 异步加载缩略图
        _ = LoadPendingThumbnailsAsync();
    }

    // =========================================================================
    // 左侧目录树导航侧栏
    // =========================================================================
    private void BuildSidebar(ThemePalette p)
    {
        var sidebar = new Grid
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 1, 0)
        };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 顶部标题
        var header = new StackPanel { Padding = new Thickness(16, 16, 16, 10), Spacing = 2 };
        header.Children.Add(new TextBlock
        {
            Text = _mode == AssetWorkbenchMode.MaterialLibrary ? "成品素材库" : "定制交稿台",
            FontSize = S(17),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        sidebar.Children.Add(header);

        // 导航项：两个模式各只保留自己的入口，避免成品库和交稿台混在同一棵树里
        var nav = new StackPanel { Spacing = 2, Padding = new Thickness(8, 0, 8, 12) };

        if (_mode == AssetWorkbenchMode.MaterialLibrary)
        {
            nav.Children.Add(SidebarItem("box", "SKU 成品库", p, 0,
                _store.AssetsActiveTab == "sku",
                () => _store.SetAssetsActiveTab("sku")));
            nav.Children.Add(SidebarItem("img", "运营素材", p, 0,
                _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "materials",
                () => ActivateLibraryDriveZone("materials")));
            nav.Children.Add(SidebarItem("globe", "客户端发布素材", p, 0,
                _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "client_materials",
                () => ActivateLibraryDriveZone("client_materials")));
            nav.Children.Add(SidebarItem("search", "全站搜索", p, 0,
                _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "overview_search",
                () => ActivateLibraryDriveZone("overview_search")));
        }
        else
        {
            nav.Children.Add(SidebarSectionLabel("交稿目录", p));
            nav.Children.Add(SidebarItem("folder", "全部目录", p, 8,
                _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "upload_dirs" && _store.AssetsBrowseDirectoryId == null && !_store.AssetsBrowseUnassigned,
                () => _store.SetAssetsBrowseDirectory(null, false)));

            foreach (var d in _store.DriveDirectories)
            {
                var capId = d.DirectoryId;
                var active = _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "upload_dirs"
                    && !_store.AssetsBrowseUnassigned && _store.AssetsBrowseDirectoryId == d.DirectoryId;
                nav.Children.Add(SidebarItem("folder", $"{d.Name} ({d.FileCount})", p, 20, active,
                    () => _store.SetAssetsBrowseDirectory(capId, false)));
            }

            nav.Children.Add(SidebarItem("folder", "未归属目录", p, 20,
                _store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "upload_dirs" && _store.AssetsBrowseUnassigned,
                () => _store.SetAssetsBrowseDirectory(null, true)));

            nav.Children.Add(SidebarSectionLabel("交稿与台账", p));
            nav.Children.Add(SidebarItem("upload", "上传交稿", p, 0,
                _store.AssetsActiveTab == "upload",
                () => _store.SetAssetsActiveTab("upload")));
            nav.Children.Add(SidebarItem("doc", "提交单台账", p, 0,
                _store.AssetsActiveTab == "ledger",
                () => _store.SetAssetsActiveTab("ledger")));

            if (_store.CanConfigureUploadDirectories)
            {
                nav.Children.Add(SidebarItem("settings", "目录设置", p, 0,
                    _store.AssetsActiveTab == "dirs",
                    () => _store.SetAssetsActiveTab("dirs")));
            }
        }

        var navScroll = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(navScroll, 1);
        sidebar.Children.Add(navScroll);

        // 底部：内网加速 + 传输状态
        var footer = new StackPanel { Spacing = 4, Padding = new Thickness(8, 8, 8, 10) };
        if (_mode == AssetWorkbenchMode.CustomDelivery && _store.HasAppAccess(AppGrantCodes.PieceworkSettlement))
        {
            footer.Children.Add(SidebarItem("chart", "前往计件与结算 →", p, 0, false,
                () => _store.OpenSettlementForMonth(_store.AssetsLedgerMonth)));
        }
        footer.Children.Add(UiHelpers.HairlineHorizontal(p));

        var lanLabel = _store.LanMediaProbing ? "探测内网中…"
            : (_store.Settings.LanMediaAccelerationEnabled ? $"⚡ {_store.LanMediaStatusText}" : "内网加速：关闭");
        footer.Children.Add(SidebarItem("bolt", lanLabel, p, 0, _store.Settings.LanMediaAccelerationEnabled,
            () => _ = _store.ToggleLanMediaAccelerationAsync()));

        var (upRun, upBad, upDone) = _store.UploadSummary;
        var (dlRun, dlBad, dlDone) = _store.DownloadSummary;
        var transferSummary = $"↑ {upRun}传 {upDone}完  ↓ {dlRun}载 {dlDone}完";
        footer.Children.Add(SidebarItem("tray", transferSummary, p, 0, _rightPanelOpen && _rightPanelMode == "transfer", () =>
        {
            if (_rightPanelOpen && _rightPanelMode == "transfer")
                _rightPanelOpen = false;
            else
            {
                _rightPanelMode = "transfer";
                _rightPanelOpen = true;
            }
            Rebuild();
        }));

        Grid.SetRow(footer, 2);
        sidebar.Children.Add(footer);

        _sidebarHost.Child = sidebar;
    }

    private Button SidebarItem(string icon, string label, ThemePalette p, double indent, bool active, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(UiHelpers.Icon(icon, S(13), UiHelpers.Brush(active ? p.AccentFg : p.Sub)));
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = S(12),
            FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
            Foreground = UiHelpers.Brush(active ? p.AccentFg : p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var btn = new Button
        {
            Content = row,
            Padding = new Thickness(indent + 10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(6),
            Background = active ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            MinHeight = 0
        };
        UiHelpers.ApplySurfaceHover(btn, p, active, transparentWhenIdle: true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static FrameworkElement SidebarSectionLabel(string text, ThemePalette p) => new TextBlock
    {
        Text = text,
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(p.Muted),
        Margin = new Thickness(12, 14, 0, 4)
    };

    // =========================================================================
    // 中间主面板
    // =========================================================================
    private void BuildCenterPanel(ThemePalette p)
    {
        _centerHost.Children.Clear();
        _centerHost.RowDefinitions.Clear();
        _centerHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // toolbar
        _centerHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // content
        _centerHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // status bar

        var root = new StackPanel { Spacing = 10, Padding = new Thickness(20, 14, 20, 24) };

        // 窄屏模式补全标签栏
        if (_stacked) BuildStackedTabBar(root, p);

        var bannerCard = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Assets), p, S(12),
            onRetry: () => _ = _store.RefreshUnifiedAssetsWorkbenchAsync(force: true));
        if (bannerCard != null) root.Children.Add(bannerCard);

        switch (_store.AssetsActiveTab)
        {
            case "sku": BuildSkuContent(root, p); break;
            case "drive": BuildDriveContent(root, p); break;
            case "upload": BuildUploadContent(root, p); break;
            case "ledger": BuildLedgerContent(root, p); break;
            case "dirs": BuildDirectorySettingsContent(root, p); break;
        }

        var centerScroller = new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(centerScroller, 1);
        _centerHost.Children.Add(centerScroller);

        // 工具栏
        BuildCenterToolbar(p);

        // 状态栏
        BuildStatusBar(p);
    }

    private void BuildStackedTabBar(StackPanel root, ThemePalette p)
    {
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var tabs = _mode == AssetWorkbenchMode.MaterialLibrary
            ? new List<(string Key, string Label)> { ("sku", "SKU 成品库"), ("drive", "素材") }
            : new List<(string Key, string Label)> { ("drive", "交稿目录"), ("upload", "上传交稿"), ("ledger", "提交单台账") };
        if (_mode == AssetWorkbenchMode.CustomDelivery && _store.CanConfigureUploadDirectories)
            tabs.Add(("dirs", "目录设置"));
        foreach (var (key, label) in tabs)
        {
            var cap = key;
            tabRow.Children.Add(UiHelpers.QuietButton(label, p, S(12), _store.AssetsActiveTab == key,
                () =>
                {
                    if (_mode == AssetWorkbenchMode.MaterialLibrary && cap == "drive"
                        && _store.AssetsDriveZone is not ("materials" or "client_materials" or "overview_search"))
                        ActivateLibraryDriveZone("materials");
                    else
                        _store.SetAssetsActiveTab(cap);
                }));
        }
        root.Children.Add(tabRow);
    }

    // =========================================================================
    // 中间顶部工具栏（面包屑 + 搜索 + 视图切换 + 操作）
    // =========================================================================
    private void BuildCenterToolbar(ThemePalette p)
    {
        var toolbarStack = new StackPanel
        {
            Spacing = 8,
            Padding = new Thickness(20, 10, 20, 10),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };

        // 第 1 行：完整面包屑路径 + 右侧主要操作按钮
        var topRow = new Grid { ColumnSpacing = 12 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var crumbScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center,
            Content = BuildBreadcrumbs(p)
        };
        topRow.Children.Add(crumbScroll);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (_mode != AssetWorkbenchMode.MaterialLibrary)
        {
            actions.Children.Add(UiHelpers.PrimaryButton("上传文件夹", p, S(11.5), () => _store.RequestLocalFolderPick()));
            actions.Children.Add(UiHelpers.QuietButton("选文件", p, S(11.5), false, () => _store.RequestLocalFilesPick()));
        }
        actions.Children.Add(UiHelpers.QuietButton("刷新", p, S(11.5), false, () => _ = _store.RefreshUnifiedAssetsWorkbenchAsync(force: true)));
        Grid.SetColumn(actions, 1);
        topRow.Children.Add(actions);
        toolbarStack.Children.Add(topRow);

        // 第 2 行：搜索框 + 视图切换 + 右侧检查/传输面板开关
        var subRow = new Grid { ColumnSpacing = 8 };
        subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchBox = new TextBox
        {
            PlaceholderText = _store.AssetsActiveTab == "sku" ? "搜索 SKU 编码、商品名称或任务号…" : "搜索文件名、单号或关键字，按回车检索…",
            Text = _store.AssetsActiveTab == "sku" ? _store.AssetsSkuQuery : _store.AssetsSearchQuery,
            MaxWidth = 380,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            if (_store.AssetsActiveTab == "sku") _store.AssetsSkuQuery = searchBox.Text.Trim();
            else _store.AssetsSearchQuery = searchBox.Text.Trim();
            _ = _store.RefreshActiveAssetsTabAsync();
        };
        subRow.Children.Add(searchBox);

        var viewControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (_store.AssetsActiveTab == "drive")
        {
            viewControls.Children.Add(UiHelpers.QuietButton(_viewMode == "grid" ? "网格" : "列表", p, S(11), true,
                () => { _viewMode = _viewMode == "grid" ? "list" : "grid"; Rebuild(); }));
        }
        var transferTotal = _store.Uploads.Count + _store.Downloads.Count;
        var panelBtnLabel = _rightPanelOpen ? "收起右栏" : (transferTotal > 0 ? $"传输中心 ({transferTotal})" : "传输 / 详情");
        viewControls.Children.Add(UiHelpers.QuietButton(panelBtnLabel, p, S(11), _rightPanelOpen, () =>
        {
            _rightPanelOpen = !_rightPanelOpen;
            Rebuild();
        }));
        Grid.SetColumn(viewControls, 1);
        subRow.Children.Add(viewControls);
        toolbarStack.Children.Add(subRow);

        Grid.SetRow(toolbarStack, 0);
        _centerHost.Children.Add(toolbarStack);
    }

    private FrameworkElement BuildBreadcrumbs(ThemePalette p)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };

        string rootLabel = _store.AssetsActiveTab switch
        {
            "sku" => "SKU 成品库",
            "upload" => "上传交稿",
            "ledger" => "提交单台账",
            "dirs" => "目录设置",
            _ => _store.AssetsDriveZone switch
            {
                "materials" => "运营素材",
                "client_materials" => "客户端发布素材",
                "overview_search" => "全站搜索",
                _ => "交稿目录"
            }
        };
        row.Children.Add(BreadcrumbSegment(rootLabel, p, true));

        // 目录 / 子目录面包屑（仅限网盘与运营素材区）
        if (_store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "upload_dirs")
        {
            if (_store.AssetsBrowseDirectoryId != null)
            {
                var dirName = _store.DriveDirectories.FirstOrDefault(d => d.DirectoryId == _store.AssetsBrowseDirectoryId)?.Name ?? "目录";
                row.Children.Add(CrumbArrow(p));
                row.Children.Add(BreadcrumbSegment(dirName, p, string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath),
                    () => { _store.NavigateDriveFolder(""); }));
            }
            if (!string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath))
            {
                var parts = _store.AssetsDriveFolderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    var subPath = string.Join("/", parts.Take(i + 1));
                    var isLast = i == parts.Length - 1;
                    row.Children.Add(CrumbArrow(p));
                    row.Children.Add(BreadcrumbSegment(parts[i], p, isLast, () => _store.NavigateDriveFolder(subPath)));
                }
            }
        }
        else if (_store.AssetsActiveTab == "drive" && _store.AssetsDriveZone == "materials" && !string.IsNullOrWhiteSpace(_store.AssetsMaterialPath))
        {
            var parts = _store.AssetsMaterialPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                var subPath = string.Join("/", parts.Take(i + 1));
                var isLast = i == parts.Length - 1;
                row.Children.Add(CrumbArrow(p));
                row.Children.Add(BreadcrumbSegment(parts[i], p, isLast, () => _store.NavigateMaterialFolder(subPath)));
            }
        }

        return row;
    }

    private FrameworkElement BreadcrumbSegment(string text, ThemePalette p, bool isCurrent, Action? onClick = null)
    {
        if (isCurrent)
            return new TextBlock
            {
                Text = text,
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            };

        var btn = UiHelpers.GhostButton(text, p, S(12.5), onClick);
        btn.Padding = new Thickness(4, 2, 4, 2);
        btn.MinHeight = 0;
        return btn;
    }

    private static FrameworkElement CrumbArrow(ThemePalette p) => new TextBlock
    {
        Text = IconGlyphs.FromSymbol("chevron.right"),
        FontFamily = FontCatalog.IconFont,
        FontSize = 10,
        Foreground = UiHelpers.Brush(p.Muted),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(2, 0, 2, 0)
    };

    private void BuildStatusBar(ThemePalette p)
    {
        if (_store.AssetsActiveTab != "drive") return;

        int fileCount = 0;
        long totalBytes = 0;
        if (_store.AssetsDriveZone == "upload_dirs")
        {
            fileCount = _store.DriveFilesFull.Count;
            totalBytes = _store.DriveFilesFull.Sum(f => f.FileSize);
        }
        else if (_store.AssetsDriveZone == "materials")
        {
            fileCount = _store.MaterialFiles.Count;
        }
        else if (_store.AssetsDriveZone == "client_materials")
        {
            fileCount = _store.ClientMaterials.Count;
        }

        if (fileCount == 0) return;

        var statusText = totalBytes > 0
            ? $"{fileCount} 个文件 · 总计 {WorkspaceStore.FormatBytes(totalBytes)}"
            : $"{fileCount} 个项目";

        var statusBar = new Border
        {
            Padding = new Thickness(20, 6, 20, 6),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new TextBlock { Text = statusText, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) }
        };
        Grid.SetRow(statusBar, 2);
        _centerHost.Children.Add(statusBar);
    }

    // =========================================================================
    // Drive 分区内容（网盘 / 运营素材 / 客户端素材 / 搜索）
    // =========================================================================
    private void BuildDriveContent(StackPanel root, ThemePalette p)
    {
        // 窄屏成品库没有侧栏，用分区条在三个素材区之间切换。交稿台只有交稿目录，不再露出成品库分区。
        if (_stacked && _mode == AssetWorkbenchMode.MaterialLibrary)
        {
            var zoneRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var (zk, zl) in new[] { ("materials", "运营素材"), ("client_materials", "客户端发布素材"), ("overview_search", "全站搜索") })
            {
                var cap = zk;
                zoneRow.Children.Add(UiHelpers.QuietButton(zl, p, S(11.5), _store.AssetsDriveZone == zk,
                    () => ActivateLibraryDriveZone(cap)));
            }
            root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = zoneRow });
        }

        switch (_store.AssetsDriveZone)
        {
            case "upload_dirs":
                BuildDriveFileBrowser(root, p);
                break;
            case "materials":
                BuildMaterialsBrowser(root, p);
                break;
            case "client_materials":
                BuildClientMaterialsBrowser(root, p);
                break;
            case "overview_search":
                BuildOverviewSearch(root, p);
                break;
        }
    }

    // ---- 网盘文件浏览器 ----
    private void BuildDriveFileBrowser(StackPanel root, ThemePalette p)
    {
        // 「全部目录」根目录且无搜索词：展示大号上传目录文件夹网格（秒开，类似 Windows「此电脑」）
        if (_store.AssetsBrowseDirectoryId == null
            && !_store.AssetsBrowseUnassigned
            && string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath)
            && string.IsNullOrWhiteSpace(_store.AssetsSearchQuery))
        {
            BuildDriveRootDirectoryOverview(root, p);
            return;
        }

        // 返回上级栏
        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (!string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath))
        {
            filterRow.Children.Add(UiHelpers.QuietButton("↑ 返回上级", p, S(11.5), false, () =>
            {
                var idx = _store.AssetsDriveFolderPath.LastIndexOf('/');
                _store.NavigateDriveFolder(idx > 0 ? _store.AssetsDriveFolderPath[..idx] : "");
            }));
        }
        else if (_store.AssetsBrowseDirectoryId != null || _store.AssetsBrowseUnassigned)
        {
            filterRow.Children.Add(UiHelpers.QuietButton("↑ 全部目录", p, S(11.5), false, () => _store.SetAssetsBrowseDirectory(null, false)));
        }
        if (filterRow.Children.Count > 0)
            root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filterRow });

        // 批量操作条
        if (_store.SelectedDriveFileIds.Count > 0)
            BuildBatchBar(root, p);

        // 子文件夹卡片
        if (_store.DriveFolders.Count > 0)
            BuildFolderCards(root, _store.DriveFolders, p, path => _store.NavigateDriveFolder(path));

        // 文件列表或网格
        if (_store.DriveFilesFull.Count == 0)
        {
            root.Children.Add(EmptyHint("当前目录下暂无文件，可切换到「上传交稿」或点击顶部「上传文件夹」。", p));
            return;
        }

        if (_viewMode == "grid")
            BuildDriveFileGrid(root, p);
        else
            BuildDriveFileList(root, p);
    }

    private void BuildDriveRootDirectoryOverview(StackPanel root, ThemePalette p)
    {
        if (_store.DriveDirectories.Count == 0)
        {
            root.Children.Add(EmptyHint("正在同步目录列表，或暂无可访问的素材目录。", p));
            return;
        }

        var items = new List<(string Name, string Sub, Action OnOpen)>();
        foreach (var d in _store.DriveDirectories)
        {
            var capId = d.DirectoryId;
            items.Add((d.Name, $"{d.FileCount:N0} 个文件", () => _store.SetAssetsBrowseDirectory(capId, false)));
        }
        items.Add(("未归属目录", "查看未分配目录的文件", () => _store.SetAssetsBrowseDirectory(null, true)));

        var cols = Math.Max(2, Math.Min(4, (int)((_centerContentWidth - 40 + 12) / 210)));
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var totalRows = (int)Math.Ceiling((double)items.Count / cols);
        for (int r = 0; r < totalRows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < items.Count; i++)
        {
            var (name, sub, onOpen) = items[i];
            var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Padding = new Thickness(16, 16, 16, 16) };
            var iconBadge = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(10),
                Background = UiHelpers.Brush(p.AccentSoft),
                Child = UiHelpers.Icon("folder", S(22), UiHelpers.Brush(p.AccentFg))
            };
            inner.Children.Add(iconBadge);

            var textCol = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            textCol.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textCol.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            inner.Children.Add(textCol);

            var btn = new Button
            {
                Content = inner,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            UiHelpers.ApplySurfaceHover(btn, p, false, p.Card, bordered: true);
            btn.Click += (_, _) => onOpen();

            Grid.SetColumn(btn, i % cols);
            Grid.SetRow(btn, i / cols);
            grid.Children.Add(btn);
        }

        root.Children.Add(grid);
    }

    private void BuildBatchBar(StackPanel root, ThemePalette p)
    {
        var bar = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 14, 8),
            Background = UiHelpers.Brush(p.AccentSoft),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1)
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new TextBlock
        {
            Text = $"已选 {_store.SelectedDriveFileIds.Count} 项",
            FontSize = S(12.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.AccentFg),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(UiHelpers.PrimaryButton("批量下载", p, S(11.5), () => _ = _store.BatchDownloadSelectedDriveFilesAsync()));
        row.Children.Add(UiHelpers.QuietButton("批量移动", p, S(11.5), false, () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchMoveDialogAsync(_store, XamlRoot, _store.SelectedDriveFileIds.ToList());
        }));
        row.Children.Add(UiHelpers.DangerButton("批量删除", p, S(11.5), () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchDeleteDialogAsync(_store, XamlRoot, _store.SelectedDriveFileIds.ToList());
        }));
        row.Children.Add(UiHelpers.GhostButton("取消选择", p, S(11), () => _store.ClearDriveSelection()));
        bar.Child = row;
        root.Children.Add(bar);
    }

    private void BuildFolderCards(StackPanel root, List<WorkbenchDriveFolderDto> folders, ThemePalette p, Action<string> onNavigate)
    {
        var wrap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var folder in folders.Take(30))
        {
            var capPath = folder.Path;
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                MinWidth = 140,
                MaxWidth = 220
            };
            var col = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            col.Children.Add(UiHelpers.Icon("folder", S(22), UiHelpers.Brush(p.Accent)));
            var info = new StackPanel { Spacing = 1 };
            info.Children.Add(new TextBlock
            {
                Text = folder.Name,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 140
            });
            info.Children.Add(new TextBlock { Text = $"{folder.FileCount} 项", FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted) });
            col.Children.Add(info);
            card.Child = col;

            var btn = new Button
            {
                Content = card,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10)
            };
            UiHelpers.ApplySurfaceHover(btn, p, false, transparentWhenIdle: true);
            btn.Click += (_, _) => onNavigate(capPath);
            wrap.Children.Add(btn);
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap });
    }

    private void BuildMaterialFolderCards(StackPanel root, List<MaterialFolderRowDto> folders, ThemePalette p)
    {
        var wrap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var folder in folders.Take(30))
        {
            var capPath = folder.Path;
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                MinWidth = 140,
                MaxWidth = 220
            };
            var col = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            col.Children.Add(UiHelpers.Icon("folder", S(22), UiHelpers.Brush(p.Accent)));
            var info = new StackPanel { Spacing = 1 };
            info.Children.Add(new TextBlock
            {
                Text = folder.Name,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 140
            });
            info.Children.Add(new TextBlock { Text = $"{folder.FileCount} 项", FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted) });
            col.Children.Add(info);
            card.Child = col;

            var btn = new Button
            {
                Content = card,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10)
            };
            UiHelpers.ApplySurfaceHover(btn, p, false, transparentWhenIdle: true);
            btn.Click += (_, _) => _store.NavigateMaterialFolder(capPath);
            wrap.Children.Add(btn);
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap });
    }

    // =========================================================================
    // 文件缩略图网格（核心重写）
    // =========================================================================
    private void BuildDriveFileGrid(StackPanel root, ThemePalette p)
    {
        var cols = ComputeGridCols(_centerContentWidth);
        _lastGridCols = cols;
        var grid = new Grid { ColumnSpacing = CardGap, RowSpacing = CardGap };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var files = _store.DriveFilesFull;
        var totalRows = (int)Math.Ceiling((double)files.Count / cols);
        for (int r = 0; r < totalRows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            var card = BuildDriveFileThumbnailCard(f, p);
            Grid.SetColumn(card, i % cols);
            Grid.SetRow(card, i / cols);
            grid.Children.Add(card);
        }

        root.Children.Add(grid);
    }

    private FrameworkElement BuildDriveFileThumbnailCard(WorkbenchDriveFileFullDto file, ThemePalette p)
    {
        var cap = file;
        var isSelected = _store.SelectedDriveFileIds.Contains(file.Id);
        var isInspected = _inspectedDriveFile?.Id == file.Id;

        // 缩略图区域
        var thumbArea = new Grid { Height = ThumbH };
        thumbArea.Children.Add(BuildFileThumbnail(file, p));

        // 左上角复选框
        var chk = new CheckBox
        {
            IsChecked = isSelected,
            MinWidth = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 6, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        chk.Click += (_, _) => _store.ToggleSelectDriveFile(cap.Id);
        thumbArea.Children.Add(chk);

        // 右下角文件类型标签
        var (typeLabel, typeBg) = GetFileTypeVisual(file.OriginalFilename);
        var typeBadge = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1.5, 5, 1.5),
            Background = UiHelpers.Brush(180, typeBg.R, typeBg.G, typeBg.B),
            Margin = new Thickness(0, 0, 6, 6),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new TextBlock
            {
                Text = typeLabel,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Colors.White)
            }
        };
        thumbArea.Children.Add(typeBadge);

        // 信息区域
        var infoArea = new StackPanel { Spacing = 2, Padding = new Thickness(8, 6, 8, 8) };
        infoArea.Children.Add(new TextBlock
        {
            Text = file.EffectiveName,
            FontSize = S(11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap
        });
        infoArea.Children.Add(new TextBlock
        {
            Text = $"{WorkspaceStore.FormatBytes(file.FileSize)} · {file.OwnerName ?? ""}",
            FontSize = S(10),
            Foreground = UiHelpers.Brush(p.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        // 组装卡片
        var cardInner = new StackPanel();
        cardInner.Children.Add(thumbArea);
        cardInner.Children.Add(infoArea);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = isInspected ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Card),
            BorderBrush = isInspected ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = cardInner
        };

        // 左键点击打开详情检查器（忽略点击勾选框）；双击直接进入客户端原生预览/播放
        card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed
                && !IsDescendantOf(e.OriginalSource as DependencyObject, chk))
            {
                InspectDriveFile(cap);
            }
        };
        card.DoubleTapped += (_, e) =>
        {
            if (!IsDescendantOf(e.OriginalSource as DependencyObject, chk))
                OpenDriveFileNativePreview(cap);
        };

        // 右键上下文菜单
        card.ContextFlyout = BuildDriveFileContextMenu(cap, p);

        return card;
    }

    private FrameworkElement BuildFileThumbnail(WorkbenchDriveFileFullDto file, ThemePalette p)
    {
        // 尝试缓存命中
        if (_store.TryGetCachedDriveThumb(file.Id, out var cached) && cached != null)
        {
            var img = new Image { Stretch = Stretch.UniformToFill };
            img.SetValue(FrameworkElement.TagProperty, "thumb_loaded");
            _ = SetImageBytesAsync(img, cached);
            return new Border
            {
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Child = img
            };
        }

        // 未缓存——生成占位符并加入懒加载队列
        var (typeLabel, typeBg) = GetFileTypeVisual(file.OriginalFilename);
        var placeholder = new Grid
        {
            Background = UiHelpers.Brush(28, typeBg.R, typeBg.G, typeBg.B)
        };
        var phIcon = UiHelpers.Icon(GetFileTypeIcon(file.OriginalFilename), S(32),
            UiHelpers.Brush(80, typeBg.R, typeBg.G, typeBg.B));
        phIcon.HorizontalAlignment = HorizontalAlignment.Center;
        phIcon.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Children.Add(phIcon);

        // 如果可加载缩略图，放入待加载列表
        if (WorkspaceStore.CanAttemptDriveThumb(file))
        {
            var imgOverlay = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
            placeholder.Children.Add(imgOverlay);
            _pendingDriveThumbs.Add((imgOverlay, file));
        }

        return new Border
        {
            CornerRadius = new CornerRadius(10, 10, 0, 0),
            Child = placeholder
        };
    }

    // =========================================================================
    // 文件列表视图（表格式）
    // =========================================================================
    private void BuildDriveFileList(StackPanel root, ThemePalette p)
    {
        var table = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.DriveFilesFull.Count; i++)
        {
            var f = _store.DriveFilesFull[i];
            var cap = f;
            var isInspected = _inspectedDriveFile?.Id == f.Id;

            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 8, 12, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // checkbox
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // mini thumb
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // name + meta
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // size
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // QC status
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // actions

            if (isInspected) row.Background = UiHelpers.Brush(p.AccentSoft);

            var chk = new CheckBox { IsChecked = _store.SelectedDriveFileIds.Contains(f.Id), MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            chk.Click += (_, _) => _store.ToggleSelectDriveFile(cap.Id);
            row.Children.Add(chk);

            // 迷你缩略图 (36x36)
            var miniThumb = BuildMiniThumb(f, 36, p);
            Grid.SetColumn(miniThumb, 1);
            row.Children.Add(miniThumb);

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = f.EffectiveName,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var subMeta = $"{f.UploadDirectoryName} · {f.OwnerName ?? ""} · {f.BusinessMonth}";
            if (!string.IsNullOrWhiteSpace(f.OrderNo)) subMeta += $" · {f.OrderNo}";
            info.Children.Add(new TextBlock { Text = subMeta, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(info, 2);
            row.Children.Add(info);

            var sizeText = new TextBlock
            {
                Text = WorkspaceStore.FormatBytes(f.FileSize),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Sub),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(sizeText, 3);
            row.Children.Add(sizeText);

            var qcPill = UiHelpers.StatusPill(FormatQcStatus(f.QcStatus), p, S(10));
            Grid.SetColumn(qcPill, 4);
            row.Children.Add(qcPill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            ops.Children.Add(UiHelpers.GhostButton("下载", p, S(10.5), () => _ = _store.DownloadDriveFileAsync(cap)));
            Grid.SetColumn(ops, 5);
            row.Children.Add(ops);

            // 点击行打开检查器（忽略点击勾选框）
            row.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed
                    && !IsDescendantOf(e.OriginalSource as DependencyObject, chk))
                    InspectDriveFile(cap);
            };

            row.ContextFlyout = BuildDriveFileContextMenu(cap, p);

            table.Children.Add(new Border
            {
                BorderBrush = i < _store.DriveFilesFull.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.DriveFilesFull.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
    }

    private Border BuildMiniThumb(WorkbenchDriveFileFullDto file, double size, ThemePalette p)
    {
        var (_, typeBg) = GetFileTypeVisual(file.OriginalFilename);
        var container = new Grid { Width = size, Height = size };

        if (_store.TryGetCachedDriveThumb(file.Id, out var cached) && cached != null)
        {
            var img = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size };
            _ = SetImageBytesAsync(img, cached);
            container.Children.Add(img);
        }
        else
        {
            container.Background = UiHelpers.Brush(28, typeBg.R, typeBg.G, typeBg.B);
            var miniIcon = UiHelpers.Icon(GetFileTypeIcon(file.OriginalFilename), 16, UiHelpers.Brush(80, typeBg.R, typeBg.G, typeBg.B));
            miniIcon.HorizontalAlignment = HorizontalAlignment.Center;
            miniIcon.VerticalAlignment = VerticalAlignment.Center;
            container.Children.Add(miniIcon);
        }

        return new Border { CornerRadius = new CornerRadius(6), Child = container };
    }

    // =========================================================================
    // 运营素材浏览器
    // =========================================================================
    private void BuildMaterialsBrowser(StackPanel root, ThemePalette p)
    {
        // 格式筛选
        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (fk, fl) in new[] { ("all", "全部"), ("image", "图片"), ("design", "设计稿"), ("pdf", "PDF"), ("video", "视频"), ("archive", "压缩包") })
        {
            var cap = fk;
            filterRow.Children.Add(UiHelpers.QuietButton(fl, p, S(11), _store.AssetsMaterialFormat == fk, () =>
            {
                _store.AssetsMaterialFormat = cap;
                _ = _store.RefreshActiveAssetsTabAsync();
            }));
        }
        if (!string.IsNullOrWhiteSpace(_store.AssetsMaterialPath))
        {
            filterRow.Children.Add(UiHelpers.QuietButton("↑ 返回上级", p, S(11), false, () =>
            {
                var idx = _store.AssetsMaterialPath.LastIndexOf('/');
                _store.NavigateMaterialFolder(idx > 0 ? _store.AssetsMaterialPath[..idx] : "");
            }));
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filterRow });

        if (_store.MaterialFolders.Count > 0)
            BuildMaterialFolderCards(root, _store.MaterialFolders, p);

        if (_store.MaterialFiles.Count == 0)
        {
            root.Children.Add(EmptyHint("当前分类下暂无运营素材。", p));
            return;
        }

        if (_viewMode == "grid")
            BuildMaterialFileGrid(root, p);
        else
            BuildMaterialFileList(root, p);
    }

    private void BuildMaterialFileGrid(StackPanel root, ThemePalette p)
    {
        var cols = ComputeGridCols(_centerContentWidth);
        _lastGridCols = cols;
        var grid = new Grid { ColumnSpacing = CardGap, RowSpacing = CardGap };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var files = _store.MaterialFiles;
        var totalRows = (int)Math.Ceiling((double)files.Count / cols);
        for (int r = 0; r < totalRows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < files.Count; i++)
        {
            var m = files[i];
            var card = BuildMaterialThumbnailCard(m, p);
            Grid.SetColumn(card, i % cols);
            Grid.SetRow(card, i / cols);
            grid.Children.Add(card);
        }
        root.Children.Add(grid);
    }

    private FrameworkElement BuildMaterialThumbnailCard(SystemAssetRowDto mat, ThemePalette p)
    {
        var cap = mat;
        var isInspected = _inspectedMaterial?.Id == mat.Id;

        var rawTitle = mat.DisplayTitle;
        var cleanTitle = rawTitle.Contains('/') ? rawTitle[(rawTitle.LastIndexOf('/') + 1)..] : rawTitle;
        if (string.IsNullOrWhiteSpace(cleanTitle)) cleanTitle = rawTitle;
        var subLine = !string.IsNullOrWhiteSpace(mat.DisplaySku)
            ? mat.DisplaySku
            : (rawTitle.Contains('/') ? rawTitle[..rawTitle.LastIndexOf('/')] : (mat.SourceLabel ?? ""));

        var effectiveName = !string.IsNullOrWhiteSpace(mat.OriginalFilename)
            ? mat.OriginalFilename!
            : (!string.IsNullOrWhiteSpace(mat.FileName) ? mat.FileName! : cleanTitle);
        var (matTypeLabel, matTypeBg) = GetFileTypeVisual(effectiveName, mat.MimeType);

        // 缩略图区域（统一走二级本地持久化缓存 + 按需调用 PreviewSystemAssetAsync / PreviewExternalAssetAsync）
        var thumbArea = new Grid { Height = ThumbH };
        if (_store.TryGetCachedMaterialThumb(mat, out var cached) && cached != null)
        {
            var img = new Image { Stretch = Stretch.UniformToFill };
            _ = SetImageBytesAsync(img, cached, 320);
            thumbArea.Children.Add(new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Child = img });
        }
        else
        {
            var ph = new Grid { Background = UiHelpers.Brush(28, matTypeBg.R, matTypeBg.G, matTypeBg.B) };
            var matIcon = UiHelpers.Icon(GetFileTypeIcon(effectiveName, mat.MimeType), S(32), UiHelpers.Brush(85, matTypeBg.R, matTypeBg.G, matTypeBg.B));
            matIcon.HorizontalAlignment = HorizontalAlignment.Center;
            matIcon.VerticalAlignment = VerticalAlignment.Center;
            ph.Children.Add(matIcon);

            if (WorkspaceStore.CanAttemptMaterialThumb(mat))
            {
                var imgOverlay = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
                ph.Children.Add(imgOverlay);
                _pendingMaterialThumbs.Add((imgOverlay, mat));
            }
            thumbArea.Children.Add(new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Child = ph });
        }

        thumbArea.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1.5, 5, 1.5),
            Background = UiHelpers.Brush(180, matTypeBg.R, matTypeBg.G, matTypeBg.B),
            Margin = new Thickness(0, 0, 6, 6),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new TextBlock { Text = matTypeLabel, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) }
        });

        var infoArea = new StackPanel { Spacing = 2, Padding = new Thickness(8, 6, 8, 8) };
        infoArea.Children.Add(new TextBlock
        {
            Text = cleanTitle,
            FontSize = S(11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap
        });
        infoArea.Children.Add(new TextBlock
        {
            Text = subLine,
            FontSize = S(10),
            Foreground = UiHelpers.Brush(p.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var cardInner = new StackPanel();
        cardInner.Children.Add(thumbArea);
        cardInner.Children.Add(infoArea);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = isInspected ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Card),
            BorderBrush = isInspected ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = cardInner
        };
        card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) InspectMaterial(cap);
        };
        card.DoubleTapped += (_, _) => OpenMaterialNativePreview(cap);
        return card;
    }

    private void BuildMaterialFileList(StackPanel root, ThemePalette p)
    {
        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.MaterialFiles.Count; i++)
        {
            var m = _store.MaterialFiles[i];
            var cap = m;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = m.DisplayTitle, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock
            {
                Text = $"#{m.Id} · {m.DisplaySku} · {m.SourceLabel ?? m.SourceType ?? "system"} · {m.CreatedByName ?? ""}",
                FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var lanePill = UiHelpers.StatusPill(FormatBusinessLane(m.BusinessLane), p, S(10));
            Grid.SetColumn(lanePill, 1);
            row.Children.Add(lanePill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            ops.Children.Add(UiHelpers.QuietButton("下载原件", p, S(11.5), false, () => _ = _store.DownloadMaterialAssetAsync(cap)));
            Grid.SetColumn(ops, 2);
            row.Children.Add(ops);

            row.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) InspectMaterial(cap);
            };

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.MaterialFiles.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.MaterialFiles.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // 客户端发布素材
    // =========================================================================
    private void BuildClientMaterialsBrowser(StackPanel root, ThemePalette p)
    {
        if (_store.AssetBatchJobs.Count > 0)
        {
            var jobSummary = string.Join("  |  ", _store.AssetBatchJobs.Take(3).Select(j =>
                $"任务 {j.JobId[..Math.Min(8, j.JobId.Length)]}: {j.Status} ({j.ProcessedCount}/{j.TotalCount})"));
            root.Children.Add(UiHelpers.Card(new TextBlock { Text = $"异步任务：{jobSummary}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub) }, p, new Thickness(12, 8, 12, 8)));
        }

        if (_store.ClientMaterials.Count == 0)
        {
            root.Children.Add(EmptyHint("暂无已发布的客户端素材。", p));
            return;
        }

        if (_viewMode == "grid")
        {
            BuildClientMaterialsGrid(root, p);
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.ClientMaterials.Count; i++)
        {
            var m = _store.ClientMaterials[i];
            var cap = m;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(m.Title) ? m.FilenameSnapshot : m.Title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock
            {
                Text = $"#{m.Id} · {m.PrimarySkuCode ?? m.SkuCode ?? ""} · {WorkspaceStore.FormatBytes(m.FileSizeSnapshot)}",
                FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(m.Enabled ? "已上架" : "已下架", p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            ops.Children.Add(UiHelpers.QuietButton("预览", p, S(11.5), false, () => OpenClientMaterialNativePreview(cap)));
            ops.Children.Add(UiHelpers.QuietButton("下载", p, S(11.5), false, () => _ = _store.DownloadClientMaterialAsync(cap)));
            if (CanGovernClientMaterials)
            {
                ops.Children.Add(UiHelpers.QuietButton(m.Enabled ? "下架" : "上架", p, S(11.5), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.AssetResources.UpdateClientMaterialAsync(cap.Id, new { enabled = !cap.Enabled }); _ = _store.RefreshActiveAssetsTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                ops.Children.Add(UiHelpers.QuietButton("移除", p, S(11.5), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.AssetResources.DeleteClientMaterialAsync(cap.Id); _ = _store.RefreshActiveAssetsTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"移除失败：{ex.Message}", "warn"); }
                    });
                }));
            }
            Grid.SetColumn(ops, 2);
            row.Children.Add(ops);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.ClientMaterials.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.ClientMaterials.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    private void BuildClientMaterialsGrid(StackPanel root, ThemePalette p)
    {
        var cols = ComputeGridCols(_centerContentWidth);
        _lastGridCols = cols;
        var grid = new Grid { ColumnSpacing = CardGap, RowSpacing = CardGap };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var files = _store.ClientMaterials;
        var totalRows = (int)Math.Ceiling((double)files.Count / cols);
        for (int r = 0; r < totalRows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < files.Count; i++)
        {
            var m = files[i];
            var cap = m;
            var (typeLabel, typeBg) = GetFileTypeVisual(m.FilenameSnapshot, m.MimeTypeSnapshot);

            var thumbArea = new Grid { Height = ThumbH };
            if (_store.TryGetCachedClientMaterialThumb(m.Id, out var cached) && cached != null)
            {
                var img = new Image { Stretch = Stretch.UniformToFill };
                _ = SetImageBytesAsync(img, cached, 320);
                thumbArea.Children.Add(new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Child = img });
            }
            else
            {
                var ph = new Grid { Background = UiHelpers.Brush(28, typeBg.R, typeBg.G, typeBg.B) };
                var ic = UiHelpers.Icon(GetFileTypeIcon(m.FilenameSnapshot, m.MimeTypeSnapshot), S(32), UiHelpers.Brush(85, typeBg.R, typeBg.G, typeBg.B));
                ic.HorizontalAlignment = HorizontalAlignment.Center;
                ic.VerticalAlignment = VerticalAlignment.Center;
                ph.Children.Add(ic);
                if (WorkspaceStore.CanAttemptClientMaterialThumb(m))
                {
                    var overlay = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
                    ph.Children.Add(overlay);
                    _pendingClientMaterialThumbs.Add((overlay, m));
                }
                thumbArea.Children.Add(new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Child = ph });
            }

            thumbArea.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                Background = UiHelpers.Brush(180, typeBg.R, typeBg.G, typeBg.B),
                Margin = new Thickness(0, 0, 6, 6),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = typeLabel, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) }
            });

            var infoArea = new StackPanel { Spacing = 2, Padding = new Thickness(8, 6, 8, 8) };
            infoArea.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(m.Title) ? m.FilenameSnapshot : m.Title,
                FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap
            });
            infoArea.Children.Add(new TextBlock
            {
                Text = $"{(m.Enabled ? "已上架" : "已下架")} · {WorkspaceStore.FormatBytes(m.FileSizeSnapshot)}",
                FontSize = S(10), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis
            });

            var inner = new StackPanel();
            inner.Children.Add(thumbArea);
            inner.Children.Add(infoArea);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = inner
            };
            card.DoubleTapped += (_, _) => OpenClientMaterialNativePreview(cap);
            card.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed)
                    OpenClientMaterialNativePreview(cap);
            };

            Grid.SetColumn(card, i % cols);
            Grid.SetRow(card, i / cols);
            grid.Children.Add(card);
        }
        root.Children.Add(grid);
    }

    private void OpenClientMaterialNativePreview(ClientMaterialRowDto mat)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var fileName = string.IsNullOrWhiteSpace(mat.FilenameSnapshot) ? mat.Title : mat.FilenameSnapshot;
                var kind = NativeMediaPreviewDialog.DetectKind(fileName, mat.MimeTypeSnapshot, mat.PreviewAvailable);
                string? previewUrl = null;
                string? downloadUrl = null;
                var channel = "云端";

                var cacheKey = $"cm_preview:{mat.Id}";
                var hasDiskCache = kind is NativeMediaPreviewDialog.MediaKind.Image or NativeMediaPreviewDialog.MediaKind.DesignWithPreview or NativeMediaPreviewDialog.MediaKind.Pdf
                    && LocalMediaCache.TryGetPreviewFilePath(cacheKey, out _);

                if (!hasDiskCache)
                {
                    if (kind is NativeMediaPreviewDialog.MediaKind.Video or NativeMediaPreviewDialog.MediaKind.Audio or NativeMediaPreviewDialog.MediaKind.Pdf)
                    {
                        var dl = await _store.Api.AssetResources.DownloadClientMaterialAsync(mat.Id).ConfigureAwait(false);
                        downloadUrl = dl.DownloadUrl;
                        if (dl.UsedLan) channel = "公司内网加速";
                    }
                    else
                    {
                        try
                        {
                            var prev = await _store.Api.AssetResources.PreviewClientMaterialAsync(mat.Id, "preview").ConfigureAwait(false);
                            previewUrl = prev.DownloadUrl;
                            if (prev.UsedLan) channel = "公司内网加速";
                        }
                        catch { }
                    }
                }

                _store.RequestNativePreview(new NativeMediaPreviewRequest(
                    Title: string.IsNullOrWhiteSpace(mat.Title) ? fileName : mat.Title,
                    FileName: fileName,
                    PreviewUrl: previewUrl,
                    DownloadUrl: downloadUrl,
                    MimeType: mat.MimeTypeSnapshot,
                    FileSize: mat.FileSizeSnapshot,
                    DeliveryChannel: channel,
                    ResolveDownloadAsync: async () =>
                    {
                        var dl = await _store.Api.AssetResources.DownloadClientMaterialAsync(mat.Id).ConfigureAwait(false);
                        return (dl.DownloadUrl, string.IsNullOrWhiteSpace(dl.Filename) ? fileName : dl.Filename, dl.FileSize > 0 ? dl.FileSize : mat.FileSizeSnapshot);
                    },
                    CacheKey: cacheKey));
            }
            catch (Exception ex) { _store.ShowToast($"打开预览失败：{ex.Message}", "warn"); }
        });
    }

    // =========================================================================
    // 全站搜索
    // =========================================================================
    private void BuildOverviewSearch(StackPanel root, ThemePalette p)
    {
        if (_store.OverviewSearchResults.Count == 0)
        {
            root.Children.Add(EmptyHint("在工具栏输入关键字并回车，即可跨全站统一检索。", p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.OverviewSearchResults.Count; i++)
        {
            var r = _store.OverviewSearchResults[i];
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = r.Title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock
            {
                Text = $"{r.SourceLabel ?? r.Source} · {r.PrimaryCode} · {r.CreatorName ?? ""} · {r.BusinessMonth ?? ""}",
                FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(r.Status) ? r.Source : r.Status!, p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.OverviewSearchResults.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.OverviewSearchResults.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // SKU 资产库
    // =========================================================================
    private void BuildSkuContent(StackPanel root, ThemePalette p)
    {
        if (_store.AssetSkuGroups.Count == 0)
        {
            root.Children.Add(EmptyHint("暂无匹配的 SKU 资源组，可在工具栏搜索 SKU 编码。", p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AssetSkuGroups.Count; i++)
        {
            var g = _store.AssetSkuGroups[i];
            var cap = g;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var activeRev = g.FinalizedRevision ?? g.WorkingRevision;
            var skuLabel = string.IsNullOrWhiteSpace(g.SkuCode) ? (g.TaskNo ?? $"#{g.Id}") : g.SkuCode!;
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(g.ProductName) ? skuLabel : $"{g.ProductName} · {skuLabel}",
                FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"组 #{g.Id} · 类型：{g.ScopeKind} · 模式：{activeRev?.Mode ?? "single"} · {g.CreatorName ?? "—"}",
                FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var statusPill = UiHelpers.StatusPill(g.FinalizedRevisionId.HasValue ? "已定稿" : (activeRev?.Status ?? "进行中"), p, S(10.5));
            Grid.SetColumn(statusPill, 1);
            row.Children.Add(statusPill);

            var detailBtn = UiHelpers.QuietButton("查看版本", p, S(11.5), _store.SelectedSkuGroupDetail?.Id == g.Id,
                () => _ = _store.LoadSkuGroupDetailAsync(cap.Id));
            Grid.SetColumn(detailBtn, 2);
            row.Children.Add(detailBtn);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AssetSkuGroups.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AssetSkuGroups.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));

        // SKU 详情展开
        if (_store.SelectedSkuGroupDetail is { } detail)
        {
            var dRev = detail.FinalizedRevision ?? detail.WorkingRevision;
            var dTitle = string.IsNullOrWhiteSpace(detail.ProductName) ? (detail.SkuCode ?? $"#{detail.Id}") : $"{detail.ProductName} · {detail.SkuCode}";
            var dStack = new StackPanel { Spacing = 10 };
            dStack.Children.Add(new TextBlock { Text = $"SKU 详情：{dTitle}", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            if (!string.IsNullOrWhiteSpace(detail.SkuCode) && _store.HasAppAccess(AppGrantCodes.ScmInventory))
            {
                var skuCap = detail.SkuCode.Trim();
                dStack.Children.Add(UiHelpers.QuietButton("查看库存与销量", p, S(12), false, () => _store.OpenScmForSku(skuCap)));
            }

            var assetIds = (dRev?.Items ?? []).Select(x => x.TaskAssetId).Distinct().ToList();
            if (dRev?.SourceTaskAssetId is long srcId && !assetIds.Contains(srcId)) assetIds.Insert(0, srcId);

            if (assetIds.Count > 0)
            {
                var assetBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                foreach (var aid in assetIds.Take(6))
                {
                    var capturedAid = aid;
                    assetBtns.Children.Add(UiHelpers.QuietButton($"预览 #{aid}", p, S(11.5), false, () =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var prev = await _store.Api.Resources.GetTaskAssetPreviewAsync(capturedAid);
                                if (!string.IsNullOrWhiteSpace(prev?.DownloadUrl) && XamlRoot != null)
                                    UiDispatch.Run(_dq, "SkuPreview", () => _ = AssetWorkbenchDialogs.ShowImagePreviewAsync(_store, XamlRoot, $"SKU 资产 #{capturedAid}", prev.DownloadUrl!));
                            }
                            catch (Exception ex) { _store.ShowToast($"获取预览失败：{ex.Message}", "warn"); }
                        });
                    }));
                    assetBtns.Children.Add(UiHelpers.PrimaryButton($"下载 #{aid}", p, S(11.5), () =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var dl = await _store.Api.Resources.GetTaskAssetDownloadAsync(capturedAid);
                                if (!string.IsNullOrWhiteSpace(dl?.DownloadUrl))
                                    await _store.EnqueueDownloadAsync(string.IsNullOrWhiteSpace(dl.Filename) ? $"sku_asset_{capturedAid}" : dl.Filename!, dl.DownloadUrl!, dl.FileSize, "SKU 资产");
                            }
                            catch (Exception ex) { _store.ShowToast($"下载失败：{ex.Message}", "warn"); }
                        });
                    }));
                }
                dStack.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = assetBtns });
            }

            if (_store.SelectedSkuGroupRevisions.Count > 0)
            {
                foreach (var rev in _store.SelectedSkuGroupRevisions.Take(8))
                {
                    dStack.Children.Add(new TextBlock
                    {
                        Text = $"  • Rev #{rev.RevisionNo} · {rev.Status} · {rev.CreatedByName ?? ""} · {rev.CreatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? ""}",
                        FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted)
                    });
                }
            }
            root.Children.Add(UiHelpers.Card(dStack, p));
        }
    }

    // =========================================================================
    // 上传交稿
    // =========================================================================
    private void BuildUploadContent(StackPanel root, ThemePalette p)
    {
        var formCard = new StackPanel { Spacing = 12 };
        formCard.Children.Add(new TextBlock { Text = "交稿配置", FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });

        if (_store.UploadDirectories.Count > 0)
        {
            var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            dirRow.Children.Add(new TextBlock { Text = "上传目录：", FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center });
            foreach (var dir in _store.UploadDirectories)
            {
                var capId = dir.Id;
                var capDiff = dir.DifficultyClass;
                dirRow.Children.Add(UiHelpers.QuietButton($"{dir.Name} ({dir.DifficultyClass})", p, S(11.5), _store.ActiveUploadDirectoryId == dir.Id, () =>
                {
                    _store.ActiveUploadDirectoryId = capId;
                    if (!string.IsNullOrWhiteSpace(capDiff)) _store.AssetsUploadDifficultyClass = capDiff;
                    Rebuild();
                }));
            }
            formCard.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = dirRow });
        }

        var metaGrid = new Grid { ColumnSpacing = 10 };
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });

        var diffBox = new TextBox { Header = "难度等级代码", Text = _store.AssetsUploadDifficultyClass, PlaceholderText = "如 A / B / C" };
        diffBox.TextChanged += (_, _) => _store.AssetsUploadDifficultyClass = diffBox.Text.Trim();
        metaGrid.Children.Add(diffBox);

        var orderBox = new TextBox { Header = "关联单号（可选）", Text = _store.AssetsUploadOrderNo, PlaceholderText = "留空则由系统归集" };
        orderBox.TextChanged += (_, _) => _store.AssetsUploadOrderNo = orderBox.Text.Trim();
        Grid.SetColumn(orderBox, 1);
        metaGrid.Children.Add(orderBox);

        var notesBox = new TextBox { Header = "交稿备注（可选）", Text = _store.AssetsUploadNotes, PlaceholderText = "本次交稿说明" };
        notesBox.TextChanged += (_, _) => _store.AssetsUploadNotes = notesBox.Text.Trim();
        Grid.SetColumn(notesBox, 2);
        metaGrid.Children.Add(notesBox);
        formCard.Children.Add(metaGrid);

        // 拖拽投递区
        var dropZone = new Border
        {
            AllowDrop = true,
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 28, 24, 28)
        };
        var dropContent = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        dropContent.Children.Add(UiHelpers.Icon("upload", S(26), UiHelpers.Brush(p.Accent)));
        dropContent.Children.Add(new TextBlock { Text = "将作品文件夹或设计稿拖放到此处", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
        dropContent.Children.Add(new TextBlock
        {
            Text = "支持无限层级递归扫描 · 自动过滤系统文件 · 按作品文件夹自动计件分组",
            FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center
        });

        var pickBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        pickBtns.Children.Add(UiHelpers.PrimaryButton("选择作品文件夹", p, S(12.5), () => _store.RequestLocalFolderPick()));
        pickBtns.Children.Add(UiHelpers.QuietButton("添加文件夹到跨目录批交", p, S(12.5), false, async () =>
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, Win32WindowHelper.GetHwnd(App.CurrentApp.MainWindow));
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null && !string.IsNullOrWhiteSpace(folder.Path))
                _store.StageLocalFoldersForMultiDirUpload([folder.Path]);
        }));
        pickBtns.Children.Add(UiHelpers.QuietButton("选择文件", p, S(12.5), false, () => _store.RequestLocalFilesPick()));
        if (_store.MySupplementMonths.Count > 0)
        {
            pickBtns.Children.Add(UiHelpers.QuietButton($"自助补录（{_store.MySupplementMonths.Count} 个开放月）", p, S(12.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowSelfSupplementDialogAsync(_store, XamlRoot);
            }));
        }
        dropContent.Children.Add(pickBtns);
        dropZone.Child = dropContent;

        dropZone.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "松开即可高速直传；拖入多个作品文件夹可跨目录批量分配";
        };
        dropZone.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = items.Select(it => it.Path).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                var folderPaths = paths.Where(Directory.Exists).ToList();
                // 对齐 367494a2 / 70ac94b2：拖入多个作品文件夹或暂存区已有项目时，进入交互式跨目录多文件夹批量分配区
                if (folderPaths.Count > 1 || (_store.StagedWorkFolders.Count > 0 && folderPaths.Count > 0))
                {
                    _store.StageLocalFoldersForMultiDirUpload(folderPaths);
                }
                else
                {
                    var (valid, skipped) = DriveUploadPlanner.EnumerateLocalPaths(paths);
                    _store.QueueLocalCandidatesForUploadAndSubmit("拖放文件", valid, skipped);
                }
            }
            catch (Exception ex) { _store.ShowToast($"读取拖放内容失败：{ex.Message}", "warn"); }
        };

        formCard.Children.Add(dropZone);

        // 跨目录多作品文件夹批量分配暂存区
        if (_store.StagedWorkFolders.Count > 0)
        {
            var stageBox = new StackPanel { Spacing = 8, Padding = new Thickness(12, 10, 12, 10) };
            var stageHead = new Grid { ColumnSpacing = 8 };
            stageHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stageHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var totalFiles = _store.StagedWorkFolders.Sum(f => f.Candidates.Count);
            stageHead.Children.Add(new TextBlock
            {
                Text = $"跨目录批量交稿暂存区（{_store.StagedWorkFolders.Count} 个作品 · 共 {totalFiles} 个文件，可分别指定目标目录后合并一次提交）",
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            var stageOps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            stageOps.Children.Add(UiHelpers.QuietButton("清空", p, S(11.5), false, () => _store.ClearStagedFolders()));
            stageOps.Children.Add(UiHelpers.PrimaryButton($"全部合并上传提交 ({_store.StagedWorkFolders.Count})", p, S(12), () => _store.SubmitAllStagedFolders()));
            Grid.SetColumn(stageOps, 1);
            stageHead.Children.Add(stageOps);
            stageBox.Children.Add(stageHead);

            foreach (var folder in _store.StagedWorkFolders)
            {
                var capFolder = folder;
                var fRow = new Grid { ColumnSpacing = 10, Padding = new Thickness(8, 6, 8, 6) };
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var fInfo = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                fInfo.Children.Add(new TextBlock { Text = folder.FolderName, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                fInfo.Children.Add(new TextBlock { Text = $"{folder.Candidates.Count} 个文件 · {WorkspaceStore.FormatBytes(folder.TotalBytes)} · {folder.LocalPath}", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
                fRow.Children.Add(fInfo);

                if (_store.UploadDirectories.Count > 0)
                {
                    var uploadDirs = _store.UploadDirectories.ToList();
                    var dirCombo = new ComboBox
                    {
                        Width = 190,
                        ItemsSource = uploadDirs.Select(d => $"{d.Name} ({d.DifficultyClass})").ToList(),
                        SelectedIndex = Math.Max(0, uploadDirs.FindIndex(d => d.Id == folder.UploadDirectoryId))
                    };
                    dirCombo.SelectionChanged += (_, _) =>
                    {
                        if (dirCombo.SelectedIndex >= 0 && dirCombo.SelectedIndex < uploadDirs.Count)
                            _store.SetStagedFolderDirectory(capFolder.Id, uploadDirs[dirCombo.SelectedIndex].Id);
                    };
                    Grid.SetColumn(dirCombo, 1);
                    fRow.Children.Add(dirCombo);
                }

                var rmBtn = UiHelpers.GhostButton("移除", p, S(11.5), () => _store.RemoveStagedFolder(capFolder.Id));
                Grid.SetColumn(rmBtn, 2);
                fRow.Children.Add(rmBtn);

                stageBox.Children.Add(new Border
                {
                    Background = UiHelpers.Brush(p.Card),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Child = fRow
                });
            }

            formCard.Children.Add(new Border
            {
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.AccentLine),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Child = stageBox
            });
        }

        root.Children.Add(UiHelpers.Card(formCard, p));
    }

    // =========================================================================
    // 上传台账（对齐 b209ea4a / 7507509a / c9797c77 / 927623a8：多选分类 + 补录日期 + 人员类型全量导出 + 上传日历打点）
    // =========================================================================
    private void BuildLedgerContent(StackPanel root, ThemePalette p)
    {
        var bar = new Grid { ColumnSpacing = 10 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var (monthPickerEl, _) = UiHelpers.CreateMonthPicker(
            _store.AssetsLedgerMonth,
            p,
            S(12),
            showStepArrows: true,
            onChanged: ym =>
            {
                _store.AssetsLedgerMonth = ym;
                _store.AssetsLedgerCreatedDate = "";
                _ = _store.RefreshActiveAssetsTabAsync(force: true);
            });
        bar.Children.Add(monthPickerEl);

        var exportBtn = UiHelpers.PrimaryButton("全量导出 .xlsx", p, S(12), () =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var dirIds = _store.AssetsLedgerDirIds.Count > 0 ? _store.AssetsLedgerDirIds.ToList() : null;
                    var day = string.IsNullOrWhiteSpace(_store.AssetsLedgerCreatedDate) ? null : _store.AssetsLedgerCreatedDate.Trim();
                    var rows = await _store.Api.Workbench.ExportDriveFilesAsync(
                        dirId: dirIds == null ? _store.AssetsBrowseDirectoryId : null,
                        q: string.IsNullOrWhiteSpace(_store.AssetsSearchQuery) ? null : _store.AssetsSearchQuery.Trim(),
                        workerType: string.IsNullOrWhiteSpace(_store.AssetsLedgerWorkerType) ? null : _store.AssetsLedgerWorkerType,
                        operationSource: string.IsNullOrWhiteSpace(_store.AssetsLedgerOperationSource) ? null : _store.AssetsLedgerOperationSource,
                        createdFrom: day,
                        createdTo: day,
                        dirIds: dirIds,
                        supplementDate: string.IsNullOrWhiteSpace(_store.AssetsLedgerSupplementDate) ? null : _store.AssetsLedgerSupplementDate.Trim());
                    var sheet = new SheetSpec(
                        "上传台账",
                        ["文件ID", "提交单号", "业务月份", "上传目录", "单号", "补录日期", "文件名", "相对路径", "创建人", "工种", "来源", "难度", "大小(字节)", "质检状态", "金额", "上传时间"],
                        rows.Select(r => (IReadOnlyList<string>)
                        [
                            r.Id.ToString(), r.SubmissionNo, r.BusinessMonth, r.UploadDirectoryName, r.OrderNo,
                            r.SupplementDate ?? "", r.EffectiveName, r.RelativePath ?? "", r.OwnerName ?? "",
                            WorkspaceStore.MapWorkerTypeLabel(r.OwnerWorkerType), r.OperationSource ?? "",
                            r.DifficultyClass ?? "", r.FileSize.ToString(), r.QcStatus ?? "",
                            r.GrossAmount?.ToString("F2") ?? "", r.CreatedAt
                        ]).ToList());
                    var bytes = SpreadsheetExportHelper.BuildXlsx([sheet]);
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
                    Directory.CreateDirectory(dir);
                    var path = Path.Combine(dir, $"上传台账_{_store.AssetsLedgerMonth}_{DateTime.Now:HHmmss}.xlsx");
                    await File.WriteAllBytesAsync(path, bytes);
                    _store.ShowToast($"已按当前筛选全量导出上传台账（{rows.Count} 条）：{path}", "checkmark");
                    WorkspaceStore.OpenLocalPathInExplorer(path);
                }
                catch (Exception ex) { _store.ShowToast($"导出台账失败：{ex.Message}", "warn"); }
            });
        });
        var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        trailing.Children.Add(UiHelpers.QuietButton("去计件结算核对", p, S(12), false,
            () => _store.OpenSettlementForMonth(_store.AssetsLedgerMonth)));
        trailing.Children.Add(exportBtn);
        Grid.SetColumn(trailing, 2);
        bar.Children.Add(trailing);
        root.Children.Add(bar);

        // 多选分类 + 人员类型 + 来源 + 补录日期筛选卡片
        var filterCard = new StackPanel { Spacing = 8 };
        if (_store.UploadDirectories.Count > 0)
        {
            var dirChips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            dirChips.Children.Add(new TextBlock { Text = "分类多选：", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center });
            dirChips.Children.Add(UiHelpers.QuietButton("全部分类", p, S(11), _store.AssetsLedgerDirIds.Count == 0, () =>
            {
                _store.AssetsLedgerDirIds.Clear();
                _ = _store.RefreshActiveAssetsTabAsync(force: true);
            }));
            foreach (var d in _store.UploadDirectories)
            {
                var capId = d.Id;
                var sel = _store.AssetsLedgerDirIds.Contains(d.Id);
                dirChips.Children.Add(UiHelpers.QuietButton(sel ? $"✓ {d.Name}" : d.Name, p, S(11), sel, () =>
                {
                    if (!_store.AssetsLedgerDirIds.Add(capId)) _store.AssetsLedgerDirIds.Remove(capId);
                    _ = _store.RefreshActiveAssetsTabAsync(force: true);
                }));
            }
            filterCard.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = dirChips });
        }

        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (wtVal, wtLbl) in new[] { ("", "全部人员"), ("fulltime", "全职"), ("parttime", "兼职") })
        {
            var capWt = wtVal;
            row2.Children.Add(UiHelpers.QuietButton(wtLbl, p, S(11.5), _store.AssetsLedgerWorkerType == wtVal, () =>
            {
                _store.AssetsLedgerWorkerType = capWt;
                _ = _store.RefreshActiveAssetsTabAsync(force: true);
            }));
        }
        foreach (var (srcVal, srcLbl) in new[] { ("", "全部来源"), ("normal_upload", "日常上传"), ("supplement", "补录作品") })
        {
            var capSrc = srcVal;
            row2.Children.Add(UiHelpers.QuietButton(srcLbl, p, S(11.5), _store.AssetsLedgerOperationSource == srcVal, () =>
            {
                _store.AssetsLedgerOperationSource = capSrc;
                _ = _store.RefreshActiveAssetsTabAsync(force: true);
            }));
        }
        var suppDatePicker = UiHelpers.CreateDatePicker(_store.AssetsLedgerSupplementDate, p, placeholder: "按补录日期筛选", defaultToToday: false);
        suppDatePicker.Width = 148;
        row2.Children.Add(suppDatePicker);
        row2.Children.Add(UiHelpers.QuietButton("筛选补录日", p, S(11.5), !string.IsNullOrWhiteSpace(_store.AssetsLedgerSupplementDate), () =>
        {
            _store.AssetsLedgerSupplementDate = UiHelpers.ReadDateString(suppDatePicker, "");
            _ = _store.RefreshActiveAssetsTabAsync(force: true);
        }));
        if (!string.IsNullOrWhiteSpace(_store.AssetsLedgerSupplementDate) || !string.IsNullOrWhiteSpace(_store.AssetsLedgerCreatedDate))
        {
            row2.Children.Add(UiHelpers.QuietButton("清除日期", p, S(11.5), false, () =>
            {
                _store.AssetsLedgerSupplementDate = "";
                _store.AssetsLedgerCreatedDate = "";
                _ = _store.RefreshActiveAssetsTabAsync(force: true);
            }));
        }
        filterCard.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = row2 });

        // 对齐 927623a8：当月上传日历有上传记录的日期打点条（点击按日筛选）
        if (_store.AssetsLedgerUploadDays.Count > 0)
        {
            var daysStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            daysStrip.Children.Add(new TextBlock { Text = $"有上传记录日期 ({_store.AssetsLedgerUploadDays.Count}天)：", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center });
            foreach (var dayStr in _store.AssetsLedgerUploadDays.OrderByDescending(x => x))
            {
                var capDay = dayStr;
                var active = string.Equals(_store.AssetsLedgerCreatedDate, dayStr, StringComparison.Ordinal);
                var shortLbl = dayStr.Length >= 10 ? dayStr[5..] : dayStr;
                daysStrip.Children.Add(UiHelpers.QuietButton(active ? $"● {shortLbl}" : $"• {shortLbl}", p, S(11), active, () =>
                {
                    _store.AssetsLedgerCreatedDate = active ? "" : capDay;
                    _ = _store.RefreshActiveAssetsTabAsync(force: true);
                }));
            }
            filterCard.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = daysStrip });
        }

        root.Children.Add(UiHelpers.Card(filterCard, p, new Thickness(12, 10, 12, 10)));

        // 按筛选条件命中的文件台账明细（展示补录日期与自助移动入口）
        if (_store.DriveFilesFull.Count > 0)
        {
            var fHead = new TextBlock
            {
                Text = $"上传文件台账明细（当前页 {_store.DriveFilesFull.Count} 条）",
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                Margin = new Thickness(14, 12, 14, 8)
            };
            var fList = new StackPanel { Spacing = 0 };
            fList.Children.Add(fHead);
            for (var i = 0; i < Math.Min(40, _store.DriveFilesFull.Count); i++)
            {
                var f = _store.DriveFilesFull[i];
                var capFile = f;
                var fRow = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 8, 14, 8) };
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var meta = new StackPanel { Spacing = 2 };
                meta.Children.Add(new TextBlock { Text = $"{f.EffectiveName}  ·  {f.UploadDirectoryName} ({f.DifficultyClass ?? "-"})", FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var suppText = !string.IsNullOrWhiteSpace(f.SupplementDate) ? $" · 补录日 {f.SupplementDate}" : "";
                meta.Children.Add(new TextBlock
                {
                    Text = $"{f.SubmissionNo} · {f.OwnerName ?? "-"} ({WorkspaceStore.MapWorkerTypeLabel(f.OwnerWorkerType)}){suppText} · {f.CreatedAt}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                fRow.Children.Add(meta);

                var stPill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(f.SettlementStatus) ? (f.OperationSource ?? "已上传") : f.SettlementStatus!, p, S(10));
                Grid.SetColumn(stPill, 1);
                fRow.Children.Add(stPill);

                var moveBtn = UiHelpers.QuietButton("移动分类", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchMoveDialogAsync(_store, XamlRoot, [capFile.Id]);
                });
                Grid.SetColumn(moveBtn, 2);
                fRow.Children.Add(moveBtn);

                fList.Children.Add(new Border
                {
                    BorderBrush = i < Math.Min(40, _store.DriveFilesFull.Count) - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < Math.Min(40, _store.DriveFilesFull.Count) - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = fRow
                });
            }
            root.Children.Add(UiHelpers.Card(fList, p, new Thickness(0)));
        }

        if (_store.AssetSubmissions.Count == 0)
        {
            root.Children.Add(EmptyHint("当前月份暂无提交单记录。", p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AssetSubmissions.Count; i++)
        {
            var s = _store.AssetSubmissions[i];
            var cap = s;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{s.SubmissionNo}  ({s.BusinessMonth})", FontFamily = FontCatalog.MonospaceFont, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock { Text = $"作品 {s.ItemCount} 件 · 文件 {s.FileCount} 个 · 页数 {s.PageCount} · {s.SubmittedAt ?? ""}", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
            row.Children.Add(info);

            var amt = new TextBlock
            {
                Text = _store.IsPersonalSettlementExplicitlyHidden && !_store.IsSettlementAdmin ? "已隐藏" : ApiValueHelpers.FormatYuan(s.GrossTotal),
                FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(amt, 1);
            row.Children.Add(amt);

            var pill = UiHelpers.StatusPill(s.Status, p, S(10.5));
            Grid.SetColumn(pill, 2);
            row.Children.Add(pill);

            var rowOps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            rowOps.Children.Add(UiHelpers.QuietButton("查看当月计件", p, S(11), false,
                () => _store.OpenSettlementForMonth(cap.BusinessMonth)));
            if (!string.Equals(s.Status, "voided", StringComparison.OrdinalIgnoreCase))
            {
                rowOps.Children.Add(UiHelpers.QuietButton("作废", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.Workbench.VoidSubmissionAsync(cap.Id, "客户端操作作废提交单"); _store.ShowToast($"已作废 {cap.SubmissionNo}", "checkmark"); _ = _store.RefreshActiveAssetsTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"作废失败：{ex.Message}", "warn"); }
                    });
                }));
            }
            Grid.SetColumn(rowOps, 3);
            row.Children.Add(rowOps);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AssetSubmissions.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AssetSubmissions.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // 目录设置（管理员）
    // =========================================================================
    private void BuildDirectorySettingsContent(StackPanel root, ThemePalette p)
    {
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = "上传目录与 OSS 前缀映射", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
        var addBtn = UiHelpers.PrimaryButton("+ 新建目录", p, S(12), () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowUpsertUploadDirectoryDialogAsync(_store, XamlRoot);
        });
        addBtn.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(addBtn);
        root.Children.Add(top);

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AdminUploadDirectories.Count; i++)
        {
            var d = _store.AdminUploadDirectories[i];
            var cap = d;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{d.Name}（难度：{d.DifficultyClass}）", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock { Text = $"前缀：{d.OssPrefix} · 排序：{d.SortOrder} · {d.Description ?? ""}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(d.Enabled ? "启用" : "停用", p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            var editBtn = UiHelpers.QuietButton("编辑", p, S(11.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowUpsertUploadDirectoryDialogAsync(_store, XamlRoot, cap);
            });
            Grid.SetColumn(editBtn, 2);
            row.Children.Add(editBtn);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AdminUploadDirectories.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AdminUploadDirectories.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // 右侧面板（文件详情检查器 / 传输中心）
    // =========================================================================
    private void BuildRightPanel(ThemePalette p)
    {
        var panel = new Grid
        {
            Width = DetailPanelWidth,
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1, 0, 0, 0)
        };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // tabs
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // content
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // footer

        // 顶部页签切换 + 关闭按钮
        var tabHeader = new Grid { Padding = new Thickness(14, 10, 10, 8), ColumnSpacing = 6 };
        tabHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var hasInspected = _inspectedDriveFile != null || _inspectedMaterial != null || _inspectedClientMaterial != null;

        if (hasInspected)
        {
            tabRow.Children.Add(UiHelpers.QuietButton("文件详情", p, S(12), _rightPanelMode == "detail",
                () => { _rightPanelMode = "detail"; Rebuild(); }));
        }
        tabRow.Children.Add(UiHelpers.QuietButton($"传输中心 ({_store.Uploads.Count + _store.Downloads.Count})", p, S(12), _rightPanelMode == "transfer",
            () => { _rightPanelMode = "transfer"; Rebuild(); }));
        tabHeader.Children.Add(tabRow);

        var closeBtn = new Button
        {
            Content = UiHelpers.Icon("x", S(12), UiHelpers.Brush(p.Muted)),
            Padding = new Thickness(6),
            MinHeight = 0,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        UiHelpers.ApplySurfaceHover(closeBtn, p, false, transparentWhenIdle: true);
        closeBtn.Click += (_, _) => { _rightPanelOpen = false; Rebuild(); };
        Grid.SetColumn(closeBtn, 1);
        tabHeader.Children.Add(closeBtn);

        panel.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = tabHeader
        });

        // 内容区域
        if (_rightPanelMode == "detail" && hasInspected)
        {
            var detailScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            if (_inspectedDriveFile != null)
                detailScroll.Content = BuildDriveFileDetail(_inspectedDriveFile, p);
            else if (_inspectedMaterial != null)
                detailScroll.Content = BuildMaterialFileDetail(_inspectedMaterial, p);

            Grid.SetRow(detailScroll, 1);
            panel.Children.Add(detailScroll);
        }
        else
        {
            // 传输中心
            BuildTransferContent(panel, p);
        }

        _detailHost.Child = panel;
    }

    private FrameworkElement BuildDriveFileDetail(WorkbenchDriveFileFullDto file, ThemePalette p)
    {
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(16, 12, 16, 20) };

        // 大尺寸预览（未缓存时自动异步补拉，双击直接进入原生多媒体预览器）
        var previewArea = new Border
        {
            Height = 200,
            CornerRadius = new CornerRadius(10),
            Background = UiHelpers.Brush(p.Card)
        };
        if (_store.TryGetCachedDriveThumb(file.Id, out var cached) && cached != null)
        {
            var img = new Image { Stretch = Stretch.Uniform };
            _ = SetImageBytesAsync(img, cached, 640);
            previewArea.Child = img;
        }
        else
        {
            var (typeLabel, typeBg) = GetFileTypeVisual(file.OriginalFilename, file.MimeType);
            var previewGrid = new Grid();
            var ph = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
            ph.Children.Add(UiHelpers.Icon(GetFileTypeIcon(file.OriginalFilename, file.MimeType), S(40), UiHelpers.Brush(85, typeBg.R, typeBg.G, typeBg.B)));
            ph.Children.Add(new TextBlock { Text = typeLabel, FontSize = S(14), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(100, typeBg.R, typeBg.G, typeBg.B), HorizontalAlignment = HorizontalAlignment.Center });
            previewGrid.Children.Add(ph);
            if (WorkspaceStore.CanAttemptDriveThumb(file))
            {
                var overlayImg = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
                previewGrid.Children.Add(overlayImg);
                _pendingDriveThumbs.Add((overlayImg, file));
            }
            previewArea.Child = previewGrid;
        }
        var capFileForDbl = file;
        previewArea.DoubleTapped += (_, _) => OpenDriveFileNativePreview(capFileForDbl);
        stack.Children.Add(previewArea);

        // 文件名
        stack.Children.Add(new TextBlock
        {
            Text = file.EffectiveName,
            FontSize = S(14),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        stack.Children.Add(UiHelpers.HairlineHorizontal(p));

        // 属性列表
        stack.Children.Add(PropertyRow("文件大小", WorkspaceStore.FormatBytes(file.FileSize), p));
        stack.Children.Add(PropertyRow("文件类型", string.IsNullOrWhiteSpace(file.MimeType) ? file.FileType : file.MimeType, p));
        stack.Children.Add(PropertyRow("上传者", file.OwnerName ?? "—", p));
        stack.Children.Add(PropertyRow("业务月份", file.BusinessMonth, p));
        stack.Children.Add(PropertyRow("上传目录", file.UploadDirectoryName, p));
        if (!string.IsNullOrWhiteSpace(file.OrderNo))
            stack.Children.Add(PropertyRow("单号", file.OrderNo, p));
        if (!string.IsNullOrWhiteSpace(file.DifficultyClass))
            stack.Children.Add(PropertyRow("难度等级", file.DifficultyClass, p));
        stack.Children.Add(PropertyRow("质检状态", FormatQcStatus(file.QcStatus), p));
        if (file.GrossAmount.HasValue)
            stack.Children.Add(PropertyRow("计件金额", file.GrossAmount.Value.ToString("F2"), p));
        stack.Children.Add(PropertyRow("创建时间", FormatDisplayTime(file.CreatedAt), p));
        if (!string.IsNullOrWhiteSpace(file.RelativePath))
            stack.Children.Add(PropertyRow("相对路径", file.RelativePath, p));

        stack.Children.Add(UiHelpers.HairlineHorizontal(p));

        // 操作按钮
        var actions = new StackPanel { Spacing = 6 };
        var cap = file;

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row1.Children.Add(UiHelpers.PrimaryButton("下载", p, S(12), () => _ = _store.DownloadDriveFileAsync(cap)));
        if (file.IsArchive)
        {
            row1.Children.Add(UiHelpers.QuietButton("浏览压缩包", p, S(12), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowArchiveBrowserAsync(_store, XamlRoot, cap);
            }));
        }
        else
        {
            var isMedia = NativeMediaPreviewDialog.DetectKind(file.OriginalFilename, file.MimeType, false) is NativeMediaPreviewDialog.MediaKind.Video or NativeMediaPreviewDialog.MediaKind.Audio;
            row1.Children.Add(UiHelpers.QuietButton(isMedia ? "原生播放" : "原生预览", p, S(12), false, () => OpenDriveFileNativePreview(cap)));
        }
        actions.Children.Add(row1);

        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row2.Children.Add(UiHelpers.QuietButton("重命名", p, S(11.5), false, () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowRenameFileDialogAsync(_store, XamlRoot, cap);
        }));
        row2.Children.Add(UiHelpers.QuietButton("移动", p, S(11.5), false, () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchMoveDialogAsync(_store, XamlRoot, [cap.Id]);
        }));
        row2.Children.Add(UiHelpers.DangerButton("删除", p, S(11.5), () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchDeleteDialogAsync(_store, XamlRoot, [cap.Id]);
        }));
        actions.Children.Add(row2);

        stack.Children.Add(actions);

        // 关闭检查器
        stack.Children.Add(UiHelpers.GhostButton("关闭详情", p, S(11), () => { ClearInspection(); _rightPanelOpen = false; Rebuild(); }));

        return stack;
    }

    private FrameworkElement BuildMaterialFileDetail(SystemAssetRowDto mat, ThemePalette p)
    {
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(16, 12, 16, 20) };
        var cap = mat;
        var effectiveName = !string.IsNullOrWhiteSpace(mat.OriginalFilename)
            ? mat.OriginalFilename!
            : (!string.IsNullOrWhiteSpace(mat.FileName) ? mat.FileName! : mat.DisplayTitle);

        // 预览区（走二级缓存，未命中时自动异步补拉）
        var previewArea = new Border { Height = 200, CornerRadius = new CornerRadius(10), Background = UiHelpers.Brush(p.Card) };
        if (_store.TryGetCachedMaterialThumb(mat, out var cached) && cached != null)
        {
            var img = new Image { Stretch = Stretch.Uniform };
            _ = SetImageBytesAsync(img, cached, 640);
            previewArea.Child = img;
        }
        else
        {
            var (typeLabel, typeBg) = GetFileTypeVisual(effectiveName, mat.MimeType);
            var previewGrid = new Grid();
            var ph = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
            ph.Children.Add(UiHelpers.Icon(GetFileTypeIcon(effectiveName, mat.MimeType), S(40), UiHelpers.Brush(85, typeBg.R, typeBg.G, typeBg.B)));
            ph.Children.Add(new TextBlock { Text = typeLabel, FontSize = S(14), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(100, typeBg.R, typeBg.G, typeBg.B), HorizontalAlignment = HorizontalAlignment.Center });
            previewGrid.Children.Add(ph);
            if (WorkspaceStore.CanAttemptMaterialThumb(mat))
            {
                var overlayImg = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
                previewGrid.Children.Add(overlayImg);
                _pendingMaterialThumbs.Add((overlayImg, mat));
            }
            previewArea.Child = previewGrid;
        }
        previewArea.DoubleTapped += (_, _) => OpenMaterialNativePreview(cap);
        stack.Children.Add(previewArea);

        stack.Children.Add(new TextBlock { Text = mat.DisplayTitle, FontSize = S(14), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(UiHelpers.HairlineHorizontal(p));

        if (!string.IsNullOrWhiteSpace(mat.DisplaySku))
            stack.Children.Add(PropertyRow("SKU", mat.DisplaySku, p));
        stack.Children.Add(PropertyRow("来源", FormatMaterialSource(mat.SourceLabel, mat.SourceType), p));
        stack.Children.Add(PropertyRow("创建人", string.IsNullOrWhiteSpace(mat.CreatedByName) ? "—" : mat.CreatedByName!, p));
        if (!string.IsNullOrWhiteSpace(mat.BusinessLane))
            stack.Children.Add(PropertyRow("业务线", FormatBusinessLane(mat.BusinessLane), p));
        if (!string.IsNullOrWhiteSpace(mat.CreatedAt))
            stack.Children.Add(PropertyRow("创建时间", FormatDisplayTime(mat.CreatedAt), p));

        stack.Children.Add(UiHelpers.HairlineHorizontal(p));

        var isMedia = NativeMediaPreviewDialog.DetectKind(effectiveName, mat.MimeType, false) is NativeMediaPreviewDialog.MediaKind.Video or NativeMediaPreviewDialog.MediaKind.Audio;
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row1.Children.Add(UiHelpers.PrimaryButton(isMedia ? "原生播放" : "原生预览", p, S(12), () => OpenMaterialNativePreview(cap)));
        row1.Children.Add(UiHelpers.QuietButton("下载原件", p, S(12), false, () => _ = _store.DownloadMaterialAssetAsync(cap)));
        stack.Children.Add(row1);

        if (!string.IsNullOrWhiteSpace(mat.DisplaySku) && _store.HasAppAccess(AppGrantCodes.ScmInventory))
        {
            var skuCap = mat.DisplaySku.Trim();
            stack.Children.Add(UiHelpers.QuietButton("查看库存与销量", p, S(12), false, () => _store.OpenScmForSku(skuCap)));
        }

        if (CanGovernClientMaterials)
        {
            stack.Children.Add(UiHelpers.QuietButton("发布至客户端", p, S(12), false, () =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _store.Api.AssetResources.CreateClientMaterialAsync(new
                        {
                            asset_id = cap.Id, source_type = cap.SourceType, resource_id = cap.ResourceId,
                            title = cap.DisplayTitle, enabled = true, resource_group_id = cap.ResourceGroupId
                        });
                        _store.ShowToast($"已将「{cap.DisplayTitle}」发布至客户端素材库", "checkmark");
                    }
                    catch (Exception ex) { _store.ShowToast($"发布失败：{ex.Message}", "warn"); }
                });
            }));
        }

        stack.Children.Add(UiHelpers.GhostButton("关闭详情", p, S(11), () => { ClearInspection(); _rightPanelOpen = false; Rebuild(); }));
        return stack;
    }

    private Grid PropertyRow(string label, string value, ThemePalette p)
    {
        var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = label, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Top });
        var val = new TextBlock { Text = value, FontSize = S(12), Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(val, 1);
        row.Children.Add(val);
        return row;
    }

    // =========================================================================
    // 传输中心（上传队列 & 下载中心）
    // =========================================================================
    private void BuildTransferContent(Grid host, ThemePalette p)
    {
        var switchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(14, 8, 14, 6) };
        switchRow.Children.Add(UiHelpers.QuietButton($"上传 ({_store.Uploads.Count})", p, S(11.5), _dockTab == "upload",
            () => { _dockTab = "upload"; Rebuild(); }));
        switchRow.Children.Add(UiHelpers.QuietButton($"下载 ({_store.Downloads.Count})", p, S(11.5), _dockTab == "download",
            () => { _dockTab = "download"; Rebuild(); }));

        _dockSummaryText = new TextBlock { FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), Padding = new Thickness(14, 0, 14, 6) };

        var headerStack = new StackPanel { Spacing = 2 };
        headerStack.Children.Add(switchRow);
        headerStack.Children.Add(_dockSummaryText);

        var headerBorder = new Border { BorderBrush = UiHelpers.Brush(p.Line), BorderThickness = new Thickness(0, 0, 0, 1), Child = headerStack };
        // 把 header 放到 Row 1 下的另一个子 Grid 中
        var transferGrid = new Grid();
        transferGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        transferGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        transferGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _transferItemsStack = new StackPanel { Spacing = 0, Padding = new Thickness(12, 6, 12, 12) };
        var transferScroller = new ScrollViewer
        {
            Content = _transferItemsStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        transferGrid.Children.Add(headerBorder);
        Grid.SetRow(transferScroller, 1);
        transferGrid.Children.Add(transferScroller);

        var footRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12, 8, 12, 8) };
        if (_dockTab == "upload")
        {
            footRow.Children.Add(UiHelpers.PrimaryButton("重试失败", p, S(11.5), () => _store.RetryFailedUploads()));
            footRow.Children.Add(UiHelpers.QuietButton("清已完成", p, S(11), false, () => _store.ClearCompletedUploads()));
        }
        else
        {
            footRow.Children.Add(UiHelpers.QuietButton("打开目录", p, S(11.5), false, () =>
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
                Directory.CreateDirectory(dir);
                WorkspaceStore.OpenLocalPathInExplorer(dir);
            }));
            footRow.Children.Add(UiHelpers.QuietButton("清已完成", p, S(11), false, () => _store.ClearCompletedDownloads()));
        }
        var footBorder = new Border { BorderBrush = UiHelpers.Brush(p.Line), BorderThickness = new Thickness(0, 1, 0, 0), Child = footRow };
        Grid.SetRow(footBorder, 2);
        transferGrid.Children.Add(footBorder);

        Grid.SetRow(transferGrid, 1);
        host.Children.Add(transferGrid);

        RefreshTransferList();
    }

    private void BuildTransferDock(ThemePalette p)
    {
        // 窄屏模式下传输中心作为底部面板
        var panel = new Grid
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var switchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(14, 10, 14, 6) };
        switchRow.Children.Add(UiHelpers.QuietButton($"上传 ({_store.Uploads.Count})", p, S(12), _dockTab == "upload",
            () => { _dockTab = "upload"; BuildTransferDock(p); }));
        switchRow.Children.Add(UiHelpers.QuietButton($"下载 ({_store.Downloads.Count})", p, S(12), _dockTab == "download",
            () => { _dockTab = "download"; BuildTransferDock(p); }));
        _dockSummaryText = new TextBlock { FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), Padding = new Thickness(14, 0, 14, 6) };
        var hdr = new StackPanel { Spacing = 2 };
        hdr.Children.Add(switchRow);
        hdr.Children.Add(_dockSummaryText);
        panel.Children.Add(new Border { BorderBrush = UiHelpers.Brush(p.Line), BorderThickness = new Thickness(0, 0, 0, 1), Child = hdr });

        _transferItemsStack = new StackPanel { Spacing = 0, Padding = new Thickness(12, 6, 12, 12) };
        var transferScroller = new ScrollViewer
        {
            Content = _transferItemsStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(transferScroller, 1);
        panel.Children.Add(transferScroller);

        var footRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12) };
        if (_dockTab == "upload")
        {
            footRow.Children.Add(UiHelpers.PrimaryButton("重试失败项", p, S(12), () => _store.RetryFailedUploads()));
            footRow.Children.Add(UiHelpers.QuietButton("清理已完成", p, S(11.5), false, () => _store.ClearCompletedUploads()));
        }
        else
        {
            footRow.Children.Add(UiHelpers.QuietButton("打开下载目录", p, S(12), false, () =>
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
                Directory.CreateDirectory(dir);
                WorkspaceStore.OpenLocalPathInExplorer(dir);
            }));
            footRow.Children.Add(UiHelpers.QuietButton("清理已完成", p, S(11.5), false, () => _store.ClearCompletedDownloads()));
        }
        var foot = new Border { BorderBrush = UiHelpers.Brush(p.Line), BorderThickness = new Thickness(0, 1, 0, 0), Child = footRow };
        Grid.SetRow(foot, 2);
        panel.Children.Add(foot);

        _detailHost.Child = panel;
        RefreshTransferList();
    }

    private void RefreshTransferList()
    {
        if (_transferItemsStack == null) return;
        var p = _store.Settings.CurrentPalette;
        _transferItemsStack.Children.Clear();

        if (_dockTab == "upload")
        {
            var (run, bad, done) = _store.UploadSummary;
            if (_dockSummaryText != null) _dockSummaryText.Text = $"{run} 上传中 · {bad} 失败 · {done} 已入库";

            if (_store.Uploads.Count == 0)
            {
                _transferItemsStack.Children.Add(new TextBlock { Text = "上传队列为空。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 14, 2, 14) });
                return;
            }

            for (var i = 0; i < _store.Uploads.Count; i++)
            {
                var u = _store.Uploads[i];
                var itemStack = new StackPanel { Spacing = 3, Padding = new Thickness(0, 7, 0, 7) };
                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.Children.Add(new TextBlock { Text = u.Name, FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var pillText = u.State == "上传中" ? $"{Math.Round(u.Progress):F0}%" : u.State;
                var pill = UiHelpers.StatusPill(pillText, p, S(9));
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
                itemStack.Children.Add(top);

                var sub = string.IsNullOrWhiteSpace(u.RelativePath) ? u.Size : $"{u.RelativePath} · {u.Size}";
                itemStack.Children.Add(new TextBlock { Text = sub, FontFamily = FontCatalog.MonospaceFont, FontSize = S(10), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrWhiteSpace(u.ErrorMessage))
                    itemStack.Children.Add(new TextBlock { Text = u.ErrorMessage, FontSize = S(10), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });
                itemStack.Children.Add(BuildProgressTrack(u.Progress, u.State == "失败", p));

                _transferItemsStack.Children.Add(new Border
                {
                    BorderBrush = i < _store.Uploads.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < _store.Uploads.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = itemStack
                });
            }
        }
        else
        {
            var (run, bad, done) = _store.DownloadSummary;
            if (_dockSummaryText != null) _dockSummaryText.Text = $"{run} 下载中 · {bad} 失败 · {done} 完成";

            if (_store.Downloads.Count == 0)
            {
                _transferItemsStack.Children.Add(new TextBlock { Text = "下载中心暂无任务。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(2, 14, 2, 14) });
                return;
            }

            for (var i = 0; i < _store.Downloads.Count; i++)
            {
                var d = _store.Downloads[i];
                var cap = d;
                var itemStack = new StackPanel { Spacing = 3, Padding = new Thickness(0, 7, 0, 7) };
                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.Children.Add(new TextBlock { Text = d.FileName, FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var pill = UiHelpers.StatusPill(d.State == "下载中" ? $"{Math.Round(d.Progress):F0}%" : d.State, p, S(9));
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
                itemStack.Children.Add(top);

                var metaRow = new Grid();
                metaRow.Children.Add(new TextBlock { Text = $"{d.DeliveryChannel} · {(d.FileSize > 0 ? WorkspaceStore.FormatBytes(d.FileSize) : "计算中")}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10), Foreground = UiHelpers.Brush(p.Muted) });
                if (d.State == "完成" && !string.IsNullOrWhiteSpace(d.SavePath))
                {
                    var openBtn = UiHelpers.GhostButton("定位", p, S(10), () => WorkspaceStore.OpenLocalPathInExplorer(cap.SavePath));
                    openBtn.HorizontalAlignment = HorizontalAlignment.Right;
                    metaRow.Children.Add(openBtn);
                }
                itemStack.Children.Add(metaRow);

                if (!string.IsNullOrWhiteSpace(d.ErrorMessage))
                    itemStack.Children.Add(new TextBlock { Text = d.ErrorMessage, FontSize = S(10), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });
                itemStack.Children.Add(BuildProgressTrack(d.Progress, d.State == "失败", p));

                _transferItemsStack.Children.Add(new Border
                {
                    BorderBrush = i < _store.Downloads.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < _store.Downloads.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = itemStack
                });
            }
        }
    }

    private static Grid BuildProgressTrack(double progress, bool isError, ThemePalette p)
    {
        var track = new Grid
        {
            Height = 3,
            Margin = new Thickness(0, 2, 0, 0),
            CornerRadius = new CornerRadius(1.5),
            Background = UiHelpers.Brush(26, 128, 128, 128)
        };
        var ratio = Math.Clamp(progress / 100.0, 0, 1);
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
        track.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(1.5),
            Background = isError ? UiHelpers.Brush(p.Bad) : UiHelpers.ProgressGradient(p)
        });
        return track;
    }

    // =========================================================================
    // 检查器状态管理
    // =========================================================================
    private void InspectDriveFile(WorkbenchDriveFileFullDto file)
    {
        if (_inspectedDriveFile?.Id == file.Id && _rightPanelOpen && _rightPanelMode == "detail")
        {
            ClearInspection();
            _rightPanelOpen = false;
        }
        else
        {
            ClearInspection();
            _inspectedDriveFile = file;
            _rightPanelMode = "detail";
            _rightPanelOpen = true;
        }
        Rebuild();
    }

    private void InspectMaterial(SystemAssetRowDto mat)
    {
        if (_inspectedMaterial?.Id == mat.Id && _rightPanelOpen && _rightPanelMode == "detail")
        {
            ClearInspection();
            _rightPanelOpen = false;
        }
        else
        {
            ClearInspection();
            _inspectedMaterial = mat;
            _rightPanelMode = "detail";
            _rightPanelOpen = true;
        }
        Rebuild();
    }

    private void ClearInspection()
    {
        _inspectedDriveFile = null;
        _inspectedMaterial = null;
        _inspectedClientMaterial = null;
    }

    // =========================================================================
    // 右键上下文菜单
    // =========================================================================
    private MenuFlyout BuildDriveFileContextMenu(WorkbenchDriveFileFullDto file, ThemePalette p)
    {
        var cap = file;
        var menu = new MenuFlyout();

        if (file.IsArchive)
        {
            var browseItem = new MenuFlyoutItem { Text = "浏览压缩包", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("archive"), FontFamily = FontCatalog.IconFont } };
            browseItem.Click += (_, _) => { if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowArchiveBrowserAsync(_store, XamlRoot, cap); };
            menu.Items.Add(browseItem);
        }
        else
        {
            var previewItem = new MenuFlyoutItem { Text = "原生预览 / 播放", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("eye"), FontFamily = FontCatalog.IconFont } };
            previewItem.Click += (_, _) => OpenDriveFileNativePreview(cap);
            menu.Items.Add(previewItem);
        }

        var dlItem = new MenuFlyoutItem { Text = "下载", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("download"), FontFamily = FontCatalog.IconFont } };
        dlItem.Click += (_, _) => _ = _store.DownloadDriveFileAsync(cap);
        menu.Items.Add(dlItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var renameItem = new MenuFlyoutItem { Text = "重命名", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("edit"), FontFamily = FontCatalog.IconFont } };
        renameItem.Click += (_, _) => { if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowRenameFileDialogAsync(_store, XamlRoot, cap); };
        menu.Items.Add(renameItem);

        var moveItem = new MenuFlyoutItem { Text = "移动", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("folder"), FontFamily = FontCatalog.IconFont } };
        moveItem.Click += (_, _) => { if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchMoveDialogAsync(_store, XamlRoot, [cap.Id]); };
        menu.Items.Add(moveItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = "删除", Icon = new FontIcon { Glyph = IconGlyphs.FromSymbol("trash"), FontFamily = FontCatalog.IconFont } };
        deleteItem.Click += (_, _) => { if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchDeleteDialogAsync(_store, XamlRoot, [cap.Id]); };
        menu.Items.Add(deleteItem);

        return menu;
    }

    // =========================================================================
    // 原生多媒体预览入口（支持图片/音视频/PDF/源文件）
    // =========================================================================
    private void OpenDriveFileNativePreview(WorkbenchDriveFileFullDto file)
    {
        if (file.IsArchive)
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowArchiveBrowserAsync(_store, XamlRoot, file);
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                string? previewUrl = null;
                string? downloadUrl = null;
                var cacheKey = $"drive_file_preview:{file.Id}";
                var kind = NativeMediaPreviewDialog.DetectKind(file.OriginalFilename, file.MimeType, false);
                var hasDiskCache = kind is NativeMediaPreviewDialog.MediaKind.Image or NativeMediaPreviewDialog.MediaKind.DesignWithPreview or NativeMediaPreviewDialog.MediaKind.Pdf
                    && LocalMediaCache.TryGetPreviewFilePath(cacheKey, out _);

                if (!hasDiskCache)
                {
                    if (kind is NativeMediaPreviewDialog.MediaKind.Video or NativeMediaPreviewDialog.MediaKind.Audio or NativeMediaPreviewDialog.MediaKind.Pdf)
                    {
                        var dl = await _store.Api.Workbench.GetFileDownloadAsync(file.Id).ConfigureAwait(false);
                        downloadUrl = dl?.DownloadUrl;
                    }
                    else
                    {
                        try
                        {
                            var prev = await _store.Api.Workbench.GetFilePreviewAsync(file.Id).ConfigureAwait(false);
                            previewUrl = prev?.PreviewUrl ?? prev?.DownloadUrl;
                        }
                        catch { }
                    }
                }

                var req = new NativeMediaPreviewRequest(
                    Title: file.EffectiveName,
                    FileName: file.OriginalFilename,
                    PreviewUrl: previewUrl,
                    DownloadUrl: downloadUrl,
                    MimeType: file.MimeType,
                    FileSize: file.FileSize,
                    DeliveryChannel: "网盘云端",
                    ResolveDownloadAsync: async () =>
                    {
                        var meta = await _store.Api.Workbench.GetFileDownloadAsync(file.Id).ConfigureAwait(false);
                        return (meta?.DownloadUrl, meta?.Filename ?? file.EffectiveName, meta?.FileSize ?? file.FileSize);
                    },
                    CacheKey: cacheKey);

                _store.RequestNativePreview(req);
            }
            catch (Exception ex)
            {
                _store.ShowToast($"获取预览失败：{ex.Message}", "warn");
            }
        });
    }

    private void OpenMaterialNativePreview(SystemAssetRowDto mat)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var effectiveName = !string.IsNullOrWhiteSpace(mat.OriginalFilename)
                    ? mat.OriginalFilename!
                    : (!string.IsNullOrWhiteSpace(mat.FileName) ? mat.FileName! : mat.DisplayTitle);
                var kind = NativeMediaPreviewDialog.DetectKind(effectiveName, mat.MimeType, !string.IsNullOrWhiteSpace(mat.PreviewUrl) || mat.PreviewAvailable);

                string? previewUrl = mat.PreviewUrl;
                string? downloadUrl = mat.DownloadUrl;
                long fileSize = 0;
                var channel = "云端";

                var cacheKey = $"mat_preview:{mat.SourceType}:{mat.Id}:{mat.ResourceId}";
                var hasDiskCache = kind is NativeMediaPreviewDialog.MediaKind.Image or NativeMediaPreviewDialog.MediaKind.DesignWithPreview or NativeMediaPreviewDialog.MediaKind.Pdf
                    && LocalMediaCache.TryGetPreviewFilePath(cacheKey, out _);

                if (!hasDiskCache)
                {
                    if (kind is NativeMediaPreviewDialog.MediaKind.Video or NativeMediaPreviewDialog.MediaKind.Audio or NativeMediaPreviewDialog.MediaKind.Pdf)
                    {
                        var dl = !string.IsNullOrWhiteSpace(mat.ResourceId) && string.Equals(mat.SourceType, "external", StringComparison.OrdinalIgnoreCase)
                            ? await _store.Api.AssetResources.DownloadExternalAssetAsync(mat.ResourceId!).ConfigureAwait(false)
                            : await _store.Api.AssetResources.DownloadSystemAssetAsync(mat.Id).ConfigureAwait(false);
                        downloadUrl = dl.DownloadUrl;
                        fileSize = dl.FileSize;
                        if (!string.IsNullOrWhiteSpace(dl.Filename)) effectiveName = dl.Filename;
                        if (dl.UsedLan) channel = "公司内网加速";
                    }
                    else if (string.IsNullOrWhiteSpace(previewUrl))
                    {
                        try
                        {
                            var prev = !string.IsNullOrWhiteSpace(mat.ResourceId) && string.Equals(mat.SourceType, "external", StringComparison.OrdinalIgnoreCase)
                                ? await _store.Api.AssetResources.PreviewExternalAssetAsync(mat.ResourceId!, "preview").ConfigureAwait(false)
                                : await _store.Api.AssetResources.PreviewSystemAssetAsync(mat.Id, "preview").ConfigureAwait(false);
                            previewUrl = prev.DownloadUrl;
                            if (prev.FileSize > 0) fileSize = prev.FileSize;
                            if (prev.UsedLan) channel = "公司内网加速";
                        }
                        catch { }
                    }
                }

                var req = new NativeMediaPreviewRequest(
                    Title: mat.DisplayTitle,
                    FileName: effectiveName,
                    PreviewUrl: previewUrl,
                    DownloadUrl: downloadUrl,
                    MimeType: mat.MimeType,
                    FileSize: fileSize,
                    DeliveryChannel: channel,
                    ResolveDownloadAsync: async () =>
                    {
                        var dl = !string.IsNullOrWhiteSpace(mat.ResourceId) && string.Equals(mat.SourceType, "external", StringComparison.OrdinalIgnoreCase)
                            ? await _store.Api.AssetResources.DownloadExternalAssetAsync(mat.ResourceId!).ConfigureAwait(false)
                            : await _store.Api.AssetResources.DownloadSystemAssetAsync(mat.Id).ConfigureAwait(false);
                        return (dl.DownloadUrl, string.IsNullOrWhiteSpace(dl.Filename) ? effectiveName : dl.Filename, dl.FileSize);
                    },
                    CacheKey: cacheKey);

                _store.RequestNativePreview(req);
            }
            catch (Exception ex)
            {
                _store.ShowToast($"获取素材预览失败：{ex.Message}", "warn");
            }
        });
    }

    // =========================================================================
    // 缩略图异步懒加载（并发 + 本地 SSD 二级缓存）
    // =========================================================================
    private async Task LoadPendingThumbnailsAsync()
    {
        CancelAndDisposeThumbCts();
        var cts = new CancellationTokenSource();
        _thumbCts = cts;

        var driveSnapshot = _pendingDriveThumbs.ToList();
        var materialSnapshot = _pendingMaterialThumbs.ToList();
        var clientMatSnapshot = _pendingClientMaterialThumbs.ToList();
        var urlSnapshot = _pendingUrlThumbs.ToList();
        ClearPendingThumbs();

        var tasks = new List<Task>(driveSnapshot.Count + materialSnapshot.Count + clientMatSnapshot.Count + urlSnapshot.Count);

        foreach (var item in driveSnapshot)
        {
            var captured = item;
            tasks.Add(Task.Run(async () =>
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    var bytes = await _store.LoadDriveThumbBytesAsync(captured.File, cts.Token).ConfigureAwait(false);
                    if (bytes != null && !cts.IsCancellationRequested)
                    {
                        _dq.TryEnqueue(() =>
                        {
                            if (cts.IsCancellationRequested) return;
                            captured.Img.Visibility = Visibility.Visible;
                            _ = SetImageBytesAsync(captured.Img, bytes, 320);
                        });
                    }
                }
                catch { }
            }, cts.Token));
        }

        foreach (var item in materialSnapshot)
        {
            var captured = item;
            tasks.Add(Task.Run(async () =>
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    var bytes = await _store.LoadMaterialThumbBytesAsync(captured.Material, cts.Token).ConfigureAwait(false);
                    if (bytes != null && !cts.IsCancellationRequested)
                    {
                        _dq.TryEnqueue(() =>
                        {
                            if (cts.IsCancellationRequested) return;
                            captured.Img.Visibility = Visibility.Visible;
                            _ = SetImageBytesAsync(captured.Img, bytes, 320);
                        });
                    }
                }
                catch { }
            }, cts.Token));
        }

        foreach (var item in clientMatSnapshot)
        {
            var captured = item;
            tasks.Add(Task.Run(async () =>
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    var bytes = await _store.LoadClientMaterialThumbBytesAsync(captured.ClientMat, cts.Token).ConfigureAwait(false);
                    if (bytes != null && !cts.IsCancellationRequested)
                    {
                        _dq.TryEnqueue(() =>
                        {
                            if (cts.IsCancellationRequested) return;
                            captured.Img.Visibility = Visibility.Visible;
                            _ = SetImageBytesAsync(captured.Img, bytes, 320);
                        });
                    }
                }
                catch { }
            }, cts.Token));
        }

        foreach (var item in urlSnapshot)
        {
            var captured = item;
            tasks.Add(Task.Run(async () =>
            {
                if (cts.IsCancellationRequested) return;
                try
                {
                    var bytes = await _store.LoadUrlThumbBytesAsync(captured.Url, cts.Token).ConfigureAwait(false);
                    if (bytes != null && !cts.IsCancellationRequested)
                    {
                        _dq.TryEnqueue(() =>
                        {
                            if (cts.IsCancellationRequested) return;
                            captured.Img.Visibility = Visibility.Visible;
                            _ = SetImageBytesAsync(captured.Img, bytes, 320);
                        });
                    }
                }
                catch { }
            }, cts.Token));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task SetImageBytesAsync(Image img, byte[] bytes, int decodeWidth = 320)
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
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            await bmp.SetSourceAsync(stream);
            img.Source = bmp;
        }
        catch { }
    }

    // =========================================================================
    // 文件类型视觉映射与业务文案本地化
    // =========================================================================
    private static (string Label, Windows.UI.Color BgColor) GetFileTypeVisual(string? filename, string? mimeType = null)
    {
        var ext = Path.GetExtension(filename ?? "").ToLowerInvariant();
        if (!string.IsNullOrEmpty(ext))
        {
            var mapped = ext switch
            {
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff" => ("IMG", Windows.UI.Color.FromArgb(255, 74, 144, 217)),
                ".psd" or ".psb" => ("PSD", Windows.UI.Color.FromArgb(255, 142, 68, 173)),
                ".ai" or ".eps" or ".svg" => ("AI", Windows.UI.Color.FromArgb(255, 230, 126, 34)),
                ".pdf" => ("PDF", Windows.UI.Color.FromArgb(255, 192, 57, 43)),
                ".mp4" or ".mov" or ".avi" or ".mkv" or ".wmv" or ".webm" or ".m4v" => ("MP4", Windows.UI.Color.FromArgb(255, 211, 84, 0)),
                ".mp3" or ".wav" or ".m4a" or ".flac" or ".ogg" or ".aac" => ("AUD", Windows.UI.Color.FromArgb(255, 22, 160, 133)),
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".tgz" => ("ZIP", Windows.UI.Color.FromArgb(255, 243, 156, 18)),
                ".xlsx" or ".xls" or ".csv" => ("XLS", Windows.UI.Color.FromArgb(255, 39, 174, 96)),
                ".docx" or ".doc" => ("DOC", Windows.UI.Color.FromArgb(255, 41, 128, 185)),
                _ => ((string?)null, default(Windows.UI.Color))
            };
            if (mapped.Item1 != null) return (mapped.Item1, mapped.Item2);
        }

        var mime = (mimeType ?? "").ToLowerInvariant();
        if (mime.Contains("photoshop", StringComparison.Ordinal) || mime.Contains("vnd.adobe", StringComparison.Ordinal))
            return ("PSD", Windows.UI.Color.FromArgb(255, 142, 68, 173));
        if (mime.StartsWith("image/", StringComparison.Ordinal))
            return ("IMG", Windows.UI.Color.FromArgb(255, 74, 144, 217));
        if (mime.StartsWith("video/", StringComparison.Ordinal))
            return ("MP4", Windows.UI.Color.FromArgb(255, 211, 84, 0));
        if (mime.StartsWith("audio/", StringComparison.Ordinal))
            return ("AUD", Windows.UI.Color.FromArgb(255, 22, 160, 133));
        if (mime == "application/pdf")
            return ("PDF", Windows.UI.Color.FromArgb(255, 192, 57, 43));
        if (mime.Contains("zip", StringComparison.Ordinal) || mime.Contains("compressed", StringComparison.Ordinal))
            return ("ZIP", Windows.UI.Color.FromArgb(255, 243, 156, 18));

        return ("FILE", Windows.UI.Color.FromArgb(255, 127, 140, 141));
    }

    private static string GetFileTypeIcon(string? filename, string? mimeType = null)
    {
        var (label, _) = GetFileTypeVisual(filename, mimeType);
        return label switch
        {
            "IMG" => "img",
            "PSD" or "AI" => "edit",
            "MP4" or "AUD" => "video",
            "ZIP" => "archive",
            _ => "doc"
        };
    }

    private static string FormatQcStatus(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "" => "已入库",
        "submitted" => "已提交",
        "pending" or "queued" => "待质检",
        "passed" or "approved" or "ok" => "质检通过",
        "rejected" or "failed" or "returned" => "已退回",
        "voided" or "cancelled" => "已作废",
        _ => status!
    };

    private static string FormatBusinessLane(string? lane) => (lane ?? "").Trim().ToLowerInvariant() switch
    {
        "" or "normal" or "regular" or "standard" => "常规",
        "customization" or "custom" => "定制",
        "urgent" or "rush" => "加急",
        "video" => "视频",
        "template" => "模板",
        "ecommerce" => "电商",
        _ => lane!
    };

    private static string FormatMaterialSource(string? sourceLabel, string? sourceType)
    {
        if (!string.IsNullOrWhiteSpace(sourceLabel)) return sourceLabel!;
        return (sourceType ?? "").Trim().ToLowerInvariant() switch
        {
            "system" or "resource_group" => "任务资源组",
            "external" => "外部云盘",
            "drive" => "素材网盘",
            _ => string.IsNullOrWhiteSpace(sourceType) ? "系统资源" : sourceType!
        };
    }

    private static string FormatDisplayTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        if (DateTimeOffset.TryParse(raw, out var dto))
            return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        return raw!;
    }

    // =========================================================================
    // 通用辅助
    // =========================================================================
    private Border EmptyHint(string text, ThemePalette p) => UiHelpers.Card(new TextBlock
    {
        Text = text,
        FontSize = S(13),
        Foreground = UiHelpers.Brush(p.Muted),
        HorizontalAlignment = HorizontalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(12, 24, 12, 24)
    }, p);
}
