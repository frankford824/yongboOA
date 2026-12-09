using System.Globalization;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

// ==================== 供应链 360° 全景数据开放 DTO（12 视图全量对齐 /oa-api/scm/*） ====================

/// <summary>1. /oa-api/scm/overview（v_scm_dashboard_overview）</summary>
public sealed class ScmOverviewRowDto
{
    [JsonPropertyName("metric_group")] public string MetricGroup { get; set; } = "";
    [JsonPropertyName("bucket_key")] public string BucketKey { get; set; } = "";
    [JsonPropertyName("sku_count")] public long SkuCount { get; set; }
    [JsonPropertyName("order_row_count")] public long OrderRowCount { get; set; }
    [JsonPropertyName("gmv_30d")] public decimal? Gmv30d { get; set; }
    [JsonPropertyName("cost_30d")] public decimal? Cost30d { get; set; }
    [JsonPropertyName("gross_profit_30d")] public decimal? GrossProfit30d { get; set; }
    [JsonPropertyName("inventory_value_cny")] public decimal? InventoryValueCny { get; set; }
    [JsonPropertyName("open_po_amount_cny")] public decimal? OpenPoAmountCny { get; set; }
    [JsonPropertyName("linked_gmv_30d")] public decimal? LinkedGmv30d { get; set; }
    [JsonPropertyName("linked_gmv_pct_30d")] public double? LinkedGmvPct30d { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }
}

/// <summary>2. /oa-api/scm/freshness（v_scm_freshness）</summary>
public sealed class ScmFreshnessRowDto
{
    [JsonPropertyName("domain")] public string Domain { get; set; } = "";
    [JsonPropertyName("generation")] public long Generation { get; set; }
    [JsonPropertyName("published_at")] public string? PublishedAt { get; set; }
}

/// <summary>3. /oa-api/scm/skus（v_sku_360）</summary>
public sealed class ScmSku360RowDto
{
    [JsonPropertyName("action_tag")] public string ActionTag { get; set; } = "";
    [JsonPropertyName("sku_id")] public string SkuId { get; set; } = "";
    [JsonPropertyName("i_id")] public string? IId { get; set; }
    [JsonPropertyName("sku_name")] public string SkuName { get; set; } = "";
    [JsonPropertyName("vc_name")] public string? VcName { get; set; }
    [JsonPropertyName("sku_class")] public string? SkuClass { get; set; }

    // 销量与毛利（敏感成本/毛利列无权时由后端省略，保持可空）
    [JsonPropertyName("real_direct_qty_7d")] public long RealDirectQty7d { get; set; }
    [JsonPropertyName("real_combine_qty_7d")] public long RealCombineQty7d { get; set; }
    [JsonPropertyName("real_kit_qty_7d")] public long RealKitQty7d { get; set; }
    [JsonPropertyName("real_total_qty_7d")] public long RealTotalQty7d { get; set; }
    [JsonPropertyName("real_total_qty_30d")] public long RealTotalQty30d { get; set; }
    [JsonPropertyName("real_gmv_30d")] public decimal? RealGmv30d { get; set; }
    [JsonPropertyName("real_cost_30d")] public decimal? RealCost30d { get; set; }
    [JsonPropertyName("real_gross_profit_30d")] public decimal? RealGrossProfit30d { get; set; }
    [JsonPropertyName("real_gross_margin_pct_30d")] public double? RealGrossMarginPct30d { get; set; }

    // 多仓库存与资金估值
    [JsonPropertyName("main_qty")] public long MainQty { get; set; }
    [JsonPropertyName("order_lock")] public long OrderLock { get; set; }
    [JsonPropertyName("domestic_net_qty")] public long DomesticNetQty { get; set; }
    [JsonPropertyName("shein_wh_orderable")] public long SheinWhOrderable { get; set; }
    [JsonPropertyName("sixian_wh_orderable")] public long SixianWhOrderable { get; set; }
    [JsonPropertyName("foil_wh_qty")] public long FoilWhQty { get; set; }
    [JsonPropertyName("all_wh_total_qty")] public long AllWhTotalQty { get; set; }
    [JsonPropertyName("inventory_value_cny")] public decimal? InventoryValueCny { get; set; }

    // 采购、供应商与在途 PO
    [JsonPropertyName("effective_supplier_id")] public long? EffectiveSupplierId { get; set; }
    [JsonPropertyName("effective_supplier_name")] public string? EffectiveSupplierName { get; set; }
    [JsonPropertyName("last_purchase_price")] public decimal? LastPurchasePrice { get; set; }
    [JsonPropertyName("avg_purchase_price_90d")] public decimal? AvgPurchasePrice90d { get; set; }
    [JsonPropertyName("price_change_pct_vs_90d")] public double? PriceChangePctVs90d { get; set; }
    [JsonPropertyName("avg_lead_days_180d")] public double? AvgLeadDays180d { get; set; }
    [JsonPropertyName("open_po_count")] public long OpenPoCount { get; set; }
    [JsonPropertyName("open_po_qty")] public long OpenPoQty { get; set; }
    [JsonPropertyName("open_po_ids")] public string? OpenPoIds { get; set; }
    [JsonPropertyName("real_turnover_days_7d")] public double? RealTurnoverDays7d { get; set; }
    [JsonPropertyName("kit_count")] public long KitCount { get; set; }
    [JsonPropertyName("combine_parent_count")] public long CombineParentCount { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }
}

/// <summary>4. /oa-api/scm/suppliers（v_supplier_360）</summary>
public sealed class ScmSupplier360RowDto
{
    [JsonPropertyName("supplier_id")] public long SupplierId { get; set; }
    [JsonPropertyName("supplier_name")] public string SupplierName { get; set; } = "";
    [JsonPropertyName("group_name")] public string? GroupName { get; set; }
    [JsonPropertyName("pay_method")] public string? PayMethod { get; set; }
    [JsonPropertyName("purchased_skus_365d")] public long PurchasedSkus365d { get; set; }
    [JsonPropertyName("purchase_amount_90d")] public decimal? PurchaseAmount90d { get; set; }
    [JsonPropertyName("purchase_amount_365d")] public decimal? PurchaseAmount365d { get; set; }
    [JsonPropertyName("return_rate_90d_pct")] public double? ReturnRate90dPct { get; set; }
    [JsonPropertyName("avg_lead_days_180d")] public double? AvgLeadDays180d { get; set; }
    [JsonPropertyName("open_po_count")] public long OpenPoCount { get; set; }
    [JsonPropertyName("open_po_qty")] public long OpenPoQty { get; set; }
    [JsonPropertyName("open_po_amount")] public decimal? OpenPoAmount { get; set; }
    [JsonPropertyName("last_in_date")] public string? LastInDate { get; set; }
    [JsonPropertyName("linked_sku_count")] public long LinkedSkuCount { get; set; }
    [JsonPropertyName("active_sold_skus_30d")] public long ActiveSoldSkus30d { get; set; }
    [JsonPropertyName("inventory_value_cny")] public decimal? InventoryValueCny { get; set; }
    [JsonPropertyName("downstream_gmv_30d")] public decimal? DownstreamGmv30d { get; set; }
    [JsonPropertyName("downstream_cost_30d")] public decimal? DownstreamCost30d { get; set; }
    [JsonPropertyName("downstream_gross_profit_30d")] public decimal? DownstreamGrossProfit30d { get; set; }
    [JsonPropertyName("downstream_margin_pct_30d")] public double? DownstreamMarginPct30d { get; set; }
    [JsonPropertyName("urgent_shortage_skus")] public long UrgentShortageSkus { get; set; }
    [JsonPropertyName("overstock_skus")] public long OverstockSkus { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }
}

/// <summary>5. /oa-api/scm/shop-skus（v_scm_shop_sku_30d）</summary>
public sealed class ScmShopSkuRowDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("primary_person_id")] public string? PrimaryPersonId { get; set; }
    [JsonPropertyName("atom_sku_id")] public string AtomSkuId { get; set; } = "";
    [JsonPropertyName("sku_name")] public string SkuName { get; set; } = "";
    [JsonPropertyName("action_tag")] public string ActionTag { get; set; } = "";
    [JsonPropertyName("qty_7d")] public long Qty7d { get; set; }
    [JsonPropertyName("qty_30d")] public long Qty30d { get; set; }
    [JsonPropertyName("gmv_7d")] public decimal? Gmv7d { get; set; }
    [JsonPropertyName("gmv_30d")] public decimal? Gmv30d { get; set; }
    [JsonPropertyName("cost_30d")] public decimal? Cost30d { get; set; }
    [JsonPropertyName("gross_profit_30d")] public decimal? GrossProfit30d { get; set; }
    [JsonPropertyName("gross_margin_pct_30d")] public double? GrossMarginPct30d { get; set; }
    [JsonPropertyName("order_count_30d")] public long OrderCount30d { get; set; }
    [JsonPropertyName("main_qty")] public long MainQty { get; set; }
    [JsonPropertyName("domestic_net_qty")] public long DomesticNetQty { get; set; }
    [JsonPropertyName("shein_wh_orderable")] public long SheinWhOrderable { get; set; }
    [JsonPropertyName("sixian_wh_orderable")] public long SixianWhOrderable { get; set; }
    [JsonPropertyName("open_po_qty")] public long OpenPoQty { get; set; }
    [JsonPropertyName("open_po_ids")] public string? OpenPoIds { get; set; }
    [JsonPropertyName("real_turnover_days_7d")] public double? RealTurnoverDays7d { get; set; }
    [JsonPropertyName("effective_supplier_name")] public string? EffectiveSupplierName { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }
}

/// <summary>6. /oa-api/scm/bottlenecks（v_scm_kit_bottleneck）</summary>
public sealed class ScmBottleneckRowDto
{
    [JsonPropertyName("sku_id")] public string SkuId { get; set; } = "";
    [JsonPropertyName("sku_name")] public string SkuName { get; set; } = "";
    [JsonPropertyName("kit_count")] public long KitCount { get; set; }
    [JsonPropertyName("demand_7d_total")] public long Demand7dTotal { get; set; }
    [JsonPropertyName("main_qty")] public long MainQty { get; set; }
    [JsonPropertyName("domestic_net_qty")] public long DomesticNetQty { get; set; }
    [JsonPropertyName("purchase_qty")] public long PurchaseQty { get; set; }
    [JsonPropertyName("turnover_days_7d")] public double? TurnoverDays7d { get; set; }
    [JsonPropertyName("supplier_name")] public string? SupplierName { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }
}

/// <summary>7. /oa-api/scm/warehouses?sku=...（v_scm_wh_inventory）</summary>
public sealed class ScmWarehouseRowDto
{
    [JsonPropertyName("sku_id")] public string SkuId { get; set; } = "";
    [JsonPropertyName("wms_co_id")] public long WmsCoId { get; set; }
    [JsonPropertyName("wms_co_name")] public string WmsCoName { get; set; } = "";
    [JsonPropertyName("qty")] public long Qty { get; set; }
    [JsonPropertyName("order_lock")] public long OrderLock { get; set; }
    [JsonPropertyName("order_able")] public long OrderAble { get; set; }
    [JsonPropertyName("purchase_qty")] public long PurchaseQty { get; set; }
    [JsonPropertyName("in_qty")] public long InQty { get; set; }
    [JsonPropertyName("allocate_qty")] public long AllocateQty { get; set; }
    [JsonPropertyName("defective_qty")] public long DefectiveQty { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }

    /// <summary>箔类仓（wms_co_id = 12259763）按张计数，已从库存资金估值中排除。</summary>
    public bool IsFoilWarehouse => WmsCoId == 12259763;
}

/// <summary>8. /oa-api/scm/purchase-orders?sku=... 或 supplier_id=...（v_scm_open_po_line）</summary>
public sealed class ScmOpenPoLineRowDto
{
    [JsonPropertyName("po_id")] public long PoId { get; set; }
    [JsonPropertyName("po_type")] public string? PoType { get; set; }
    [JsonPropertyName("po_date")] public string? PoDate { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("sku_id")] public string? SkuId { get; set; }
    [JsonPropertyName("seller_id")] public long? SellerId { get; set; }
    [JsonPropertyName("seller_name")] public string? SellerName { get; set; }
    [JsonPropertyName("purchaser_name")] public string? PurchaserName { get; set; }
    [JsonPropertyName("wms_name")] public string? WmsName { get; set; }
    [JsonPropertyName("order_qty")] public long OrderQty { get; set; }
    [JsonPropertyName("in_qty")] public long InQty { get; set; }
    [JsonPropertyName("remain_qty")] public long RemainQty { get; set; }
    [JsonPropertyName("cost_price")] public decimal? CostPrice { get; set; }
    [JsonPropertyName("cost_amount")] public decimal? CostAmount { get; set; }
    [JsonPropertyName("open_days")] public int OpenDays { get; set; }
}

/// <summary>9. /oa-api/scm/bom?sku=...（v_scm_manufacture_bom）</summary>
public sealed class ScmBomRowDto
{
    [JsonPropertyName("parent_sku_id")] public string ParentSkuId { get; set; } = "";
    [JsonPropertyName("parent_name")] public string ParentName { get; set; } = "";
    [JsonPropertyName("component_sku_id")] public string ComponentSkuId { get; set; } = "";
    [JsonPropertyName("component_name")] public string? ComponentName { get; set; }
    [JsonPropertyName("rm_qty")] public decimal RmQty { get; set; }
    [JsonPropertyName("unit_price")] public decimal? UnitPrice { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }
}

/// <summary>10. /oa-api/scm/combinations?sku=...（v_scm_combine_sku_item）</summary>
public sealed class ScmCombinationRowDto
{
    [JsonPropertyName("combine_sku_id")] public string CombineSkuId { get; set; } = "";
    [JsonPropertyName("src_sku_id")] public string SrcSkuId { get; set; } = "";
    [JsonPropertyName("src_name")] public string? SrcName { get; set; }
    [JsonPropertyName("per_unit")] public decimal PerUnit { get; set; }
    [JsonPropertyName("enabled")] public int Enabled { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }
}

/// <summary>11. /oa-api/scm/allocations?from=...&amp;to=...（v_scm_allocate）</summary>
public sealed class ScmAllocationRowDto
{
    [JsonPropertyName("io_id")] public long IoId { get; set; }
    [JsonPropertyName("link_io_id")] public long? LinkIoId { get; set; }
    [JsonPropertyName("io_date")] public string? IoDate { get; set; }
    [JsonPropertyName("direction")] public string Direction { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("wms_co_id")] public long? WmsCoId { get; set; }
    [JsonPropertyName("wms_co_name")] public string? WmsCoName { get; set; }
    [JsonPropertyName("warehouse")] public string? Warehouse { get; set; }
    [JsonPropertyName("link_warehouse")] public string? LinkWarehouse { get; set; }
    [JsonPropertyName("total_sku_ids")] public long TotalSkuIds { get; set; }
    [JsonPropertyName("total_qty")] public long TotalQty { get; set; }
    [JsonPropertyName("total_amount")] public decimal? TotalAmount { get; set; }
    [JsonPropertyName("synced_at")] public string? SyncedAt { get; set; }
}

/// <summary>12. /oa-api/scm/exploded-lines?from=...&amp;to=...&amp;sku=...（v_order_line_bom_exploded）</summary>
public sealed class ScmExplodedLineRowDto
{
    [JsonPropertyName("order_id")] public string OrderId { get; set; } = "";
    [JsonPropertyName("sub_order_id")] public string? SubOrderId { get; set; }
    [JsonPropertyName("order_time")] public string? OrderTime { get; set; }
    [JsonPropertyName("shop_id")] public string? ShopId { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("sold_sku_id")] public string SoldSkuId { get; set; } = "";
    [JsonPropertyName("atom_sku_id")] public string AtomSkuId { get; set; } = "";
    [JsonPropertyName("explode_source")] public string ExplodeSource { get; set; } = "";
    [JsonPropertyName("atom_qty")] public decimal AtomQty { get; set; }
    [JsonPropertyName("allocated_gmv")] public decimal? AllocatedGmv { get; set; }
    [JsonPropertyName("allocated_cost")] public decimal? AllocatedCost { get; set; }
}

/// <summary>单 SKU 右侧检查器聚合快照（4 路并行查询结果）。</summary>
public sealed record ScmSkuDetailBundle(
    string SkuId,
    IReadOnlyList<ScmWarehouseRowDto> Warehouses,
    IReadOnlyList<ScmOpenPoLineRowDto> OpenPos,
    IReadOnlyList<ScmBomRowDto> Boms,
    IReadOnlyList<ScmCombinationRowDto> Combinations,
    string? ErrorMessage = null);

public enum ScmTagTone
{
    Danger,
    Warn,
    Good,
    Accent,
    Neutral
}

public sealed record ScmActionTagMeta(
    string Code,
    string Label,
    string ShortLabel,
    string Hint,
    ScmTagTone Tone,
    bool IsPrimaryAction);

/// <summary>供应链 360° 决策标签字典（含线上 shop-skus 的 UNLINKED 与未知枚举兜底）。</summary>
public static class ScmActionTagCatalog
{
    public static readonly IReadOnlyList<ScmActionTagMeta> Ordered =
    [
        new("TRANSFER_SHEIN", "优先希音仓调拨", "希音调拨", "国内主仓净额 < 0 且外贸希音仓可售 > 0，优先建跨仓调拨单", ScmTagTone.Danger, true),
        new("TRANSFER_SIXIAN", "优先泗县仓调拨", "泗县调拨", "国内主仓净额 < 0 且泗县仓可售 > 0，优先跨仓调拨", ScmTagTone.Danger, true),
        new("EXPEDITE_PO", "催在途采购单", "催在途PO", "国内主仓净额 < 0 且已有在途 PO，直接拿 PO 单号催供应商", ScmTagTone.Danger, true),
        new("URGENT_REORDER", "紧急补货下单", "紧急补货", "标品国内主仓净额 < 0 且无调拨无在途，需立即下采购单", ScmTagTone.Danger, true),
        new("REORDER_SOON", "即将断货预警", "即将断货", "近 7 日消耗 ≥ 15 且周转天数低于平均采购交期", ScmTagTone.Warn, true),
        new("OVERSTOCK_ALERT", "滞销资金积压", "滞销积压", "库存资金占用 ≥ ¥5,000 且近 30 日真实消耗 < 5", ScmTagTone.Warn, true),
        new("HEALTHY", "库存健康", "库存健康", "正常在售标品，库存与周转处于健康区间", ScmTagTone.Good, true),
        new("CUSTOM_MADE", "按单定制品", "按单定制", "定制 KT 板 / 模切不干胶等按单现做，不参与常备断货报警", ScmTagTone.Neutral, false),
        new("PACKAGING_MATERIAL", "发货包材耗材", "包材耗材", "纸箱、快递袋、飞机盒等包材耗材，独立归类", ScmTagTone.Neutral, false),
        new("DROPSHIP_OR_VIRTUAL", "代发/虚拟链接", "代发/虚拟", "DF 代发、补差价、运费及占位编码", ScmTagTone.Neutral, false),
        new("COMBINE_PARENT", "组合装虚拟父码", "组合父码", "销量已通过 BOM 拆解归集到底层物理原子 SKU", ScmTagTone.Accent, false),
        new("KIT_PARENT", "材料包成品父码", "材料包父码", "销量已通过 ZH BOM 拆解归集到底层子料 SKU", ScmTagTone.Accent, false),
        new("UNLINKED", "未关联主档", "未关联", "订单 SKU 暂未关联库存主档或原子编码", ScmTagTone.Neutral, false)
    ];

    private static readonly Dictionary<string, ScmActionTagMeta> Map =
        Ordered.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

    public static ScmActionTagMeta Resolve(string? code)
    {
        if (!string.IsNullOrWhiteSpace(code) && Map.TryGetValue(code.Trim(), out var meta))
            return meta;
        var clean = string.IsNullOrWhiteSpace(code) ? "未知状态" : code.Trim();
        return new ScmActionTagMeta(clean, clean, clean, "", ScmTagTone.Neutral, false);
    }

    public static string ExplodeSourceLabel(string? source) => (source ?? "").Trim().ToLowerInvariant() switch
    {
        "normal" => "单品直售",
        "combine" => "组合装拆解",
        "kit" => "材料包拆解",
        "combine_kit" => "组合×材料包二级拆解",
        "dropship_or_virtual" => "代发/虚拟",
        var s when string.IsNullOrEmpty(s) => "—",
        var s => s
    };
}

/// <summary>供应链 360° 快照新鲜度判定（超过 90 分钟提示同步延迟）。</summary>
public static class ScmFreshnessHelper
{
    public const int StaleThresholdMinutes = 90;

    public static (string Label, bool IsStale, DateTimeOffset? PublishedAt) Evaluate(
        IEnumerable<ScmFreshnessRowDto> rows,
        DateTimeOffset? nowOverride = null)
    {
        var scm360 = rows.FirstOrDefault(r => string.Equals(r.Domain, "scm_360", StringComparison.OrdinalIgnoreCase))
                     ?? rows.FirstOrDefault();
        if (scm360 == null || string.IsNullOrWhiteSpace(scm360.PublishedAt))
            return ("供应链 360° 等待同步", false, null);

        var raw = scm360.PublishedAt.Trim();
        // 服务端返回北京时间（UTC+8）格式 "2026-12-08 13:17:10"
        if (DateTime.TryParseExact(
                raw,
                ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedLocal))
        {
            var dto = new DateTimeOffset(parsedLocal, TimeSpan.FromHours(8));
            var now = nowOverride ?? DateTimeOffset.Now;
            var lagMinutes = (now - dto).TotalMinutes;
            var isStale = lagMinutes > StaleThresholdMinutes;
            var shortTime = dto.ToOffset(TimeSpan.FromHours(8)).ToString("MM-dd HH:mm");
            var label = isStale
                ? $"同步延迟中（{Math.Max(1, (int)Math.Round(lagMinutes))} 分钟前）· 最近快照 {shortTime}"
                : $"供应链 360° 截至 {shortTime}";
            return (label, isStale, dto);
        }

        return ($"供应链 360° 截至 {raw}", false, null);
    }
}

// =========================================================================
// 供应链 v3.1 & v4.0 新增 DTO（采购单主表/明细/进出仓核销 + 店铺实时订单链路 + 在售宝贝链接）
// =========================================================================

/// <summary>十进制字符串与 64 位单号解析工具（v3.1/v4.0 后端以字符串返回 Decimal / Int64，缺失时为 null）。</summary>
public static class ScmDecimalHelper
{
    public static decimal? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return decimal.TryParse(raw.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static string FormatMoney(string? raw, string fallback = "—")
    {
        var v = Parse(raw);
        if (!v.HasValue) return fallback;
        var abs = Math.Abs(v.Value);
        if (abs >= 10_000m) return $"¥{v.Value / 10_000m:0.##}万";
        return $"¥{v.Value:#,##0.##}";
    }

    /// <summary>财务精确金额格式（保留到分，不缩略为“万”，用于余额、在途资金、逐笔流水对账）。</summary>
    public static string FormatExactMoney(string? raw, string fallback = "—")
    {
        var v = Parse(raw);
        return v.HasValue ? $"¥{v.Value:#,##0.00}" : fallback;
    }

    public static string FormatUnitPrice(string? raw, string fallback = "—")
    {
        var v = Parse(raw);
        return v.HasValue ? $"¥{v.Value:0.####}" : fallback;
    }

    public static string FormatQty(string? raw, string fallback = "0")
    {
        var v = Parse(raw);
        return v.HasValue ? v.Value.ToString("#,##0.##", CultureInfo.InvariantCulture) : fallback;
    }

    public static string FormatOrderStatus(string? status) => (status ?? "").Trim() switch
    {
        "WaitPay" => "待付款",
        "WaitConfirm" => "待审单",
        "Delivering" => "待发货",
        "WaitOuterSent" => "待外部发货",
        "Sent" => "已发货",
        "Completed" or "Complete" => "已完成",
        "Cancelled" or "Canceled" => "已取消",
        "Question" => "异常单",
        "Archive" => "已归档",
        "Deleting" => "已删除",
        "Merged" => "已合并",
        "Split" => "已拆分",
        "" => "—",
        var s => s
    };

    /// <summary>采购单 / 加工单 / 入库单状态统一转为面向用户的中文文案（屏蔽聚水潭英文枚举）。</summary>
    public static string FormatPoStatus(string? status)
    {
        var raw = (status ?? "").Trim();
        if (string.IsNullOrEmpty(raw)) return "未设状态";
        // 处理逗号分隔的多状态摘要（例如 "Confirmed,完成"）
        if (raw.Contains(','))
            return string.Join(" / ", raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(FormatSinglePoStatus).Distinct());
        return FormatSinglePoStatus(raw);
    }

    private static string FormatSinglePoStatus(string raw) => raw.ToLowerInvariant() switch
    {
        "confirmed" or "已确认" => "已确认",
        "waitconfirm" or "creating" or "待审核" => "待审核",
        "audited" or "已审核" => "已审核",
        "complete" or "completed" or "finish" or "finished" or "完成" or "已完成" => "已完成",
        "partin" or "部分入库" => "部分入库",
        "archive" or "已归档" => "已归档",
        "cancelled" or "canceled" or "deleting" or "作废" or "已作废" or "已取消" => "已作废",
        _ => raw
    };

    /// <summary>采购单类型统一转为面向用户的中文文案。</summary>
    public static string FormatPoType(string? poType) => (poType ?? "").Trim().ToLowerInvariant() switch
    {
        "" or "po" or "normal" or "普通" or "普通采购" => "普通采购",
        "process" or "加工" or "加工单" => "加工单",
        "outsource" or "委外" or "委外采购" => "委外采购",
        "return" or "退货" or "采购退货" => "采购退货",
        _ => (poType ?? "").Trim()
    };

    /// <summary>v4.1 订单类型中文文案。</summary>
    public static string FormatOrderType(string? orderType) => (orderType ?? "").Trim().ToLowerInvariant() switch
    {
        "" => "普通订单",
        "normal" or "standard" or "普通订单" => "普通订单",
        "split" or "split_group" or "拆单" => "拆单组合",
        "merged" or "merge" or "合单" => "合并订单",
        "exchange" or "换货" => "换货单",
        "reissue" or "补发" => "补发单",
        "presale" or "预售" => "预售单",
        _ => (orderType ?? "").Trim()
    };

    /// <summary>v4.1 成本等级 / 来源中文文案。</summary>
    public static string FormatCostTier(string? tier) => (tier ?? "").Trim().ToLowerInvariant() switch
    {
        "verified" or "exact" or "t1" => "核实成本",
        "reference" or "ref" or "t2" => "参考成本",
        "estimated" or "fallback" or "t3" => "估算成本",
        "missing" or "none" or "zero" => "暂无成本",
        "" => "—",
        _ => (tier ?? "").Trim()
    };

    /// <summary>v4.1 成本来源中文文案。</summary>
    public static string FormatCostSource(string? source) => (source ?? "").Trim().ToLowerInvariant() switch
    {
        "register_dated" => "登记核价",
        "register" or "sku_register" => "成本登记",
        "po_latest" or "latest_po" => "最近采购价",
        "io_latest" or "latest_io" => "最近入库价",
        "sku_master" or "master" => "主档参考价",
        "bom_sum" or "bom" => "BOM 汇总成本",
        "none" or "missing" or "" => "—",
        _ => (source ?? "").Trim()
    };

    /// <summary>v4.1 支付宝流水资金归类中文文案。</summary>
    public static string FormatFundBucket(string? bucket) => (bucket ?? "").Trim().ToLowerInvariant() switch
    {
        "receipt" => "交易收款",
        "fee_commission" => "平台佣金",
        "fee_service" => "软件服务费",
        "fee_marketing" => "营销推广费",
        "fee_logistics" => "物流服务费",
        "refund" => "交易退款",
        "small_pay" => "小额打款",
        "penalty" => "违约/扣罚",
        "" => "其他流水",
        _ => (bucket ?? "").Trim()
    };

    /// <summary>带正负号的金额格式化（用于时间轴与支付宝逐笔流水）。</summary>
    public static string FormatSignedMoney(string? raw, string fallback = "—")
    {
        var v = Parse(raw);
        if (!v.HasValue) return fallback;
        if (v.Value > 0m) return $"+¥{v.Value:#,##0.00}";
        if (v.Value < 0m) return $"-¥{Math.Abs(v.Value):#,##0.00}";
        return "¥0.00";
    }

    /// <summary>v4.1 台账账期状态中文文案。</summary>
    public static string FormatPeriodState(string? state) => (state ?? "").Trim().ToLowerInvariant() switch
    {
        "open" => "开放账期",
        "closed" => "已关账",
        "" => "未出账",
        _ => (state ?? "").Trim()
    };

    /// <summary>
    /// 格式化净利率（ClickHouse v_shop_order_scm_panorama 统一返回小数比例，如 0.5429 → 54.29%、-2.0363 → -203.63%）。
    /// </summary>
    public static string FormatMarginRate(double? rate, decimal? netContribution = null, decimal? revenueBase = null)
    {
        if (!rate.HasValue || double.IsNaN(rate.Value) || double.IsInfinity(rate.Value))
            return "—";
        return $"{rate.Value * 100.0:0.##}%";
    }
}

/// <summary>v4.0 带数据来源标记（snapshot / live）的分页结果封装。</summary>
public sealed class ScmPagedSourceResultDto<T>
{
    [JsonPropertyName("rows")] public List<T> Rows { get; set; } = [];
    [JsonPropertyName("has_more")] public bool HasMore { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
}

/// <summary>13. GET /oa-api/scm/purchase-order-list — 采购单主表行（v_scm_purchase_order，64位单号与金额均为字符串）。</summary>
public sealed class ScmPurchaseOrderDto
{
    [JsonPropertyName("po_id")] public string PoId { get; set; } = "";
    [JsonPropertyName("po_type")] public string? PoType { get; set; }
    [JsonPropertyName("item_type")] public string? ItemType { get; set; }
    [JsonPropertyName("sub_type")] public string? SubType { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("po_date")] public string? PoDate { get; set; }
    [JsonPropertyName("modify_date")] public string? ModifyDate { get; set; }
    [JsonPropertyName("seller_id")] public string? SellerId { get; set; }
    [JsonPropertyName("seller_name")] public string? SellerName { get; set; }
    [JsonPropertyName("purchaser_name")] public string? PurchaserName { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("wms_name")] public string? WmsName { get; set; }
    [JsonPropertyName("item_count")] public long ItemCount { get; set; }
    [JsonPropertyName("total_qty")] public string? TotalQty { get; set; }
    [JsonPropertyName("total_amount")] public string? TotalAmount { get; set; }
    [JsonPropertyName("in_qty")] public string? InQty { get; set; }
    [JsonPropertyName("on_road_qty")] public string? OnRoadQty { get; set; }
    [JsonPropertyName("logistics_company")] public string? LogisticsCompany { get; set; }
    [JsonPropertyName("l_id")] public string? TrackingNo { get; set; }
    [JsonPropertyName("term")] public string? Term { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

/// <summary>14. GET /oa-api/scm/purchase-order-items — 采购单商品明细行（v_scm_purchase_order_item）。</summary>
public sealed class ScmPurchaseOrderItemDto
{
    [JsonPropertyName("poi_id")] public string PoiId { get; set; } = "";
    [JsonPropertyName("po_id")] public string PoId { get; set; } = "";
    [JsonPropertyName("sku_id")] public string SkuId { get; set; } = "";
    [JsonPropertyName("sku_name")] public string? SkuName { get; set; }
    [JsonPropertyName("properties_value")] public string? PropertiesValue { get; set; }
    [JsonPropertyName("qty")] public string? Qty { get; set; }
    [JsonPropertyName("cost_price")] public string? CostPrice { get; set; }
    [JsonPropertyName("cost_amount")] public string? CostAmount { get; set; }
    [JsonPropertyName("wms_name")] public string? WmsName { get; set; }
    [JsonPropertyName("item_remark")] public string? ItemRemark { get; set; }
}

/// <summary>15. GET /oa-api/scm/purchase-inouts — 采购单关联进出仓与核销记录（v_scm_purchase_inout）。</summary>
public sealed class ScmPurchaseInoutDto
{
    [JsonPropertyName("io_id")] public string IoId { get; set; } = "";
    [JsonPropertyName("po_id")] public string? PoId { get; set; }
    [JsonPropertyName("inout_type")] public string? InoutType { get; set; }
    [JsonPropertyName("io_status")] public string? IoStatus { get; set; }
    [JsonPropertyName("io_date")] public string? IoDate { get; set; }
    [JsonPropertyName("seller_name")] public string? SellerName { get; set; }
    [JsonPropertyName("purchaser_name")] public string? PurchaserName { get; set; }
    [JsonPropertyName("wh_name")] public string? WhName { get; set; }
    [JsonPropertyName("wms_name")] public string? WmsName { get; set; }
    [JsonPropertyName("finance_audit_status")] public string? FinanceAuditStatus { get; set; }
    [JsonPropertyName("finance_audit_date")] public string? FinanceAuditDate { get; set; }
    [JsonPropertyName("item_count")] public long ItemCount { get; set; }
    [JsonPropertyName("total_qty")] public string? TotalQty { get; set; }
    [JsonPropertyName("total_cost_amount")] public string? TotalCostAmount { get; set; }
    [JsonPropertyName("total_writeoff_amount")] public string? TotalWriteoffAmount { get; set; }
    [JsonPropertyName("total_remain_cost_amount")] public string? TotalRemainCostAmount { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

/// <summary>16. GET /oa-api/scm/purchase-inout-items — 进出仓行明细与 SKU 历史入库价（v_scm_purchase_inout_item）。</summary>
public sealed class ScmPurchaseInoutItemDto
{
    [JsonPropertyName("ioi_id")] public string IoiId { get; set; } = "";
    [JsonPropertyName("io_id")] public string IoId { get; set; } = "";
    [JsonPropertyName("po_id")] public string? PoId { get; set; }
    [JsonPropertyName("inout_type")] public string? InoutType { get; set; }
    [JsonPropertyName("io_date")] public string? IoDate { get; set; }
    [JsonPropertyName("seller_name")] public string? SellerName { get; set; }
    [JsonPropertyName("purchaser_name")] public string? PurchaserName { get; set; }
    [JsonPropertyName("wms_name")] public string? WmsName { get; set; }
    [JsonPropertyName("sku_id")] public string SkuId { get; set; } = "";
    [JsonPropertyName("sku_name")] public string? SkuName { get; set; }
    [JsonPropertyName("qty")] public string? Qty { get; set; }
    [JsonPropertyName("remain_qty")] public string? RemainQty { get; set; }
    [JsonPropertyName("write_off_qty")] public string? WriteOffQty { get; set; }
    [JsonPropertyName("currency_price")] public string? CurrencyPrice { get; set; }
    [JsonPropertyName("sku_cost_price")] public string? SkuCostPrice { get; set; }
    [JsonPropertyName("cost_amount")] public string? CostAmount { get; set; }
    [JsonPropertyName("write_off_amount")] public string? WriteOffAmount { get; set; }
    [JsonPropertyName("remain_cost_amount")] public string? RemainCostAmount { get; set; }
    [JsonPropertyName("finance_audit_status")] public string? FinanceAuditStatus { get; set; }
    [JsonPropertyName("aging_days")] public int AgingDays { get; set; }
}

/// <summary>17. GET /oa-api/scm/purchase-order-detail — 完整采购单聚合详情（单头 + 全量商品明细 + 进出仓核销）。</summary>
public sealed class ScmPurchaseOrderDetailDto
{
    [JsonPropertyName("header")] public ScmPurchaseOrderDto? Header { get; set; }
    [JsonPropertyName("items")] public List<ScmPurchaseOrderItemDto> Items { get; set; } = [];
    [JsonPropertyName("inouts")] public List<ScmPurchaseInoutDto> Inouts { get; set; } = [];
}

/// <summary>18. GET /oa-api/scm/shop-orders — 店铺实时订单供应链全景行（v_shop_order_scm_panorama）。</summary>
public sealed class ScmShopOrderPanoramaRowDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("shop_name")] public string? ShopName { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("biz_order_no")] public string BizOrderNo { get; set; } = "";
    [JsonPropertyName("primary_order_id")] public string? PrimaryOrderId { get; set; }
    [JsonPropertyName("order_time")] public string? OrderTime { get; set; }
    [JsonPropertyName("pay_time")] public string? PayTime { get; set; }
    [JsonPropertyName("ship_time")] public string? ShipTime { get; set; }
    [JsonPropertyName("order_status")] public string? OrderStatus { get; set; }
    [JsonPropertyName("lifecycle_stage")] public string? LifecycleStage { get; set; }
    [JsonPropertyName("primary_person_id")] public string? PrimaryPersonId { get; set; }
    [JsonPropertyName("payable_amount")] public decimal? PayableAmount { get; set; }
    [JsonPropertyName("net_contribution")] public decimal? NetContribution { get; set; }
    [JsonPropertyName("rep_product_name")] public string? RepProductName { get; set; }
    [JsonPropertyName("sold_line_count")] public int SoldLineCount { get; set; }
    [JsonPropertyName("sold_sku_ids")] public string? SoldSkuIds { get; set; }
    [JsonPropertyName("atom_sku_count")] public int AtomSkuCount { get; set; }
    [JsonPropertyName("atom_sku_ids")] public string? AtomSkuIds { get; set; }
    [JsonPropertyName("has_bom_exploded")] public int HasBomExploded { get; set; }
    [JsonPropertyName("has_shortage_sku")] public int HasShortageSku { get; set; }
    [JsonPropertyName("shortage_sku_count")] public int ShortageSkuCount { get; set; }
    [JsonPropertyName("min_domestic_net_qty")] public long MinDomesticNetQty { get; set; }
    [JsonPropertyName("can_transfer_from_shein")] public int CanTransferFromShein { get; set; }
    [JsonPropertyName("can_transfer_from_sixian")] public int CanTransferFromSixian { get; set; }
    [JsonPropertyName("worst_action_tag")] public string? WorstActionTag { get; set; }
    [JsonPropertyName("supplier_names")] public string? SupplierNames { get; set; }
    [JsonPropertyName("open_po_count")] public int OpenPoCount { get; set; }
    [JsonPropertyName("open_po_ids")] public string? OpenPoIds { get; set; }
    [JsonPropertyName("latest_po_ids")] public string? LatestPoIds { get; set; }
    [JsonPropertyName("latest_po_statuses")] public string? LatestPoStatuses { get; set; }
    [JsonPropertyName("latest_po_tracking_nos")] public string? LatestPoTrackingNos { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }

    // ==================== v4.1 扩展：订单详细金额与实付（向后兼容，可空） ====================
    [JsonPropertyName("order_type")] public string? OrderType { get; set; }
    [JsonPropertyName("jst_order_count")] public int? JstOrderCount { get; set; }
    [JsonPropertyName("is_split_group")] public int? IsSplitGroup { get; set; }
    [JsonPropertyName("is_merged_member")] public int? IsMergedMember { get; set; }
    [JsonPropertyName("real_qty")] public long? RealQty { get; set; }
    [JsonPropertyName("collected_amount")] public decimal? CollectedAmount { get; set; }
    [JsonPropertyName("freight_amount")] public decimal? FreightAmount { get; set; }
    [JsonPropertyName("discount_amount")] public decimal? DiscountAmount { get; set; }
    [JsonPropertyName("item_pay_total")] public decimal? ItemPayTotal { get; set; }
    [JsonPropertyName("settled_time")] public string? SettledTime { get; set; }
    [JsonPropertyName("last_fund_time")] public string? LastFundTime { get; set; }

    // ==================== v4.1 扩展：成本、支付宝账房扣费与 6 项财务标记 ====================
    [JsonPropertyName("cost_verified_total")] public decimal? CostVerifiedTotal { get; set; }
    [JsonPropertyName("cost_reference_total")] public decimal? CostReferenceTotal { get; set; }
    [JsonPropertyName("cost_tier_summary")] public string? CostTierSummary { get; set; }
    [JsonPropertyName("alipay_receipt_amount")] public decimal? AlipayReceiptAmount { get; set; }
    [JsonPropertyName("alipay_fee_commission")] public decimal? AlipayFeeCommission { get; set; }
    [JsonPropertyName("alipay_fee_service")] public decimal? AlipayFeeService { get; set; }
    [JsonPropertyName("alipay_fee_marketing")] public decimal? AlipayFeeMarketing { get; set; }
    [JsonPropertyName("alipay_fee_logistics")] public decimal? AlipayFeeLogistics { get; set; }
    [JsonPropertyName("alipay_fee_total")] public decimal? AlipayFeeTotal { get; set; }
    [JsonPropertyName("alipay_refund_net")] public decimal? AlipayRefundNet { get; set; }
    [JsonPropertyName("alipay_small_pay_amount")] public decimal? AlipaySmallPayAmount { get; set; }
    [JsonPropertyName("alipay_penalty_amount")] public decimal? AlipayPenaltyAmount { get; set; }
    [JsonPropertyName("erp_refund_confirmed")] public decimal? ErpRefundConfirmed { get; set; }
    [JsonPropertyName("net_margin_rate")] public double? NetMarginRate { get; set; }
    [JsonPropertyName("is_loss_order")] public int? IsLossOrder { get; set; }
    [JsonPropertyName("has_penalty")] public int? HasPenalty { get; set; }
    [JsonPropertyName("is_overdue_unsettled")] public int? IsOverdueUnsettled { get; set; }
    [JsonPropertyName("has_missing_cost")] public int? HasMissingCost { get; set; }
    [JsonPropertyName("has_refund_diff")] public int? HasRefundDiff { get; set; }
    [JsonPropertyName("in_transit")] public int? InTransit { get; set; }

    // ==================== v4.1 扩展：台账侧账期、站外账单与当期 7 项核心汇总（NULL 不伪装为 0） ====================
    [JsonPropertyName("ledger_store_id")] public string? LedgerStoreId { get; set; }
    [JsonPropertyName("ledger_mapping_status")] public string? LedgerMappingStatus { get; set; }
    [JsonPropertyName("order_ledger_period")] public string? OrderLedgerPeriod { get; set; }
    [JsonPropertyName("order_period_state")] public string? OrderPeriodState { get; set; }
    [JsonPropertyName("order_period_computed_at")] public string? OrderPeriodComputedAt { get; set; }
    [JsonPropertyName("alipay_enabled")] public int? AlipayEnabled { get; set; }
    [JsonPropertyName("balance_check_ok")] public int? BalanceCheckOk { get; set; }
    [JsonPropertyName("latest_closed_period")] public string? LatestClosedPeriod { get; set; }
    [JsonPropertyName("current_open_period")] public string? CurrentOpenPeriod { get; set; }
    [JsonPropertyName("has_freight_bill")] public int? HasFreightBill { get; set; }
    [JsonPropertyName("has_ad_detail")] public int? HasAdDetail { get; set; }
    [JsonPropertyName("has_brushing_bill")] public int? HasBrushingBill { get; set; }
    [JsonPropertyName("has_dropship_bill")] public int? HasDropshipBill { get; set; }
    [JsonPropertyName("ledger_period_revenue")] public decimal? LedgerPeriodRevenue { get; set; }
    [JsonPropertyName("ledger_period_refund")] public decimal? LedgerPeriodRefund { get; set; }
    [JsonPropertyName("ledger_period_platform_fee")] public decimal? LedgerPeriodPlatformFee { get; set; }
    [JsonPropertyName("ledger_period_goods_cost")] public decimal? LedgerPeriodGoodsCost { get; set; }
    [JsonPropertyName("ledger_period_freight")] public decimal? LedgerPeriodFreight { get; set; }
    [JsonPropertyName("ledger_period_ad_fee")] public decimal? LedgerPeriodAdFee { get; set; }
    [JsonPropertyName("ledger_period_net_profit")] public decimal? LedgerPeriodNetProfit { get; set; }

    /// <summary>是否已接收到 v4.1 订单财务扩展字段。</summary>
    [JsonIgnore]
    public bool HasV41FinanceData =>
        CollectedAmount.HasValue || FreightAmount.HasValue || DiscountAmount.HasValue ||
        CostVerifiedTotal.HasValue || CostReferenceTotal.HasValue ||
        AlipayEnabled.HasValue || AlipayReceiptAmount.HasValue || NetMarginRate.HasValue;

    /// <summary>是否已接收到 v4.1 台账账期扩展字段。</summary>
    [JsonIgnore]
    public bool HasV41LedgerMeta =>
        !string.IsNullOrWhiteSpace(LedgerStoreId) ||
        !string.IsNullOrWhiteSpace(OrderLedgerPeriod) ||
        !string.IsNullOrWhiteSpace(CurrentOpenPeriod) ||
        !string.IsNullOrWhiteSpace(LatestClosedPeriod);

    /// <summary>当期台账 7 项汇总是否均未出数（全 NULL 时不拿 0 伪装，应提示切换至已出数账期）。</summary>
    [JsonIgnore]
    public bool IsCurrentLedgerPeriodEmpty =>
        !LedgerPeriodRevenue.HasValue && !LedgerPeriodRefund.HasValue &&
        !LedgerPeriodPlatformFee.HasValue && !LedgerPeriodGoodsCost.HasValue &&
        !LedgerPeriodFreight.HasValue && !LedgerPeriodAdFee.HasValue &&
        !LedgerPeriodNetProfit.HasValue;

    /// <summary>前端月度台账抽屉默认推荐展示的账期（遵循业务口径 2：当期未出数时优先切到 current_open_period 或 latest_closed_period）。</summary>
    [JsonIgnore]
    public string? PreferredLedgerPeriod =>
        !IsCurrentLedgerPeriodEmpty && !string.IsNullOrWhiteSpace(OrderLedgerPeriod)
            ? OrderLedgerPeriod
            : (!string.IsNullOrWhiteSpace(CurrentOpenPeriod)
                ? CurrentOpenPeriod
                : (!string.IsNullOrWhiteSpace(LatestClosedPeriod) ? LatestClosedPeriod : OrderLedgerPeriod));
}

/// <summary>19. GET /oa-api/scm/order-detail — 单笔订单全链路商品→原子SKU→库存→采购/入库明细（快照自动回退实时）。</summary>
public sealed class ScmOrderDetailLineDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("shop_name")] public string? ShopName { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("biz_order_no")] public string BizOrderNo { get; set; } = "";
    [JsonPropertyName("order_id")] public string? OrderId { get; set; }
    [JsonPropertyName("sub_order_id")] public string? SubOrderId { get; set; }
    [JsonPropertyName("order_time")] public string? OrderTime { get; set; }
    [JsonPropertyName("pay_time")] public string? PayTime { get; set; }
    [JsonPropertyName("ship_time")] public string? ShipTime { get; set; }
    [JsonPropertyName("order_status")] public string? OrderStatus { get; set; }
    [JsonPropertyName("lifecycle_stage")] public string? LifecycleStage { get; set; }
    [JsonPropertyName("primary_person_id")] public string? PrimaryPersonId { get; set; }
    [JsonPropertyName("shop_item_id")] public string? ShopItemId { get; set; }
    [JsonPropertyName("sold_sku_id")] public string? SoldSkuId { get; set; }
    [JsonPropertyName("sold_product_name")] public string? SoldProductName { get; set; }
    [JsonPropertyName("sold_qty")] public long SoldQty { get; set; }
    [JsonPropertyName("line_pay_amount")] public decimal? LinePayAmount { get; set; }
    [JsonPropertyName("explode_source")] public string? ExplodeSource { get; set; }
    [JsonPropertyName("atom_sku_id")] public string AtomSkuId { get; set; } = "";
    [JsonPropertyName("atom_sku_name")] public string? AtomSkuName { get; set; }
    [JsonPropertyName("atom_vc_name")] public string? AtomVcName { get; set; }
    [JsonPropertyName("atom_sku_class")] public string? AtomSkuClass { get; set; }
    [JsonPropertyName("atom_qty")] public long AtomQty { get; set; }
    [JsonPropertyName("allocated_gmv")] public decimal? AllocatedGmv { get; set; }
    [JsonPropertyName("allocated_cost")] public decimal? AllocatedCost { get; set; }
    [JsonPropertyName("main_qty")] public long MainQty { get; set; }
    [JsonPropertyName("order_lock")] public long OrderLock { get; set; }
    [JsonPropertyName("domestic_net_qty")] public long DomesticNetQty { get; set; }
    [JsonPropertyName("shein_wh_orderable")] public long SheinWhOrderable { get; set; }
    [JsonPropertyName("sixian_wh_orderable")] public long SixianWhOrderable { get; set; }
    [JsonPropertyName("real_turnover_days_7d")] public double? RealTurnoverDays7d { get; set; }
    [JsonPropertyName("action_tag")] public string? ActionTag { get; set; }
    [JsonPropertyName("is_shortage_sku")] public int IsShortageSku { get; set; }
    [JsonPropertyName("effective_supplier_id")] public string? EffectiveSupplierId { get; set; }
    [JsonPropertyName("effective_supplier_name")] public string? EffectiveSupplierName { get; set; }
    [JsonPropertyName("last_purchase_price")] public decimal? LastPurchasePrice { get; set; }
    [JsonPropertyName("avg_lead_days_180d")] public double? AvgLeadDays180d { get; set; }
    [JsonPropertyName("open_po_count")] public int OpenPoCount { get; set; }
    [JsonPropertyName("open_po_qty")] public long OpenPoQty { get; set; }
    [JsonPropertyName("open_po_ids")] public string? OpenPoIds { get; set; }
    [JsonPropertyName("latest_po_id")] public string? LatestPoId { get; set; }
    [JsonPropertyName("latest_po_date")] public string? LatestPoDate { get; set; }
    [JsonPropertyName("latest_po_status")] public string? LatestPoStatus { get; set; }
    [JsonPropertyName("latest_po_purchaser")] public string? LatestPoPurchaser { get; set; }
    [JsonPropertyName("latest_po_item_qty")] public long? LatestPoItemQty { get; set; }
    [JsonPropertyName("latest_po_item_price")] public decimal? LatestPoItemPrice { get; set; }
    [JsonPropertyName("latest_po_total_amount")] public decimal? LatestPoTotalAmount { get; set; }
    [JsonPropertyName("latest_po_in_qty")] public long? LatestPoInQty { get; set; }
    [JsonPropertyName("latest_po_on_road_qty")] public long? LatestPoOnRoadQty { get; set; }
    [JsonPropertyName("latest_po_logistics_company")] public string? LatestPoLogisticsCompany { get; set; }
    [JsonPropertyName("latest_po_tracking_no")] public string? LatestPoTrackingNo { get; set; }
    [JsonPropertyName("latest_io_id")] public string? LatestIoId { get; set; }
    [JsonPropertyName("latest_io_date")] public string? LatestIoDate { get; set; }
    [JsonPropertyName("latest_io_price")] public decimal? LatestIoPrice { get; set; }
    [JsonPropertyName("latest_io_audit_status")] public string? LatestIoAuditStatus { get; set; }

    // ==================== v4.1 新增 12 列（订单级 5 列 + 商品行级 7 列，向后兼容） ====================
    [JsonPropertyName("order_type")] public string? OrderType { get; set; }
    [JsonPropertyName("order_payable_amount")] public decimal? OrderPayableAmount { get; set; }
    [JsonPropertyName("order_collected_amount")] public decimal? OrderCollectedAmount { get; set; }
    [JsonPropertyName("order_freight_amount")] public decimal? OrderFreightAmount { get; set; }
    [JsonPropertyName("order_discount_amount")] public decimal? OrderDiscountAmount { get; set; }
    [JsonPropertyName("unit_price")] public decimal? UnitPrice { get; set; }
    [JsonPropertyName("line_amount")] public decimal? LineAmount { get; set; }
    [JsonPropertyName("is_gift")] public int? IsGift { get; set; }
    [JsonPropertyName("unit_cost")] public decimal? UnitCost { get; set; }
    [JsonPropertyName("line_cost_amount")] public decimal? LineCostAmount { get; set; }
    [JsonPropertyName("cost_source")] public string? CostSource { get; set; }
    [JsonPropertyName("cost_tier")] public string? CostTier { get; set; }
}

/// <summary>20. GET /oa-api/scm/listing-links — 店铺在售宝贝链接 → 原子 SKU 穿透与缺货风险（v_shop_listing_scm_30d）。</summary>
public sealed class ScmListingLinkRowDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("shop_name")] public string? ShopName { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("shop_item_id")] public string? ShopItemId { get; set; }
    [JsonPropertyName("sold_sku_id")] public string? SoldSkuId { get; set; }
    [JsonPropertyName("sold_product_name")] public string? SoldProductName { get; set; }
    [JsonPropertyName("explode_source")] public string? ExplodeSource { get; set; }
    [JsonPropertyName("atom_sku_id")] public string AtomSkuId { get; set; } = "";
    [JsonPropertyName("atom_sku_name")] public string? AtomSkuName { get; set; }
    [JsonPropertyName("atom_vc_name")] public string? AtomVcName { get; set; }
    [JsonPropertyName("action_tag")] public string? ActionTag { get; set; }
    [JsonPropertyName("is_shortage_sku")] public int IsShortageSku { get; set; }
    [JsonPropertyName("order_count_7d")] public long OrderCount7d { get; set; }
    [JsonPropertyName("order_count_30d")] public long OrderCount30d { get; set; }
    [JsonPropertyName("sold_qty_7d")] public long SoldQty7d { get; set; }
    [JsonPropertyName("atom_qty_7d")] public long AtomQty7d { get; set; }
    [JsonPropertyName("gmv_7d")] public decimal? Gmv7d { get; set; }
    [JsonPropertyName("gmv_30d")] public decimal? Gmv30d { get; set; }
    [JsonPropertyName("gross_profit_30d")] public decimal? GrossProfit30d { get; set; }
    [JsonPropertyName("gross_margin_pct_30d")] public double? GrossMarginPct30d { get; set; }
    [JsonPropertyName("main_qty")] public long MainQty { get; set; }
    [JsonPropertyName("order_lock")] public long OrderLock { get; set; }
    [JsonPropertyName("domestic_net_qty")] public long DomesticNetQty { get; set; }
    [JsonPropertyName("shein_wh_orderable")] public long SheinWhOrderable { get; set; }
    [JsonPropertyName("sixian_wh_orderable")] public long SixianWhOrderable { get; set; }
    [JsonPropertyName("real_turnover_days_7d")] public double? RealTurnoverDays7d { get; set; }
    [JsonPropertyName("effective_supplier_id")] public string? EffectiveSupplierId { get; set; }
    [JsonPropertyName("effective_supplier_name")] public string? EffectiveSupplierName { get; set; }
    [JsonPropertyName("last_purchase_price")] public decimal? LastPurchasePrice { get; set; }
    [JsonPropertyName("open_po_count")] public int OpenPoCount { get; set; }
    [JsonPropertyName("open_po_qty")] public long OpenPoQty { get; set; }
    [JsonPropertyName("open_po_ids")] public string? OpenPoIds { get; set; }
    [JsonPropertyName("latest_po_id")] public string? LatestPoId { get; set; }
    [JsonPropertyName("latest_po_date")] public string? LatestPoDate { get; set; }
    [JsonPropertyName("latest_po_status")] public string? LatestPoStatus { get; set; }
    [JsonPropertyName("latest_po_purchaser")] public string? LatestPoPurchaser { get; set; }
    [JsonPropertyName("latest_po_tracking_no")] public string? LatestPoTrackingNo { get; set; }
    [JsonPropertyName("latest_io_id")] public string? LatestIoId { get; set; }
    [JsonPropertyName("latest_io_date")] public string? LatestIoDate { get; set; }
    [JsonPropertyName("refreshed_at")] public string? RefreshedAt { get; set; }
}

// =========================================================================
// 供应链 v4.1 (4.2B) 新增 3 个资金穿透 DTO（订单资金时间轴 / 支付宝逐笔流水 / 店铺资金快照）
// =========================================================================

/// <summary>21. GET /oa-api/scm/order-timeline — 单笔订单资金时间轴（v_order_timeline，按时间正序）。</summary>
public sealed class ScmOrderTimelineEventDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("biz_order_no")] public string BizOrderNo { get; set; } = "";
    [JsonPropertyName("event_seq")] public string EventSeq { get; set; } = "";
    [JsonPropertyName("event_time")] public string? EventTime { get; set; }
    [JsonPropertyName("source_kind")] public string? SourceKind { get; set; }
    [JsonPropertyName("event_code")] public string? EventCode { get; set; }
    [JsonPropertyName("event_title")] public string? EventTitle { get; set; }
    [JsonPropertyName("event_detail")] public string? EventDetail { get; set; }
    [JsonPropertyName("amount_delta")] public string? AmountDelta { get; set; }
    [JsonPropertyName("account_balance_after")] public string? AccountBalanceAfter { get; set; }
    [JsonPropertyName("ref_id")] public string? RefId { get; set; }
}

/// <summary>22. GET /oa-api/scm/alipay-flows — 单笔订单支付宝账房逐笔流水（v_alipay_flows）。</summary>
public sealed class ScmAlipayFlowRowDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("biz_order_no")] public string BizOrderNo { get; set; } = "";
    [JsonPropertyName("account_log_id")] public string AccountLogId { get; set; } = "";
    [JsonPropertyName("alipay_order_no")] public string? AlipayOrderNo { get; set; }
    [JsonPropertyName("merchant_order_no")] public string? MerchantOrderNo { get; set; }
    [JsonPropertyName("trans_dt")] public string? TransDt { get; set; }
    [JsonPropertyName("direction")] public string? Direction { get; set; }
    [JsonPropertyName("fund_bucket")] public string? FundBucket { get; set; }
    [JsonPropertyName("bill_source")] public string? BillSource { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("biz_code")] public string? BizCode { get; set; }
    [JsonPropertyName("biz_desc")] public string? BizDesc { get; set; }
    [JsonPropertyName("trans_amount")] public string? TransAmount { get; set; }
    [JsonPropertyName("balance")] public string? Balance { get; set; }
    [JsonPropertyName("trans_memo")] public string? TransMemo { get; set; }
    [JsonPropertyName("is_penalty")] public int IsPenalty { get; set; }
}

/// <summary>23. GET /oa-api/scm/shop-fund-snapshot — 店铺实时资金快照与账期就绪状态（v_shop_fund_snapshot）。</summary>
public sealed class ScmShopFundSnapshotDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("alipay_enabled")] public int AlipayEnabled { get; set; }
    [JsonPropertyName("total_balance")] public string? TotalBalance { get; set; }
    [JsonPropertyName("available_balance")] public string? AvailableBalance { get; set; }
    [JsonPropertyName("freeze_amount")] public string? FreezeAmount { get; set; }
    [JsonPropertyName("bail_balance")] public string? BailBalance { get; set; }
    [JsonPropertyName("balance_updated_at")] public string? BalanceUpdatedAt { get; set; }
    [JsonPropertyName("balance_check_ok")] public int BalanceCheckOk { get; set; }
    [JsonPropertyName("escrow_in_transit_amount")] public string? EscrowInTransitAmount { get; set; }
    [JsonPropertyName("escrow_in_transit_orders")] public string? EscrowInTransitOrders { get; set; }
    [JsonPropertyName("latest_closed_period")] public string? LatestClosedPeriod { get; set; }
    [JsonPropertyName("current_open_period")] public string? CurrentOpenPeriod { get; set; }
    [JsonPropertyName("current_period_state")] public string? CurrentPeriodState { get; set; }
    [JsonPropertyName("has_freight_bill")] public int HasFreightBill { get; set; }
    [JsonPropertyName("has_ad_detail")] public int HasAdDetail { get; set; }
    [JsonPropertyName("has_brushing_bill")] public int HasBrushingBill { get; set; }
    [JsonPropertyName("has_dropship_bill")] public int HasDropshipBill { get; set; }
    [JsonPropertyName("loss_orders_30d")] public string? LossOrders30d { get; set; }
    [JsonPropertyName("penalty_orders_30d")] public string? PenaltyOrders30d { get; set; }
    [JsonPropertyName("overdue_unsettled_30d")] public string? OverdueUnsettled30d { get; set; }
    [JsonPropertyName("missing_cost_lines_30d")] public string? MissingCostLines30d { get; set; }
}

/// <summary>单笔订单资金穿透抽屉并行聚合快照（时间轴 + 支付宝流水 + 店铺资金快照）。</summary>
public sealed record ScmOrderFinanceBundle(
    string ShopId,
    string BizOrderNo,
    IReadOnlyList<ScmOrderTimelineEventDto> Timeline,
    IReadOnlyList<ScmAlipayFlowRowDto> AlipayFlows,
    ScmShopFundSnapshotDto? ShopFund,
    string? ErrorMessage = null);
