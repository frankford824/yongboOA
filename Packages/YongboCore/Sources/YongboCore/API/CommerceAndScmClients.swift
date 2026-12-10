import Foundation

// MARK: - Commerce / Orders / Recon DTOs

public struct OaOrderSummaryRowDTO: Identifiable, Equatable, Sendable, Codable {
    public var day: String
    public var shopIdRaw: JSONValue?
    public var platform: String
    public var orderCount: SafeDecimal
    public var payableAmount: SafeDecimal
    public var itemPayTotal: SafeDecimal
    public var itemPayVerifiedTotal: SafeDecimal
    public var costVerifiedTotal: SafeDecimal
    public var verifiedGross: SafeDecimal
    public var verifiedCoverage: SafeDecimal
    public var verifiedStatus: String?

    public var shopId: String { shopIdRaw?.stringValue ?? "" }
    public var id: String { "\(day)-\(shopId)-\(platform)" }

    enum CodingKeys: String, CodingKey {
        case day, platform
        case shopIdRaw = "shop_id"
        case orderCount = "order_count"
        case payableAmount = "payable_amount"
        case itemPayTotal = "item_pay_total"
        case itemPayVerifiedTotal = "item_pay_verified_total"
        case costVerifiedTotal = "cost_verified_total"
        case verifiedGross = "verified_gross"
        case verifiedCoverage = "verified_coverage"
        case verifiedStatus = "verified_status"
    }

    public init(
        day: String = "",
        shopIdRaw: JSONValue? = nil,
        platform: String = "",
        orderCount: SafeDecimal = SafeDecimal(0),
        payableAmount: SafeDecimal = SafeDecimal(0),
        itemPayTotal: SafeDecimal = SafeDecimal(0),
        itemPayVerifiedTotal: SafeDecimal = SafeDecimal(0),
        costVerifiedTotal: SafeDecimal = SafeDecimal(0),
        verifiedGross: SafeDecimal = SafeDecimal(0),
        verifiedCoverage: SafeDecimal = SafeDecimal(0),
        verifiedStatus: String? = nil
    ) {
        self.day = day
        self.shopIdRaw = shopIdRaw
        self.platform = platform
        self.orderCount = orderCount
        self.payableAmount = payableAmount
        self.itemPayTotal = itemPayTotal
        self.itemPayVerifiedTotal = itemPayVerifiedTotal
        self.costVerifiedTotal = costVerifiedTotal
        self.verifiedGross = verifiedGross
        self.verifiedCoverage = verifiedCoverage
        self.verifiedStatus = verifiedStatus
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        day = (try? c.decode(String.self, forKey: .day)) ?? ""
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
        orderCount = (try? c.decode(SafeDecimal.self, forKey: .orderCount)) ?? SafeDecimal(0)
        payableAmount = (try? c.decode(SafeDecimal.self, forKey: .payableAmount)) ?? SafeDecimal(0)
        itemPayTotal = (try? c.decode(SafeDecimal.self, forKey: .itemPayTotal)) ?? SafeDecimal(0)
        itemPayVerifiedTotal = (try? c.decode(SafeDecimal.self, forKey: .itemPayVerifiedTotal)) ?? SafeDecimal(0)
        costVerifiedTotal = (try? c.decode(SafeDecimal.self, forKey: .costVerifiedTotal)) ?? SafeDecimal(0)
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
        verifiedCoverage = (try? c.decode(SafeDecimal.self, forKey: .verifiedCoverage)) ?? SafeDecimal(0)
        verifiedStatus = try? c.decode(String.self, forKey: .verifiedStatus)
    }
}

public struct OaOrderDetailRowDTO: Identifiable, Equatable, Sendable, Codable {
    public var onlineOrderNo: String
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String
    public var orderTime: String
    public var status: String
    public var payableAmount: SafeDecimal
    public var costVerifiedTotal: SafeDecimal
    public var verifiedGross: SafeDecimal
    public var itemCount: Int
    public var buyerNick: String

    public var shopId: String { shopIdRaw?.stringValue ?? "" }
    public var id: String { "\(onlineOrderNo)-\(shopId)" }

    enum CodingKeys: String, CodingKey {
        case onlineOrderNo = "online_order_no"
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform
        case orderTime = "order_time"
        case status
        case payableAmount = "payable_amount"
        case costVerifiedTotal = "cost_verified_total"
        case verifiedGross = "verified_gross"
        case itemCount = "item_count"
        case buyerNick = "buyer_nick"
    }

    public init(
        onlineOrderNo: String = "",
        shopIdRaw: JSONValue? = nil,
        shopName: String = "",
        platform: String = "",
        orderTime: String = "",
        status: String = "",
        payableAmount: SafeDecimal = SafeDecimal(0),
        costVerifiedTotal: SafeDecimal = SafeDecimal(0),
        verifiedGross: SafeDecimal = SafeDecimal(0),
        itemCount: Int = 0,
        buyerNick: String = ""
    ) {
        self.onlineOrderNo = onlineOrderNo
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
        self.orderTime = orderTime
        self.status = status
        self.payableAmount = payableAmount
        self.costVerifiedTotal = costVerifiedTotal
        self.verifiedGross = verifiedGross
        self.itemCount = itemCount
        self.buyerNick = buyerNick
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        onlineOrderNo = (try? c.decode(String.self, forKey: .onlineOrderNo)) ?? ""
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        shopName = (try? c.decode(String.self, forKey: .shopName)) ?? ""
        platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
        orderTime = (try? c.decode(String.self, forKey: .orderTime)) ?? ""
        status = (try? c.decode(String.self, forKey: .status)) ?? ""
        payableAmount = (try? c.decode(SafeDecimal.self, forKey: .payableAmount)) ?? SafeDecimal(0)
        costVerifiedTotal = (try? c.decode(SafeDecimal.self, forKey: .costVerifiedTotal)) ?? SafeDecimal(0)
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
        itemCount = (try? c.decode(Int.self, forKey: .itemCount)) ?? 0
        buyerNick = (try? c.decode(String.self, forKey: .buyerNick)) ?? ""
    }
}

public struct OaOrderLedgerRowDTO: Equatable, Sendable, Codable {
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String
    public var period: String
    public var state: String
    public var lineName: String
    public var amount: SafeDecimal
    public var isSummary: Bool

    public var shopId: String { shopIdRaw?.stringValue ?? "" }

    enum CodingKeys: String, CodingKey {
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform, period, state
        case lineName = "line_name"
        case amount
        case isSummary = "is_summary"
    }

    public init(
        shopIdRaw: JSONValue? = nil,
        shopName: String = "",
        platform: String = "",
        period: String = "",
        state: String = "",
        lineName: String = "",
        amount: SafeDecimal = SafeDecimal(0),
        isSummary: Bool = false
    ) {
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
        self.period = period
        self.state = state
        self.lineName = lineName
        self.amount = amount
        self.isSummary = isSummary
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        shopName = (try? c.decode(String.self, forKey: .shopName)) ?? ""
        platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
        period = (try? c.decode(String.self, forKey: .period)) ?? ""
        state = (try? c.decode(String.self, forKey: .state)) ?? ""
        lineName = (try? c.decode(String.self, forKey: .lineName)) ?? ""
        amount = (try? c.decode(SafeDecimal.self, forKey: .amount)) ?? SafeDecimal(0)
        isSummary = (try? c.decode(Bool.self, forKey: .isSummary)) ?? false
    }
}

public struct OaOrderProductRowDTO: Equatable, Sendable, Codable {
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String
    public var shopItemId: String
    public var sku: String
    public var productName: String
    public var quantity: Int64
    public var salesTotal: SafeDecimal
    public var verifiedSalesTotal: SafeDecimal
    public var verifiedCost: SafeDecimal
    public var verifiedGross: SafeDecimal
    public var missingCostLines: Int64

    public var shopId: String { shopIdRaw?.stringValue ?? "" }

    enum CodingKeys: String, CodingKey {
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform
        case shopItemId = "shop_item_id"
        case sku
        case productName = "product_name"
        case quantity
        case salesTotal = "sales_total"
        case verifiedSalesTotal = "verified_sales_total"
        case verifiedCost = "verified_cost"
        case verifiedGross = "verified_gross"
        case missingCostLines = "missing_cost_lines"
    }

    public init(
        shopIdRaw: JSONValue? = nil,
        shopName: String = "",
        platform: String = "",
        shopItemId: String = "",
        sku: String = "",
        productName: String = "",
        quantity: Int64 = 0,
        salesTotal: SafeDecimal = SafeDecimal(0),
        verifiedSalesTotal: SafeDecimal = SafeDecimal(0),
        verifiedCost: SafeDecimal = SafeDecimal(0),
        verifiedGross: SafeDecimal = SafeDecimal(0),
        missingCostLines: Int64 = 0
    ) {
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
        self.shopItemId = shopItemId
        self.sku = sku
        self.productName = productName
        self.quantity = quantity
        self.salesTotal = salesTotal
        self.verifiedSalesTotal = verifiedSalesTotal
        self.verifiedCost = verifiedCost
        self.verifiedGross = verifiedGross
        self.missingCostLines = missingCostLines
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        shopName = (try? c.decode(String.self, forKey: .shopName)) ?? ""
        platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
        shopItemId = (try? c.decode(String.self, forKey: .shopItemId)) ?? ""
        sku = (try? c.decode(String.self, forKey: .sku)) ?? ""
        productName = (try? c.decode(String.self, forKey: .productName)) ?? ""
        quantity = (try? c.decode(Int64.self, forKey: .quantity)) ?? 0
        salesTotal = (try? c.decode(SafeDecimal.self, forKey: .salesTotal)) ?? SafeDecimal(0)
        verifiedSalesTotal = (try? c.decode(SafeDecimal.self, forKey: .verifiedSalesTotal)) ?? SafeDecimal(0)
        verifiedCost = (try? c.decode(SafeDecimal.self, forKey: .verifiedCost)) ?? SafeDecimal(0)
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
        missingCostLines = (try? c.decode(Int64.self, forKey: .missingCostLines)) ?? 0
    }
}

public struct OaOrderRankingRowDTO: Identifiable, Equatable, Sendable, Codable {
    public var key: String
    public var name: String
    public var platform: String
    public var orderCount: Int64
    public var payableAmount: SafeDecimal
    public var verifiedGross: SafeDecimal

    public var id: String { key.isEmpty ? name : key }

    enum CodingKeys: String, CodingKey {
        case key, name, platform
        case orderCount = "order_count"
        case payableAmount = "payable_amount"
        case verifiedGross = "verified_gross"
    }

    public init(key: String = "", name: String = "", platform: String = "", orderCount: Int64 = 0, payableAmount: SafeDecimal = SafeDecimal(0), verifiedGross: SafeDecimal = SafeDecimal(0)) {
        self.key = key
        self.name = name
        self.platform = platform
        self.orderCount = orderCount
        self.payableAmount = payableAmount
        self.verifiedGross = verifiedGross
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        key = (try? c.decode(String.self, forKey: .key)) ?? ""
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
        orderCount = (try? c.decode(Int64.self, forKey: .orderCount)) ?? 0
        payableAmount = (try? c.decode(SafeDecimal.self, forKey: .payableAmount)) ?? SafeDecimal(0)
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
    }
}

// MARK: - Recon Aggregator (aligned with 5c267c3 & c0ea9e1)

public enum ReconAggregator {
    /// 聚合全量分页店铺台账，精确处理父子行 KPI 口径并叠加订单成本回退参考字段。
    public static func buildShopLedger(
        rows: [OaOrderLedgerRowDTO],
        orderSummaryRows: [OaOrderSummaryRowDTO] = []
    ) -> [OaLedgerShopRecord] {
        // 按 shopId 汇总订单成本回退参考
        var orderRefByShop: [String: (sales: Decimal, cost: Decimal, gross: Decimal, verifiedSales: Decimal)] = [:]
        for s in orderSummaryRows where !s.shopId.isEmpty {
            var cur = orderRefByShop[s.shopId] ?? (0, 0, 0, 0)
            cur.sales += s.payableAmount.value
            cur.cost += s.costVerifiedTotal.value
            cur.gross += s.verifiedGross.value
            cur.verifiedSales += s.itemPayVerifiedTotal.value
            orderRefByShop[s.shopId] = cur
        }

        let grouped = Dictionary(grouping: rows) { "\($0.shopId)|\($0.period)" }
        var result: [OaLedgerShopRecord] = []

        for (_, groupRows) in grouped {
            guard let first = groupRows.first else { continue }
            let lines = groupRows.map { OaLedgerLine(lineName: $0.lineName, value: $0.amount.value, isSummary: $0.isSummary) }

            // 仅取父级汇总行，若无显式汇总行再按明细行分类累加，避免父子行重复计入
            let summaryLines = lines.filter(\.isSummary)
            let effectiveLines = summaryLines.isEmpty ? lines : summaryLines

            var primaryAmount: Decimal = 0
            var fulfillmentAndPromo: Decimal? = nil
            var goodsCost: Decimal? = nil
            var netProfit: Decimal? = nil

            for line in effectiveLines {
                let name = line.lineName
                if name.contains("实收") || name.contains("收入") || name.contains("销售额") || name.contains("营业") {
                    primaryAmount += line.value
                } else if name.contains("履约") || name.contains("推广") || name.contains("扣费") || name.contains("佣金") {
                    fulfillmentAndPromo = (fulfillmentAndPromo ?? 0) + line.value
                } else if name.contains("货品成本") || name.contains("商品成本") {
                    goodsCost = (goodsCost ?? 0) + line.value
                } else if name.contains("净利") || name.contains("盈亏") || name.contains("毛利") {
                    netProfit = (netProfit ?? 0) + line.value
                }
            }

            if primaryAmount == 0, let maxLine = effectiveLines.max(by: { $0.value < $1.value }) {
                primaryAmount = maxLine.value
            }

            let ref = orderRefByShop[first.shopId]
            let coverage: Decimal? = if let ref, ref.sales > 0 {
                min(Decimal(100), (ref.verifiedSales / ref.sales) * 100)
            } else {
                nil
            }

            result.append(OaLedgerShopRecord(
                shopId: first.shopId,
                shopName: first.shopName.isEmpty ? first.shopId : first.shopName,
                platform: first.platform,
                period: first.period,
                state: first.state.isEmpty ? "已对账" : first.state,
                primaryAmount: primaryAmount,
                fulfillmentAndPromo: fulfillmentAndPromo,
                goodsCost: goodsCost,
                netProfit: netProfit,
                lines: lines,
                orderSalesTotal: ref?.sales,
                orderVerifiedCost: ref?.cost,
                orderVerifiedGross: ref?.gross,
                orderCostCoverage: coverage
            ))
        }

        return result.sorted { $0.primaryAmount > $1.primaryAmount }
    }

    /// 聚合成店铺链接 P&L（Listing → SKU 明细行）。
    public static func buildListingPnL(rows: [OaOrderProductRowDTO]) -> [OaReconListingRecord] {
        let grouped = Dictionary(grouping: rows) { row -> String in
            let itemKey = row.shopItemId.isEmpty ? row.sku : row.shopItemId
            return "\(row.shopId)|\(itemKey)"
        }

        var listings: [OaReconListingRecord] = []
        for (key, items) in grouped {
            guard let first = items.first else { continue }
            var totalQty: Int64 = 0
            var sales: Decimal = 0
            var verifiedSales: Decimal = 0
            var verifiedCost: Decimal = 0
            var verifiedGross: Decimal = 0
            var missingLines: Int64 = 0

            let skuLines: [OaReconListingSkuLine] = items.map { row in
                totalQty += row.quantity
                sales += row.salesTotal.value
                verifiedSales += row.verifiedSalesTotal.value
                verifiedCost += row.verifiedCost.value
                verifiedGross += row.verifiedGross.value
                missingLines += row.missingCostLines

                let cov: Decimal = row.salesTotal.value > 0
                    ? min(Decimal(100), (row.verifiedSalesTotal.value / row.salesTotal.value) * 100)
                    : 0
                return OaReconListingSkuLine(
                    sku: row.sku,
                    productName: row.productName,
                    quantity: row.quantity,
                    salesTotal: row.salesTotal.value,
                    verifiedSalesTotal: row.verifiedSalesTotal.value,
                    verifiedCost: row.verifiedCost.value,
                    verifiedGross: row.verifiedGross.value,
                    costCoverage: cov,
                    missingCostLines: row.missingCostLines
                )
            }.sorted { $0.salesTotal > $1.salesTotal }

            let listingCoverage: Decimal = sales > 0
                ? min(Decimal(100), (verifiedSales / sales) * 100)
                : 0

            listings.append(OaReconListingRecord(
                key: key,
                shopId: first.shopId,
                shopName: first.shopName.isEmpty ? first.shopId : first.shopName,
                platform: first.platform,
                shopItemId: first.shopItemId.isEmpty ? first.sku : first.shopItemId,
                productName: first.productName,
                quantity: totalQty,
                salesTotal: sales,
                verifiedSalesTotal: verifiedSales,
                verifiedCost: verifiedCost,
                verifiedGross: verifiedGross,
                costCoverage: listingCoverage,
                missingCostLines: missingLines,
                skus: skuLines
            ))
        }

        return listings.sorted { $0.salesTotal > $1.salesTotal }
    }
}

// MARK: - Dashboard & Commerce Client

public struct DashboardClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listOrderSummary(from: String, to: String, shopId: String? = nil) async throws -> OaOrderResultDTO<OaOrderSummaryRowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/summary", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderSummaryRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/summary"
        )
        return resp.data ?? OaOrderResultDTO()
    }

    public func listOrderDetails(from: String, to: String, shopId: String? = nil, onlineOrderNo: String? = nil, offset: Int = 0) async throws -> OaOrderResultDTO<OaOrderDetailRowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/detail", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId), ("online_order_no", onlineOrderNo),
            ("offset", offset > 0 ? String(offset) : nil)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderDetailRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/detail"
        )
        return resp.data ?? OaOrderResultDTO()
    }

    public func listOrderLedger(from: String, to: String, shopId: String? = nil, offset: Int = 0) async throws -> OaOrderResultDTO<OaOrderLedgerRowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/ledger", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId), ("offset", offset > 0 ? String(offset) : nil)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderLedgerRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/ledger"
        )
        return resp.data ?? OaOrderResultDTO()
    }

    /// 全量分页拉取店铺对账台账（对齐 5c267c3 修复：循环拉取直至 has_more = false）。
    public func fetchAllOrderLedger(from: String, to: String, shopId: String? = nil, maxPages: Int = 25) async throws -> [OaOrderLedgerRowDTO] {
        var all: [OaOrderLedgerRowDTO] = []
        var offset = 0
        for _ in 0..<maxPages {
            let page = try await listOrderLedger(from: from, to: to, shopId: shopId, offset: offset)
            if page.rows.isEmpty { break }
            all.append(contentsOf: page.rows)
            if !page.hasMore { break }
            offset += page.rows.count
        }
        return all
    }

    public func listOrderProducts(from: String, to: String, shopId: String? = nil, sku: String? = nil, offset: Int = 0) async throws -> OaOrderResultDTO<OaOrderProductRowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/products", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId), ("sku", sku), ("offset", offset > 0 ? String(offset) : nil)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderProductRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/products"
        )
        return resp.data ?? OaOrderResultDTO()
    }

    public func listOrderRankings(from: String, to: String, shopId: String? = nil, group: String = "shop") async throws -> OaOrderResultDTO<OaOrderRankingRowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/rankings", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId), ("group", group)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderRankingRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/rankings"
        )
        return resp.data ?? OaOrderResultDTO()
    }
}

// MARK: - Supply Chain 360° (SCM) DTOs & Client

public enum ScmSection: String, CaseIterable, Identifiable, Sendable {
    case skus = "skus"
    case bottlenecks = "bottlenecks"
    case shopSkus = "shop-skus"
    case suppliers = "suppliers"
    case purchaseOrders = "purchase-orders"
    case purchaseOrderList = "purchase-order-list"
    case purchaseInouts = "purchase-inouts"
    case bom = "bom"
    case combinations = "combinations"
    case allocations = "allocations"
    case shopOrders = "shop-orders"
    case listingLinks = "listing-links"

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .skus: "SKU 总览"
        case .bottlenecks: "缺货瓶颈"
        case .shopSkus: "店铺 SKU"
        case .suppliers: "供应商"
        case .purchaseOrders: "在途采购行"
        case .purchaseOrderList: "采购单"
        case .purchaseInouts: "采购入出库"
        case .bom: "BOM 物料"
        case .combinations: "组合装"
        case .allocations: "调拨分配"
        case .shopOrders: "订单全景"
        case .listingLinks: "商品链接"
        }
    }

    public var sfSymbol: String {
        switch self {
        case .skus: "cube.box"
        case .bottlenecks: "exclamationmark.triangle"
        case .shopSkus: "storefront"
        case .suppliers: "building.2"
        case .purchaseOrders: "cart"
        case .purchaseOrderList: "doc.text"
        case .purchaseInouts: "arrow.left.arrow.right"
        case .bom: "list.bullet.indent"
        case .combinations: "square.stack.3d.up"
        case .allocations: "arrow.triangle.branch"
        case .shopOrders: "bag"
        case .listingLinks: "link"
        }
    }
}

public struct ScmSku360RowDTO: Identifiable, Equatable, Sendable, Codable {
    public var sku: String
    public var name: String
    public var category: String
    public var supplierName: String
    public var availableQty: Int64
    public var onOrderQty: Int64
    public var safetyStock: Int64
    public var avgDailySales: SafeDecimal
    public var daysOfSupply: SafeDecimal
    public var unitCost: SafeDecimal
    public var riskLevel: String

    public var id: String { sku }

    enum CodingKeys: String, CodingKey {
        case sku, name, category
        case supplierName = "supplier_name"
        case availableQty = "available_qty"
        case onOrderQty = "on_order_qty"
        case safetyStock = "safety_stock"
        case avgDailySales = "avg_daily_sales"
        case daysOfSupply = "days_of_supply"
        case unitCost = "unit_cost"
        case riskLevel = "risk_level"
    }

    public init(
        sku: String = "",
        name: String = "",
        category: String = "",
        supplierName: String = "",
        availableQty: Int64 = 0,
        onOrderQty: Int64 = 0,
        safetyStock: Int64 = 0,
        avgDailySales: SafeDecimal = SafeDecimal(0),
        daysOfSupply: SafeDecimal = SafeDecimal(0),
        unitCost: SafeDecimal = SafeDecimal(0),
        riskLevel: String = "normal"
    ) {
        self.sku = sku
        self.name = name
        self.category = category
        self.supplierName = supplierName
        self.availableQty = availableQty
        self.onOrderQty = onOrderQty
        self.safetyStock = safetyStock
        self.avgDailySales = avgDailySales
        self.daysOfSupply = daysOfSupply
        self.unitCost = unitCost
        self.riskLevel = riskLevel
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        sku = (try? c.decode(String.self, forKey: .sku)) ?? ""
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        category = (try? c.decode(String.self, forKey: .category)) ?? ""
        supplierName = (try? c.decode(String.self, forKey: .supplierName)) ?? ""
        availableQty = (try? c.decode(Int64.self, forKey: .availableQty)) ?? 0
        onOrderQty = (try? c.decode(Int64.self, forKey: .onOrderQty)) ?? 0
        safetyStock = (try? c.decode(Int64.self, forKey: .safetyStock)) ?? 0
        avgDailySales = (try? c.decode(SafeDecimal.self, forKey: .avgDailySales)) ?? SafeDecimal(0)
        daysOfSupply = (try? c.decode(SafeDecimal.self, forKey: .daysOfSupply)) ?? SafeDecimal(0)
        unitCost = (try? c.decode(SafeDecimal.self, forKey: .unitCost)) ?? SafeDecimal(0)
        riskLevel = (try? c.decode(String.self, forKey: .riskLevel)) ?? "normal"
    }
}

public struct ScmGenericRowDTO: Identifiable, Equatable, Sendable {
    public let id: String
    public let primary: String
    public let secondary: String
    public let metricLeft: String
    public let metricRight: String
    public let status: String
    public let rawFields: [String: String]

    public init(id: String = UUID().uuidString, primary: String, secondary: String, metricLeft: String, metricRight: String, status: String, rawFields: [String: String] = [:]) {
        self.id = id
        self.primary = primary
        self.secondary = secondary
        self.metricLeft = metricLeft
        self.metricRight = metricRight
        self.status = status
        self.rawFields = rawFields
    }
}

/// 供应链 360° 客户端（全面覆盖 12 个 `/oa-api/scm/*` 视图）。
public struct ScmClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listSkus(query: String? = nil, limit: Int = 60, offset: Int = 0) async throws -> OaOrderResultDTO<ScmSku360RowDTO> {
        let path = YongboHTTPTransport.buildQuery("/oa-api/scm/skus", parameters: [
            ("q", query), ("limit", String(limit)), ("offset", offset > 0 ? String(offset) : nil)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<ScmSku360RowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/scm/skus"
        )
        return resp.data ?? OaOrderResultDTO()
    }

    public func listGenericSection(_ section: ScmSection, query: String? = nil, shopId: String? = nil, sku: String? = nil) async throws -> [ScmGenericRowDTO] {
        let endpoint = "/oa-api/scm/\(section.rawValue)"
        let path = YongboHTTPTransport.buildQuery(endpoint, parameters: [
            ("q", query), ("shop_id", shopId), ("sku", sku)
        ])
        let raw = try await transport.sendRawJSON(method: "GET", pathAndQuery: path, pathTemplate: endpoint)
        guard let root = try? JSONSerialization.jsonObject(with: raw) as? [String: Any],
              let dataObj = root["data"] as? [String: Any],
              let rows = (dataObj["rows"] as? [[String: Any]]) ?? (dataObj["items"] as? [[String: Any]]) else {
            return []
        }

        return rows.enumerated().map { idx, row in
            var stringMap: [String: String] = [:]
            for (k, v) in row {
                stringMap[k] = "\(v)"
            }
            let primary = stringMap["sku"] ?? stringMap["po_no"] ?? stringMap["supplier_name"] ?? stringMap["online_order_no"] ?? stringMap["shop_item_id"] ?? "记录 #\(idx + 1)"
            let secondary = stringMap["name"] ?? stringMap["product_name"] ?? stringMap["warehouse_name"] ?? stringMap["shop_name"] ?? stringMap["contact"] ?? ""
            let metricLeft = stringMap["available_qty"] ?? stringMap["qty"] ?? stringMap["quantity"] ?? stringMap["order_count"] ?? ""
            let metricRight = stringMap["amount"] ?? stringMap["unit_cost"] ?? stringMap["days_of_supply"] ?? stringMap["payable_amount"] ?? ""
            let status = stringMap["status"] ?? stringMap["risk_level"] ?? stringMap["state"] ?? "正常"
            return ScmGenericRowDTO(
                id: "\(section.rawValue)-\(idx)-\(primary)",
                primary: primary,
                secondary: secondary,
                metricLeft: metricLeft,
                metricRight: metricRight,
                status: status,
                rawFields: stringMap
            )
        }
    }
}
