using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 供应链 360° 右侧实时检查器（单 SKU 4 路并行下钻 + 供应商在途 PO + 订单级 BOM 溯源宽弹窗）。
/// </summary>
public sealed partial class SupplyChainView
{
    private int _skuMaterialThumbGeneration;
    private CancellationTokenSource? _skuMaterialThumbCts;

    private void BuildInspectorPane(ThemePalette p)
    {
        _inspectorRoot.Children.Clear();
        PopulateInspectorContent(_inspectorRoot, p);
    }

    private void PopulateInspectorContent(StackPanel host, ThemePalette p)
    {
        CancelSkuMaterialThumb();
        if (!string.IsNullOrWhiteSpace(_store.ScmSelectedPoId))
        {
            BuildPurchaseOrderInspector(host, _store.ScmSelectedPoId!, p);
            return;
        }

        if (_store.ScmSelectedSupplier is { } sup)
        {
            BuildSupplierInspector(host, sup, p);
            return;
        }

        if (string.IsNullOrWhiteSpace(_store.ScmSelectedSkuId))
        {
            host.Children.Add(new TextBlock
            {
                Text = "供应链 v4.0 全链路检查器",
                FontSize = S(14.5),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg)
            });
            host.Children.Add(new TextBlock
            {
                Text = "点击左侧任意行，右侧即时展开对应层级的全链路详情：\n• 实时订单 → 售出链接 / 物理原子 SKU / 库存 / 采购与进仓摘要（快照自动回退 0 延迟实时）\n• 采购单 → 单头、全量商品明细与进出仓财务核销进度\n• 单品 SKU → 11 仓分布（含箔类仓标注）、在途 PO、历史入库价、ZH BOM 与组合装\n• 供应商 → 绩效指标与全部未完结在途 PO（点击单号直达完整 PO 详情）",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = S(20)
            });
            return;
        }

        BuildSkuInspector(host, _store.ScmSelectedSkuId!, p);
    }

    private void BuildOrderInspector(StackPanel host, ScmShopOrderPanoramaRowDto ord, ThemePalette p)
    {
        var head = new StackPanel { Spacing = 6 };
        var topRow = new Grid { ColumnSpacing = 8 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(new TextBlock
        {
            Text = ord.BizOrderNo,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(14),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            IsTextSelectionEnabled = true,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(ord.WorstActionTag))
        {
            var badge = BuildActionTagBadge(ord.WorstActionTag, p);
            Grid.SetColumn(badge, 1);
            topRow.Children.Add(badge);
        }
        head.Children.Add(topRow);

        var shopDisplay = string.IsNullOrWhiteSpace(ord.ShopName) ? _store.ResolveShopName(ord.ShopId) : ord.ShopName;
        head.Children.Add(new TextBlock
        {
            Text = $"{shopDisplay} · {ord.Platform ?? "—"} · {ScmDecimalHelper.FormatOrderStatus(ord.OrderStatus)} · {ord.OrderTime ?? "—"}",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        actions.Children.Add(UiHelpers.QuietButton("复制订单号", p, S(11), false, () => CopyText(ord.BizOrderNo, "订单号")));
        if (XamlRoot != null)
        {
            actions.Children.Add(UiHelpers.QuietButton("宽屏穿透", p, S(11), true,
                () => _ = SupplyChainModals.ShowOrderScmDetailDialogAsync(_store, XamlRoot, ord.ShopId, ord.BizOrderNo, shopDisplay)));
        }
        head.Children.Add(actions);
        host.Children.Add(head);

        var srcLabel = string.Equals(_store.ScmSelectedOrderSource, "live", StringComparison.OrdinalIgnoreCase)
            ? "0 延迟实时视图"
            : (!string.IsNullOrWhiteSpace(_store.ScmSelectedOrderSource) ? "5 分钟全景快照" : "拉取中…");
        host.Children.Add(InspectorSectionTitle($"订单全链路明细（{srcLabel}）", $"{_store.ScmSelectedOrderLines.Count} 行", p));

        if (!string.IsNullOrWhiteSpace(_store.ScmOrderDetailError))
        {
            host.Children.Add(InspectorMutedHint($"加载失败：{_store.ScmOrderDetailError}", p));
            return;
        }
        if (_store.ScmOrderDetailLoading && _store.ScmSelectedOrderLines.Count == 0)
        {
            host.Children.Add(BuildLoadingHint("正在穿透订单商品 → 原子 SKU → 实时库存 → 采购/进仓…", p));
            return;
        }
        if (_store.ScmSelectedOrderLines.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("暂无可展开的商品/原子 SKU 明细。", p));
            return;
        }

        var stack = new StackPanel { Spacing = 6 };
        foreach (var line in _store.ScmSelectedOrderLines)
        {
            stack.Children.Add(SupplyChainModals.BuildOrderDetailLineCard(
                line, _store, p,
                onOpenPo: poId => OpenPoDetailModal(poId),
                onOpenIo: ioId => OpenInoutItemsModal(sku: null, ioId: ioId),
                onOpenSku: sku => OnPickSku(sku)));
        }
        host.Children.Add(stack);

        if (_store.ScmSelectedOrderHasMore)
        {
            host.Children.Add(UiHelpers.QuietButton(
                _store.ScmOrderDetailLoading ? "加载中…" : "加载更多订单明细",
                p, S(11.5), false, () => _ = _store.LoadMoreScmOrderDetailAsync()));
        }
    }

    private void BuildPurchaseOrderInspector(StackPanel host, string poId, ThemePalette p)
    {
        if (_store.ScmPoDetailLoading && _store.ScmSelectedPoDetail == null)
        {
            host.Children.Add(BuildLoadingHint($"正在加载采购单 #{poId} 完整详情…", p));
            return;
        }
        if (!string.IsNullOrWhiteSpace(_store.ScmPoDetailError))
        {
            host.Children.Add(InspectorMutedHint($"加载采购单 #{poId} 失败：{_store.ScmPoDetailError}", p));
            return;
        }
        if (_store.ScmSelectedPoDetail == null)
        {
            host.Children.Add(InspectorMutedHint("暂无采购单详情数据。", p));
            return;
        }

        if (XamlRoot != null)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            bar.Children.Add(UiHelpers.QuietButton("宽屏展开详情", p, S(11), true, () => OpenPoDetailModal(poId)));
            host.Children.Add(bar);
        }

        SupplyChainModals.RenderPurchaseOrderDetailContent(
            host, _store, _store.ScmSelectedPoDetail, p,
            onOpenInoutItems: ioId => OpenInoutItemsModal(sku: null, ioId: ioId),
            onSelectSku: sku => OnPickSku(sku));
    }

    private void OpenPoDetailModal(string poId)
    {
        if (XamlRoot == null || string.IsNullOrWhiteSpace(poId)) return;
        _ = SupplyChainModals.ShowPurchaseOrderDetailAsync(_store, XamlRoot, poId, onPickSku: sku => OnPickSku(sku));
    }

    private void OpenInoutItemsModal(string? sku, string? ioId)
    {
        if (XamlRoot == null) return;
        _ = SupplyChainModals.ShowInoutItemsDialogAsync(_store, XamlRoot, sku: sku, ioId: ioId);
    }

    private void BuildSkuInspector(StackPanel host, string skuId, ThemePalette p)
    {
        var summary = _store.ScmSelectedSkuSummary;
        var shopSum = _store.ScmSelectedShopSkuSummary;
        var bottleSum = _store.ScmSelectedBottleneckSummary;
        var listingSum = _store.ScmSelectedListingSummary;
        var skuName = summary?.SkuName ?? shopSum?.SkuName ?? bottleSum?.SkuName ?? listingSum?.AtomSkuName ?? "";
        var actionTag = summary?.ActionTag ?? shopSum?.ActionTag ?? listingSum?.ActionTag;
        var openPoIds = summary?.OpenPoIds ?? shopSum?.OpenPoIds ?? listingSum?.OpenPoIds;
        var supplierName = summary?.EffectiveSupplierName ?? shopSum?.EffectiveSupplierName ?? bottleSum?.SupplierName ?? listingSum?.EffectiveSupplierName;

        // Header
        var head = new StackPanel { Spacing = 6 };
        var topRow = new Grid { ColumnSpacing = 8 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(new TextBlock
        {
            Text = skuId,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(15.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            IsTextSelectionEnabled = true,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(actionTag))
        {
            var badge = BuildActionTagBadge(actionTag, p);
            Grid.SetColumn(badge, 1);
            topRow.Children.Add(badge);
        }
        head.Children.Add(topRow);

        if (!string.IsNullOrWhiteSpace(skuName))
        {
            head.Children.Add(new TextBlock
            {
                Text = skuName,
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(actionTag))
        {
            var meta = ScmActionTagCatalog.Resolve(actionTag);
            if (!string.IsNullOrWhiteSpace(meta.Hint))
            {
                head.Children.Add(new TextBlock
                {
                    Text = meta.Hint,
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(ResolveToneColor(meta.Tone, p)),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        // 快捷动作条（打通全链路：库存 / 历史入库价 / 订单 BOM / 宝贝链接 / 关联订单）
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
        actions.Children.Add(UiHelpers.QuietButton("复制 SKU", p, S(11), false, () => CopyText(skuId, "SKU")));
        actions.Children.Add(UiHelpers.QuietButton("历史入库价", p, S(11), false, () => OpenInoutItemsModal(sku: skuId, ioId: null)));
        actions.Children.Add(UiHelpers.QuietButton("订单 BOM", p, S(11), true, () => _ = OpenExplodedLinesDialogAsync(skuId)));
        head.Children.Add(actions);

        var chainActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        chainActions.Children.Add(UiHelpers.GhostButton("查关联宝贝链接 ›", p, S(10.5), () => _store.OpenScmWithFilter(query: skuId, tab: "listings")));
        chainActions.Children.Add(UiHelpers.GhostButton("查近 7 天涉单订单 ›", p, S(10.5), () => _store.OpenOrdersScmChain(query: skuId, days: 7)));
        head.Children.Add(chainActions);
        if (!string.IsNullOrWhiteSpace(openPoIds) || !string.IsNullOrWhiteSpace(listingSum?.LatestPoId))
        {
            var poActionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (!string.IsNullOrWhiteSpace(openPoIds))
                poActionRow.Children.Add(UiHelpers.GhostButton("复制在途 PO 号", p, S(10.5), () => CopyText(openPoIds!, "在途 PO")));
            if (!string.IsNullOrWhiteSpace(listingSum?.LatestPoId))
            {
                var capPo = listingSum!.LatestPoId!;
                poActionRow.Children.Add(UiHelpers.GhostButton($"查看最近 PO #{capPo}", p, S(10.5), () => OpenPoDetailModal(capPo)));
            }
            if (!string.IsNullOrWhiteSpace(listingSum?.LatestIoId))
            {
                var capIo = listingSum!.LatestIoId!;
                poActionRow.Children.Add(UiHelpers.GhostButton($"进仓单 #{capIo}", p, S(10.5), () => OpenInoutItemsModal(sku: null, ioId: capIo)));
            }
            head.Children.Add(poActionRow);
        }
        var crossModule = BuildSkuCrossModuleBar(summary, skuId, p);
        if (crossModule != null) host.Children.Add(crossModule);
        host.Children.Add(head);

        // 核心指标卡（如果有摘要）
        if (summary != null || shopSum != null || bottleSum != null || listingSum != null)
        {
            var netQty = summary?.DomesticNetQty ?? shopSum?.DomesticNetQty ?? bottleSum?.DomesticNetQty ?? listingSum?.DomesticNetQty ?? 0;
            var shein = summary?.SheinWhOrderable ?? shopSum?.SheinWhOrderable ?? listingSum?.SheinWhOrderable ?? 0;
            var sixian = summary?.SixianWhOrderable ?? shopSum?.SixianWhOrderable ?? listingSum?.SixianWhOrderable ?? 0;
            var qty7 = summary?.RealTotalQty7d ?? shopSum?.Qty7d ?? bottleSum?.Demand7dTotal ?? listingSum?.AtomQty7d ?? 0;
            var turnover = summary?.RealTurnoverDays7d ?? shopSum?.RealTurnoverDays7d ?? bottleSum?.TurnoverDays7d ?? listingSum?.RealTurnoverDays7d;
            var canCost = _store.CanViewCostData;
            var lastPrice = canCost ? (summary?.LastPurchasePrice ?? listingSum?.LastPurchasePrice) : null;

            var kpiGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kpiGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            kpiGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var t0 = InspectorTile("国内主仓净额", netQty.ToString("+#,##0;-#,##0;0"), netQty < 0 ? p.Bad : p.Fg, p);
            var t1 = InspectorTile("希音 / 泗县可售", $"{shein:N0} / {sixian:N0}", shein > 0 || sixian > 0 ? p.AccentFg : p.Sub, p);
            var t2 = InspectorTile("7日消耗 · 周转", $"{qty7:N0}件 · {(turnover.HasValue ? $"{turnover.Value:0.#}天" : "—")}", p.Fg, p);
            var priceText = !canCost
                ? "—"
                : lastPrice.HasValue
                    ? $"¥{lastPrice.Value:0.####}" + (summary?.PriceChangePctVs90d.HasValue == true ? $" ({summary.PriceChangePctVs90d.Value:+0.#;-0.#;0}%)" : "")
                    : (summary?.InventoryValueCny.HasValue == true ? FormatCompactYuan(summary.InventoryValueCny.Value) : "—");
            var t3 = InspectorTile(canCost && !lastPrice.HasValue ? "库存估值" : "最新采购价", priceText, p.Fg, p);

            Grid.SetColumn(t0, 0); Grid.SetRow(t0, 0);
            Grid.SetColumn(t1, 1); Grid.SetRow(t1, 0);
            Grid.SetColumn(t2, 0); Grid.SetRow(t2, 1);
            Grid.SetColumn(t3, 1); Grid.SetRow(t3, 1);
            kpiGrid.Children.Add(t0);
            kpiGrid.Children.Add(t1);
            kpiGrid.Children.Add(t2);
            kpiGrid.Children.Add(t3);
            host.Children.Add(kpiGrid);

            var supHint = string.IsNullOrWhiteSpace(supplierName) || supplierName == "无供应商"
                ? "无供应商（近 2 年无采购入库，建议在聚水潭补挂默认供应商）"
                : $"有效供应商：{supplierName}";
            host.Children.Add(new TextBlock { Text = supHint, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap });
        }

        if (_store.ScmDetailLoading)
        {
            host.Children.Add(BuildLoadingHint("正在并行加载 11 仓分布、在途 PO、材料包 BOM 与组合装…", p));
            return;
        }

        var detail = _store.ScmSelectedSkuDetail;
        if (detail == null) return;
        if (!string.IsNullOrWhiteSpace(detail.ErrorMessage))
            host.Children.Add(UiHelpers.Card(new TextBlock { Text = $"部分明细读取失败：{detail.ErrorMessage}", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap }, p, new Thickness(10), 8));

        // 1) 11 仓实时库存分布
        host.Children.Add(InspectorSectionTitle("11 仓实时分布", $"{detail.Warehouses.Count} 仓", p));
        if (detail.Warehouses.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("暂无多仓库存记录。", p));
        }
        else
        {
            var whStack = new StackPanel { Spacing = 6 };
            foreach (var w in detail.Warehouses)
            {
                var box = new StackPanel { Spacing = 3 };
                var top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.Children.Add(new TextBlock { Text = w.WmsCoName, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var qtyTb = RightMono($"可用 {w.OrderAble:N0}", w.OrderAble < 0 ? p.Bad : p.Good, bold: true);
                Grid.SetColumn(qtyTb, 1);
                top.Children.Add(qtyTb);
                box.Children.Add(top);

                box.Children.Add(new TextBlock
                {
                    Text = $"在库 {w.Qty:N0} · 锁定 {w.OrderLock:N0} · 采购在途 {w.PurchaseQty:N0} · 调拨 {w.AllocateQty:N0}" + (w.DefectiveQty > 0 ? $" · 次品 {w.DefectiveQty:N0}" : ""),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextWrapping = TextWrapping.Wrap
                });

                if (w.IsFoilWarehouse)
                {
                    box.Children.Add(new TextBlock
                    {
                        Text = "※ 箔类仓按单张计数，已从库存资金估值中自动剔除",
                        FontSize = S(10.5),
                        Foreground = UiHelpers.Brush(p.Gold),
                        TextWrapping = TextWrapping.Wrap
                    });
                }
                whStack.Children.Add(UiHelpers.Card(box, p, new Thickness(10, 8, 10, 8), 8));
            }
            host.Children.Add(whStack);
        }

        // 2) 未完结在途 PO 单明细
        host.Children.Add(InspectorSectionTitle("在途未完结 PO 单", $"{detail.OpenPos.Count} 单", p));
        if (detail.OpenPos.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("当前无在途未完结采购单。", p));
        }
        else
        {
            var poStack = new StackPanel { Spacing = 6 };
            foreach (var po in detail.OpenPos)
            {
                poStack.Children.Add(BuildPoLineCard(po, showSku: false, p));
            }
            host.Children.Add(poStack);
        }

        // 3) 影响的材料包 (ZH) 清单
        host.Children.Add(InspectorSectionTitle("关联材料包 (ZH) BOM", $"{detail.Boms.Count} 项", p));
        if (detail.Boms.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("未作为子料关联到启用材料包。", p));
        }
        else
        {
            var bomStack = new StackPanel { Spacing = 4 };
            foreach (var b in detail.Boms.Take(20))
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = new StackPanel { Spacing = 1 };
                left.Children.Add(new TextBlock { Text = b.ParentSkuId, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                left.Children.Add(new TextBlock { Text = b.ParentName, FontSize = S(11), Foreground = UiHelpers.Brush(p.Sub), TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(left);
                var qty = RightMono($"×{b.RmQty:0.##}", p.AccentFg, bold: true);
                Grid.SetColumn(qty, 1);
                row.Children.Add(qty);
                bomStack.Children.Add(UiHelpers.Card(row, p, new Thickness(10, 7, 10, 7), 8));
            }
            if (detail.Boms.Count > 20)
                bomStack.Children.Add(InspectorMutedHint($"还有 {detail.Boms.Count - 20} 个关联材料包未展开。", p));
            host.Children.Add(bomStack);
        }

        // 4) 关联的组合装清单
        host.Children.Add(InspectorSectionTitle("关联组合装清单", $"{detail.Combinations.Count} 项", p));
        if (detail.Combinations.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("暂无关联组合装。", p));
        }
        else
        {
            var cbStack = new StackPanel { Spacing = 4 };
            foreach (var c in detail.Combinations.Take(20))
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = c.CombineSkuId, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var qty = RightMono($"×{c.PerUnit:0.##}", p.Sub);
                Grid.SetColumn(qty, 1);
                row.Children.Add(qty);
                cbStack.Children.Add(UiHelpers.Card(row, p, new Thickness(10, 7, 10, 7), 8));
            }
            if (detail.Combinations.Count > 20)
                cbStack.Children.Add(InspectorMutedHint($"还有 {detail.Combinations.Count - 20} 个关联组合装未展开。", p));
            host.Children.Add(cbStack);
        }
    }

    private void BuildSupplierInspector(StackPanel host, ScmSupplier360RowDto sup, ThemePalette p)
    {
        host.Children.Add(new TextBlock
        {
            Text = sup.SupplierName,
            FontSize = S(15.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        host.Children.Add(new TextBlock
        {
            Text = $"ID {sup.SupplierId} · {sup.GroupName ?? "默认分组"} · {sup.PayMethod ?? "未设结算方式"} · 最近入库 {sup.LastInDate ?? "—"}",
            FontSize = S(11),
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });

        var kpi = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        kpi.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kpi.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kpi.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        kpi.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var t0 = InspectorTile("下游 30日 GMV", sup.DownstreamGmv30d.HasValue ? FormatCompactYuan(sup.DownstreamGmv30d.Value) : "—", p.Fg, p);
        var t1 = InspectorTile("下游毛利 / 毛利率", sup.DownstreamGrossProfit30d.HasValue ? $"{FormatCompactYuan(sup.DownstreamGrossProfit30d.Value)} ({sup.DownstreamMarginPct30d:0.#}%)" : "—", p.AccentFg, p);
        var t2 = InspectorTile("180日均交期 / 90日退货", $"{(sup.AvgLeadDays180d.HasValue ? $"{sup.AvgLeadDays180d.Value:0.#}天" : "—")} · {(sup.ReturnRate90dPct.HasValue ? $"{sup.ReturnRate90dPct.Value:0.#}%" : "—")}", p.Fg, p);
        var t3 = InspectorTile("紧急缺货 / 滞销款数", $"缺 {sup.UrgentShortageSkus} · 滞 {sup.OverstockSkus}", sup.UrgentShortageSkus > 0 ? p.Bad : p.Good, p);
        Grid.SetColumn(t0, 0); Grid.SetRow(t0, 0);
        Grid.SetColumn(t1, 1); Grid.SetRow(t1, 0);
        Grid.SetColumn(t2, 0); Grid.SetRow(t2, 1);
        Grid.SetColumn(t3, 1); Grid.SetRow(t3, 1);
        kpi.Children.Add(t0); kpi.Children.Add(t1); kpi.Children.Add(t2); kpi.Children.Add(t3);
        host.Children.Add(kpi);

        if (!_store.ScmPoAdminForbidden && !string.IsNullOrWhiteSpace(sup.SupplierName))
        {
            var supPoBtn = UiHelpers.QuietButton("在采购单中心查看该供应商全部 PO ›", p, S(11.5), true, () => _store.OpenScmSupplierPurchaseOrders(sup.SupplierName));
            supPoBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            host.Children.Add(supPoBtn);
        }

        host.Children.Add(InspectorSectionTitle("该供应商在途未完结 PO 单", $"{_store.ScmSelectedSupplierPos.Count} 单", p));
        if (_store.ScmSupplierDetailLoading)
        {
            host.Children.Add(BuildLoadingHint("正在查询该供应商在途 PO 单…", p));
            return;
        }
        if (_store.ScmSelectedSupplierPos.Count == 0)
        {
            host.Children.Add(InspectorMutedHint("当前无未完结在途 PO 单。", p));
            return;
        }
        var stack = new StackPanel { Spacing = 6 };
        foreach (var po in _store.ScmSelectedSupplierPos)
            stack.Children.Add(BuildPoLineCard(po, showSku: true, p));
        host.Children.Add(stack);
    }

    private FrameworkElement BuildPoLineCard(ScmOpenPoLineRowDto po, bool showSku, ThemePalette p)
    {
        var box = new StackPanel { Spacing = 3 };
        var top = new Grid { ColumnSpacing = 6 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var capPoId = po.PoId.ToString();
        var idBtn = UiHelpers.GhostButton($"PO #{capPoId}" + (showSku && !string.IsNullOrWhiteSpace(po.SkuId) ? $" · {po.SkuId}" : "") + " ›", p, S(11.5), () => OpenPoDetailModal(capPoId));
        idBtn.Padding = new Thickness(4, 1, 4, 1);
        idBtn.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(idBtn);

        var daysTb = RightMono($"在途 {po.OpenDays} 天", po.OpenDays >= 10 ? p.Bad : p.Gold, bold: po.OpenDays >= 10);
        Grid.SetColumn(daysTb, 1);
        top.Children.Add(daysTb);
        box.Children.Add(top);

        box.Children.Add(new TextBlock
        {
            Text = $"未入库 {po.RemainQty:N0} / 下单 {po.OrderQty:N0}（已入 {po.InQty:N0}）" + (po.CostPrice.HasValue && _store.CanViewCostData ? $" · 单价 ¥{po.CostPrice.Value:0.##}" : ""),
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(10.5),
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        box.Children.Add(new TextBlock
        {
            Text = $"{po.SellerName ?? "—"} · 采购员 {po.PurchaserName ?? "—"} · 目标仓 {po.WmsName ?? "—"}",
            FontSize = S(10.5),
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });
        return UiHelpers.Card(box, p, new Thickness(10, 8, 10, 8), 8);
    }

    /// <summary>订单级 BOM 展开溯源弹窗（按需懒加载重视图 /oa-api/scm/exploded-lines，统一走 YongboDialog Wide）。</summary>
    private async Task OpenExplodedLinesDialogAsync(string skuId)
    {
        if (XamlRoot == null) return;
        var p = _store.Settings.CurrentPalette;
        var fromDate = DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd");
        var toDate = DateTime.Now.ToString("yyyy-MM-dd");

        var content = new StackPanel { Spacing = 8 };
        var status = new TextBlock { Text = $"正在溯源 {skuId} 近 7 天订单级 BOM 展开明细（{fromDate} ~ {toDate}）…", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) };
        content.Children.Add(status);
        var listHost = new StackPanel { Spacing = 6 };
        content.Children.Add(listHost);

        var dlg = YongboDialog.Create(
            p,
            XamlRoot,
            $"订单级 BOM 溯源 · {skuId}",
            content,
            DialogSize.Wide,
            closeText: "关闭",
            subtitle: $"时间窗 {fromDate} 至 {toDate}（默认展示最近 50 条展开明细）",
            icon: "list");

        _ = Task.Run(async () =>
        {
            try
            {
                var res = await _store.Api.Scm.ListExplodedLinesAsync(fromDate, toDate, sku: skuId, shopId: _store.SelectedShopId, limit: 50).ConfigureAwait(false);
                UiDispatch.Run(_dq, "ScmExplodedDialog.Render", () =>
                {
                    status.Text = res.Rows.Count == 0
                        ? "近 7 天未查询到该原子 SKU 的订单展开记录。"
                        : $"共加载 {res.Rows.Count} 条订单展开明细{(res.HasMore ? "（仅展示前 50 条）" : "")}：";
                    foreach (var row in res.Rows)
                    {
                        var grid = MakeCols([1.5, 1.3, 1.4, 0.85, 0.9]);
                        var c0 = new StackPanel { Spacing = 1 };
                        c0.Children.Add(new TextBlock { Text = row.OrderId, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), IsTextSelectionEnabled = true });
                        c0.Children.Add(new TextBlock { Text = row.OrderTime ?? "—", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10), Foreground = UiHelpers.Brush(p.Muted) });
                        grid.Children.Add(c0);

                        var c1 = new StackPanel { Spacing = 1 };
                        c1.Children.Add(new TextBlock { Text = _store.ResolveShopName(row.ShopId ?? ""), FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                        c1.Children.Add(new TextBlock { Text = ScmActionTagCatalog.ExplodeSourceLabel(row.ExplodeSource), FontSize = S(10), Foreground = UiHelpers.Brush(p.AccentFg) });
                        Grid.SetColumn(c1, 1); grid.Children.Add(c1);

                        var c2 = new TextBlock { Text = $"售出码: {row.SoldSkuId}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Sub), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                        Grid.SetColumn(c2, 2); grid.Children.Add(c2);

                        var c3 = RightMono($"×{row.AtomQty:0.##}", p.Fg, bold: true); Grid.SetColumn(c3, 3); grid.Children.Add(c3);
                        var c4 = RightMono(row.AllocatedGmv.HasValue ? $"¥{row.AllocatedGmv.Value:0.##}" : "—", p.Sub); Grid.SetColumn(c4, 4); grid.Children.Add(c4);

                        listHost.Children.Add(UiHelpers.Card(grid, p, new Thickness(10, 7, 10, 7), 8));
                    }
                });
            }
            catch (Exception ex)
            {
                UiDispatch.Run(_dq, "ScmExplodedDialog.Err", () =>
                {
                    status.Text = "加载失败：" + (ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message);
                    status.Foreground = UiHelpers.Brush(p.Bad);
                });
            }
        });

        await YongboDialog.ShowAsync(dlg);
    }

    /// <summary>窄屏下以 YongboDialog(Wide) 弹出完整详情检查器。</summary>
    private async Task ShowCompactInspectorDialogAsync(string title)
    {
        if (XamlRoot == null) return;
        var p = _store.Settings.CurrentPalette;
        var host = new StackPanel { Spacing = 10 };
        PopulateInspectorContent(host, p);

        void RefreshDialog() => UiDispatch.Run(_dq, "ScmCompactDialog.Refresh", () =>
        {
            host.Children.Clear();
            PopulateInspectorContent(host, p);
        });

        _store.ScmDetailChanged += RefreshDialog;
        try
        {
            var dlg = YongboDialog.Create(p, XamlRoot, title, host, DialogSize.Wide, closeText: "关闭", icon: "box");
            await YongboDialog.ShowAsync(dlg);
        }
        finally
        {
            _store.ScmDetailChanged -= RefreshDialog;
        }
    }

    private Border InspectorTile(string label, string value, RgbColor valueColor, ThemePalette p)
    {
        var box = new StackPanel { Spacing = 3 };
        box.Children.Add(new TextBlock { Text = label, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
        box.Children.Add(new TextBlock { Text = value, FontFamily = FontCatalog.MonospaceFont, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(valueColor), TextTrimming = TextTrimming.CharacterEllipsis });
        return UiHelpers.Card(box, p, new Thickness(10, 8, 10, 8), 9);
    }

    private FrameworkElement InspectorSectionTitle(string title, string count, ThemePalette p)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = title, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var cnt = new TextBlock { Text = count, FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(cnt, 1);
        g.Children.Add(cnt);
        return g;
    }

    private TextBlock InspectorMutedHint(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = S(11.5),
        Foreground = UiHelpers.Brush(p.Muted),
        Margin = new Thickness(2, 0, 0, 4)
    };

    private FrameworkElement? BuildSkuCrossModuleBar(ScmSku360RowDto? sku, string skuId, ThemePalette p)
    {
        var canMaterials = _store.HasAppAccess(AppGrantCodes.MaterialLibrary);
        var canDesign = _store.HasAppAccess(AppGrantCodes.DesignTasks);
        if (!canMaterials && !canDesign) return null;

        var skuCode = !string.IsNullOrWhiteSpace(sku?.SkuId) ? sku!.SkuId : skuId;
        var bar = new Grid { ColumnSpacing = 10 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var thumb = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(8),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = SkuThumbPlaceholder(p)
        };
        bar.Children.Add(thumb);

        var actions = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(new TextBlock
        {
            Text = "SKU 跨模块联动",
            FontSize = S(11),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Muted)
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (canMaterials)
        {
            var capSku = skuCode;
            buttons.Children.Add(UiHelpers.QuietButton("查看成品素材", p, S(11), false, () => _store.OpenMaterialLibraryForSku(capSku)));
        }
        if (canDesign)
            buttons.Children.Add(UiHelpers.QuietButton("设计任务", p, S(11), false, () => _store.OpenModule(OaModule.Tasks)));
        actions.Children.Add(buttons);
        Grid.SetColumn(actions, 1);
        bar.Children.Add(actions);

        BeginSkuMaterialThumb(skuCode, thumb, p);
        return bar;
    }

    private void CancelSkuMaterialThumb()
    {
        Interlocked.Increment(ref _skuMaterialThumbGeneration);
        _skuMaterialThumbCts?.Cancel();
        _skuMaterialThumbCts = null;
    }

    private void BeginSkuMaterialThumb(string skuId, Border host, ThemePalette p)
    {
        var generation = Interlocked.Increment(ref _skuMaterialThumbGeneration);
        _skuMaterialThumbCts?.Cancel();
        var cts = new CancellationTokenSource();
        _skuMaterialThumbCts = cts;
        var ct = cts.Token;
        var cacheKey = $"scm_sku_thumb:{skuId}";

        if (LocalMediaCache.TryGetMemoryThumb(cacheKey, out var memoryBytes) && memoryBytes is { Length: > 0 })
        {
            host.Child = UiHelpers.BuildRemoteImageOrFallback(memoryBytes, () => SkuThumbPlaceholder(p));
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                byte[]? bytes = null;
                if (LocalMediaCache.TryGetThumb(cacheKey, out var cached) && cached is { Length: > 0 })
                {
                    bytes = cached;
                }
                else
                {
                    var page = await _store.Api.Resources.ListResourceGroupsAsync(q: skuId, page: 1, pageSize: 1, ct: ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || generation != Volatile.Read(ref _skuMaterialThumbGeneration)) return;
                    var assetId = PickSkuPreviewAssetId(page?.Items?.FirstOrDefault(g =>
                            string.Equals(g.SkuCode, skuId, StringComparison.OrdinalIgnoreCase))
                        ?? page?.Items?.FirstOrDefault());
                    if (assetId is not > 0) return;

                    var preview = await _store.Api.Resources.GetTaskAssetPreviewAsync(assetId.Value, "preview", ct).ConfigureAwait(false);
                    var url = preview?.DownloadUrl;
                    if (string.IsNullOrWhiteSpace(url) || ct.IsCancellationRequested || generation != Volatile.Read(ref _skuMaterialThumbGeneration))
                        return;

                    var downloaded = await _store.Api.Transfer.DownloadPreviewImageBytesAsync(url, ct: ct).ConfigureAwait(false);
                    if (downloaded.Length == 0 || ct.IsCancellationRequested || generation != Volatile.Read(ref _skuMaterialThumbGeneration))
                        return;
                    LocalMediaCache.PutThumb(cacheKey, downloaded);
                    bytes = downloaded;
                }

                if (bytes == null || ct.IsCancellationRequested || generation != Volatile.Read(ref _skuMaterialThumbGeneration))
                    return;
                var paint = bytes;
                UiDispatch.Run(_dq, "ScmSkuThumb", () =>
                {
                    if (ct.IsCancellationRequested || generation != _skuMaterialThumbGeneration) return;
                    if (!string.Equals(_store.ScmSelectedSkuId, skuId, StringComparison.OrdinalIgnoreCase)) return;
                    host.Child = UiHelpers.BuildRemoteImageOrFallback(paint, () => SkuThumbPlaceholder(p));
                });
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch { }
        });
    }

    private static long? PickSkuPreviewAssetId(TaskAssetGroupDto? group)
    {
        var rev = group?.FinalizedRevision ?? group?.WorkingRevision;
        if (rev == null) return null;
        var items = rev.Items ?? [];
        var image = items
            .Where(item => item.TaskAssetId > 0 && IsPreviewImageItem(item))
            .OrderBy(item => item.SortOrder)
            .FirstOrDefault();
        if (image != null) return image.TaskAssetId;
        var any = items.Where(item => item.TaskAssetId > 0).OrderBy(item => item.SortOrder).FirstOrDefault();
        if (any != null) return any.TaskAssetId;
        return rev.SourceTaskAssetId is > 0 ? rev.SourceTaskAssetId : null;
    }

    private static bool IsPreviewImageItem(TaskAssetGroupRevisionItemDto item)
    {
        var mime = item.File?.MimeType;
        if (!string.IsNullOrWhiteSpace(mime) && mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return true;
        var name = item.File?.FileName ?? item.ItemName ?? "";
        var ext = Path.GetExtension(name);
        return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
    }

    private static FrameworkElement SkuThumbPlaceholder(ThemePalette p)
    {
        var icon = UiHelpers.Icon("img", 18, UiHelpers.Brush(p.Muted));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }
}
