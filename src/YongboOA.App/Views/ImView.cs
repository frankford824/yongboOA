using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core;
using YongboOA.Core.Api;
using YongboOA.Core.Models;
using YongboOA.Core.Services;

namespace YongboOA.App.Views;

/// <summary>
/// 永箔企业消息工作台：部门/店铺频道与一对一私聊、SQLite 离线队列与增同步、临时协作人管理，
/// 以及可随时展开/收起的右侧「经营快查」侧栏（SKU 成本/定稿取图与订单独立快查）。
/// </summary>
public sealed partial class ImView : Grid
{
    private readonly WorkspaceStore store;
    private readonly ImClient api;
    private ThemePalette P => store.Settings.CurrentPalette;
    private double S(double size) => store.Settings.ScaleUi(size);

    // 左侧会话目录
    private readonly TextBox channelFilter = new();
    private readonly StackPanel channelList = new() { Spacing = 2, Padding = new Thickness(8, 4, 8, 16) };
    private readonly TextBlock channelSummary = new() { VerticalAlignment = VerticalAlignment.Center };

    // 主会话区头部 + 内联搜索条 + 只读横幅
    private readonly Border headerIconHost = new();
    private readonly TextBlock titleText = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border liveDot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock statusText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border readOnlyBanner = new() { Visibility = Visibility.Collapsed };
    private readonly Border searchStrip = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox searchInput = new();
    private readonly TextBlock searchSummary = new();
    private readonly StackPanel searchResultsPanel = new() { Spacing = 4 };
    private Button manageButton = null!;
    private Button searchToggleButton = null!;
    private Button quickLookupToggleButton = null!;

    // 时间线
    private readonly ScrollViewer historyScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel timeline = new() { Spacing = 8, Padding = new Thickness(24, 16, 24, 20) };
    private readonly Border loadOlderHost = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };

    // 底部输入框
    private readonly Border composerFrame = new();
    private readonly TextBox composeBox = new();
    private Button sendButton = null!;
    private readonly Border quoteBanner = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock quoteText = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private string conversationFilter = "all";

    // 悬浮通知（零抖动）
    private readonly Border noticeBanner = new()
    {
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 9, 10, 9),
        BorderThickness = new Thickness(1),
        Margin = new Thickness(0, 12, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        MaxWidth = 520,
        Visibility = Visibility.Collapsed
    };
    private readonly TextBlock noticeText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    // 响应式布局列与断点状态
    private readonly ColumnDefinition leftRailCol = new() { Width = new GridLength(284) };
    private readonly ColumnDefinition centerPaneCol = new() { Width = new GridLength(1, GridUnitType.Star) };
    private FrameworkElement leftRailHost = null!;
    private FrameworkElement centerPaneHost = null!;
    private Border composerWrap = null!;
    private Button narrowBackBtn = null!;
    private bool isNarrowLayout;
    private bool narrowShowingChat;
    private double currentBubbleMaxWidth = 620;

    // 右侧经营快查侧栏
    private readonly ColumnDefinition quickLookupCol = new() { Width = new GridLength(0) };
    private readonly Border quickLookupHost = new() { Visibility = Visibility.Collapsed };
    private bool quickLookupOpen;

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer noticeTimer;
    private CancellationTokenSource? lifetime;
    private ImCache? cache;
    private SessionBootstrapSnapshot? identity;
    private IReadOnlyList<ImConversation> channels = [];
    private ImConversation? selected;
    private bool polling;
    private bool realtimeConnected;
    private bool syncOnline;
    private long before = long.MaxValue;
    private long shownLast;
    private bool older;
    private int searchGeneration;

    private bool Own => IsLoaded && identity is not null && store.IsLiveConnected && ReferenceEquals(store.LiveSession, identity);

    public ImView(WorkspaceStore state)
    {
        store = state;
        api = new ImClient(state.Api.Transport);

        Background = UiHelpers.Brush(P.Bg);
        RequestedTheme = P.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        UiHelpers.ApplyAccentResources(Resources, P);

        var root = new Grid();
        root.ColumnDefinitions.Add(leftRailCol);
        root.ColumnDefinitions.Add(centerPaneCol);
        root.ColumnDefinitions.Add(quickLookupCol);

        leftRailHost = BuildLeftRail();
        root.Children.Add(leftRailHost);

        centerPaneHost = BuildCenterPane();
        Grid.SetColumn(centerPaneHost, 1);
        root.Children.Add(centerPaneHost);

        quickLookupHost.BorderBrush = UiHelpers.Brush(P.Line);
        quickLookupHost.BorderThickness = new Thickness(1, 0, 0, 0);
        quickLookupHost.Background = UiHelpers.Brush(P.Feed);
        quickLookupHost.Child = BuildQuickLookupDrawer();
        Grid.SetColumn(quickLookupHost, 2);
        root.Children.Add(quickLookupHost);

        Children.Add(root);
        Children.Add(BuildNoticeOverlay());

        SizeChanged += (_, e) => ApplyResponsiveLayout(e.NewSize.Width);

        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.Tick += (_, _) => _ = Sync();

        noticeTimer = DispatcherQueue.CreateTimer();
        noticeTimer.Interval = TimeSpan.FromSeconds(3.5);
        noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); noticeBanner.Visibility = Visibility.Collapsed; };

        Loaded += OnLoad;
        Unloaded += OnUnload;

        RenderChannels();
        RenderConversation();
    }

    private FrameworkElement BuildLeftRail()
    {
        var rail = new Grid { Background = UiHelpers.Brush(P.Feed) };
        rail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 顶部标题与「找同事」入口
        var header = new Grid { Padding = new Thickness(16, 14, 12, 10), ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = "企业消息",
            FontSize = S(16),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.Fg)
        });
        channelSummary.FontSize = S(11);
        channelSummary.Foreground = UiHelpers.Brush(P.Muted);
        channelSummary.Text = "工作频道、群聊和私聊";
        titleStack.Children.Add(channelSummary);
        header.Children.Add(titleStack);

        var findBtn = BuildIconLabelButton("plus", "新建", accent: true, () => { });
        var newChat = new MenuFlyout();
        AddMenuItem(newChat, "新建群聊", () => _ = PickGroupPeople());
        AddMenuItem(newChat, "找同事私聊", () => _ = PickPerson(false));
        findBtn.Flyout = newChat;
        Grid.SetColumn(findBtn, 1);
        header.Children.Add(findBtn);
        rail.Children.Add(header);

        // 本地快速筛选框
        var filterWrap = new Border
        {
            Margin = new Thickness(12, 0, 12, 10),
            CornerRadius = new CornerRadius(8),
            Background = UiHelpers.Brush(P.Card),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 0, 6, 0)
        };
        var filterRow = new Grid { ColumnSpacing = 6 };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterRow.Children.Add(UiHelpers.Icon("search", 12, UiHelpers.Brush(P.Muted)));

        channelFilter.PlaceholderText = "搜索会话…";
        channelFilter.FontSize = S(12.5);
        channelFilter.Padding = new Thickness(4, 6, 4, 6);
        channelFilter.MinHeight = 30;
        ApplyBorderlessInputStyle(channelFilter, filterWrap);
        channelFilter.TextChanged += (_, _) => RenderChannels();
        Grid.SetColumn(channelFilter, 1);
        filterRow.Children.Add(channelFilter);
        filterWrap.Child = filterRow;
        Grid.SetRow(filterWrap, 1);
        rail.Children.Add(filterWrap);

        var filters = new Grid { ColumnSpacing = 4, Margin = new Thickness(12, 0, 12, 8) };
        var filterDefs = new[] { ("all", "全部"), ("group", "群聊"), ("work", "频道"), ("direct", "私聊") };
        var filterButtons = new List<(string Kind, Button Btn)>();
        void PaintFilterTabs()
        {
            foreach (var (k, btn) in filterButtons)
            {
                var active = conversationFilter == k;
                btn.Background = active ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card);
                btn.BorderBrush = active ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.Line);
                if (btn.Content is TextBlock tb)
                {
                    tb.Foreground = UiHelpers.Brush(active ? P.AccentFg : P.Sub);
                    tb.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }
        for (var i = 0; i < filterDefs.Length; i++)
        {
            filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (kind, label) = filterDefs[i];
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(4, 4, 4, 4),
                MinHeight = 26,
                MinWidth = 0,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Content = new TextBlock { Text = label, FontSize = S(11.5), HorizontalAlignment = HorizontalAlignment.Center }
            };
            btn.Click += (_, _) => { conversationFilter = kind; PaintFilterTabs(); RenderChannels(); };
            Grid.SetColumn(btn, i);
            filters.Children.Add(btn);
            filterButtons.Add((kind, btn));
        }
        PaintFilterTabs();
        rail.RowDefinitions.Insert(2, new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(filters, 2);
        rail.Children.Add(filters);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = channelList
        };
        Grid.SetRow(scroll, 3);
        rail.Children.Add(scroll);

        return new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = rail
        };
    }

    private FrameworkElement BuildCenterPane()
    {
        var pane = new Grid { Background = UiHelpers.Brush(P.Bg) };
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Read-only / Search strip
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Timeline
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Composer

        // 1. 单行架构顶栏（含窄屏返回会话列表入口）
        var header = new Grid { Padding = new Thickness(20, 11, 18, 11), ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        narrowBackBtn = BuildIconLabelButton("chevron.left", "会话", accent: false, () =>
        {
            narrowShowingChat = false;
            ApplyResponsiveLayout(ActualWidth);
        });
        narrowBackBtn.Visibility = Visibility.Collapsed;
        header.Children.Add(narrowBackBtn);

        headerIconHost.Width = 36;
        headerIconHost.Height = 36;
        headerIconHost.CornerRadius = new CornerRadius(10);
        headerIconHost.Background = UiHelpers.Brush(P.AccentSoft);
        headerIconHost.BorderBrush = UiHelpers.Brush(P.AccentLine);
        headerIconHost.BorderThickness = new Thickness(1);
        headerIconHost.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(headerIconHost, 1);
        header.Children.Add(headerIconHost);

        var titleCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleText.FontSize = S(15.5);
        titleText.FontWeight = FontWeights.SemiBold;
        titleText.Foreground = UiHelpers.Brush(P.Fg);
        titleText.Text = "企业消息";
        titleCol.Children.Add(titleText);

        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        liveDot.Background = UiHelpers.Brush(P.Gold);
        statusText.FontSize = S(11.5);
        statusText.Foreground = UiHelpers.Brush(P.Sub);
        statusText.Text = "正在连接 OA 消息服务…";
        statusRow.Children.Add(liveDot);
        statusRow.Children.Add(statusText);
        titleCol.Children.Add(statusRow);
        Grid.SetColumn(titleCol, 2);
        header.Children.Add(titleCol);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        searchToggleButton = BuildIconLabelButton("search", "查消息", accent: false, ToggleInlineSearch);
        manageButton = BuildIconLabelButton("people", "成员", accent: false, () =>
        {
            if (selected is { Kind: "group" } group) _ = ShowGroup(group);
            else _ = Manage();
        });
        manageButton.Visibility = Visibility.Collapsed;
        quickLookupToggleButton = BuildIconLabelButton("box", "经营快查", accent: false, () => SetQuickLookupOpen(!quickLookupOpen));
        actions.Children.Add(searchToggleButton);
        actions.Children.Add(manageButton);
        actions.Children.Add(quickLookupToggleButton);
        chatSettings = BuildIconLabelButton("gear", "更多", accent: false, () => { });
        actions.Children.Add(chatSettings);
        Grid.SetColumn(actions, 3);
        header.Children.Add(actions);

        var headerBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = UiHelpers.Brush(P.Bg),
            Child = header
        };
        pane.Children.Add(headerBorder);

        // 2. 辅助横幅区（只读提示 + 内联消息检索条）
        var bannerHost = new StackPanel { Spacing = 0 };
        BuildReadOnlyBanner();
        BuildInlineSearchStrip();
        bannerHost.Children.Add(readOnlyBanner);
        BuildPinnedStrip();
        bannerHost.Children.Add(pinnedStrip);
        bannerHost.Children.Add(searchStrip);
        Grid.SetRow(bannerHost, 1);
        pane.Children.Add(bannerHost);

        // 3. 消息时间线（全宽自适应阅读流，彻底消除宽屏中轴空洞）
        var olderBtn = UiHelpers.QuietButton("加载更早消息", P, S(12), false, LoadOlderMessages);
        loadOlderHost.Child = olderBtn;
        var timelineOuter = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        timelineOuter.Children.Add(loadOlderHost);
        timelineOuter.Children.Add(timeline);
        historyScroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        historyScroll.Content = timelineOuter;
        var historyHost = new Grid();
        historyHost.Children.Add(historyScroll);

        // 悬浮「回到最新 ↓」按钮：高不透明度实色浮层 + 独立投影层级，避免贴在图片消息上糊成一团
        var jumpHoverBg = P.IsDark ? UiHelpers.Brush(255, 58, 58, 68) : UiHelpers.Brush(255, 244, 246, 250);
        var jumpLatest = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "回到最新", FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(P.Fg), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "↓", FontSize = S(12), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(P.AccentFg), VerticalAlignment = VerticalAlignment.Center }
                }
            },
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 7, 14, 7),
            Background = ElevatedSurfaceBrush(),
            BorderBrush = ElevatedBorderBrush(),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 22, 14)
        };
        jumpLatest.Resources["ButtonBackgroundPointerOver"] = jumpHoverBg;
        jumpLatest.Resources["ButtonBackgroundPressed"] = jumpHoverBg;
        jumpLatest.Resources["ButtonBorderBrushPointerOver"] = UiHelpers.Brush(P.AccentLine);
        jumpLatest.Resources["ButtonBorderBrushPressed"] = UiHelpers.Brush(P.AccentLine);
        ApplyElevation(jumpLatest, historyScroll, 28f);
        jumpLatest.Click += (_, _) =>
        {
            before = long.MaxValue;
            older = false;
            RenderConversation();
            DispatcherQueue.TryEnqueue(() => historyScroll.ChangeView(null, historyScroll.ScrollableHeight, null, true));
        };
        historyHost.Children.Add(jumpLatest);
        historyScroll.ViewChanged += (_, _) =>
            jumpLatest.Visibility = older || historyScroll.ScrollableHeight - historyScroll.VerticalOffset > 100 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(historyHost, 2);
        pane.Children.Add(historyHost);

        // 4. 底部输入区
        var footer = BuildComposer();
        Grid.SetRow(footer, 3);
        pane.Children.Add(footer);

        // 整个主会话面板支持拖拽图片/文件发送
        pane.AllowDrop = true;
        pane.DragOver += (_, e) =>
        {
            if (selected is { ReadOnly: false } && e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                if (e.DragUIOverride != null)
                {
                    e.DragUIOverride.Caption = "松手发送到当前会话";
                    e.DragUIOverride.IsCaptionVisible = true;
                }
                composerFrame.BorderBrush = UiHelpers.Brush(P.AccentLine);
            }
        };
        pane.DragLeave += (_, _) => composerFrame.BorderBrush = UiHelpers.Brush(P.LineStrong);
        pane.Drop += async (_, e) =>
        {
            composerFrame.BorderBrush = UiHelpers.Brush(P.LineStrong);
            if (!Own || selected is not { ReadOnly: false } room) return;
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = items.OfType<IStorageFile>()
                    .Select(f => f.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                    .ToList();
                if (paths.Count > 0)
                    await UploadAndAttachFilesAsync(room, paths);
            }
            catch (Exception ex)
            {
                ShowNotice($"拖入文件失败：{ex.Message}", true);
            }
        };

        return pane;
    }

    private void BuildReadOnlyBanner()
    {
        readOnlyBanner.Background = UiHelpers.Brush(P.IsDark ? new RgbColor(40, 32, 34) : new RgbColor(253, 245, 242));
        readOnlyBanner.BorderBrush = UiHelpers.Brush(P.Line);
        readOnlyBanner.BorderThickness = new Thickness(0, 0, 0, 1);
        readOnlyBanner.Padding = new Thickness(22, 8, 22, 8);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(UiHelpers.Icon("lock", 13, UiHelpers.Brush(P.Gold)));
        row.Children.Add(new TextBlock
        {
            Text = "对方账号已停用 · 当前对话为只读模式，仍可浏览与检索两年留存期内的历史消息。",
            FontSize = S(12),
            Foreground = UiHelpers.Brush(P.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        readOnlyBanner.Child = row;
    }

    private void BuildInlineSearchStrip()
    {
        searchStrip.Background = UiHelpers.Brush(P.Feed);
        searchStrip.BorderBrush = UiHelpers.Brush(P.Line);
        searchStrip.BorderThickness = new Thickness(0, 0, 0, 1);
        searchStrip.Padding = new Thickness(20, 10, 18, 10);

        var stack = new StackPanel { Spacing = 8 };
        var bar = new Grid { ColumnSpacing = 8 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        searchInput.PlaceholderText = "在当前会话中搜索消息内容（支持云端与离线本地缓存）…";
        searchInput.FontSize = S(12.5);
        searchInput.TextChanged += (_, _) => _ = RunInlineSearchAsync();
        bar.Children.Add(searchInput);

        searchSummary.FontSize = S(11.5);
        searchSummary.Foreground = UiHelpers.Brush(P.Muted);
        searchSummary.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(searchSummary, 1);
        bar.Children.Add(searchSummary);

        var closeBtn = UiHelpers.GhostButton("收起", P, S(12), () => ToggleInlineSearch());
        Grid.SetColumn(closeBtn, 2);
        bar.Children.Add(closeBtn);
        stack.Children.Add(bar);

        var resultsScroll = new ScrollViewer
        {
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = searchResultsPanel
        };
        stack.Children.Add(resultsScroll);
        searchStrip.Child = stack;
    }

    private FrameworkElement BuildComposer()
    {
        composerWrap = new Border
        {
            Padding = new Thickness(24, 10, 24, 16),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = UiHelpers.Brush(P.Bg)
        };

        var outer = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };

        // 引用回复预览条
        quoteBanner.CornerRadius = new CornerRadius(7);
        quoteBanner.Background = UiHelpers.Brush(P.AccentSoft);
        quoteBanner.BorderBrush = UiHelpers.Brush(P.AccentLine);
        quoteBanner.BorderThickness = new Thickness(1);
        quoteBanner.Padding = new Thickness(10, 5, 8, 5);
        var quoteRow = new Grid { ColumnSpacing = 8 };
        quoteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        quoteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        quoteText.FontSize = S(11.5);
        quoteText.Foreground = UiHelpers.Brush(P.AccentFg);
        quoteText.VerticalAlignment = VerticalAlignment.Center;
        quoteRow.Children.Add(quoteText);
        var clearQuote = UiHelpers.GhostButton("取消引用", P, S(11), ClearQuote);
        Grid.SetColumn(clearQuote, 1);
        quoteRow.Children.Add(clearQuote);
        quoteBanner.Child = quoteRow;
        outer.Children.Add(quoteBanner);
        BuildAttachmentStrip();
        outer.Children.Add(attachmentStrip);

        // 现代桌面端专业输入卡片（顶部轻量工具栏 + 无边框自动增高编辑区 + 底部快捷提示与发送按钮）
        composerFrame.CornerRadius = new CornerRadius(12);
        composerFrame.Background = UiHelpers.Brush(P.Card);
        composerFrame.BorderBrush = UiHelpers.Brush(P.LineStrong);
        composerFrame.BorderThickness = new Thickness(1);
        composerFrame.Padding = new Thickness(0);

        var inner = new Grid();
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: 顶部轻量工具条（透明悬浮按钮，无杂乱小方框）
        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var emoji = BuildMiniActionChip("smile", "表情", () => { });
        emoji.Flyout = BuildEmojiFlyout();
        quickRow.Children.Add(emoji);
        var file = BuildMiniActionChip("img", "附件", () => { });
        var attachments = new MenuFlyout();
        AddMenuItem(attachments, "添加本机文件", () => _ = UploadChatFile());
        AddMenuItem(attachments, "查找并引用已定稿资产", () => OpenQuickLookup("sku"));
        AddMenuItem(attachments, "分享业务卡片（任务 / SKU / 费用单）", () => { if (selected != null) _ = ShareBusinessCard(selected); });
        file.Flyout = attachments;
        quickRow.Children.Add(file);
        quickRow.Children.Add(new Border { Width = 1, Height = 14, Background = UiHelpers.Brush(P.Line), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        quickRow.Children.Add(BuildMiniActionChip("box", "SKU 快查", () => OpenQuickLookup("sku")));
        quickRow.Children.Add(BuildMiniActionChip("list", "查订单", () => OpenQuickLookup("order")));
        quickRow.Children.Add(BuildMiniActionChip("todo", "发起任务", () => _ = ComposeTask()));

        var topToolsBorder = new Border
        {
            Padding = new Thickness(8, 6, 10, 6),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = quickRow
        };
        inner.Children.Add(topToolsBorder);

        // Row 1: 宽敞无边框多行输入框（彻底屏蔽 WinUI 3 默认红框聚焦态，改由外层卡片柔和高亮）
        composeBox.PlaceholderText = "输入消息，Enter 发送，Shift+Enter 换行";
        composeBox.AcceptsReturn = true;
        composeBox.TextWrapping = TextWrapping.Wrap;
        composeBox.MinHeight = 64;
        composeBox.MaxHeight = 160;
        composeBox.FontSize = S(13.5);
        composeBox.Padding = new Thickness(4, 2, 4, 2);
        ScrollViewer.SetVerticalScrollBarVisibility(composeBox, ScrollBarVisibility.Auto);
        ApplyBorderlessInputStyle(composeBox, composerFrame);

        var composing = false;
        composeBox.TextCompositionStarted += (_, _) => composing = true;
        composeBox.TextCompositionEnded += (_, _) => composing = false;
        composeBox.LostFocus += (_, _) => composing = false;
        composeBox.PreviewKeyDown += (_, e) =>
        {
            var ctrlDown = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            // Ctrl+V 粘贴剪贴板中的文件、图片或截图（WinUI 3 TextBox.Paste 在无纯文本时不触发，必须在 PreviewKeyDown 拦截）
            if (e.Key == VirtualKey.V && ctrlDown && !composing)
            {
                try
                {
                    var clip = Clipboard.GetContent();
                    if (clip != null && (clip.Contains(StandardDataFormats.StorageItems) || clip.Contains(StandardDataFormats.Bitmap)))
                    {
                        e.Handled = true;
                        _ = HandleClipboardPasteAsync();
                        return;
                    }
                }
                catch { /* 剪贴板短暂被占用时回退默认文本粘贴 */ }
            }

            if (e.Key == VirtualKey.Enter && !composing)
            {
                var shiftDown = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                if (!shiftDown)
                {
                    e.Handled = true;
                    Send();
                }
            }
        };
        composeBox.Paste += (_, e) =>
        {
            try
            {
                var clip = Clipboard.GetContent();
                if (clip != null && (clip.Contains(StandardDataFormats.StorageItems) || clip.Contains(StandardDataFormats.Bitmap)))
                {
                    e.Handled = true;
                    _ = HandleClipboardPasteAsync();
                }
            }
            catch { }
        };

        var editorHost = new Border
        {
            Padding = new Thickness(12, 8, 12, 4),
            Child = composeBox
        };
        Grid.SetRow(editorHost, 1);
        inner.Children.Add(editorHost);

        // Row 2: 底部发送与快捷键提示栏
        var footer = new Grid { Padding = new Thickness(14, 4, 10, 9), ColumnSpacing = 10 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var hintText = new TextBlock
        {
            Text = "Enter 发送 · Shift+Enter 换行 · 支持 Ctrl+V 粘贴截图/文件与拖拽发送",
            FontSize = S(11),
            Foreground = UiHelpers.Brush(P.Muted),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        footer.Children.Add(hintText);

        sendButton = UiHelpers.PrimaryButton("发送", P, S(12.5), Send);
        sendButton.Padding = new Thickness(16, 6, 16, 6);
        sendButton.CornerRadius = new CornerRadius(8);
        Grid.SetColumn(sendButton, 1);
        footer.Children.Add(sendButton);

        Grid.SetRow(footer, 2);
        inner.Children.Add(footer);
        composerFrame.Child = inner;
        outer.Children.Add(composerFrame);

        composerWrap.Child = outer;
        return composerWrap;
    }

    /// <summary>彻底清除 WinUI 3 TextBox 默认 Focused/PointerOver 边框与底色泄漏，改由外层容器柔和响应焦点。</summary>
    private void ApplyBorderlessInputStyle(TextBox box, Border? outerFrame = null)
    {
        var transparent = new SolidColorBrush(Colors.Transparent);
        var fg = UiHelpers.Brush(P.Fg);
        var muted = UiHelpers.Brush(P.Muted);

        box.BorderThickness = new Thickness(0);
        box.BorderBrush = transparent;
        box.Background = transparent;
        box.Foreground = fg;
        box.PlaceholderForeground = muted;
        box.UseSystemFocusVisuals = false;

        box.Resources["TextControlBackground"] = transparent;
        box.Resources["TextControlBackgroundPointerOver"] = transparent;
        box.Resources["TextControlBackgroundFocused"] = transparent;
        box.Resources["TextControlBackgroundDisabled"] = transparent;
        box.Resources["TextControlBorderBrush"] = transparent;
        box.Resources["TextControlBorderBrushPointerOver"] = transparent;
        box.Resources["TextControlBorderBrushFocused"] = transparent;
        box.Resources["TextControlBorderBrushDisabled"] = transparent;
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        box.Resources["TextControlForeground"] = fg;
        box.Resources["TextControlForegroundPointerOver"] = fg;
        box.Resources["TextControlForegroundFocused"] = fg;
        box.Resources["TextControlPlaceholderForeground"] = muted;
        box.Resources["TextControlPlaceholderForegroundPointerOver"] = muted;
        box.Resources["TextControlPlaceholderForegroundFocused"] = muted;

        if (outerFrame != null)
        {
            box.GotFocus += (_, _) => outerFrame.BorderBrush = UiHelpers.Brush(P.AccentLine);
            box.LostFocus += (_, _) => outerFrame.BorderBrush = UiHelpers.Brush(P.LineStrong);
        }
    }

    private FrameworkElement BuildNoticeOverlay()
    {
        noticeBanner.Background = ElevatedSurfaceBrush();
        noticeBanner.BorderBrush = ElevatedBorderBrush();
        ApplyElevation(noticeBanner, null, 32f);
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        noticeText.FontSize = S(12.5);
        noticeText.Foreground = UiHelpers.Brush(P.Fg);
        row.Children.Add(noticeText);
        var close = UiHelpers.GhostButton("×", P, S(13), () => { noticeTimer.Stop(); noticeBanner.Visibility = Visibility.Collapsed; });
        close.Padding = new Thickness(6, 2, 6, 2);
        Grid.SetColumn(close, 1);
        row.Children.Add(close);
        noticeBanner.Child = row;
        return noticeBanner;
    }

    private void ShowNotice(string text, bool isError = false)
    {
        noticeText.Text = text;
        noticeBanner.BorderBrush = isError ? UiHelpers.Brush(P.Bad) : UiHelpers.Brush(P.AccentLine);
        noticeBanner.Visibility = Visibility.Visible;
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    // ==================== 生命周期与同步 ====================

    private void OnLoad(object sender, RoutedEventArgs e)
    {
        identity = store.LiveSession;
        if (!Own) return;
        if (store.Api.Transport.BaseAddress.Host != "oa.yongbo.cloud"
            || store.Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetConnectionState(false, "请使用 oa.yongbo.cloud 的统一 OA 登录");
            return;
        }

        lifetime = new CancellationTokenSource();
        try
        {
            cache = new ImCache(Path.Combine(AppPaths.DataDirectory, $"im-oa-{identity!.User.Id}.sqlite"));
        }
        catch (Exception ex)
        {
            SetConnectionState(false, "无法打开本地消息缓存：" + ex.Message);
            return;
        }

        // 先从 SQLite 秒级还原上次授权的会话列表与离线待发消息（断网启动亦可浏览和取消待发！）
        var cachedConversations = cache.Conversations();
        if (cachedConversations.Count > 0)
            ApplyConversationList(cachedConversations, selected?.Id);

        timer.Start();
        _ = Sync();
        _ = Realtime(lifetime.Token);
    }

    private void OnUnload(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        noticeTimer.Stop();
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        cache?.Dispose();
        cache = null;
        identity = null;
        realtimeConnected = false;
        syncOnline = false;
        channels = [];
        drafts.Clear();
        reportedReads.Clear();
        composeBox.Text = "";
        ClearQuote();
        SetAttachment(null);
        selected = null;
        timeline.Children.Clear();
        channelList.Children.Clear();
    }

    private async Task Realtime(CancellationToken ct)
    {
        void SetRealtimeConnected(bool connected) => DispatcherQueue.TryEnqueue(() =>
        {
            if (ct.IsCancellationRequested || !Own) return;
            realtimeConnected = connected;
            UpdateStatusIndicator();
        });

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await api.ListenAsync(
                    () => SetRealtimeConnected(true),
                    () => DispatcherQueue.TryEnqueue(() => _ = Sync()), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch { }
            finally { SetRealtimeConnected(false); }

            try { await Task.Delay(1500, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task Sync()
    {
        if (!Own || lifetime == null || cache == null || polling) return;
        var c = cache;
        var ct = lifetime.Token;
        polling = true;
        try
        {
            var list = await api.List(ct);
            if (ct.IsCancellationRequested || !Own) return;
            c.PurgeUnauthorized(list);
            if (!channels.SequenceEqual(list))
                ApplyConversationList(list, selected?.Id);

            foreach (var item in c.Pending().Where(x => x.Error == null))
            {
                try
                {
                    await api.Send(item.Conversation, item.Key, item.Body, ct, item.ReplyTo, item.Attachment);
                    if (ct.IsCancellationRequested || !Own) return;
                }
                catch (YongboApiException ex) when (ex.IsConflict || ex.IsForbidden || (int)ex.StatusCode == 400)
                {
                    if (!ct.IsCancellationRequested && Own)
                        c.Fail(item.Key, ex.UserFriendlyMessage);
                }
            }

            foreach (var item in list.OrderByDescending(x => x.Id == selected?.Id))
            {
                if (c.Cursor(item.Id) == item.Last && item.Id != selected?.Id) continue;
                for (var i = 0; i < 30; i++)
                {
                    ImPage page;
                    try
                    {
                        page = await api.History(item.Id, c.Cursor(item.Id), ct);
                    }
                    catch (YongboApiException ex) when (ex.IsForbidden)
                    {
                        if (!ct.IsCancellationRequested && Own)
                        {
                            var allowed = channels.Where(x => x.Id != item.Id).ToList();
                            c.PurgeUnauthorized(allowed);
                            ApplyConversationList(allowed, selected?.Id);
                        }
                        break;
                    }

                    if (ct.IsCancellationRequested || !Own) return;
                    c.Apply(item.Id, page);
                    if (!page.More) break;
                }

                if (item.Id == selected?.Id)
                    RenderConversation();
            }

            if (selected is { } active && !older && historyScroll.ScrollableHeight - historyScroll.VerticalOffset < 120
                && YongboOA.App.Platform.Win32WindowHelper.IsForeground(App.CurrentApp.MainWindow))
            {
                var read = c.Cursor(active.Id);
                c.MarkRead(active.Id, read);
                if (read > Math.Max(active.Read, reportedReads.GetValueOrDefault(active.Id)))
                {
                    await api.UpdateState(active.Id, ct, read: read);
                    reportedReads[active.Id] = read;
                }
            }

            syncOnline = true;
            UpdateStatusIndicator();
            RenderChannels();
            RenderConversation();
        }
        catch (YongboApiException ex) when (ex.IsUnauthorized || ex.IsForbidden)
        {
            if (!ct.IsCancellationRequested && ReferenceEquals(c, cache))
            {
                syncOnline = false;
                c.Clear();
                ApplyConversationList([], null);
                SetConnectionState(false, "登录态已失效，请重新登录");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && Own)
            {
                syncOnline = false;
                var msg = ex is YongboApiException e ? e.UserFriendlyMessage : "离线模式 · 待发送消息将在联网后自动补发";
                SetConnectionState(false, msg);
                RenderChannels();
                RenderConversation();
            }
        }
        finally
        {
            polling = false;
        }
    }

    private void SetConnectionState(bool online, string text)
    {
        liveDot.Background = UiHelpers.Brush(selected?.ReadOnly == true ? P.Muted : (online ? P.Good : P.Gold));
        statusText.Text = text;
    }

    private void UpdateStatusIndicator()
    {
        if (!syncOnline) return;
        SetConnectionState(true, selected?.ReadOnly == true
            ? "对方账号已停用 · 只读模式"
            : realtimeConnected ? "实时在线 · OA 已同步" : "OA 已连接 · 增量轮询中");
    }

    private void ApplyConversationList(IReadOnlyList<ImConversation> list, long? keep)
    {
        channels = list;
        var previous = selected?.Id;
        foreach (var id in drafts.Keys.Where(id => !list.Any(item => item.Id == id)).ToList())
            drafts.Remove(id);
        selected = list.FirstOrDefault(x => x.Id == keep) ?? list.FirstOrDefault();
        if (selected?.Id != previous)
        {
            before = long.MaxValue;
            shownLast = 0;
            older = false;
            SwitchDraft(previous, selected?.Id);
            if (searchStrip.Visibility == Visibility.Visible)
                _ = RunInlineSearchAsync();
        }
        RenderChannels();
        RenderConversation();
    }

    private void ApplyResponsiveLayout(double totalWidth)
    {
        if (totalWidth <= 0) return;

        isNarrowLayout = totalWidth < 760;
        if (isNarrowLayout)
        {
            var showChat = narrowShowingChat && selected != null;
            leftRailCol.Width = showChat ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            leftRailHost.Visibility = showChat ? Visibility.Collapsed : Visibility.Visible;
            centerPaneCol.Width = showChat ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            centerPaneHost.Visibility = showChat ? Visibility.Visible : Visibility.Collapsed;
            narrowBackBtn.Visibility = showChat ? Visibility.Visible : Visibility.Collapsed;
            quickLookupCol.Width = quickLookupOpen && showChat ? new GridLength(Math.Min(340, Math.Max(260, totalWidth - 36))) : new GridLength(0);
            timeline.Padding = new Thickness(14, 14, 14, 18);
            composerWrap.Padding = new Thickness(12, 8, 12, 12);
            currentBubbleMaxWidth = Math.Max(220, totalWidth - 68);
            SyncTimelineBubbleWidths();
            return;
        }

        narrowBackBtn.Visibility = Visibility.Collapsed;
        leftRailHost.Visibility = Visibility.Visible;
        centerPaneHost.Visibility = Visibility.Visible;
        centerPaneCol.Width = new GridLength(1, GridUnitType.Star);

        var railW = totalWidth >= 1600 ? 312.0 : totalWidth >= 1120 ? 284.0 : 232.0;
        var drawerW = totalWidth >= 1600 ? 410.0 : totalWidth >= 1120 ? 364.0 : 320.0;
        leftRailCol.Width = new GridLength(railW);
        quickLookupCol.Width = quickLookupOpen ? new GridLength(drawerW) : new GridLength(0);

        var chatW = Math.Max(320, totalWidth - railW - (quickLookupOpen ? drawerW : 0));
        var hPad = chatW >= 1200 ? 44.0 : chatW >= 760 ? 26.0 : 14.0;
        timeline.Padding = new Thickness(hPad, 16, hPad, 20);
        composerWrap.Padding = new Thickness(hPad, 10, hPad, 16);
        currentBubbleMaxWidth = Math.Clamp((chatW - hPad * 2) * 0.78, 220, 740);
        SyncTimelineBubbleWidths();
    }

    private void SyncTimelineBubbleWidths()
    {
        foreach (var child in timeline.Children)
        {
            if (child is Grid g && g.Tag is long)
                g.MaxWidth = currentBubbleMaxWidth;
        }
    }

    private static readonly RgbColor[] AvatarPaletteDark =
    [
        new(74, 136, 232),  // 钴蓝
        new(66, 168, 124),  // 青松
        new(166, 108, 224), // 紫罗兰
        new(218, 142, 68),  // 琥珀
        new(56, 168, 182),  // 湖青
        new(216, 92, 118)   // 玫瑰
    ];

    private static readonly RgbColor[] AvatarPaletteLight =
    [
        new(46, 104, 198),
        new(38, 134, 96),
        new(124, 72, 182),
        new(186, 108, 34),
        new(30, 128, 144),
        new(184, 58, 86)
    ];

    private RgbColor SemanticTint(long seed)
    {
        var list = P.IsDark ? AvatarPaletteDark : AvatarPaletteLight;
        var idx = (int)(Math.Abs(seed) % list.Length);
        return list[idx];
    }

    private void SelectConversation(ImConversation conv)
    {
        if (selected?.Id == conv.Id)
        {
            if (isNarrowLayout && !narrowShowingChat)
            {
                narrowShowingChat = true;
                ApplyResponsiveLayout(ActualWidth);
            }
            return;
        }
        var previous = selected?.Id;
        selected = conv;
        before = long.MaxValue;
        shownLast = 0;
        older = false;
        SwitchDraft(previous, conv.Id);
        if (isNarrowLayout)
        {
            narrowShowingChat = true;
            ApplyResponsiveLayout(ActualWidth);
        }
        RenderChannels();
        RenderConversation();
        if (searchStrip.Visibility == Visibility.Visible)
            _ = RunInlineSearchAsync();
        _ = Sync();
    }

    // ==================== 左侧会话目录渲染 ====================

    private void RenderChannels()
    {
        channelList.Children.Clear();
        var filter = channelFilter.Text.Trim();
        var lastMsgs = cache?.LastMessages() ?? [];
        var pendingCounts = cache?.PendingCounts() ?? [];

        var visible = channels.Where(c => filter.Length == 0 || c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Where(c => conversationFilter switch
            {
                "group" => c.Kind == "group",
                "direct" => c.Kind == "direct",
                "work" => c.Kind is not ("group" or "direct"),
                _ => true
            })
            .OrderByDescending(c => c.Pinned)
            .ThenByDescending(c => lastMsgs.GetValueOrDefault(c.Id)?.Created)
            .ThenBy(c => c.Name)
            .ToList();

        channelSummary.Text = channels.Count == 0 ? "暂无会话" : $"{channels.Count} 个会话";
        if (visible.Count == 0)
        {
            channelList.Children.Add(new TextBlock
            {
                Text = channels.Count == 0 ? "点击「新建」开始聊天。" : "没有匹配的会话。",
                Foreground = UiHelpers.Brush(P.Muted),
                Margin = new Thickness(9, 12, 9, 8)
            });
            return;
        }
        foreach (var c in visible)
            channelList.Children.Add(BuildChannelRow(c, lastMsgs.GetValueOrDefault(c.Id), pendingCounts.GetValueOrDefault(c.Id)));
    }

    private FrameworkElement BuildChannelRow(ImConversation conv, ImMessage? latest, int pendingCount)
    {
        var isActive = selected?.Id == conv.Id;
        var isDirect = string.Equals(conv.Kind, "direct", StringComparison.OrdinalIgnoreCase);
        var unread = !isActive && cache != null && conv.Last > 0 && conv.Last > Math.Max(conv.Read, cache.ReadSeq(conv.Id));

        var rowBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(0, 7, 10, 7),
            Background = isActive ? UiHelpers.Brush(P.AccentSoft) : new SolidColorBrush(Colors.Transparent),
            BorderBrush = isActive ? UiHelpers.Brush(P.AccentLine) : new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(1)
        };
        rowBtn.Click += (_, _) => SelectConversation(conv);
        rowBtn.ContextFlyout = ChatSettingsMenu(conv);

        var grid = new Grid { ColumnSpacing = 9 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // 左侧 3px 绯红激活竖条
        var indicator = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            Background = isActive ? UiHelpers.Brush(P.Accent) : new SolidColorBrush(Colors.Transparent)
        };
        grid.Children.Add(indicator);

        // 频道图标或同事头像（Telegram / 飞书风格语义色头像）
        FrameworkElement avatar;
        var tint = SemanticTint(conv.Id);
        if (isDirect)
        {
            var initial = string.IsNullOrWhiteSpace(conv.Name) ? "同" : conv.Name.Trim()[0].ToString();
            avatar = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(19),
                Background = conv.ReadOnly ? UiHelpers.Brush(P.LineStrong) : UiHelpers.Brush(tint, (byte)(P.IsDark ? 48 : 32)),
                BorderBrush = conv.ReadOnly ? UiHelpers.Brush(P.Line) : UiHelpers.Brush(tint, 110),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = initial,
                    FontSize = S(14),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = conv.ReadOnly ? UiHelpers.Brush(P.Muted) : UiHelpers.Brush(tint),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }
        else
        {
            var isGroup = conv.Kind == "group";
            var glyphText = new TextBlock
            {
                Text = isGroup ? (string.IsNullOrWhiteSpace(conv.Name) ? "群" : conv.Name.Trim()[0].ToString()) : "#",
                FontSize = S(isGroup ? 14 : 15),
                FontWeight = FontWeights.Bold,
                Foreground = isActive ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(tint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (!isGroup) glyphText.FontFamily = FontCatalog.MonospaceFont;
            avatar = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = isActive ? UiHelpers.Brush(P.Accent) : UiHelpers.Brush(tint, (byte)(P.IsDark ? 44 : 28)),
                BorderBrush = isActive ? UiHelpers.Brush(P.Accent) : UiHelpers.Brush(tint, 95),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = glyphText
            };
        }
        Grid.SetColumn(avatar, 1);
        grid.Children.Add(avatar);

        // 名称 + 预览 + 时间/状态徽标（飞书 / Telegram 紧凑双行信息架构）
        var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var topLine = new Grid { ColumnSpacing = 6 };
        topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (conv.Pinned)
            nameRow.Children.Add(UiHelpers.Icon("pin", 10.5, UiHelpers.Brush(P.AccentFg)));
        nameRow.Children.Add(new TextBlock
        {
            Text = conv.Name,
            FontSize = S(13.5),
            FontWeight = isActive || unread ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UiHelpers.Brush(isActive ? P.Fg : (conv.ReadOnly ? P.Sub : P.Fg)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        topLine.Children.Add(nameRow);

        var metaStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (latest != null)
        {
            metaStack.Children.Add(new TextBlock
            {
                Text = FormatShortTime(latest.Created),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(P.Muted)
            });
        }
        Grid.SetColumn(metaStack, 1);
        topLine.Children.Add(metaStack);
        info.Children.Add(topLine);

        var subLine = new Grid { ColumnSpacing = 6 };
        subLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        subLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var unsentDraftText = !isActive && drafts.TryGetValue(conv.Id, out var savedDraft) && !string.IsNullOrWhiteSpace(savedDraft.Text)
            ? savedDraft.Text
            : null;
        var hasUnsentDraft = unsentDraftText != null;
        var preview = hasUnsentDraft
            ? "[草稿] " + unsentDraftText!.Replace('\r', ' ').Replace('\n', ' ')
            : pendingCount > 0
                ? $"[待发送 {pendingCount} 条]"
                : (latest != null
                    ? (isDirect ? MessagePreview(latest) : $"{latest.Name}: {MessagePreview(latest)}").Replace('\r', ' ').Replace('\n', ' ')
                    : (conv.ReadOnly ? "对方已停用 · 只读" : "暂无消息"));
        subLine.Children.Add(new TextBlock
        {
            Text = preview,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(hasUnsentDraft ? P.AccentFg : (pendingCount > 0 ? P.Gold : P.Muted)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        });

        var rightBadges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        if (conv.Muted)
            rightBadges.Children.Add(new TextBlock { Text = "静音", FontSize = S(9.5), Foreground = UiHelpers.Brush(P.Muted), VerticalAlignment = VerticalAlignment.Center });
        if (conv.ReadOnly)
        {
            rightBadges.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 4, 1),
                Background = UiHelpers.Brush(P.Line),
                Child = new TextBlock { Text = "只读", FontSize = S(9.5), Foreground = UiHelpers.Brush(P.Muted) }
            });
        }
        if (unread)
        {
            var unreadCount = Math.Max(1, conv.Last - Math.Max(conv.Read, cache!.ReadSeq(conv.Id)));
            rightBadges.Children.Add(new Border
            {
                MinWidth = 17,
                Height = 17,
                CornerRadius = new CornerRadius(8.5),
                Padding = new Thickness(5, 0, 5, 0),
                Background = conv.Muted ? UiHelpers.Brush(P.LineStrong) : UiHelpers.Brush(P.Accent),
                Child = new TextBlock
                {
                    Text = unreadCount > 99 ? "99+" : unreadCount.ToString(),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = conv.Muted ? UiHelpers.Brush(P.Sub) : new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
        if (rightBadges.Children.Count > 0)
        {
            Grid.SetColumn(rightBadges, 1);
            subLine.Children.Add(rightBadges);
        }

        info.Children.Add(subLine);
        Grid.SetColumn(info, 2);
        grid.Children.Add(info);

        rowBtn.Content = grid;
        return rowBtn;
    }

    // ==================== 主会话消息时间线渲染 ====================

    private void RenderConversation()
    {
        var has = selected != null && cache != null && Own;
        var isDirect = string.Equals(selected?.Kind, "direct", StringComparison.OrdinalIgnoreCase);

        titleText.Text = selected?.Name ?? "企业消息";
        headerIconHost.Child = isDirect
            ? new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(selected?.Name) ? "同" : selected!.Name.Trim()[0].ToString(),
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(P.AccentFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
            : new TextBlock
            {
                Text = selected?.Kind == "group" ? "群" : "#",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(15),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(P.AccentFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

        var canSend = has && selected?.ReadOnly == false;
        composeBox.IsEnabled = canSend;
        sendButton.IsEnabled = canSend;
        composeBox.PlaceholderText = selected?.ReadOnly == true
            ? "对方账号已停用，当前会话仅支持只读浏览与检索"
            : "输入消息，Enter 发送，Shift+Enter 换行";

        readOnlyBanner.Visibility = has && selected?.ReadOnly == true ? Visibility.Visible : Visibility.Collapsed;
        manageButton.Visibility = has && (selected?.Kind == "group" || selected?.CanInvite == true) ? Visibility.Visible : Visibility.Collapsed;
        searchToggleButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        chatSettings.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        chatSettings.Flyout = has ? ChatSettingsMenu(selected!) : null;
        RefreshPinned(has ? selected : null);

        var nearBottom = shownLast == 0 || historyScroll.ScrollableHeight - historyScroll.VerticalOffset < 120;
        timeline.Children.Clear();
        if (!has)
        {
            loadOlderHost.Visibility = Visibility.Collapsed;
            timeline.Children.Add(BuildEmptyTimelineState(
                "选择一个会话，或点击「新建」开始聊天",
                "可随时打开右上角「经营快查」，在不离开会话的情况下查询 SKU 成本、定稿与订单。"));
            return;
        }

        var cid = selected!.Id;
        var messages = cache!.Messages(cid, before);
        var pending = cache.Pending().Where(p => p.Conversation == cid).ToList();
        loadOlderHost.Visibility = messages.Count == 100 ? Visibility.Visible : Visibility.Collapsed;

        if (messages.Count == 0 && pending.Count == 0)
        {
            timeline.Children.Add(BuildEmptyTimelineState(
                isDirect ? $"与 {selected.Name} 的私聊已就绪" : $"#{selected.Name} 暂无历史消息",
                "发送第一条消息开始协作；右上角可随时展开「经营快查」查询 SKU 成本、定稿或订单数据。"));
            return;
        }

        DateOnly? lastDate = null;
        long? lastSender = null;
        DateTimeOffset? lastTime = null;
        var myId = identity?.User.Id ?? -1;

        foreach (var m in messages)
        {
            var local = m.Created.ToLocalTime();
            var date = DateOnly.FromDateTime(local.Date);
            if (lastDate != date)
            {
                timeline.Children.Add(BuildDateDivider(date));
                lastDate = date;
                lastSender = null;
                lastTime = null;
            }

            var grouped = lastSender == m.Sender
                && lastTime.HasValue
                && Math.Abs((local - lastTime.Value).TotalMinutes) < 5;
            timeline.Children.Add(BuildMessageBubble(m, m.Sender == myId, grouped));
            lastSender = m.Sender;
            lastTime = local;
        }

        foreach (var p in pending)
            timeline.Children.Add(BuildPendingBubble(p));

        var lastSeq = messages.LastOrDefault()?.Seq ?? 0;
        if (!older && nearBottom && (lastSeq != shownLast || pending.Count > 0))
        {
            shownLast = lastSeq;
            DispatcherQueue.TryEnqueue(() => historyScroll.ChangeView(null, historyScroll.ScrollableHeight, null, true));
        }
    }

    private FrameworkElement BuildEmptyTimelineState(string headline, string sub)
    {
        var box = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 80, 0, 40),
            MaxWidth = 420
        };
        box.Children.Add(new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(14),
            Background = UiHelpers.Brush(P.AccentSoft),
            BorderBrush = UiHelpers.Brush(P.AccentLine),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = UiHelpers.Icon("chat", 20, UiHelpers.Brush(P.AccentFg))
        });
        box.Children.Add(new TextBlock
        {
            Text = headline,
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.Fg),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        box.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = S(12),
            Foreground = UiHelpers.Brush(P.Muted),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        return box;
    }

    private FrameworkElement BuildDateDivider(DateOnly date)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var label = date == today
            ? "今天"
            : date == today.AddDays(-1)
                ? "昨天"
                : date.Year == today.Year
                    ? $"{date.Month}月{date.Day}日"
                    : $"{date.Year}年{date.Month}月{date.Day}日";

        var row = new Grid { Margin = new Thickness(0, 10, 0, 6), ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        row.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(P.Line), VerticalAlignment = VerticalAlignment.Center });
        var pill = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 2, 10, 2),
            Background = UiHelpers.Brush(P.Card),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = label, FontSize = S(11), Foreground = UiHelpers.Brush(P.Muted) }
        };
        Grid.SetColumn(pill, 1);
        row.Children.Add(pill);
        var rightLine = new Border { Height = 1, Background = UiHelpers.Brush(P.Line), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(rightLine, 2);
        row.Children.Add(rightLine);
        return row;
    }

    private FrameworkElement BuildMessageBubble(ImMessage m, bool isSelf, bool grouped)
    {
        var local = m.Created.ToLocalTime();
        var outer = new Grid
        {
            Margin = new Thickness(0, grouped ? 1 : 7, 0, 1),
            HorizontalAlignment = isSelf ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = currentBubbleMaxWidth,
            Tag = m.Seq
        };

        var senderTint = SemanticTint(m.Sender);
        var container = new Grid { ColumnSpacing = 10 };
        if (!isSelf)
        {
            container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (!grouped)
            {
                var initial = string.IsNullOrWhiteSpace(m.Name) ? "员" : m.Name.Trim()[0].ToString();
                var av = new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(17),
                    Background = UiHelpers.Brush(senderTint, (byte)(P.IsDark ? 46 : 32)),
                    BorderBrush = UiHelpers.Brush(senderTint, 100),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 0, 0),
                    Child = new TextBlock
                    {
                        Text = initial,
                        FontSize = S(13),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(senderTint),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                container.Children.Add(av);
            }
        }
        else
        {
            container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var contentCol = new StackPanel
        {
            Spacing = 3,
            HorizontalAlignment = isSelf ? HorizontalAlignment.Right : HorizontalAlignment.Left
        };

        if (!grouped && !isSelf)
        {
            contentCol.Children.Add(new TextBlock
            {
                Text = m.Name,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(senderTint),
                Margin = new Thickness(2, 0, 0, 0)
            });
        }

        var bubble = new Border
        {
            CornerRadius = isSelf ? new CornerRadius(14, 5, 14, 14) : new CornerRadius(5, 14, 14, 14),
            Padding = new Thickness(13, 8, 12, 7),
            Background = isSelf ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card),
            BorderBrush = isSelf ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = isSelf ? HorizontalAlignment.Right : HorizontalAlignment.Left
        };

        var bodyText = new TextBlock
        {
            Text = m.Revoked ? "此消息已撤回" : m.Body,
            FontSize = S(13.5),
            Foreground = UiHelpers.Brush(m.Revoked ? P.Muted : P.Fg),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        var message = new StackPanel { Spacing = 5 };
        if (m.Forwarded is { Length: > 0 })
            message.Children.Add(new TextBlock { Text = "↪ 转发自 " + m.Forwarded, Foreground = UiHelpers.Brush(P.AccentFg), FontSize = S(11) });
        if (m.ReplyTo > 0 && selected is { } current)
        {
            var source = cache?.Message(current.Id, m.ReplyTo);
            var preview = source == null ? "查看被回复消息" : source.Name + " · " + MessagePreview(source);
            if (preview.Length > 60) preview = preview[..60] + "…";
            var quoteBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4, 8, 4),
                MinHeight = 24,
                CornerRadius = new CornerRadius(5),
                Background = UiHelpers.Brush(P.IsDark ? new RgbColor(255, 255, 255) : new RgbColor(0, 0, 0), 16),
                BorderBrush = UiHelpers.Brush(P.Accent),
                BorderThickness = new Thickness(2.5, 0, 0, 0),
                Content = new TextBlock
                {
                    Text = preview,
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(P.Sub),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 1
                }
            };
            quoteBtn.Click += (_, _) => _ = JumpToMessage(current.Id, m.ReplyTo);
            message.Children.Add(quoteBtn);
        }
        if (m.Body.Length > 0 || m.Revoked) message.Children.Add(bodyText);
        if (m.Asset > 0 || m.ChatFile > 0) message.Children.Add(AssetCard(m));
        if (m.CardKind is { Length: > 0 })
            message.Children.Add(BuildBusinessCardWidget(m));

        // Telegram / 飞书风格内联右下角时间戳与已读回执（✓ / ✓✓）
        var metaFooter = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 1, 0, 0)
        };
        if (!m.Revoked && m.Edited != null)
            metaFooter.Children.Add(new TextBlock { Text = "已编辑", FontSize = S(10), Foreground = UiHelpers.Brush(P.Muted) });
        metaFooter.Children.Add(new TextBlock
        {
            Text = local.ToString("HH:mm"),
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(10),
            Foreground = UiHelpers.Brush(P.Muted)
        });
        if (isSelf && selected is { Kind: "direct" } direct && !m.Revoked)
        {
            var isRead = direct.PeerRead >= m.Seq;
            metaFooter.Children.Add(new TextBlock
            {
                Text = isRead ? "✓✓" : "✓",
                FontSize = S(10.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(isRead ? P.AccentFg : P.Muted)
            });
        }
        message.Children.Add(metaFooter);

        bubble.Child = message;

        // 悬浮胶囊操作条（飞书 / Discord 顶部悬浮式，零水平占位、窄窗下绝不挤压气泡文字换行）
        var bubbleHost = new Grid { HorizontalAlignment = isSelf ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        bubbleHost.Children.Add(bubble);

        if (!m.Revoked)
        {
            bubble.ContextFlyout = BuildMessageContextMenu(m);
            bodyText.ContextFlyout = BuildMessageContextMenu(m);

            var hoverBar = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 3, 4, 3),
                Background = ElevatedSurfaceBrush(),
                BorderBrush = ElevatedBorderBrush(),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = isSelf ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -16, 0, 0),
                Visibility = Visibility.Collapsed
            };
            Canvas.SetZIndex(hoverBar, 30);
            ApplyElevation(hoverBar, bubble, 24f);

            var hoverItems = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            if (selected is { ReadOnly: false })
                hoverItems.Children.Add(BuildHoverActionButton("回复", () => SetQuote(m)));
            if (selected is { } conv)
                hoverItems.Children.Add(BuildHoverActionButton("转发", () => _ = ForwardMessage(conv, m)));
            var more = BuildHoverActionButton("⋯", () => { });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, "消息操作");
            more.Flyout = BuildMessageContextMenu(m);
            hoverItems.Children.Add(more);
            hoverBar.Child = hoverItems;

            outer.PointerEntered += (_, _) =>
            {
                Canvas.SetZIndex(outer, 20);
                hoverBar.Visibility = Visibility.Visible;
            };
            outer.PointerExited += (_, _) =>
            {
                hoverBar.Visibility = Visibility.Collapsed;
                Canvas.SetZIndex(outer, 0);
            };
            bubbleHost.Children.Add(hoverBar);
        }
        contentCol.Children.Add(bubbleHost);

        Grid.SetColumn(contentCol, isSelf ? 0 : 1);
        container.Children.Add(contentCol);
        outer.Children.Add(container);
        return outer;
    }

    private FrameworkElement BuildPendingBubble(ImPending p)
    {
        var isFailed = !string.IsNullOrWhiteSpace(p.Error);
        var wrap = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 640,
            Margin = new Thickness(0, 4, 0, 4)
        };

        var bubble = new Border
        {
            CornerRadius = new CornerRadius(12, 4, 12, 12),
            Padding = new Thickness(13, 9, 13, 9),
            Background = UiHelpers.Brush(P.Card),
            BorderBrush = UiHelpers.Brush(isFailed ? P.Bad : P.Gold),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = p.Attachment == null ? p.Body : p.Body + "\n" + p.Attachment.Name,
                FontSize = S(13.5),
                Foreground = UiHelpers.Brush(P.Fg),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            }
        };
        wrap.Children.Add(bubble);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        footer.Children.Add(new TextBlock
        {
            Text = isFailed ? $"发送失败 · {p.Error}" : "待发送 · 联网后自动补发",
            FontSize = S(11),
            Foreground = UiHelpers.Brush(isFailed ? P.Bad : P.Gold),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (isFailed)
        {
            footer.Children.Add(BuildTinyLink("重试发送", () =>
            {
                cache?.Retry(p.Key);
                RenderChannels();
                RenderConversation();
                _ = Sync();
            }));
        }
        footer.Children.Add(BuildTinyLink(isFailed ? "清除" : "取消待发送", () =>
        {
            cache?.Drop(p.Key);
            RenderChannels();
            RenderConversation();
        }));
        wrap.Children.Add(footer);
        return wrap;
    }

    private MenuFlyout BuildMessageContextMenu(ImMessage m)
    {
        var menu = new MenuFlyout();
        var copy = new MenuFlyoutItem { Text = "复制消息内容" };
        copy.Click += (_, _) => CopyToClipboard(m.Body);
        menu.Items.Add(copy);

        if (selected is { } conv && lifetime is { } session)
        {
            var ct = session.Token;
            if (!conv.ReadOnly)
            {
                AddMenuItem(menu, "回复", () => SetQuote(m));
                AddMenuItem(menu, "转为任务", () => _ = ComposeTask(m));
                if (m.Sender == identity?.User.Id)
                    AddMenuItem(menu, "编辑消息", () => _ = EditMessage(conv, m));
                if (m.Sender == identity?.User.Id || (conv.Kind == "group" && conv.CanInvite))
                    AddMenuItem(menu, "撤回消息", () => _ = RemoveMessage(conv, m));
                if (CanPin(conv))
                    AddMenuItem(menu, conv.PinSeq == m.Seq ? "取消消息置顶" : "置顶消息",
                        () => _ = RunChatAction(() => api.PinMessage(conv.Id, conv.PinSeq == m.Seq ? 0 : m.Seq, ct)));
            }
            AddMenuItem(menu, "转发", () => _ = ForwardMessage(conv, m));
            if (conv.CanInvite && conv.Kind != "group")
                AddMenuItem(menu, "从此条起邀请临时协作人", () => _ = PickPerson(true, m.Seq));
        }
        return menu;
    }

    // ==================== 交互操作 ====================

    private void Send()
    {
        if (!Own || cache == null || selected == null || selected.ReadOnly) return;
        var body = composeBox.Text.Trim();
        if (body.Length == 0 && attachment == null) return;

        if (System.Text.Encoding.UTF8.GetByteCount(body) > 12000)
        {
            ShowNotice("消息内容过长（超过 12 KB），请分条发送。", isError: true);
            return;
        }

        cache.Queue(selected.Id, Guid.NewGuid().ToString(), body, replyTo, attachment);
        composeBox.Text = "";
        ClearQuote();
        SetAttachment(null);
        before = long.MaxValue;
        older = false;
        RenderChannels();
        RenderConversation();
        _ = Sync();
    }

    private void LoadOlderMessages()
    {
        if (selected == null || cache == null) return;
        var current = cache.Messages(selected.Id, before);
        if (current.Count > 0)
        {
            before = current[0].Seq;
            older = true;
            RenderConversation();
        }
    }

    private void ToggleInlineSearch()
    {
        var open = searchStrip.Visibility != Visibility.Visible;
        searchStrip.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            searchInput.Focus(FocusState.Programmatic);
            if (!string.IsNullOrWhiteSpace(searchInput.Text))
                _ = RunInlineSearchAsync();
        }
        else
        {
            searchGeneration++;
            searchResultsPanel.Children.Clear();
            searchSummary.Text = "";
        }
    }

    private async Task RunInlineSearchAsync()
    {
        if (!Own || selected is not { } conv || lifetime == null) return;
        var gen = ++searchGeneration;
        var q = searchInput.Text.Trim();
        searchResultsPanel.Children.Clear();
        if (q.Length == 0)
        {
            searchSummary.Text = "";
            return;
        }

        var token = lifetime.Token;
        searchSummary.Text = "正在检索…";
        try
        {
            await Task.Delay(220, token);
            if (gen != searchGeneration || !Own) return;

            IReadOnlyList<ImMessage> hits;
            bool more = false;
            bool fromLocal = false;
            try
            {
                var page = await api.History(conv.Id, 0, token, q);
                if (gen != searchGeneration || !Own) return;
                hits = page.Messages;
                more = page.More;
            }
            catch
            {
                hits = cache?.LocalSearch(conv.Id, q) ?? [];
                fromLocal = true;
            }

            if (hits.Count == 0)
            {
                searchSummary.Text = fromLocal ? "本地缓存未找到匹配消息" : "没有匹配的消息";
                return;
            }

            searchSummary.Text = fromLocal
                ? $"离线本地命中 {hits.Count} 条"
                : (more ? $"前 {hits.Count} 条结果（可缩小关键词）" : $"共 {hits.Count} 条匹配");

            foreach (var m in hits.Take(30))
            {
                var row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 6, 10, 6),
                    Background = UiHelpers.Brush(P.Card),
                    BorderBrush = UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1)
                };
                var st = new StackPanel { Spacing = 2 };
                st.Children.Add(new TextBlock
                {
                    Text = $"{m.Name} · {m.Created.ToLocalTime():yyyy-MM-dd HH:mm}  (#{m.Seq})",
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(P.Muted)
                });
                st.Children.Add(new TextBlock
                {
                    Text = m.Body,
                    FontSize = S(12.5),
                    Foreground = UiHelpers.Brush(P.Fg),
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 3,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                row.Child = st;
                row.PointerPressed += (_, _) =>
                {
                    CopyToClipboard(m.Body);
                    ShowNotice("已复制该条搜索结果到剪贴板");
                };
                searchResultsPanel.Children.Add(row);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (gen == searchGeneration && Own)
                searchSummary.Text = ex.Message;
        }
    }

    private void SetQuote(ImMessage m)
    {
        var snippet = MessagePreview(m);
        if (snippet.Length > 60) snippet = snippet[..60] + "…";
        replyTo = m.Seq;
        quoteText.Text = $"回复 {m.Name}：{snippet}";
        quoteBanner.Visibility = Visibility.Visible;
        composeBox.Focus(FocusState.Programmatic);
    }

    private void ClearQuote()
    {
        replyTo = 0;
        quoteBanner.Visibility = Visibility.Collapsed;
    }

    private void InsertIntoComposer(string snippet)
    {
        if (selected == null || selected.ReadOnly)
        {
            CopyToClipboard(snippet);
            ShowNotice("当前会话不可发送，已为您复制到剪贴板");
            return;
        }

        var existing = composeBox.Text;
        composeBox.Text = string.IsNullOrWhiteSpace(existing) ? snippet : existing.TrimEnd() + "\n" + snippet;
        composeBox.SelectionStart = composeBox.Text.Length;
        composeBox.Focus(FocusState.Programmatic);
        ShowNotice("已填入消息输入框，可补充说明后发送");
    }

    private void CopyToClipboard(string text)
    {
        try
        {
            var pkg = new DataPackage();
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
            ShowNotice("已复制到剪贴板");
        }
        catch
        {
            // 剪贴板偶发占用忽略
        }
    }

    // ==================== 小型 UI 控件工厂 ====================

    private Button BuildIconLabelButton(string icon, string label, bool accent, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(UiHelpers.Icon(icon, 12.5, accent ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(P.Sub)));
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = S(12),
            FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = accent ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(P.Fg)
        });
        var btn = new Button
        {
            Content = row,
            Padding = new Thickness(10, 5, 10, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(8),
            Background = accent ? UiHelpers.AccentGradient(P) : UiHelpers.Brush(P.Card),
            BorderBrush = accent ? new SolidColorBrush(Colors.Transparent) : UiHelpers.Brush(P.LineStrong),
            BorderThickness = new Thickness(accent ? 0 : 1)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button BuildMiniActionChip(string icon, string label, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(UiHelpers.Icon(icon, 12.5, UiHelpers.Brush(P.Sub)));
        row.Children.Add(new TextBlock { Text = label, FontSize = S(11.5), Foreground = UiHelpers.Brush(P.Sub) });
        var btn = new Button
        {
            Content = row,
            Padding = new Thickness(8, 4, 8, 4),
            MinHeight = 26,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        var hoverBg = UiHelpers.Brush(P.IsDark ? (byte)20 : (byte)12, P.IsDark ? (byte)255 : (byte)0, P.IsDark ? (byte)255 : (byte)0, P.IsDark ? (byte)255 : (byte)0);
        btn.Resources["ButtonBackgroundPointerOver"] = hoverBg;
        btn.Resources["ButtonBackgroundPressed"] = hoverBg;
        btn.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Colors.Transparent);
        btn.Resources["ButtonBorderBrushPressed"] = new SolidColorBrush(Colors.Transparent);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button BuildTinyLink(string label, Action onClick)
    {
        var btn = new Button
        {
            Content = new TextBlock { Text = label, FontSize = S(11), Foreground = UiHelpers.Brush(P.AccentFg) },
            Padding = new Thickness(6, 2, 6, 2),
            MinHeight = 22,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    /// <summary>100% 不透明高亮悬浮层底色（用于消息操作条、回到最新、附件预览条等浮层，确保清晰区分视图层级）。</summary>
    private SolidColorBrush ElevatedSurfaceBrush()
        => P.IsDark ? UiHelpers.Brush(255, 44, 44, 52) : UiHelpers.Brush(255, 255, 255, 255);

    private SolidColorBrush ElevatedBorderBrush()
        => P.IsDark ? UiHelpers.Brush(64, 255, 255, 255) : UiHelpers.Brush(42, 0, 0, 0);

    private static void ApplyElevation(UIElement element, UIElement? receiver, float z)
    {
        try
        {
            var shadow = new ThemeShadow();
            if (receiver != null) shadow.Receivers.Add(receiver);
            element.Shadow = shadow;
            element.Translation = new Vector3(0, 0, z);
        }
        catch { /* 极少数旧版合成器不支持时优雅降级，保留高对比实色底+描边 */ }
    }

    private Button BuildHoverActionButton(string label, Action onClick)
    {
        var hoverBg = P.IsDark ? UiHelpers.Brush(255, 62, 62, 74) : UiHelpers.Brush(255, 238, 240, 245);
        var btn = new Button
        {
            Content = new TextBlock
            {
                Text = label,
                FontSize = S(11.5),
                FontWeight = FontWeights.Medium,
                Foreground = UiHelpers.Brush(P.Fg),
                VerticalAlignment = VerticalAlignment.Center
            },
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 24,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        btn.Resources["ButtonBackgroundPointerOver"] = hoverBg;
        btn.Resources["ButtonBackgroundPressed"] = hoverBg;
        btn.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Colors.Transparent);
        btn.Resources["ButtonBorderBrushPressed"] = new SolidColorBrush(Colors.Transparent);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static string FormatShortTime(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        var now = DateTimeOffset.Now;
        if (local.Date == now.Date) return local.ToString("HH:mm");
        if (local.Date == now.Date.AddDays(-1)) return "昨天";
        return local.Year == now.Year ? local.ToString("MM-dd") : local.ToString("yy/MM/dd");
    }
}
