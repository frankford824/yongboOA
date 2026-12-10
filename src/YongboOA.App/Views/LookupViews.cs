using Microsoft.UI;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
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

namespace YongboOA.App.Views;

/// <summary>统一「订单」工作台：默认启用 v4.0 全链路订单视图（左筛选表 + 右侧 420px 实时拆单/库存/采购单穿透检查器），并支持一键切回历史账务订单。</summary>
public sealed class OrdersLookupView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly Grid _leftHost = new();
    private readonly ScrollViewer _inspectorScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _inspectorRoot = new() { Spacing = 10, Padding = new Thickness(18, 18, 18, 24) };
    private readonly StackPanel _tableRows = new() { Spacing = 0 };
    private readonly Border _tableCard;
    private readonly ScrollViewer _tableScroller;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public OrdersLookupView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();

        _tableCard = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Child = _tableRows
        };
        _tableScroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(24, 0, 24, 24),
            Content = _tableCard
        };

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 460 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });

        Grid.SetColumn(_leftHost, 0);
        Grid.SetColumn(_inspectorScroller, 1);
        _inspectorScroller.Content = _inspectorRoot;

        Children.Add(_leftHost);
        Children.Add(_inspectorScroller);

        _store.OrderSelectionChanged += OnSelectionChanged;
        _store.ScmDetailChanged += OnScmDetailChanged;
        Unloaded += (_, _) =>
        {
            _store.OrderSelectionChanged -= OnSelectionChanged;
            _store.ScmDetailChanged -= OnScmDetailChanged;
        };

        Rebuild();
    }

    private bool IsScmChainMode => _store.OrdersUseScmChain && _store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie;

    private void OnSelectionChanged() => UiDispatch.Run(_dq, "OrdersLookupView.Selection", () =>
    {
        var p = _store.Settings.CurrentPalette;
        PopulateTable(p);
        BuildInspector(p);
    });

    private void OnScmDetailChanged() => UiDispatch.Run(_dq, "OrdersLookupView.ScmDetail", () =>
    {
        if (!IsScmChainMode) return;
        var p = _store.Settings.CurrentPalette;
        PopulateTable(p);
        BuildInspector(p);
    });

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        _inspectorScroller.Background = UiHelpers.Brush(p.Feed);
        _inspectorScroller.BorderBrush = UiHelpers.Brush(p.Line);
        _inspectorScroller.BorderThickness = new Thickness(1, 0, 0, 0);

        BuildLeftPane(p);
        BuildInspector(p);
    }

    private List<OaOrderRecord> GetFilteredOrders()
    {
        var list = _store.Orders.AsEnumerable();
        if (_store.OrderFilterView == "有效") list = list.Where(o => o.IsValid && !o.IsBrush);
        else if (_store.OrderFilterView == "异常") list = list.Where(o => !o.IsValid || o.IsBrush || o.Status == "退款中");
        return list.ToList();
    }

    private void BuildLeftPane(ThemePalette p)
    {
        _leftHost.Children.Clear();
        _leftHost.RowDefinitions.Clear();
        _leftHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _leftHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new StackPanel { Spacing = 10, Padding = new Thickness(24, 18, 24, 12) };
        var titleRow = new Grid();
        var titleLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        titleLeft.Children.Add(new TextBlock { Text = "订单", FontSize = S(22), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });

        if (_store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
        {
            var modeSwitch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            modeSwitch.Children.Add(UiHelpers.QuietButton("全链路订单", p, S(11.5), IsScmChainMode, () => _store.SetOrdersUseScmChain(true)));
            modeSwitch.Children.Add(UiHelpers.QuietButton("历史账务订单", p, S(11.5), !IsScmChainMode, () => _store.SetOrdersUseScmChain(false)));
            titleLeft.Children.Add(modeSwitch);
        }
        titleRow.Children.Add(titleLeft);

        var rangePills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        if (IsScmChainMode)
        {
            foreach (var d in new[] { 3, 7, 14, 30 })
            {
                var cap = d;
                rangePills.Children.Add(UiHelpers.QuietButton($"近 {d} 天", p, S(11.5), _store.ScmOrderDays == d, () => _store.SetScmOrderDays(cap)));
            }
            rangePills.Children.Add(UiHelpers.QuietButton("刷新", p, S(11.5), false, () => _ = _store.RefreshLiveScmOrdersAsync()));
        }
        else
        {
            foreach (var (rk, rl) in new[] { ("today", "今天"), ("week", "近 7 天"), ("month", "本月") })
            {
                var cap = rk;
                rangePills.Children.Add(UiHelpers.QuietButton(rl, p, S(11.5), _store.DashboardRange == rk, () =>
                {
                    _store.SetDashboardRange(cap);
                    _ = _store.RefreshLiveOrdersAsync();
                }));
            }
        }
        titleRow.Children.Add(rangePills);
        head.Children.Add(titleRow);

        if (IsScmChainMode)
        {
            var searchAndPagerRow = new Grid { ColumnSpacing = 8 };
            searchAndPagerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchAndPagerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var searchBox = new TextBox
            {
                PlaceholderText = "搜订单号 / 原子 SKU / 商品名...",
                Text = _store.ScmOrdersSearchQuery,
                Width = 240,
                FontSize = S(12)
            };
            searchBox.TextChanged += (_, _) => _store.ScmOrdersSearchQuery = searchBox.Text;
            searchBox.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    _store.SubmitScmOrdersSearch(searchBox.Text);
                    e.Handled = true;
                }
            };
            leftTools.Children.Add(searchBox);
            leftTools.Children.Add(UiHelpers.QuietButton("查询", p, S(11.5), false, () => _store.SubmitScmOrdersSearch(searchBox.Text)));
            if (!string.IsNullOrWhiteSpace(_store.ScmOrdersSearchQuery))
                leftTools.Children.Add(UiHelpers.GhostButton("清空", p, S(11), () => _store.SubmitScmOrdersSearch("")));
            searchAndPagerRow.Children.Add(leftTools);

            var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var pageNo = _store.ScmOrdersPageOffset / WorkspaceStore.ScmPageSize + 1;
            var prevBtn = UiHelpers.QuietButton("上一页", p, S(11), false, () => _store.NavigateScmOrdersPage(-1));
            prevBtn.IsEnabled = _store.ScmOrdersPageOffset > 0 && !_store.ScmOrdersLoading;
            var nextBtn = UiHelpers.QuietButton("下一页", p, S(11), false, () => _store.NavigateScmOrdersPage(1));
            nextBtn.IsEnabled = _store.ScmOrdersHasMore && !_store.ScmOrdersLoading;
            pager.Children.Add(prevBtn);
            pager.Children.Add(new TextBlock
            {
                Text = _store.ScmOrdersLoading ? "加载中..." : $"第 {pageNo} 页 · {_store.ScmShopOrders.Count} 笔",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            pager.Children.Add(nextBtn);
            Grid.SetColumn(pager, 1);
            searchAndPagerRow.Children.Add(pager);
            head.Children.Add(searchAndPagerRow);

            var filterStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            filterStrip.Children.Add(UiHelpers.QuietButton(_store.ScmOrderOnlyShortage ? "仅缺货 ✓" : "仅缺货", p, S(11), _store.ScmOrderOnlyShortage, () => _store.ToggleScmOrderFilter("shortage")));
            filterStrip.Children.Add(UiHelpers.QuietButton(_store.ScmOrderOnlyUnshipped ? "待发货 ✓" : "待发货", p, S(11), _store.ScmOrderOnlyUnshipped, () => _store.ToggleScmOrderFilter("unshipped")));
            filterStrip.Children.Add(UiHelpers.QuietButton(_store.ScmOrderOnlyShein ? "希音可调 ✓" : "希音可调", p, S(11), _store.ScmOrderOnlyShein, () => _store.ToggleScmOrderFilter("shein")));
            filterStrip.Children.Add(UiHelpers.QuietButton(_store.ScmOrderOnlySixian ? "泗县可调 ✓" : "泗县可调", p, S(11), _store.ScmOrderOnlySixian, () => _store.ToggleScmOrderFilter("sixian")));
            head.Children.Add(filterStrip);

            if (!string.IsNullOrWhiteSpace(_store.ScmOrdersError))
            {
                head.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 12, 8),
                    Background = UiHelpers.Brush(p.BadBg),
                    Child = new TextBlock { Text = _store.ScmOrdersError, FontSize = S(12), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap }
                });
            }
        }
        else
        {
            var toolsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var searchBox = new TextBox
            {
                PlaceholderText = "输入线上订单号按回车查询...",
                Text = _store.OrderSearchQuery,
                Width = 240,
                FontSize = S(12.5)
            };
            searchBox.TextChanged += (_, _) => _store.OrderSearchQuery = searchBox.Text;
            searchBox.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    _ = _store.RefreshLiveOrdersAsync(searchBox.Text);
                    e.Handled = true;
                }
            };
            toolsRow.Children.Add(searchBox);
            toolsRow.Children.Add(UiHelpers.QuietButton("查询", p, S(12), false, () => _ = _store.RefreshLiveOrdersAsync(searchBox.Text)));

            foreach (var f in new[] { "全部", "有效", "异常" })
            {
                var cap = f;
                toolsRow.Children.Add(UiHelpers.QuietButton(f, p, S(11.5), _store.OrderFilterView == f, () => _store.SetOrderFilterView(cap)));
            }
            head.Children.Add(toolsRow);

            var banner = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Orders), p, S(12), onRetry: () => _ = _store.RefreshLiveOrdersAsync());
            if (banner != null) head.Children.Add(banner);
        }

        _leftHost.Children.Add(head);

        _tableCard.Background = UiHelpers.Brush(p.Card);
        _tableCard.BorderBrush = UiHelpers.Brush(p.Line);
        Grid.SetRow(_tableScroller, 1);
        _leftHost.Children.Add(_tableScroller);

        PopulateTable(p);
    }

    private void PopulateTable(ThemePalette p)
    {
        if (IsScmChainMode)
        {
            PopulateScmOrdersTable(p);
            return;
        }

        _tableRows.Children.Clear();
        _tableRows.Children.Add(BuildHeaderRow(p, [("订单号 / 时间", 1.8, false), ("店铺 / 平台", 1.4, false), ("应付金额", 0.9, true), ("状态", 0.85, false)]));

        var list = GetFilteredOrders();
        if (list.Count == 0)
        {
            var loading = _store.GetModuleBanner(OaModule.Orders)?.State == ModuleAccessState.Loading;
            if (!loading)
            {
                _tableRows.Children.Add(new TextBlock
                {
                    Text = "当前筛选下暂无订单数据。",
                    FontSize = S(13),
                    Foreground = UiHelpers.Brush(p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(16, 28, 16, 28)
                });
            }
            return;
        }

        for (var i = 0; i < list.Count; i++)
        {
            var o = list[i];
            var selected = o.OrderId == _store.SelectedOrderId;
            var oid = o.OrderId;

            var row = MakeRow([1.8, 1.4, 0.9, 0.85]);
            var c0 = new StackPanel { Spacing = 2 };
            c0.Children.Add(new TextBlock { Text = o.OnlineOrderNo, FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            c0.Children.Add(new TextBlock { Text = o.OrderTime, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            row.Children.Add(c0);

            var c1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            c1.Children.Add(PlatformChip(o.Platform, p));
            c1.Children.Add(new TextBlock { Text = o.ShopName, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(c1, 1);
            row.Children.Add(c1);

            var c2 = new TextBlock { Text = ApiValueHelpers.FormatYuan(o.PayableAmount), FontFamily = FontCatalog.MonospaceFont, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(c2, 2);
            row.Children.Add(c2);

            var c3 = UiHelpers.StatusPill(o.IsBrush ? "刷单" : o.Status, p, S(10.5));
            c3.Margin = new Thickness(8, 0, 0, 0);
            c3.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(c3, 3);
            row.Children.Add(c3);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = i < list.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < list.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0)
            };
            btn.Click += (_, _) => _store.SelectOrder(oid);
            _tableRows.Children.Add(btn);
        }
    }

    private void PopulateScmOrdersTable(ThemePalette p)
    {
        _tableRows.Children.Clear();
        _tableRows.Children.Add(BuildHeaderRow(p, [
            ("订单号 / 店铺", 1.75, false),
            ("代表商品 / 拆单", 1.55, false),
            ("风险标签", 0.95, false),
            ("状态 / 下单时间", 1.05, false),
            ("库存 / 调拨 / 在途", 1.25, true)
        ]));

        var list = _store.ScmShopOrders;
        if (list.Count == 0)
        {
            _tableRows.Children.Add(new TextBlock
            {
                Text = _store.ScmOrdersLoading ? "正在加载全链路实时订单..." : "当前筛选条件下暂无全链路订单。",
                FontSize = S(13),
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(16, 28, 16, 28)
            });
            return;
        }

        for (var i = 0; i < list.Count; i++)
        {
            var o = list[i];
            var selected = _store.ScmSelectedOrder != null &&
                string.Equals(_store.ScmSelectedOrder.BizOrderNo, o.BizOrderNo, StringComparison.OrdinalIgnoreCase);

            var row = MakeRow([1.75, 1.55, 0.95, 1.05, 1.25]);

            var c0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            c0.Children.Add(new TextBlock
            {
                Text = o.BizOrderNo,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var shopLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            if (!string.IsNullOrWhiteSpace(o.Platform))
                shopLine.Children.Add(PlatformChip(o.Platform, p));
            var shopName = string.IsNullOrWhiteSpace(o.ShopName) ? _store.ResolveShopName(o.ShopId) : o.ShopName;
            shopLine.Children.Add(new TextBlock
            {
                Text = shopName,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            c0.Children.Add(shopLine);
            row.Children.Add(c0);

            var c1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            c1.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(o.RepProductName) ? (o.SoldSkuIds ?? "(无商品名)") : o.RepProductName,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var amountPart = o.CollectedAmount.HasValue
                ? $" · 实付 {ApiValueHelpers.FormatYuan(o.CollectedAmount.Value)}"
                : (o.PayableAmount.HasValue ? $" · 应付 {ApiValueHelpers.FormatYuan(o.PayableAmount.Value)}" : "");
            var finFlag = o.IsLossOrder == 1 ? " · 亏损单" : (o.HasPenalty == 1 ? " · 有扣罚" : (o.HasMissingCost == 1 ? " · 缺成本" : ""));
            c1.Children.Add(new TextBlock
            {
                Text = $"{o.AtomSkuCount} 款原子 SKU · {o.SoldLineCount} 行{(o.HasBomExploded == 1 ? " · BOM已拆" : "")}{amountPart}{finFlag}",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(o.IsLossOrder == 1 || o.HasPenalty == 1 ? p.Bad : p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(c1, 1);
            row.Children.Add(c1);

            var tagChip = BuildScmTagPill(o.WorstActionTag, p);
            tagChip.HorizontalAlignment = HorizontalAlignment.Left;
            tagChip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tagChip, 2);
            row.Children.Add(tagChip);

            var c3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            c3.Children.Add(new TextBlock
            {
                Text = ScmDecimalHelper.FormatOrderStatus(o.OrderStatus),
                FontSize = S(11.5),
                FontWeight = FontWeights.Medium,
                Foreground = UiHelpers.Brush(o.OrderStatus is "WaitConfirm" or "Delivering" or "Question" ? p.Gold : p.Fg)
            });
            var shortTime = !string.IsNullOrWhiteSpace(o.OrderTime) && o.OrderTime!.Length >= 16 ? o.OrderTime[5..16] : (o.OrderTime ?? "—");
            c3.Children.Add(new TextBlock
            {
                Text = shortTime,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            Grid.SetColumn(c3, 3);
            row.Children.Add(c3);

            var c4 = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var riskParts = new List<string>();
            if (o.HasShortageSku == 1) riskParts.Add($"缺 {o.ShortageSkuCount}/{o.AtomSkuCount} 款");
            if (o.CanTransferFromShein == 1) riskParts.Add("希音可调");
            if (o.CanTransferFromSixian == 1) riskParts.Add("泗县可调");
            if (riskParts.Count == 0) riskParts.Add($"净余 ≥ {o.MinDomesticNetQty:N0}");
            c4.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", riskParts),
                FontSize = S(11.5),
                FontWeight = o.HasShortageSku == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(o.HasShortageSku == 1 ? p.Bad : p.Good),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            var poText = o.OpenPoCount > 0
                ? $"在途 PO {o.OpenPoCount} 单"
                : (!string.IsNullOrWhiteSpace(o.LatestPoTrackingNos) ? $"运单 {o.LatestPoTrackingNos}" : "无在途 PO");
            c4.Children.Add(new TextBlock
            {
                Text = poText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(c4, 4);
            row.Children.Add(c4);

            var cap = o;
            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = i < list.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < list.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0)
            };
            btn.Click += (_, _) => _store.SelectScmOrder(cap);
            _tableRows.Children.Add(btn);
        }
    }

    private Border BuildScmTagPill(string? tag, ThemePalette p)
    {
        var meta = ScmActionTagCatalog.Resolve(tag);
        var (fg, bg) = meta.Tone switch
        {
            ScmTagTone.Danger => (p.Bad, p.BadBg),
            ScmTagTone.Warn => (p.Gold, p.GoldBg),
            ScmTagTone.Good => (p.Good, p.GoodBg),
            ScmTagTone.Accent => (p.Accent, p.AccentSoft),
            _ => (p.Sub, p.Line)
        };
        return new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Background = UiHelpers.Brush(bg),
            Child = new TextBlock { Text = meta.ShortLabel, FontSize = S(10.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(fg) }
        };
    }

    private void BuildInspector(ThemePalette p)
    {
        if (IsScmChainMode)
        {
            BuildScmOrderInspector(p);
            return;
        }

        _inspectorRoot.Children.Clear();
        var list = GetFilteredOrders();
        var o = list.FirstOrDefault(x => x.OrderId == _store.SelectedOrderId) ?? list.FirstOrDefault();
        if (o == null)
        {
            _inspectorRoot.Children.Add(new TextBlock { Text = "选一笔订单", FontSize = S(15), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), Margin = new Thickness(0, 32, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            _inspectorRoot.Children.Add(new TextBlock { Text = "订单详情会直接展示在这里，无需跳页。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center });
            return;
        }

        var top = new Grid();
        top.Children.Add(new TextBlock { Text = o.OnlineOrderNo, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var copyBtn = UiHelpers.GhostButton("复制单号", p, S(11.5), () => CopyText(o.OnlineOrderNo, _store));
        copyBtn.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(copyBtn);
        _inspectorRoot.Children.Add(top);

        _inspectorRoot.Children.Add(new TextBlock { Text = o.ShopName, FontSize = S(16.5), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap });
        _inspectorRoot.Children.Add(UiHelpers.StatusPill(o.IsBrush ? "刷单标记" : o.Status, p, S(11)));

        var kvs = new (string K, string V)[]
        {
            ("平台", o.Platform),
            ("内部单号", string.IsNullOrWhiteSpace(o.OrderId) ? "—" : o.OrderId),
            ("下单时间", o.OrderTime),
            ("应付金额", ApiValueHelpers.FormatYuan(o.PayableAmount)),
            ("实收金额", ApiValueHelpers.FormatYuan(o.CollectedAmount)),
            ("订单有效", o.IsValid ? "有效订单" : "无效 / 已过滤")
        };

        var kvStack = new StackPanel { Spacing = 0, Margin = new Thickness(0, 6, 0, 8) };
        for (var i = 0; i < kvs.Length; i++)
        {
            var row = new Grid { Padding = new Thickness(0, 8, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = kvs[i].K, FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
            var valTb = new TextBlock { Text = kvs[i].V, FontSize = S(12.5), FontWeight = FontWeights.Medium, Foreground = UiHelpers.Brush(p.Fg), IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(valTb, 1);
            row.Children.Add(valTb);
            kvStack.Children.Add(new Border
            {
                BorderBrush = i < kvs.Length - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < kvs.Length - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        _inspectorRoot.Children.Add(kvStack);

        if (!string.IsNullOrWhiteSpace(o.ShopId))
        {
            if (_store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie && !string.IsNullOrWhiteSpace(o.OnlineOrderNo))
            {
                var capShopId = o.ShopId;
                var capBizNo = o.OnlineOrderNo;
                var capShopName = o.ShopName;
                var scmBtn = UiHelpers.QuietButton("供应链全链路穿透（SKU / 库存 / 采购单）", p, S(12), true, () =>
                {
                    if (XamlRoot != null)
                        _ = SupplyChainModals.ShowOrderScmDetailDialogAsync(_store, XamlRoot, capShopId, capBizNo, capShopName);
                });
                scmBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
                _inspectorRoot.Children.Add(scmBtn);
            }

            var actRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actRow.Children.Add(UiHelpers.QuietButton("只看这家店", p, S(12), false, () => _store.OpenShopOrders(o.ShopId)));
            actRow.Children.Add(UiHelpers.QuietButton("看这家店对账", p, S(12), false, () => _store.OpenShopRecon(o.ShopId)));
            _inspectorRoot.Children.Add(actRow);
        }
    }

    private void BuildScmOrderInspector(ThemePalette p)
    {
        _inspectorRoot.Children.Clear();
        var order = _store.ScmSelectedOrder;
        if (order == null)
        {
            _inspectorRoot.Children.Add(new TextBlock
            {
                Text = "点选左侧任意订单",
                FontSize = S(15),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                Margin = new Thickness(0, 36, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            _inspectorRoot.Children.Add(new TextBlock
            {
                Text = "右侧将直接拆出宝贝 BOM、三仓库存、在途采购单与历史进仓单，点击即可继续穿透。",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        var bizNo = order.BizOrderNo;
        var shopName = string.IsNullOrWhiteSpace(order.ShopName) ? _store.ResolveShopName(order.ShopId) : order.ShopName;

        var topRow = new Grid();
        topRow.Children.Add(new TextBlock
        {
            Text = bizNo,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(12),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Sub),
            VerticalAlignment = VerticalAlignment.Center,
            IsTextSelectionEnabled = true,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var copyBtn = UiHelpers.GhostButton("复制单号", p, S(11), () => CopyText(bizNo, _store));
        copyBtn.HorizontalAlignment = HorizontalAlignment.Right;
        topRow.Children.Add(copyBtn);
        _inspectorRoot.Children.Add(topRow);

        var titleBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (!string.IsNullOrWhiteSpace(order.Platform))
            titleBar.Children.Add(PlatformChip(order.Platform, p));
        titleBar.Children.Add(new TextBlock
        {
            Text = shopName,
            FontSize = S(15.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        _inspectorRoot.Children.Add(titleBar);

        var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        badgeRow.Children.Add(BuildScmTagPill(order.WorstActionTag, p));
        badgeRow.Children.Add(UiHelpers.StatusPill(ScmDecimalHelper.FormatOrderStatus(order.OrderStatus), p, S(10.5)));
        if (!string.IsNullOrWhiteSpace(_store.ScmSelectedOrderSource))
        {
            var isLive = string.Equals(_store.ScmSelectedOrderSource, "live", StringComparison.OrdinalIgnoreCase);
            badgeRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Background = UiHelpers.Brush(isLive ? p.GoldBg : p.AccentSoft),
                Child = new TextBlock
                {
                    Text = isLive ? "0 延迟实时视图" : "5 分钟全景快照",
                    FontSize = S(10),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(isLive ? p.Gold : p.Accent)
                }
            });
        }
        _inspectorRoot.Children.Add(badgeRow);

        var summaryCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        var sumSp = new StackPanel { Spacing = 4 };
        var shortTime = !string.IsNullOrWhiteSpace(order.OrderTime) && order.OrderTime!.Length >= 16 ? order.OrderTime[5..16] : (order.OrderTime ?? "—");
        var amtHint = order.CollectedAmount.HasValue
            ? $"  ·  实付 {ApiValueHelpers.FormatYuan(order.CollectedAmount.Value)}"
            : (order.PayableAmount.HasValue ? $"  ·  应付 {ApiValueHelpers.FormatYuan(order.PayableAmount.Value)}" : "");
        sumSp.Children.Add(new TextBlock
        {
            Text = $"下单 {shortTime}  ·  {order.AtomSkuCount} 款原子 SKU / {order.SoldLineCount} 行{amtHint}",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        var extraParts = new List<string> { order.HasShortageSku == 1 ? $"缺货 {order.ShortageSkuCount} 款" : $"库存充足（净余 ≥ {order.MinDomesticNetQty:N0}）" };
        if (order.CanTransferFromShein == 1) extraParts.Add("希音可调拨");
        if (order.CanTransferFromSixian == 1) extraParts.Add("泗县可调拨");
        if (order.OpenPoCount > 0) extraParts.Add($"在途 PO {order.OpenPoCount} 单");
        if (!string.IsNullOrWhiteSpace(order.LatestPoTrackingNos)) extraParts.Add($"运单 {order.LatestPoTrackingNos}");
        sumSp.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", extraParts),
            FontSize = S(11.5),
            FontWeight = FontWeights.Medium,
            Foreground = UiHelpers.Brush(order.HasShortageSku == 1 ? p.Bad : p.Good),
            TextWrapping = TextWrapping.Wrap
        });
        summaryCard.Child = sumSp;
        _inspectorRoot.Children.Add(summaryCard);

        // 跨模块快捷动作栏
        var actRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (!string.IsNullOrWhiteSpace(order.ShopId))
        {
            actRow.Children.Add(UiHelpers.QuietButton("资金时间轴", p, S(11), true, () =>
            {
                if (XamlRoot != null)
                    _ = SupplyChainModals.ShowOrderFinanceDrawerAsync(_store, XamlRoot, order, shopName);
            }));
            actRow.Children.Add(UiHelpers.QuietButton("月度台账", p, S(11), false, () =>
            {
                if (XamlRoot != null)
                    _ = SupplyChainModals.ShowShopLedgerDialogAsync(
                        _store, XamlRoot, order.ShopId, shopName,
                        preferredPeriod: order.PreferredLedgerPeriod,
                        currentOpenPeriod: order.CurrentOpenPeriod,
                        latestClosedPeriod: order.LatestClosedPeriod);
            }));
            actRow.Children.Add(UiHelpers.QuietButton("只看此店", p, S(11), false, () => _store.OpenShopOrders(order.ShopId)));
        }
        actRow.Children.Add(UiHelpers.QuietButton("宽屏穿透", p, S(11), false, () =>
        {
            if (XamlRoot != null)
                _ = SupplyChainModals.ShowOrderScmDetailDialogAsync(_store, XamlRoot, order.ShopId, bizNo, shopName);
        }));
        _inspectorRoot.Children.Add(actRow);

        // v4.1 订单实付、成本、净贡献与支付宝账房扣费卡片（向后兼容：后端返回新列后自动点亮）
        if (order.HasV41FinanceData || order.NetContribution.HasValue)
        {
            _inspectorRoot.Children.Add(BuildV41FinanceCard(order, shopName, p));
        }

        // v4.1 所属店铺台账账期摘要卡片（遵循业务口径 2：当期未出数不拿 0 伪装）
        if (order.HasV41LedgerMeta)
        {
            _inspectorRoot.Children.Add(BuildV41LedgerCard(order, shopName, p));
        }

        _inspectorRoot.Children.Add(new TextBlock
        {
            Text = "订单全链路明细（拆单 SKU · 三仓库存 · 在途采购 · 历史进仓）",
            FontSize = S(11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Muted),
            Margin = new Thickness(0, 6, 0, 2)
        });

        if (_store.ScmOrderDetailLoading && _store.ScmSelectedOrderLines.Count == 0)
        {
            _inspectorRoot.Children.Add(new TextBlock
            {
                Text = "正在穿透订单商品、BOM 原子 SKU 与在途采购单...",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(0, 8, 0, 8)
            });
            return;
        }

        if (!string.IsNullOrWhiteSpace(_store.ScmOrderDetailError))
        {
            _inspectorRoot.Children.Add(new TextBlock
            {
                Text = _store.ScmOrderDetailError,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Bad),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        if (_store.ScmSelectedOrderLines.Count == 0)
        {
            _inspectorRoot.Children.Add(new TextBlock
            {
                Text = "该订单暂无拆单明细。",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            return;
        }

        var canOpenMaterials = _store.HasAppAccess(AppGrantCodes.MaterialLibrary);
        foreach (var line in _store.ScmSelectedOrderLines)
        {
            var card = SupplyChainModals.BuildOrderDetailLineCard(
                line,
                _store,
                p,
                onOpenPo: poId =>
                {
                    if (XamlRoot != null)
                        _ = SupplyChainModals.ShowPurchaseOrderDetailAsync(_store, XamlRoot, poId);
                },
                onOpenIo: ioId =>
                {
                    if (XamlRoot != null)
                        _ = SupplyChainModals.ShowInoutItemsDialogAsync(_store, XamlRoot, sku: null, ioId: ioId);
                },
                onOpenSku: sku => _store.OpenScmWithFilter(query: sku, tab: _store.ScmCompanyScopeForbidden ? "shop" : "skus", autoSelectSku: true));

            var materialSku = !string.IsNullOrWhiteSpace(line.SoldSkuId) ? line.SoldSkuId : line.AtomSkuId;
            if (!canOpenMaterials || string.IsNullOrWhiteSpace(materialSku))
            {
                _inspectorRoot.Children.Add(card);
                continue;
            }

            var capSku = materialSku;
            var materialLabel = string.IsNullOrWhiteSpace(line.SoldSkuId) ? "看素材" : "查成品图";
            var block = new StackPanel { Spacing = 0 };
            block.Children.Add(card);
            var materialBtn = UiHelpers.GhostButton(materialLabel, p, S(11), () => _store.OpenMaterialLibraryForSku(capSku));
            materialBtn.HorizontalAlignment = HorizontalAlignment.Right;
            materialBtn.Margin = new Thickness(0, 1, 2, 2);
            block.Children.Add(materialBtn);
            _inspectorRoot.Children.Add(block);
        }

        if (_store.ScmSelectedOrderHasMore)
        {
            var moreBtn = UiHelpers.QuietButton(
                _store.ScmOrderDetailLoading ? "加载中..." : "加载更多订单明细",
                p, S(11.5), false,
                () => _ = _store.LoadMoreScmOrderDetailAsync());
            moreBtn.IsEnabled = !_store.ScmOrderDetailLoading;
            moreBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            _inspectorRoot.Children.Add(moreBtn);
        }
    }

    private Border BuildV41FinanceCard(ScmShopOrderPanoramaRowDto o, string shopName, ThemePalette p)
    {
        var sp = new StackPanel { Spacing = 6 };
        var head = new Grid();
        head.Children.Add(new TextBlock
        {
            Text = "订单实付 · 成本与资金账单",
            FontSize = S(11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        if (!string.IsNullOrWhiteSpace(o.OrderType) || o.IsSplitGroup == 1 || o.IsMergedMember == 1)
        {
            var typeTag = o.IsSplitGroup == 1
                ? "拆单组"
                : (o.IsMergedMember == 1 ? "合单成员" : ScmDecimalHelper.FormatOrderType(o.OrderType));
            head.Children.Add(new TextBlock
            {
                Text = typeTag + (o.JstOrderCount.HasValue && o.JstOrderCount.Value > 1 ? $" ({o.JstOrderCount}单)" : ""),
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Right
            });
        }
        sp.Children.Add(head);

        // 财务风险徽标行
        var riskPills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        void AddRisk(string label, RgbColor fg, ArgbColor bg)
        {
            riskPills.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Background = UiHelpers.Brush(bg),
                Child = new TextBlock { Text = label, FontSize = S(10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(fg) }
            });
        }
        if (o.IsLossOrder == 1) AddRisk("亏损单", p.Bad, p.BadBg);
        if (o.HasPenalty == 1) AddRisk("有扣罚", p.Bad, p.BadBg);
        if (o.IsOverdueUnsettled == 1) AddRisk("超期未结", p.Gold, p.GoldBg);
        if (o.HasMissingCost == 1) AddRisk("缺成本", p.Gold, p.GoldBg);
        if (o.HasRefundDiff == 1) AddRisk("退款差异", p.Gold, p.GoldBg);
        if (o.InTransit == 1) AddRisk("担保在途", p.AccentFg, p.AccentSoft);
        if (riskPills.Children.Count > 0) sp.Children.Add(riskPills);

        // 金额与净贡献摘要行
        var moneyParts = new List<string>();
        if (o.CollectedAmount.HasValue) moneyParts.Add($"实付 {ApiValueHelpers.FormatYuan(o.CollectedAmount.Value)}");
        if (o.PayableAmount.HasValue && (!o.CollectedAmount.HasValue || o.PayableAmount.Value != 0m))
            moneyParts.Add($"应付 {ApiValueHelpers.FormatYuan(o.PayableAmount.Value)}");
        if (o.FreightAmount.HasValue && o.FreightAmount.Value != 0m) moneyParts.Add($"运费 {ApiValueHelpers.FormatYuan(o.FreightAmount.Value)}");
        if (o.DiscountAmount.HasValue && o.DiscountAmount.Value != 0m) moneyParts.Add($"优惠 {ApiValueHelpers.FormatYuan(o.DiscountAmount.Value)}");
        if (moneyParts.Count > 0)
        {
            sp.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", moneyParts),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11.5),
                FontWeight = FontWeights.Medium,
                Foreground = UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var costParts = new List<string>();
        var hasVerCost = o.CostVerifiedTotal.HasValue && o.CostVerifiedTotal.Value != 0m;
        var hasRefCost = o.CostReferenceTotal.HasValue && o.CostReferenceTotal.Value != 0m;
        if (hasVerCost)
            costParts.Add($"核实成本 {ApiValueHelpers.FormatYuan(o.CostVerifiedTotal!.Value)}");
        if (hasRefCost && (!hasVerCost || o.CostReferenceTotal!.Value != o.CostVerifiedTotal!.Value))
            costParts.Add($"参考成本 {ApiValueHelpers.FormatYuan(o.CostReferenceTotal!.Value)}");
        if (o.ErpRefundConfirmed.HasValue && o.ErpRefundConfirmed.Value != 0m)
            costParts.Add($"ERP退款 {ApiValueHelpers.FormatYuan(o.ErpRefundConfirmed.Value)}");
        if (o.NetContribution.HasValue)
        {
            var marginStr = o.NetMarginRate.HasValue
                ? $"（净利率 {ScmDecimalHelper.FormatMarginRate(o.NetMarginRate, o.NetContribution, o.CollectedAmount ?? o.PayableAmount)}）"
                : "";
            costParts.Add($"净贡献 {ApiValueHelpers.FormatYuan(o.NetContribution.Value)}{marginStr}");
        }
        if (!string.IsNullOrWhiteSpace(o.CostTierSummary) && !string.Equals(o.CostTierSummary, "none", StringComparison.OrdinalIgnoreCase))
            costParts.Add($"口径：{ScmDecimalHelper.FormatCostTier(o.CostTierSummary)}");
        if (costParts.Count > 0)
        {
            sp.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", costParts),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(o.NetContribution.HasValue && o.NetContribution.Value < 0m ? p.Bad : p.Good),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // 数据质量防护提示：若上游明细行合计异常大于实付（如聚水潭组合父子行双计导致 item_pay_total ≈ 2×实付），显著提示核查
        if (o.ItemPayTotal.HasValue && o.CollectedAmount.HasValue && o.CollectedAmount.Value > 0m &&
            o.ItemPayTotal.Value > o.CollectedAmount.Value * 1.5m + 1m)
        {
            sp.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Background = UiHelpers.Brush(p.GoldBg),
                Child = new TextBlock
                {
                    Text = $"口径提示：上游明细行合计 {ApiValueHelpers.FormatYuan(o.ItemPayTotal.Value)} 高于订单实付 {ApiValueHelpers.FormatYuan(o.CollectedAmount.Value)}（疑似组合父子行双计，请复核成本与净利率）",
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Gold),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // 严格遵循业务口径 1：仅 alipay_enabled == 1 展示支付宝逐笔扣费，非支付宝直连渠道明确说明不误报
        if (o.AlipayEnabled == 1)
        {
            var aliParts = new List<string>();
            if (o.AlipayReceiptAmount.HasValue) aliParts.Add($"到账 {ApiValueHelpers.FormatYuan(o.AlipayReceiptAmount.Value)}");
            if (o.AlipayFeeTotal.HasValue) aliParts.Add($"扣费合计 {ApiValueHelpers.FormatYuan(o.AlipayFeeTotal.Value)}");
            if (o.AlipayRefundNet.HasValue && o.AlipayRefundNet.Value != 0m) aliParts.Add($"退款净额 {ApiValueHelpers.FormatYuan(o.AlipayRefundNet.Value)}");
            if (o.AlipaySmallPayAmount.HasValue && o.AlipaySmallPayAmount.Value != 0m) aliParts.Add($"小额打款 {ApiValueHelpers.FormatYuan(o.AlipaySmallPayAmount.Value)}");
            if (o.AlipayPenaltyAmount.HasValue && o.AlipayPenaltyAmount.Value != 0m) aliParts.Add($"扣罚 {ApiValueHelpers.FormatYuan(o.AlipayPenaltyAmount.Value)}");
            if (aliParts.Count > 0)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = "支付宝账房：" + string.Join(" · ", aliParts),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var feeBreakdown = new List<string>();
            if (o.AlipayFeeCommission.HasValue && o.AlipayFeeCommission.Value != 0m) feeBreakdown.Add($"佣金 {ApiValueHelpers.FormatYuan(o.AlipayFeeCommission.Value)}");
            if (o.AlipayFeeService.HasValue && o.AlipayFeeService.Value != 0m) feeBreakdown.Add($"服务费 {ApiValueHelpers.FormatYuan(o.AlipayFeeService.Value)}");
            if (o.AlipayFeeMarketing.HasValue && o.AlipayFeeMarketing.Value != 0m) feeBreakdown.Add($"营销 {ApiValueHelpers.FormatYuan(o.AlipayFeeMarketing.Value)}");
            if (o.AlipayFeeLogistics.HasValue && o.AlipayFeeLogistics.Value != 0m) feeBreakdown.Add($"物流 {ApiValueHelpers.FormatYuan(o.AlipayFeeLogistics.Value)}");
            if (feeBreakdown.Count > 0)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = "扣费构成：" + string.Join(" · ", feeBreakdown),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }
        else if (o.AlipayEnabled == 0)
        {
            sp.Children.Add(new TextBlock
            {
                Text = "非支付宝直连渠道（实付全覆盖，无支付宝账房逐笔扣费流水）",
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // 一键直达 4.2B 资金穿透抽屉（时间轴 + 支付宝逐笔流水 + 店铺资金快照）
        if (!string.IsNullOrWhiteSpace(o.ShopId) && !string.IsNullOrWhiteSpace(o.BizOrderNo))
        {
            var capOrder = o;
            var btnLabel = o.AlipayEnabled == 1 ? "查看资金时间轴 · 支付宝流水 · 店铺资金快照" : "查看资金时间轴 · 店铺资金快照";
            sp.Children.Add(UiHelpers.QuietButton(btnLabel, p, S(10.5), false, () =>
            {
                if (XamlRoot != null)
                    _ = SupplyChainModals.ShowOrderFinanceDrawerAsync(_store, XamlRoot, capOrder, shopName);
            }));
        }

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = o.IsLossOrder == 1 || o.HasPenalty == 1 ? UiHelpers.Brush(p.Bad, 110) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = sp
        };
    }

    private Border BuildV41LedgerCard(ScmShopOrderPanoramaRowDto o, string shopName, ThemePalette p)
    {
        var sp = new StackPanel { Spacing = 6 };
        var head = new Grid();
        var periodTitle = string.IsNullOrWhiteSpace(o.OrderLedgerPeriod) ? "店铺台账账期" : $"店铺台账 · {o.OrderLedgerPeriod}";
        head.Children.Add(new TextBlock
        {
            Text = periodTitle,
            FontSize = S(11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        head.Children.Add(new TextBlock
        {
            Text = ScmDecimalHelper.FormatPeriodState(o.OrderPeriodState),
            FontSize = S(10.5),
            Foreground = UiHelpers.Brush(string.Equals(o.OrderPeriodState, "closed", StringComparison.OrdinalIgnoreCase) ? p.Good : p.AccentFg),
            HorizontalAlignment = HorizontalAlignment.Right
        });
        sp.Children.Add(head);

        var billFlags = new List<string>();
        if (o.HasFreightBill == 1) billFlags.Add("快递账单✓");
        if (o.HasAdDetail == 1) billFlags.Add("推广明细✓");
        if (o.HasBrushingBill == 1) billFlags.Add("刷单账单✓");
        if (o.HasDropshipBill == 1) billFlags.Add("代发账单✓");
        if (billFlags.Count > 0)
        {
            sp.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", billFlags),
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // 严格遵循业务口径 2：当期未导完站外账单时 ledger_period_* 保持 NULL（不拿 0 伪装）
        if (o.IsCurrentLedgerPeriodEmpty)
        {
            var hintPeriod = o.PreferredLedgerPeriod;
            sp.Children.Add(new TextBlock
            {
                Text = "当月站外账单尚未导完，暂不出数（不以 0 伪装）。" +
                       (!string.IsNullOrWhiteSpace(hintPeriod) ? $"可查看最近已出数账期 {hintPeriod}。" : ""),
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            var items = new List<string>();
            if (o.LedgerPeriodRevenue.HasValue) items.Add($"收入 {ApiValueHelpers.FormatYuan(o.LedgerPeriodRevenue.Value)}");
            if (o.LedgerPeriodRefund.HasValue) items.Add($"退款 {ApiValueHelpers.FormatYuan(o.LedgerPeriodRefund.Value)}");
            if (o.LedgerPeriodPlatformFee.HasValue) items.Add($"平台扣费 {ApiValueHelpers.FormatYuan(o.LedgerPeriodPlatformFee.Value)}");
            if (o.LedgerPeriodGoodsCost.HasValue) items.Add($"货品成本 {ApiValueHelpers.FormatYuan(o.LedgerPeriodGoodsCost.Value)}");
            if (o.LedgerPeriodFreight.HasValue) items.Add($"快递 {ApiValueHelpers.FormatYuan(o.LedgerPeriodFreight.Value)}");
            if (o.LedgerPeriodAdFee.HasValue) items.Add($"推广 {ApiValueHelpers.FormatYuan(o.LedgerPeriodAdFee.Value)}");
            if (o.LedgerPeriodNetProfit.HasValue) items.Add($"净利润 {ApiValueHelpers.FormatYuan(o.LedgerPeriodNetProfit.Value)}");
            sp.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", items),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(o.LedgerPeriodNetProfit.HasValue && o.LedgerPeriodNetProfit.Value < 0m ? p.Bad : p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(o.ShopId) && !string.IsNullOrWhiteSpace(o.PreferredLedgerPeriod))
        {
            var capShop = o.ShopId;
            var capPref = o.PreferredLedgerPeriod;
            sp.Children.Add(UiHelpers.QuietButton($"打开 {capPref} 完整月度台账利润表", p, S(10.5), false, () =>
            {
                if (XamlRoot != null)
                    _ = SupplyChainModals.ShowShopLedgerDialogAsync(
                        _store, XamlRoot, capShop, shopName,
                        preferredPeriod: capPref,
                        currentOpenPeriod: o.CurrentOpenPeriod,
                        latestClosedPeriod: o.LatestClosedPeriod);
            }));
        }

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = sp
        };
    }

    internal static Border PlatformChip(string plat, ThemePalette p) => new()
    {
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(5, 1, 5, 1),
        BorderBrush = UiHelpers.Brush(p.LineStrong),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = plat, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Sub) }
    };

    internal static Grid MakeRow(double[] weights)
    {
        var g = new Grid { ColumnSpacing = 18, Padding = new Thickness(14, 10, 14, 10) };
        foreach (var w in weights) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        return g;
    }

    internal static Border BuildHeaderRow(ThemePalette p, (string Title, double Weight, bool Right)[] cols)
    {
        var g = MakeRow(cols.Select(c => c.Weight).ToArray());
        for (var i = 0; i < cols.Length; i++)
        {
            var afterRight = i > 0 && cols[i - 1].Right && !cols[i].Right;
            var tb = new TextBlock
            {
                Text = cols[i].Title,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = cols[i].Right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = afterRight ? new Thickness(8, 0, 0, 0) : new Thickness(0)
            };
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
        }
        return new Border
        {
            Background = UiHelpers.Brush(12, 128, 128, 128),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = g
        };
    }

    internal static void CopyText(string text, WorkspaceStore store)
    {
        try
        {
            var dp = new DataPackage();
            dp.SetText(text);
            Clipboard.SetContent(dp);
            store.ShowToast($"已复制 {text}", "checkmark");
        }
        catch { }
    }
}

/// <summary>店铺对账与盈亏：按自然月汇总台账，右侧拆解科目，并支持导出与跨模块下钻。</summary>
public sealed class ReconLookupView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly Grid _leftHost = new();
    private readonly ScrollViewer _inspectorScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _inspectorRoot = new() { Spacing = 10, Padding = new Thickness(20, 20, 20, 24) };
    private readonly StackPanel _tableRows = new() { Spacing = 0 };
    private readonly StackPanel _kpiHost = new();
    private readonly Border _tableCard;
    private readonly ScrollViewer _tableScroller;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public ReconLookupView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();

        _tableCard = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Child = _tableRows
        };
        _tableScroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(24, 0, 24, 24),
            Content = _tableCard
        };

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });

        Grid.SetColumn(_leftHost, 0);
        Grid.SetColumn(_inspectorScroller, 1);
        _inspectorScroller.Content = _inspectorRoot;

        Children.Add(_leftHost);
        Children.Add(_inspectorScroller);

        _store.ReconSelectionChanged += OnSelectionChanged;
        Unloaded += (_, _) => _store.ReconSelectionChanged -= OnSelectionChanged;

        Rebuild();
    }

    private void OnSelectionChanged() => UiDispatch.Run(_dq, "ReconLookupView.Selection", () =>
    {
        var p = _store.Settings.CurrentPalette;
        PopulateTable(p);
        BuildInspector(p);
    });

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        _inspectorScroller.Background = UiHelpers.Brush(p.Feed);
        _inspectorScroller.BorderBrush = UiHelpers.Brush(p.Line);
        _inspectorScroller.BorderThickness = new Thickness(1, 0, 0, 0);

        _leftHost.Children.Clear();
        _leftHost.RowDefinitions.Clear();
        _leftHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _leftHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _leftHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new StackPanel { Spacing = 8, Padding = new Thickness(24, 20, 24, 12) };
        var titleRow = new Grid { ColumnSpacing = 12 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = "店铺对账与盈亏",
            FontSize = S(22),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var monthPicker = UiHelpers.CreateMonthPicker(
            _store.ReconBusinessMonth,
            p,
            S(12),
            showStepArrows: true,
            onChanged: ym => _store.SetReconBusinessMonth(ym));
        tools.Children.Add(monthPicker.Element);
        tools.Children.Add(UiHelpers.QuietButton("导出本月对账 (.xlsx)", p, S(12), false, ExportReconWorkbook));
        tools.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () => _ = _store.RefreshLiveReconAsync(force: true)));
        Grid.SetColumn(tools, 1);
        titleRow.Children.Add(tools);
        head.Children.Add(titleRow);
        head.Children.Add(new TextBlock
        {
            Text = $"按店铺、按自然月核对销售额、货品与履约成本及账期盈亏。当前范围：{_store.ScopeDisplayName}",
            FontSize = S(13),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        var banner = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Recon), p, S(12), onRetry: () => _ = _store.RefreshLiveReconAsync());
        if (banner != null) head.Children.Add(banner);
        _leftHost.Children.Add(head);

        _kpiHost.Children.Clear();
        Grid.SetRow(_kpiHost, 1);
        _leftHost.Children.Add(_kpiHost);

        _tableCard.Background = UiHelpers.Brush(p.Card);
        _tableCard.BorderBrush = UiHelpers.Brush(p.Line);
        Grid.SetRow(_tableScroller, 2);
        _leftHost.Children.Add(_tableScroller);

        PopulateTable(p);
        BuildInspector(p);
    }

    private void PopulateTable(ThemePalette p)
    {
        RefreshMonthlySummary(p);
        _tableRows.Children.Clear();
        _tableRows.Children.Add(OrdersLookupView.BuildHeaderRow(p, [("店铺", 1.9, false), ("到账销售收入", 1.1, true), ("平台 / 履约 / 营销", 1.15, true), ("商品成本 / 利润", 1.05, true), ("状态", 0.75, false)]));

        if (_store.LedgerShops.Count == 0)
        {
            var loading = _store.GetModuleBanner(OaModule.Recon)?.State == ModuleAccessState.Loading;
            if (!loading)
            {
                _tableRows.Children.Add(new TextBlock
                {
                    Text = "暂无对账台账记录。",
                    FontSize = S(13),
                    Foreground = UiHelpers.Brush(p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(16, 28, 16, 28)
                });
            }
            return;
        }

        for (var i = 0; i < _store.LedgerShops.Count; i++)
        {
            var r = _store.LedgerShops[i];
            var selected = r.ShopId == _store.SelectedReconShopId;
            var sid = r.ShopId;

            var row = OrdersLookupView.MakeRow([1.9, 1.1, 1.15, 1.05, 0.75]);
            var c0 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            c0.Children.Add(OrdersLookupView.PlatformChip(r.Platform, p));
            c0.Children.Add(new TextBlock { Text = r.ShopName, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(c0);

            var revText = r.Revenue.HasValue ? ApiValueHelpers.FormatYuan(r.Revenue.Value) : "未出数";
            var c1 = new TextBlock
            {
                Text = revText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = r.Revenue.HasValue ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(r.Revenue.HasValue ? p.Fg : p.Muted),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(c1, 1);
            row.Children.Add(c1);

            decimal? opExpenses = (r.PlatformFee.HasValue || r.FulfillmentAndPromo.HasValue)
                ? (r.PlatformFee ?? 0m) + (r.FulfillmentAndPromo ?? 0m)
                : null;
            var expText = opExpenses.HasValue ? ApiValueHelpers.FormatYuan(opExpenses.Value) : "未出数";
            var c2 = new TextBlock
            {
                Text = expText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(opExpenses.HasValue ? p.Sub : p.Muted),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(c2, 2);
            row.Children.Add(c2);

            string costOrProfitText;
            RgbColor costOrProfitFg;
            if (!_store.CanViewCostData)
            {
                costOrProfitText = "已隐藏";
                costOrProfitFg = p.Muted;
            }
            else if (r.NetProfit.HasValue)
            {
                costOrProfitText = $"利 {ApiValueHelpers.FormatYuan(r.NetProfit.Value)}";
                costOrProfitFg = r.NetProfit.Value < 0 ? p.Bad : p.Good;
            }
            else if (r.GoodsCost.HasValue)
            {
                costOrProfitText = ApiValueHelpers.FormatYuan(r.GoodsCost.Value);
                costOrProfitFg = p.Sub;
            }
            else
            {
                costOrProfitText = "未出数";
                costOrProfitFg = p.Muted;
            }
            var c3 = new TextBlock
            {
                Text = costOrProfitText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(costOrProfitFg),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(c3, 3);
            row.Children.Add(c3);

            var stateLabel = FormatLedgerState(r.State);
            var c4 = UiHelpers.StatusPill(stateLabel, p, S(10.5));
            c4.Margin = new Thickness(8, 0, 0, 0);
            c4.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(c4, 4);
            row.Children.Add(c4);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = i < _store.LedgerShops.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.LedgerShops.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0)
            };
            btn.Click += (_, _) => _store.SelectReconShop(sid);
            _tableRows.Children.Add(btn);
        }
    }

    private void BuildInspector(ThemePalette p)
    {
        _inspectorRoot.Children.Clear();
        var r = _store.LedgerShops.FirstOrDefault(x => x.ShopId == _store.SelectedReconShopId) ?? _store.LedgerShops.FirstOrDefault();
        if (r == null)
        {
            _inspectorRoot.Children.Add(new TextBlock { Text = "选一家店铺", FontSize = S(15), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), Margin = new Thickness(0, 32, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            _inspectorRoot.Children.Add(new TextBlock { Text = "该店铺的账期科目拆解将展示在这里。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center });
            return;
        }

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        top.Children.Add(OrdersLookupView.PlatformChip(r.Platform, p));
        top.Children.Add(new TextBlock { Text = r.Period, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(UiHelpers.StatusPill(FormatLedgerState(r.State), p, S(10)));
        _inspectorRoot.Children.Add(top);

        _inspectorRoot.Children.Add(new TextBlock { Text = r.ShopName, FontSize = S(17), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap });
        _inspectorRoot.Children.Add(new TextBlock { Text = "账期科目拆解（粗体为大类汇总，缩进为明细子项）", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 4, 0, 4) });

        var scaleLines = r.Lines.Where(l => !l.IsRatio && l.Value.HasValue && (_store.CanViewCostData || !IsSensitiveLedgerLine(l)));
        var maxAbs = scaleLines.Select(l => Math.Abs(l.Value!.Value)).DefaultIfEmpty(1m).Max();
        if (maxAbs <= 0) maxAbs = 1m;

        foreach (var line in r.Lines)
        {
            var masked = !_store.CanViewCostData && IsSensitiveLedgerLine(line);
            var row = new Grid
            {
                ColumnSpacing = 8,
                Padding = new Thickness(line.IsGroup ? 6 : 16, line.IsGroup ? 6 : 4, 6, line.IsGroup ? 6 : 4)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = line.LineName,
                FontSize = S(line.IsGroup ? 12 : 11.5),
                FontWeight = line.IsGroup ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(line.IsGroup ? p.Fg : p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var track = new Grid { Height = line.IsGroup ? 7 : 5, CornerRadius = new CornerRadius(3), Background = UiHelpers.Brush(22, 128, 128, 128), VerticalAlignment = VerticalAlignment.Center };
            if (!masked && !line.IsRatio && line.Value is decimal val && val != 0)
            {
                var ratio = Math.Clamp((double)(Math.Abs(val) / maxAbs), 0.04, 1.0);
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
                track.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(3),
                    Background = val < 0 ? UiHelpers.Brush(p.Sub) : UiHelpers.Brush(p.Good),
                    Opacity = line.IsGroup ? (val < 0 ? 0.65 : 0.92) : (val < 0 ? 0.42 : 0.72)
                });
            }
            Grid.SetColumn(track, 1);
            row.Children.Add(track);

            string amtText;
            RgbColor amtColor;
            if (masked)
            {
                amtText = "已隐藏";
                amtColor = p.Muted;
            }
            else if (!line.Value.HasValue)
            {
                amtText = "未出数";
                amtColor = p.Muted;
            }
            else if (line.IsRatio)
            {
                var pct = Math.Abs(line.Value.Value) <= 1m ? line.Value.Value * 100m : line.Value.Value;
                amtText = $"{pct:F1}%";
                amtColor = line.Value.Value < 0 ? p.Bad : p.Fg;
            }
            else
            {
                amtText = ApiValueHelpers.FormatYuan(line.Value.Value);
                amtColor = line.IsGroup ? p.Fg : p.Sub;
            }

            var amt = new TextBlock
            {
                Text = amtText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(line.IsGroup ? 12 : 11.5),
                FontWeight = line.IsGroup && line.Value.HasValue && !masked ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(amtColor),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(amt, 2);
            row.Children.Add(amt);

            if (line.IsGroup)
            {
                _inspectorRoot.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = UiHelpers.Brush(14, 128, 128, 128),
                    Margin = new Thickness(0, 3, 0, 1),
                    Child = row
                });
            }
            else
            {
                _inspectorRoot.Children.Add(row);
            }
        }

        if (!string.IsNullOrWhiteSpace(r.ShopId))
        {
            var act = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
            var shopId = r.ShopId;
            act.Children.Add(UiHelpers.QuietButton("查看该店订单", p, S(12), false, () => _store.OpenShopOrders(shopId)));
            if (_store.HasAppAccess(AppGrantCodes.ScmInventory))
            {
                act.Children.Add(UiHelpers.QuietButton("查看供应链与缺成本", p, S(12), false, () =>
                {
                    if (!string.Equals(_store.SelectedShopId, shopId, StringComparison.Ordinal))
                        _store.SetShopScope(shopId);
                    _store.SetScmActiveTab("costs");
                    _store.OpenModule(OaModule.Goods);
                }));
            }
            _inspectorRoot.Children.Add(act);
        }
    }

    private void RefreshMonthlySummary(ThemePalette p)
    {
        _kpiHost.Children.Clear();
        if (_store.LedgerShops.Count == 0)
        {
            _kpiHost.Visibility = Visibility.Collapsed;
            return;
        }

        _kpiHost.Visibility = Visibility.Visible;
        _kpiHost.Padding = new Thickness(24, 0, 24, 12);

        // 严格仅汇总顶层大类科目（g_revenue / g_platform / g_fulfillment+g_promotion / g_goods），杜绝父子科目重复叠加
        var shops = _store.LedgerShops;
        var revCount = shops.Count(s => s.Revenue.HasValue);
        var totalRev = shops.Where(s => s.Revenue.HasValue).Sum(s => s.Revenue!.Value);

        var platCount = shops.Count(s => s.PlatformFee.HasValue);
        var totalPlat = shops.Where(s => s.PlatformFee.HasValue).Sum(s => s.PlatformFee!.Value);

        var fpCount = shops.Count(s => s.FulfillmentAndPromo.HasValue);
        var totalFp = shops.Where(s => s.FulfillmentAndPromo.HasValue).Sum(s => s.FulfillmentAndPromo!.Value);

        var goodsCount = shops.Count(s => s.GoodsCost.HasValue);
        var totalGoods = shops.Where(s => s.GoodsCost.HasValue).Sum(s => s.GoodsCost!.Value);
        var closedCount = shops.Count(s => string.Equals(s.State, "closed", StringComparison.OrdinalIgnoreCase));

        var revText = revCount > 0 ? ApiValueHelpers.FormatYuan(totalRev) : "未出数";
        var platText = platCount > 0 ? ApiValueHelpers.FormatYuan(totalPlat) : "未出数";
        var fpText = fpCount > 0 ? ApiValueHelpers.FormatYuan(totalFp) : "未出数";
        var goodsText = !_store.CanViewCostData
            ? "按权限隐藏"
            : (goodsCount > 0 ? ApiValueHelpers.FormatYuan(totalGoods) : "未出数");

        var strip = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < 4; i++)
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        (string Label, string Value, string Sub, bool Muted)[] cards =
        [
            ($"到账销售收入（{revCount}/{shops.Count} 店已出数）", revText, $"{_store.ReconBusinessMonth} · {closedCount} 店已结账", revCount == 0),
            ($"平台费用（{platCount} 店）", platText, "服务费 / 营销 / 赔付 / 跨境", platCount == 0),
            ($"履约与营销投入（{fpCount} 店）", fpText, "发货运费 / 推广 / 售后 / 佣金", fpCount == 0),
            ($"商品成本（{goodsCount}/{shops.Count} 店）", goodsText, goodsCount == 0 && _store.CanViewCostData ? "待导入月度成本账单" : "产品 / 代发 / 补发成本", !_store.CanViewCostData || goodsCount == 0)
        ];
        for (var i = 0; i < cards.Length; i++)
        {
            var card = BuildSummaryCard(cards[i].Label, cards[i].Value, cards[i].Sub, cards[i].Muted, p);
            Grid.SetColumn(card, i);
            strip.Children.Add(card);
        }
        _kpiHost.Children.Add(strip);
    }

    private Border BuildSummaryCard(string label, string value, string sub, bool muted, ThemePalette p)
    {
        var box = new StackPanel { Spacing = 2 };
        box.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = S(11),
            Foreground = UiHelpers.Brush(p.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        box.Children.Add(new TextBlock
        {
            Text = value,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(15),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(muted ? p.Muted : p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        box.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = S(10.5),
            Foreground = UiHelpers.Brush(p.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 8, 11, 8),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = box
        };
    }

    private void ExportReconWorkbook()
    {
        try
        {
            var shops = _store.LedgerShops;
            if (shops.Count == 0)
            {
                _store.ShowToast("当前月份没有可导出的店铺对账", "info");
                return;
            }

            var canCost = _store.CanViewCostData;
            string FmtOpt(decimal? v) => v.HasValue ? v.Value.ToString("0.00") : "未出数";
            var summary = new SheetSpec(
                "店铺汇总",
                ["店铺", "平台", "账期", "状态", "到账销售收入", "平台费用", "履约与营销投入", "商品成本", "账期利润"],
                shops.Select(r => (IReadOnlyList<string>)
                [
                    r.ShopName,
                    r.Platform,
                    r.Period,
                    FormatLedgerState(r.State),
                    FmtOpt(r.Revenue),
                    FmtOpt(r.PlatformFee),
                    FmtOpt(r.FulfillmentAndPromo),
                    canCost ? FmtOpt(r.GoodsCost) : "无权查看",
                    canCost ? FmtOpt(r.NetProfit) : "无权查看"
                ]).ToList());

            var detailRows = new List<IReadOnlyList<string>>();
            foreach (var shop in shops)
            {
                foreach (var line in shop.Lines)
                {
                    var hidden = !canCost && IsSensitiveLedgerLine(line);
                    var valStr = hidden
                        ? "无权查看"
                        : (!line.Value.HasValue
                            ? "未出数"
                            : (line.IsRatio
                                ? $"{(Math.Abs(line.Value.Value) <= 1m ? line.Value.Value * 100m : line.Value.Value):0.0}%"
                                : line.Value.Value.ToString("0.00")));
                    detailRows.Add((IReadOnlyList<string>)
                    [
                        shop.ShopName,
                        shop.Platform,
                        shop.Period,
                        line.IsGroup ? "大类汇总" : "明细子项",
                        line.LineName,
                        valStr
                    ]);
                }
            }
            var detail = new SheetSpec("科目明细", ["店铺", "平台", "账期", "层级", "科目", "数值"], detailRows);
            var bytes = SpreadsheetExportHelper.BuildXlsx([summary, detail]);

            var fileName = $"店铺对账_{_store.ReconBusinessMonth}_{DateTime.Now:HHmmss}.xlsx";
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, WorkspaceStore.SanitizeLocalFileName(fileName));
            File.WriteAllBytes(path, bytes);
            _store.ShowToast($"已导出本月对账：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex)
        {
            _store.ShowToast($"导出对账失败：{ex.Message}", "warn");
        }
    }

    private static string FormatLedgerState(string? state) => (state ?? "").Trim().ToLowerInvariant() switch
    {
        "open" => "核算中",
        "closed" or "settled" => "已结账",
        "pending" => "待出数",
        "draft" => "草稿",
        _ => string.IsNullOrWhiteSpace(state) ? "—" : state!
    };

    private static bool IsSensitiveLedgerLine(OaLedgerLine line)
        => line.LineId is "g_goods" or "n_goods" or "n_dropship" or "n_reshipment" or "gross_profit" or "net_profit" or "net_margin"
           || (!string.IsNullOrEmpty(line.LineName)
               && (line.LineName.Contains("成本", StringComparison.Ordinal)
                   || line.LineName.Contains("毛利", StringComparison.Ordinal)
                   || line.LineName.Contains("利润", StringComparison.Ordinal)));
}
