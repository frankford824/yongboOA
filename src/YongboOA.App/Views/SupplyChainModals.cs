using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 供应链 v3.1 / v4.0 跨模块复用的宽模态弹窗集合：
/// 1. 完整采购单详情（purchase-order-detail：单头 + 全量商品明细 + 进出仓与核销记录）
/// 2. 进出仓行明细 / SKU 历史入库单价（purchase-inout-items）
/// 3. 单笔订单全链路穿透（order-detail：快照自动回退 0 延迟实时，支持沿用 source 翻页）
/// </summary>
public static class SupplyChainModals
{
    private static double S(WorkspaceStore store, double size) => store.Settings.ScaleUi(size);

    private static void CopyText(WorkspaceStore store, string text, string toast)
    {
        try
        {
            var pkg = new DataPackage();
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
            store.ShowToast(toast);
        }
        catch { }
    }

    /// <summary>第 3 级：完整采购单聚合详情弹窗（支持在全应用任意 PO 号点击触发）。</summary>
    public static async Task ShowPurchaseOrderDetailAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        string poId,
        Action<string>? onPickSku = null)
    {
        if (string.IsNullOrWhiteSpace(poId)) return;
        poId = poId.Trim();
        var p = store.Settings.CurrentPalette;

        var body = new StackPanel { Spacing = 12 };
        var loading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Padding = new Thickness(4, 16, 4, 16),
            Children =
            {
                new ProgressRing { IsActive = true, Width = 20, Height = 20 },
                new TextBlock
                {
                    Text = $"正在并行加载采购单 #{poId} 的单头、商品明细与进出仓核销记录…",
                    FontSize = S(store, 12.5),
                    Foreground = UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        body.Children.Add(loading);

        var scroll = new ScrollViewer
        {
            Content = body,
            MaxHeight = 560,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var dialog = YongboDialog.Create(
            p, xamlRoot,
            $"完整采购单详情 · PO #{poId}",
            scroll,
            DialogSize.Wide,
            primaryText: null,
            closeText: "关闭",
            subtitle: "v4.0 三段聚合：单头 + 全量商品明细 + 进出仓与财务核销",
            icon: "box",
            scrollable: false);

        // 弹窗打开前触发异步拉取并在对话框显示期间回填
        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        string? pendingInoutIoId = null;
        string? pendingPickSku = null;

        _ = Task.Run(async () =>
        {
            try
            {
                var detail = await store.Api.Scm.GetPurchaseOrderDetailAsync(poId).ConfigureAwait(false);
                UiDispatch.Run(dq, "ScmModals.PoDetail", () =>
                {
                    body.Children.Clear();
                    RenderPurchaseOrderDetailContent(
                        body, store, detail, p,
                        onOpenInoutItems: ioId =>
                        {
                            pendingInoutIoId = ioId;
                            dialog.Hide();
                        },
                        onSelectSku: sku =>
                        {
                            pendingPickSku = sku;
                            dialog.Hide();
                        });
                });
            }
            catch (Exception ex)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                UiDispatch.Run(dq, "ScmModals.PoDetailErr", () =>
                {
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = $"加载采购单 #{poId} 失败：{msg}",
                        FontSize = S(store, 12.5),
                        Foreground = UiHelpers.Brush(p.Bad),
                        TextWrapping = TextWrapping.Wrap
                    });
                });
            }
        });

        await dialog.ShowAsync();

        if (!string.IsNullOrWhiteSpace(pendingInoutIoId))
        {
            await ShowInoutItemsDialogAsync(store, xamlRoot, sku: null, ioId: pendingInoutIoId, title: $"入库单行明细 · IO #{pendingInoutIoId}");
        }
        else if (!string.IsNullOrWhiteSpace(pendingPickSku))
        {
            if (onPickSku != null) onPickSku(pendingPickSku);
            else store.OpenScmWithFilter(query: pendingPickSku, tab: store.ScmCompanyScopeForbidden ? "shop" : "skus", autoSelectSku: true);
        }
    }

    /// <summary>将完整采购单内容渲染进指定容器（供弹窗与右侧检查器共同复用）。</summary>
    public static void RenderPurchaseOrderDetailContent(
        StackPanel root,
        WorkspaceStore store,
        ScmPurchaseOrderDetailDto detail,
        ThemePalette p,
        Action<string>? onOpenInoutItems = null,
        Action<string>? onSelectSku = null)
    {
        var h = detail.Header;
        if (h == null)
        {
            root.Children.Add(new TextBlock
            {
                Text = "未查到该采购单头信息。",
                FontSize = S(store, 12.5),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            return;
        }

        // 顶部状态 + 操作栏
        var topRow = new Grid { ColumnSpacing = 8 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var metaStack = new StackPanel { Spacing = 3 };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleLine.Children.Add(new TextBlock
        {
            Text = $"PO #{h.PoId}",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(store, 15),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        if (!string.IsNullOrWhiteSpace(h.Status))
            titleLine.Children.Add(BuildStatusPill(h.Status!, store, p));
        if (!string.IsNullOrWhiteSpace(h.PoType))
            titleLine.Children.Add(BuildMutedPill(ScmDecimalHelper.FormatPoType(h.PoType), store, p));
        metaStack.Children.Add(titleLine);

        var subParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(h.SellerName)) subParts.Add($"供应商：{h.SellerName}");
        if (!string.IsNullOrWhiteSpace(h.PurchaserName)) subParts.Add($"采购员：{h.PurchaserName}");
        if (!string.IsNullOrWhiteSpace(h.WmsName)) subParts.Add($"目标仓：{h.WmsName}");
        if (!string.IsNullOrWhiteSpace(h.Term)) subParts.Add($"账期：{h.Term}");
        metaStack.Children.Add(new TextBlock
        {
            Text = subParts.Count > 0 ? string.Join(" · ", subParts) : "暂无供应商与仓库信息",
            FontSize = S(store, 11.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        var timeParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(h.PoDate)) timeParts.Add($"开单 {h.PoDate}");
        if (!string.IsNullOrWhiteSpace(h.LogisticsCompany) || !string.IsNullOrWhiteSpace(h.TrackingNo))
            timeParts.Add($"物流：{h.LogisticsCompany} {h.TrackingNo}".Trim());
        if (timeParts.Count > 0)
        {
            metaStack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", timeParts),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(store, 11),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }
        topRow.Children.Add(metaStack);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top };
        actions.Children.Add(UiHelpers.QuietButton("复制 PO 号", store.Settings.CurrentPalette, S(store, 11), false, () => CopyText(store, h.PoId, $"已复制 PO #{h.PoId}")));
        if (!string.IsNullOrWhiteSpace(h.TrackingNo))
            actions.Children.Add(UiHelpers.QuietButton("复制运单号", p, S(store, 11), false, () => CopyText(store, h.TrackingNo!, $"已复制运单号 {h.TrackingNo}")));
        Grid.SetColumn(actions, 1);
        topRow.Children.Add(actions);
        root.Children.Add(topRow);

        if (!string.IsNullOrWhiteSpace(h.Remark))
        {
            root.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = $"备注：{h.Remark}",
                    FontSize = S(store, 11.5),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // 4 宫格汇总指标
        var remainSum = detail.Inouts.Sum(io => ScmDecimalHelper.Parse(io.TotalRemainCostAmount) ?? 0m);
        var writeoffSum = detail.Inouts.Sum(io => ScmDecimalHelper.Parse(io.TotalWriteoffAmount) ?? 0m);
        var metrics = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddMetric(metrics, 0, 0, "采购总额", ScmDecimalHelper.FormatMoney(h.TotalAmount), p.Fg, store, p);
        AddMetric(metrics, 0, 1, "采购总数 / 品类", $"{ScmDecimalHelper.FormatQty(h.TotalQty)} 件 · {h.ItemCount} 款", p.Fg, store, p);
        AddMetric(metrics, 1, 0, "已入库 / 在途", $"{ScmDecimalHelper.FormatQty(h.InQty)} / {ScmDecimalHelper.FormatQty(h.OnRoadQty)}", p.Good, store, p);
        AddMetric(metrics, 1, 1, "进仓核销 / 未核销",
            detail.Inouts.Count > 0 ? $"已核¥{writeoffSum:#,##0.##} · 未核¥{remainSum:#,##0.##}" : "暂无入库单",
            remainSum > 0 ? p.Gold : p.Good, store, p);
        root.Children.Add(metrics);

        // 全量商品明细
        root.Children.Add(SectionHeader("采购商品明细", $"{detail.Items.Count} 行", store, p));
        if (detail.Items.Count == 0)
        {
            root.Children.Add(EmptyCard("该采购单暂无商品行明细（可能尚未审核或为空单）。", store, p));
        }
        else
        {
            var itemsPanel = new StackPanel { Spacing = 6 };
            foreach (var it in detail.Items.Take(80))
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Spacing = 2 };
                left.Children.Add(new TextBlock
                {
                    Text = it.SkuId,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 12),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg)
                });
                left.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(it.SkuName) ? "未命名商品" : it.SkuName,
                    FontSize = S(store, 11),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var specParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(it.PropertiesValue)) specParts.Add(it.PropertiesValue!);
                if (!string.IsNullOrWhiteSpace(it.WmsName)) specParts.Add(it.WmsName!);
                if (!string.IsNullOrWhiteSpace(it.ItemRemark)) specParts.Add(it.ItemRemark!);
                if (specParts.Count > 0)
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", specParts),
                        FontSize = S(store, 10.5),
                        Foreground = UiHelpers.Brush(p.Muted),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }
                row.Children.Add(left);

                var right = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(new TextBlock
                {
                    Text = $"{ScmDecimalHelper.FormatQty(it.Qty)} 件 × {ScmDecimalHelper.FormatUnitPrice(it.CostPrice)}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 11.5),
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextAlignment = TextAlignment.Right
                });
                right.Children.Add(new TextBlock
                {
                    Text = $"小计 {ScmDecimalHelper.FormatMoney(it.CostAmount)}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 10.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextAlignment = TextAlignment.Right
                });
                Grid.SetColumn(right, 1);
                row.Children.Add(right);

                if (onSelectSku != null)
                {
                    var capSku = it.SkuId;
                    var btn = new Button
                    {
                        Content = row,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(10, 8, 10, 8),
                        CornerRadius = new CornerRadius(9),
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1)
                    };
                    btn.Click += (_, _) => onSelectSku(capSku);
                    itemsPanel.Children.Add(btn);
                }
                else
                {
                    itemsPanel.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(10, 8, 10, 8),
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = row
                    });
                }
            }
            if (detail.Items.Count > 80)
            {
                itemsPanel.Children.Add(new TextBlock
                {
                    Text = $"仅展示前 80 条，共 {detail.Items.Count} 条商品明细。",
                    FontSize = S(store, 11),
                    Foreground = UiHelpers.Brush(p.Muted)
                });
            }
            root.Children.Add(itemsPanel);
        }

        // 关联进出仓与核销记录
        root.Children.Add(SectionHeader("关联进出仓与财务核销", $"{detail.Inouts.Count} 单", store, p));
        if (detail.Inouts.Count == 0)
        {
            root.Children.Add(EmptyCard("该采购单尚无进出仓记录。", store, p));
        }
        else
        {
            foreach (var io in detail.Inouts)
            {
                var box = new StackPanel { Spacing = 5 };
                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                title.Children.Add(new TextBlock
                {
                    Text = $"IO #{io.IoId}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.AccentFg)
                });
                if (!string.IsNullOrWhiteSpace(io.InoutType))
                    title.Children.Add(BuildMutedPill(io.InoutType!, store, p));
                if (!string.IsNullOrWhiteSpace(io.FinanceAuditStatus))
                    title.Children.Add(BuildStatusPill(io.FinanceAuditStatus!, store, p));
                top.Children.Add(title);

                var dateTb = new TextBlock
                {
                    Text = ShortDate(io.IoDate),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 11),
                    Foreground = UiHelpers.Brush(p.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(dateTb, 1);
                top.Children.Add(dateTb);
                box.Children.Add(top);

                var remainVal = ScmDecimalHelper.Parse(io.TotalRemainCostAmount) ?? 0m;
                box.Children.Add(new TextBlock
                {
                    Text = $"入库 {ScmDecimalHelper.FormatQty(io.TotalQty)} 件（{io.ItemCount}款）· 成本 {ScmDecimalHelper.FormatMoney(io.TotalCostAmount)} · 已核销 {ScmDecimalHelper.FormatMoney(io.TotalWriteoffAmount)} · 未核销 {ScmDecimalHelper.FormatMoney(io.TotalRemainCostAmount)}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(store, 11),
                    Foreground = UiHelpers.Brush(remainVal > 0 ? p.Gold : p.Good),
                    TextWrapping = TextWrapping.Wrap
                });

                var subInfo = new List<string>();
                if (!string.IsNullOrWhiteSpace(io.WhName)) subInfo.Add(io.WhName!);
                else if (!string.IsNullOrWhiteSpace(io.WmsName)) subInfo.Add(io.WmsName!);
                if (!string.IsNullOrWhiteSpace(io.PurchaserName)) subInfo.Add($"采购员 {io.PurchaserName}");
                if (!string.IsNullOrWhiteSpace(io.Remark)) subInfo.Add($"备注：{io.Remark}");
                if (subInfo.Count > 0)
                {
                    box.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", subInfo),
                        FontSize = S(store, 10.5),
                        Foreground = UiHelpers.Brush(p.Muted),
                        TextWrapping = TextWrapping.Wrap
                    });
                }

                if (onOpenInoutItems != null)
                {
                    var capIo = io.IoId;
                    var actionBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
                    actionBar.Children.Add(UiHelpers.QuietButton("查看入库行明细", p, S(store, 11), false, () => onOpenInoutItems(capIo)));
                    actionBar.Children.Add(UiHelpers.GhostButton("复制入库单号", p, S(store, 11), () => CopyText(store, capIo, $"已复制入库单 #{capIo}")));
                    box.Children.Add(actionBar);
                }

                root.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(11, 9, 11, 9),
                    Background = UiHelpers.Brush(p.Card),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = box
                });
            }
        }
    }

    /// <summary>进出仓行明细 / SKU 历史入库单价弹窗（/oa-api/scm/purchase-inout-items）。</summary>
    public static async Task ShowInoutItemsDialogAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        string? sku,
        string? ioId,
        string? title = null)
    {
        var p = store.Settings.CurrentPalette;
        var heading = title ?? (!string.IsNullOrWhiteSpace(sku)
            ? $"历史入库单价与核销 · {sku}"
            : $"入库单行明细 · IO #{ioId}");

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Padding = new Thickness(4, 16, 4, 16),
            Children =
            {
                new ProgressRing { IsActive = true, Width = 20, Height = 20 },
                new TextBlock { Text = "正在加载进出仓行明细与采购单价…", FontSize = S(store, 12.5), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center }
            }
        });

        var scroll = new ScrollViewer
        {
            Content = body,
            MaxHeight = 540,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var dialog = YongboDialog.Create(
            p, xamlRoot,
            heading,
            scroll,
            DialogSize.Wide,
            primaryText: null,
            closeText: "关闭",
            subtitle: !string.IsNullOrWhiteSpace(sku) ? "按入库日期倒序展示历史实入单价、成本金额与账龄核销" : "展示该进出仓单下的全部商品行与单价核销",
            icon: "orders",
            scrollable: false);

        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        string? drillPoId = null;

        _ = Task.Run(async () =>
        {
            try
            {
                var res = await store.Api.Scm.ListPurchaseInoutItemsAsync(sku: sku, ioId: ioId, limit: 80).ConfigureAwait(false);
                UiDispatch.Run(dq, "ScmModals.InoutItems", () =>
                {
                    body.Children.Clear();
                    if (res.Rows.Count == 0)
                    {
                        body.Children.Add(EmptyCard("暂无匹配的进出仓行明细记录。", store, p));
                        return;
                    }

                    body.Children.Add(new TextBlock
                    {
                        Text = $"共加载 {res.Rows.Count} 条进出仓行明细{(res.HasMore ? "（当前展示最新 80 条）" : "")}：",
                        FontSize = S(store, 11.5),
                        Foreground = UiHelpers.Brush(p.Muted)
                    });

                    foreach (var r in res.Rows)
                    {
                        var g = new Grid { ColumnSpacing = 10 };
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var c0 = new StackPanel { Spacing = 2 };
                        c0.Children.Add(new TextBlock
                        {
                            Text = !string.IsNullOrWhiteSpace(sku)
                                ? $"{ShortDate(r.IoDate)} · IO #{r.IoId}"
                                : $"{r.SkuId} · {r.SkuName}",
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(store, 12),
                            FontWeight = FontWeights.SemiBold,
                            Foreground = UiHelpers.Brush(p.Fg),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        c0.Children.Add(new TextBlock
                        {
                            Text = $"{r.SellerName ?? "—"} · {r.WmsName ?? "—"} · 采购员 {r.PurchaserName ?? "—"}",
                            FontSize = S(store, 11),
                            Foreground = UiHelpers.Brush(p.Sub),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        g.Children.Add(c0);

                        var c1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                        c1.Children.Add(new TextBlock
                        {
                            Text = $"单价 {ScmDecimalHelper.FormatUnitPrice(r.CurrencyPrice ?? r.SkuCostPrice)} · 实入 {ScmDecimalHelper.FormatQty(r.Qty)} 件 · 成本 {ScmDecimalHelper.FormatMoney(r.CostAmount)}",
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(store, 11.5),
                            Foreground = UiHelpers.Brush(p.Fg),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        var remain = ScmDecimalHelper.Parse(r.RemainCostAmount) ?? 0m;
                        c1.Children.Add(new TextBlock
                        {
                            Text = $"已核 {ScmDecimalHelper.FormatMoney(r.WriteOffAmount)} · 未核 {ScmDecimalHelper.FormatMoney(r.RemainCostAmount)} · 账龄 {r.AgingDays} 天{(string.IsNullOrWhiteSpace(r.FinanceAuditStatus) ? "" : $" · {r.FinanceAuditStatus}")}",
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(store, 10.5),
                            Foreground = UiHelpers.Brush(remain > 0 ? p.Gold : p.Good),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        Grid.SetColumn(c1, 1);
                        g.Children.Add(c1);

                        if (!string.IsNullOrWhiteSpace(r.PoId))
                        {
                            var capPo = r.PoId!;
                            var poBtn = UiHelpers.QuietButton($"PO #{capPo}", p, S(store, 11), false, () =>
                            {
                                drillPoId = capPo;
                                dialog.Hide();
                            });
                            poBtn.VerticalAlignment = VerticalAlignment.Center;
                            Grid.SetColumn(poBtn, 2);
                            g.Children.Add(poBtn);
                        }

                        body.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(11, 8, 11, 8),
                            Background = UiHelpers.Brush(p.Card),
                            BorderBrush = UiHelpers.Brush(p.Line),
                            BorderThickness = new Thickness(1),
                            Child = g
                        });
                    }
                });
            }
            catch (Exception ex)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                UiDispatch.Run(dq, "ScmModals.InoutItemsErr", () =>
                {
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = $"加载进出仓明细失败：{msg}",
                        FontSize = S(store, 12.5),
                        Foreground = UiHelpers.Brush(p.Bad),
                        TextWrapping = TextWrapping.Wrap
                    });
                });
            }
        });

        await dialog.ShowAsync();

        if (!string.IsNullOrWhiteSpace(drillPoId))
            await ShowPurchaseOrderDetailAsync(store, xamlRoot, drillPoId);
    }

    /// <summary>第 2 级：单笔订单全链路穿透弹窗（供「查数 · 订单」直接下钻使用）。</summary>
    public static async Task ShowOrderScmDetailDialogAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        string shopId,
        string bizOrderNo,
        string? shopNameHint = null)
    {
        if (string.IsNullOrWhiteSpace(shopId) || string.IsNullOrWhiteSpace(bizOrderNo)) return;
        var p = store.Settings.CurrentPalette;

        var body = new StackPanel { Spacing = 10 };
        var sourceLabel = new TextBlock
        {
            Text = "正在穿透订单商品 → 原子 SKU → 实时多仓库存 → 采购单/进仓记录…",
            FontSize = S(store, 12),
            Foreground = UiHelpers.Brush(p.Sub)
        };
        body.Children.Add(sourceLabel);

        var rowsHost = new StackPanel { Spacing = 8 };
        body.Children.Add(rowsHost);

        var loadMoreHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(loadMoreHost);

        var scroll = new ScrollViewer
        {
            Content = body,
            MaxHeight = 560,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var dialog = YongboDialog.Create(
            p, xamlRoot,
            $"订单供应链全链路 · {bizOrderNo}",
            scroll,
            DialogSize.Wide,
            primaryText: null,
            closeText: "关闭",
            subtitle: $"{(string.IsNullOrWhiteSpace(shopNameHint) ? $"店铺 #{shopId}" : shopNameHint)} · 自动优先快照，新单自动回退 0 延迟实时",
            icon: "orders",
            scrollable: false);

        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        string? stickySource = null;
        var loadedCount = 0;
        string? drillPoId = null;
        string? drillIoId = null;
        string? drillSku = null;

        async Task LoadPageAsync(bool append)
        {
            try
            {
                var res = await store.Api.Scm.GetOrderDetailAsync(
                    shopId: shopId,
                    bizOrderNo: bizOrderNo,
                    source: append ? stickySource : null,
                    limit: 50,
                    offset: append ? loadedCount : 0).ConfigureAwait(false);

                stickySource ??= res.Source;
                loadedCount += res.Rows.Count;

                UiDispatch.Run(dq, "ScmModals.OrderDetail", () =>
                {
                    var srcText = string.Equals(stickySource, "live", StringComparison.OrdinalIgnoreCase)
                        ? "数据源：0 延迟实时视图（刚成交新单）"
                        : "数据源：5 分钟全景快照";
                    sourceLabel.Text = $"{srcText} · 已展开 {loadedCount} 条原子 SKU 明细";

                    if (!append) rowsHost.Children.Clear();
                    if (res.Rows.Count == 0 && !append)
                    {
                        rowsHost.Children.Add(EmptyCard("暂未查到该订单的供应链展开明细（可能不在权限范围内或尚未同步）。", store, p));
                    }
                    else
                    {
                        foreach (var line in res.Rows)
                        {
                            rowsHost.Children.Add(BuildOrderDetailLineCard(
                                line, store, p,
                                onOpenPo: poId => { drillPoId = poId; dialog.Hide(); },
                                onOpenIo: ioId => { drillIoId = ioId; dialog.Hide(); },
                                onOpenSku: sku => { drillSku = sku; dialog.Hide(); }));
                        }
                    }

                    loadMoreHost.Children.Clear();
                    if (res.HasMore)
                    {
                        loadMoreHost.Children.Add(UiHelpers.QuietButton("加载更多明细", p, S(store, 12), false, () => _ = LoadPageAsync(append: true)));
                    }
                });
            }
            catch (Exception ex)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                UiDispatch.Run(dq, "ScmModals.OrderDetailErr", () =>
                {
                    sourceLabel.Text = $"查询订单供应链全链路失败：{msg}";
                    sourceLabel.Foreground = UiHelpers.Brush(p.Bad);
                });
            }
        }

        _ = LoadPageAsync(append: false);
        await dialog.ShowAsync();

        if (!string.IsNullOrWhiteSpace(drillPoId))
            await ShowPurchaseOrderDetailAsync(store, xamlRoot, drillPoId);
        else if (!string.IsNullOrWhiteSpace(drillIoId))
            await ShowInoutItemsDialogAsync(store, xamlRoot, sku: null, ioId: drillIoId);
        else if (!string.IsNullOrWhiteSpace(drillSku))
            store.OpenScmWithFilter(query: drillSku, tab: store.ScmCompanyScopeForbidden ? "shop" : "skus", autoSelectSku: true);
    }

    /// <summary>渲染单条订单全链路行卡片（供弹窗与右侧订单检查器共用）。</summary>
    public static Border BuildOrderDetailLineCard(
        ScmOrderDetailLineDto line,
        WorkspaceStore store,
        ThemePalette p,
        Action<string>? onOpenPo = null,
        Action<string>? onOpenIo = null,
        Action<string>? onOpenSku = null)
    {
        var stack = new StackPanel { Spacing = 5 };

        // Row 1: 原子 SKU + 决策标签 + 数量/分摊GMV
        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        leftTitle.Children.Add(new TextBlock
        {
            Text = line.AtomSkuId,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(store, 12.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(line.IsShortageSku == 1 ? p.Bad : p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });
        leftTitle.Children.Add(BuildActionBadge(line.ActionTag, store, p));
        leftTitle.Children.Add(BuildMutedPill(FormatExplodeSource(line.ExplodeSource), store, p));
        if (line.IsGift == 1)
            leftTitle.Children.Add(BuildStatusPill("赠品", store, p));
        top.Children.Add(leftTitle);

        // 区分 BOM 拆解原子行 vs 单品直售行，避免把所属售卖行整行金额误当成单个原子 SKU 金额（防止 N 倍视觉虚增）
        var isExplodedAtom = line.ExplodeSource is "combine" or "kit" or "combine_kit" ||
                             (line.AllocatedGmv.HasValue && line.LineAmount.HasValue &&
                              Math.Abs(line.AllocatedGmv.Value - line.LineAmount.Value) > 0.01m);

        var rightAmountText = isExplodedAtom
            ? (line.AllocatedGmv.HasValue ? $"×{line.AtomQty} · 分摊 ¥{line.AllocatedGmv.Value:0.00}" : $"×{line.AtomQty}")
            : ((line.LinePayAmount ?? line.LineAmount ?? line.AllocatedGmv) is { } directAmt
                ? $"×{line.AtomQty} · ¥{directAmt:0.00}"
                : $"×{line.AtomQty}");

        var qtyGmv = new TextBlock
        {
            Text = rightAmountText,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(store, 11.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(qtyGmv, 1);
        top.Children.Add(qtyGmv);
        stack.Children.Add(top);

        // Row 2: 原子品名 + 来源售卖码/链接ID
        stack.Children.Add(new TextBlock
        {
            Text = $"{line.AtomSkuName ?? "未命名原子件"}" +
                   (string.IsNullOrWhiteSpace(line.SoldSkuId) ? "" : $"  ← 售出：{line.SoldSkuId}") +
                   (string.IsNullOrWhiteSpace(line.ShopItemId) ? "" : $"（链接 {line.ShopItemId}）"),
            FontSize = S(store, 11),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        // Row 2.5 (v4.1): 严格区分原子分摊成本 vs 所属售卖行整行单价/成本
        var costLineParts = new List<string>();
        if (isExplodedAtom)
        {
            if (line.AllocatedCost.HasValue) costLineParts.Add($"原子分摊成本 ¥{line.AllocatedCost.Value:0.00}");
            var parentParts = new List<string>();
            if (line.UnitPrice.HasValue) parentParts.Add($"单价 ¥{line.UnitPrice.Value:0.##}");
            if (line.LineAmount.HasValue) parentParts.Add($"行额 ¥{line.LineAmount.Value:0.00}");
            if (line.LineCostAmount.HasValue) parentParts.Add($"行成本 ¥{line.LineCostAmount.Value:0.00}");
            if (parentParts.Count > 0) costLineParts.Add($"所属售卖行({string.Join(" / ", parentParts)})");
        }
        else
        {
            if (line.UnitPrice.HasValue) costLineParts.Add($"售单价 ¥{line.UnitPrice.Value:0.##}");
            if (line.UnitCost.HasValue) costLineParts.Add($"单位成本 ¥{line.UnitCost.Value:0.####}");
            if (line.LineCostAmount.HasValue) costLineParts.Add($"行成本 ¥{line.LineCostAmount.Value:0.00}");
            else if (line.AllocatedCost.HasValue) costLineParts.Add($"分摊成本 ¥{line.AllocatedCost.Value:0.00}");
        }
        if (!string.IsNullOrWhiteSpace(line.CostTier)) costLineParts.Add($"等级：{ScmDecimalHelper.FormatCostTier(line.CostTier)}");
        if (!string.IsNullOrWhiteSpace(line.CostSource)) costLineParts.Add($"来源：{ScmDecimalHelper.FormatCostSource(line.CostSource)}");
        if (costLineParts.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", costLineParts),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(store, 10.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // Row 3: 实时库存行
        var stockColor = line.DomesticNetQty < 0 ? p.Bad : p.Good;
        var cross = new List<string>();
        if (line.SheinWhOrderable > 0) cross.Add($"希音可调 {line.SheinWhOrderable}");
        if (line.SixianWhOrderable > 0) cross.Add($"泗县可调 {line.SixianWhOrderable}");
        stack.Children.Add(new TextBlock
        {
            Text = $"主仓 {line.MainQty:N0} · 锁单 {line.OrderLock:N0} · 净额 {line.DomesticNetQty:+#,##0;-#,##0;0}" +
                   (cross.Count > 0 ? $" · {string.Join(" / ", cross)}" : "") +
                   (line.RealTurnoverDays7d.HasValue ? $" · 周转 {line.RealTurnoverDays7d.Value:0.#}天" : ""),
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(store, 11),
            Foreground = UiHelpers.Brush(stockColor),
            TextWrapping = TextWrapping.Wrap
        });

        // Row 4: 供应商 + 最新采购/入库摘要
        var supParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(line.EffectiveSupplierName)) supParts.Add($"供应商：{line.EffectiveSupplierName}");
        if (line.LastPurchasePrice.HasValue) supParts.Add($"最新进价 ¥{line.LastPurchasePrice.Value:0.####}");
        if (line.AvgLeadDays180d.HasValue) supParts.Add($"交期 {line.AvgLeadDays180d.Value:0.#}天");
        if (!string.IsNullOrWhiteSpace(line.LatestPoStatus)) supParts.Add($"最近PO状态：{ScmDecimalHelper.FormatPoStatus(line.LatestPoStatus)}");
        if (!string.IsNullOrWhiteSpace(line.LatestPoTrackingNo)) supParts.Add($"运单 {line.LatestPoTrackingNo}");
        if (supParts.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", supParts),
                FontSize = S(store, 10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // Row 5: 下钻按钮条（PO号 / 进仓单号 / SKU 360°）
        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
        if (!string.IsNullOrWhiteSpace(line.LatestPoId) && onOpenPo != null)
        {
            var capPo = line.LatestPoId!;
            btnBar.Children.Add(UiHelpers.QuietButton($"采购单 #{capPo}", p, S(store, 10.5), true, () => onOpenPo(capPo)));
        }
        if (!string.IsNullOrWhiteSpace(line.OpenPoIds) && onOpenPo != null)
        {
            var firstOpen = line.OpenPoIds!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(id => !string.Equals(id, line.LatestPoId, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(firstOpen))
            {
                var capOpen = firstOpen!;
                btnBar.Children.Add(UiHelpers.QuietButton($"在途 PO #{capOpen}", p, S(store, 10.5), false, () => onOpenPo(capOpen)));
            }
        }
        if (!string.IsNullOrWhiteSpace(line.LatestIoId) && onOpenIo != null)
        {
            var capIo = line.LatestIoId!;
            btnBar.Children.Add(UiHelpers.QuietButton($"进仓单 #{capIo}", p, S(store, 10.5), false, () => onOpenIo(capIo)));
        }
        if (onOpenSku != null)
        {
            var capSku = line.AtomSkuId;
            btnBar.Children.Add(UiHelpers.GhostButton("查 SKU 360°", p, S(store, 10.5), () => onOpenSku(capSku)));
        }
        if (btnBar.Children.Count > 0) stack.Children.Add(btnBar);

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 9, 11, 9),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = line.IsShortageSku == 1 ? UiHelpers.Brush(p.Bad, 110) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    /// <summary>v4.1 (4.2B) 单笔订单资金穿透抽屉：并行拉取「店铺实时资金快照 + 单笔订单资金时间轴 + 支付宝账房逐笔流水」。</summary>
    public static async Task ShowOrderFinanceDrawerAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        ScmShopOrderPanoramaRowDto order,
        string shopName)
    {
        if (string.IsNullOrWhiteSpace(order.ShopId) || string.IsNullOrWhiteSpace(order.BizOrderNo)) return;
        var p = store.Settings.CurrentPalette;
        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Padding = new Thickness(4, 18, 4, 18),
            Children =
            {
                new ProgressRing { IsActive = true, Width = 20, Height = 20 },
                new TextBlock
                {
                    Text = $"正在并行穿透订单 {order.BizOrderNo} 的资金时间轴、支付宝账房流水与店铺资金快照…",
                    FontSize = S(store, 12.5),
                    Foreground = UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                }
            }
        });

        var scroll = new ScrollViewer
        {
            Content = body,
            MaxHeight = 580,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var dialog = YongboDialog.Create(
            p, xamlRoot,
            $"订单资金穿透 · {order.BizOrderNo}",
            scroll,
            DialogSize.Wide,
            primaryText: null,
            closeText: "关闭",
            subtitle: $"{shopName}（#{order.ShopId}）· v4.1 时间轴 / 支付宝逐笔流水 / 店铺资金快照",
            icon: "finance",
            scrollable: false);

        var openLedgerAfterClose = false;
        ScmShopFundSnapshotDto? loadedFund = null;

        _ = Task.Run(async () =>
        {
            try
            {
                var fetchAlipay = order.AlipayEnabled != 0;
                var bundle = await store.Api.Scm.GetOrderFinanceBundleAsync(order.ShopId, order.BizOrderNo, fetchAlipay).ConfigureAwait(false);
                loadedFund = bundle.ShopFund;
                UiDispatch.Run(dq, "ScmModals.OrderFinanceLoaded", () =>
                {
                    body.Children.Clear();
                    if (!string.IsNullOrWhiteSpace(bundle.ErrorMessage))
                    {
                        body.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(10, 8, 10, 8),
                            Background = UiHelpers.Brush(p.BadBg),
                            Child = new TextBlock
                            {
                                Text = $"部分资金视图加载受限：{bundle.ErrorMessage}",
                                FontSize = S(store, 11.5),
                                Foreground = UiHelpers.Brush(p.Bad),
                                TextWrapping = TextWrapping.Wrap
                            }
                        });
                    }

                    // ==================== 1. 店铺实时资金快照 (v_shop_fund_snapshot) ====================
                    var fund = bundle.ShopFund;
                    var fundRightHint = fund == null
                        ? shopName
                        : (fund.AlipayEnabled == 1 && !string.IsNullOrWhiteSpace(fund.TotalBalance)
                            ? $"账户总额 {ScmDecimalHelper.FormatExactMoney(fund.TotalBalance)}（可用+冻结）" +
                              (!string.IsNullOrWhiteSpace(fund.BalanceUpdatedAt) ? $" · 更新 {fund.BalanceUpdatedAt}" : "")
                            : (!string.IsNullOrWhiteSpace(fund.BalanceUpdatedAt) ? $"更新 {fund.BalanceUpdatedAt}" : shopName));
                    body.Children.Add(SectionHeader("店铺实时资金快照", fundRightHint, store, p));
                    if (fund == null)
                    {
                        body.Children.Add(EmptyCard("暂未查到该店铺的资金快照数据。", store, p));
                    }
                    else
                    {
                        if (fund.AlipayEnabled == 0)
                        {
                            body.Children.Add(EmptyCard(
                                "该店铺为非支付宝直连渠道（如拼多多/抖店等），平台订单实付已全覆盖，无支付宝余额与担保在途快照；下方仍展示该店真实账期状态与近 30 日风险统计。",
                                store, p));
                        }
                        else
                        {
                            var fundGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
                            fundGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            fundGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            fundGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            fundGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            fundGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                            AddMetric(fundGrid, 0, 0, "可用余额", ScmDecimalHelper.FormatExactMoney(fund.AvailableBalance), p.Good, store, p);
                            AddMetric(fundGrid, 0, 1, "冻结资金", ScmDecimalHelper.FormatExactMoney(fund.FreezeAmount), p.Gold, store, p);
                            AddMetric(fundGrid, 0, 2, "保证金", ScmDecimalHelper.FormatExactMoney(fund.BailBalance), p.Fg, store, p);
                            var transitSub = !string.IsNullOrWhiteSpace(fund.EscrowInTransitOrders)
                                ? $"{ScmDecimalHelper.FormatExactMoney(fund.EscrowInTransitAmount)} ({fund.EscrowInTransitOrders}单)"
                                : ScmDecimalHelper.FormatExactMoney(fund.EscrowInTransitAmount);
                            AddMetric(fundGrid, 0, 3, "担保在途", transitSub, p.AccentFg, store, p);
                            body.Children.Add(fundGrid);
                        }

                        var statusStrip = new Grid { ColumnSpacing = 8 };
                        statusStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        statusStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var metaSp = new StackPanel { Spacing = 4 };
                        var pillRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                        if (fund.AlipayEnabled == 1)
                            pillRow.Children.Add(BuildStatusPill(fund.BalanceCheckOk == 1 ? "余额核平" : "日终待复核", store, p));
                        if (!string.IsNullOrWhiteSpace(fund.CurrentOpenPeriod))
                            pillRow.Children.Add(BuildMutedPill($"开放账期 {fund.CurrentOpenPeriod}", store, p));
                        if (!string.IsNullOrWhiteSpace(fund.LatestClosedPeriod))
                            pillRow.Children.Add(BuildMutedPill($"最近关账 {fund.LatestClosedPeriod}", store, p));
                        metaSp.Children.Add(pillRow);

                        var risk30 = new List<string>();
                        if (ScmDecimalHelper.Parse(fund.LossOrders30d) is > 0) risk30.Add($"近30日亏损单 {fund.LossOrders30d}");
                        if (ScmDecimalHelper.Parse(fund.PenaltyOrders30d) is > 0) risk30.Add($"扣罚 {fund.PenaltyOrders30d}");
                        if (ScmDecimalHelper.Parse(fund.OverdueUnsettled30d) is > 0) risk30.Add($"超期未结 {fund.OverdueUnsettled30d}");
                        if (ScmDecimalHelper.Parse(fund.MissingCostLines30d) is > 0) risk30.Add($"缺成本行 {fund.MissingCostLines30d}");
                        if (risk30.Count > 0)
                        {
                            metaSp.Children.Add(new TextBlock
                            {
                                Text = string.Join(" · ", risk30),
                                FontFamily = FontCatalog.MonospaceFont,
                                FontSize = S(store, 10.5),
                                Foreground = UiHelpers.Brush(p.Muted),
                                TextWrapping = TextWrapping.Wrap
                            });
                        }
                        statusStrip.Children.Add(metaSp);

                        var openLedgerBtn = UiHelpers.QuietButton("查看月度台账利润表", p, S(store, 11), false, () =>
                        {
                            openLedgerAfterClose = true;
                            dialog.Hide();
                        });
                        openLedgerBtn.VerticalAlignment = VerticalAlignment.Center;
                        Grid.SetColumn(openLedgerBtn, 1);
                        statusStrip.Children.Add(openLedgerBtn);

                        body.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(11, 8, 11, 8),
                            Background = UiHelpers.Brush(p.Card),
                            BorderBrush = UiHelpers.Brush(p.Line),
                            BorderThickness = new Thickness(1),
                            Child = statusStrip
                        });
                    }

                    // ==================== 2. 单笔订单资金时间轴 (v_order_timeline) ====================
                    body.Children.Add(SectionHeader("单笔订单资金时间轴", $"{bundle.Timeline.Count} 个事件（按时间正序）", store, p));
                    if (bundle.Timeline.Count == 0)
                    {
                        body.Children.Add(EmptyCard("该订单暂无资金时间轴事件记录。", store, p));
                    }
                    else
                    {
                        var tlList = new StackPanel { Spacing = 0 };
                        for (var i = 0; i < bundle.Timeline.Count; i++)
                        {
                            var ev = bundle.Timeline[i];
                            var deltaVal = ScmDecimalHelper.Parse(ev.AmountDelta);
                            var dotColor = ev.EventCode switch
                            {
                                "receipt" or "sell" or "paid" => p.Good,
                                "cost" or "fee_commission" or "fee_service" or "fee_marketing" or "fee_logistics" or "penalty" or "refund" => p.Bad,
                                "shipped" => p.AccentFg,
                                _ => p.Sub
                            };

                            // 清理标题中的 "0030003|" 编码前缀，保留可读中文
                            var titleText = ev.EventTitle ?? ev.EventCode ?? "事件";
                            var pipeIdx = titleText.IndexOf('|');
                            var bizCodeTag = pipeIdx > 0 ? titleText[..pipeIdx].Trim() : null;
                            if (pipeIdx > 0 && pipeIdx + 1 < titleText.Length)
                                titleText = titleText[(pipeIdx + 1)..].Trim();

                            var rowGrid = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 8, 12, 8) };
                            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var dot = new Border
                            {
                                Width = 8,
                                Height = 8,
                                CornerRadius = new CornerRadius(4),
                                Background = UiHelpers.Brush(dotColor),
                                VerticalAlignment = VerticalAlignment.Top,
                                Margin = new Thickness(2, 5, 0, 0)
                            };
                            rowGrid.Children.Add(dot);

                            var center = new StackPanel { Spacing = 2 };
                            var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                            titleLine.Children.Add(new TextBlock
                            {
                                Text = titleText,
                                FontSize = S(store, 12),
                                FontWeight = FontWeights.SemiBold,
                                Foreground = UiHelpers.Brush(p.Fg),
                                VerticalAlignment = VerticalAlignment.Center
                            });
                            if (!string.IsNullOrWhiteSpace(bizCodeTag))
                                titleLine.Children.Add(BuildMutedPill(bizCodeTag!, store, p));
                            center.Children.Add(titleLine);

                            if (!string.IsNullOrWhiteSpace(ev.EventDetail))
                            {
                                center.Children.Add(new TextBlock
                                {
                                    Text = ev.EventDetail,
                                    FontSize = S(store, 10.5),
                                    Foreground = UiHelpers.Brush(p.Sub),
                                    TextWrapping = TextWrapping.Wrap
                                });
                            }
                            center.Children.Add(new TextBlock
                            {
                                Text = (ev.EventTime ?? "—") + (string.IsNullOrWhiteSpace(ev.RefId) ? "" : $"  ·  单号 {ev.RefId}"),
                                FontFamily = FontCatalog.MonospaceFont,
                                FontSize = S(store, 10),
                                Foreground = UiHelpers.Brush(p.Muted)
                            });
                            Grid.SetColumn(center, 1);
                            rowGrid.Children.Add(center);

                            var right = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                            if (deltaVal.HasValue)
                            {
                                right.Children.Add(new TextBlock
                                {
                                    Text = ScmDecimalHelper.FormatSignedMoney(ev.AmountDelta),
                                    FontFamily = FontCatalog.MonospaceFont,
                                    FontSize = S(store, 12),
                                    FontWeight = FontWeights.Bold,
                                    Foreground = UiHelpers.Brush(deltaVal.Value > 0m ? p.Good : (deltaVal.Value < 0m ? p.Bad : p.Fg)),
                                    HorizontalAlignment = HorizontalAlignment.Right
                                });
                            }
                            if (!string.IsNullOrWhiteSpace(ev.AccountBalanceAfter))
                            {
                                right.Children.Add(new TextBlock
                                {
                                    Text = $"余 {ScmDecimalHelper.FormatExactMoney(ev.AccountBalanceAfter)}",
                                    FontFamily = FontCatalog.MonospaceFont,
                                    FontSize = S(store, 10),
                                    Foreground = UiHelpers.Brush(p.Muted),
                                    HorizontalAlignment = HorizontalAlignment.Right
                                });
                            }
                            Grid.SetColumn(right, 2);
                            rowGrid.Children.Add(right);

                            tlList.Children.Add(new Border
                            {
                                BorderBrush = i < bundle.Timeline.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                                BorderThickness = i < bundle.Timeline.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                                Child = rowGrid
                            });
                        }
                        body.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(10),
                            Background = UiHelpers.Brush(p.Card),
                            BorderBrush = UiHelpers.Brush(p.Line),
                            BorderThickness = new Thickness(1),
                            Child = tlList
                        });
                    }

                    // ==================== 3. 支付宝账房逐笔流水 (v_alipay_flows) ====================
                    body.Children.Add(SectionHeader("支付宝账房逐笔流水",
                        order.AlipayEnabled == 0 ? "非支付宝渠道" : $"{bundle.AlipayFlows.Count} 笔流水", store, p));
                    if (order.AlipayEnabled == 0 || fund?.AlipayEnabled == 0)
                    {
                        body.Children.Add(EmptyCard("拼多多 / 抖店等非支付宝直连渠道无支付宝账房逐笔扣费流水，平台实付已在上方订单卡片全量覆盖。", store, p));
                    }
                    else if (bundle.AlipayFlows.Count == 0)
                    {
                        body.Children.Add(EmptyCard("该订单尚未产生支付宝账房到账或扣费流水（可能尚未确认收货/结算）。", store, p));
                    }
                    else
                    {
                        var flowList = new StackPanel { Spacing = 6 };
                        foreach (var f in bundle.AlipayFlows)
                        {
                            var amtVal = ScmDecimalHelper.Parse(f.TransAmount);
                            var fRow = new Grid { ColumnSpacing = 10 };
                            fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var fLeft = new StackPanel { Spacing = 3 };
                            var fTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                            fTitle.Children.Add(BuildMutedPill(ScmDecimalHelper.FormatFundBucket(f.FundBucket), store, p));
                            if (!string.IsNullOrWhiteSpace(f.BillSource))
                                fTitle.Children.Add(BuildMutedPill(f.BillSource!, store, p));
                            if (f.IsPenalty == 1)
                            {
                                fTitle.Children.Add(new Border
                                {
                                    CornerRadius = new CornerRadius(5),
                                    Padding = new Thickness(6, 2, 6, 2),
                                    Background = UiHelpers.Brush(p.BadBg),
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Child = new TextBlock { Text = "扣罚", FontSize = S(store, 10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Bad) }
                                });
                            }
                            var desc = f.BizDesc ?? f.Type ?? "流水";
                            var pIdx = desc.IndexOf('|');
                            if (pIdx > 0 && pIdx + 1 < desc.Length) desc = desc[(pIdx + 1)..].Trim();
                            fTitle.Children.Add(new TextBlock
                            {
                                Text = desc,
                                FontSize = S(store, 11.5),
                                FontWeight = FontWeights.SemiBold,
                                Foreground = UiHelpers.Brush(p.Fg),
                                VerticalAlignment = VerticalAlignment.Center,
                                TextTrimming = TextTrimming.CharacterEllipsis
                            });
                            fLeft.Children.Add(fTitle);

                            if (!string.IsNullOrWhiteSpace(f.TransMemo))
                            {
                                fLeft.Children.Add(new TextBlock
                                {
                                    Text = f.TransMemo,
                                    FontSize = S(store, 10.5),
                                    Foreground = UiHelpers.Brush(p.Sub),
                                    TextWrapping = TextWrapping.Wrap
                                });
                            }
                            fLeft.Children.Add(new TextBlock
                            {
                                Text = $"{f.TransDt ?? "—"}  ·  流水 {f.AccountLogId}" + (string.IsNullOrWhiteSpace(f.Type) ? "" : $"  ·  {f.Type}"),
                                FontFamily = FontCatalog.MonospaceFont,
                                FontSize = S(store, 10),
                                Foreground = UiHelpers.Brush(p.Muted)
                            });
                            fRow.Children.Add(fLeft);

                            var fRight = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                            fRight.Children.Add(new TextBlock
                            {
                                Text = ScmDecimalHelper.FormatSignedMoney(f.TransAmount),
                                FontFamily = FontCatalog.MonospaceFont,
                                FontSize = S(store, 12.5),
                                FontWeight = FontWeights.Bold,
                                Foreground = UiHelpers.Brush(amtVal.HasValue && amtVal.Value > 0m ? p.Good : p.Bad),
                                HorizontalAlignment = HorizontalAlignment.Right
                            });
                            if (!string.IsNullOrWhiteSpace(f.Balance))
                            {
                                fRight.Children.Add(new TextBlock
                                {
                                    Text = $"账户余额 {ScmDecimalHelper.FormatExactMoney(f.Balance)}",
                                    FontFamily = FontCatalog.MonospaceFont,
                                    FontSize = S(store, 10),
                                    Foreground = UiHelpers.Brush(p.Muted),
                                    HorizontalAlignment = HorizontalAlignment.Right
                                });
                            }
                            Grid.SetColumn(fRight, 1);
                            fRow.Children.Add(fRight);

                            flowList.Children.Add(new Border
                            {
                                CornerRadius = new CornerRadius(9),
                                Padding = new Thickness(11, 8, 11, 8),
                                Background = UiHelpers.Brush(p.Card),
                                BorderBrush = f.IsPenalty == 1 ? UiHelpers.Brush(p.Bad, 130) : UiHelpers.Brush(p.Line),
                                BorderThickness = new Thickness(1),
                                Child = fRow
                            });
                        }
                        body.Children.Add(flowList);
                    }
                });
            }
            catch (Exception ex)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                UiDispatch.Run(dq, "ScmModals.OrderFinanceErr", () =>
                {
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = $"加载订单资金穿透数据失败：{msg}",
                        FontSize = S(store, 12.5),
                        Foreground = UiHelpers.Brush(p.Bad),
                        TextWrapping = TextWrapping.Wrap
                    });
                });
            }
        });

        await dialog.ShowAsync();

        if (openLedgerAfterClose)
        {
            await ShowShopLedgerDialogAsync(
                store, xamlRoot, order.ShopId, shopName,
                preferredPeriod: loadedFund?.CurrentOpenPeriod ?? order.PreferredLedgerPeriod,
                currentOpenPeriod: loadedFund?.CurrentOpenPeriod ?? order.CurrentOpenPeriod,
                latestClosedPeriod: loadedFund?.LatestClosedPeriod ?? order.LatestClosedPeriod);
        }
    }

    /// <summary>月度台账利润表抽屉弹窗（直接对接 /oa-api/orders/ledger，默认切到已出数的开放/关账账期，当月未出数绝不以 0 伪装）。</summary>
    public static async Task ShowShopLedgerDialogAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        string shopId,
        string shopName,
        string? preferredPeriod = null,
        string? currentOpenPeriod = null,
        string? latestClosedPeriod = null)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return;
        var p = store.Settings.CurrentPalette;
        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        // 生成可选自然月（优先含 preferredPeriod / currentOpenPeriod / latestClosedPeriod + 近 4 个自然月）
        var now = DateTime.Now;
        var candidatePeriods = new List<string>();
        void AddPeriod(string? ym)
        {
            if (!string.IsNullOrWhiteSpace(ym) && ym.Length == 7 && !candidatePeriods.Contains(ym))
                candidatePeriods.Add(ym);
        }
        AddPeriod(preferredPeriod);
        AddPeriod(currentOpenPeriod);
        AddPeriod(latestClosedPeriod);
        for (var i = 0; i < 4; i++)
            AddPeriod(new DateTime(now.Year, now.Month, 1).AddMonths(-i).ToString("yyyy-MM"));
        candidatePeriods = candidatePeriods.OrderByDescending(x => x, StringComparer.Ordinal).Take(6).ToList();

        // 遵循业务口径 2：当月刚开月初尚未导完站外账单时，默认优先落到已出数账期（或上月）
        var defaultPeriod = !string.IsNullOrWhiteSpace(preferredPeriod)
            ? preferredPeriod!
            : (!string.IsNullOrWhiteSpace(currentOpenPeriod)
                ? currentOpenPeriod!
                : (!string.IsNullOrWhiteSpace(latestClosedPeriod)
                    ? latestClosedPeriod!
                    : (now.Day <= 12
                        ? new DateTime(now.Year, now.Month, 1).AddMonths(-1).ToString("yyyy-MM")
                        : now.ToString("yyyy-MM"))));
        if (!candidatePeriods.Contains(defaultPeriod))
            candidatePeriods.Insert(0, defaultPeriod);

        var activePeriod = defaultPeriod;
        var periodBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var contentHost = new StackPanel { Spacing = 8 };

        var outer = new StackPanel { Spacing = 10 };
        outer.Children.Add(new TextBlock
        {
            Text = "按「店铺 × 自然月」核算。若当月月初站外账单（快递/推广/代发）尚未导完则显示未出数，可一键切换已出数账期查看。",
            FontSize = S(store, 11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });
        outer.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = periodBar
        });
        outer.Children.Add(new ScrollViewer
        {
            Content = contentHost,
            MaxHeight = 470,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });

        void RebuildPeriodPills(Action<string> onPick)
        {
            periodBar.Children.Clear();
            foreach (var ym in candidatePeriods)
            {
                var cap = ym;
                var suffix = string.Equals(ym, currentOpenPeriod, StringComparison.OrdinalIgnoreCase)
                    ? " · 开放"
                    : (string.Equals(ym, latestClosedPeriod, StringComparison.OrdinalIgnoreCase) ? " · 已关账" : "");
                periodBar.Children.Add(UiHelpers.QuietButton($"{ym}{suffix}", p, S(store, 11),
                    string.Equals(ym, activePeriod, StringComparison.OrdinalIgnoreCase),
                    () => onPick(cap)));
            }
        }

        async Task LoadPeriodAsync(string ym)
        {
            activePeriod = ym;
            UiDispatch.Run(dq, "ScmModals.LedgerLoading", () =>
            {
                RebuildPeriodPills(nextYm => _ = LoadPeriodAsync(nextYm));
                contentHost.Children.Clear();
                contentHost.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Padding = new Thickness(4, 14, 4, 14),
                    Children =
                    {
                        new ProgressRing { IsActive = true, Width = 18, Height = 18 },
                        new TextBlock { Text = $"正在加载 {ym} 账期台账利润表…", FontSize = S(store, 12), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center }
                    }
                });
            });

            if (!DateTime.TryParseExact(ym + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var monthStart))
                return;
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            try
            {
                var res = await store.Api.Dashboard.ListOrderLedgerAsync(
                    monthStart.ToString("yyyy-MM-dd"),
                    monthEnd.ToString("yyyy-MM-dd"),
                    shopId).ConfigureAwait(false);
                var rows = res.Rows ?? [];
                UiDispatch.Run(dq, "ScmModals.LedgerLoaded", () =>
                {
                    contentHost.Children.Clear();
                    if (rows.Count == 0)
                    {
                        contentHost.Children.Add(EmptyCard(
                            $"{ym} 账期尚未出数（站外快递/推广/代发账单可能未导完，系统不以 0 伪装）。请点击上方切换至上一已出数账期。",
                            store, p));
                        return;
                    }

                    var first = rows[0];
                    var stateLabel = ScmDecimalHelper.FormatPeriodState(first.State);
                    var headerLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 2) };
                    headerLine.Children.Add(new TextBlock
                    {
                        Text = $"账期 {first.Period ?? ym}",
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(store, 13),
                        FontWeight = FontWeights.Bold,
                        Foreground = UiHelpers.Brush(p.Fg),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    headerLine.Children.Add(BuildStatusPill(stateLabel, store, p));
                    if (!string.IsNullOrWhiteSpace(first.ComputedAt))
                    {
                        headerLine.Children.Add(new TextBlock
                        {
                            Text = $"核算时间 {first.ComputedAt}",
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(store, 10.5),
                            Foreground = UiHelpers.Brush(p.Muted),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                    }
                    contentHost.Children.Add(headerLine);

                    var listCard = new StackPanel { Spacing = 0 };
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var r = rows[i];
                        var rawVal = ReadJsonDecimal(r.Value);
                        var isNet = (r.Name ?? "").Contains("净利", StringComparison.Ordinal) ||
                                    (r.LineId ?? "").Contains("net_profit", StringComparison.OrdinalIgnoreCase);
                        var valStr = rawVal.HasValue ? $"¥{rawVal.Value:#,##0.00}" : "—（未出数）";
                        var valColor = !rawVal.HasValue
                            ? p.Muted
                            : (isNet ? (rawVal.Value >= 0m ? p.Good : p.Bad) : p.Fg);

                        var rowGrid = new Grid { Padding = new Thickness(12, 8, 12, 8) };
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var nameSp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                        nameSp.Children.Add(new TextBlock
                        {
                            Text = string.IsNullOrWhiteSpace(r.Name) ? (r.LineId ?? "科目") : r.Name,
                            FontSize = S(store, isNet ? 12.5 : 12),
                            FontWeight = isNet ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = UiHelpers.Brush(isNet ? p.Fg : p.Sub)
                        });
                        rowGrid.Children.Add(nameSp);

                        var valTb = new TextBlock
                        {
                            Text = valStr,
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(store, isNet ? 13 : 12),
                            FontWeight = isNet ? FontWeights.Bold : FontWeights.SemiBold,
                            Foreground = UiHelpers.Brush(valColor),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        Grid.SetColumn(valTb, 1);
                        rowGrid.Children.Add(valTb);

                        listCard.Children.Add(new Border
                        {
                            Background = isNet ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                            BorderBrush = i < rows.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                            BorderThickness = i < rows.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                            Child = rowGrid
                        });
                    }

                    contentHost.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = listCard
                    });
                });
            }
            catch (Exception ex)
            {
                var msg = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                UiDispatch.Run(dq, "ScmModals.LedgerErr", () =>
                {
                    contentHost.Children.Clear();
                    contentHost.Children.Add(new TextBlock
                    {
                        Text = $"加载月度台账利润表失败：{msg}",
                        FontSize = S(store, 12),
                        Foreground = UiHelpers.Brush(p.Bad),
                        TextWrapping = TextWrapping.Wrap
                    });
                });
            }
        }

        RebuildPeriodPills(nextYm => _ = LoadPeriodAsync(nextYm));
        var dialog = YongboDialog.Create(
            p, xamlRoot,
            $"月度台账利润表 · {shopName}",
            outer,
            DialogSize.Wide,
            primaryText: null,
            closeText: "关闭",
            subtitle: $"店铺 #{shopId} · v_ledger_statement 实时账期核算",
            icon: "finance",
            scrollable: false);

        _ = LoadPeriodAsync(defaultPeriod);
        await dialog.ShowAsync();
    }

    // ==================== 内部排版小部件 ====================

    private static void AddMetric(Grid grid, int row, int col, string label, string value, RgbColor color, WorkspaceStore store, ThemePalette p)
    {
        var box = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 8, 10, 8),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = label, FontSize = S(store, 10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = value, FontFamily = FontCatalog.MonospaceFont, FontSize = S(store, 12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(color), TextTrimming = TextTrimming.CharacterEllipsis }
                }
            }
        };
        Grid.SetRow(box, row);
        Grid.SetColumn(box, col);
        grid.Children.Add(box);
    }

    private static Grid SectionHeader(string title, string count, WorkspaceStore store, ThemePalette p)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        g.Children.Add(new TextBlock { Text = title, FontSize = S(store, 12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        g.Children.Add(new TextBlock { Text = count, FontFamily = FontCatalog.MonospaceFont, FontSize = S(store, 11), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    private static Border EmptyCard(string text, WorkspaceStore store, ThemePalette p) => new()
    {
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(12, 10, 12, 10),
        Background = UiHelpers.Brush(p.Card),
        BorderBrush = UiHelpers.Brush(p.Line),
        BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = text, FontSize = S(store, 12), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap }
    };

    private static Border BuildStatusPill(string text, WorkspaceStore store, ThemePalette p)
    {
        var label = ScmDecimalHelper.FormatPoStatus(text);
        var color = label switch
        {
            "已完成" or "已审核" or "已确认" or "余额核平" or "已关账" => p.Good,
            "待审核" or "部分入库" or "日终待复核" or "开放账期" => p.Gold,
            "已取消" or "已作废" => p.Bad,
            _ => p.AccentFg
        };
        return new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            Background = UiHelpers.Brush(color, (byte)(p.IsDark ? 36 : 24)),
            BorderBrush = UiHelpers.Brush(color, 110),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = label, FontSize = S(store, 10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(color) }
        };
    }

    private static Border BuildMutedPill(string text, WorkspaceStore store, ThemePalette p) => new()
    {
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(7, 2, 7, 2),
        Background = UiHelpers.Brush(p.Feed),
        BorderBrush = UiHelpers.Brush(p.Line),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = S(store, 10), Foreground = UiHelpers.Brush(p.Muted) }
    };

    private static Border BuildActionBadge(string? code, WorkspaceStore store, ThemePalette p)
    {
        var meta = ScmActionTagCatalog.Resolve(code);
        var color = meta.Tone switch
        {
            ScmTagTone.Danger => p.Bad,
            ScmTagTone.Warn => p.Gold,
            ScmTagTone.Good => p.Good,
            ScmTagTone.Accent => p.AccentFg,
            _ => p.Sub
        };
        return new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            Background = UiHelpers.Brush(color, (byte)(p.IsDark ? 36 : 24)),
            BorderBrush = UiHelpers.Brush(color, 110),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = meta.ShortLabel, FontSize = S(store, 10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(color) }
        };
    }

    private static string FormatExplodeSource(string? source) => source switch
    {
        "direct" => "单品直售",
        "combine" => "组合拆解",
        "kit" => "材料包拆解",
        "combine_kit" => "二级拆解",
        _ => string.IsNullOrWhiteSpace(source) ? "明细" : source
    };

    private static string ShortDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        return raw.Length >= 10 ? raw[..10] : raw;
    }

    private static decimal? ReadJsonDecimal(System.Text.Json.JsonElement? el)
    {
        if (el is not { } v) return null;
        return v.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Number => v.TryGetDecimal(out var d) ? d : null,
            System.Text.Json.JsonValueKind.String => ScmDecimalHelper.Parse(v.GetString()),
            _ => null
        };
    }
}
