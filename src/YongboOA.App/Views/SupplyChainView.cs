using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace YongboOA.App.Views;

/// <summary>
/// 供应链 360° 全景看板（挂载于 OaModule.Goods，全面覆盖 12 个 /oa-api/scm/* 视图）：
/// 宽屏左主区 + 右 392px 实时详情检查器；窄屏自动单栏并支持弹窗下钻，零挤压裁剪。
/// </summary>
public sealed partial class SupplyChainView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ScrollViewer _mainScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _mainRoot = new() { Spacing = 14, Padding = new Thickness(24, 18, 24, 28) };
    private readonly ScrollViewer _inspectorScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _inspectorRoot = new() { Spacing = 12, Padding = new Thickness(18, 18, 18, 24) };
    private readonly ColumnDefinition _inspectorCol;
    private bool _isCompactWidth;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public SupplyChainView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _inspectorCol = new ColumnDefinition { Width = new GridLength(392) };
        ColumnDefinitions.Add(_inspectorCol);

        _mainScroller.Content = _mainRoot;
        _inspectorScroller.Content = _inspectorRoot;
        Grid.SetColumn(_mainScroller, 0);
        Grid.SetColumn(_inspectorScroller, 1);
        Children.Add(_mainScroller);
        Children.Add(_inspectorScroller);

        SizeChanged += (_, e) => ApplyResponsiveWidth(e.NewSize.Width);
        _store.ScmDetailChanged += OnDetailChanged;
        Unloaded += (_, _) => _store.ScmDetailChanged -= OnDetailChanged;

        Rebuild();
    }

    private void OnDetailChanged() => UiDispatch.Run(_dq, "SupplyChainView.Detail", () =>
    {
        var p = _store.Settings.CurrentPalette;
        BuildInspectorPane(p);
    });

    private void ApplyResponsiveWidth(double width)
    {
        if (width <= 0) return;
        var compact = width < 1080;
        var padH = width < 760 ? 14.0 : 24.0;
        _mainRoot.Padding = new Thickness(padH, 16, padH, 24);
        if (compact != _isCompactWidth)
        {
            _isCompactWidth = compact;
            _inspectorCol.Width = compact ? new GridLength(0) : new GridLength(392);
            _inspectorScroller.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Rebuild();
        }
    }

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        _inspectorScroller.Background = UiHelpers.Brush(p.Feed);
        _inspectorScroller.BorderBrush = UiHelpers.Brush(p.Line);
        _inspectorScroller.BorderThickness = new Thickness(1, 0, 0, 0);

        BuildMainPane(p);
        BuildInspectorPane(p);
    }

    private void BuildMainPane(ThemePalette p)
    {
        _mainRoot.Children.Clear();

        // 1. 顶部标题 + 数据新鲜度胶囊 + 刷新按钮
        _mainRoot.Children.Add(BuildTopHeader(p));

        var moduleBanner = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Goods), p, S(12), onRetry: () => _ = _store.RefreshLiveScmAsync(reloadMeta: true));
        if (moduleBanner != null)
        {
            _mainRoot.Children.Add(moduleBanner);
            if (_store.GetModuleBanner(OaModule.Goods)?.State == ModuleAccessState.Restricted) return;
        }

        // 2. 全景 KPI 卡片（公司视角有权限且已加载概览时展示）
        if (!_store.ScmCompanyScopeForbidden && _store.GetScmSummaryRow() is { } summary)
            _mainRoot.Children.Add(BuildOverviewKpiRow(summary, p));

        // 3. 5 个业务子 Tab + 搜索工具条
        _mainRoot.Children.Add(BuildTabAndSearchBar(p));

        // 4. action_tag 行动筛选胶囊（在行动看板 / 店铺爆款风险下展示）
        if (_store.ScmActiveTab is "skus" or "shop")
            _mainRoot.Children.Add(BuildActionTagBar(p));

        // 5. 错误横幅或加载提示
        if (!string.IsNullOrWhiteSpace(_store.ScmTabError))
        {
            _mainRoot.Children.Add(UiHelpers.ModuleBannerCard(
                new ModuleStatusBanner(ModuleAccessState.Error, "供应链数据加载失败", _store.ScmTabError),
                p, S(12), onRetry: () => _ = _store.RefreshScmCurrentTabAsync())!);
        }

        // 6. 当前 Tab 主表格（实时订单已整合进统一的「订单」模块，避免入口重复）
        FrameworkElement body = _store.ScmActiveTab switch
        {
            "listings" => BuildListingLinksTable(p),
            "po_list" => BuildPurchaseOrderListTable(p),
            "shop" => BuildShopSkusTable(p),
            "suppliers" => BuildSuppliersTable(p),
            "bottlenecks" => BuildBottlenecksAndAllocations(p),
            "costs" => BuildLegacyCostTable(p),
            _ => BuildSkus360Table(p)
        };
        _mainRoot.Children.Add(body);

        // 7. 分页栏
        if (_store.ScmActiveTab is "listings" or "po_list" or "skus" or "shop" or "suppliers")
            _mainRoot.Children.Add(BuildPaginationBar(p));
    }

    private FrameworkElement BuildTopHeader(ThemePalette p)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        if (_isCompactWidth)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var left = new StackPanel { Spacing = 4 };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        titleLine.Children.Add(new TextBlock
        {
            Text = "供应链 360° 全景库存",
            FontSize = S(21),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        if (_store.ScmCompanyScopeForbidden)
            titleLine.Children.Add(UiHelpers.AnchorPill("店铺/责任人隔离视角", p, S(10.5)));
        left.Children.Add(titleLine);

        left.Children.Add(new TextBlock
        {
            Text = $"范围：{_store.ScopeDisplayName} · 每 30 分钟随数仓原子刷新（实单扣减仍以聚水潭 ERP 为准）。",
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        grid.Children.Add(left);

        // 右侧新鲜度状态条 + 刷新按钮
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var freshColor = _store.ScmFreshnessIsStale ? p.Gold : p.Good;
        var freshPill = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 4, 10, 4),
            Background = UiHelpers.Brush(freshColor, (byte)(p.IsDark ? 34 : 24)),
            BorderBrush = UiHelpers.Brush(freshColor, 110),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = UiHelpers.Brush(freshColor), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = _store.ScmFreshnessLabel, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(freshColor), VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        right.Children.Add(freshPill);
        right.Children.Add(UiHelpers.QuietButton("缺货待发订单 ›", p, S(12), true, () => _store.OpenOrdersScmChain(onlyShortage: true, onlyUnshipped: true)));
        right.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () => _ = _store.RefreshLiveScmAsync(reloadMeta: true)));

        if (_isCompactWidth) Grid.SetRow(right, 1);
        else Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private FrameworkElement BuildOverviewKpiRow(ScmOverviewRowDto summary, ThemePalette p)
    {
        var tags = _store.GetScmTagBuckets().ToDictionary(x => x.BucketKey, StringComparer.OrdinalIgnoreCase);
        long TagCount(string key) => tags.TryGetValue(key, out var r) ? r.SkuCount : 0;

        var transferCount = TagCount("TRANSFER_SHEIN") + TagCount("TRANSFER_SIXIAN");
        var expediteCount = TagCount("EXPEDITE_PO");
        var urgentCount = TagCount("URGENT_REORDER");
        var soonCount = TagCount("REORDER_SOON");
        var overstockCount = TagCount("OVERSTOCK_ALERT");

        var bomExplodedGmv = _store.GetScmExplodeBuckets()
            .Where(x => x.BucketKey is "combine" or "kit" or "combine_kit")
            .Sum(x => x.Gmv30d ?? 0m);
        var bomPct = summary.Gmv30d is > 0 ? Math.Round((double)(bomExplodedGmv / summary.Gmv30d.Value * 100m), 1) : 0;

        var cards = new (string Label, string Value, string Sub, RgbColor AccentColor, Action? OnClick)[]
        {
            (
                "30 日全景 GMV（BOM 穿透）",
                summary.Gmv30d.HasValue ? FormatCompactYuan(summary.Gmv30d.Value) : "—",
                summary.GrossProfit30d.HasValue
                    ? $"毛利 {FormatCompactYuan(summary.GrossProfit30d.Value)} · 组合/材料包占比 {bomPct:0.#}%"
                    : $"组合/材料包拆解占比 {bomPct:0.#}%",
                p.Accent,
                null
            ),
            (
                "在库资金估值（不含箔类仓）",
                summary.InventoryValueCny.HasValue ? FormatCompactYuan(summary.InventoryValueCny.Value) : "无权查看",
                $"滞销积压 {overstockCount} 款 · 库存健康 {TagCount("HEALTHY"):N0} 款",
                p.Gold,
                overstockCount > 0 ? () => _store.SetScmSelectedTag("OVERSTOCK_ALERT") : null
            ),
            (
                "在途未完结 PO 总额",
                summary.OpenPoAmountCny.HasValue ? FormatCompactYuan(summary.OpenPoAmountCny.Value) : "无权查看",
                $"需催在途采购单 {expediteCount:N0} 款 · 即将断货 {soonCount:N0} 款",
                p.Good,
                expediteCount > 0 ? () => _store.SetScmSelectedTag("EXPEDITE_PO") : null
            ),
            (
                "立即干预 SKU（调拨 / 补货）",
                $"{transferCount + expediteCount + urgentCount:N0} 款",
                $"可调拨 {transferCount}（希音 {TagCount("TRANSFER_SHEIN")} / 泗县 {TagCount("TRANSFER_SIXIAN")}）· 紧急补货 {urgentCount:N0}",
                p.Bad,
                () => _store.SetScmSelectedTag(transferCount > 0 ? (TagCount("TRANSFER_SHEIN") > 0 ? "TRANSFER_SHEIN" : "TRANSFER_SIXIAN") : "URGENT_REORDER")
            )
        };

        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        var cols = _isCompactWidth ? 2 : 4;
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (_isCompactWidth)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < cards.Length; i++)
        {
            var (label, val, sub, color, onClick) = cards[i];
            var inner = new StackPanel { Spacing = 4 };
            inner.Children.Add(new Border { Height = 2.5, Width = 28, CornerRadius = new CornerRadius(2), Background = UiHelpers.Brush(color), HorizontalAlignment = HorizontalAlignment.Left });
            inner.Children.Add(new TextBlock { Text = label, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            inner.Children.Add(new TextBlock { Text = val, FontFamily = FontCatalog.MonospaceFont, FontSize = S(19), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
            inner.Children.Add(new TextBlock { Text = sub, FontSize = S(11), Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap, MaxLines = 2 });

            FrameworkElement cardEl;
            if (onClick != null)
            {
                var btn = new Button
                {
                    Content = inner,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(14, 11, 14, 11),
                    CornerRadius = new CornerRadius(12),
                    Background = UiHelpers.Brush(p.Card),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1)
                };
                btn.Click += (_, _) => onClick();
                cardEl = btn;
            }
            else
            {
                cardEl = UiHelpers.Card(inner, p, new Thickness(14, 11, 14, 11), 12);
            }

            Grid.SetColumn(cardEl, i % cols);
            if (_isCompactWidth) Grid.SetRow(cardEl, i / cols);
            grid.Children.Add(cardEl);
        }

        return grid;
    }

    private FrameworkElement BuildTabAndSearchBar(ThemePalette p)
    {
        var wrap = new StackPanel { Spacing = 8 };

        var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var tabs = new List<(string Key, string Label)>();
        if (!_store.ScmCompanyScopeForbidden) tabs.Add(("skus", "行动看板"));
        tabs.Add(("listings", "宝贝链接"));
        tabs.Add(("shop", "店铺爆款"));
        if (!_store.ScmPoAdminForbidden && !_store.ScmCompanyScopeForbidden) tabs.Add(("po_list", "采购单"));
        if (!_store.ScmCompanyScopeForbidden) tabs.Add(("suppliers", "供应商"));
        tabs.Add(("bottlenecks", "材料包瓶颈"));
        tabs.Add(("costs", "缺成本"));

        foreach (var (key, label) in tabs)
        {
            var cap = key;
            tabBar.Children.Add(UiHelpers.QuietButton(label, p, S(12), _store.ScmActiveTab == key, () => _store.SetScmActiveTab(cap)));
        }
        var tabScroll = new ScrollViewer
        {
            Content = tabBar,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        wrap.Children.Add(tabScroll);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (_store.ScmActiveTab == "listings")
        {
            var box = new TextBox
            {
                PlaceholderText = "搜宝贝链接ID / 售出码 / 原子SKU / 商品名…",
                Text = _store.ScmSearchQuery,
                Width = _isCompactWidth ? 210 : 280,
                FontSize = S(12)
            };
            box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { _store.SubmitScmSearch(box.Text); e.Handled = true; } };
            tools.Children.Add(box);
            tools.Children.Add(UiHelpers.QuietButton("搜索", p, S(12), false, () => _store.SubmitScmSearch(box.Text)));
            if (!string.IsNullOrWhiteSpace(_store.ScmSearchQuery))
                tools.Children.Add(UiHelpers.GhostButton("清空", p, S(11.5), () => _store.SubmitScmSearch("")));
            tools.Children.Add(UiHelpers.QuietButton(
                _store.ScmListingOnlyShortage ? "仅缺货链接 ✓" : "全部链接",
                p, S(11.5), _store.ScmListingOnlyShortage,
                () => _store.SetScmListingOnlyShortage(!_store.ScmListingOnlyShortage)));
        }
        else if (_store.ScmActiveTab == "po_list")
        {
            var qBox = new TextBox
            {
                PlaceholderText = "搜 PO号 / 供应商 / 运单号…",
                Text = _store.ScmSearchQuery,
                Width = _isCompactWidth ? 180 : 220,
                FontSize = S(12)
            };
            var purchaserBox = new TextBox
            {
                PlaceholderText = "采购员(精确)",
                Text = _store.ScmPoPurchaserName,
                Width = 110,
                FontSize = S(12)
            };
            qBox.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { _store.SubmitScmPoFilter(qBox.Text, purchaserBox.Text); e.Handled = true; } };
            purchaserBox.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { _store.SubmitScmPoFilter(qBox.Text, purchaserBox.Text); e.Handled = true; } };
            tools.Children.Add(qBox);
            tools.Children.Add(purchaserBox);
            tools.Children.Add(UiHelpers.QuietButton("查询", p, S(12), false, () => _store.SubmitScmPoFilter(qBox.Text, purchaserBox.Text)));
            if (!string.IsNullOrWhiteSpace(_store.ScmSearchQuery) || !string.IsNullOrWhiteSpace(_store.ScmPoPurchaserName))
                tools.Children.Add(UiHelpers.GhostButton("清空", p, S(11.5), () => _store.SubmitScmPoFilter("", "")));
            wrap.Children.Add(tools);

            var poFilters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var d in new[] { 7, 14, 30 })
            {
                var cap = d;
                poFilters.Children.Add(UiHelpers.QuietButton($"近{d}天", p, S(11.5), _store.ScmPoDays == d, () => _store.SetScmPoDays(cap)));
            }
            poFilters.Children.Add(new Border { Width = 1, Height = 16, Background = UiHelpers.Brush(p.Line), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            foreach (var (stVal, stLbl) in new[] { ("", "全部状态"), ("待审核", "待审核"), ("已确认", "已确认(采购)"), ("Confirmed", "已确认(加工)"), ("完成", "已完成") })
            {
                var cap = stVal;
                poFilters.Children.Add(UiHelpers.QuietButton(stLbl, p, S(11.5), _store.ScmPoStatus == stVal, () => _store.SetScmPoStatus(cap)));
            }
            wrap.Children.Add(new ScrollViewer { Content = poFilters, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
            return wrap;
        }
        else if (_store.ScmActiveTab is "skus" or "shop" or "suppliers")
        {
            var placeholder = _store.ScmActiveTab == "suppliers" ? "搜供应商名称，回车查询…" : "搜 SKU 编码 / 商品名，回车查询…";
            var box = new TextBox
            {
                PlaceholderText = placeholder,
                Text = _store.ScmSearchQuery,
                Width = _isCompactWidth ? 220 : 280,
                FontSize = S(12)
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    _store.SubmitScmSearch(box.Text);
                    e.Handled = true;
                }
            };
            tools.Children.Add(box);
            tools.Children.Add(UiHelpers.QuietButton("搜索", p, S(12), false, () => _store.SubmitScmSearch(box.Text)));
            if (!string.IsNullOrWhiteSpace(_store.ScmSearchQuery))
                tools.Children.Add(UiHelpers.GhostButton("清空", p, S(11.5), () => _store.SubmitScmSearch("")));
            if (_store.ScmActiveTab == "suppliers")
            {
                tools.Children.Add(UiHelpers.QuietButton(
                    _store.ScmOnlyActiveSuppliers ? "仅活跃供应商 ✓" : "全部供应商",
                    p, S(11.5), _store.ScmOnlyActiveSuppliers,
                    () => _store.SetScmOnlyActiveSuppliers(!_store.ScmOnlyActiveSuppliers)));
            }
        }
        else if (_store.ScmActiveTab == "bottlenecks")
        {
            foreach (var d in new[] { 7, 14, 30 })
            {
                var cap = d;
                tools.Children.Add(UiHelpers.QuietButton($"调拨近 {d} 天", p, S(11.5), _store.ScmAllocationDays == d, () => _store.SetScmAllocationDays(cap)));
            }
        }
        else if (_store.ScmActiveTab == "costs")
        {
            foreach (var f in new[] { "全部", "缺成本" })
            {
                var cap = f;
                tools.Children.Add(UiHelpers.QuietButton(f, p, S(11.5), _store.GoodsFilter == f, () => _store.SetGoodsFilter(cap)));
            }
        }

        if (tools.Children.Count > 0)
            wrap.Children.Add(tools);
        return wrap;
    }

    private FrameworkElement BuildActionTagBar(ThemePalette p)
    {
        var counts = _store.GetScmTagBuckets().ToDictionary(x => x.BucketKey, x => x.SkuCount, StringComparer.OrdinalIgnoreCase);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

        row.Children.Add(BuildTagChip("", "全部", null, ScmTagTone.Neutral, p));
        foreach (var meta in ScmActionTagCatalog.Ordered.Where(m => m.IsPrimaryAction))
        {
            long? cnt = _store.ScmActiveTab == "skus" && counts.TryGetValue(meta.Code, out var v) ? v : null;
            row.Children.Add(BuildTagChip(meta.Code, meta.ShortLabel, cnt, meta.Tone, p));
        }

        // 非标 / 父码折叠菜单（防止按钮铺满两行）
        var secondaryTags = ScmActionTagCatalog.Ordered.Where(m => !m.IsPrimaryAction).ToList();
        var activeSecondary = secondaryTags.FirstOrDefault(m => string.Equals(m.Code, _store.ScmSelectedTag, StringComparison.OrdinalIgnoreCase));
        var moreBtn = UiHelpers.QuietButton(
            activeSecondary != null ? $"分类: {activeSecondary.ShortLabel} ▾" : "非标/父码 ▾",
            p, S(11.5), activeSecondary != null, () => { });
        var menu = new MenuFlyout();
        foreach (var meta in secondaryTags)
        {
            var suffix = _store.ScmActiveTab == "skus" && counts.TryGetValue(meta.Code, out var v) ? $" ({v:N0})" : "";
            var item = new MenuFlyoutItem { Text = meta.Label + suffix };
            var cap = meta.Code;
            item.Click += (_, _) => _store.SetScmSelectedTag(cap);
            menu.Items.Add(item);
        }
        moreBtn.Flyout = menu;
        row.Children.Add(moreBtn);

        return new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    private Button BuildTagChip(string code, string label, long? count, ScmTagTone tone, ThemePalette p)
    {
        var active = string.Equals(_store.ScmSelectedTag, code, StringComparison.OrdinalIgnoreCase);
        var color = ResolveToneColor(tone, p);

        var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(code))
            inner.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = UiHelpers.Brush(color), VerticalAlignment = VerticalAlignment.Center });
        inner.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = S(11.5),
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UiHelpers.Brush(active ? p.Fg : p.Sub),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (count.HasValue)
        {
            inner.Children.Add(new TextBlock
            {
                Text = count.Value.ToString("N0"),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(active ? color : p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        var btn = new Button
        {
            Content = inner,
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(13),
            Background = active ? UiHelpers.Brush(color, (byte)(p.IsDark ? 42 : 28)) : UiHelpers.Brush(p.Card),
            BorderBrush = active ? UiHelpers.Brush(color, 130) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        btn.Click += (_, _) => _store.SetScmSelectedTag(code);
        return btn;
    }

    // ==================== Tab 1: SKU 360° 行动看板 ====================

    private FrameworkElement BuildSkus360Table(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("SKU / 品名 / 供应商", 2.25, false), ("决策标签", 1.1, false), ("7日销 / 周转", 1.05, true), ("主仓净额 / 跨仓", 1.2, true), ("在途 PO", 0.85, true), ("30日 GMV / 毛利", 1.25, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmSkus.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在查询供应链 360° SKU 全景视图…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        if (_store.ScmSkus.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前筛选条件下暂无匹配 SKU。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmSkus.Count; i++)
        {
            var r = _store.ScmSkus[i];
            var selected = string.Equals(_store.ScmSelectedSkuId, r.SkuId, StringComparison.OrdinalIgnoreCase);
            var grid = MakeCols([2.25, 1.1, 1.05, 1.2, 0.85, 1.25]);

            // Col 0: SKU + 品名 + 有效供应商
            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col0.Children.Add(new TextBlock
            {
                Text = r.SkuId,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col0.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.SkuName) ? "未命名 SKU" : r.SkuName,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var supText = string.IsNullOrWhiteSpace(r.EffectiveSupplierName) || r.EffectiveSupplierName == "无供应商"
                ? "无近 2 年采购供应商"
                : r.EffectiveSupplierName;
            var extraTag = (r.KitCount > 0 ? $" · 材料包×{r.KitCount}" : "") + (r.CombineParentCount > 0 ? $" · 组合×{r.CombineParentCount}" : "");
            col0.Children.Add(new TextBlock
            {
                Text = supText + extraTag,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(col0);

            // Col 1: action_tag 胶囊
            var tagBadge = BuildActionTagBadge(r.ActionTag, p);
            tagBadge.HorizontalAlignment = HorizontalAlignment.Left;
            tagBadge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tagBadge, 1);
            grid.Children.Add(tagBadge);

            // Col 2: 7日消耗 / 周转天数
            var col2 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col2.Children.Add(new TextBlock
            {
                Text = $"{r.RealTotalQty7d:N0} 件",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var turnStr = r.RealTurnoverDays7d.HasValue ? $"{r.RealTurnoverDays7d.Value:0.#}天" : "—";
            var leadStr = r.AvgLeadDays180d.HasValue ? $"/交{r.AvgLeadDays180d.Value:0.#}天" : "";
            col2.Children.Add(new TextBlock
            {
                Text = $"周转{turnStr}{leadStr}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(r.RealTurnoverDays7d.HasValue && r.RealTurnoverDays7d.Value < (r.AvgLeadDays180d ?? 7) ? p.Bad : p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col2, 2);
            grid.Children.Add(col2);

            // Col 3: 国内主仓净额 + 跨仓可售
            var col3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col3.Children.Add(new TextBlock
            {
                Text = r.DomesticNetQty.ToString("+#,##0;-#,##0;0"),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(r.DomesticNetQty < 0 ? p.Bad : p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var crossParts = new List<string>();
            if (r.SheinWhOrderable > 0) crossParts.Add($"希音{r.SheinWhOrderable}");
            if (r.SixianWhOrderable > 0) crossParts.Add($"泗县{r.SixianWhOrderable}");
            if (r.FoilWhQty > 0) crossParts.Add($"箔{r.FoilWhQty}");
            col3.Children.Add(new TextBlock
            {
                Text = crossParts.Count > 0 ? string.Join("·", crossParts) : $"主仓 {r.MainQty:N0}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(crossParts.Count > 0 && r.DomesticNetQty < 0 ? p.AccentFg : p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            // Col 4: 在途 PO
            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col4.Children.Add(new TextBlock
            {
                Text = r.OpenPoCount > 0 ? $"{r.OpenPoQty:N0}" : "—",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = r.OpenPoCount > 0 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(r.OpenPoCount > 0 ? p.Good : p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col4.Children.Add(new TextBlock
            {
                Text = r.OpenPoCount > 0 ? $"{r.OpenPoCount}单在途" : "无在途",
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            // Col 5: 30日 GMV / 毛利率 / 库存资金（脱敏安全）
            var col5 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col5.Children.Add(new TextBlock
            {
                Text = r.RealGmv30d.HasValue ? FormatCompactYuan(r.RealGmv30d.Value) : "—",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var finSub = r.RealGrossMarginPct30d.HasValue
                ? $"毛利 {r.RealGrossMarginPct30d.Value:0.#}%"
                : (r.InventoryValueCny.HasValue ? $"库资 {FormatCompactYuan(r.InventoryValueCny.Value)}" : "—");
            if (r.RealGrossMarginPct30d.HasValue && r.InventoryValueCny is > 0)
                finSub = $"毛{r.RealGrossMarginPct30d.Value:0.#}%·资{FormatCompactYuan(r.InventoryValueCny.Value)}";
            col5.Children.Add(new TextBlock
            {
                Text = finSub,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col5, 5);
            grid.Children.Add(col5);

            var captured = r;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmSkus.Count - 1, p, () => OnPickSku(captured.SkuId, skuSummary: captured)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    // ==================== Tab 2: 店铺爆款物理消耗与缺货风险 ====================

    private FrameworkElement BuildShopSkusTable(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("原子 SKU / 品名", 2.2, false), ("店铺 / 平台", 1.25, false), ("决策标签", 1.1, false), ("7日 / 30日销量", 1.0, true), ("主仓净额 / 跨仓", 1.1, true), ("30日 GMV / 毛利", 1.15, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmShopSkus.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在加载店铺与责任人权限范围内的爆款物理风险…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }
        if (_store.ScmShopSkus.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前店铺范围与筛选条件下暂无爆款风险记录。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmShopSkus.Count; i++)
        {
            var r = _store.ScmShopSkus[i];
            var selected = string.Equals(_store.ScmSelectedSkuId, r.AtomSkuId, StringComparison.OrdinalIgnoreCase);
            var grid = MakeCols([2.2, 1.25, 1.1, 1.0, 1.1, 1.15]);

            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col0.Children.Add(new TextBlock { Text = r.AtomSkuId, FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            col0.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(r.SkuName) ? "未命名 SKU" : r.SkuName, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub), TextTrimming = TextTrimming.CharacterEllipsis });
            if (!string.IsNullOrWhiteSpace(r.EffectiveSupplierName))
                col0.Children.Add(new TextBlock { Text = r.EffectiveSupplierName, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            grid.Children.Add(col0);

            var col1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col1.Children.Add(new TextBlock { Text = _store.ResolveShopName(r.ShopId), FontSize = S(12), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            col1.Children.Add(new TextBlock { Text = $"{r.Platform ?? "—"} · {r.OrderCount30d}单", FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted) });
            Grid.SetColumn(col1, 1);
            grid.Children.Add(col1);

            var badge = BuildActionTagBadge(r.ActionTag, p);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var col3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col3.Children.Add(new TextBlock { Text = $"{r.Qty7d:N0} / 7天", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Right });
            col3.Children.Add(new TextBlock { Text = $"{r.Qty30d:N0} / 30天", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col4.Children.Add(new TextBlock { Text = r.DomesticNetQty.ToString("+#,##0;-#,##0;0"), FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(r.DomesticNetQty < 0 ? p.Bad : p.Fg), HorizontalAlignment = HorizontalAlignment.Right });
            var cross = r.SheinWhOrderable > 0 ? $"希音{r.SheinWhOrderable}" : r.SixianWhOrderable > 0 ? $"泗县{r.SixianWhOrderable}" : (r.OpenPoQty > 0 ? $"在途{r.OpenPoQty}" : $"主仓{r.MainQty}");
            col4.Children.Add(new TextBlock { Text = cross, FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            var col5 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col5.Children.Add(new TextBlock { Text = r.Gmv30d.HasValue ? FormatCompactYuan(r.Gmv30d.Value) : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Right });
            col5.Children.Add(new TextBlock { Text = r.GrossMarginPct30d.HasValue ? $"毛利率 {r.GrossMarginPct30d.Value:0.#}%" : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col5, 5);
            grid.Children.Add(col5);

            var captured = r;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmShopSkus.Count - 1, p, () => OnPickSku(captured.AtomSkuId, shopSummary: captured)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    // ==================== Tab 3: 供应商 360° 绩效与下游毛利 ====================

    private FrameworkElement BuildSuppliersTable(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("供应商 / 分组", 2.1, false), ("90日采购 / 交期", 1.35, true), ("在途 PO", 0.95, true), ("库存占用", 0.95, true), ("下游30日GMV", 1.3, true), ("风险 SKU", 0.95, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmSuppliers.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在聚合供应商 360° 上下游绩效…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }
        if (_store.ScmSuppliers.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前筛选条件下暂无供应商数据。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmSuppliers.Count; i++)
        {
            var r = _store.ScmSuppliers[i];
            var selected = _store.ScmSelectedSupplier?.SupplierId == r.SupplierId;
            var grid = MakeCols([2.1, 1.35, 0.95, 0.95, 1.3, 0.95]);

            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col0.Children.Add(new TextBlock { Text = r.SupplierName, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            var meta = string.Join(" · ", new[] { r.GroupName, r.PayMethod, $"关联 {r.LinkedSkuCount} 款" }.Where(x => !string.IsNullOrWhiteSpace(x)));
            col0.Children.Add(new TextBlock { Text = meta, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            grid.Children.Add(col0);

            var col1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col1.Children.Add(new TextBlock { Text = r.PurchaseAmount90d.HasValue ? FormatCompactYuan(r.PurchaseAmount90d.Value) : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Right });
            var lead = r.AvgLeadDays180d.HasValue ? $"交期{r.AvgLeadDays180d.Value:0.#}天" : "交期—";
            var ret = r.ReturnRate90dPct.HasValue ? $"退{r.ReturnRate90dPct.Value:0.#}%" : "";
            col1.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(ret) ? lead : $"{lead} · {ret}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col1, 1);
            grid.Children.Add(col1);

            var col2 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col2.Children.Add(new TextBlock { Text = r.OpenPoCount > 0 ? $"{r.OpenPoCount} 单" : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), FontWeight = r.OpenPoCount > 0 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = UiHelpers.Brush(r.OpenPoCount > 0 ? p.Good : p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            col2.Children.Add(new TextBlock { Text = r.OpenPoAmount.HasValue && r.OpenPoAmount > 0 ? FormatCompactYuan(r.OpenPoAmount.Value) : $"{r.OpenPoQty}件", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col2, 2);
            grid.Children.Add(col2);

            var col3 = new TextBlock
            {
                Text = r.InventoryValueCny.HasValue ? FormatCompactYuan(r.InventoryValueCny.Value) : "—",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col4.Children.Add(new TextBlock { Text = r.DownstreamGmv30d.HasValue ? FormatCompactYuan(r.DownstreamGmv30d.Value) : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Right });
            col4.Children.Add(new TextBlock { Text = r.DownstreamMarginPct30d.HasValue ? $"毛利率 {r.DownstreamMarginPct30d.Value:0.#}%" : $"动销 {r.ActiveSoldSkus30d} 款", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            var col5 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            col5.Children.Add(new TextBlock { Text = r.UrgentShortageSkus > 0 ? $"缺 {r.UrgentShortageSkus}" : "无缺货", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), FontWeight = r.UrgentShortageSkus > 0 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = UiHelpers.Brush(r.UrgentShortageSkus > 0 ? p.Bad : p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            col5.Children.Add(new TextBlock { Text = r.OverstockSkus > 0 ? $"滞 {r.OverstockSkus}" : "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(r.OverstockSkus > 0 ? p.Gold : p.Muted), HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(col5, 5);
            grid.Children.Add(col5);

            var captured = r;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmSuppliers.Count - 1, p, () => OnPickSupplier(captured)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    // ==================== Tab 4: 材料包连带缺料瓶颈 & 跨仓调拨记录 ====================

    private FrameworkElement BuildBottlenecksAndAllocations(ThemePalette p)
    {
        var stack = new StackPanel { Spacing = 14 };

        // Section A: 材料包连带缺料瓶颈专榜
        var bottleCard = new StackPanel();
        bottleCard.Children.Add(new Border
        {
            Padding = new Thickness(14, 10, 14, 8),
            Child = new TextBlock { Text = "材料包 (ZH) 连带缺料瓶颈子料专榜（按影响材料包数降序）", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) }
        });
        bottleCard.Children.Add(BuildTableHeader(
            [("瓶颈子料 SKU / 供应商", 2.4, false), ("影响材料包", 0.9, true), ("7日总需求", 0.9, true), ("主仓净额", 0.9, true), ("在途采购", 0.9, true), ("周转天数", 0.85, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmBottlenecks.Count == 0)
            bottleCard.Children.Add(BuildLoadingHint("正在加载材料包瓶颈子料…", p));
        else if (_store.ScmBottlenecks.Count == 0)
            bottleCard.Children.Add(BuildEmptyHint("当前无连带缺料瓶颈子料。", p));
        else
        {
            for (var i = 0; i < _store.ScmBottlenecks.Count; i++)
            {
                var r = _store.ScmBottlenecks[i];
                var selected = string.Equals(_store.ScmSelectedSkuId, r.SkuId, StringComparison.OrdinalIgnoreCase);
                var grid = MakeCols([2.4, 0.9, 0.9, 0.9, 0.9, 0.85]);

                var c0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                c0.Children.Add(new TextBlock { Text = r.SkuId, FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                c0.Children.Add(new TextBlock { Text = r.SkuName, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub), TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrWhiteSpace(r.SupplierName))
                    c0.Children.Add(new TextBlock { Text = r.SupplierName, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(c0);

                var c1 = RightMono($"{r.KitCount} 个", p.Bad, bold: true); Grid.SetColumn(c1, 1); grid.Children.Add(c1);
                var c2 = RightMono($"{r.Demand7dTotal:N0}", p.Fg); Grid.SetColumn(c2, 2); grid.Children.Add(c2);
                var c3 = RightMono(r.DomesticNetQty.ToString("+#,##0;-#,##0;0"), r.DomesticNetQty < 0 ? p.Bad : p.Fg, bold: true); Grid.SetColumn(c3, 3); grid.Children.Add(c3);
                var c4 = RightMono(r.PurchaseQty > 0 ? $"{r.PurchaseQty:N0}" : "—", r.PurchaseQty > 0 ? p.Good : p.Muted); Grid.SetColumn(c4, 4); grid.Children.Add(c4);
                var c5 = RightMono(r.TurnoverDays7d.HasValue ? $"{r.TurnoverDays7d.Value:0.#}天" : "—", p.Muted); Grid.SetColumn(c5, 5); grid.Children.Add(c5);

                var captured = r;
                bottleCard.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmBottlenecks.Count - 1, p, () => OnPickSku(captured.SkuId, bottleneckSummary: captured)));
            }
        }
        stack.Children.Add(UiHelpers.Card(bottleCard, p, new Thickness(0), 14));

        // Section B: 跨仓调拨单历史记录
        var allocCard = new StackPanel();
        allocCard.Children.Add(new Border
        {
            Padding = new Thickness(14, 10, 14, 8),
            Child = new TextBlock { Text = $"跨仓调拨单历史记录（近 {_store.ScmAllocationDays} 天）", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) }
        });
        allocCard.Children.Add(BuildTableHeader(
            [("调拨单号 / 时间", 1.6, false), ("方向 / 状态", 1.0, false), ("来源仓 → 目标仓", 2.2, false), ("款数 / 件数", 0.95, true), ("金额", 0.95, true)],
            p));

        if (_store.ScmAllocations.Count == 0 && !_store.ScmIsLoadingTab)
            allocCard.Children.Add(BuildEmptyHint($"近 {_store.ScmAllocationDays} 天暂无跨仓调拨记录。", p));
        else
        {
            for (var i = 0; i < _store.ScmAllocations.Count; i++)
            {
                var r = _store.ScmAllocations[i];
                var grid = MakeCols([1.6, 1.0, 2.2, 0.95, 0.95]);

                var c0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                c0.Children.Add(new TextBlock { Text = $"#{r.IoId}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                c0.Children.Add(new TextBlock { Text = r.IoDate ?? "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted) });
                grid.Children.Add(c0);

                var c1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
                c1.Children.Add(UiHelpers.StatusPill(r.Direction, p, S(10)));
                c1.Children.Add(new TextBlock { Text = r.Status, FontSize = S(11), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(c1, 1);
                grid.Children.Add(c1);

                var route = $"{r.Warehouse ?? r.WmsCoName ?? "—"} → {r.LinkWarehouse ?? "—"}";
                var c2 = new TextBlock { Text = route, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(c2, 2);
                grid.Children.Add(c2);

                var c3 = RightMono($"{r.TotalSkuIds}款 · {r.TotalQty:N0}件", p.Fg); Grid.SetColumn(c3, 3); grid.Children.Add(c3);
                var c4 = RightMono(r.TotalAmount.HasValue ? FormatCompactYuan(r.TotalAmount.Value) : "—", p.Sub); Grid.SetColumn(c4, 4); grid.Children.Add(c4);

                allocCard.Children.Add(new Border
                {
                    Padding = new Thickness(14, 9, 14, 9),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(0, 0, 0, i < _store.ScmAllocations.Count - 1 ? 1 : 0),
                    Child = grid
                });
            }
        }
        stack.Children.Add(UiHelpers.Card(allocCard, p, new Thickness(0), 14));
        return stack;
    }

    // ==================== Tab 5: 保留原有缺成本商品排查 ====================

    private FrameworkElement BuildLegacyCostTable(ThemePalette p)
    {
        var rows = _store.GoodsFilter == "缺成本"
            ? _store.Products.Where(x => x.MissingCostLines > 0).ToList()
            : _store.Products.ToList();

        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("商品 / 编码", 2.2, false), ("店铺", 1.1, false), ("销量", 0.7, true), ("销售额", 1.0, true), ("核实成本", 1.0, true), ("状态", 0.9, false)],
            p));

        if (rows.Count == 0)
        {
            table.Children.Add(BuildEmptyHint(_store.GoodsFilter == "缺成本" ? "没有缺成本的商品。" : "当前暂无订单动销商品数据。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var missing = r.MissingCostLines > 0;
            var grid = MakeCols([2.2, 1.1, 0.7, 1.0, 1.0, 0.9]);

            var c0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            c0.Children.Add(new TextBlock { Text = r.ProductName, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            c0.Children.Add(new TextBlock { Text = r.Sku, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            grid.Children.Add(c0);

            var c1 = new TextBlock { Text = r.ShopName, FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(c1, 1); grid.Children.Add(c1);

            var c2 = RightMono(r.Quantity.ToString("N0"), p.Fg); Grid.SetColumn(c2, 2); grid.Children.Add(c2);
            var c3 = RightMono(ApiValueHelpers.FormatYuan(r.ItemPayTotal), p.Fg); Grid.SetColumn(c3, 3); grid.Children.Add(c3);
            var c4 = RightMono(missing ? $"缺 {r.MissingCostLines} 行" : ApiValueHelpers.FormatYuan(r.CostVerifiedTotal), missing ? p.Bad : p.Fg); Grid.SetColumn(c4, 4); grid.Children.Add(c4);

            var c5 = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Child = UiHelpers.StatusPill(missing ? "缺成本" : "已核实", p, S(10.5)) };
            Grid.SetColumn(c5, 5); grid.Children.Add(c5);

            var capSku = r.Sku;
            table.Children.Add(WrapInteractiveRow(grid, false, i < rows.Count - 1, p, () => OnPickSku(capSku)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    private FrameworkElement BuildPaginationBar(ThemePalette p)
    {
        var pageNo = (_store.ScmPageOffset / WorkspaceStore.ScmPageSize) + 1;
        var row = new Grid { Padding = new Thickness(4, 2, 4, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var hint = _store.ScmActiveTab switch
        {
            "orders" => "点击任意订单在右侧穿透商品/原子 SKU/库存/采购单（新单自动 0 延迟实时）",
            "listings" => "点击任意宝贝链接在右侧查看穿透原子 SKU 360° 与关联采购单",
            "po_list" => "点击任意采购单在右侧展开单头、全量商品明细与进出仓核销",
            "suppliers" => "点击任意供应商查看全部未完结在途 PO 单",
            _ => "点击任意行查看 11 仓 / 在途 PO / 历史入库价 / BOM 详情"
        };
        row.Children.Add(new TextBlock
        {
            Text = _store.ScmIsLoadingTab ? "正在加载数据…" : $"第 {pageNo} 页 · 每页 {WorkspaceStore.ScmPageSize} 条 · {hint}",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var prev = UiHelpers.QuietButton("上一页", p, S(11.5), false, () => _store.NavigateScmPage(-1));
        prev.IsEnabled = _store.ScmPageOffset > 0 && !_store.ScmIsLoadingTab;
        var next = UiHelpers.QuietButton("下一页", p, S(11.5), false, () => _store.NavigateScmPage(1));
        next.IsEnabled = _store.ScmHasMore && !_store.ScmIsLoadingTab;
        btns.Children.Add(prev);
        btns.Children.Add(next);
        Grid.SetColumn(btns, 1);
        row.Children.Add(btns);
        return row;
    }

    private void OnPickSku(
        string skuId,
        ScmSku360RowDto? skuSummary = null,
        ScmShopSkuRowDto? shopSummary = null,
        ScmBottleneckRowDto? bottleneckSummary = null,
        ScmListingLinkRowDto? listingSummary = null)
    {
        _store.SelectScmSku(skuId, skuSummary, shopSummary, bottleneckSummary, listingSummary);
        Rebuild();
        if (_isCompactWidth && XamlRoot != null)
            _ = ShowCompactInspectorDialogAsync($"SKU 详情 · {skuId}");
    }

    private void OnPickSupplier(ScmSupplier360RowDto supplier)
    {
        _store.SelectScmSupplier(supplier);
        Rebuild();
        if (_isCompactWidth && XamlRoot != null)
            _ = ShowCompactInspectorDialogAsync($"供应商详情 · {supplier.SupplierName}");
    }

    private void OnPickOrder(ScmShopOrderPanoramaRowDto order)
    {
        _store.SelectScmOrder(order);
        Rebuild();
        if (_isCompactWidth && XamlRoot != null)
            _ = ShowCompactInspectorDialogAsync($"订单全链路 · {order.BizOrderNo}");
    }

    private void OnPickPurchaseOrder(string poId)
    {
        _store.SelectScmPurchaseOrder(poId);
        Rebuild();
        if (_isCompactWidth && XamlRoot != null)
            _ = ShowCompactInspectorDialogAsync($"采购单详情 · PO #{poId}");
    }

    // ==================== 共用排版与颜色工具 ====================

    private static RgbColor ResolveToneColor(ScmTagTone tone, ThemePalette p) => tone switch
    {
        ScmTagTone.Danger => p.Bad,
        ScmTagTone.Warn => p.Gold,
        ScmTagTone.Good => p.Good,
        ScmTagTone.Accent => p.AccentFg,
        _ => p.Sub
    };

    private Border BuildActionTagBadge(string? code, ThemePalette p)
    {
        var meta = ScmActionTagCatalog.Resolve(code);
        var color = ResolveToneColor(meta.Tone, p);
        return new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Background = UiHelpers.Brush(color, (byte)(p.IsDark ? 36 : 24)),
            BorderBrush = UiHelpers.Brush(color, 110),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = meta.ShortLabel,
                FontSize = S(10.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(color)
            }
        };
    }

    private Grid MakeCols(double[] weights)
    {
        var g = new Grid { ColumnSpacing = 10 };
        foreach (var w in weights)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        return g;
    }

    private Border BuildTableHeader((string Title, double Weight, bool Right)[] cols, ThemePalette p)
    {
        var g = new Grid { ColumnSpacing = 10 };
        for (var i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols[i].Weight, GridUnitType.Star) });
            var tb = new TextBlock
            {
                Text = cols[i].Title,
                FontSize = S(11),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                TextAlignment = cols[i].Right ? TextAlignment.Right : TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
        }
        return new Border
        {
            Padding = new Thickness(14, 9, 14, 9),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = g
        };
    }

    private FrameworkElement WrapInteractiveRow(UIElement content, bool selected, bool bottomDivider, ThemePalette p, Action onClick)
    {
        var btn = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 9, 14, 9),
            CornerRadius = new CornerRadius(0),
            Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, bottomDivider ? 1 : 0)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private TextBlock RightMono(string text, RgbColor color, bool bold = false) => new()
    {
        Text = text,
        FontFamily = FontCatalog.MonospaceFont,
        FontSize = S(12),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = UiHelpers.Brush(color),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right
    };

    private TextBlock BuildLoadingHint(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = S(12.5),
        Foreground = UiHelpers.Brush(p.Muted),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(16, 28, 16, 28)
    };

    private TextBlock BuildEmptyHint(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = S(12.5),
        Foreground = UiHelpers.Brush(p.Muted),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(16, 28, 16, 28)
    };

    private static string FormatCompactYuan(decimal value)
    {
        var abs = Math.Abs(value);
        if (abs >= 10000m) return $"¥{value / 10000m:0.##}万";
        return ApiValueHelpers.FormatYuan(value);
    }

    private void CopyText(string text, string label)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
        _store.ShowToast($"已复制 {label}：{text}");
    }
}
