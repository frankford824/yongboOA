using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 业务办理与数据看板视图集合：商品库存、人事花名册、计件结算、经营看板（含真实店铺排行与趋势图）、通知中心。
/// </summary>
public static class OperationsViews
{
    public static ScrollViewer BuildGoodsView(WorkspaceStore store)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var root = PageContainer();
        var headGrid = new Grid { ColumnSpacing = 12 };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.Children.Add(HeroHeader("商品库存与成本", $"当前范围：{store.ScopeDisplayName}。快速排查缺成本商品与动销表现。", p, S));

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var f in new[] { "全部", "缺成本" })
        {
            var cap = f;
            pills.Children.Add(UiHelpers.QuietButton(f, p, S(12), store.GoodsFilter == f, () => store.SetGoodsFilter(cap)));
        }
        Grid.SetColumn(pills, 1);
        headGrid.Children.Add(pills);
        root.Children.Add(headGrid);
        AddBannerIfPresent(root, store, OaModule.Goods, p, S, () => _ = store.RefreshLiveGoodsAsync());

        var rows = store.GoodsFilter == "缺成本"
            ? store.Products.Where(x => x.MissingCostLines > 0).ToList()
            : store.Products.ToList();

        var table = new StackPanel();
        table.Children.Add(TableHeader(
            [("商品 / 编码", 2.2, false), ("店铺", 1.1, false), ("销量", 0.7, true), ("销售额", 1.0, true), ("核实成本", 1.0, true), ("状态", 0.9, false)],
            p, S));

        var isLoading = store.GetModuleBanner(OaModule.Goods)?.State == ModuleAccessState.Loading;
        if (rows.Count == 0)
        {
            if (!isLoading)
                table.Children.Add(EmptyTableHint(store.GoodsFilter == "缺成本" ? "没有缺成本的商品。" : "当前暂无商品数据。", p, S));
        }
        else
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var missingCost = r.MissingCostLines > 0;
                var row = MakeRowGrid([2.2, 1.1, 0.7, 1.0, 1.0, 0.9]);

                var titleCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                titleCol.Children.Add(new TextBlock { Text = r.ProductName, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                titleCol.Children.Add(new TextBlock { Text = r.Sku, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                row.Children.Add(titleCol);

                var shopTb = CellText(r.ShopName, p.Sub, S(12.5));
                Grid.SetColumn(shopTb, 1);
                row.Children.Add(shopTb);

                var qty = CellText(r.Quantity.ToString(), p.Fg, S(12.5), mono: true, right: true);
                Grid.SetColumn(qty, 2);
                row.Children.Add(qty);

                var amt = CellText(ApiValueHelpers.FormatYuan(r.ItemPayTotal), p.Fg, S(12.5), mono: true, right: true);
                Grid.SetColumn(amt, 3);
                row.Children.Add(amt);

                var cost = CellText(missingCost ? $"缺 {r.MissingCostLines} 行" : ApiValueHelpers.FormatYuan(r.CostVerifiedTotal), missingCost ? p.Bad : p.Fg, S(12.5), mono: true, right: true);
                Grid.SetColumn(cost, 4);
                row.Children.Add(cost);

                var pillWrap = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Child = UiHelpers.StatusPill(missingCost ? "缺成本" : "已核实", p, S(10.5)) };
                Grid.SetColumn(pillWrap, 5);
                row.Children.Add(pillWrap);

                table.Children.Add(WrapRow(row, i < rows.Count - 1, p));
            }
        }

        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        return WrapScroll(root);
    }

    public static ScrollViewer BuildSettleView(WorkspaceStore store)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var root = PageContainer();
        var headGrid = new Grid { ColumnSpacing = 12 };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.Children.Add(HeroHeader("计件与结算", "按分类清晰展示结算批次、个人月度结算与待审 SKU 成本。", p, S));

        var segBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var seg in new[] { "结算批次", "个人月度", "待审 SKU 成本" })
        {
            var cap = seg;
            segBar.Children.Add(UiHelpers.QuietButton(seg, p, S(12), store.SettleSegment == seg, () => store.SetSettleSegment(cap)));
        }
        Grid.SetColumn(segBar, 1);
        headGrid.Children.Add(segBar);
        root.Children.Add(headGrid);
        AddBannerIfPresent(root, store, OaModule.Settle, p, S, () => _ = store.RefreshLiveSettlementAsync());

        if (store.SettlementMetrics.Length > 0)
            root.Children.Add(BuildMetricsRow(store.SettlementMetrics, p, S));

        var table = new StackPanel();
        var isLoading = store.GetModuleBanner(OaModule.Settle)?.State == ModuleAccessState.Loading;

        if (store.SettleSegment == "个人月度")
        {
            table.Children.Add(TableHeader(
                [("结算月份", 1.1, false), ("计件数", 0.8, true), ("应发金额", 1.1, true), ("补贴 / 扣款", 1.1, true), ("实发净额", 1.2, true), ("状态", 0.9, false)],
                p, S));
            if (store.SettlementMonths.Count == 0)
            {
                if (!isLoading) table.Children.Add(EmptyTableHint("暂无个人月度结算记录。", p, S));
            }
            else
            {
                for (var i = 0; i < store.SettlementMonths.Count; i++)
                {
                    var r = store.SettlementMonths[i];
                    var row = MakeRowGrid([1.1, 0.8, 1.1, 1.1, 1.2, 0.9]);
                    row.Children.Add(CellText(r.BusinessMonth, p.Fg, S(13), bold: true, mono: true));
                    var cnt = CellText($"{r.ItemCount} 件", p.Fg, S(12.5), mono: true, right: true); Grid.SetColumn(cnt, 1); row.Children.Add(cnt);
                    var gross = CellText(ApiValueHelpers.FormatYuan(r.GrossAmount), p.Sub, S(12.5), mono: true, right: true); Grid.SetColumn(gross, 2); row.Children.Add(gross);
                    var adj = CellText(r.AdjustmentAmount == 0 ? "—" : ApiValueHelpers.FormatYuan(r.AdjustmentAmount), p.Sub, S(12.5), mono: true, right: true); Grid.SetColumn(adj, 3); row.Children.Add(adj);
                    var net = CellText(ApiValueHelpers.FormatYuan(r.NetAmount), p.Fg, S(13), mono: true, bold: true, right: true); Grid.SetColumn(net, 4); row.Children.Add(net);
                    var pillWrap = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Child = UiHelpers.StatusPill(r.Status, p, S(10.5)) };
                    Grid.SetColumn(pillWrap, 5); row.Children.Add(pillWrap);
                    table.Children.Add(WrapRow(row, i < store.SettlementMonths.Count - 1, p));
                }
            }
        }
        else if (store.SettleSegment == "待审 SKU 成本")
        {
            table.Children.Add(TableHeader(
                [("商品名称 / SKU", 2.2, false), ("款式分类", 0.9, false), ("核算成本", 1.0, true), ("ERP 成本", 1.0, true), ("状态", 0.9, false)],
                p, S));
            if (store.SkuCostReviews.Count == 0)
            {
                if (!isLoading) table.Children.Add(EmptyTableHint("当前没有待审 SKU 成本记录。", p, S));
            }
            else
            {
                for (var i = 0; i < store.SkuCostReviews.Count; i++)
                {
                    var r = store.SkuCostReviews[i];
                    var row = MakeRowGrid([2.2, 0.9, 1.0, 1.0, 0.9]);
                    var nameCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                    nameCol.Children.Add(new TextBlock { Text = r.ProductName, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                    nameCol.Children.Add(new TextBlock { Text = r.SkuCode, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                    row.Children.Add(nameCol);

                    var style = CellText(r.StyleCode, p.Sub, S(12.5), mono: true); Grid.SetColumn(style, 1); row.Children.Add(style);
                    var cost = CellText(r.CostPrice.HasValue ? ApiValueHelpers.FormatYuan(r.CostPrice.Value) : "—", p.Fg, S(12.5), mono: true, right: true); Grid.SetColumn(cost, 2); row.Children.Add(cost);
                    var erp = CellText(r.ErpCost.HasValue ? ApiValueHelpers.FormatYuan(r.ErpCost.Value) : "—", p.Fg, S(12.5), mono: true, bold: true, right: true); Grid.SetColumn(erp, 3); row.Children.Add(erp);
                    var pillWrap = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Child = UiHelpers.StatusPill(r.Status, p, S(10.5)) };
                    Grid.SetColumn(pillWrap, 4); row.Children.Add(pillWrap);
                    table.Children.Add(WrapRow(row, i < store.SkuCostReviews.Count - 1, p));
                }
            }
        }
        else
        {
            table.Children.Add(TableHeader(
                [("结算批次号", 1.8, false), ("结算月份", 0.9, false), ("计件数", 0.8, true), ("应发总额", 1.1, true), ("净发总额", 1.1, true), ("状态", 0.9, false)],
                p, S));
            if (store.SettlementBatches.Count == 0)
            {
                if (!isLoading) table.Children.Add(EmptyTableHint("当前结算周期暂无批次记录。", p, S));
            }
            else
            {
                for (var i = 0; i < store.SettlementBatches.Count; i++)
                {
                    var r = store.SettlementBatches[i];
                    var row = MakeRowGrid([1.8, 0.9, 0.8, 1.1, 1.1, 0.9]);
                    row.Children.Add(CellText(r.BatchNo, p.Fg, S(12.5), bold: true, mono: true));
                    var month = CellText(r.BusinessMonth, p.Sub, S(12.5), mono: true); Grid.SetColumn(month, 1); row.Children.Add(month);
                    var cnt = CellText($"{r.ItemCount} 件", p.Fg, S(12.5), mono: true, right: true); Grid.SetColumn(cnt, 2); row.Children.Add(cnt);
                    var gross = CellText(ApiValueHelpers.FormatYuan(r.GrossAmount), p.Sub, S(12.5), mono: true, right: true); Grid.SetColumn(gross, 3); row.Children.Add(gross);
                    var net = CellText(ApiValueHelpers.FormatYuan(r.NetAmount), p.Fg, S(13), mono: true, bold: true, right: true); Grid.SetColumn(net, 4); row.Children.Add(net);
                    var pillWrap = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Child = UiHelpers.StatusPill(r.Status, p, S(10.5)) };
                    Grid.SetColumn(pillWrap, 5); row.Children.Add(pillWrap);
                    table.Children.Add(WrapRow(row, i < store.SettlementBatches.Count - 1, p));
                }
            }
        }

        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        return WrapScroll(root);
    }

    public static ScrollViewer BuildDashView(WorkspaceStore store)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var root = PageContainer();
        var headGrid = new Grid { ColumnSpacing = 12 };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.Children.Add(HeroHeader("经营看板", $"按下单日实时聚合 · 范围：{store.ScopeDisplayName}。点击店铺可直接钻取到该店订单。", p, S));

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var (rk, rl) in new[] { ("today", "今天"), ("week", "近 7 天"), ("month", "本月") })
        {
            var cap = rk;
            pills.Children.Add(UiHelpers.QuietButton(rl, p, S(12), store.DashboardRange == rk, () => store.SetDashboardRange(cap)));
        }
        Grid.SetColumn(pills, 1);
        headGrid.Children.Add(pills);
        root.Children.Add(headGrid);
        AddBannerIfPresent(root, store, OaModule.Dash, p, S, () => _ = store.RefreshLiveDashboardAsync());

        if (store.DashboardMetrics.Length > 0)
            root.Children.Add(BuildMetricsRow(store.DashboardMetrics, p, S));

        var chartBody = new StackPanel { Spacing = 12 };
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = "销售趋势", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        head.Children.Add(new TextBlock
        {
            Text = $"{store.Settings.Accent.Label()}曲线为区间销售额",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        chartBody.Children.Add(head);
        chartBody.Children.Add(BuildInteractiveTrendChart(store, p, S));
        root.Children.Add(UiHelpers.Card(chartBody, p));

        root.Children.Add(BuildShopRankingsCard(store, p, S));
        return WrapScroll(root);
    }

    public static FrameworkElement BuildShopRankingsCard(WorkspaceStore store, ThemePalette p, Func<double, double> S)
    {
        var body = new StackPanel { Spacing = 8 };
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = "店铺排行", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var more = UiHelpers.GhostButton("看对账单", p, S(12), () => store.OpenModule(OaModule.Recon));
        more.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(more);
        body.Children.Add(head);

        if (store.Rankings.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "当前区间暂无店铺排行数据。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 8, 0, 8) });
            return UiHelpers.Card(body, p);
        }

        var maxVal = store.Rankings.Max(r => r.PayableAmount);
        if (maxVal <= 0) maxVal = 1m;

        foreach (var r in store.Rankings.Take(8))
        {
            var ratio = Math.Clamp((double)(r.PayableAmount / maxVal), 0.05, 1.0);
            var sid = r.ShopId;
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(OrdersLookupView.PlatformChip(r.Platform, p));
            left.Children.Add(new TextBlock { Text = r.Title, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(left);

            var track = new Grid { Height = 7, CornerRadius = new CornerRadius(3), Background = UiHelpers.Brush(20, 128, 128, 128), VerticalAlignment = VerticalAlignment.Center };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = UiHelpers.Brush(p.Accent), Opacity = 0.85 });
            Grid.SetColumn(track, 1);
            row.Children.Add(track);

            var valTb = new TextBlock { Text = ApiValueHelpers.FormatYuan(r.PayableAmount), FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(valTb, 2);
            row.Children.Add(valTb);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(4, 6, 4, 6),
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            btn.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(sid)) store.OpenShopOrders(sid);
            };
            body.Children.Add(btn);
        }

        return UiHelpers.Card(body, p);
    }

    private static FrameworkElement BuildInteractiveTrendChart(WorkspaceStore store, ThemePalette p, Func<double, double> S)
    {
        const double chartW = 720;
        const double chartH = 156;
        var canvas = new Canvas { Width = chartW, Height = chartH };

        foreach (var gy in new[] { 24.0, 68.0, 112.0 })
        {
            canvas.Children.Add(new Line
            {
                X1 = 16,
                Y1 = gy,
                X2 = chartW - 16,
                Y2 = gy,
                Stroke = UiHelpers.Brush(p.Line),
                StrokeThickness = 1,
                StrokeDashArray = [4, 4]
            });
        }

        var pts = store.SalesTrend;
        if (pts.Count == 0)
        {
            return new TextBlock
            {
                Text = "当前区间暂无趋势数据。",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(0, 12, 0, 12)
            };
        }
        var polyPts = new PointCollection();
        var areaPts = new PointCollection();
        var stepX = (chartW - 44) / Math.Max(1, pts.Count - 1);

        var coords = new List<(double X, double Y, SalesPoint Data)>();
        for (var i = 0; i < pts.Count; i++)
        {
            var x = 22 + i * stepX;
            var y = 122 - pts[i].Value * 1.08;
            coords.Add((x, y, pts[i]));
            polyPts.Add(new Point(x, y));
            areaPts.Add(new Point(x, y));
        }
        if (coords.Count > 0)
        {
            areaPts.Add(new Point(coords[^1].X, 130));
            areaPts.Add(new Point(coords[0].X, 130));
        }

        canvas.Children.Add(new Polygon
        {
            Points = areaPts,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = UiHelpers.ToColor(p.Accent, 42), Offset = 0 },
                    new GradientStop { Color = UiHelpers.ToColor(p.Accent, 2), Offset = 1 }
                }
            }
        });

        canvas.Children.Add(new Polyline
        {
            Points = polyPts,
            Stroke = UiHelpers.Brush(p.Accent),
            StrokeThickness = 2.6,
            StrokeLineJoin = PenLineJoin.Round
        });

        foreach (var (x, y, data) in coords)
        {
            var dotBtn = new Button
            {
                Width = 14,
                Height = 14,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Accent),
                BorderThickness = new Thickness(2.2)
            };
            ToolTipService.SetToolTip(dotBtn, $"{data.DateLabel} · {data.AmountText}");
            Canvas.SetLeft(dotBtn, x - 7);
            Canvas.SetTop(dotBtn, y - 7);
            canvas.Children.Add(dotBtn);

            var dateTb = new TextBlock
            {
                Text = data.DateLabel,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = 10,
                Foreground = UiHelpers.Brush(p.Muted),
                Width = 42,
                TextAlignment = TextAlignment.Center
            };
            Canvas.SetLeft(dateTb, x - 21);
            Canvas.SetTop(dateTb, 134);
            canvas.Children.Add(dateTb);
        }

        return new Viewbox
        {
            Stretch = Stretch.Uniform,
            MaxHeight = 200,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = canvas
        };
    }

    public static ScrollViewer BuildInboxView(WorkspaceStore store)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var root = PageContainer();
        var heroGrid = new Grid { ColumnSpacing = 12 };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var unreadCount = store.UnreadNotificationCount;
        var urgentCount = store.Notifications.Count(n => n.Priority == NotificationPriority.Urgent);
        var subtitleText = unreadCount > 0
            ? $"共 {store.Notifications.Count} 条通知 · {unreadCount} 条未读{(urgentCount > 0 ? $" · {urgentCount} 条紧急" : "")}。点击消息先查看简要摘要，再按需进入详情。"
            : $"共 {store.Notifications.Count} 条通知（已全部阅读）。点击任意消息查看摘要或跳转至对应模块。";
        heroGrid.Children.Add(HeroHeader("通知中心", subtitleText, p, S));

        var heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        heroActions.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () => _ = store.RefreshLiveNotificationsAsync()));
        if (unreadCount > 0)
            heroActions.Children.Add(UiHelpers.QuietButton("全部标为已读", p, S(12), false, () => store.MarkAllNotificationsRead()));
        Grid.SetColumn(heroActions, 1);
        heroGrid.Children.Add(heroActions);
        root.Children.Add(heroGrid);

        // 筛选 + 排序工具栏
        var barGrid = new Grid { ColumnSpacing = 12 };
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        (string Key, string Label)[] filters =
        [
            ("all", $"全部 ({store.Notifications.Count})"),
            ("unread", unreadCount > 0 ? $"未读 ({unreadCount})" : "未读"),
            ("urgent_high", "紧急与重要"),
            ("approve", "审批"),
            ("tasks", "任务"),
            ("asset", "结算与资产")
        ];
        foreach (var (fk, fl) in filters)
        {
            var cap = fk;
            filterRow.Children.Add(UiHelpers.QuietButton(fl, p, S(11.5), store.InboxFilter == fk, () => store.SetInboxFilter(cap)));
        }
        barGrid.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filterRow });

        var sortRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        sortRow.Children.Add(new TextBlock { Text = "排序：", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
        foreach (var (sk, sl) in new[] { ("time", "时间最新"), ("unread", "未读优先"), ("priority", "优先级") })
        {
            var cap = sk;
            sortRow.Children.Add(UiHelpers.QuietButton(sl, p, S(11.5), store.InboxSortMode == sk, () => store.SetInboxSortMode(cap)));
        }
        Grid.SetColumn(sortRow, 1);
        barGrid.Children.Add(sortRow);
        root.Children.Add(barGrid);

        AddBannerIfPresent(root, store, OaModule.Inbox, p, S, () => _ = store.RefreshLiveNotificationsAsync());

        var filtered = store.GetFilteredNotifications();
        if (filtered.Count == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(EmptyTableHint(store.Notifications.Count == 0 ? "目前没有未读或历史通知。" : "当前筛选条件下暂无通知。", p, S));
            root.Children.Add(UiHelpers.Card(empty, p, new Thickness(14, 10, 14, 10)));
            return WrapScroll(root);
        }

        // 按时间最新视图自动按日期时间轴分组（今天 / 昨天 / 近 7 天 / 月份），其余排序保持扁平有序列表
        var useTimeGroups = store.InboxSortMode == "time";
        var now = DateTimeOffset.Now;

        if (useTimeGroups)
        {
            var groups = filtered
                .GroupBy(n => NotificationHelper.ResolveTimeGroup(n.CreatedAt, now))
                .ToList();

            foreach (var grp in groups)
            {
                var grpHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(4, 4, 0, 2) };
                grpHeader.Children.Add(new TextBlock
                {
                    Text = grp.Key,
                    FontSize = S(12),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Sub)
                });
                grpHeader.Children.Add(new TextBlock
                {
                    Text = $"{grp.Count()} 条",
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(p.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                });
                root.Children.Add(grpHeader);
                root.Children.Add(BuildNotificationGroupCard(store, grp.ToList(), p, S, now));
            }
        }
        else
        {
            root.Children.Add(BuildNotificationGroupCard(store, filtered, p, S, now));
        }

        return WrapScroll(root);
    }

    private static Border BuildNotificationGroupCard(
        WorkspaceStore store,
        List<NotificationItem> items,
        ThemePalette p,
        Func<double, double> S,
        DateTimeOffset now)
    {
        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var capItem = item;

            var (barBrush, prioBgBrush, prioFgBrush) = item.Priority switch
            {
                NotificationPriority.Urgent => (UiHelpers.Brush(p.Bad), UiHelpers.Brush(p.BadBg), UiHelpers.Brush(p.Bad)),
                NotificationPriority.High => (UiHelpers.Brush(p.Gold), UiHelpers.Brush(p.GoldBg), UiHelpers.Brush(p.Gold)),
                _ => (UiHelpers.Brush(p.LineStrong), UiHelpers.Brush(p.Feed), UiHelpers.Brush(p.Muted))
            };

            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 优先级细竖条
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 主内容
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 右侧时间 + 状态

            row.Children.Add(new Border
            {
                Width = 3,
                Height = 32,
                CornerRadius = new CornerRadius(2),
                Background = barBrush,
                Opacity = item.IsRead ? 0.35 : 1.0,
                VerticalAlignment = VerticalAlignment.Center
            });

            var textCol = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

            if (!item.IsRead)
            {
                titleRow.Children.Add(new Border
                {
                    Width = 7,
                    Height = 7,
                    CornerRadius = new CornerRadius(4),
                    Background = UiHelpers.Brush(item.Priority == NotificationPriority.Urgent ? p.Bad : p.Accent),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            if (item.Priority is NotificationPriority.Urgent or NotificationPriority.High)
            {
                titleRow.Children.Add(new Border
                {
                    Background = prioBgBrush,
                    BorderBrush = barBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = NotificationHelper.PriorityLabel(item.Priority),
                        FontSize = S(10),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = prioFgBrush
                    }
                });
            }

            titleRow.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontSize = S(13.5),
                FontWeight = item.IsRead ? FontWeights.Medium : FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg),
                Opacity = item.IsRead ? 0.78 : 1.0,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            textCol.Children.Add(titleRow);

            var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            metaRow.Children.Add(new TextBlock
            {
                Text = item.Category,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Sub),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!string.IsNullOrWhiteSpace(item.Subtitle) && !string.Equals(item.Subtitle, item.Category, StringComparison.Ordinal))
            {
                metaRow.Children.Add(new TextBlock { Text = "·", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
                metaRow.Children.Add(new TextBlock
                {
                    Text = item.Subtitle,
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            textCol.Children.Add(metaRow);
            Grid.SetColumn(textCol, 1);
            row.Children.Add(textCol);

            var rightCol = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            rightCol.Children.Add(new TextBlock
            {
                Text = NotificationHelper.FormatRelativeTime(item.CreatedAt, now),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(item.IsRead ? p.Muted : p.Sub),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            var statusPill = UiHelpers.StatusPill(item.IsRead ? "已读" : (string.IsNullOrWhiteSpace(item.State) ? "未读" : item.State), p, S(10));
            statusPill.HorizontalAlignment = HorizontalAlignment.Right;
            rightCol.Children.Add(statusPill);
            Grid.SetColumn(rightCol, 2);
            row.Children.Add(rightCol);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 11, 10, 11),
                CornerRadius = new CornerRadius(6),
                Background = item.IsRead ? new SolidColorBrush(Colors.Transparent) : UiHelpers.Brush(p.Feed),
                BorderBrush = i < items.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < items.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0)
            };
            btn.Click += (sender, args) =>
            {
                var xr = (sender as FrameworkElement)?.XamlRoot;
                if (xr != null)
                    _ = ShowNotificationPreviewDialogAsync(store, xr, capItem);
                else
                    store.NavigateToNotificationTarget(capItem);
            };
            list.Children.Add(btn);
        }

        return UiHelpers.Card(list, p, new Thickness(10, 6, 10, 6));
    }

    private static async Task ShowNotificationPreviewDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, NotificationItem item)
    {
        store.MarkNotificationRead(item);
        var p = store.Settings.CurrentPalette;

        var (prioColorBrush, prioBgBrush) = item.Priority switch
        {
            NotificationPriority.Urgent => (UiHelpers.Brush(p.Bad), UiHelpers.Brush(p.BadBg)),
            NotificationPriority.High => (UiHelpers.Brush(p.Gold), UiHelpers.Brush(p.GoldBg)),
            _ => (UiHelpers.Brush(p.Sub), UiHelpers.Brush(p.Feed))
        };

        var body = new StackPanel { Spacing = 12 };

        // 顶部元信息标签行（优先级 + 分类 + 精确时间）
        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        metaRow.Children.Add(new Border
        {
            Background = prioBgBrush,
            BorderBrush = prioColorBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Child = new TextBlock
            {
                Text = $"{NotificationHelper.PriorityLabel(item.Priority)}优先级",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = prioColorBrush
            }
        });
        metaRow.Children.Add(UiHelpers.StatusPill(item.Category, p, 10.5));
        metaRow.Children.Add(new TextBlock
        {
            Text = NotificationHelper.FormatExactTime(item.CreatedAt),
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = 11.5,
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        body.Children.Add(metaRow);

        // 标题与正文摘要卡片
        var contentStack = new StackPanel { Spacing = 8, Padding = new Thickness(12, 10, 12, 10) };
        contentStack.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        var summary = string.IsNullOrWhiteSpace(item.DetailSummary) ? item.Subtitle : item.DetailSummary;
        if (!string.IsNullOrWhiteSpace(summary))
        {
            contentStack.Children.Add(new TextBlock
            {
                Text = summary,
                FontSize = 12.5,
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            });
        }
        body.Children.Add(new Border
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = contentStack
        });

        // 关联单号行（支持一键复制）
        if (!string.IsNullOrWhiteSpace(item.ReferenceCode))
        {
            var refRow = new Grid { ColumnSpacing = 8 };
            refRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            refRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            refRow.Children.Add(new TextBlock
            {
                Text = $"关联单号：{item.ReferenceCode}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center,
                IsTextSelectionEnabled = true
            });
            var copyBtn = UiHelpers.QuietButton("复制单号", p, 11.5, false, () =>
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(item.ReferenceCode);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                store.ShowToast($"已复制单号：{item.ReferenceCode}", "checkmark");
            });
            Grid.SetColumn(copyBtn, 1);
            refRow.Children.Add(copyBtn);
            body.Children.Add(refRow);
        }

        var canJump = item.TargetModule != OaModule.Inbox;
        var targetLabel = item.TargetModule switch
        {
            OaModule.Tasks => "进入任务详情 →",
            OaModule.Approve => "进入审批中心 →",
            OaModule.Settle => "进入计件结算 →",
            OaModule.Assets => "进入成品素材库 →",
            OaModule.Delivery => "进入定制交稿台 →",
            OaModule.People => "进入组织与人员 →",
            _ => "进入查看详情 →"
        };

        var dlg = YongboDialog.Create(
            p,
            xamlRoot,
            "通知摘要",
            body,
            DialogSize.Standard,
            primaryText: canJump ? targetLabel : null,
            secondaryText: "标为未读",
            closeText: "关闭",
            icon: "bell");

        var result = await YongboDialog.ShowAsync(dlg);
        if (result == ContentDialogResult.Primary && canJump)
            store.NavigateToNotificationTarget(item);
        else if (result == ContentDialogResult.Secondary)
            store.MarkNotificationUnreadLocal(item);
    }

    public static Grid BuildMetricsRow((string Label, string Value, string Sub, bool GoldTop)[] metrics, ThemePalette p, Func<double, double> S)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        for (var i = 0; i < metrics.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (label, val, sub, goldTop) = metrics[i];

            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (goldTop)
            {
                body.Children.Add(new Border
                {
                    Height = 2.5,
                    VerticalAlignment = VerticalAlignment.Top,
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0),
                        EndPoint = new Point(1, 0),
                        GradientStops =
                        {
                            new GradientStop { Color = UiHelpers.ToColor(p.Gold), Offset = 0 },
                            new GradientStop { Color = UiHelpers.ToColor(p.Gold, 0), Offset = 0.85 }
                        }
                    }
                });
            }

            var content = new StackPanel { Spacing = 4, Padding = new Thickness(16, 14, 16, 16) };
            content.Children.Add(new TextBlock { Text = label, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            content.Children.Add(new TextBlock
            {
                Text = val,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(21),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg)
            });
            content.Children.Add(new TextBlock { Text = sub, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            Grid.SetRow(content, 1);
            body.Children.Add(content);

            var card = UiHelpers.Card(body, p, new Thickness(0));
            Grid.SetColumn(card, i);
            grid.Children.Add(card);
        }
        return grid;
    }

    private static void AddBannerIfPresent(StackPanel root, WorkspaceStore store, OaModule module, ThemePalette p, Func<double, double> S, Action onRetry)
    {
        var bannerCard = UiHelpers.ModuleBannerCard(store.GetModuleBanner(module), p, S(12.5), onRetry: onRetry);
        if (bannerCard != null) root.Children.Add(bannerCard);
    }

    private static StackPanel PageContainer() => new() { Spacing = 16, Padding = new Thickness(30, 24, 30, 36) };

    private static ScrollViewer WrapScroll(UIElement content) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Content = content
    };

    private static StackPanel HeroHeader(string title, string lede, ThemePalette p, Func<double, double> S)
    {
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(new TextBlock { Text = title, FontSize = S(22), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        sp.Children.Add(new TextBlock
        {
            Text = lede,
            FontSize = S(13),
            Foreground = UiHelpers.Brush(p.Sub),
            MaxWidth = 680,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextWrapping = TextWrapping.Wrap
        });
        return sp;
    }

    private static TextBlock EmptyTableHint(string text, ThemePalette p, Func<double, double> S) => new()
    {
        Text = text,
        FontSize = S(13),
        Foreground = UiHelpers.Brush(p.Muted),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(16, 28, 16, 28)
    };

    private static Grid MakeRowGrid(double[] weights)
    {
        var g = new Grid { ColumnSpacing = 18, Padding = new Thickness(14, 11, 14, 11) };
        foreach (var w in weights)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        return g;
    }

    private static Border TableHeader((string Title, double Weight, bool Right)[] cols, ThemePalette p, Func<double, double> S)
    {
        var g = MakeRowGrid(cols.Select(c => c.Weight).ToArray());
        for (var i = 0; i < cols.Length; i++)
        {
            var afterRight = i > 0 && cols[i - 1].Right && !cols[i].Right;
            var tb = new TextBlock
            {
                Text = cols[i].Title,
                FontSize = S(11),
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

    private static Border WrapRow(Grid row, bool hasBorder, ThemePalette p) => new()
    {
        BorderBrush = hasBorder ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
        BorderThickness = hasBorder ? new Thickness(0, 0, 0, 1) : new Thickness(0),
        Child = row
    };

    private static TextBlock CellText(string text, RgbColor color, double size, bool bold = false, bool mono = false, bool right = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(AppFont.Hei),
        Foreground = UiHelpers.Brush(color),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
}
