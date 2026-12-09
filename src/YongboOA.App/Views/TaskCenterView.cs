using CommunityToolkit.WinUI.Controls;
using Microsoft.UI;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>任务中心：支持原位无闪烁切换的任务队列 + 真实远端预览图与流转讨论工作区。</summary>
public sealed partial class TaskCenterView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ColumnDefinition _queueCol;
    private readonly ColumnDefinition _splitCol;
    private readonly Grid _queueHost = new();
    private readonly GridSplitter _splitter = new()
    {
        Width = 4,
        ResizeBehavior = GridSplitter.GridResizeBehavior.PreviousAndNext,
        ResizeDirection = GridSplitter.GridResizeDirection.Columns,
        Background = new SolidColorBrush(Colors.Transparent)
    };
    private readonly ScrollViewer _detailScroller = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly StackPanel _detailRoot = new() { Spacing = 0, Padding = new Thickness(26, 20, 26, 28) };

    private readonly List<(int TaskIndex, Button Btn, Border Indicator, TextBlock CodeText)> _queueRows = [];
    private readonly StackPanel _queueItemsStack = new() { Spacing = 3, Padding = new Thickness(8, 2, 8, 14) };
    private readonly ScrollViewer _queueScroller;
    private TextBlock? _queueCountText;
    private StackPanel? _filterSegRow;
    private ContentControl? _sortHost;

    private bool _narrowDetail;
    private bool _autoHideQueue;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public TaskCenterView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();

        _queueCol = new ColumnDefinition { Width = new GridLength(_store.Settings.QueueWidth), MinWidth = 240, MaxWidth = 460 };
        _splitCol = new ColumnDefinition { Width = new GridLength(4) };
        ColumnDefinitions.Add(_queueCol);
        ColumnDefinitions.Add(_splitCol);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });

        Grid.SetColumn(_queueHost, 0);
        Grid.SetColumn(_splitter, 1);
        Grid.SetColumn(_detailScroller, 2);

        _queueScroller = new ScrollViewer
        {
            Content = _queueItemsStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        _detailScroller.Content = _detailRoot;
        Children.Add(_queueHost);
        Children.Add(_splitter);
        Children.Add(_detailScroller);

        _queueHost.SizeChanged += (_, e) =>
        {
            if (!_store.IsFocusMode && !_autoHideQueue && e.NewSize.Width >= 240 && e.NewSize.Width <= 460)
                _store.Settings.QueueWidth = Math.Round(e.NewSize.Width);
        };

        SizeChanged += (_, e) =>
        {
            var w = e.NewSize.Width;
            if (w <= 0) return;
            var nextHideQ = w < 700;
            var nextNarrow = (nextHideQ ? w : w - _queueCol.ActualWidth) < 760;
            if (nextHideQ != _autoHideQueue || nextNarrow != _narrowDetail)
            {
                _autoHideQueue = nextHideQ;
                _narrowDetail = nextNarrow;
                Rebuild();
            }
        };

        _store.TaskSelectionChanged += OnTaskSelectionChanged;
        _store.TaskDetailUpdated += OnTaskDetailUpdated;
        Unloaded += (_, _) =>
        {
            _store.TaskSelectionChanged -= OnTaskSelectionChanged;
            _store.TaskDetailUpdated -= OnTaskDetailUpdated;
        };

        Rebuild();
    }

    private void OnTaskSelectionChanged() => UiDispatch.Run(_dq, "TaskCenterView.SelectionChanged", () =>
    {
        UpdateQueueSelectionVisuals();
        BuildDetail(_store.Settings.CurrentPalette);
        _detailScroller.ChangeView(null, 0, null, true);
    });

    private void OnTaskDetailUpdated(string taskId) => UiDispatch.Run(_dq, "TaskCenterView.DetailUpdated", () =>
    {
        if (_store.Tasks.Count == 0) return;
        var idx = Math.Clamp(_store.ActiveTab.TaskIndex, 0, _store.Tasks.Count - 1);
        if (_store.Tasks[idx].Id == taskId)
            BuildDetail(_store.Settings.CurrentPalette);
    });

    public void RefreshQueueAndDetail()
    {
        var p = _store.Settings.CurrentPalette;
        UpdateQueueVisibility();
        if (!(_store.IsFocusMode || _autoHideQueue))
            PopulateQueueItems(p);
        BuildDetail(p);
    }

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        UpdateQueueVisibility();
        if (!(_store.IsFocusMode || _autoHideQueue))
            BuildQueueShell(p);
        BuildDetail(p);
    }

    private void UpdateQueueVisibility()
    {
        var hideQueue = _store.IsFocusMode || _autoHideQueue;
        _queueCol.MinWidth = hideQueue ? 0 : 240;
        _queueCol.Width = hideQueue ? new GridLength(0) : new GridLength(Math.Clamp(_store.Settings.QueueWidth, 240, 460));
        _splitCol.Width = hideQueue ? new GridLength(0) : new GridLength(4);
        _queueHost.Visibility = hideQueue ? Visibility.Collapsed : Visibility.Visible;
        _splitter.Visibility = hideQueue ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildQueueShell(ThemePalette p)
    {
        _queueHost.Children.Clear();
        _queueHost.RowDefinitions.Clear();
        _queueHost.Background = UiHelpers.Brush(p.Feed);
        _queueHost.BorderBrush = UiHelpers.Brush(p.Line);
        _queueHost.BorderThickness = new Thickness(0, 0, 1, 0);

        _queueHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _queueHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new StackPanel { Spacing = 10, Padding = new Thickness(14, 16, 14, 12) };
        var headTop = new Grid { ColumnSpacing = 8 };
        headTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = "任务",
            FontSize = S(17),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });
        _queueCountText = new TextBlock
        {
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        titleStack.Children.Add(_queueCountText);
        headTop.Children.Add(titleStack);

        _sortHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_sortHost, 1);
        headTop.Children.Add(_sortHost);

        var compose = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        compose.Children.Add(UiHelpers.PrimaryButton("新任务", p, S(12), () => _ = TaskComposer.Show(_store, XamlRoot)));
        compose.Children.Add(UiHelpers.GhostButton("我的草稿", p, S(12), () => _ = TaskComposer.ShowDrafts(_store, XamlRoot)));
        head.Children.Add(compose);
        head.Children.Add(headTop);

        _filterSegRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var segWrap = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(3),
            Background = UiHelpers.Brush(18, 128, 128, 128),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _filterSegRow
        };
        head.Children.Add(segWrap);
        _queueHost.Children.Add(head);

        Grid.SetRow(_queueScroller, 1);
        _queueHost.Children.Add(_queueScroller);

        PopulateQueueItems(p);
    }

    private void PopulateQueueItems(ThemePalette p)
    {
        var tab = _store.ActiveTab;
        var list = _store.Tasks;

        if (_queueCountText != null)
            _queueCountText.Text = list.Count.ToString();

        if (_filterSegRow != null)
        {
            _filterSegRow.Children.Clear();
            foreach (var f in new[] { "全部", "我的", "待审" })
            {
                var active = tab.Filter == f;
                var captured = f;
                var b = new Button
                {
                    Content = new TextBlock
                    {
                        Text = f,
                        FontSize = S(11.5),
                        FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = active ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub)
                    },
                    MinHeight = 26,
                    Padding = new Thickness(11, 3, 11, 3),
                    CornerRadius = new CornerRadius(7),
                    Background = active ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0)
                };
                b.Click += (_, _) => _store.SetQueueFilter(captured);
                _filterSegRow.Children.Add(b);
            }
        }

        if (_sortHost != null)
        {
            var currentSort = TaskSortCatalog.Normalize(tab.TaskSort);
            var sortBtn = UiHelpers.QuietButton(
                $"{TaskSortCatalog.GetLabel(currentSort)} ▾",
                p,
                S(11),
                currentSort != TaskSortCatalog.DefaultSort,
                () => { });
            sortBtn.Padding = new Thickness(9, 4, 9, 4);
            sortBtn.MinHeight = 28;
            ToolTipService.SetToolTip(sortBtn, "切换任务列表排序方式");
            var sortMenu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
            foreach (var opt in TaskSortCatalog.All)
            {
                var capturedSort = opt.Key;
                var item = new RadioMenuFlyoutItem
                {
                    Text = opt.Label,
                    GroupName = "TaskSortGroup",
                    IsChecked = opt.Key == currentSort
                };
                item.Click += (_, _) => _store.SetQueueSort(capturedSort);
                sortMenu.Items.Add(item);
            }
            sortBtn.Flyout = sortMenu;
            _sortHost.Content = sortBtn;
        }

        _queueItemsStack.Children.Clear();
        _queueRows.Clear();

        for (var idx = 0; idx < list.Count; idx++)
        {
            var d = list[idx];
            var capturedIdx = idx;
            var selected = tab.TaskIndex == idx;

            var cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var indicator = new Border
            {
                Width = 2.5,
                CornerRadius = new CornerRadius(2),
                Background = UiHelpers.Brush(p.Accent),
                Margin = new Thickness(0, 4, 8, 4),
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };
            cardGrid.Children.Add(indicator);

            var content = new StackPanel { Spacing = 3 };
            var topRow = new Grid { ColumnSpacing = 6 };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var codeText = new TextBlock
            {
                Text = d.Id,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = selected ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            topRow.Children.Add(codeText);
            var statusPill = UiHelpers.StatusPill(d.State, p, S(10));
            Grid.SetColumn(statusPill, 1);
            topRow.Children.Add(statusPill);
            content.Children.Add(topRow);

            content.Children.Add(new TextBlock
            {
                Text = d.Title,
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 2,
                TextWrapping = TextWrapping.Wrap
            });

            var botRow = new Grid { ColumnSpacing = 8 };
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            botRow.Children.Add(new TextBlock
            {
                Text = $"{d.Assignee} · {d.Shop}",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            var cardTime = TaskSortCatalog.GetCardTimeLabel(d, tab.TaskSort);
            var cardTimeText = new TextBlock
            {
                Text = cardTime,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(cardTimeText, 1);
            botRow.Children.Add(cardTimeText);
            content.Children.Add(botRow);

            Grid.SetColumn(content, 1);
            cardGrid.Children.Add(content);

            var taskBtn = new Button
            {
                Content = cardGrid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(selected ? 6 : 12, 9, 12, 9),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(0),
                Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
            };
            taskBtn.Click += (_, _) => _store.SelectTaskInQueue(capturedIdx);
            taskBtn.PointerPressed += (_, pe) =>
            {
                if (pe.GetCurrentPoint(taskBtn).Properties.IsMiddleButtonPressed)
                {
                    _store.OpenTaskTab(capturedIdx);
                    pe.Handled = true;
                }
            };
            var tipParts = new List<string> { d.Title };
            if (!string.IsNullOrWhiteSpace(d.UpdatedLabel) && d.UpdatedLabel != "—")
                tipParts.Add($"更新：{d.UpdatedLabel}");
            if (!string.IsNullOrWhiteSpace(d.DueLabel) && d.DueLabel != "—")
                tipParts.Add($"截止：{d.DueLabel}");
            tipParts.Add("中键在新标签页中打开");
            ToolTipService.SetToolTip(taskBtn, string.Join("\n", tipParts));

            _queueRows.Add((capturedIdx, taskBtn, indicator, codeText));
            _queueItemsStack.Children.Add(taskBtn);
        }
    }

    /// <summary>原位高亮更新：点击任务列表项时毫秒级响应，不重建队列、不丢失滚动位置。</summary>
    private void UpdateQueueSelectionVisuals()
    {
        var p = _store.Settings.CurrentPalette;
        var selectedIdx = _store.ActiveTab.TaskIndex;
        var accentSoft = UiHelpers.Brush(p.AccentSoft);
        var transparent = new SolidColorBrush(Colors.Transparent);
        var accentFg = UiHelpers.Brush(p.AccentFg);
        var mutedFg = UiHelpers.Brush(p.Muted);

        foreach (var (idx, btn, indicator, codeText) in _queueRows)
        {
            var on = idx == selectedIdx;
            indicator.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            btn.Background = on ? accentSoft : transparent;
            btn.Padding = new Thickness(on ? 6 : 12, 9, 12, 9);
            codeText.Foreground = on ? accentFg : mutedFg;
        }
    }

    private void BuildDetail(ThemePalette p)
    {
        _detailRoot.Children.Clear();
        var bannerCard = UiHelpers.ModuleBannerCard(
            _store.GetModuleBanner(OaModule.Tasks),
            p,
            S(12.5),
            onRetry: () => _ = _store.RefreshLiveTasksAsync());
        if (bannerCard != null)
        {
            if (bannerCard is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, 14);
            _detailRoot.Children.Add(bannerCard);
        }

        if (_store.Tasks.Count == 0)
        {
            var empty = new StackPanel { Spacing = 8, Padding = new Thickness(24, 36, 24, 36), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(UiHelpers.Icon("todo", S(24), UiHelpers.Brush(p.Muted)));
            empty.Children.Add(new TextBlock { Text = "暂无可展示的任务", FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(UiHelpers.QuietButton("重新拉取任务", p, S(12), false, () => _ = _store.RefreshLiveTasksAsync()));
            _detailRoot.Children.Add(UiHelpers.Card(empty, p));
            return;
        }

        var tab = _store.ActiveTab;
        var taskIdx = Math.Clamp(tab.TaskIndex, 0, _store.Tasks.Count - 1);
        var d = _store.Tasks[taskIdx];

        // 1. Kicker 行
        var kicker = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        var kLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        kLeft.Children.Add(new TextBlock { Text = d.Id, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
        if (!string.IsNullOrWhiteSpace(d.SkuCode))
        {
            kLeft.Children.Add(new TextBlock { Text = "/", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
            kLeft.Children.Add(new TextBlock { Text = d.SkuCode, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
        }
        kLeft.Children.Add(new TextBlock { Text = "/", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
        kLeft.Children.Add(new TextBlock { Text = $"v{d.Version}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
        kicker.Children.Add(kLeft);
        var statePill = UiHelpers.StatusPill(d.State, p, S(11));
        statePill.HorizontalAlignment = HorizontalAlignment.Right;
        kicker.Children.Add(statePill);
        _detailRoot.Children.Add(kicker);

        // 2. 标题与副标题
        _detailRoot.Children.Add(new TextBlock
        {
            Text = d.Title,
            FontSize = S(21),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        var subParts = new List<string> { d.Shop, $"负责人：{d.Assignee}" };
        if (!string.IsNullOrWhiteSpace(d.UpdatedLabel) && d.UpdatedLabel != "—")
            subParts.Add($"更新：{d.UpdatedLabel}");
        else if (!string.IsNullOrWhiteSpace(d.CreatedLabel) && d.CreatedLabel != "—")
            subParts.Add($"创建：{d.CreatedLabel}");
        if (!string.IsNullOrWhiteSpace(d.DueLabel) && d.DueLabel != "—")
            subParts.Add($"截止：{d.DueLabel}");
        _detailRoot.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", subParts),
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub),
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });

        // 3. 二级页签（讨论 / 文件）
        var subTabRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 18,
            Margin = new Thickness(0, 12, 0, 14)
        };
        foreach (var sec in new[] { "讨论", "文件" })
        {
            var on = tab.Section == sec;
            var captured = sec;
            var underline = new Border
            {
                BorderBrush = on ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(0, 4, 0, 6),
                Child = new TextBlock
                {
                    Text = sec,
                    FontSize = S(13.5),
                    FontWeight = on ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = on ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub)
                }
            };
            var btn = new Button
            {
                Content = underline,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            btn.Click += (_, _) => _store.SetTaskSection(captured);
            subTabRow.Children.Add(btn);
        }

        var subTabWrap = new StackPanel();
        subTabWrap.Children.Add(subTabRow);
        var sep = UiHelpers.HairlineHorizontal(p);
        sep.Margin = new Thickness(0, -14, 0, 14);
        subTabWrap.Children.Add(sep);
        _detailRoot.Children.Add(subTabWrap);

        if (tab.Section == "文件")
        {
            _detailRoot.Children.Add(BuildFilesCard(d, p));
            return;
        }

        // 4. 工作区主网格（真实设计稿预览 + 属性与文件 | 流转与审稿讨论）
        var workGrid = new Grid { ColumnSpacing = 16, RowSpacing = 16 };
        if (_narrowDetail)
        {
            workGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            workGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            workGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
            workGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.88, GridUnitType.Star), MinWidth = 300 });
        }

        var leftCol = new StackPanel { Spacing = 12 };
        leftCol.Children.Add(BuildPreviewStage(taskIdx, d, p));
        var metaStrip = BuildRealMetadataRow(d, p);
        if (metaStrip != null) leftCol.Children.Add(metaStrip);
        leftCol.Children.Add(BuildFilesCard(d, p));
        leftCol.Children.Add(BuildCandidateEntry(d, p));
        workGrid.Children.Add(leftCol);

        var rightCard = BuildDiscussionCard(d, tab, p);
        if (_narrowDetail) Grid.SetRow(rightCard, 1);
        else Grid.SetColumn(rightCard, 1);
        workGrid.Children.Add(rightCard);

        _detailRoot.Children.Add(workGrid);
    }

    /// <summary>真实任务稿件预览台：仅展示服务端返回的真实设计稿预览图；无预览图时展示真实任务规格与说明，绝不使用任何假图。</summary>
    private FrameworkElement BuildPreviewStage(int taskIdx, DesignTask d, ThemePalette p)
    {
        var remoteBytes = _store.GetTaskPreviewBytes(d.Id);
        var isLoadingPreview = _store.IsTaskPreviewLoading(d.Id);

        var stage = new Grid
        {
            MinHeight = 220,
            MaxHeight = 320,
            Background = UiHelpers.Brush(p.ArtboardBg)
        };

        if (remoteBytes is { Length: > 0 })
        {
            var img = UiHelpers.BuildRemoteImageOrFallback(remoteBytes, () => new Grid());
            if (img is Image imageCtrl)
            {
                imageCtrl.Stretch = Stretch.Uniform;
                imageCtrl.Margin = new Thickness(16, 14, 16, 40);
            }

            var clickHost = new Button
            {
                Content = img,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            ToolTipService.SetToolTip(clickHost, "点击全屏查看大图");
            clickHost.Click += (_, _) => _store.OpenLightbox(taskIdx, 0);
            stage.Children.Add(clickHost);

            stage.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(12, 0, 12, 10),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 3, 10, 3),
                Background = p.IsDark ? UiHelpers.Brush(210, 32, 32, 36) : UiHelpers.Brush(230, 255, 255, 255),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = $"{d.Id} · v{d.Version}（点击查看大图）",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Fg)
                }
            });
        }
        else if (isLoadingPreview)
        {
            var loading = new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(24)
            };
            loading.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28 });
            loading.Children.Add(new TextBlock
            {
                Text = "正在加载任务预览图...",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub)
            });
            stage.Children.Add(loading);
        }
        else
        {
            var infoBox = new StackPanel
            {
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(24, 28, 24, 28),
                MaxWidth = 520
            };
            infoBox.Children.Add(UiHelpers.Icon("folder", S(22), UiHelpers.Brush(p.Muted)));
            var fileCount = _store.GetFilesForTask(d).Count;
            infoBox.Children.Add(new TextBlock
            {
                Text = !d.DetailLoaded
                    ? "正在拉取任务详情与资源组..."
                    : (fileCount > 0 ? "暂未生成在线缩略图" : "当前任务尚未上传可预览设计稿"),
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            if (!string.IsNullOrWhiteSpace(d.DemandText))
            {
                infoBox.Children.Add(new TextBlock
                {
                    Text = d.DemandText,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    MaxLines = 3,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            else
            {
                infoBox.Children.Add(new TextBlock
                {
                    Text = fileCount > 0
                        ? $"已挂接 {fileCount} 个资源文件，点击下方文件可切换预览或打开。"
                        : "设计师上传成稿或源文件后，预览图将自动在此展示。",
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                });
            }
            stage.Children.Add(infoBox);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderBrush = UiHelpers.Brush(p.LineStrong),
            BorderThickness = new Thickness(1),
            Child = stage
        };
    }

    private FrameworkElement? BuildRealMetadataRow(DesignTask d, ThemePalette p)
    {
        var tags = new List<(string Label, string Val)>();
        if (!string.IsNullOrWhiteSpace(d.SkuCode)) tags.Add(("SKU", d.SkuCode));
        if (!string.IsNullOrWhiteSpace(d.CategoryName)) tags.Add(("类目", d.CategoryName));
        if (!string.IsNullOrWhiteSpace(d.SpecText)) tags.Add(("规格", d.SpecText));
        if (!string.IsNullOrWhiteSpace(d.MaterialText)) tags.Add(("工艺材质", d.MaterialText));

        if (tags.Count == 0) return null;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (label, val) in tags)
        {
            row.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 5, 10, 5),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        new TextBlock { Text = label, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) },
                        new TextBlock { Text = val, FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) }
                    }
                }
            });
        }

        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = row
        };
    }

    private Border BuildFilesCard(DesignTask d, ThemePalette p)
    {
        var body = new StackPanel { Spacing = 0 };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock
        {
            Text = "任务资源文件",
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        head.Children.Add(new TextBlock
        {
            Text = $"v{d.Version}",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        body.Children.Add(head);

        var files = _store.GetFilesForTask(d);
        if (files.Count == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = d.DetailLoaded ? "当前任务资源组暂无挂接文件。" : "正在加载资源文件列表...",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(0, 6, 0, 6)
            });
            return UiHelpers.Card(body, p);
        }

        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i];
            var capturedFile = f;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(4, 9, 4, 9) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(8),
                Background = UiHelpers.Brush(20, 128, 128, 128),
                Child = new TextBlock
                {
                    Text = f.Ext,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10),
                    FontWeight = FontWeights.Bold,
                    Foreground = UiHelpers.Brush(p.Sub),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = f.Name, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(f.Size) ? "点击预览或打开" : $"{f.Size} · 点击预览或打开",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(f.Status, p, S(10.5));
            Grid.SetColumn(pill, 2);
            row.Children.Add(pill);

            var fileBtn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderBrush = i < files.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < files.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0)
            };
            ToolTipService.SetToolTip(fileBtn, $"点击预览或打开 {f.Name}");
            fileBtn.Click += (_, _) => _ = _store.OpenTaskFileAsync(d, capturedFile);
            body.Children.Add(fileBtn);
        }

        return UiHelpers.Card(body, p);
    }

    private Border BuildDiscussionCard(DesignTask d, WorkspaceTab tab, ThemePalette p)
    {
        var list = _store.GetThread(d.Id);
        var container = new Grid { MinHeight = 460 };
        container.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        container.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headStack = new StackPanel { Spacing = 4, Padding = new Thickness(16, 14, 16, 10) };
        var headRow = new Grid();
        headRow.Children.Add(new TextBlock
        {
            Text = "流转与审稿记录",
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        var anchorTag = UiHelpers.StatusPill($"v{d.Version}", p, S(10.5));
        anchorTag.HorizontalAlignment = HorizontalAlignment.Right;
        headRow.Children.Add(anchorTag);
        headStack.Children.Add(headRow);
        headStack.Children.Add(new TextBlock
        {
            Text = "展示该任务的真实状态流转与审稿操作记录。",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });

        container.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headStack
        });

        var msgStack = new StackPanel { Spacing = 0, Padding = new Thickness(16, 6, 16, 12) };
        for (var i = 0; i < list.Count; i++)
        {
            var m = list[i];
            var barBrush = m.Kind switch
            {
                MessageKind.Version => UiHelpers.Brush(p.Gold),
                MessageKind.Result => UiHelpers.Brush(p.Good),
                _ => UiHelpers.Brush(p.Accent)
            };

            var msgGrid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 10, 0, 10) };
            msgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            msgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            msgGrid.Children.Add(new Border
            {
                Width = 2.5,
                CornerRadius = new CornerRadius(2),
                Background = barBrush,
                Margin = new Thickness(0, 2, 0, 2)
            });

            var bodyCol = new StackPanel { Spacing = 4 };
            var metaRow = new Grid { ColumnSpacing = 8 };
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            metaRow.Children.Add(new TextBlock
            {
                Text = m.Author,
                FontSize = S(12.5),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!string.IsNullOrEmpty(m.Role))
            {
                var roleTb = new TextBlock
                {
                    Text = m.Role,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(roleTb, 1);
                metaRow.Children.Add(roleTb);
            }

            var timeTb = new TextBlock { Text = m.Time, FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(timeTb, 2);
            metaRow.Children.Add(timeTb);
            bodyCol.Children.Add(metaRow);

            if (!string.IsNullOrWhiteSpace(m.Text) && !string.Equals(m.Text.Trim(), m.Role.Trim(), StringComparison.Ordinal))
            {
                bodyCol.Children.Add(new TextBlock
                {
                    Text = m.Text,
                    FontSize = S(12.5),
                    LineHeight = S(19),
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                });
            }

            Grid.SetColumn(bodyCol, 1);
            msgGrid.Children.Add(bodyCol);

            msgStack.Children.Add(new Border
            {
                BorderBrush = i < list.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < list.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = msgGrid
            });
        }

        var msgScroller = new ScrollViewer
        {
            Content = msgStack,
            MaxHeight = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(msgScroller, 1);
        container.Children.Add(msgScroller);

        var composer = new StackPanel { Spacing = 8, Padding = new Thickness(12) };
        var noteBox = new TextBox
        {
            PlaceholderText = "填写审稿备注或退回修改说明（Ctrl+Enter 记入）",
            Text = tab.DraftNote,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 62,
            MaxHeight = 130,
            FontSize = S(13)
        };
        noteBox.TextChanged += (_, _) => tab.DraftNote = noteBox.Text;
        noteBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
            {
                _store.PostTaskNote(noteBox.Text);
                e.Handled = true;
            }
        };
        composer.Children.Add(noteBox);

        var actStack = new StackPanel { Spacing = 8 };

        var primaryRow = new Grid { ColumnSpacing = 8 };
        primaryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        primaryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        primaryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        primaryRow.Children.Add(UiHelpers.QuietButton("上传稿件", p, S(12), false, () => _store.SubmitNextVersion(d.Id)));

        var primaryRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (d.State == "已完成")
            primaryRight.Children.Add(UiHelpers.StatusPill("已通过", p, S(11)));
        primaryRight.Children.Add(UiHelpers.PrimaryButton("记入备注", p, S(12), () => _store.PostTaskNote(noteBox.Text)));
        Grid.SetColumn(primaryRight, 2);
        primaryRow.Children.Add(primaryRight);
        actStack.Children.Add(primaryRow);

        if (d.State != "已完成")
        {
            var reviewRow = new Grid { ColumnSpacing = 8 };
            reviewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            reviewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var passBtn = UiHelpers.QuietButton("审核通过", p, S(12), false, () => _store.ReviewTask(d.Id, pass: true));
            passBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            reviewRow.Children.Add(passBtn);

            var rejectBtn = UiHelpers.DangerButton("退回重做", p, S(12), () => _store.ReviewTask(d.Id, pass: false));
            rejectBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(rejectBtn, 1);
            reviewRow.Children.Add(rejectBtn);

            actStack.Children.Add(reviewRow);
        }

        composer.Children.Add(actStack);

        var compBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = composer
        };
        Grid.SetRow(compBorder, 2);
        container.Children.Add(compBorder);

        return UiHelpers.Card(container, p, new Thickness(0));
    }
}
