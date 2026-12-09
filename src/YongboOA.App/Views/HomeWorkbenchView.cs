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

/// <summary>第二版工作台：自然语言一句经营简报 + 时间区间切换 + 4 格核心 KPI + 「等你审批 / 设计任务」与「需要看一眼 / 店铺排行」。</summary>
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

        var pendingBills = _store.Bills.Where(b => b.State == "待审批").ToList();
        var pendingTasks = _store.Tasks.Where(t => t.State is "待审核" or "已退回").ToList();

        // 1. 自然语言问候 + 范围胶囊 + 时间区间切换器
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
        kicker.Children.Add(UiHelpers.AnchorPill(_store.ScopeDisplayName, p, S(10.5)));
        kicker.Children.Add(new TextBlock
        {
            Text = DateTime.Now.ToString("今天 M 月 d 日 · dddd", CultureInfo.GetCultureInfo("zh-CN")),
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        heroLeft.Children.Add(kicker);

        var greet = $"{_store.Settings.CurrentUserName}，{(pendingBills.Count > 0 ? $"有 {pendingBills.Count} 张单据等你审批" : pendingTasks.Count > 0 ? $"有 {pendingTasks.Count} 个设计任务待审核" : "今天手头很清爽")}。";
        heroLeft.Children.Add(new TextBlock
        {
            Text = greet,
            FontSize = S(22),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        var briefParts = new List<string>();
        if (_store.Alerts.Count > 0) briefParts.Add($"{_store.Alerts.Count} 条经营异常待看");
        if (pendingTasks.Count > 0) briefParts.Add($"{pendingTasks.Count} 项设计任务待审");
        if (_store.UnreadNotificationCount > 0) briefParts.Add($"{_store.UnreadNotificationCount} 条未读通知");
        heroLeft.Children.Add(new TextBlock
        {
            Text = briefParts.Count > 0 ? string.Join(" · ", briefParts) : $"当前工作区覆盖 {_store.ScopeDisplayName}。",
            FontSize = S(13),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        hero.Children.Add(heroLeft);

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var (rk, rl) in new[] { ("today", "今天"), ("week", "近 7 天"), ("month", "本月") })
        {
            var cap = rk;
            rangeBar.Children.Add(UiHelpers.QuietButton(rl, p, S(12), _store.DashboardRange == rk, () => _store.SetDashboardRange(cap)));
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

        // 2. 四格 KPI 条（来自真实 /oa-api/orders/dashboard）
        if (_store.DashboardMetrics.Length > 0)
            _root.Children.Add(OperationsViews.BuildMetricsRow(_store.DashboardMetrics, p, S));

        // 2.5 供应链实时态势 · 一键直达条（来自 /oa-api/scm/overview 3ms 预取）
        if (_store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
        {
            var scmStrip = BuildScmActionStrip(p);
            if (scmStrip != null) _root.Children.Add(scmStrip);
        }

        // 3. 双栏业务卡片
        _colsGrid.Children.Clear();
        _colsGrid.ColumnDefinitions.Clear();
        _colsGrid.RowDefinitions.Clear();
        if (_narrow)
        {
            _colsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _colsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            _colsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            _colsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
        }

        // 左栏：等你审批 + 待审核/最近设计任务
        var leftStack = new StackPanel { Spacing = 14 };
        leftStack.Children.Add(BuildApproveBriefCard(pendingBills, p));
        leftStack.Children.Add(BuildTaskBriefCard(pendingTasks, p));
        _colsGrid.Children.Add(leftStack);

        // 右栏：需要看一眼（异常提醒） + 店铺排行
        var rightStack = new StackPanel { Spacing = 14 };
        rightStack.Children.Add(BuildAlertsCard(p));
        rightStack.Children.Add(OperationsViews.BuildShopRankingsCard(_store, p, S));
        if (_narrow) Grid.SetRow(rightStack, 1);
        else Grid.SetColumn(rightStack, 1);
        _colsGrid.Children.Add(rightStack);

        _root.Children.Add(_colsGrid);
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

    private FrameworkElement BuildAlertsCard(ThemePalette p)
    {
        var body = new StackPanel { Spacing = 0 };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = "需要看一眼", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var scmBtn = UiHelpers.GhostButton("供应链 360°", p, S(12), () => _store.OpenScmWithFilter());
        scmBtn.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(scmBtn);
        body.Children.Add(head);

        if (_store.Alerts.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "当前经营数据无异常提醒。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 10, 0, 10) });
        }
        else
        {
            var top = _store.Alerts.Take(5).ToList();
            for (var i = 0; i < top.Count; i++)
            {
                var a = top[i];
                var target = a.Title.Contains("成本") || a.Title.Contains("供应链") || a.Title.Contains("缺货") || a.Title.Contains("调拨") || a.Title.Contains("库存")
                    ? OaModule.Goods
                    : a.Title.Contains("账") ? OaModule.Recon : OaModule.Orders;
                var severityLabel = (a.Severity ?? "").Trim().ToLowerInvariant() switch
                {
                    "critical" or "error" or "high" => "高优",
                    "warning" or "warn" or "medium" => "待关注",
                    "info" or "low" => "提示",
                    "ok" or "resolved" => "已恢复",
                    "" => "提醒",
                    var s => s
                };
                body.Children.Add(BuildListRow(a.Title, a.Detail, severityLabel, p, () => _store.OpenModule(target), isLast: i == top.Count - 1));
            }
        }
        return UiHelpers.Card(body, p, new Thickness(16, 14, 16, 10));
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
