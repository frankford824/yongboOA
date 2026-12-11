import Foundation

// MARK: - Platform Normalization (1:1 with Windows WorkspaceStore.NormalizePlatform)

public enum PlatformNormalizer {
    public static func normalize(_ platform: String?) -> String {
        let raw = (platform ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        switch raw.lowercased() {
        case "tb", "taobao", "淘宝": return "淘宝"
        case "tm", "tmall", "天猫": return "天猫"
        case "pdd", "pinduoduo", "拼多多": return "拼多多"
        case "xhs", "xiaohongshu", "小红书": return "小红书"
        case "dy", "douyin", "抖音": return "抖音"
        case "jd", "jingdong", "京东": return "京东"
        case "1688", "alibaba": return "1688"
        case "shein", "希音": return "SHEIN"
        case "ks", "kuaishou", "快手": return "快手"
        case "wx", "wechat", "微信", "微信小店", "视频号": return "微信小店"
        case "": return "平台"
        default: return raw
        }
    }

    public static func mapOrderStatus(_ status: String?) -> String {
        let raw = (status ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        switch raw.lowercased() {
        case "sent", "shipped", "delivered": return "已发货"
        case "waitdeliver", "wait_deliver", "waitoutersent", "pending_ship", "unshipped": return "待发货"
        case "waitconfirm", "wait_confirm", "waitaudit", "wait_audit": return "待审核"
        case "delivering": return "发货中"
        case "question", "abnormal": return "异常单"
        case "merged": return "已合并"
        case "split": return "已拆分"
        case "waitpay", "wait_pay": return "待付款"
        case "cancelled", "canceled", "closed": return "已取消"
        case "refunded", "returned": return "已退款"
        case "completed", "finished", "success": return "已完成"
        case "": return "已同步"
        default: return raw
        }
    }

    public static func mapLedgerState(_ state: String?) -> String {
        let raw = (state ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        switch raw.lowercased() {
        case "open", "pending", "draft": return "核对中"
        case "closed", "locked", "settled", "finalized": return "已结账"
        case "": return "核对中"
        default: return raw
        }
    }
}

// MARK: - Commerce / Orders / Recon DTOs (aligned with origin/windows @ 6023fe7)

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
    public var hasVerifiedGross: Bool
    public var verifiedCoverage: SafeDecimal
    public var verifiedStatus: String?

    public var shopId: String { shopIdRaw?.stringValue ?? "" }
    public var id: String { "\(day)-\(shopId)-\(platform)" }

    /// 1:1 对齐 Windows：payable_amount 为 0 时回退 item_pay_total
    public var effectiveRevenue: Decimal {
        payableAmount.value != 0 ? payableAmount.value : itemPayTotal.value
    }

    public var effectiveGross: Decimal {
        hasVerifiedGross ? verifiedGross.value : max(Decimal(0), effectiveRevenue - costVerifiedTotal.value)
    }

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
        self.hasVerifiedGross = true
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
        if c.contains(.verifiedGross) {
            // 对齐 Windows JsonElement?.HasValue：当后端显式返回 "verified_gross": null 时按 0 处理，绝不回退 rev - cost 虚增毛利
            verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
            hasVerifiedGross = true
        } else {
            verifiedGross = SafeDecimal(0)
            hasVerifiedGross = false
        }
        verifiedCoverage = (try? c.decode(SafeDecimal.self, forKey: .verifiedCoverage)) ?? SafeDecimal(0)
        verifiedStatus = try? c.decode(String.self, forKey: .verifiedStatus)
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(day, forKey: .day)
        try c.encodeIfPresent(shopIdRaw, forKey: .shopIdRaw)
        try c.encode(platform, forKey: .platform)
        try c.encode(orderCount, forKey: .orderCount)
        try c.encode(payableAmount, forKey: .payableAmount)
        try c.encode(itemPayTotal, forKey: .itemPayTotal)
        try c.encode(itemPayVerifiedTotal, forKey: .itemPayVerifiedTotal)
        try c.encode(costVerifiedTotal, forKey: .costVerifiedTotal)
        try c.encode(verifiedGross, forKey: .verifiedGross)
        try c.encode(verifiedCoverage, forKey: .verifiedCoverage)
        try c.encodeIfPresent(verifiedStatus, forKey: .verifiedStatus)
    }
}

public struct OaOrderDetailRowDTO: Identifiable, Equatable, Sendable, Codable {
    public var orderIdRaw: JSONValue?
    public var onlineOrderNo: String
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String
    public var orderTime: String
    public var status: String
    public var isValid: Bool
    public var isBrush: Bool
    public var payableAmount: SafeDecimal
    public var collectedAmount: SafeDecimal
    public var costVerifiedTotal: SafeDecimal
    public var verifiedGross: SafeDecimal
    public var itemCount: Int
    public var buyerNick: String

    public var orderId: String { orderIdRaw?.stringValue ?? onlineOrderNo }
    public var shopId: String { shopIdRaw?.stringValue ?? "" }
    public var id: String { "\(orderId)-\(onlineOrderNo)-\(shopId)" }

    enum CodingKeys: String, CodingKey {
        case orderIdRaw = "order_id"
        case onlineOrderNo = "online_order_no"
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform
        case orderTime = "order_time"
        case status
        case isValid = "is_valid"
        case isBrush = "is_brush"
        case payableAmount = "payable_amount"
        case collectedAmount = "collected_amount"
        case costVerifiedTotal = "cost_verified_total"
        case verifiedGross = "verified_gross"
        case itemCount = "item_count"
        case buyerNick = "buyer_nick"
    }

    public init(
        orderIdRaw: JSONValue? = nil,
        onlineOrderNo: String = "",
        shopIdRaw: JSONValue? = nil,
        shopName: String = "",
        platform: String = "",
        orderTime: String = "",
        status: String = "",
        isValid: Bool = true,
        isBrush: Bool = false,
        payableAmount: SafeDecimal = SafeDecimal(0),
        collectedAmount: SafeDecimal = SafeDecimal(0),
        costVerifiedTotal: SafeDecimal = SafeDecimal(0),
        verifiedGross: SafeDecimal = SafeDecimal(0),
        itemCount: Int = 0,
        buyerNick: String = ""
    ) {
        self.orderIdRaw = orderIdRaw
        self.onlineOrderNo = onlineOrderNo
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
        self.orderTime = orderTime
        self.status = status
        self.isValid = isValid
        self.isBrush = isBrush
        self.payableAmount = payableAmount
        self.collectedAmount = collectedAmount
        self.costVerifiedTotal = costVerifiedTotal
        self.verifiedGross = verifiedGross
        self.itemCount = itemCount
        self.buyerNick = buyerNick
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        orderIdRaw = try? c.decode(JSONValue.self, forKey: .orderIdRaw)
        let rawNo = (try? c.decode(String.self, forKey: .onlineOrderNo)) ?? ""
        onlineOrderNo = rawNo.isEmpty ? (orderIdRaw?.stringValue ?? "") : rawNo
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        shopName = (try? c.decode(String.self, forKey: .shopName)) ?? ""
        platform = PlatformNormalizer.normalize(try? c.decode(String.self, forKey: .platform))
        orderTime = (try? c.decode(String.self, forKey: .orderTime)) ?? ""
        status = PlatformNormalizer.mapOrderStatus(try? c.decode(String.self, forKey: .status))
        isValid = Self.decodeFlexBool(try? c.decode(JSONValue.self, forKey: .isValid), defaultValue: true)
        isBrush = Self.decodeFlexBool(try? c.decode(JSONValue.self, forKey: .isBrush), defaultValue: false)
        payableAmount = (try? c.decode(SafeDecimal.self, forKey: .payableAmount)) ?? SafeDecimal(0)
        collectedAmount = (try? c.decode(SafeDecimal.self, forKey: .collectedAmount)) ?? SafeDecimal(0)
        costVerifiedTotal = (try? c.decode(SafeDecimal.self, forKey: .costVerifiedTotal)) ?? SafeDecimal(0)
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
        itemCount = (try? c.decode(Int.self, forKey: .itemCount)) ?? 0
        buyerNick = (try? c.decode(String.self, forKey: .buyerNick)) ?? ""
    }

    public func resolvedShopName(using shopLookup: [String: OaShopRecord]) -> String {
        if !shopName.isEmpty { return shopName }
        if let rec = shopLookup[shopId] { return rec.shopName }
        return shopId.isEmpty ? "默认店铺" : "店铺 #\(shopId)"
    }

    private static func decodeFlexBool(_ val: JSONValue?, defaultValue: Bool) -> Bool {
        guard let val else { return defaultValue }
        switch val {
        case .bool(let b): return b
        case .int(let i): return i != 0
        case .double(let d): return d != 0
        case .string(let s):
            let l = s.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if l == "1" || l == "true" { return true }
            if l == "0" || l == "false" { return false }
            return defaultValue
        default: return defaultValue
        }
    }
}

public struct OaOrderLedgerRowDTO: Equatable, Sendable, Codable {
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String
    public var period: String
    public var state: String
    public var computedAt: String?
    public var lineId: String
    public var lineName: String
    public var amount: SafeDecimal
    public var isSummary: Bool

    public var shopId: String { shopIdRaw?.stringValue ?? "" }

    enum CodingKeys: String, CodingKey {
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform, period, state
        case computedAt = "computed_at"
        case lineId = "line_id"
        case name
        case value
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
        computedAt: String? = nil,
        lineId: String = "",
        lineName: String = "",
        amount: SafeDecimal = SafeDecimal(0),
        isSummary: Bool = false
    ) {
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
        self.period = period
        self.state = state
        self.computedAt = computedAt
        self.lineId = lineId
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
        computedAt = try? c.decode(String.self, forKey: .computedAt)
        lineId = (try? c.decode(String.self, forKey: .lineId)) ?? ""
        let realName = (try? c.decode(String.self, forKey: .name)) ?? ""
        let legacyName = (try? c.decode(String.self, forKey: .lineName)) ?? ""
        lineName = !realName.isEmpty ? realName : (!legacyName.isEmpty ? legacyName : lineId)

        if let realVal = try? c.decode(SafeDecimal.self, forKey: .value) {
            amount = realVal
        } else {
            amount = (try? c.decode(SafeDecimal.self, forKey: .amount)) ?? SafeDecimal(0)
        }

        if let explicit = try? c.decode(Bool.self, forKey: .isSummary) {
            isSummary = explicit
        } else {
            // 对齐 Windows：g_* 组汇总行与 net_profit 属于父级汇总行
            let lower = lineId.lowercased()
            isSummary = lower.hasPrefix("g_") || lower == "net_profit" || lower == "n_receipt"
        }
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encodeIfPresent(shopIdRaw, forKey: .shopIdRaw)
        try c.encode(shopName, forKey: .shopName)
        try c.encode(platform, forKey: .platform)
        try c.encode(period, forKey: .period)
        try c.encode(state, forKey: .state)
        try c.encodeIfPresent(computedAt, forKey: .computedAt)
        try c.encode(lineId, forKey: .lineId)
        try c.encode(lineName, forKey: .name)
        try c.encode(amount, forKey: .value)
        try c.encode(isSummary, forKey: .isSummary)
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
        case itemPayTotal = "item_pay_total"
        case itemPayVerifiedTotal = "item_pay_verified_total"
        case costVerifiedTotal = "cost_verified_total"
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
        shopItemId = (try? c.decode(JSONValue.self, forKey: .shopItemId))?.stringValue ?? ""
        sku = (try? c.decode(String.self, forKey: .sku)) ?? ""
        productName = (try? c.decode(String.self, forKey: .productName)) ?? ""

        let qtyDec = (try? c.decode(SafeDecimal.self, forKey: .quantity)) ?? SafeDecimal(0)
        quantity = NSDecimalNumber(decimal: qtyDec.value).int64Value

        if let v = try? c.decode(SafeDecimal.self, forKey: .itemPayTotal) {
            salesTotal = v
        } else {
            salesTotal = (try? c.decode(SafeDecimal.self, forKey: .salesTotal)) ?? SafeDecimal(0)
        }
        if let v = try? c.decode(SafeDecimal.self, forKey: .itemPayVerifiedTotal) {
            verifiedSalesTotal = v
        } else {
            verifiedSalesTotal = (try? c.decode(SafeDecimal.self, forKey: .verifiedSalesTotal)) ?? SafeDecimal(0)
        }
        if let v = try? c.decode(SafeDecimal.self, forKey: .costVerifiedTotal) {
            verifiedCost = v
        } else {
            verifiedCost = (try? c.decode(SafeDecimal.self, forKey: .verifiedCost)) ?? SafeDecimal(0)
        }
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)

        let missDec = (try? c.decode(SafeDecimal.self, forKey: .missingCostLines)) ?? SafeDecimal(0)
        missingCostLines = NSDecimalNumber(decimal: missDec.value).int64Value
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encodeIfPresent(shopIdRaw, forKey: .shopIdRaw)
        try c.encode(shopName, forKey: .shopName)
        try c.encode(platform, forKey: .platform)
        try c.encode(shopItemId, forKey: .shopItemId)
        try c.encode(sku, forKey: .sku)
        try c.encode(productName, forKey: .productName)
        try c.encode(quantity, forKey: .quantity)
        try c.encode(salesTotal, forKey: .itemPayTotal)
        try c.encode(verifiedSalesTotal, forKey: .itemPayVerifiedTotal)
        try c.encode(verifiedCost, forKey: .costVerifiedTotal)
        try c.encode(verifiedGross, forKey: .verifiedGross)
        try c.encode(missingCostLines, forKey: .missingCostLines)
    }
}

public struct OaOrderRankingRowDTO: Identifiable, Equatable, Sendable, Codable {
    public var key: String
    public var shopIdRaw: JSONValue?
    public var name: String
    public var platform: String
    public var orderCount: Int64
    public var payableAmount: SafeDecimal
    public var verifiedGross: SafeDecimal
    public var growthRate: SafeDecimal?

    public var shopId: String {
        if let s = shopIdRaw?.stringValue, !s.isEmpty { return s }
        return key
    }

    public var id: String { !shopId.isEmpty ? shopId : name }

    enum CodingKeys: String, CodingKey {
        case key, title, name, platform
        case shopIdRaw = "shop_id"
        case orderCount = "order_count"
        case payableAmount = "payable_amount"
        case itemPayTotal = "item_pay_total"
        case verifiedGross = "verified_gross"
        case growthRate = "growth_rate"
    }

    public init(
        key: String = "",
        shopIdRaw: JSONValue? = nil,
        name: String = "",
        platform: String = "",
        orderCount: Int64 = 0,
        payableAmount: SafeDecimal = SafeDecimal(0),
        verifiedGross: SafeDecimal = SafeDecimal(0),
        growthRate: SafeDecimal? = nil
    ) {
        self.key = key
        self.shopIdRaw = shopIdRaw
        self.name = name
        self.platform = platform
        self.orderCount = orderCount
        self.payableAmount = payableAmount
        self.verifiedGross = verifiedGross
        self.growthRate = growthRate
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        let rawKey = (try? c.decode(String.self, forKey: .key)) ?? ""
        key = !rawKey.isEmpty ? rawKey : (shopIdRaw?.stringValue ?? "")
        let rawTitle = (try? c.decode(String.self, forKey: .title)) ?? ""
        let rawName = (try? c.decode(String.self, forKey: .name)) ?? ""
        name = !rawTitle.isEmpty ? rawTitle : rawName
        platform = PlatformNormalizer.normalize(try? c.decode(String.self, forKey: .platform))

        let ordDec = (try? c.decode(SafeDecimal.self, forKey: .orderCount)) ?? SafeDecimal(0)
        orderCount = NSDecimalNumber(decimal: ordDec.value).int64Value

        let pay = (try? c.decode(SafeDecimal.self, forKey: .payableAmount)) ?? SafeDecimal(0)
        let itemPay = (try? c.decode(SafeDecimal.self, forKey: .itemPayTotal)) ?? SafeDecimal(0)
        payableAmount = pay.value != 0 ? pay : itemPay
        verifiedGross = (try? c.decode(SafeDecimal.self, forKey: .verifiedGross)) ?? SafeDecimal(0)
        growthRate = try? c.decode(SafeDecimal.self, forKey: .growthRate)
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(key, forKey: .key)
        try c.encodeIfPresent(shopIdRaw, forKey: .shopIdRaw)
        try c.encode(name, forKey: .name)
        try c.encode(platform, forKey: .platform)
        try c.encode(orderCount, forKey: .orderCount)
        try c.encode(payableAmount, forKey: .payableAmount)
        try c.encode(verifiedGross, forKey: .verifiedGross)
        try c.encodeIfPresent(growthRate, forKey: .growthRate)
    }
}

// MARK: - Recon Aggregator (1:1 aligned with Windows WorkspaceStore.RefreshLiveReconAsync)

public enum ReconAggregator {
    /// 聚合全量分页店铺台账，严格对齐 Windows `line_id` 父子行 KPI 口径并叠加订单成本回退参考字段。
    public static func buildShopLedger(
        rows: [OaOrderLedgerRowDTO],
        orderSummaryRows: [OaOrderSummaryRowDTO] = [],
        shopLookup: [String: OaShopRecord] = [:]
    ) -> [OaLedgerShopRecord] {
        // 按 shopId 汇总订单成本回退参考
        var orderRefByShop: [String: (sales: Decimal, cost: Decimal, gross: Decimal, verifiedSales: Decimal)] = [:]
        for s in orderSummaryRows where !s.shopId.isEmpty {
            var cur = orderRefByShop[s.shopId] ?? (0, 0, 0, 0)
            cur.sales += s.effectiveRevenue
            cur.cost += s.costVerifiedTotal.value
            cur.gross += s.effectiveGross
            cur.verifiedSales += s.itemPayVerifiedTotal.value
            orderRefByShop[s.shopId] = cur
        }

        let grouped = Dictionary(grouping: rows) { "\($0.shopId)|\($0.period)" }
        var result: [OaLedgerShopRecord] = []

        for (_, groupRows) in grouped {
            guard let first = groupRows.first else { continue }
            let lines = groupRows.map { OaLedgerLine(lineName: $0.lineName, value: $0.amount.value, isSummary: $0.isSummary) }

            func lineVal(_ id: String) -> Decimal? {
                groupRows.first(where: { $0.lineId.caseInsensitiveCompare(id) == .orderedSame })?.amount.value
            }

            let hasStructuredLineIds = groupRows.contains { !$0.lineId.isEmpty }
            var primaryAmount: Decimal = 0
            var fulfillmentAndPromo: Decimal? = nil
            var goodsCost: Decimal? = nil
            var netProfit: Decimal? = nil

            if hasStructuredLineIds {
                primaryAmount = lineVal("g_revenue") ?? lineVal("n_receipt") ?? 0
                let ful = lineVal("g_fulfillment")
                let promo = lineVal("g_promotion")
                if ful != nil || promo != nil {
                    fulfillmentAndPromo = (ful ?? 0) + (promo ?? 0)
                }
                goodsCost = lineVal("g_goods")
                netProfit = lineVal("net_profit")
            } else {
                // 兼容不含 line_id 的测试/离线数据
                let summaryLines = lines.filter(\.isSummary)
                let effectiveLines = summaryLines.isEmpty ? lines : summaryLines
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
            }

            let ref = orderRefByShop[first.shopId]
            let coverage: Decimal? = if let ref, ref.sales > 0 {
                min(Decimal(100), (ref.verifiedSales / ref.sales) * 100)
            } else {
                nil
            }

            let shopRec = shopLookup[first.shopId]
            let resolvedShopName = !first.shopName.isEmpty
                ? first.shopName
                : (shopRec?.shopName ?? (first.shopId.isEmpty ? "默认店铺" : "店铺 #\(first.shopId)"))
            let resolvedPlatform = !first.platform.isEmpty
                ? PlatformNormalizer.normalize(first.platform)
                : (shopRec?.platform ?? "平台")

            result.append(OaLedgerShopRecord(
                shopId: first.shopId,
                shopName: resolvedShopName,
                platform: resolvedPlatform,
                period: first.period,
                state: PlatformNormalizer.mapLedgerState(first.state),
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

        return result.sorted { lhs, rhs in
            let lHasVal = lhs.primaryAmount != 0 || (lhs.netProfit ?? 0) != 0 || (lhs.orderSalesTotal ?? 0) != 0
            let rHasVal = rhs.primaryAmount != 0 || (rhs.netProfit ?? 0) != 0 || (rhs.orderSalesTotal ?? 0) != 0
            if lHasVal != rHasVal { return lHasVal && !rHasVal }
            if lhs.period != rhs.period { return lhs.period > rhs.period }
            return (lhs.primaryAmount != 0 ? lhs.primaryAmount : (lhs.orderSalesTotal ?? 0)) >
                   (rhs.primaryAmount != 0 ? rhs.primaryAmount : (rhs.orderSalesTotal ?? 0))
        }
    }

    /// 聚合成店铺链接 P&L（Listing → SKU 明细行）。
    public static func buildListingPnL(
        rows: [OaOrderProductRowDTO],
        shopLookup: [String: OaShopRecord] = [:]
    ) -> [OaReconListingRecord] {
        let grouped = Dictionary(grouping: rows) { row -> String in
            let itemKey = row.shopItemId.isEmpty ? (row.sku.isEmpty ? "未关联链接" : row.sku) : row.shopItemId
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
                    productName: row.productName.isEmpty ? (row.sku.isEmpty ? first.shopItemId : row.sku) : row.productName,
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

            let shopRec = shopLookup[first.shopId]
            let resolvedShopName = !first.shopName.isEmpty
                ? first.shopName
                : (shopRec?.shopName ?? (first.shopId.isEmpty ? "默认店铺" : "店铺 #\(first.shopId)"))
            let resolvedPlatform = !first.platform.isEmpty
                ? PlatformNormalizer.normalize(first.platform)
                : (shopRec?.platform ?? "平台")
            let bestName = skuLines.first(where: { !$0.productName.isEmpty })?.productName ?? first.shopItemId

            listings.append(OaReconListingRecord(
                key: key,
                shopId: first.shopId,
                shopName: resolvedShopName,
                platform: resolvedPlatform,
                shopItemId: first.shopItemId.isEmpty ? first.sku : first.shopItemId,
                productName: bestName,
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

public struct OaOrderHistoricalLineDTO: Identifiable, Equatable, Sendable, Codable {
    public var lineIdRaw: JSONValue?
    public var sku: String
    public var productName: String
    public var quantity: String
    public var unitCost: String
    public var costAmount: String
    public var costSource: String
    public var costStatus: String
    public var costTier: String

    public var id: String { "\(lineIdRaw?.stringValue ?? "")-\(sku)-\(quantity)" }

    enum CodingKeys: String, CodingKey {
        case lineIdRaw = "sub_order_id"
        case sku
        case productName = "product_name"
        case quantity
        case unitCost = "unit_cost"
        case costAmount = "cost_amount"
        case costSource = "cost_source"
        case costStatus = "cost_status"
        case costTier = "cost_tier"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        lineIdRaw = try? c.decode(JSONValue.self, forKey: .lineIdRaw)
        sku = (try? c.decode(String.self, forKey: .sku)) ?? ""
        productName = (try? c.decode(String.self, forKey: .productName)) ?? ""
        quantity = (try? c.decode(JSONValue.self, forKey: .quantity))?.stringValue ?? "1"
        unitCost = (try? c.decode(JSONValue.self, forKey: .unitCost))?.stringValue ?? ""
        costAmount = (try? c.decode(JSONValue.self, forKey: .costAmount))?.stringValue ?? ""
        costSource = (try? c.decode(String.self, forKey: .costSource)) ?? ""
        costStatus = (try? c.decode(String.self, forKey: .costStatus)) ?? ""
        costTier = (try? c.decode(String.self, forKey: .costTier)) ?? ""
    }
}

// MARK: - Dashboard & Commerce Client

public struct DashboardClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listOrderLines(from: String, to: String, shopId: String, onlineOrderNo: String, offset: Int = 0) async throws -> [OaOrderHistoricalLineDTO] {
        let path = YongboHTTPTransport.buildQuery("/oa-api/orders/order-lines", parameters: [
            ("from", from), ("to", to), ("shop_id", shopId), ("online_order_no", onlineOrderNo),
            ("offset", offset > 0 ? String(offset) : nil)
        ])
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaOrderHistoricalLineDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/orders/order-lines"
        )
        return resp.data?.rows ?? []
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

    /// 1:1 对齐 Windows DashboardClient.GetDataAlertsRawAsync + ParseDataAlerts
    public func getDataAlerts() async throws -> [OaDataAlertRecord] {
        let raw = try await transport.sendRawJSON(
            method: "GET", pathAndQuery: "/oa-api/data-alerts", pathTemplate: "/oa-api/data-alerts"
        )
        return Self.parseDataAlerts(raw)
    }

    public static func parseDataAlerts(_ rawData: Data) -> [OaDataAlertRecord] {
        guard let root = try? JSONSerialization.jsonObject(with: rawData) as? [String: Any] else { return [] }
        let dataNode = root["data"] ?? root
        let arr: [[String: Any]]
        if let list = dataNode as? [[String: Any]] {
            arr = list
        } else if let obj = dataNode as? [String: Any] {
            arr = (obj["items"] as? [[String: Any]])
                ?? (obj["alerts"] as? [[String: Any]])
                ?? (obj["rows"] as? [[String: Any]])
                ?? []
        } else {
            return []
        }

        return arr.prefix(8).enumerated().map { idx, item in
            let kind = (item["kind"] as? String) ?? ""
            var title = (item["title"] as? String)
                ?? (item["name"] as? String)
                ?? (item["shop_name"] as? String)
                ?? (item["code"] as? String)
                ?? "数据异常提示"
            var detail = (item["message"] as? String)
                ?? (item["detail"] as? String)
                ?? (item["reason"] as? String)
                ?? ""

            if kind.caseInsensitiveCompare("scm_daily_brief") == .orderedSame,
               detail.isEmpty,
               let detailsObj = item["details"] as? [String: Any] {
                var parts: [String] = []
                if let tr = detailsObj["top_transfers"] as? [Any], !tr.isEmpty {
                    parts.append("可优先调拨 \(tr.count) 款")
                }
                if let bn = detailsObj["top_bottlenecks"] as? [Any], !bn.isEmpty {
                    parts.append("材料包瓶颈 \(bn.count) 款")
                }
                if let so = detailsObj["top_stockouts"] as? [Any], !so.isEmpty {
                    parts.append("紧急缺货 \(so.count) 款")
                }
                if !parts.isEmpty { detail = parts.joined(separator: " · ") }
                if title == "数据异常提示" { title = "供应链 360° 每日简报" }
            }

            let rawSev = ((item["severity"] as? String) ?? (item["level"] as? String) ?? "warn").lowercased()
            let sev = (rawSev == "critical" || rawSev == "error" || rawSev == "high") ? "critical" : "warning"
            let target: OaModule = kind.lowercased().contains("scm") ? .goods : .recon
            return OaDataAlertRecord(id: "alert-\(idx)-\(title)", title: title, detail: detail, severity: sev, targetModule: target)
        }
    }
}

// MARK: - Supply Chain 360° (SCM) DTOs & Client (1:1 aligned with ScmDtos.cs)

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

    /// 顶栏可独立浏览的供应链视图（BOM / 组合装 / 进出仓明细需绑定具体 SKU 或 PO，改在右侧检查器内自动联动拉取）。
    public static let topLevelTabs: [ScmSection] = [
        .skus, .listingLinks, .shopSkus, .purchaseOrderList, .purchaseOrders, .suppliers, .bottlenecks, .allocations, .shopOrders
    ]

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

public struct ScmOverviewRowDTO: Equatable, Sendable, Codable {
    public var metricGroup: String
    public var bucketKey: String
    public var skuCount: Int64
    public var orderRowCount: Int64
    public var gmv30d: SafeDecimal?
    public var inventoryValueCny: SafeDecimal?
    public var openPoAmountCny: SafeDecimal?
    public var refreshedAt: String?

    enum CodingKeys: String, CodingKey {
        case metricGroup = "metric_group"
        case bucketKey = "bucket_key"
        case skuCount = "sku_count"
        case orderRowCount = "order_row_count"
        case gmv30d = "gmv_30d"
        case inventoryValueCny = "inventory_value_cny"
        case openPoAmountCny = "open_po_amount_cny"
        case refreshedAt = "refreshed_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        metricGroup = (try? c.decode(String.self, forKey: .metricGroup)) ?? ""
        bucketKey = (try? c.decode(String.self, forKey: .bucketKey)) ?? ""
        skuCount = (try? c.decode(Int64.self, forKey: .skuCount)) ?? 0
        orderRowCount = (try? c.decode(Int64.self, forKey: .orderRowCount)) ?? 0
        gmv30d = try? c.decode(SafeDecimal.self, forKey: .gmv30d)
        inventoryValueCny = try? c.decode(SafeDecimal.self, forKey: .inventoryValueCny)
        openPoAmountCny = try? c.decode(SafeDecimal.self, forKey: .openPoAmountCny)
        refreshedAt = try? c.decode(String.self, forKey: .refreshedAt)
    }
}

public struct ScmFreshnessRowDTO: Equatable, Sendable, Codable {
    public var domain: String
    public var generation: Int64
    public var publishedAt: String?

    enum CodingKeys: String, CodingKey {
        case domain, generation
        case publishedAt = "published_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        domain = (try? c.decode(String.self, forKey: .domain)) ?? ""
        generation = (try? c.decode(Int64.self, forKey: .generation)) ?? 0
        publishedAt = try? c.decode(String.self, forKey: .publishedAt)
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
    public var actionTag: String
    public var qty30d: Int64
    public var gmv30d: SafeDecimal?

    public var id: String { sku }

    /// 1:1 对齐 Windows ScmActionTagCatalog（13 项决策标签完整字典，零原始英文枚举泄露）
    public var actionTagLabel: String {
        switch actionTag.trimmingCharacters(in: .whitespacesAndNewlines).uppercased() {
        case "TRANSFER_SHEIN": "希音调拨"
        case "TRANSFER_SIXIAN": "泗县调拨"
        case "EXPEDITE_PO": "催在途PO"
        case "URGENT_REORDER": "紧急补货"
        case "REORDER_SOON": "即将断货"
        case "OVERSTOCK_ALERT": "滞销积压"
        case "HEALTHY", "NORMAL": "库存健康"
        case "CUSTOM_MADE": "按单定制"
        case "PACKAGING_MATERIAL": "包材耗材"
        case "DROPSHIP_OR_VIRTUAL": "代发/虚拟"
        case "COMBINE_PARENT": "组合父码"
        case "KIT_PARENT": "材料包父码"
        case "UNLINKED": "未关联"
        case "": riskLevel == "high" ? "缺货风险" : "库存健康"
        default: actionTag
        }
    }

    /// 语义色调（bad | gold | good | accent | neutral）
    public var actionTagToneKey: String {
        switch actionTag.trimmingCharacters(in: .whitespacesAndNewlines).uppercased() {
        case "TRANSFER_SHEIN", "TRANSFER_SIXIAN", "EXPEDITE_PO", "URGENT_REORDER":
            "bad"
        case "REORDER_SOON", "OVERSTOCK_ALERT":
            "gold"
        case "HEALTHY", "NORMAL":
            "good"
        case "COMBINE_PARENT", "KIT_PARENT":
            "accent"
        case "CUSTOM_MADE", "PACKAGING_MATERIAL", "DROPSHIP_OR_VIRTUAL", "UNLINKED":
            "neutral"
        case "":
            riskLevel == "high" ? "bad" : "good"
        default:
            "neutral"
        }
    }

    public var isUrgentRisk: Bool {
        let tag = actionTag.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        return ["URGENT_REORDER", "EXPEDITE_PO", "TRANSFER_SHEIN", "TRANSFER_SIXIAN"].contains(tag)
            || riskLevel == "high"
            || (safetyStock > 0 && availableQty < safetyStock)
    }

    enum CodingKeys: String, CodingKey {
        // Real /oa-api/scm/skus keys
        case actionTag = "action_tag"
        case skuId = "sku_id"
        case skuName = "sku_name"
        case vcName = "vc_name"
        case effectiveSupplierName = "effective_supplier_name"
        case mainQty = "main_qty"
        case domesticNetQty = "domestic_net_qty"
        case allWhTotalQty = "all_wh_total_qty"
        case openPoQty = "open_po_qty"
        case realTotalQty7d = "real_total_qty_7d"
        case realTotalQty30d = "real_total_qty_30d"
        case realGmv30d = "real_gmv_30d"
        case realTurnoverDays7d = "real_turnover_days_7d"
        case lastPurchasePrice = "last_purchase_price"
        // Legacy/Demo keys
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
        riskLevel: String = "normal",
        actionTag: String = "",
        qty30d: Int64 = 0,
        gmv30d: SafeDecimal? = nil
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
        self.actionTag = actionTag
        self.qty30d = qty30d
        self.gmv30d = gmv30d
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let realSku = (try? c.decode(String.self, forKey: .skuId)) ?? ""
        let legacySku = (try? c.decode(String.self, forKey: .sku)) ?? ""
        sku = !realSku.isEmpty ? realSku : legacySku

        let realName = (try? c.decode(String.self, forKey: .skuName)) ?? ""
        let legacyName = (try? c.decode(String.self, forKey: .name)) ?? ""
        name = !realName.isEmpty ? realName : legacyName

        let realCat = (try? c.decode(String.self, forKey: .vcName)) ?? ""
        let legacyCat = (try? c.decode(String.self, forKey: .category)) ?? ""
        category = !realCat.isEmpty ? realCat : legacyCat

        let realSup = (try? c.decode(String.self, forKey: .effectiveSupplierName)) ?? ""
        let legacySup = (try? c.decode(String.self, forKey: .supplierName)) ?? ""
        supplierName = !realSup.isEmpty ? realSup : legacySup

        if let dom = try? c.decode(Int64.self, forKey: .domesticNetQty) {
            availableQty = dom
        } else if let allWh = try? c.decode(Int64.self, forKey: .allWhTotalQty) {
            availableQty = allWh
        } else if let main = try? c.decode(Int64.self, forKey: .mainQty) {
            availableQty = main
        } else {
            availableQty = (try? c.decode(Int64.self, forKey: .availableQty)) ?? 0
        }

        if let openPo = try? c.decode(Int64.self, forKey: .openPoQty) {
            onOrderQty = openPo
        } else {
            onOrderQty = (try? c.decode(Int64.self, forKey: .onOrderQty)) ?? 0
        }

        safetyStock = (try? c.decode(Int64.self, forKey: .safetyStock)) ?? 0

        let q7 = (try? c.decode(Int64.self, forKey: .realTotalQty7d)) ?? 0
        qty30d = (try? c.decode(Int64.self, forKey: .realTotalQty30d)) ?? 0
        if q7 > 0 {
            let daily = Decimal(q7) / Decimal(7)
            avgDailySales = SafeDecimal(PieceworkMoneyMath.roundToCent(daily))
        } else if qty30d > 0 {
            let daily = Decimal(qty30d) / Decimal(30)
            avgDailySales = SafeDecimal(PieceworkMoneyMath.roundToCent(daily))
        } else {
            avgDailySales = (try? c.decode(SafeDecimal.self, forKey: .avgDailySales)) ?? SafeDecimal(0)
        }

        if let turn = try? c.decode(SafeDecimal.self, forKey: .realTurnoverDays7d) {
            daysOfSupply = turn
        } else {
            daysOfSupply = (try? c.decode(SafeDecimal.self, forKey: .daysOfSupply)) ?? SafeDecimal(0)
        }

        if let lp = try? c.decode(SafeDecimal.self, forKey: .lastPurchasePrice) {
            unitCost = lp
        } else {
            unitCost = (try? c.decode(SafeDecimal.self, forKey: .unitCost)) ?? SafeDecimal(0)
        }

        gmv30d = try? c.decode(SafeDecimal.self, forKey: .realGmv30d)
        actionTag = (try? c.decode(String.self, forKey: .actionTag)) ?? ""
        let rawRisk = (try? c.decode(String.self, forKey: .riskLevel)) ?? ""
        if !rawRisk.isEmpty {
            riskLevel = rawRisk
        } else if actionTag.uppercased() == "URGENT_REORDER" || actionTag.uppercased() == "EXPEDITE_PO" {
            riskLevel = "high"
        } else {
            riskLevel = "normal"
        }
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(sku, forKey: .skuId)
        try c.encode(name, forKey: .skuName)
        try c.encode(category, forKey: .vcName)
        try c.encode(supplierName, forKey: .effectiveSupplierName)
        try c.encode(availableQty, forKey: .domesticNetQty)
        try c.encode(onOrderQty, forKey: .openPoQty)
        try c.encode(daysOfSupply, forKey: .realTurnoverDays7d)
        try c.encode(unitCost, forKey: .lastPurchasePrice)
        try c.encode(actionTag, forKey: .actionTag)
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

/// 供应链 360° 客户端（全面覆盖 `/oa-api/scm/overview`、`freshness` 及 12 个业务视图）。
public struct ScmClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func getOverview() async throws -> [ScmOverviewRowDTO] {
        let resp: ApiDataEnvelope<OaOrderResultDTO<ScmOverviewRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: "/oa-api/scm/overview", pathTemplate: "/oa-api/scm/overview"
        )
        return resp.data?.rows ?? []
    }

    public func getFreshness() async throws -> [ScmFreshnessRowDTO] {
        let resp: ApiDataEnvelope<OaOrderResultDTO<ScmFreshnessRowDTO>> = try await transport.sendJSON(
            method: "GET", pathAndQuery: "/oa-api/scm/freshness", pathTemplate: "/oa-api/scm/freshness"
        )
        return resp.data?.rows ?? []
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

        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM-dd"
        let today = Date()
        let toStr = df.string(from: today)
        let daysBack: Int = switch section {
        case .allocations: 14
        case .purchaseOrderList: 7
        case .shopOrders: 3
        default: 0
        }
        let fromStr: String? = daysBack > 0
            ? df.string(from: Calendar.current.date(byAdding: .day, value: -daysBack, to: today) ?? today)
            : nil

        var params: [(String, String?)] = [("limit", "50")]
        switch section {
        case .allocations:
            params.append(("from", fromStr))
            params.append(("to", toStr))
        case .purchaseOrderList:
            params.append(("from", fromStr))
            params.append(("to", toStr))
            params.append(("q", query))
        case .shopOrders:
            params.append(("from", fromStr))
            params.append(("to", toStr))
            params.append(("shop_id", shopId))
            params.append(("q", query))
        case .suppliers:
            params.append(("only_active", "1"))
            params.append(("q", query))
        case .shopSkus, .listingLinks:
            params.append(("shop_id", shopId))
            params.append(("q", query))
        case .purchaseOrders:
            params.append(("sku", sku ?? query))
        case .bottlenecks:
            break
        case .bom, .combinations:
            let effectiveSku = sku ?? query
            guard let effectiveSku, !effectiveSku.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                return []
            }
            params = [("sku", effectiveSku)]
        case .purchaseInouts:
            let po = query?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            guard !po.isEmpty else { return [] }
            params = [("po_id", po), ("limit", "50")]
        case .skus:
            params.append(("q", query))
        }

        let path = YongboHTTPTransport.buildQuery(endpoint, parameters: params)
        let raw = try await transport.sendRawJSON(method: "GET", pathAndQuery: path, pathTemplate: endpoint)
        guard let root = try? JSONSerialization.jsonObject(with: raw) as? [String: Any],
              let dataObj = root["data"] as? [String: Any],
              let rows = (dataObj["rows"] as? [[String: Any]]) ?? (dataObj["items"] as? [[String: Any]]) else {
            return []
        }

        return rows.enumerated().map { idx, row in
            var stringMap: [String: String] = [:]
            for (k, v) in row {
                if v is NSNull { continue }
                stringMap[k] = "\(v)"
            }
            let primary = stringMap["sku_id"] ?? stringMap["atom_sku_id"] ?? stringMap["sku"] ?? stringMap["po_id"] ?? stringMap["po_no"] ?? stringMap["supplier_name"] ?? stringMap["online_order_no"] ?? stringMap["shop_item_id"] ?? stringMap["i_id"] ?? "记录 #\(idx + 1)"
            let secondary = stringMap["sku_name"] ?? stringMap["name"] ?? stringMap["product_name"] ?? stringMap["warehouse_name"] ?? stringMap["shop_name"] ?? stringMap["effective_supplier_name"] ?? stringMap["group_name"] ?? stringMap["seller_name"] ?? ""
            let metricLeft = stringMap["domestic_net_qty"] ?? stringMap["main_qty"] ?? stringMap["available_qty"] ?? stringMap["qty_30d"] ?? stringMap["open_po_qty"] ?? stringMap["qty"] ?? stringMap["quantity"] ?? stringMap["purchased_skus_365d"] ?? ""
            let metricRight = stringMap["real_gmv_30d"] ?? stringMap["gmv_30d"] ?? stringMap["open_po_amount"] ?? stringMap["purchase_amount_90d"] ?? stringMap["amount"] ?? stringMap["last_purchase_price"] ?? stringMap["payable_amount"] ?? ""
            let status = stringMap["action_tag"] ?? stringMap["status"] ?? stringMap["risk_level"] ?? stringMap["state"] ?? "正常"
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

    /// 1:1 对齐 Windows `GetSkuDetailBundleAsync`：仅在选中具体 SKU 后并行拉取 11 仓、在途 PO、材料包 BOM、组合装。
    public func getSkuInspectorDetails(sku: String) async -> (warehouses: [ScmGenericRowDTO], bom: [ScmGenericRowDTO], combinations: [ScmGenericRowDTO], openPOs: [ScmGenericRowDTO]) {
        let trimmed = sku.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return ([], [], [], []) }

        async let wh: [ScmGenericRowDTO] = (try? fetchRawScmRows("/oa-api/scm/warehouses", params: [("sku", trimmed)])) ?? []
        async let bom: [ScmGenericRowDTO] = (try? listGenericSection(.bom, sku: trimmed)) ?? []
        async let combo: [ScmGenericRowDTO] = (try? listGenericSection(.combinations, sku: trimmed)) ?? []
        async let pos: [ScmGenericRowDTO] = (try? listGenericSection(.purchaseOrders, sku: trimmed)) ?? []
        return await (wh, bom, combo, pos)
    }

    private func fetchRawScmRows(_ endpoint: String, params: [(String, String?)]) async throws -> [ScmGenericRowDTO] {
        let path = YongboHTTPTransport.buildQuery(endpoint, parameters: params)
        let raw = try await transport.sendRawJSON(method: "GET", pathAndQuery: path, pathTemplate: endpoint)
        guard let root = try? JSONSerialization.jsonObject(with: raw) as? [String: Any],
              let dataObj = root["data"] as? [String: Any],
              let rows = (dataObj["rows"] as? [[String: Any]]) ?? (dataObj["items"] as? [[String: Any]]) else {
            return []
        }
        return rows.enumerated().map { idx, row in
            var stringMap: [String: String] = [:]
            for (k, v) in row { if !(v is NSNull) { stringMap[k] = "\(v)" } }
            // 1:1 对齐 Windows ScmWarehouseRowDto：真实仓名字段为 wms_co_name，可用库存为 order_able / qty
            let whName = stringMap["wms_co_name"] ?? stringMap["warehouse_name"] ?? stringMap["wh_name"] ?? (stringMap["wms_co_id"].map { "仓库 #\($0)" } ?? "仓库 #\(idx + 1)")
            let avail = stringMap["order_able"] ?? stringMap["qty"] ?? stringMap["available_qty"] ?? ""
            let lock = stringMap["order_lock"] ?? ""
            let metricText = lock.isEmpty || lock == "0" ? "可用 \(avail)" : "可用 \(avail) · 锁 \(lock)"
            return ScmGenericRowDTO(
                id: "\(endpoint)-\(idx)",
                primary: whName,
                secondary: stringMap["sku_id"] ?? "",
                metricLeft: metricText,
                metricRight: lock,
                status: "在库",
                rawFields: stringMap
            )
        }
    }
}
