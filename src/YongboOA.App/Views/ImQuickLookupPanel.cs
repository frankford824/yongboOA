using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 嵌入在企业消息右侧的可折叠「经营快查」侧栏（关闭后回到原会话位置，无需切页）：
/// 1. SKU 快查：并行查询当前维护成本、ERP 观测成本及可见定稿（单来源直出图 / 多来源选定后取图 / 套装保序 / 预览与下载分别验权）。
/// 2. 订单查询：按线上订单号独立查询交易及金额明细，一键引用至会话或跳转订单模块。
/// </summary>
public sealed partial class ImView
{
    private string quickLookupMode = "sku"; // "sku" | "order"
    private int orderWindowDays = 90;
    private int lookupGeneration;
    private readonly TextBox quickInput = new();
    private readonly StackPanel quickResults = new() { Spacing = 10 };
    private readonly TextBlock quickStatus = new() { TextWrapping = TextWrapping.Wrap };
    private Button tabSkuBtn = null!;
    private Button tabOrderBtn = null!;
    private readonly StackPanel orderRangeStrip = new() { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
    private long? selectedResourceGroupId;
    private bool showAllMatchedCosts;
    private List<TaskAssetGroupDto> lastMatchedGroups = [];
    private List<SkuCostMaintenanceRowDto> lastMatchedCosts = [];
    private List<ScmSku360RowDto> lastMatchedScmSkus = [];

    private void OpenQuickLookup(string mode)
    {
        quickLookupMode = mode;
        SetQuickLookupOpen(true);
        UpdateQuickLookupTabs();
        quickInput.Focus(FocusState.Programmatic);
    }

    private void SetQuickLookupOpen(bool open)
    {
        quickLookupOpen = open;
        quickLookupHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (ActualWidth > 0) ApplyResponsiveLayout(ActualWidth);
        else quickLookupCol.Width = open ? new GridLength(364) : new GridLength(0);
        if (quickLookupToggleButton != null)
        {
            quickLookupToggleButton.Background = open ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card);
            quickLookupToggleButton.BorderBrush = open ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.LineStrong);
        }
    }

    private FrameworkElement BuildQuickLookupDrawer()
    {
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search input
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Results

        // Header
        var head = new Grid { Padding = new Thickness(14, 12, 10, 10), ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        tabSkuBtn = UiHelpers.QuietButton("SKU 成本与定稿", P, S(12), active: true, () => { quickLookupMode = "sku"; UpdateQuickLookupTabs(); });
        tabOrderBtn = UiHelpers.QuietButton("订单独立查询", P, S(12), active: false, () => { quickLookupMode = "order"; UpdateQuickLookupTabs(); });
        tabs.Children.Add(tabSkuBtn);
        tabs.Children.Add(tabOrderBtn);
        head.Children.Add(tabs);

        var closeBtn = UiHelpers.GhostButton("×", P, S(14), () => SetQuickLookupOpen(false));
        closeBtn.Padding = new Thickness(8, 2, 8, 2);
        Grid.SetColumn(closeBtn, 1);
        head.Children.Add(closeBtn);

        panel.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = head
        });

        // Search box + optional order range chips
        var searchArea = new StackPanel { Spacing = 8, Padding = new Thickness(14, 12, 14, 10) };
        var bar = new Grid { ColumnSpacing = 6 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        quickInput.PlaceholderText = "输入 SKU 编码或商品名称，回车快查";
        quickInput.FontSize = S(12.5);
        quickInput.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) _ = RunQuickLookupAsync(); };
        bar.Children.Add(quickInput);

        var goBtn = UiHelpers.PrimaryButton("查询", P, S(12), () => _ = RunQuickLookupAsync());
        Grid.SetColumn(goBtn, 1);
        bar.Children.Add(goBtn);
        searchArea.Children.Add(bar);

        RebuildOrderRangeStrip();
        searchArea.Children.Add(orderRangeStrip);

        quickStatus.FontSize = S(11.5);
        quickStatus.Foreground = UiHelpers.Brush(P.Muted);
        quickStatus.Text = "输入 SKU 可同屏查看维护成本、ERP 观测成本与可见定稿；关闭侧栏即回到当前会话。";
        searchArea.Children.Add(quickStatus);

        var searchWrap = new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = searchArea
        };
        Grid.SetRow(searchWrap, 1);
        panel.Children.Add(searchWrap);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Padding = new Thickness(14, 12, 14, 20), Child = quickResults }
        };
        Grid.SetRow(scroll, 2);
        panel.Children.Add(scroll);

        return panel;
    }

    private void RebuildOrderRangeStrip()
    {
        orderRangeStrip.Children.Clear();
        orderRangeStrip.Children.Add(new TextBlock
        {
            Text = "时间窗：",
            FontSize = S(11),
            Foreground = UiHelpers.Brush(P.Muted),
            VerticalAlignment = VerticalAlignment.Center
        });
        foreach (var (days, label) in new[] { (30, "近30天"), (90, "近90天"), (365, "近1年") })
        {
            var active = orderWindowDays == days;
            var btn = UiHelpers.QuietButton(label, P, S(11), active, () =>
            {
                orderWindowDays = days;
                RebuildOrderRangeStrip();
                if (!string.IsNullOrWhiteSpace(quickInput.Text))
                    _ = RunQuickLookupAsync();
            });
            btn.Padding = new Thickness(8, 3, 8, 3);
            btn.MinHeight = 24;
            orderRangeStrip.Children.Add(btn);
        }
    }

    private void UpdateQuickLookupTabs()
    {
        var isSku = quickLookupMode == "sku";
        StyleTabButton(tabSkuBtn, isSku);
        StyleTabButton(tabOrderBtn, !isSku);
        orderRangeStrip.Visibility = isSku ? Visibility.Collapsed : Visibility.Visible;
        quickInput.PlaceholderText = isSku ? "输入 SKU 编码或商品名称，回车快查" : "输入线上订单号，回车查交易";
        quickResults.Children.Clear();
        quickStatus.Text = isSku
            ? "同屏展示当前维护成本、ERP 观测成本与可见定稿；多来源定稿可按任务/版本选定取图。"
            : "订单与商品开发独立查询，输入线上单号即可检索交易金额与状态。";
    }

    private void StyleTabButton(Button btn, bool active)
    {
        btn.Background = active ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card);
        btn.BorderBrush = active ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.LineStrong);
        if (btn.Content is TextBlock tb)
        {
            tb.Foreground = UiHelpers.Brush(active ? P.AccentFg : P.Fg);
            tb.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
        }
    }

    private async Task RunQuickLookupAsync()
    {
        if (!Own || lifetime == null) return;
        var q = quickInput.Text.Trim();
        if (q.Length == 0)
        {
            quickStatus.Text = quickLookupMode == "sku" ? "请输入 SKU 编码或商品名称" : "请输入线上订单号";
            return;
        }

        quickResults.Children.Clear();
        quickStatus.Text = "正在查询权威服务数据…";
        var ct = lifetime.Token;
        var generation = ++lookupGeneration;

        if (quickLookupMode == "sku")
            await RunSkuLookupAsync(q, ct, generation);
        else
            await RunOrderLookupAsync(q, ct, generation);
    }

    private async Task RunSkuLookupAsync(string q, CancellationToken ct, int generation)
    {
        SkuCostMaintenancePageDto? costPage = null;
        ResourceGroupListResultDto? groupPage = null;
        OaOrderResultDto<ScmSku360RowDto>? scmPage = null;
        string? costError = null;
        string? groupError = null;

        var costTask = Task.Run(async () =>
        {
            try { costPage = await store.Api.CostAndSettlement.ListSkuCostsAsync(reviewState: "all", keyword: q, pageSize: 15, ct: ct); }
            catch (Exception ex) { costError = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message; }
        }, ct);

        var groupTask = Task.Run(async () =>
        {
            try { groupPage = await store.Api.Resources.ListResourceGroupsAsync(q: q, page: 1, pageSize: 100, ct: ct); }
            catch (Exception ex) { groupError = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message; }
        }, ct);

        var scmTask = Task.Run(async () =>
        {
            if (store.Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie) return;
            try { scmPage = await store.Api.Scm.ListSkusAsync(q: q, limit: 5, ct: ct); }
            catch { /* 无全公司供应链权限或超时则静默降级，不影响成本与定稿快查 */ }
        }, ct);

        await Task.WhenAll(costTask, groupTask, scmTask);
        if (!Own || ct.IsCancellationRequested || generation != lookupGeneration || quickLookupMode != "sku") return;

        lastMatchedCosts = costPage?.Data ?? [];
        lastMatchedScmSkus = scmPage?.Rows ?? [];
        showAllMatchedCosts = false;
        var allGroups = groupPage?.Items ?? [];
        lastMatchedGroups = allGroups.Where(g => g.FinalizedRevisionId is > 0 || g.FinalizedRevision != null).ToList();
        selectedResourceGroupId = lastMatchedGroups.Count == 1 ? lastMatchedGroups[0].Id : null;

        quickStatus.Text = $"库存360命中 {lastMatchedScmSkus.Count} 条 · 成本 {lastMatchedCosts.Count} 条 · 定稿 {lastMatchedGroups.Count} 份";
        RenderSkuLookupResults(q, costError, groupError);
        if (groupPage != null && groupPage.Total > allGroups.Count)
            quickResults.Children.Add(BuildInfoCard("匹配较多", "当前显示本页结果，请用完整 SKU 缩小定稿来源范围。"));

        if (lastMatchedGroups.Count == 1)
            _ = LoadSelectedGroupDetailAsync(lastMatchedGroups[0], ct);
    }

    private void RenderSkuLookupResults(string query, string? costError, string? groupError)
    {
        quickResults.Children.Clear();

        // Section 0: 供应链 360° 实时多仓库存、跨仓调拨与在途 PO 摘要
        if (lastMatchedScmSkus.Count > 0)
        {
            quickResults.Children.Add(BuildDrawerSectionHeader("供应链 360° 库存与行动", $"{lastMatchedScmSkus.Count} 条"));
            foreach (var s in lastMatchedScmSkus.Take(2))
            {
                var meta = ScmActionTagCatalog.Resolve(s.ActionTag);
                var tagColor = meta.Tone switch
                {
                    ScmTagTone.Danger => P.Bad,
                    ScmTagTone.Warn => P.Gold,
                    ScmTagTone.Good => P.Good,
                    ScmTagTone.Accent => P.AccentFg,
                    _ => P.Sub
                };

                var card = new StackPanel { Spacing = 7 };
                var top = new Grid { ColumnSpacing = 6 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleStack = new StackPanel { Spacing = 1 };
                titleStack.Children.Add(new TextBlock
                {
                    Text = s.SkuId,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(P.Fg),
                    IsTextSelectionEnabled = true
                });
                if (!string.IsNullOrWhiteSpace(s.SkuName))
                    titleStack.Children.Add(new TextBlock { Text = s.SkuName, FontSize = S(11), Foreground = UiHelpers.Brush(P.Sub), TextTrimming = TextTrimming.CharacterEllipsis });
                top.Children.Add(titleStack);

                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 2, 7, 2),
                    Background = UiHelpers.Brush(tagColor, (byte)(P.IsDark ? 36 : 24)),
                    BorderBrush = UiHelpers.Brush(tagColor, 110),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = meta.ShortLabel, FontSize = S(10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(tagColor) }
                };
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
                card.Children.Add(top);

                var metrics = new Grid { ColumnSpacing = 6 };
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metrics.Children.Add(BuildMetricTile("主仓净额 / 7日销", $"{s.DomesticNetQty:+#,##0;-#,##0;0} / {s.RealTotalQty7d}", s.DomesticNetQty < 0 ? P.Bad : P.Fg));
                var crossTile = BuildMetricTile("希音 / 泗县 / 在途PO", $"{s.SheinWhOrderable} / {s.SixianWhOrderable} / {s.OpenPoQty}", s.OpenPoQty > 0 ? P.Good : P.AccentFg);
                Grid.SetColumn(crossTile, 1);
                metrics.Children.Add(crossTile);
                card.Children.Add(metrics);

                var supLine = $"供应商：{(string.IsNullOrWhiteSpace(s.EffectiveSupplierName) ? "无近2年采购供应商" : s.EffectiveSupplierName)}" +
                              (s.RealTurnoverDays7d.HasValue ? $" · 周转 {s.RealTurnoverDays7d.Value:0.#}天" : "") +
                              (!string.IsNullOrWhiteSpace(s.OpenPoIds) ? $" · PO: {s.OpenPoIds}" : "");
                card.Children.Add(new TextBlock { Text = supLine, FontSize = S(10.5), Foreground = UiHelpers.Brush(P.Muted), TextWrapping = TextWrapping.Wrap });

                var rowActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var capSku = s;
                rowActions.Children.Add(BuildTinyLink("引用库存", () =>
                {
                    var quote = $"【供应链360】{capSku.SkuId}（{meta.Label}）| 主仓净额 {capSku.DomesticNetQty:+#,##0;-#,##0;0}，希音可售 {capSku.SheinWhOrderable}，泗县可售 {capSku.SixianWhOrderable}，在途PO {capSku.OpenPoQty} 件" +
                                (!string.IsNullOrWhiteSpace(capSku.OpenPoIds) ? $"（单号 {capSku.OpenPoIds}）" : "") +
                                $"，供应商：{capSku.EffectiveSupplierName ?? "无"}";
                    InsertIntoComposer(quote);
                }));
                var firstPoId = (capSku.OpenPoIds ?? "").Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(firstPoId))
                {
                    var capPo = firstPoId.Trim();
                    rowActions.Children.Add(BuildTinyLink($"查PO #{capPo}", () =>
                    {
                        if (XamlRoot != null)
                            _ = SupplyChainModals.ShowPurchaseOrderDetailAsync(store, XamlRoot, capPo);
                    }));
                }
                rowActions.Children.Add(BuildTinyLink("历史入库价", () =>
                {
                    if (XamlRoot != null)
                        _ = SupplyChainModals.ShowInoutItemsDialogAsync(store, XamlRoot, sku: capSku.SkuId, ioId: null);
                }));
                rowActions.Children.Add(BuildTinyLink("供应链 360° ›", () => store.OpenScmWithFilter(tag: "", query: capSku.SkuId, tab: "skus", autoSelectSku: true)));
                card.Children.Add(rowActions);

                quickResults.Children.Add(UiHelpers.Card(card, P, new Thickness(12, 10, 12, 10), 10));
            }
        }

        // Section 1: 成本信息（维护成本 + ERP 观测成本）
        quickResults.Children.Add(BuildDrawerSectionHeader("成本与规格", lastMatchedCosts.Count > 0 ? $"{lastMatchedCosts.Count} 条" : null));
        if (costError != null)
        {
            quickResults.Children.Add(BuildInfoCard("成本读取受限或失败", costError, isError: true));
        }
        else if (lastMatchedCosts.Count == 0)
        {
            quickResults.Children.Add(BuildInfoCard("暂无匹配成本记录", $"未在成本维护中查到「{query}」的维护成本或 ERP 观测成本。"));
        }
        else
        {
            var costLimit = showAllMatchedCosts ? lastMatchedCosts.Count : Math.Min(2, lastMatchedCosts.Count);
            foreach (var row in lastMatchedCosts.Take(costLimit))
            {
                var card = new StackPanel { Spacing = 8 };
                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleStack = new StackPanel { Spacing = 2 };
                titleStack.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(row.SkuCode) ? row.StyleCode : row.SkuCode,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(13),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(P.Fg),
                    IsTextSelectionEnabled = true
                });
                if (!string.IsNullOrWhiteSpace(row.ProductName))
                {
                    titleStack.Children.Add(new TextBlock
                    {
                        Text = row.ProductName + (string.IsNullOrWhiteSpace(row.SizeText) ? "" : $" · {row.SizeText}"),
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(P.Sub),
                        TextWrapping = TextWrapping.Wrap
                    });
                }
                top.Children.Add(titleStack);

                var badge = UiHelpers.StatusPill(row.Reviewed ? "已复核" : "待复核", P, S(10.5));
                Grid.SetColumn(badge, 1);
                top.Children.Add(badge);
                card.Children.Add(top);

                // 双指标：当前维护成本 vs ERP 观测成本
                var kpis = new Grid { ColumnSpacing = 8 };
                kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                kpis.Children.Add(BuildMetricTile("当前维护成本", row.CostPrice.HasValue ? $"¥ {row.CostPrice.Value:0.##}" : "未维护", P.Fg));
                var erpTile = BuildMetricTile("ERP 观测成本", row.ErpCost.HasValue ? $"¥ {row.ErpCost.Value:0.##}" : "暂无观测", P.AccentFg);
                Grid.SetColumn(erpTile, 1);
                kpis.Children.Add(erpTile);
                card.Children.Add(kpis);

                var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                actionRow.Children.Add(BuildTinyLink("引用到当前会话", () =>
                {
                    var maint = row.CostPrice.HasValue ? $"¥{row.CostPrice.Value:0.##}" : "未维护";
                    var erp = row.ErpCost.HasValue ? $"¥{row.ErpCost.Value:0.##}" : "无";
                    InsertIntoComposer($"【SKU 成本】{row.SkuCode} {row.ProductName}（{row.SizeText ?? "默认规格"}）\n当前维护成本：{maint} ｜ ERP 观测成本：{erp}");
                }));
                card.Children.Add(actionRow);

                quickResults.Children.Add(UiHelpers.Card(card, P, new Thickness(12, 10, 12, 10), 10));
            }

            if (lastMatchedCosts.Count > 2)
            {
                quickResults.Children.Add(BuildTinyLink(
                    showAllMatchedCosts ? "收起多余成本项" : $"展开全部 {lastMatchedCosts.Count} 条成本记录",
                    () =>
                    {
                        showAllMatchedCosts = !showAllMatchedCosts;
                        RenderSkuLookupResults(query, costError, groupError);
                    }));
            }
        }

        // Section 2: 可见定稿（按计划严格区分 0 份 / 1 份直出 / 多份先选再取图）
        quickResults.Children.Add(BuildDrawerSectionHeader("可见定稿", lastMatchedGroups.Count > 0 ? $"{lastMatchedGroups.Count} 份来源" : null));
        if (groupError != null)
        {
            quickResults.Children.Add(BuildInfoCard("定稿读取受限或失败", groupError, isError: true));
        }
        else if (lastMatchedGroups.Count == 0)
        {
            quickResults.Children.Add(BuildInfoCard("暂无可见定稿", "当前账号下未查到该 SKU 已定稿的设计成品。"));
        }
        else if (lastMatchedGroups.Count > 1)
        {
            quickResults.Children.Add(new TextBlock
            {
                Text = "命中多份定稿来源，请先选中一份查看套装顺序与取图：",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(P.Sub),
                TextWrapping = TextWrapping.Wrap
            });
            foreach (var grp in lastMatchedGroups)
            {
                var isPicked = selectedResourceGroupId == grp.Id;
                var revNo = grp.FinalizedRevision?.RevisionNo;
                var modeLabel = string.Equals(grp.FinalizedRevision?.Mode, "set", StringComparison.OrdinalIgnoreCase)
                    ? $"套装 · {grp.FinalizedRevision?.Items?.Count ?? 0} 张"
                    : "单图";
                var rowBtn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(11, 9, 11, 9),
                    Background = isPicked ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card),
                    BorderBrush = isPicked ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1)
                };
                var st = new StackPanel { Spacing = 3 };
                st.Children.Add(new TextBlock
                {
                    Text = $"{(string.IsNullOrWhiteSpace(grp.TaskNo) ? $"任务 #{grp.TaskId}" : grp.TaskNo)} · {(revNo.HasValue ? $"定稿 v{revNo}" : "已定稿")} · {modeLabel}",
                    FontSize = S(12),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(isPicked ? P.AccentFg : P.Fg)
                });
                st.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", new[] { grp.SkuCode, grp.ProductName, grp.SkuProfile?.Spec, grp.SkuProfile?.Size }
                        .Where(value => !string.IsNullOrWhiteSpace(value))),
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(P.Sub),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var sourceRow = new Grid { ColumnSpacing = 8 };
                sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var sourceThumb = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(5),
                    Background = UiHelpers.Brush(P.Bg), Child = UiHelpers.Icon("img", 14, UiHelpers.Brush(P.Muted)) };
                sourceRow.Children.Add(sourceThumb);
                Grid.SetColumn(st, 1);
                sourceRow.Children.Add(st);
                rowBtn.Content = sourceRow;
                if (lastMatchedGroups.IndexOf(grp) < 10 && lifetime != null &&
                    grp.FinalizedRevision?.Items?.OrderBy(item => item.SortOrder).FirstOrDefault() is { } thumbnail)
                    _ = LoadDeliverableThumbAsync(thumbnail.TaskAssetId, thumbnail.File?.PreviewUrl, sourceThumb, new TextBlock(), lifetime.Token);
                rowBtn.Click += (_, _) =>
                {
                    selectedResourceGroupId = grp.Id;
                    RenderSkuLookupResults(query, costError, groupError);
                    if (lifetime != null)
                        _ = LoadSelectedGroupDetailAsync(grp, lifetime.Token);
                };
                quickResults.Children.Add(rowBtn);
            }
        }

        // 若已选定唯一来源，放一个容器承载加载后的详细定稿图与下载按钮
        if (selectedResourceGroupId is long pickedId)
        {
            var detailHost = new StackPanel { Spacing = 8, Tag = $"group-detail-{pickedId}" };
            detailHost.Children.Add(new TextBlock
            {
                Text = "正在拉取定稿版本与有序成品列表…",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(P.Muted)
            });
            quickResults.Children.Add(detailHost);
        }
    }

    private async Task LoadSelectedGroupDetailAsync(TaskAssetGroupDto summary, CancellationToken ct)
    {
        TaskAssetGroupDto? full = summary;
        try
        {
            var fetched = await store.Api.Resources.GetResourceGroupAsync(summary.Id, ct);
            if (fetched != null) full = fetched;
        }
        catch
        {
            // 若详情读取失败则回退使用列表中的摘要对象
        }

        if (!Own || ct.IsCancellationRequested) return;
        var host = quickResults.Children.OfType<StackPanel>().FirstOrDefault(s => Equals(s.Tag, $"group-detail-{summary.Id}"));
        if (host == null) return;
        host.Children.Clear();

        var rev = full.FinalizedRevision;
        var items = (rev?.Items ?? []).OrderBy(x => x.SortOrder).ToList();
        if (rev == null || items.Count == 0)
        {
            host.Children.Add(BuildInfoCard("定稿无可用文件", "该定稿版本尚未附带可预览/下载的成品文件。"));
            return;
        }

        var isSet = string.Equals(rev.Mode, "set", StringComparison.OrdinalIgnoreCase) || items.Count > 1;
        var cardStack = new StackPanel { Spacing = 8 };
        cardStack.Children.Add(new TextBlock
        {
            Text = $"{(string.IsNullOrWhiteSpace(full.TaskNo) ? $"任务 #{full.TaskId}" : full.TaskNo)} · 定稿 v{rev.RevisionNo} · {(isSet ? $"套装（按顺序共 {items.Count} 张）" : "单图定稿")}",
            FontSize = S(12),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        for (var idx = 0; idx < items.Count; idx++)
        {
            var item = items[idx];
            var file = item.File;
            var fileName = !string.IsNullOrWhiteSpace(file?.FileName)
                ? file!.FileName
                : (!string.IsNullOrWhiteSpace(item.ItemName) ? item.ItemName! : $"成品 #{idx + 1}");

            var itemCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9),
                Background = UiHelpers.Brush(P.Bg),
                BorderBrush = UiHelpers.Brush(P.Line),
                BorderThickness = new Thickness(1)
            };

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var thumbHost = new Border
            {
                Width = 60,
                Height = 60,
                CornerRadius = new CornerRadius(6),
                Background = UiHelpers.Brush(P.Card),
                BorderBrush = UiHelpers.Brush(P.Line),
                BorderThickness = new Thickness(1),
                Child = UiHelpers.Icon("img", 18, UiHelpers.Brush(P.Muted))
            };
            row.Children.Add(thumbHost);

            var meta = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            meta.Children.Add(new TextBlock
            {
                Text = isSet ? $"[{idx + 1}/{items.Count}] {fileName}" : fileName,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(P.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var statusLine = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(file?.UnavailableReason) ? "预览与下载分别验权" : file!.UnavailableReason,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(P.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            meta.Children.Add(statusLine);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            btnRow.Children.Add(BuildTinyLink("下载原图", () => _ = DownloadDeliverableAsync(item.TaskAssetId, fileName, statusLine)));
            if (selected is { ReadOnly: false })
                btnRow.Children.Add(BuildTinyLink("添加到消息", () =>
                {
                    SetAttachment(new ImAttachment(item.TaskAssetId, fileName));
                    SetQuickLookupOpen(false);
                    composeBox.Focus(FocusState.Programmatic);
                }));
            meta.Children.Add(btnRow);

            Grid.SetColumn(meta, 1);
            row.Children.Add(meta);
            itemCard.Child = row;
            cardStack.Children.Add(itemCard);

            // 独立预览验权并加载缩略图
            _ = LoadDeliverableThumbAsync(item.TaskAssetId, file?.PreviewUrl, thumbHost, statusLine, ct);
        }

        cardStack.Children.Add(BuildTinyLink("分享定稿信息到会话", () =>
            InsertIntoComposer($"【SKU 定稿】{full.SkuCode} {full.ProductName}\n来源：{full.TaskNo ?? $"任务 #{full.TaskId}"} · 定稿 v{rev.RevisionNo}（{(isSet ? $"套装 {items.Count} 张" : "单图")}）")));

        host.Children.Add(UiHelpers.Card(cardStack, P, new Thickness(12, 10, 12, 10), 10));
    }

    private async Task LoadDeliverableThumbAsync(long taskAssetId, string? directPreviewUrl, Border host, TextBlock statusLine, CancellationToken ct)
    {
        try
        {
            var previewUrl = directPreviewUrl;
            if (string.IsNullOrWhiteSpace(previewUrl))
            {
                var info = await store.Api.Resources.GetTaskAssetPreviewAsync(taskAssetId, "preview", ct);
                previewUrl = info?.DownloadUrl;
            }
            if (string.IsNullOrWhiteSpace(previewUrl) || ct.IsCancellationRequested) return;

            var bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(previewUrl, ct: ct);
            if (!Own || ct.IsCancellationRequested || bytes.Length == 0) return;
            host.Child = UiHelpers.BuildRemoteImageOrFallback(bytes, () => UiHelpers.Icon("img", 18, UiHelpers.Brush(P.Muted)));
        }
        catch (YongboApiException ex) when (ex.IsForbidden)
        {
            if (Own) statusLine.Text = "无预览权限";
        }
        catch
        {
            // 缩略图加载失败保持图标占位
        }
    }

    private async Task DownloadDeliverableAsync(long taskAssetId, string fileName, TextBlock statusLine)
    {
        if (!Own || lifetime == null) return;
        try
        {
            statusLine.Text = "正在校验下载权限…";
            var info = await store.Api.Resources.GetTaskAssetDownloadAsync(taskAssetId, lifetime.Token);
            if (string.IsNullOrWhiteSpace(info?.DownloadUrl))
            {
                statusLine.Text = "未获取到下载链接";
                return;
            }
            await Launcher.LaunchUriAsync(new Uri(info.DownloadUrl));
            statusLine.Text = $"已触发下载：{fileName}";
            ShowNotice($"已通过验权并打开原图下载：{fileName}");
        }
        catch (YongboApiException ex)
        {
            statusLine.Text = ex.IsForbidden ? "无原图下载权限" : ex.UserFriendlyMessage;
            ShowNotice(ex.IsForbidden ? "您当前账号暂无该定稿原图的下载权限" : ex.UserFriendlyMessage, isError: true);
        }
        catch (Exception ex)
        {
            statusLine.Text = ex.Message;
        }
    }

    private async Task RunOrderLookupAsync(string orderNo, CancellationToken ct, int generation)
    {
        try
        {
            var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
            var availableFrom = new DateTime(2026, 6, 1);
            var to = today.ToString("yyyy-MM-dd");
            var from = (today.AddDays(-orderWindowDays) < availableFrom ? availableFrom : today.AddDays(-orderWindowDays)).ToString("yyyy-MM-dd");
            var res = await store.Api.Dashboard.ListOrderDetailsAsync(from, to, onlineOrderNo: orderNo, ct: ct);
            if (!Own || ct.IsCancellationRequested || generation != lookupGeneration || quickLookupMode != "order") return;

            var rows = res.Rows ?? [];
            quickStatus.Text = rows.Count == 0
                ? $"近 {orderWindowDays} 天未查到订单「{orderNo}」（可尝试切换更长时间窗）"
                : $"近 {orderWindowDays} 天命中 {rows.Count} 笔订单";

            if (rows.Count == 0)
            {
                quickResults.Children.Add(BuildInfoCard("未找到该订单", "请核对线上单号，或切换至「近1年」重新检索。"));
                return;
            }

            foreach (var r in rows.Take(10))
            {
                var st = new StackPanel { Spacing = 6 };
                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                top.Children.Add(new TextBlock
                {
                    Text = r.OnlineOrderNo ?? orderNo,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(P.Fg),
                    IsTextSelectionEnabled = true
                });
                if (!string.IsNullOrWhiteSpace(r.Status))
                {
                    var pill = UiHelpers.StatusPill(r.Status, P, S(10.5));
                    Grid.SetColumn(pill, 1);
                    top.Children.Add(pill);
                }
                st.Children.Add(top);

                st.Children.Add(new TextBlock
                {
                    Text = $"{r.Platform ?? "平台"} · 下单 {r.OrderTime ?? "—"}",
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(P.Sub)
                });

                var kpis = new Grid { ColumnSpacing = 8 };
                kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                kpis.Children.Add(BuildMetricTile("应付金额", FormatJsonMoney(r.PayableAmount), P.Fg));
                var colTile = BuildMetricTile("实收金额", FormatJsonMoney(r.CollectedAmount), P.Good);
                Grid.SetColumn(colTile, 1);
                kpis.Children.Add(colTile);
                st.Children.Add(kpis);

                var capOrderNo = r.OnlineOrderNo ?? orderNo;
                var capShopId = r.ShopId?.ToString() ?? "";
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                actions.Children.Add(BuildTinyLink("引用到会话", () =>
                    InsertIntoComposer($"【订单查询】{capOrderNo}（{r.Platform ?? "平台"} · {r.Status ?? ""}）\n下单：{r.OrderTime ?? "—"} ｜ 应付 {FormatJsonMoney(r.PayableAmount)} ｜ 实收 {FormatJsonMoney(r.CollectedAmount)}")));
                if (store.Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie && !string.IsNullOrWhiteSpace(capShopId))
                {
                    actions.Children.Add(BuildTinyLink("全链路穿透", () =>
                    {
                        if (XamlRoot != null)
                            _ = SupplyChainModals.ShowOrderScmDetailDialogAsync(store, XamlRoot, capShopId, capOrderNo);
                    }));
                }
                actions.Children.Add(BuildTinyLink("历史成本", () =>
                    _ = ShowOrderLines(from, to, capShopId, capOrderNo, ct)));
                actions.Children.Add(BuildTinyLink("订单页 ›", () => store.OpenOrdersScmChain(query: capOrderNo)));
                st.Children.Add(actions);

                quickResults.Children.Add(UiHelpers.Card(st, P, new Thickness(12, 10, 12, 10), 10));
            }
        }
        catch (Exception ex)
        {
            if (Own && generation == lookupGeneration && !ct.IsCancellationRequested)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                quickStatus.Text = "订单查询失败";
                quickResults.Children.Add(BuildInfoCard("查询异常", msg, isError: true));
            }
        }
    }

    private async Task ShowOrderLines(string from, string to, string shop, string orderNo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(shop))
        {
            ShowNotice("订单缺少可核对的店铺编号。", true);
            return;
        }
        var rows = new StackPanel { Spacing = 9, MinWidth = 375, MaxWidth = 500 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var more = new Button { Content = "加载更多订单行" };
        var layout = new StackPanel { Spacing = 8 };
        layout.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        layout.Children.Add(status);
        layout.Children.Add(more);
        var offset = 0;
        more.Click += async (_, _) => await Load();
        await Load();
        if (Own && !ct.IsCancellationRequested)
            await UiHelpers.ShowDialogSafeAsync(CreateStyledDialog("订单行历史成本 · " + orderNo, layout, null, null, "关闭", DialogSize.Wide, subtitle: "按交易行快照追踪当时成本与商品明细", icon: "orders"));

        async Task Load()
        {
            more.IsEnabled = false;
            try
            {
                var page = await store.Api.Dashboard.ListOrderLines(from, to, shop, orderNo, offset, ct);
                if (!Own || ct.IsCancellationRequested) return;
                foreach (var item in page.Rows ?? [])
                {
                    rows.Children.Add(BuildInfoCard($"{item.Sku ?? "—"} · {item.Product ?? ""}",
                        $"子单 {item.LineId?.ToString() ?? "—"} · 数量 {item.Quantity ?? "—"}\n单件成本 {HistoryMoney(item.UnitCost)} · 行成本 {HistoryMoney(item.TotalCost)}" +
                        $"\n来源 {item.Source ?? "—"} · {item.Tier ?? "—"} · {item.Status ?? "—"} · {item.AsOf ?? "—"}"));
                    offset++;
                }
                status.Text = offset == 0 ? "没有可见的真实订单行。" : $"已加载 {offset} 行，缺项按历史数据原样显示。";
                more.Visibility = page.HasMore ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { status.Text = e.Message; }
            finally { more.IsEnabled = true; }
        }

        static string HistoryMoney(string? raw) => string.IsNullOrWhiteSpace(raw) ? "缺少历史成本" : "¥" + raw;
    }

    private FrameworkElement BuildDrawerSectionHeader(string title, string? right)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = S(12),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.Fg)
        });
        if (!string.IsNullOrEmpty(right))
        {
            var r = new TextBlock { Text = right, FontSize = S(11), Foreground = UiHelpers.Brush(P.Muted) };
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
        }
        return g;
    }

    private FrameworkElement BuildMetricTile(string label, string value, RgbColor valueColor)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 6, 9, 6),
            Background = UiHelpers.Brush(P.Bg),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = label, FontSize = S(10.5), Foreground = UiHelpers.Brush(P.Muted) },
                    new TextBlock
                    {
                        Text = value,
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(13),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(valueColor)
                    }
                }
            }
        };
    }

    private FrameworkElement BuildInfoCard(string title, string detail, bool isError = false)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 10, 12, 10),
            Background = UiHelpers.Brush(P.Card),
            BorderBrush = isError ? UiHelpers.Brush(P.Bad) : UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = S(12),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(isError ? P.Bad : P.Fg)
                    },
                    new TextBlock
                    {
                        Text = detail,
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(P.Sub),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            }
        };
    }

    private static string FormatJsonMoney(System.Text.Json.JsonElement? el)
    {
        if (!el.HasValue) return "—";
        var v = el.Value;
        if (v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetDecimal(out var d))
            return $"¥ {d:0.##}";
        if (v.ValueKind == System.Text.Json.JsonValueKind.String && decimal.TryParse(v.GetString(), out var s))
            return $"¥ {s:0.##}";
        return v.ToString();
    }
}
