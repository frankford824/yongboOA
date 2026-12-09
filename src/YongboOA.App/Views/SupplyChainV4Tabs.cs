using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 供应链 v3.1 & v4.0 新增 3 张主列表（partial 拆分，保持主视图清爽）：
/// - BuildShopOrdersTable: 店铺实时订单供应链全景列表 (/oa-api/scm/shop-orders)
/// - BuildListingLinksTable: 店铺在售宝贝链接穿透 (/oa-api/scm/listing-links)
/// - BuildPurchaseOrderListTable: 采购单分页中心 (/oa-api/scm/purchase-order-list)
/// </summary>
public sealed partial class SupplyChainView
{
    // ==================== Tab A: 店铺实时订单全链路 ====================

    private FrameworkElement BuildShopOrdersTable(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("平台订单 / 店铺 / 商品", 2.35, false), ("风险标签", 1.05, false), ("状态 / 时间", 1.0, false), ("原子SKU / 缺口", 1.15, true), ("关联采购 / 运单", 1.25, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmShopOrders.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在查询店铺实时订单供应链全景（每 5 分钟原子刷新）…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }
        if (_store.ScmShopOrders.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前时间范围与筛选条件下暂无匹配订单。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmShopOrders.Count; i++)
        {
            var r = _store.ScmShopOrders[i];
            var selected = string.Equals(_store.ScmSelectedOrder?.BizOrderNo, r.BizOrderNo, StringComparison.OrdinalIgnoreCase);
            var grid = MakeCols([2.35, 1.05, 1.0, 1.15, 1.25]);

            // Col 0: 订单号 + 店铺 + 代表商品名
            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col0.Children.Add(new TextBlock
            {
                Text = r.BizOrderNo,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var shopName = string.IsNullOrWhiteSpace(r.ShopName) ? _store.ResolveShopName(r.ShopId) : r.ShopName;
            col0.Children.Add(new TextBlock
            {
                Text = $"{shopName} · {r.Platform ?? "—"}",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col0.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.RepProductName) ? (r.SoldSkuIds ?? "—") : r.RepProductName,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(col0);

            // Col 1: worst_action_tag
            var badge = BuildActionTagBadge(r.WorstActionTag, p);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 1);
            grid.Children.Add(badge);

            // Col 2: 状态 + 下单时间
            var col2 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var statusStr = ScmDecimalHelper.FormatOrderStatus(r.OrderStatus);
            col2.Children.Add(new TextBlock
            {
                Text = statusStr,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(r.OrderStatus is "WaitConfirm" or "Delivering" or "Question" ? p.Gold : p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var shortTime = !string.IsNullOrWhiteSpace(r.OrderTime) && r.OrderTime!.Length >= 16 ? r.OrderTime[5..16] : (r.OrderTime ?? "—");
            col2.Children.Add(new TextBlock
            {
                Text = shortTime,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col2, 2);
            grid.Children.Add(col2);

            // Col 3: 原子SKU数 + 最低净额/缺货数
            var col3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col3.Children.Add(new TextBlock
            {
                Text = r.HasShortageSku == 1
                    ? $"缺 {r.ShortageSkuCount}/{r.AtomSkuCount} 款"
                    : $"{r.AtomSkuCount} 款原子SKU",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = r.HasShortageSku == 1 ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(r.HasShortageSku == 1 ? p.Bad : p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var transferHint = (r.CanTransferFromShein == 1 ? "希音可调 " : "") + (r.CanTransferFromSixian == 1 ? "泗县可调" : "");
            col3.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrWhiteSpace(transferHint)
                    ? transferHint.Trim()
                    : $"最低净额 {r.MinDomesticNetQty:+#,##0;-#,##0;0}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(!string.IsNullOrWhiteSpace(transferHint) ? p.AccentFg : (r.MinDomesticNetQty < 0 ? p.Bad : p.Muted)),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            // Col 4: 在途/最近 PO + 运单
            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var poTop = r.OpenPoCount > 0
                ? $"在途 {r.OpenPoCount} 单"
                : (!string.IsNullOrWhiteSpace(r.LatestPoIds) ? $"最近PO {FirstToken(r.LatestPoIds)}" : "—");
            col4.Children.Add(new TextBlock
            {
                Text = poTop,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = r.OpenPoCount > 0 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(r.OpenPoCount > 0 ? p.Good : p.Sub),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var subPo = !string.IsNullOrWhiteSpace(r.LatestPoTrackingNos)
                ? $"运单 {FirstToken(r.LatestPoTrackingNos)}"
                : (!string.IsNullOrWhiteSpace(r.LatestPoStatuses) ? ScmDecimalHelper.FormatPoStatus(r.LatestPoStatuses) : (r.HasBomExploded == 1 ? "已BOM拆解" : "单品直售"));
            col4.Children.Add(new TextBlock
            {
                Text = subPo,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            var captured = r;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmShopOrders.Count - 1, p, () => OnPickOrder(captured)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    // ==================== Tab B: 店铺在售宝贝链接穿透 ====================

    private FrameworkElement BuildListingLinksTable(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("宝贝链接 / 售出码 / 店铺", 2.25, false), ("穿透原子 SKU", 1.5, false), ("决策标签", 1.05, false), ("7日 / 30日GMV", 1.15, true), ("主仓净额 / 在途", 1.15, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmListingLinks.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在加载店铺在售宝贝链接穿透视图…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }
        if (_store.ScmListingLinks.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前筛选条件下暂无匹配在售宝贝链接。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmListingLinks.Count; i++)
        {
            var r = _store.ScmListingLinks[i];
            var selected = string.Equals(_store.ScmSelectedSkuId, r.AtomSkuId, StringComparison.OrdinalIgnoreCase)
                           && _store.ScmSelectedListingSummary == r;
            var grid = MakeCols([2.25, 1.5, 1.05, 1.15, 1.15]);

            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col0.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.SoldProductName) ? (r.SoldSkuId ?? "—") : r.SoldProductName,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var shopDisplay = string.IsNullOrWhiteSpace(r.ShopName) ? _store.ResolveShopName(r.ShopId) : r.ShopName;
            col0.Children.Add(new TextBlock
            {
                Text = $"{shopDisplay} · {(string.IsNullOrWhiteSpace(r.ShopItemId) ? "线下/无链接ID" : $"链接 {r.ShopItemId}")}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col0.Children.Add(new TextBlock
            {
                Text = $"售出码：{r.SoldSkuId ?? "—"} · 30日 {r.OrderCount30d}单",
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(col0);

            var col1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col1.Children.Add(new TextBlock
            {
                Text = r.AtomSkuId,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(r.IsShortageSku == 1 ? p.Bad : p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col1.Children.Add(new TextBlock
            {
                Text = r.AtomSkuName ?? "—",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col1.Children.Add(new TextBlock
            {
                Text = $"{(r.EffectiveSupplierName ?? "无供应商")} · 7日耗 {r.AtomQty7d:N0}",
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col1, 1);
            grid.Children.Add(col1);

            var badge = BuildActionTagBadge(r.ActionTag, p);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            var col3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col3.Children.Add(new TextBlock
            {
                Text = r.Gmv30d.HasValue ? FormatCompactYuan(r.Gmv30d.Value) : "—",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col3.Children.Add(new TextBlock
            {
                Text = r.GrossMarginPct30d.HasValue
                    ? $"毛利{r.GrossMarginPct30d.Value:0.#}% · 7日{(r.Gmv7d.HasValue ? FormatCompactYuan(r.Gmv7d.Value) : "—")}"
                    : (r.Gmv7d.HasValue ? $"7日 {FormatCompactYuan(r.Gmv7d.Value)}" : "—"),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col4.Children.Add(new TextBlock
            {
                Text = r.DomesticNetQty.ToString("+#,##0;-#,##0;0"),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(r.DomesticNetQty < 0 ? p.Bad : p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var poSub = r.OpenPoCount > 0
                ? $"在途 {r.OpenPoQty:N0} ({r.OpenPoCount}单)"
                : (!string.IsNullOrWhiteSpace(r.LatestPoId) ? $"最近PO #{r.LatestPoId}" : $"主仓 {r.MainQty:N0}");
            col4.Children.Add(new TextBlock
            {
                Text = poSub,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(r.OpenPoCount > 0 ? p.Good : p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            var captured = r;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmListingLinks.Count - 1, p, () => OnPickSku(captured.AtomSkuId, listingSummary: captured)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    // ==================== Tab C: 采购单分页中心 (v3.1 + v4.0) ====================

    private FrameworkElement BuildPurchaseOrderListTable(ThemePalette p)
    {
        var table = new StackPanel();
        table.Children.Add(BuildTableHeader(
            [("采购单号 / 供应商 / 备注", 2.3, false), ("状态 / 类型", 1.0, false), ("采购员 / 目标仓", 1.15, false), ("采购数量 / 在途", 1.1, true), ("采购金额 / 物流", 1.25, true)],
            p));

        if (_store.ScmIsLoadingTab && _store.ScmPurchaseOrders.Count == 0)
        {
            table.Children.Add(BuildLoadingHint("正在查询采购单分页列表（支持单号、供应商、运单号与采购员筛选）…", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }
        if (_store.ScmPurchaseOrders.Count == 0)
        {
            table.Children.Add(BuildEmptyHint("当前日期与筛选条件下暂无采购单。", p));
            return UiHelpers.Card(table, p, new Thickness(0), 14);
        }

        for (var i = 0; i < _store.ScmPurchaseOrders.Count; i++)
        {
            var r = _store.ScmPurchaseOrders[i];
            var selected = string.Equals(_store.ScmSelectedPoId, r.PoId, StringComparison.OrdinalIgnoreCase);
            var grid = MakeCols([2.3, 1.0, 1.15, 1.1, 1.25]);

            var col0 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var poTime = !string.IsNullOrWhiteSpace(r.PoDate) && r.PoDate!.Length >= 16 ? r.PoDate[5..16] : (r.PoDate ?? "—");
            col0.Children.Add(new TextBlock
            {
                Text = $"PO #{r.PoId}  ·  {poTime}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col0.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.SellerName) ? "未关联供应商" : r.SellerName,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(r.Remark))
            {
                col0.Children.Add(new TextBlock
                {
                    Text = r.Remark,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            grid.Children.Add(col0);

            var col1 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var statusLabel = ScmDecimalHelper.FormatPoStatus(r.Status);
            var stColor = statusLabel switch
            {
                "已完成" or "已确认" or "已审核" => p.Good,
                "待审核" or "部分入库" => p.Gold,
                "已作废" => p.Bad,
                _ => p.Muted
            };
            col1.Children.Add(new TextBlock
            {
                Text = statusLabel,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(stColor),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var typeLabel = ScmDecimalHelper.FormatPoType(r.PoType);
            col1.Children.Add(new TextBlock
            {
                Text = $"{typeLabel}{(string.IsNullOrWhiteSpace(r.ItemType) ? "" : $" · {r.ItemType}")}",
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col1, 1);
            grid.Children.Add(col1);

            var col2 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col2.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.PurchaserName) ? "—" : r.PurchaserName,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col2.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(r.WmsName) ? "—" : r.WmsName,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col2, 2);
            grid.Children.Add(col2);

            var col3 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col3.Children.Add(new TextBlock
            {
                Text = $"{ScmDecimalHelper.FormatQty(r.TotalQty)} 件 ({r.ItemCount}款)",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col3.Children.Add(new TextBlock
            {
                Text = $"已入 {ScmDecimalHelper.FormatQty(r.InQty)} · 在途 {ScmDecimalHelper.FormatQty(r.OnRoadQty)}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col3, 3);
            grid.Children.Add(col3);

            var col4 = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col4.Children.Add(new TextBlock
            {
                Text = ScmDecimalHelper.FormatMoney(r.TotalAmount),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var logiText = !string.IsNullOrWhiteSpace(r.TrackingNo)
                ? $"{r.LogisticsCompany} {r.TrackingNo}".Trim()
                : "点击展开完整明细 ›";
            col4.Children.Add(new TextBlock
            {
                Text = logiText,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(!string.IsNullOrWhiteSpace(r.TrackingNo) ? p.AccentFg : p.Muted),
                TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(col4, 4);
            grid.Children.Add(col4);

            var capturedPoId = r.PoId;
            table.Children.Add(WrapInteractiveRow(grid, selected, i < _store.ScmPurchaseOrders.Count - 1, p, () => OnPickPurchaseOrder(capturedPoId)));
        }

        return UiHelpers.Card(table, p, new Thickness(0), 14);
    }

    private static string FirstToken(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return "";
        var idx = csv.IndexOf(',');
        return idx > 0 ? csv[..idx].Trim() : csv.Trim();
    }
}
