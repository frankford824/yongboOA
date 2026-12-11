import Foundation

public enum OaModule: String, CaseIterable, Identifiable, Hashable, Sendable, Codable {
    case work
    case orders
    case recon
    case goods
    case approve
    case tasks
    case assets
    case delivery
    case settle
    case people
    case dash
    case inbox
    case im

    public var id: String { rawValue }
}

public struct ModuleDescriptor: Equatable, Hashable, Identifiable, Sendable {
    public let module: OaModule
    public let key: String
    public let title: String
    public let sfSymbol: String
    public let group: String

    public var id: OaModule { module }

    public init(module: OaModule, key: String, title: String, sfSymbol: String, group: String) {
        self.module = module
        self.key = key
        self.title = title
        self.sfSymbol = sfSymbol
        self.group = group
    }
}

public enum OaModuleCatalog {
    public static let all: [ModuleDescriptor] = [
        ModuleDescriptor(module: .work, key: "work", title: "工作台", sfSymbol: "square.grid.2x2", group: ""),
        ModuleDescriptor(module: .im, key: "im", title: "企业消息", sfSymbol: "bubble.left.and.bubble.right", group: "沟通"),
        ModuleDescriptor(module: .orders, key: "orders", title: "订单与履约", sfSymbol: "list.bullet.rectangle.portrait", group: "电商与供应链"),
        ModuleDescriptor(module: .recon, key: "recon", title: "店铺对账与盈亏", sfSymbol: "scalemass", group: "电商与供应链"),
        ModuleDescriptor(module: .goods, key: "goods", title: "供应链与库存", sfSymbol: "shippingbox", group: "电商与供应链"),
        ModuleDescriptor(module: .tasks, key: "tasks", title: "设计任务", sfSymbol: "checklist", group: "商品视觉与素材"),
        ModuleDescriptor(module: .assets, key: "assets", title: "成品素材库", sfSymbol: "photo.stack", group: "商品视觉与素材"),
        ModuleDescriptor(module: .delivery, key: "delivery", title: "定制交稿台", sfSymbol: "tray.and.arrow.up", group: "定制交付与计件"),
        ModuleDescriptor(module: .settle, key: "settle", title: "计件与结算", sfSymbol: "yensign.circle", group: "定制交付与计件"),
        ModuleDescriptor(module: .approve, key: "approve", title: "财务审批", sfSymbol: "checkmark.seal", group: "中台与管理"),
        ModuleDescriptor(module: .people, key: "people", title: "组织与人员", sfSymbol: "person.3", group: "中台与管理"),
        ModuleDescriptor(module: .dash, key: "dash", title: "经营看板", sfSymbol: "chart.line.uptrend.xyaxis", group: "中台与管理"),
        ModuleDescriptor(module: .inbox, key: "inbox", title: "通知", sfSymbol: "bell", group: "消息")
    ]

    public static let groups: [String] = ["", "沟通", "电商与供应链", "商品视觉与素材", "定制交付与计件", "中台与管理"]
    public static let specs: [String] = ["60×80 cm", "80×100 cm", "40×60 cm"]

    public static func descriptor(for module: OaModule) -> ModuleDescriptor {
        all.first { $0.module == module }!
    }

    /// 模块对应的应用授权码。工作台、企业消息、通知为基础模块，返回 nil。
    public static func appCode(for module: OaModule) -> String? {
        switch module {
        case .work, .im, .inbox: nil
        case .orders, .recon, .dash: AppGrantCodes.commerceOrders
        case .goods: AppGrantCodes.scmInventory
        case .tasks: AppGrantCodes.designTasks
        case .assets: AppGrantCodes.materialLibrary
        case .delivery: AppGrantCodes.customDelivery
        case .settle: AppGrantCodes.pieceworkSettlement
        case .approve: AppGrantCodes.financeApproval
        case .people: AppGrantCodes.orgManagement
        }
    }
}

public enum MessageKind: String, Sendable, Codable {
    case version
    case note
    case result
}

public enum ModuleAccessState: String, Sendable, Codable {
    case ready
    case loading
    case empty
    case restricted
    case error
}

public struct ModuleStatusBanner: Equatable, Sendable {
    public let state: ModuleAccessState
    public let title: String
    public let detail: String?
    public let traceId: String?

    public init(state: ModuleAccessState, title: String, detail: String? = nil, traceId: String? = nil) {
        self.state = state
        self.title = title
        self.detail = detail
        self.traceId = traceId
    }
}

// MARK: - Task Sort Catalog

public struct TaskSortOption: Equatable, Hashable, Identifiable, Sendable {
    public let key: String
    public let label: String
    public var id: String { key }

    public init(key: String, label: String) {
        self.key = key
        self.label = label
    }
}

public enum TaskSortCatalog {
    public static let defaultSort = "-updated_at"

    public static let all: [TaskSortOption] = [
        TaskSortOption(key: "-updated_at", label: "最近更新"),
        TaskSortOption(key: "-created_at", label: "最新创建"),
        TaskSortOption(key: "-due_at", label: "截止时间"),
        TaskSortOption(key: "-task_no", label: "任务编号")
    ]

    public static func normalize(_ sort: String?) -> String {
        let key = (sort ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if key == "due_at" { return "-due_at" }
        return all.contains(where: { $0.key == key }) ? key : defaultSort
    }

    public static func label(for sort: String?) -> String {
        let normalized = normalize(sort)
        return all.first(where: { $0.key == normalized })?.label ?? "最近更新"
    }

    public static func cardTimeLabel(createdLabel: String, updatedLabel: String, dueLabel: String, sort: String?) -> String {
        func pick(_ candidates: [String]) -> String {
            for c in candidates {
                let trimmed = c.trimmingCharacters(in: .whitespacesAndNewlines)
                if !trimmed.isEmpty && trimmed != "—" {
                    return trimmed
                }
            }
            return "—"
        }

        switch normalize(sort) {
        case "-created_at": return pick([createdLabel, updatedLabel, dueLabel])
        case "-due_at": return pick([dueLabel])
        default: return pick([updatedLabel, createdLabel, dueLabel])
        }
    }
}

// MARK: - Notification Hierarchy & Sorting (aligned with d50d03d)

public enum NotificationPriority: Int, Comparable, CaseIterable, Sendable, Codable {
    case normal = 0
    case high = 1
    case urgent = 2

    public static func < (lhs: NotificationPriority, rhs: NotificationPriority) -> Bool {
        lhs.rawValue < rhs.rawValue
    }

    public var label: String {
        switch self {
        case .urgent: "紧急"
        case .high: "重要"
        case .normal: "普通"
        }
    }
}

public enum NotificationSortMode: String, CaseIterable, Identifiable, Sendable, Codable {
    case time
    case unread
    case priority

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .time: "最新时间"
        case .unread: "未读优先"
        case .priority: "紧急优先"
        }
    }
}

public enum InboxFilter: String, CaseIterable, Identifiable, Sendable, Codable {
    case all
    case unread
    case urgentHigh = "urgent_high"
    case approve
    case tasks
    case asset

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .all: "全部"
        case .unread: "未读"
        case .urgentHigh: "紧急与重要"
        case .approve: "审批"
        case .tasks: "任务"
        case .asset: "资产与结算"
        }
    }

    public func matches(_ item: NotificationItem) -> Bool {
        switch self {
        case .all:
            true
        case .unread:
            !item.isRead
        case .urgentHigh:
            item.priority == .urgent || item.priority == .high
        case .approve:
            item.sourceKind == "finance" || item.targetModule == .approve
        case .tasks:
            item.targetModule == .tasks
        case .asset:
            item.sourceKind == "workbench"
                || item.targetModule == .settle
                || item.targetModule == .assets
                || item.targetModule == .delivery
        }
    }
}

public struct OaDataAlertRecord: Identifiable, Equatable, Sendable {
    public let id: String
    public let title: String
    public let detail: String
    public let severity: String // warning | critical | info
    public let targetModule: OaModule

    public init(
        id: String = UUID().uuidString,
        title: String,
        detail: String,
        severity: String = "warning",
        targetModule: OaModule = .recon
    ) {
        self.id = id
        self.title = title
        self.detail = detail
        self.severity = severity
        self.targetModule = targetModule
    }

    public static func isCostOrProfitText(_ text: String) -> Bool {
        let lower = text.lowercased()
        let keywords = ["成本", "毛利", "净利", "盈亏", "利润", "cost", "profit", "margin", "gross"]
        return keywords.contains { lower.contains($0) }
    }
}

public struct NotificationItem: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var backendId: Int64
    public var sourceKind: String
    public var notificationType: String
    public var priority: NotificationPriority
    public var category: String
    public var referenceCode: String
    public var title: String
    public var subtitle: String
    public var detailSummary: String
    public var state: String
    public var createdAt: Date?
    public var targetModule: OaModule
    public var targetTaskIndex: Int
    public var isRead: Bool

    public init(
        id: String = UUID().uuidString,
        backendId: Int64 = 0,
        sourceKind: String = "system",
        notificationType: String = "",
        priority: NotificationPriority = .normal,
        category: String = "系统通知",
        referenceCode: String = "",
        title: String = "",
        subtitle: String = "",
        detailSummary: String = "",
        state: String = "",
        createdAt: Date? = nil,
        targetModule: OaModule = .tasks,
        targetTaskIndex: Int = 0,
        isRead: Bool = false
    ) {
        self.id = id
        self.backendId = backendId
        self.sourceKind = sourceKind
        self.notificationType = notificationType
        self.priority = priority
        self.category = category
        self.referenceCode = referenceCode
        self.title = title
        self.subtitle = subtitle
        self.detailSummary = detailSummary
        self.state = state
        self.createdAt = createdAt
        self.targetModule = targetModule
        self.targetTaskIndex = targetTaskIndex
        self.isRead = isRead
    }
}

public enum NotificationHelper {
    private static let urgentKeywords = [
        "fail", "失败", "error", "异常", "reject", "驳回",
        "overdue", "超期", "逾期", "contract_expiring", "到期",
        "reverse", "撤销", "void"
    ]

    private static let highKeywords = [
        "approv", "审批", "待审", "settlement", "结算",
        "supplement", "补录", "assign", "指派", "review",
        "审核", "probation", "转正"
    ]

    public static func inferPriority(
        sourceKind: String?,
        notificationType: String?,
        title: String?,
        body: String?,
        isUnread: Bool
    ) -> NotificationPriority {
        let combined = "\(notificationType ?? "") \(title ?? "") \(body ?? "")".lowercased()
        if urgentKeywords.contains(where: { combined.contains($0) }) {
            return .urgent
        }
        if (sourceKind ?? "").caseInsensitiveCompare("finance") == .orderedSame
            || highKeywords.contains(where: { combined.contains($0) }) {
            return .high
        }
        return (isUnread && combined.contains("提醒")) ? .high : .normal
    }

    public static func formatRelativeTime(
        _ createdAt: Date?,
        now: Date = Date(),
        calendar: Calendar = .current
    ) -> String {
        guard let createdAt else { return "时间未知" }
        let diff = now.timeIntervalSince(createdAt)

        if diff >= -60 && diff < 60 {
            return "刚刚"
        }
        if diff >= 60 && diff < 3600 {
            return "\(Int(diff / 60)) 分钟前"
        }

        let hhmm = DateFormatting.hhmm(createdAt, timeZone: calendar.timeZone)
        if calendar.isDate(createdAt, inSameDayAs: now) {
            return "今天 \(hhmm)"
        }
        if let yesterday = calendar.date(byAdding: .day, value: -1, to: now),
           calendar.isDate(createdAt, inSameDayAs: yesterday) {
            return "昨天 \(hhmm)"
        }
        let createdYear = calendar.component(.year, from: createdAt)
        let nowYear = calendar.component(.year, from: now)
        if createdYear == nowYear {
            return DateFormatting.mmddHHmm(createdAt, timeZone: calendar.timeZone)
        }
        return DateFormatting.yyyyMMddHHmm(createdAt, timeZone: calendar.timeZone)
    }

    public static func formatExactTime(_ createdAt: Date?, timeZone: TimeZone = .current) -> String {
        guard let createdAt else { return "—" }
        return DateFormatting.yyyyMMddHHmmss(createdAt, timeZone: timeZone)
    }

    public static func resolveTimeGroup(
        _ createdAt: Date?,
        now: Date = Date(),
        calendar: Calendar = .current
    ) -> String {
        guard let createdAt else { return "更早" }
        if calendar.isDate(createdAt, inSameDayAs: now) {
            return "今天"
        }
        if let yesterday = calendar.date(byAdding: .day, value: -1, to: now),
           calendar.isDate(createdAt, inSameDayAs: yesterday) {
            return "昨天"
        }
        let startOfToday = calendar.startOfDay(for: now)
        if let sevenDaysAgo = calendar.date(byAdding: .day, value: -7, to: startOfToday),
           createdAt >= sevenDaysAgo {
            return "近 7 天"
        }
        let createdYear = calendar.component(.year, from: createdAt)
        let nowYear = calendar.component(.year, from: now)
        if createdYear == nowYear {
            let month = calendar.component(.month, from: createdAt)
            return "\(month) 月"
        }
        return "\(createdYear) 年"
    }

    public static func sort(_ items: [NotificationItem], mode: NotificationSortMode = .time) -> [NotificationItem] {
        items.sorted { lhs, rhs in
            let lDate = lhs.createdAt ?? .distantPast
            let rDate = rhs.createdAt ?? .distantPast
            switch mode {
            case .unread:
                if lhs.isRead != rhs.isRead { return !lhs.isRead && rhs.isRead }
                if lDate != rDate { return lDate > rDate }
                if lhs.priority != rhs.priority { return lhs.priority > rhs.priority }
                return lhs.backendId > rhs.backendId
            case .priority:
                if lhs.priority != rhs.priority { return lhs.priority > rhs.priority }
                if lhs.isRead != rhs.isRead { return !lhs.isRead && rhs.isRead }
                if lDate != rDate { return lDate > rDate }
                return lhs.backendId > rhs.backendId
            case .time:
                if lDate != rDate { return lDate > rDate }
                if lhs.priority != rhs.priority { return lhs.priority > rhs.priority }
                return lhs.backendId > rhs.backendId
            }
        }
    }
}

// MARK: - Core Domain Records

public struct DesignTask: Identifiable, Equatable, Sendable {
    public var backendId: Int64
    public var id: String
    public var title: String
    public var shop: String
    public var assignee: String
    public var state: String
    public var rawStatus: String
    public var createdAt: Date?
    public var updatedAt: Date?
    public var deadlineAt: Date?
    public var createdLabel: String
    public var updatedLabel: String
    public var dueLabel: String
    public var version: Int
    public var workflowRevision: Int64
    public var allowedActions: [String]
    public var skuCode: String
    public var resourceGroupId: Int64?
    public var groupLockVersion: Int64
    public var groupMode: String
    public var sourceTaskAssetId: Int64?
    public var finalTaskAssetIds: [Int64]
    public var previewTaskAssetId: Int64?
    public var previewAvailability: String?
    public var detailLoaded: Bool
    public var demandText: String
    public var specText: String
    public var materialText: String
    public var categoryName: String
    public var specIndex: Int

    public var shortTitle: String {
        if let range = title.range(of: " · ") {
            return String(title[..<range.lowerBound])
        }
        return title
    }

    public init(
        backendId: Int64 = 0,
        id: String = "",
        title: String = "",
        shop: String = "",
        assignee: String = "",
        state: String = "设计中",
        rawStatus: String = "",
        createdAt: Date? = nil,
        updatedAt: Date? = nil,
        deadlineAt: Date? = nil,
        createdLabel: String = "",
        updatedLabel: String = "",
        dueLabel: String = "",
        version: Int = 1,
        workflowRevision: Int64 = 0,
        allowedActions: [String] = [],
        skuCode: String = "",
        resourceGroupId: Int64? = nil,
        groupLockVersion: Int64 = 0,
        groupMode: String = "single",
        sourceTaskAssetId: Int64? = nil,
        finalTaskAssetIds: [Int64] = [],
        previewTaskAssetId: Int64? = nil,
        previewAvailability: String? = nil,
        detailLoaded: Bool = false,
        demandText: String = "",
        specText: String = "",
        materialText: String = "",
        categoryName: String = "",
        specIndex: Int = 0
    ) {
        self.backendId = backendId
        self.id = id
        self.title = title
        self.shop = shop
        self.assignee = assignee
        self.state = state
        self.rawStatus = rawStatus
        self.createdAt = createdAt
        self.updatedAt = updatedAt
        self.deadlineAt = deadlineAt
        self.createdLabel = createdLabel
        self.updatedLabel = updatedLabel
        self.dueLabel = dueLabel
        self.version = version
        self.workflowRevision = workflowRevision
        self.allowedActions = allowedActions
        self.skuCode = skuCode
        self.resourceGroupId = resourceGroupId
        self.groupLockVersion = groupLockVersion
        self.groupMode = groupMode
        self.sourceTaskAssetId = sourceTaskAssetId
        self.finalTaskAssetIds = finalTaskAssetIds
        self.previewTaskAssetId = previewTaskAssetId
        self.previewAvailability = previewAvailability
        self.detailLoaded = detailLoaded
        self.demandText = demandText
        self.specText = specText
        self.materialText = materialText
        self.categoryName = categoryName
        self.specIndex = specIndex
    }
}

public struct ApprovalBill: Identifiable, Equatable, Sendable {
    public var id: String
    public var itemKind: String // finance | onboarding
    public var title: String
    public var applicant: String
    public var amount: String
    public var amountCents: Int64
    public var state: String
    public var rawState: String
    public var documentCurrent: Int
    public var documentVersion: Int
    public var note: String?

    public init(
        id: String,
        itemKind: String = "finance",
        title: String = "",
        applicant: String = "",
        amount: String = "",
        amountCents: Int64 = 0,
        state: String = "待审批",
        rawState: String = "waiting",
        documentCurrent: Int = 0,
        documentVersion: Int = 1,
        note: String? = nil
    ) {
        self.id = id
        self.itemKind = itemKind
        self.title = title
        self.applicant = applicant
        self.amount = amount
        self.amountCents = amountCents
        self.state = state
        self.rawState = rawState
        self.documentCurrent = documentCurrent
        self.documentVersion = documentVersion
        self.note = note
    }
}

public struct OaShopRecord: Identifiable, Equatable, Hashable, Sendable {
    public let shopId: String
    public let shopName: String
    public let platform: String
    public var id: String { shopId }

    public init(shopId: String, shopName: String, platform: String) {
        self.shopId = shopId
        self.shopName = shopName
        self.platform = platform
    }
}

public struct OaLedgerLine: Equatable, Sendable {
    public let lineName: String
    public let value: Decimal
    public let isSummary: Bool

    public init(lineName: String, value: Decimal, isSummary: Bool = false) {
        self.lineName = lineName
        self.value = value
        self.isSummary = isSummary
    }
}

public struct OaLedgerShopRecord: Identifiable, Equatable, Sendable {
    public let shopId: String
    public let shopName: String
    public let platform: String
    public let period: String
    public let state: String
    public let primaryAmount: Decimal
    public let fulfillmentAndPromo: Decimal?
    public let goodsCost: Decimal?
    public let netProfit: Decimal?
    public let lines: [OaLedgerLine]
    public let orderSalesTotal: Decimal?
    public let orderVerifiedCost: Decimal?
    public let orderVerifiedGross: Decimal?
    public let orderCostCoverage: Decimal?

    public var id: String { "\(shopId)-\(period)" }

    public init(
        shopId: String,
        shopName: String,
        platform: String,
        period: String,
        state: String,
        primaryAmount: Decimal,
        fulfillmentAndPromo: Decimal? = nil,
        goodsCost: Decimal? = nil,
        netProfit: Decimal? = nil,
        lines: [OaLedgerLine] = [],
        orderSalesTotal: Decimal? = nil,
        orderVerifiedCost: Decimal? = nil,
        orderVerifiedGross: Decimal? = nil,
        orderCostCoverage: Decimal? = nil
    ) {
        self.shopId = shopId
        self.shopName = shopName
        self.platform = platform
        self.period = period
        self.state = state
        self.primaryAmount = primaryAmount
        self.fulfillmentAndPromo = fulfillmentAndPromo
        self.goodsCost = goodsCost
        self.netProfit = netProfit
        self.lines = lines
        self.orderSalesTotal = orderSalesTotal
        self.orderVerifiedCost = orderVerifiedCost
        self.orderVerifiedGross = orderVerifiedGross
        self.orderCostCoverage = orderCostCoverage
    }
}

public struct OaReconListingSkuLine: Identifiable, Equatable, Sendable {
    public let sku: String
    public let productName: String
    public let quantity: Int64
    public let salesTotal: Decimal
    public let verifiedSalesTotal: Decimal
    public let verifiedCost: Decimal
    public let verifiedGross: Decimal
    public let costCoverage: Decimal
    public let missingCostLines: Int64

    public var id: String { sku }

    public init(
        sku: String,
        productName: String,
        quantity: Int64,
        salesTotal: Decimal,
        verifiedSalesTotal: Decimal,
        verifiedCost: Decimal,
        verifiedGross: Decimal,
        costCoverage: Decimal,
        missingCostLines: Int64
    ) {
        self.sku = sku
        self.productName = productName
        self.quantity = quantity
        self.salesTotal = salesTotal
        self.verifiedSalesTotal = verifiedSalesTotal
        self.verifiedCost = verifiedCost
        self.verifiedGross = verifiedGross
        self.costCoverage = costCoverage
        self.missingCostLines = missingCostLines
    }
}

public struct OaReconListingRecord: Identifiable, Equatable, Sendable {
    public let key: String
    public let shopId: String
    public let shopName: String
    public let platform: String
    public let shopItemId: String
    public let productName: String
    public let quantity: Int64
    public let salesTotal: Decimal
    public let verifiedSalesTotal: Decimal
    public let verifiedCost: Decimal
    public let verifiedGross: Decimal
    public let costCoverage: Decimal
    public let missingCostLines: Int64
    public let skus: [OaReconListingSkuLine]

    public var id: String { key }

    public init(
        key: String,
        shopId: String,
        shopName: String,
        platform: String,
        shopItemId: String,
        productName: String,
        quantity: Int64,
        salesTotal: Decimal,
        verifiedSalesTotal: Decimal,
        verifiedCost: Decimal,
        verifiedGross: Decimal,
        costCoverage: Decimal,
        missingCostLines: Int64,
        skus: [OaReconListingSkuLine]
    ) {
        self.key = key
        self.shopId = shopId
        self.shopName = shopName
        self.platform = platform
        self.shopItemId = shopItemId
        self.productName = productName
        self.quantity = quantity
        self.salesTotal = salesTotal
        self.verifiedSalesTotal = verifiedSalesTotal
        self.verifiedCost = verifiedCost
        self.verifiedGross = verifiedGross
        self.costCoverage = costCoverage
        self.missingCostLines = missingCostLines
        self.skus = skus
    }
}

public struct WorkspaceTab: Identifiable, Equatable, Sendable, Codable {
    public var key: String
    public var module: OaModule
    public var taskIndex: Int
    public var section: String
    public var filter: String
    public var taskSort: String
    public var selectedSpecIndex: Int
    public var draftNote: String

    public var id: String { key }

    public init(
        key: String = "work",
        module: OaModule = .work,
        taskIndex: Int = 0,
        section: String = "讨论",
        filter: String = "全部",
        taskSort: String = TaskSortCatalog.defaultSort,
        selectedSpecIndex: Int = 0,
        draftNote: String = ""
    ) {
        self.key = key
        self.module = module
        self.taskIndex = taskIndex
        self.section = section
        self.filter = filter
        self.taskSort = taskSort
        self.selectedSpecIndex = selectedSpecIndex
        self.draftNote = draftNote
    }
}

public struct ToastNotice: Identifiable, Equatable, Sendable {
    public let id: UUID
    public let text: String
    public let sfSymbol: String

    public init(id: UUID = UUID(), text: String, sfSymbol: String = "checkmark.circle.fill") {
        self.id = id
        self.text = text
        self.sfSymbol = sfSymbol
    }
}

// MARK: - Thread-safe Formatting Helpers

enum DateFormatting {
    static func hhmm(_ date: Date, timeZone: TimeZone) -> String {
        format(date, pattern: "HH:mm", timeZone: timeZone)
    }

    static func mmddHHmm(_ date: Date, timeZone: TimeZone) -> String {
        format(date, pattern: "MM-dd HH:mm", timeZone: timeZone)
    }

    static func yyyyMMddHHmm(_ date: Date, timeZone: TimeZone) -> String {
        format(date, pattern: "yyyy-MM-dd HH:mm", timeZone: timeZone)
    }

    static func yyyyMMddHHmmss(_ date: Date, timeZone: TimeZone) -> String {
        format(date, pattern: "yyyy-MM-dd HH:mm:ss", timeZone: timeZone)
    }

    private final class CacheBox: @unchecked Sendable {
        let lock = NSLock()
        var formatters: [String: DateFormatter] = [:]
    }

    private static let box = CacheBox()

    private static func format(_ date: Date, pattern: String, timeZone: TimeZone) -> String {
        let key = "\(pattern)|\(timeZone.identifier)"
        box.lock.lock()
        defer { box.lock.unlock() }
        let df: DateFormatter
        if let existing = box.formatters[key] {
            df = existing
        } else {
            let created = DateFormatter()
            created.locale = Locale(identifier: "en_US_POSIX")
            created.timeZone = timeZone
            created.dateFormat = pattern
            box.formatters[key] = created
            df = created
        }
        return df.string(from: date)
    }
}
