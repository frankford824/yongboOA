using System.Net;
using System.Net.Http;
using System.Text;
using Xunit;
using YongboOA.Core.Api;

namespace YongboOA.Core.Tests;

public sealed class ScmClientTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> SeenUris { get; } = [];
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri != null) SeenUris.Add(request.RequestUri);
            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage JsonOk(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    [Fact]
    public async Task ListSkus_HandlesDesensitizedMissingColumnsWithoutZeroFallback()
    {
        var handler = new RecordingHandler(_ => JsonOk("""
        {
          "data": {
            "has_more": true,
            "rows": [
              {
                "action_tag": "TRANSFER_SHEIN",
                "sku_id": "HZS02498",
                "sku_name": "测试铝膜气球",
                "real_total_qty_7d": 120,
                "main_qty": 10,
                "order_lock": 30,
                "domestic_net_qty": -20,
                "shein_wh_orderable": 88,
                "sixian_wh_orderable": 0,
                "open_po_count": 1,
                "open_po_qty": 500
              }
            ]
          }
        }
        """));
        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var res = await client.ListSkusAsync(tag: "TRANSFER_SHEIN", q: "HZS", limit: 25, offset: 50);

        Assert.True(res.HasMore);
        Assert.Single(res.Rows);
        var row = res.Rows[0];
        Assert.Equal("HZS02498", row.SkuId);
        Assert.Equal(-20, row.DomesticNetQty);
        Assert.Equal(88, row.SheinWhOrderable);
        // 敏感成本、毛利、采购底价、库存资金未返回时必须为 null，绝不可误显示 0
        Assert.Null(row.RealCost30d);
        Assert.Null(row.RealGrossProfit30d);
        Assert.Null(row.RealGrossMarginPct30d);
        Assert.Null(row.LastPurchasePrice);
        Assert.Null(row.InventoryValueCny);

        Assert.Single(handler.SeenUris);
        var q = handler.SeenUris[0].Query;
        Assert.Contains("tag=TRANSFER_SHEIN", q);
        Assert.Contains("q=HZS", q);
        Assert.Contains("limit=25", q);
        Assert.Contains("offset=50", q);
    }

    [Fact]
    public async Task GetSkuDetailBundle_ParallelQueriesAllFourEndpointsAndFlagsFoilWarehouse()
    {
        var handler = new RecordingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return path switch
            {
                "/oa-api/scm/warehouses" => JsonOk("""{"data":{"has_more":false,"rows":[{"sku_id":"FOIL01","wms_co_id":12259763,"wms_co_name":"箔类仓","qty":5000,"order_lock":100,"order_able":4900}]}}"""),
                "/oa-api/scm/purchase-orders" => JsonOk("""{"data":{"has_more":false,"rows":[{"po_id":761757,"sku_id":"FOIL01","order_qty":1000,"remain_qty":600,"open_days":12,"seller_name":"测试厂"}]}}"""),
                "/oa-api/scm/bom" => JsonOk("""{"data":{"has_more":false,"rows":[{"parent_sku_id":"ZH001","parent_name":"套餐A","component_sku_id":"FOIL01","rm_qty":2}]}}"""),
                "/oa-api/scm/combinations" => JsonOk("""{"data":{"has_more":false,"rows":[{"combine_sku_id":"CPT-01","src_sku_id":"FOIL01","per_unit":1,"enabled":1}]}}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });
        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var bundle = await client.GetSkuDetailBundleAsync("FOIL01");

        Assert.Null(bundle.ErrorMessage);
        Assert.Single(bundle.Warehouses);
        Assert.True(bundle.Warehouses[0].IsFoilWarehouse);
        Assert.Single(bundle.OpenPos);
        Assert.Equal(761757, bundle.OpenPos[0].PoId);
        Assert.Single(bundle.Boms);
        Assert.Single(bundle.Combinations);
        Assert.Equal(4, handler.SeenUris.Count);
        Assert.All(handler.SeenUris, u => Assert.Contains("sku=FOIL01", u.Query));
    }

    [Fact]
    public void ActionTagCatalog_And_FreshnessHelper_CoverEdgeCases()
    {
        Assert.Equal("优先希音仓调拨", ScmActionTagCatalog.Resolve("TRANSFER_SHEIN").Label);
        Assert.Equal("未关联主档", ScmActionTagCatalog.Resolve("UNLINKED").Label);
        Assert.Equal("FUTURE_TAG", ScmActionTagCatalog.Resolve("FUTURE_TAG").Label);

        var now = new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.FromHours(8));
        var fresh = ScmFreshnessHelper.Evaluate(
            [new ScmFreshnessRowDto { Domain = "scm_360", PublishedAt = "2026-12-08 13:30:00" }],
            nowOverride: now);
        Assert.False(fresh.IsStale);
        Assert.Contains("12-08 13:30", fresh.Label);

        var stale = ScmFreshnessHelper.Evaluate(
            [new ScmFreshnessRowDto { Domain = "scm_360", PublishedAt = "2026-12-08 11:00:00" }],
            nowOverride: now);
        Assert.True(stale.IsStale);
        Assert.Contains("同步延迟中", stale.Label);
    }

    [Fact]
    public async Task PurchaseOrderV31_And_DetailV40_HandleStringIdsAndNullableDecimals()
    {
        var handler = new RecordingHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/oa-api/scm/purchase-order-list" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "rows": [
                  {
                    "po_id": "90071992547409931",
                    "po_type": "po",
                    "status": "完成",
                    "po_date": "2026-12-06 10:07:10",
                    "seller_id": null,
                    "seller_name": "义乌市楚彩电子商务有限公司",
                    "purchaser_name": "王沙沙",
                    "item_count": 6,
                    "total_qty": "1000",
                    "total_amount": null,
                    "l_id": "YT761496"
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/purchase-order-detail" => JsonOk("""
            {
              "data": {
                "header": {
                  "po_id": "761496",
                  "status": "完成",
                  "seller_id": "6475534",
                  "seller_name": "义乌市楚彩电子商务有限公司",
                  "total_amount": "429.55",
                  "total_qty": "1000",
                  "sub_type": "标准",
                  "term": "月结"
                },
                "items": [
                  {
                    "poi_id": "13529048",
                    "po_id": "761496",
                    "sku_id": "SMT12349",
                    "sku_name": "10寸/四角星/黑色",
                    "qty": "50",
                    "cost_price": "0.11",
                    "cost_amount": "5.5"
                  }
                ],
                "inouts": [
                  {
                    "io_id": "14527811",
                    "po_id": "761496",
                    "inout_type": "采购进仓",
                    "total_cost_amount": "429.55",
                    "total_writeoff_amount": "0",
                    "total_remain_cost_amount": "429.55"
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/purchase-inout-items" => JsonOk("""
            {
              "data": {
                "has_more": true,
                "rows": [
                  {
                    "ioi_id": "63095828",
                    "io_id": "14527811",
                    "po_id": "761496",
                    "sku_id": "HZS02498",
                    "qty": "100",
                    "currency_price": "0.11",
                    "cost_amount": "11",
                    "remain_cost_amount": "11",
                    "write_off_amount": "0",
                    "aging_days": 5
                  }
                ]
              }
            }
            """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var list = await client.ListPurchaseOrderListAsync("2026-12-01", "2026-12-08", q: "楚彩", purchaserName: "王沙沙", status: "完成");
        Assert.Single(list.Rows);
        Assert.Equal("90071992547409931", list.Rows[0].PoId);
        Assert.Null(list.Rows[0].TotalAmount);
        Assert.Equal("—", ScmDecimalHelper.FormatMoney(list.Rows[0].TotalAmount));
        Assert.Contains("purchaser_name=", handler.SeenUris[0].Query);

        var detail = await client.GetPurchaseOrderDetailAsync("761496");
        Assert.NotNull(detail.Header);
        Assert.Equal("月结", detail.Header!.Term);
        Assert.Equal(429.55m, ScmDecimalHelper.Parse(detail.Header.TotalAmount));
        Assert.Single(detail.Items);
        Assert.Equal("¥0.11", ScmDecimalHelper.FormatUnitPrice(detail.Items[0].CostPrice));
        Assert.Single(detail.Inouts);
        Assert.Equal("14527811", detail.Inouts[0].IoId);

        var ioItems = await client.ListPurchaseInoutItemsAsync(sku: "HZS02498", ioId: "14527811");
        Assert.True(ioItems.HasMore);
        Assert.Single(ioItems.Rows);
        Assert.Equal(5, ioItems.Rows[0].AgingDays);
        Assert.Contains("sku=HZS02498", handler.SeenUris[2].Query);
        Assert.Contains("io_id=14527811", handler.SeenUris[2].Query);
    }

    [Fact]
    public async Task ShopOrders_OrderDetail_And_ListingLinks_V40_PropagateSourceAndFilters()
    {
        var handler = new RecordingHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/oa-api/scm/shop-orders" => JsonOk("""
            {
              "data": {
                "has_more": true,
                "source": "snapshot",
                "rows": [
                  {
                    "shop_id": "16928664",
                    "shop_name": "孙浩禹-PDD",
                    "biz_order_no": "261208-368742254152945",
                    "order_status": "WaitConfirm",
                    "atom_sku_count": 12,
                    "has_shortage_sku": 1,
                    "shortage_sku_count": 2,
                    "can_transfer_from_shein": 1,
                    "worst_action_tag": "TRANSFER_SHEIN",
                    "latest_po_ids": "758897,762688"
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/order-detail" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "source": "live",
                "rows": [
                  {
                    "shop_id": "16928664",
                    "biz_order_no": "261208-368742254152945",
                    "shop_item_id": "692313981714",
                    "sold_sku_id": "露岩套装",
                    "atom_sku_id": "HQT21478",
                    "explode_source": "combine",
                    "atom_qty": 2,
                    "domestic_net_qty": -5,
                    "is_shortage_sku": 1,
                    "latest_po_id": "758897",
                    "latest_io_id": "14505728"
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/listing-links" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "source": "snapshot",
                "rows": [
                  {
                    "shop_id": "10854766",
                    "shop_item_id": "692313981714",
                    "sold_sku_id": "HZS02968",
                    "atom_sku_id": "HZS02498",
                    "action_tag": "EXPEDITE_PO",
                    "is_shortage_sku": 1,
                    "gmv_30d": 1656.02,
                    "domestic_net_qty": -5830
                  }
                ]
              }
            }
            """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var orders = await client.ListShopOrdersAsync("2026-12-05", "2026-12-08", shopId: "16928664", onlyShortage: true, onlyUnshipped: true, onlyShein: true);
        Assert.Equal("snapshot", orders.Source);
        Assert.Single(orders.Rows);
        Assert.Equal(1, orders.Rows[0].HasShortageSku);
        Assert.Contains("only_shortage=1", handler.SeenUris[0].Query);
        Assert.Contains("only_unshipped=1", handler.SeenUris[0].Query);
        Assert.Contains("only_shein=1", handler.SeenUris[0].Query);

        var detail = await client.GetOrderDetailAsync("16928664", "261208-368742254152945", source: "live", limit: 50, offset: 50);
        Assert.Equal("live", detail.Source);
        Assert.Single(detail.Rows);
        Assert.Equal("758897", detail.Rows[0].LatestPoId);
        Assert.Null(detail.Rows[0].AllocatedCost);
        Assert.Contains("source=live", handler.SeenUris[1].Query);

        var links = await client.ListListingLinksAsync(shopId: "10854766", shopItemId: "692313981714", onlyShortage: true);
        Assert.Single(links.Rows);
        Assert.Equal("HZS02498", links.Rows[0].AtomSkuId);
        Assert.Contains("shop_item_id=692313981714", handler.SeenUris[2].Query);
    }

    [Fact]
    public async Task ShopOrders_And_OrderDetail_V41_DeserializeRealSample_And_PreserveNullLedgerPeriod()
    {
        var handler = new RecordingHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/oa-api/scm/shop-orders" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "source": "snapshot",
                "rows": [
                  {
                    "shop_id": "13954149",
                    "shop_name": "天猫皇莉诗旗舰店",
                    "platform": "天猫",
                    "biz_order_no": "5127635594520365812",
                    "order_type": "normal",
                    "payable_amount": 34,
                    "collected_amount": 34,
                    "freight_amount": 0,
                    "discount_amount": 0,
                    "cost_reference_total": 12.92,
                    "alipay_enabled": 1,
                    "alipay_receipt_amount": 34,
                    "alipay_fee_commission": 1.70,
                    "alipay_fee_service": 0.75,
                    "alipay_fee_marketing": 0.17,
                    "alipay_fee_total": 2.62,
                    "net_contribution": 18.46,
                    "net_margin_rate": 0.5429,
                    "is_loss_order": 0,
                    "has_penalty": 0,
                    "ledger_store_id": "taobao_msy387nx",
                    "order_ledger_period": "2026-12",
                    "order_period_state": "open",
                    "latest_closed_period": "2026-09",
                    "current_open_period": "2026-11",
                    "has_ad_detail": 1,
                    "has_brushing_bill": 1,
                    "ledger_period_revenue": null,
                    "ledger_period_net_profit": null
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/order-detail" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "source": "snapshot",
                "rows": [
                  {
                    "shop_id": "13954149",
                    "biz_order_no": "5127635594520365812",
                    "atom_sku_id": "SKU-ATOM-01",
                    "atom_qty": 2,
                    "order_type": "normal",
                    "order_payable_amount": 34,
                    "order_collected_amount": 34,
                    "order_freight_amount": 0,
                    "order_discount_amount": 0,
                    "unit_price": 17,
                    "line_amount": 34,
                    "is_gift": 0,
                    "unit_cost": 6.46,
                    "line_cost_amount": 12.92,
                    "cost_source": "verified_po",
                    "cost_tier": "reference"
                  }
                ]
              }
            }
            """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var orders = await client.ListShopOrdersAsync("2026-12-01", "2026-12-08", shopId: "13954149");
        var row = Assert.Single(orders.Rows);
        Assert.True(row.HasV41FinanceData);
        Assert.True(row.HasV41LedgerMeta);
        Assert.Equal(34m, row.CollectedAmount);
        Assert.Equal(2.62m, row.AlipayFeeTotal);
        Assert.Equal(18.46m, row.NetContribution);
        Assert.Equal("54.29%", ScmDecimalHelper.FormatMarginRate(row.NetMarginRate, row.NetContribution, row.CollectedAmount));
        // 业务口径 2：当期台账 7 项汇总为 NULL 时绝不以 0 伪装，优先推荐切到 current_open_period
        Assert.True(row.IsCurrentLedgerPeriodEmpty);
        Assert.Null(row.LedgerPeriodNetProfit);
        Assert.Equal("2026-11", row.PreferredLedgerPeriod);

        var detail = await client.GetOrderDetailAsync("13954149", "5127635594520365812");
        var line = Assert.Single(detail.Rows);
        Assert.Equal(34m, line.OrderCollectedAmount);
        Assert.Equal(17m, line.UnitPrice);
        Assert.Equal(12.92m, line.LineCostAmount);
        Assert.Equal("参考成本", ScmDecimalHelper.FormatCostTier(line.CostTier));
    }

    [Fact]
    public async Task OrderFinanceBundle_V41_42B_ParsesTimelineAlipayFlowsAndShopFund()
    {
        var handler = new RecordingHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/oa-api/scm/order-timeline" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "rows": [
                  {
                    "shop_id": "13954149",
                    "biz_order_no": "5127635594520365812",
                    "event_seq": "jst-order-17751062",
                    "event_time": "2026-12-07 14:33:26",
                    "source_kind": "jst_order",
                    "event_code": "placed",
                    "event_title": "客户下单",
                    "event_detail": "普通订单 Sent",
                    "amount_delta": "34",
                    "account_balance_after": null,
                    "ref_id": "17751062"
                  },
                  {
                    "shop_id": "13954149",
                    "biz_order_no": "5127635594520365812",
                    "event_seq": "ali-log-1570896115389256490",
                    "event_time": "2026-12-08 12:13:07",
                    "source_kind": "alipay_accountlog",
                    "event_code": "fee_commission",
                    "event_title": "0030003|软件服务费-类目软件服务费（原天猫佣金）",
                    "event_detail": "代扣款",
                    "amount_delta": "-1.7",
                    "account_balance_after": "12001.72",
                    "ref_id": "1570896115389256490"
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/alipay-flows" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "rows": [
                  {
                    "shop_id": "13954149",
                    "biz_order_no": "5127635594520365812",
                    "account_log_id": "1570849176812912641",
                    "direction": "收入",
                    "fund_bucket": "receipt",
                    "bill_source": "商家中心",
                    "biz_desc": "0010001|交易收款-交易收款",
                    "trans_amount": "34",
                    "balance": "11992.67",
                    "is_penalty": 0
                  }
                ]
              }
            }
            """),
            "/oa-api/scm/shop-fund-snapshot" => JsonOk("""
            {
              "data": {
                "has_more": false,
                "rows": [
                  {
                    "shop_id": "13954149",
                    "alipay_enabled": 1,
                    "available_balance": "15859.73",
                    "freeze_amount": "2201.27",
                    "bail_balance": "50000",
                    "escrow_in_transit_amount": "299138.36",
                    "escrow_in_transit_orders": "7265",
                    "balance_check_ok": 0,
                    "current_open_period": "2026-11",
                    "latest_closed_period": "2026-09",
                    "loss_orders_30d": "1123"
                  }
                ]
              }
            }
            """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        var client = new ScmClient(transport);

        var bundle = await client.GetOrderFinanceBundleAsync("13954149", "5127635594520365812");
        Assert.Null(bundle.ErrorMessage);
        Assert.Equal(2, bundle.Timeline.Count);
        Assert.Equal("-¥1.70", ScmDecimalHelper.FormatSignedMoney(bundle.Timeline[1].AmountDelta));
        Assert.Single(bundle.AlipayFlows);
        Assert.Equal("交易收款", ScmDecimalHelper.FormatFundBucket(bundle.AlipayFlows[0].FundBucket));
        Assert.Equal("+¥34.00", ScmDecimalHelper.FormatSignedMoney(bundle.AlipayFlows[0].TransAmount));
        Assert.NotNull(bundle.ShopFund);
        Assert.Equal("15859.73", bundle.ShopFund!.AvailableBalance);
        Assert.Equal("¥15,859.73", ScmDecimalHelper.FormatExactMoney(bundle.ShopFund.AvailableBalance));
        Assert.Equal("¥11,992.67", ScmDecimalHelper.FormatExactMoney(bundle.AlipayFlows[0].Balance));
        Assert.Equal("-203.63%", ScmDecimalHelper.FormatMarginRate(-2.0363));
        Assert.Equal("7265", bundle.ShopFund.EscrowInTransitOrders);
        Assert.Equal("登记核价", ScmDecimalHelper.FormatCostSource("register_dated"));
    }
}
