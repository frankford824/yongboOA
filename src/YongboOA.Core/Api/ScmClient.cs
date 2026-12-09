using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 供应链 360° 全景数据客户端（/oa-api/scm/*，全部 12 视图）：
/// 走统一 OA Cookie 会话，由 OA 后端执行权限校验与敏感列脱敏。
/// </summary>
public sealed class ScmClient
{
    private readonly YongboHttpTransport _transport;

    public ScmClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<OaOrderResultDto<ScmOverviewRowDto>> GetOverviewAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmOverviewRowDto>>>(
            HttpMethod.Get, "/oa-api/scm/overview", "/oa-api/scm/overview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmOverviewRowDto>();
    }

    public async Task<OaOrderResultDto<ScmFreshnessRowDto>> GetFreshnessAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmFreshnessRowDto>>>(
            HttpMethod.Get, "/oa-api/scm/freshness", "/oa-api/scm/freshness", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmFreshnessRowDto>();
    }

    public async Task<OaOrderResultDto<ScmSku360RowDto>> ListSkusAsync(
        string? tag = null,
        string? q = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/skus",
            ("tag", tag),
            ("q", q),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmSku360RowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/skus", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmSku360RowDto>();
    }

    public async Task<OaOrderResultDto<ScmSupplier360RowDto>> ListSuppliersAsync(
        bool onlyActive = true,
        string? q = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/suppliers",
            ("only_active", onlyActive ? "1" : "0"),
            ("q", q),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmSupplier360RowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/suppliers", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmSupplier360RowDto>();
    }

    public async Task<OaOrderResultDto<ScmShopSkuRowDto>> ListShopSkusAsync(
        string? shopId = null,
        string? tag = null,
        string? q = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/shop-skus",
            ("shop_id", shopId),
            ("tag", tag),
            ("q", q),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmShopSkuRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/shop-skus", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmShopSkuRowDto>();
    }

    public async Task<OaOrderResultDto<ScmBottleneckRowDto>> ListBottlenecksAsync(
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/bottlenecks",
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmBottleneckRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/bottlenecks", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmBottleneckRowDto>();
    }

    public async Task<OaOrderResultDto<ScmWarehouseRowDto>> ListWarehousesAsync(string sku, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/scm/warehouses", ("sku", sku));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmWarehouseRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/warehouses", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmWarehouseRowDto>();
    }

    public async Task<OaOrderResultDto<ScmOpenPoLineRowDto>> ListPurchaseOrdersAsync(
        string? sku = null,
        long? supplierId = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/purchase-orders",
            ("sku", sku),
            ("supplier_id", supplierId.HasValue ? supplierId.Value.ToString() : null),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmOpenPoLineRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-orders", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmOpenPoLineRowDto>();
    }

    public async Task<OaOrderResultDto<ScmBomRowDto>> ListBomAsync(string sku, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/scm/bom", ("sku", sku));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmBomRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/bom", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmBomRowDto>();
    }

    public async Task<OaOrderResultDto<ScmCombinationRowDto>> ListCombinationsAsync(string sku, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/scm/combinations", ("sku", sku));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmCombinationRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/combinations", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmCombinationRowDto>();
    }

    public async Task<OaOrderResultDto<ScmAllocationRowDto>> ListAllocationsAsync(
        string fromDate,
        string toDate,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/allocations",
            ("from", fromDate),
            ("to", toDate),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmAllocationRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/allocations", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmAllocationRowDto>();
    }

    public async Task<OaOrderResultDto<ScmExplodedLineRowDto>> ListExplodedLinesAsync(
        string fromDate,
        string toDate,
        string? sku = null,
        string? shopId = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/exploded-lines",
            ("from", fromDate),
            ("to", toDate),
            ("sku", sku),
            ("shop_id", shopId),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmExplodedLineRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/exploded-lines", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmExplodedLineRowDto>();
    }

    /// <summary>并行拉取单 SKU 右侧检查器 4 条轻查询（11 仓、在途 PO、材料包 BOM、组合装）。</summary>
    public async Task<ScmSkuDetailBundle> GetSkuDetailBundleAsync(string sku, CancellationToken ct = default)
    {
        IReadOnlyList<ScmWarehouseRowDto> warehouses = [];
        IReadOnlyList<ScmOpenPoLineRowDto> pos = [];
        IReadOnlyList<ScmBomRowDto> boms = [];
        IReadOnlyList<ScmCombinationRowDto> combos = [];
        string? firstErr = null;

        async Task SafeRun(Func<Task> fn)
        {
            try { await fn().ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { firstErr ??= ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message; }
        }

        await Task.WhenAll(
            SafeRun(async () => warehouses = (await ListWarehousesAsync(sku, ct).ConfigureAwait(false)).Rows),
            SafeRun(async () => pos = (await ListPurchaseOrdersAsync(sku: sku, ct: ct).ConfigureAwait(false)).Rows),
            SafeRun(async () => boms = (await ListBomAsync(sku, ct).ConfigureAwait(false)).Rows),
            SafeRun(async () => combos = (await ListCombinationsAsync(sku, ct).ConfigureAwait(false)).Rows)
        ).ConfigureAwait(false);

        return new ScmSkuDetailBundle(sku, warehouses, pos, boms, combos, firstErr);
    }

    // =========================================================================
    // 供应链 v3.1 新增 4 个采购单 & 进出仓明细只读接口（13 ~ 16）
    // =========================================================================

    /// <summary>13. 采购单分页列表（北京时间含起止日，单次最多 31 天，支持 q=单号/供应商/运单号 与 purchaser_name 精确匹配）。</summary>
    public async Task<OaOrderResultDto<ScmPurchaseOrderDto>> ListPurchaseOrderListAsync(
        string fromDate,
        string toDate,
        string? q = null,
        string? purchaserName = null,
        string? status = null,
        string? sellerId = null,
        string? poId = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/purchase-order-list",
            ("from", fromDate),
            ("to", toDate),
            ("q", q),
            ("purchaser_name", purchaserName),
            ("status", status),
            ("seller_id", sellerId),
            ("po_id", poId),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmPurchaseOrderDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-order-list", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmPurchaseOrderDto>();
    }

    /// <summary>14. 单张采购单的商品、数量、采购价和金额明细。</summary>
    public async Task<OaOrderResultDto<ScmPurchaseOrderItemDto>> ListPurchaseOrderItemsAsync(
        string poId,
        int limit = 100,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/purchase-order-items",
            ("po_id", poId),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmPurchaseOrderItemDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-order-items", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmPurchaseOrderItemDto>();
    }

    /// <summary>15. PO 关联的进出仓单、财审状态、已核销与未核销金额。</summary>
    public async Task<OaOrderResultDto<ScmPurchaseInoutDto>> ListPurchaseInoutsAsync(
        string poId,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/purchase-inouts",
            ("po_id", poId),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmPurchaseInoutDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-inouts", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmPurchaseInoutDto>();
    }

    /// <summary>16. 按 SKU 查历史入库单价，或按入库单 io_id 查行明细（两者至少传一项，同时传入取交集）。</summary>
    public async Task<OaOrderResultDto<ScmPurchaseInoutItemDto>> ListPurchaseInoutItemsAsync(
        string? sku = null,
        string? ioId = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/purchase-inout-items",
            ("sku", sku),
            ("io_id", ioId),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmPurchaseInoutItemDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-inout-items", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmPurchaseInoutItemDto>();
    }

    // =========================================================================
    // 供应链 v4.0 新增 4 个全链路串联接口（17 ~ 20）
    // =========================================================================

    /// <summary>17. 完整采购单聚合详情（一次返回 header、全量 items 和关联 inouts）。</summary>
    public async Task<ScmPurchaseOrderDetailDto> GetPurchaseOrderDetailAsync(
        string poId,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/scm/purchase-order-detail", ("po_id", poId));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ScmPurchaseOrderDetailDto>>(
            HttpMethod.Get, url, "/oa-api/scm/purchase-order-detail", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new ScmPurchaseOrderDetailDto();
    }

    /// <summary>18. 店铺实时订单供应链全景列表（可筛店铺、归属人、缺货、待发货、希音/泗县可调拨）。</summary>
    public async Task<ScmPagedSourceResultDto<ScmShopOrderPanoramaRowDto>> ListShopOrdersAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        string? personId = null,
        string? q = null,
        bool onlyShortage = false,
        bool onlyUnshipped = false,
        bool onlyShein = false,
        bool onlySixian = false,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/shop-orders",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId),
            ("person_id", personId),
            ("q", q),
            ("only_shortage", onlyShortage ? "1" : null),
            ("only_unshipped", onlyUnshipped ? "1" : null),
            ("only_shein", onlyShein ? "1" : null),
            ("only_sixian", onlySixian ? "1" : null),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ScmPagedSourceResultDto<ScmShopOrderPanoramaRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/shop-orders", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new ScmPagedSourceResultDto<ScmShopOrderPanoramaRowDto>();
    }

    /// <summary>19. 单笔订单全链路明细（首屏快照优先，无匹配自动回退 0 延迟实时视图；翻页时可传入首次返回的 source）。</summary>
    public async Task<ScmPagedSourceResultDto<ScmOrderDetailLineDto>> GetOrderDetailAsync(
        string shopId,
        string bizOrderNo,
        string? source = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/order-detail",
            ("shop_id", shopId),
            ("biz_order_no", bizOrderNo),
            ("source", source),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ScmPagedSourceResultDto<ScmOrderDetailLineDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/order-detail", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new ScmPagedSourceResultDto<ScmOrderDetailLineDto>();
    }

    /// <summary>20. 店铺在售宝贝链接穿透（按店铺、shop_item_id、SKU 或商品名查销量、原子 SKU 与缺货风险）。</summary>
    public async Task<ScmPagedSourceResultDto<ScmListingLinkRowDto>> ListListingLinksAsync(
        string? shopId = null,
        string? shopItemId = null,
        bool onlyShortage = false,
        string? q = null,
        int limit = 50,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/listing-links",
            ("shop_id", shopId),
            ("shop_item_id", shopItemId),
            ("only_shortage", onlyShortage ? "1" : null),
            ("q", q),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ScmPagedSourceResultDto<ScmListingLinkRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/listing-links", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new ScmPagedSourceResultDto<ScmListingLinkRowDto>();
    }

    // =========================================================================
    // 供应链 v4.1 (4.2B) 新增 3 个资金穿透接口（21 ~ 23）
    // =========================================================================

    /// <summary>21. 单笔订单资金时间轴（按时间正序返回下单、付款、成本、发货、收款与各项平台扣费事件）。</summary>
    public async Task<OaOrderResultDto<ScmOrderTimelineEventDto>> GetOrderTimelineAsync(
        string shopId,
        string bizOrderNo,
        int limit = 100,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/order-timeline",
            ("shop_id", shopId),
            ("biz_order_no", bizOrderNo),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmOrderTimelineEventDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/order-timeline", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmOrderTimelineEventDto>();
    }

    /// <summary>22. 单笔订单支付宝账房逐笔流水（仅 alipay_enabled=1 的淘宝天猫直连店铺有单笔流水）。</summary>
    public async Task<OaOrderResultDto<ScmAlipayFlowRowDto>> GetAlipayFlowsAsync(
        string shopId,
        string bizOrderNo,
        int limit = 100,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/scm/alipay-flows",
            ("shop_id", shopId),
            ("biz_order_no", bizOrderNo),
            ("limit", limit > 0 ? limit.ToString() : null),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmAlipayFlowRowDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/alipay-flows", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<ScmAlipayFlowRowDto>();
    }

    /// <summary>23. 店铺实时资金快照（可用余额、冻结、保证金、担保在途、对账状态与账期就绪信息）。</summary>
    public async Task<ScmShopFundSnapshotDto?> GetShopFundSnapshotAsync(
        string shopId,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/scm/shop-fund-snapshot", ("shop_id", shopId));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<ScmShopFundSnapshotDto>>>(
            HttpMethod.Get, url, "/oa-api/scm/shop-fund-snapshot", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data?.Rows.FirstOrDefault();
    }

    /// <summary>并行拉取单笔订单 3 路资金穿透轻查询（订单资金时间轴 + 支付宝逐笔流水 + 店铺资金快照）。</summary>
    public async Task<ScmOrderFinanceBundle> GetOrderFinanceBundleAsync(
        string shopId,
        string bizOrderNo,
        bool fetchAlipayFlows = true,
        CancellationToken ct = default)
    {
        IReadOnlyList<ScmOrderTimelineEventDto> timeline = [];
        IReadOnlyList<ScmAlipayFlowRowDto> flows = [];
        ScmShopFundSnapshotDto? fund = null;
        string? firstErr = null;

        async Task SafeRun(Func<Task> fn)
        {
            try { await fn().ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { firstErr ??= ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message; }
        }

        var tasks = new List<Task>
        {
            SafeRun(async () => timeline = (await GetOrderTimelineAsync(shopId, bizOrderNo, ct: ct).ConfigureAwait(false)).Rows),
            SafeRun(async () => fund = await GetShopFundSnapshotAsync(shopId, ct).ConfigureAwait(false))
        };
        if (fetchAlipayFlows)
            tasks.Add(SafeRun(async () => flows = (await GetAlipayFlowsAsync(shopId, bizOrderNo, ct: ct).ConfigureAwait(false)).Rows));

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new ScmOrderFinanceBundle(shopId, bizOrderNo, timeline, flows, fund, firstErr);
    }
}
