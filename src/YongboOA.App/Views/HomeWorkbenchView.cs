using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>工作台首页：按应用授权显示经营、设计、审批与交稿入口，并一键进入已授权应用。</summary>
public sealed class HomeWorkbenchView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly StackPanel _root = new() { Spacing = 18, Padding = new Thickness(30, 24, 30, 36) };
    private readonly Grid _colsGrid = new() { ColumnSpacing = 14, RowSpacing = 14 };
    private bool _narrow;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public HomeWorkbenchView(WorkspaceStore store)
    {
        _store = store;
        Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _root
        });

        SizeChanged += (_, e) =>
        {
            var nextNarrow = e.NewSize.Width > 0 && e.NewSize.Width < 900;
            if (nextNarrow != _narrow)
            {
                _narrow = nextNarrow;
                Rebuild();
            }
        };

        Rebuild();
    }

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        _root.Children.Clear();

        var canCommerce = _store.HasAppAccess(AppGrantCodes.CommerceOrders);
        var canScm = _store.HasAppAccess(AppGrantCodes.ScmInventory);
        var canSales = canCommerce || canScm;
        var canTasks = _store.HasAppAccess(AppGrantCodes.DesignTasks);
        var canApprove = _store.HasAppAccess(AppGrantCodes.FinanceApproval);
        var canDelivery = _store.HasAppAccess(AppGrantCodes.CustomDelivery);
        var canSettle = _store.HasAppAccess(AppGrantCodes.PieceworkSettlement);

        var pendingBills = canApprove
            ? _store.Bills.Where(b => b.State == "待审批").ToList()
            : new List<ApprovalBill>();
        var pendingTasks = canTasks
            ? _store.Tasks.Where(t => t.State is "待审核" or "已退回").ToList()
            : new List<DesignTask>();
        var visibleAlerts = canSales
            ? _store.Alerts.Where(a => _store.CanViewCostData || !IsCostOrProfitText(a.Title + a.Detail)).ToList()
            : new List<OaDataAlertRecord>();

        var hero = new Grid { ColumnSpacing = 18, RowSpacing = 12 };
        if (_narrow)
        {
            hero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            hero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var heroLeft = new StackPanel { Spacing = 6 };
        var kicker = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (_store.ShowShopScopeSelector)
            kicker.Children.Add(UiHelpers.AnchorPill(_store.ScopeDisplayName, p, S(10.5)));
        kicker.Children.Add(new TextBlock
        {
            Text = DateTime.Now.ToString("今天 M 月 d 日 · dddd", CultureInfo.GetCultureInfo("zh-CN")),
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        heroLeft.Children.Add(kicker);

        var greetFocus = pendingBills.Count > 0
            ? $"有 {pendingBills.Count} 张单据等你审批"
            : pendingTasks.Count > 0
                ? $"有 {pendingTasks.Count} 个设计任务待审核"
                : canDelivery && canSettle
                    ? "交稿和计件都在手边"
                    : canDelivery
                        ? "可以去交稿了"
                        : canSettle
                            ? "计件结算在手边"
                            : "今天手头很清爽";
        heroLeft.Children.Add(new TextBlock
        {
            Text = $"{_store.Settings.CurrentUserName}，{greetFocus}。",
            FontSize = S(22),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        var briefParts = new List<string>();
        if (visibleAlerts.Count > 0) briefParts.Add($"{visibleAlerts.Count} 条经营异常待看");
        if (pendingTasks.Count > 0) briefParts.Add($"{pendingTasks.Count} 项设计任务待审");
        if (_store.UnreadNotificationCount > 0) briefParts.Add($"{_store.UnreadNotificationCount} 条未读通知");
        heroLeft.Children.Add(new TextBlock
        {
            Text = briefParts.Count > 0
                ? string.Join(" · ", briefParts)
                : _store.ShowShopScopeSelector
                    ? $"当前工作区覆盖 {_store.ScopeDisplayName}。"
                    : "已按你的应用权限收好今天的入口。",
            FontSize = S(13),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        hero.Children.Add(heroLeft);

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        if (canSales)
        {
            foreach (var (rk, rl) in new[] { ("today", "今天"), ("week", "近 7 天"), ("month", "本月") })
            {
                var cap = rk;
                rangeBar.Children.Add(UiHelpers.QuietButton(rl, p, S(12), _store.DashboardRange == rk, () => _store.SetDashboardRange(cap)));
            }
        }
        rangeBar.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () =>
        {
            _ = _store.RefreshActiveModuleAsync();
            _store.ShowToast("正在刷新工作台数据...", "refresh");
        }));
        if (_narrow) Grid.SetRow(rangeBar, 1);
        else Grid.SetColumn(rangeBar, 1);
        hero.Children.Add(rangeBar);
        _root.Children.Add(hero);

        var banner = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Work), p, S(12.5), onRetry: () => _ = _store.RefreshActiveModuleAsync());
        if (banner != null) _root.Children.Add(banner);

        _root.Children.Add(BuildAppLauncher(p));

        if (canSales && _store.DashboardMetrics.Length > 0)
        {
            var metrics = _store.CanViewCostData
                ? _store.DashboardMetrics
                : _store.DashboardMetrics.Where(m => !IsCostOrProfitText(m.Label)).ToArray();
            if (metrics.Length > 0)
                _root.Children.Add(OperationsViews.BuildMetricsRow(metrics, p, S));
        }

        if (canScm && _store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
        {
            var scmStrip = BuildScmActionStrip(p);
            if (scmStrip != null) _root.Children.Add(scmStrip);
        }

        if (canDelivery || canSettle)
            _root.Children.Add(BuildDeliverySettleCard(p, canDelivery, canSettle));

        var leftStack = new StackPanel { Spacing = 14 };
        if (canApprove) leftStack.Children.Add(BuildApproveBriefCard(pendingBills, p));
        if (canTasks) leftStack.Children.Add(BuildTaskBriefCard(pendingTasks, p));

        var rightStack = new StackPanel { Spacing = 14 };
        if (canSales) rightStack.Children.Add(BuildAlertsCard(p, visibleAlerts, canScm, canCommerce));
        if (canCommerce) rightStack.Children.Add(OperationsViews.BuildShopRankingsCard(_store, p, S));

        if (leftStack.Children.Count > 0 && rightStack.Children.Count > 0)
        {
            _colsGrid.Children.Clear();
            _colsGrid.ColumnDefinitions.Clear();
            _colsGrid.RowDefinitions.Clear();
            if (_narrow)
            {
                _colsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _colsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(rightStack, 1);
            }
            else
            {
                _colsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                _colsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
                Grid.SetColumn(rightStack, 1);
            }
            _colsGrid.Children.Add(leftStack);
            _colsGrid.Children.Add(rightStack);
            _root.Children.Add(_colsGrid);
        }
        else if (leftStack.Children.Count > 0)
        {
            _root.Children.Add(leftStack);
        }
        else if (rightStack.Children.Count > 0)
        {
            _root.Children.Add(rightStack);
        }
    }

    private FrameworkElement BuildApproveBriefCard(List<ApprovalBill> pendingBills, ThemePalette p)
    {
        var body = new StackPanel { Spacing = 0 };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = "等你审批", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var more = UiHelpers.GhostButton("全部审批", p, S(12), () => _store.OpenModule(OaModule.Approve));
        more.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(more);
        body.Children.Add(head);

        if (pendingBills.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "暂无待你审批的单据。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 10, 0, 10) });
        }
        else
        {
            var top = pendingBills.Take(5).ToList();
            for (var i = 0; i < top.Count; i++)
            {
                var b = top[i];
                var bid = b.Id;
                body.Children.Add(BuildListRow(b.Title, $"{b.Applicant} · ¥{b.Amount}", b.State, p, () =>
                {
                    _store.SelectBill(bid);
                    _store.OpenModule(OaModule.Approve);
                }, isLast: i == top.Count - 1));
            }
        }
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 10));
    }

    private FrameworkElement BuildTaskBriefCard(List<DesignTask> pendingTasks, ThemePalette p)
    {
        var recent = pendingTasks.Count > 0 ? pendingTasks.Take(5).ToList() : _store.Tasks.Take(5).ToList();
        var body = new StackPanel { Spacing = 0 };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = pendingTasks.Count > 0 ? "待审核设计任务" : "最近设计任务", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var more = UiHelpers.GhostButton("进入任务中心", p, S(12), () => _store.OpenModule(OaModule.Tasks));
        more.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(more);
        body.Children.Add(head);

        if (recent.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "当前暂无设计任务。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 10, 0, 10) });
        }
        else
        {
            for (var i = 0; i < recent.Count; i++)
            {
                var d = recent[i];
                var idx = _store.Tasks.IndexOf(d);
                var timeLabel = TaskSortCatalog.GetCardTimeLabel(d, TaskSortCatalog.DefaultSort);
                body.Children.Add(BuildListRow(d.Title, $"{d.Id} · {d.Assignee} · {timeLabel}", d.State, p, () => _store.OpenTaskTab(idx), isLast: i == recent.Count - 1));
            }
        }
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 10));
    }

    private FrameworkElement BuildAlertsCard(ThemePalette p, List<OaDataAlertRecord> alerts, bool canScm, bool canCommerce)
    {
        var body = new StackPanel { Spacing = 0 };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = "需要看一眼", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        if (canScm)
        {
            var scmBtn = UiHelpers.GhostButton("供应链 360°", p, S(12), () => _store.OpenScmWithFilter());
            scmBtn.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(scmBtn);
        }
        else if (canCommerce)
        {
            var ordersBtn = UiHelpers.GhostButton("订单与履约", p, S(12), () => _store.OpenModule(OaModule.Orders));
            ordersBtn.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(ordersBtn);
        }
        body.Children.Add(head);

        if (alerts.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "当前经营数据无异常提醒。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 10, 0, 10) });
        }
        else
        {
            var top = alerts.Take(5).ToList();
            for (var i = 0; i < top.Count; i++)
            {
                var a = top[i];
                var target = a.Title.Contains("成本") || a.Title.Contains("供应链") || a.Title.Contains("缺货") || a.Title.Contains("调拨") || a.Title.Contains("库存")
                    ? OaModule.Goods
                    : a.Title.Contains("账") ? OaModule.Recon : OaModule.Orders;
                if (!_store.CanAccessModule(target))
                    target = canScm ? OaModule.Goods : OaModule.Orders;
                var openTarget = target;
                var severityLabel = (a.Severity ?? "").Trim().ToLowerInvariant() switch
                {
                    "critical" or "error" or "high" => "高优",
                    "warning" or "warn" or "medium" => "待关注",
                    "info" or "low" => "提示",
                    "ok" or "resolved" => "已恢复",
                    "" => "提醒",
                    var s => s
                };
                body.Children.Add(BuildListRow(a.Title, a.Detail, severityLabel, p, () =>
                {
                    if (_store.CanAccessModule(openTarget))
                        _store.OpenModule(openTarget);
                }, isLast: i == top.Count - 1));
            }
        }
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 10));
    }

    private FrameworkElement BuildDeliverySettleCard(ThemePalette p, bool canDelivery, bool canSettle)
    {
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "定制交稿与计件",
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        body.Children.Add(new TextBlock
        {
            Text = canDelivery && canSettle
                ? "上传作品、浏览交稿目录，或直接进入计件与结算。"
                : canDelivery
                    ? "上传作品，或浏览定制交稿目录。"
                    : "查看本人计件，或办理结算。",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        if (!_store.IsPersonalSettlementExplicitlyHidden && _store.SettlementMetrics.Length > 0)
        {
            var figures = _store.SettlementMetrics
                .Where(m => _store.CanViewCostData || !IsCostOrProfitText(m.Label))
                .Take(4)
                .ToList();
            if (figures.Count > 0)
            {
                var strip = new Grid { ColumnSpacing = 12 };
                for (var i = 0; i < figures.Count; i++)
                {
                    strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var metric = figures[i];
                    var cell = new StackPanel { Spacing = 2 };
                    cell.Children.Add(new TextBlock { Text = metric.Label, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
                    cell.Children.Add(new TextBlock
                    {
                        Text = metric.Value,
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(16),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(metric.GoldTop ? p.Gold : p.Fg),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    if (!string.IsNullOrWhiteSpace(metric.Sub))
                    {
                        cell.Children.Add(new TextBlock
                        {
                            Text = metric.Sub,
                            FontSize = S(10.5),
                            Foreground = UiHelpers.Brush(p.Muted),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                    }
                    Grid.SetColumn(cell, i);
                    strip.Children.Add(cell);
                }
                body.Children.Add(strip);
            }
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (canDelivery)
        {
            var upload = UiHelpers.PrimaryButton("定制交稿台", p, S(12.5), () => _store.OpenDeliveryModule());
            ToolTipService.SetToolTip(upload, "上传作品或浏览交稿目录");
            actions.Children.Add(upload);
        }
        if (canSettle)
        {
            var settle = canDelivery
                ? UiHelpers.QuietButton("计件与结算", p, S(12.5), false, () => _store.OpenModule(OaModule.Settle))
                : UiHelpers.PrimaryButton("计件与结算", p, S(12.5), () => _store.OpenModule(OaModule.Settle));
            actions.Children.Add(settle);
        }
        body.Children.Add(actions);
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 14));
    }

    private FrameworkElement BuildAppLauncher(ThemePalette p)
    {
        var apps = OaModuleCatalog.All
            .Where(m => m.Module != OaModule.Work && m.Module != OaModule.Inbox && _store.CanAccessModule(m.Module))
            .ToList();
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "我的工作台应用",
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });

        if (apps.Count == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = "当前账号还没有额外的业务应用。",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 14));
        }

        var cols = _narrow ? 2 : 4;
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (int)Math.Ceiling(apps.Count / (double)cols);
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var captured = app.Module;
            var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var icon = UiHelpers.Icon(app.Icon, S(14), UiHelpers.Brush(p.AccentFg));
            icon.VerticalAlignment = VerticalAlignment.Center;
            inner.Children.Add(icon);
            inner.Children.Add(new TextBlock
            {
                Text = app.Title,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var btn = new Button
            {
                Content = inner,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                MinHeight = 40,
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(9),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            UiHelpers.ApplySurfaceHover(btn, p, active: false, idleSurface: p.Card, bordered: true);
            btn.Click += (_, _) => _store.OpenModule(captured);
            ToolTipService.SetToolTip(btn, $"打开{app.Title}");
            Grid.SetRow(btn, i / cols);
            Grid.SetColumn(btn, i % cols);
            grid.Children.Add(btn);
        }

        body.Children.Add(grid);
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 14));
    }

    private static bool IsCostOrProfitText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.Contains("成本", StringComparison.Ordinal)
            || text.Contains("毛利", StringComparison.Ordinal)
            || text.Contains("利润", StringComparison.Ordinal);
    }

    private FrameworkElement BuildListRow(string title, string sub, string state, ThemePalette p, Action onClick, bool isLast = false)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock { Text = title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
        left.Children.Add(new TextBlock { Text = sub, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
        row.Children.Add(left);

        var pill = UiHelpers.StatusPill(state, p, S(10.5));
        Grid.SetColumn(pill, 1);
        row.Children.Add(pill);

        var btn = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 10, 4, 10),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = isLast ? new SolidColorBrush(Colors.Transparent) : UiHelpers.Brush(p.Line),
            BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private FrameworkElement? BuildScmActionStrip(ThemePalette p)
    {
        var summary = _store.GetScmSummaryRow();
        var tags = _store.GetScmTagBuckets().ToDictionary(x => x.BucketKey, StringComparer.OrdinalIgnoreCase);
        long TagCount(string key) => tags.TryGetValue(key, out var r) ? r.SkuCount : 0;

        var transferCount = TagCount("TRANSFER_SHEIN") + TagCount("TRANSFER_SIXIAN");
        var expediteCount = TagCount("EXPEDITE_PO");
        var urgentCount = TagCount("URGENT_REORDER");
        var overstockCount = TagCount("OVERSTOCK_ALERT");

        var wrap = new StackPanel { Spacing = 8 };
        var head = new Grid();
        var titleLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        titleLeft.Children.Add(new TextBlock
        {
            Text = "供应链实时态势 · 全链路直达",
            FontSize = S(13.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (summary != null)
        {
            titleLeft.Children.Add(new TextBlock
            {
                Text = _store.ScmFreshnessLabel,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(_store.ScmFreshnessIsStale ? p.Gold : p.Good),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        head.Children.Add(titleLeft);
        var openAllBtn = UiHelpers.GhostButton("进入供应链 360° ›", p, S(11.5), () => _store.OpenModule(OaModule.Goods));
        openAllBtn.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(openAllBtn);
        wrap.Children.Add(head);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(UiHelpers.QuietButton("缺货待发订单", p, S(11.5), true, () =>
            _store.OpenOrdersScmChain(onlyShortage: true, onlyUnshipped: true)));

        if (summary != null)
        {
            bar.Children.Add(UiHelpers.QuietButton($"可跨仓调拨 ({transferCount})", p, S(11.5), false, () =>
                _store.OpenScmWithFilter(tag: TagCount("TRANSFER_SHEIN") > 0 ? "TRANSFER_SHEIN" : "TRANSFER_SIXIAN", tab: "skus")));
            bar.Children.Add(UiHelpers.QuietButton($"需催在途 PO ({expediteCount})", p, S(11.5), false, () =>
                _store.OpenScmWithFilter(tag: "EXPEDITE_PO", tab: "skus")));
            bar.Children.Add(UiHelpers.QuietButton($"紧急补货 ({urgentCount})", p, S(11.5), false, () =>
                _store.OpenScmWithFilter(tag: "URGENT_REORDER", tab: "skus")));
            if (overstockCount > 0)
            {
                bar.Children.Add(UiHelpers.QuietButton($"滞销积压 ({overstockCount})", p, S(11.5), false, () =>
                    _store.OpenScmWithFilter(tag: "OVERSTOCK_ALERT", tab: "skus")));
            }
        }
        bar.Children.Add(UiHelpers.QuietButton("采购单中心", p, S(11.5), false, () => _store.OpenScmWithFilter(tab: "po_list")));
        bar.Children.Add(UiHelpers.QuietButton("在售宝贝链接", p, S(11.5), false, () => _store.OpenScmWithFilter(tab: "listings")));

        wrap.Children.Add(new ScrollViewer
        {
            Content = bar,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        return UiHelpers.Card(wrap, p, new Thickness(16, 12, 16, 12), 14);
    }
}
