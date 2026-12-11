import Foundation

// MARK: - Notification, Search, Realtime & Shop DTOs

/// 宽松 JSON 值，用于解码动态 payload 字典与字符串/数字兼容字段（如 shop_id）。
public enum JSONValue: Equatable, Hashable, Sendable, Codable {
    case string(String)
    case int(Int64)
    case double(Double)
    case bool(Bool)
    case object([String: JSONValue])
    case array([JSONValue])
    case null

    public init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        if container.decodeNil() {
            self = .null
        } else if let b = try? container.decode(Bool.self) {
            self = .bool(b)
        } else if let i = try? container.decode(Int64.self) {
            self = .int(i)
        } else if let d = try? container.decode(Double.self) {
            self = .double(d)
        } else if let s = try? container.decode(String.self) {
            self = .string(s)
        } else if let arr = try? container.decode([JSONValue].self) {
            self = .array(arr)
        } else if let obj = try? container.decode([String: JSONValue].self) {
            self = .object(obj)
        } else {
            self = .null
        }
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.singleValueContainer()
        switch self {
        case .string(let s): try container.encode(s)
        case .int(let i): try container.encode(i)
        case .double(let d): try container.encode(d)
        case .bool(let b): try container.encode(b)
        case .object(let o): try container.encode(o)
        case .array(let a): try container.encode(a)
        case .null: try container.encodeNil()
        }
    }

    public var stringValue: String? {
        switch self {
        case .string(let s):
            let trimmed = s.trimmingCharacters(in: .whitespacesAndNewlines)
            return trimmed.isEmpty ? nil : trimmed
        case .int(let i):
            return String(i)
        case .double(let d):
            return String(d)
        case .bool(let b):
            return b ? "true" : "false"
        default:
            return nil
        }
    }

    public var int64Value: Int64? {
        switch self {
        case .int(let i): i
        case .double(let d): Int64(d)
        case .string(let s): Int64(s.trimmingCharacters(in: .whitespacesAndNewlines))
        default: nil
        }
    }
}

public struct MainNotificationDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var notificationType: String
    public var payload: [String: JSONValue]?
    public var isRead: Bool
    public var readAt: String?
    public var createdAt: String?

    enum CodingKeys: String, CodingKey {
        case id
        case notificationType = "notification_type"
        case payload
        case isRead = "is_read"
        case readAt = "read_at"
        case createdAt = "created_at"
    }

    public init(
        id: Int64 = 0,
        notificationType: String = "",
        payload: [String: JSONValue]? = nil,
        isRead: Bool = false,
        readAt: String? = nil,
        createdAt: String? = nil
    ) {
        self.id = id
        self.notificationType = notificationType
        self.payload = payload
        self.isRead = isRead
        self.readAt = readAt
        self.createdAt = createdAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        self.notificationType = (try? c.decode(String.self, forKey: .notificationType)) ?? ""
        self.payload = try? c.decode([String: JSONValue].self, forKey: .payload)
        self.isRead = (try? c.decode(Bool.self, forKey: .isRead)) ?? false
        self.readAt = try? c.decode(String.self, forKey: .readAt)
        self.createdAt = try? c.decode(String.self, forKey: .createdAt)
    }
}

public struct UnreadCountDTO: Equatable, Sendable, Codable {
    public var unreadCount: Int

    enum CodingKeys: String, CodingKey {
        case unreadCount = "unread_count"
    }

    public init(unreadCount: Int = 0) {
        self.unreadCount = unreadCount
    }
}

public struct OaFinanceActivityPayloadDTO: Equatable, Sendable, Codable {
    public var documentId: String
    public var state: String
    public var title: String
    public var kind: String

    enum CodingKeys: String, CodingKey {
        case documentId = "document_id"
        case state, title, kind
    }

    public init(documentId: String = "", state: String = "", title: String = "", kind: String = "") {
        self.documentId = documentId
        self.state = state
        self.title = title
        self.kind = kind
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.documentId = (try? c.decode(String.self, forKey: .documentId)) ?? ""
        self.state = (try? c.decode(String.self, forKey: .state)) ?? ""
        self.title = (try? c.decode(String.self, forKey: .title)) ?? ""
        self.kind = (try? c.decode(String.self, forKey: .kind)) ?? ""
    }
}

public struct OaFinanceActivityItemDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var notificationType: String
    public var unread: Bool
    public var payload: OaFinanceActivityPayloadDTO?
    public var createdAt: String

    enum CodingKeys: String, CodingKey {
        case id
        case notificationType = "notification_type"
        case unread, payload
        case createdAt = "created_at"
    }

    public init(
        id: Int64 = 0,
        notificationType: String = "",
        unread: Bool = false,
        payload: OaFinanceActivityPayloadDTO? = nil,
        createdAt: String = ""
    ) {
        self.id = id
        self.notificationType = notificationType
        self.unread = unread
        self.payload = payload
        self.createdAt = createdAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        self.notificationType = (try? c.decode(String.self, forKey: .notificationType)) ?? ""
        self.unread = (try? c.decode(Bool.self, forKey: .unread)) ?? false
        self.payload = try? c.decode(OaFinanceActivityPayloadDTO.self, forKey: .payload)
        self.createdAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
    }
}

public struct OaFinanceNotificationsDTO: Equatable, Sendable, Codable {
    public var todos: [OaFinanceActivityItemDTO]
    public var items: [OaFinanceActivityItemDTO]
    public var approveCount: Int64
    public var payCount: Int64
    public var todoCount: Int64
    public var resultCount: Int64
    public var unreadResultCount: Int64

    enum CodingKeys: String, CodingKey {
        case todos, items
        case approveCount = "approve_count"
        case payCount = "pay_count"
        case todoCount = "todo_count"
        case resultCount = "result_count"
        case unreadResultCount = "unread_result_count"
    }

    public init(
        todos: [OaFinanceActivityItemDTO] = [],
        items: [OaFinanceActivityItemDTO] = [],
        approveCount: Int64 = 0,
        payCount: Int64 = 0,
        todoCount: Int64 = 0,
        resultCount: Int64 = 0,
        unreadResultCount: Int64 = 0
    ) {
        self.todos = todos
        self.items = items
        self.approveCount = approveCount
        self.payCount = payCount
        self.todoCount = todoCount
        self.resultCount = resultCount
        self.unreadResultCount = unreadResultCount
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.todos = (try? c.decode([OaFinanceActivityItemDTO].self, forKey: .todos)) ?? []
        self.items = (try? c.decode([OaFinanceActivityItemDTO].self, forKey: .items)) ?? []
        self.approveCount = (try? c.decode(Int64.self, forKey: .approveCount)) ?? 0
        self.payCount = (try? c.decode(Int64.self, forKey: .payCount)) ?? 0
        self.todoCount = (try? c.decode(Int64.self, forKey: .todoCount)) ?? 0
        self.resultCount = (try? c.decode(Int64.self, forKey: .resultCount)) ?? 0
        self.unreadResultCount = (try? c.decode(Int64.self, forKey: .unreadResultCount)) ?? 0
    }
}

public struct WorkbenchNotificationDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var userId: Int64?
    public var notificationType: String
    public var payload: [String: JSONValue]?
    public var isRead: Bool
    public var readAt: String?
    public var createdAt: String

    enum CodingKeys: String, CodingKey {
        case id
        case userId = "user_id"
        case notificationType = "notification_type"
        case payload
        case isRead = "is_read"
        case readAt = "read_at"
        case createdAt = "created_at"
    }

    public init(
        id: Int64 = 0,
        userId: Int64? = nil,
        notificationType: String = "",
        payload: [String: JSONValue]? = nil,
        isRead: Bool = false,
        readAt: String? = nil,
        createdAt: String = ""
    ) {
        self.id = id
        self.userId = userId
        self.notificationType = notificationType
        self.payload = payload
        self.isRead = isRead
        self.readAt = readAt
        self.createdAt = createdAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        self.userId = try? c.decode(Int64.self, forKey: .userId)
        self.notificationType = (try? c.decode(String.self, forKey: .notificationType)) ?? ""
        self.payload = try? c.decode([String: JSONValue].self, forKey: .payload)
        self.isRead = (try? c.decode(Bool.self, forKey: .isRead)) ?? false
        self.readAt = try? c.decode(String.self, forKey: .readAt)
        self.createdAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
    }
}

public struct GlobalSearchTaskHitDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var taskNo: String
    public var title: String?
    public var taskStatus: String?
    public var skuCode: String?

    enum CodingKeys: String, CodingKey {
        case id
        case taskNo = "task_no"
        case title
        case taskStatus = "task_status"
        case skuCode = "sku_code"
    }

    public init(id: Int64 = 0, taskNo: String = "", title: String? = nil, taskStatus: String? = nil, skuCode: String? = nil) {
        self.id = id
        self.taskNo = taskNo
        self.title = title
        self.taskStatus = taskStatus
        self.skuCode = skuCode
    }
}

public struct GlobalSearchAssetHitDTO: Identifiable, Equatable, Sendable, Codable {
    public var assetId: Int64
    public var resourceId: String?
    public var fileName: String
    public var sourceType: String
    public var taskNo: String?
    public var taskId: Int64?

    public var id: Int64 { assetId }

    enum CodingKeys: String, CodingKey {
        case assetId = "asset_id"
        case resourceId = "resource_id"
        case fileName = "file_name"
        case sourceType = "source_type"
        case taskNo = "task_no"
        case taskId = "task_id"
    }

    public init(
        assetId: Int64 = 0,
        resourceId: String? = nil,
        fileName: String = "",
        sourceType: String = "",
        taskNo: String? = nil,
        taskId: Int64? = nil
    ) {
        self.assetId = assetId
        self.resourceId = resourceId
        self.fileName = fileName
        self.sourceType = sourceType
        self.taskNo = taskNo
        self.taskId = taskId
    }
}

public struct SearchResultGroupDTO: Equatable, Sendable, Codable {
    public var tasks: [GlobalSearchTaskHitDTO]
    public var assets: [GlobalSearchAssetHitDTO]

    public init(tasks: [GlobalSearchTaskHitDTO] = [], assets: [GlobalSearchAssetHitDTO] = []) {
        self.tasks = tasks
        self.assets = assets
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.tasks = (try? c.decode([GlobalSearchTaskHitDTO].self, forKey: .tasks)) ?? []
        self.assets = (try? c.decode([GlobalSearchAssetHitDTO].self, forKey: .assets)) ?? []
    }
}

public struct GlobalSearchResponseDTO: Equatable, Sendable, Codable {
    public var query: String
    public var results: SearchResultGroupDTO?

    public init(query: String = "", results: SearchResultGroupDTO? = nil) {
        self.query = query
        self.results = results
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.query = (try? c.decode(String.self, forKey: .query)) ?? ""
        self.results = try? c.decode(SearchResultGroupDTO.self, forKey: .results)
    }
}

public struct RealtimeEventFrame: Equatable, Sendable, Codable {
    public var type: String
    public var payload: JSONValue?

    public init(type: String = "", payload: JSONValue? = nil) {
        self.type = type
        self.payload = payload
    }
}

public struct OaShopDTO: Equatable, Sendable, Codable {
    public var shopIdRaw: JSONValue?
    public var shopName: String
    public var platform: String

    public var shopId: String {
        shopIdRaw?.stringValue ?? ""
    }

    enum CodingKeys: String, CodingKey {
        case shopIdRaw = "shop_id"
        case shopName = "shop_name"
        case platform
    }

    public init(shopIdRaw: JSONValue? = nil, shopName: String = "", platform: String = "") {
        self.shopIdRaw = shopIdRaw
        self.shopName = shopName
        self.platform = platform
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.shopIdRaw = try? c.decode(JSONValue.self, forKey: .shopIdRaw)
        self.shopName = (try? c.decode(String.self, forKey: .shopName)) ?? ""
        self.platform = (try? c.decode(String.self, forKey: .platform)) ?? ""
    }

    public func toRecord() -> OaShopRecord {
        OaShopRecord(
            shopId: shopId,
            shopName: shopName.isEmpty ? "店铺 #\(shopId)" : shopName,
            platform: PlatformNormalizer.normalize(platform)
        )
    }
}

public struct OaOrderResultDTO<Row: Decodable & Sendable>: Decodable, Sendable {
    public var scopeState: String?
    public var rows: [Row]
    public var stale: Bool
    public var hasMore: Bool
    public var totalRows: Int64

    enum CodingKeys: String, CodingKey {
        case scopeState = "scope_state"
        case rows, stale
        case hasMore = "has_more"
        case totalRows = "total_rows"
    }

    public init(scopeState: String? = nil, rows: [Row] = [], stale: Bool = false, hasMore: Bool = false, totalRows: Int64 = 0) {
        self.scopeState = scopeState
        self.rows = rows
        self.stale = stale
        self.hasMore = hasMore
        self.totalRows = totalRows
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.scopeState = try? c.decode(String.self, forKey: .scopeState)
        self.rows = (try? c.decode([Row].self, forKey: .rows)) ?? []
        self.stale = (try? c.decode(Bool.self, forKey: .stale)) ?? false
        self.hasMore = (try? c.decode(Bool.self, forKey: .hasMore)) ?? false
        self.totalRows = (try? c.decode(Int64.self, forKey: .totalRows)) ?? 0
    }
}

// MARK: - Notification Mapping (aligned with d50d03d)

public enum NotificationMapper {
    public static func mapEventTypeLabel(_ rawType: String) -> String {
        switch rawType.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "task_assigned": "设计任务已指派"
        case "task_submitted", "task_review_requested": "设计稿待审核"
        case "task_rejected", "task_returned": "设计稿被退回"
        case "task_approved", "task_completed": "设计任务已完成"
        case "task_commented": "任务有新评论"
        case "oa_onboarding_approval": "入职申请待审批"
        case "oa_onboarding_arrival": "新员工入职报道提醒"
        case "oa_contract_expiring": "劳动合同即将到期"
        case "oa_probation_review": "试用期转正评估提醒"
        case "oa_onboarding_welcome": "欢迎加入永箔工作台"
        case "finance_todo", "approval_pending": "财务单据待审批"
        case "finance_approved": "财务单据已通过"
        case "finance_rejected": "财务单据被驳回"
        case "finance_paid": "财务单据已付款"
        case "settlement_generated", "settlement_batch_generated": "计件结算批次已生成"
        case "settlement_confirmed", "settlement_batch_confirmed": "计件结算批次已确认"
        case "supplement_submitted": "计件补录申请"
        case "supplement_approved": "计件补录已通过"
        case "supplement_rejected": "计件补录已驳回"
        case "asset_uploaded", "upload_completed", "asset_workbench_submission_created", "submission_created":
            "提交了定制交稿"
        case "asset_workbench_submission_voided", "submission_voided":
            "定制交稿已作废"
        case "asset_workbench_file_deleted", "drive_file_deleted", "files_batch_deleted":
            "删除了交付文件"
        case "asset_workbench_file_moved", "files_batch_moved":
            "移动了交付文件"
        case "asset_workbench_batch_generated":
            "计件结算批次已生成"
        case "asset_workbench_batch_confirmed":
            "计件结算批次已确认"
        case "asset_workbench_batch_cancelled":
            "计件结算批次已取消"
        case "asset_workbench_supplement_created", "supplement_created":
            "提交了计件补录"
        case "asset_workbench_supplement_deleted":
            "计件补录已移除"
        case "asset_workbench_pricing_updated":
            "计件核价已更新"
        case "asset_workbench_qc_imported", "error_import_created":
            "质检差错已导入"
        case "asset_upload_failed", "sync_failed": "资产同步异常"
        default:
            rawType.isEmpty ? "工作台通知" : rawType.replacingOccurrences(of: "_", with: " ")
        }
    }

    public static func mapMain(_ dto: MainNotificationDTO) -> NotificationItem {
        let payload = dto.payload
        let rawTitle = payload?["title"]?.stringValue
        let title: String
        if let rawTitle, !isMachineIdentifier(rawTitle) {
            title = rawTitle
        } else {
            title = mapEventTypeLabel(rawTitle ?? dto.notificationType)
        }

        let taskNo = payload?["task_no"]?.stringValue
            ?? payload?["sku_code"]?.stringValue
            ?? payload?["document_id"]?.stringValue
            ?? ""
        let msgBody = payload?["message"]?.stringValue
            ?? payload?["reason"]?.stringValue
            ?? payload?["error_message"]?.stringValue
            ?? payload?["due_date"]?.stringValue
            ?? payload?["planned_join_date"]?.stringValue
            ?? ""

        let hasTask = payload?["task_id"] != nil
        let nType = dto.notificationType.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let targetMod: OaModule = if hasTask {
            .tasks
        } else if nType == "oa_onboarding_approval" {
            .approve
        } else if ["oa_onboarding_arrival", "oa_contract_expiring", "oa_probation_review", "oa_onboarding_welcome"].contains(nType) {
            .people
        } else {
            .inbox
        }

        let category: String = if nType.contains("sync") || title.contains("同步") {
            "同步异常"
        } else if targetMod == .approve {
            "审批待办"
        } else if targetMod == .people {
            "人事提醒"
        } else if targetMod == .tasks {
            "任务协作"
        } else {
            "系统通知"
        }

        var summaryParts: [String] = []
        if !taskNo.isEmpty { summaryParts.append(taskNo) }
        if !msgBody.isEmpty && msgBody.caseInsensitiveCompare(taskNo) != .orderedSame {
            summaryParts.append(msgBody)
        }

        let priority = NotificationHelper.inferPriority(
            sourceKind: "main",
            notificationType: dto.notificationType,
            title: title,
            body: msgBody,
            isUnread: !dto.isRead
        )

        return NotificationItem(
            id: "main-\(dto.id)",
            backendId: dto.id,
            sourceKind: "main",
            notificationType: dto.notificationType,
            priority: priority,
            category: category,
            referenceCode: taskNo,
            title: title.isEmpty ? "工作台通知" : title,
            subtitle: summaryParts.isEmpty ? category : summaryParts.joined(separator: " · "),
            detailSummary: !msgBody.isEmpty ? msgBody : (taskNo.isEmpty ? title : "关联单号：\(taskNo)"),
            state: dto.isRead ? "已读" : "未读",
            createdAt: ApiValueHelpers.parseNaiveUtcOrOffset(dto.createdAt),
            targetModule: targetMod,
            targetTaskIndex: 0,
            isRead: dto.isRead
        )
    }

    public static func mapFinance(_ dto: OaFinanceActivityItemDTO) -> NotificationItem {
        let docId = dto.payload?.documentId ?? ""
        let rawTitle = dto.payload?.title ?? ""
        let title = rawTitle.isEmpty ? mapEventTypeLabel(dto.notificationType) : rawTitle
        let stateText = dto.payload?.state ?? (dto.unread ? "待处理" : "已读")
        let summaryParts = [docId, stateText].filter { !$0.isEmpty }
        let priority = NotificationHelper.inferPriority(
            sourceKind: "finance",
            notificationType: dto.notificationType,
            title: title,
            body: stateText,
            isUnread: dto.unread
        )

        return NotificationItem(
            id: "finance-\(dto.id)",
            backendId: dto.id,
            sourceKind: "finance",
            notificationType: dto.notificationType,
            priority: priority,
            category: "财务审批",
            referenceCode: docId,
            title: title,
            subtitle: summaryParts.isEmpty ? "财务审批动态" : summaryParts.joined(separator: " · "),
            detailSummary: docId.isEmpty ? "\(title)（\(stateText)）" : "单据 \(docId) · \(title) · 当前状态：\(stateText)",
            state: dto.unread ? "待审批" : "已读",
            createdAt: ApiValueHelpers.parseNaiveUtcOrOffset(dto.createdAt),
            targetModule: .approve,
            targetTaskIndex: 0,
            isRead: !dto.unread
        )
    }

    public static func mapWorkbench(_ dto: WorkbenchNotificationDTO) -> NotificationItem {
        let nType = dto.notificationType.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let isSettle = nType.contains("settle") || nType.contains("supplement") || nType.contains("batch")
        let rawTitle = dto.payload?["title"]?.stringValue
        let wbTitle = (rawTitle != nil && !isMachineIdentifier(rawTitle!))
            ? rawTitle!
            : mapEventTypeLabel(dto.notificationType)

        let refCode = dto.payload?["submission_no"]?.stringValue
            ?? dto.payload?["batch_no"]?.stringValue
            ?? dto.payload?["order_no"]?.stringValue
            ?? dto.payload?["file_name"]?.stringValue
            ?? dto.payload?["filename"]?.stringValue
            ?? ""
        let ownerName = dto.payload?["owner_name"]?.stringValue
            ?? dto.payload?["actor_display_name"]?.stringValue
            ?? dto.payload?["actor_name"]?.stringValue
            ?? ""
        let dirName = dto.payload?["directory_name"]?.stringValue
            ?? dto.payload?["upload_directory_name"]?.stringValue
            ?? ""
        let fileCount = dto.payload?["file_count"]?.stringValue
            ?? dto.payload?["item_count"]?.stringValue
            ?? ""
        let bizMonth = dto.payload?["business_month"]?.stringValue ?? ""
        let msg = dto.payload?["message"]?.stringValue
            ?? dto.payload?["reason"]?.stringValue
            ?? ""

        var subParts: [String] = []
        if !ownerName.isEmpty { subParts.append(ownerName) }
        if !refCode.isEmpty { subParts.append(refCode) }
        if !dirName.isEmpty { subParts.append(dirName) }
        if !fileCount.isEmpty { subParts.append("共 \(fileCount) 项") }
        if !bizMonth.isEmpty { subParts.append(bizMonth) }
        if !msg.isEmpty && msg.caseInsensitiveCompare(refCode) != .orderedSame {
            subParts.append(msg)
        }

        let priority = NotificationHelper.inferPriority(
            sourceKind: "workbench",
            notificationType: dto.notificationType,
            title: wbTitle,
            body: msg,
            isUnread: !dto.isRead
        )

        return NotificationItem(
            id: "wb-\(dto.id)",
            backendId: dto.id,
            sourceKind: "workbench",
            notificationType: dto.notificationType,
            priority: priority,
            category: isSettle ? "计件结算" : "定制交稿",
            referenceCode: refCode,
            title: wbTitle,
            subtitle: subParts.isEmpty ? (isSettle ? "计件结算动态" : "资产工作台动态") : subParts.joined(separator: " · "),
            detailSummary: !msg.isEmpty ? msg : (refCode.isEmpty ? wbTitle : "\(wbTitle)（\(refCode)）"),
            state: dto.isRead ? "已读" : "未读",
            createdAt: ApiValueHelpers.parseNaiveUtcOrOffset(dto.createdAt),
            targetModule: isSettle ? .settle : .delivery,
            targetTaskIndex: 0,
            isRead: dto.isRead
        )
    }

    private static func isMachineIdentifier(_ raw: String) -> Bool {
        !raw.isEmpty && raw.unicodeScalars.allSatisfy { scalar in
            (scalar.value >= 48 && scalar.value <= 57) // 0-9
                || (scalar.value >= 65 && scalar.value <= 90) // A-Z
                || (scalar.value >= 97 && scalar.value <= 122) // a-z
                || scalar == "_" || scalar == "." || scalar == "-"
        }
    }
}

// MARK: - Notification, Search & Shops Client

/// 主站通知、财务审批通知、资产工作台通知、全局搜索与店铺目录客户端。
public struct NotificationAndSearchClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listMainNotifications(limit: Int = 40, cursor: String? = nil) async throws -> ApiCursorEnvelope<MainNotificationDTO> {
        let path = YongboHTTPTransport.buildQuery(
            "/v1/me/notifications",
            parameters: [("limit", String(limit)), ("cursor", cursor)]
        )
        return try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/me/notifications"
        )
    }

    public func unreadCount() async throws -> Int {
        let resp: ApiDataEnvelope<UnreadCountDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/me/notifications/unread-count",
            pathTemplate: "/v1/me/notifications/unread-count"
        )
        return resp.data?.unreadCount ?? 0
    }

    public func markMainNotificationRead(id: Int64) async throws {
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/me/notifications/\(id)/read",
            pathTemplate: "/v1/me/notifications/{id}/read"
        )
    }

    public func markAllMainNotificationsRead() async throws {
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/me/notifications/read-all",
            pathTemplate: "/v1/me/notifications/read-all"
        )
    }

    public func listFinanceNotifications(limit: Int = 30) async throws -> OaFinanceNotificationsDTO? {
        let path = YongboHTTPTransport.buildQuery(
            "/oa-api/finance/notifications",
            parameters: [("limit", String(limit))]
        )
        let resp: ApiDataEnvelope<OaFinanceNotificationsDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/oa-api/finance/notifications"
        )
        return resp.data
    }

    public func markFinanceNotificationRead(id: Int64) async throws {
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/oa-api/finance/notifications/\(id)/read",
            pathTemplate: "/oa-api/finance/notifications/{id}/read"
        )
    }

    public func listWorkbenchNotifications(limit: Int = 30, cursor: String? = nil) async throws -> ApiCursorEnvelope<WorkbenchNotificationDTO> {
        let path = YongboHTTPTransport.buildQuery(
            "/v1/asset-workbench/notifications",
            parameters: [("limit", String(limit)), ("cursor", cursor)]
        )
        return try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/asset-workbench/notifications"
        )
    }

    public func markWorkbenchNotificationRead(id: Int64) async throws {
        struct EmptyBody: Encodable, Sendable {}
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/notifications/\(id)/read",
            pathTemplate: "/v1/asset-workbench/notifications/{id}/read",
            body: EmptyBody()
        )
    }

    public func markAllWorkbenchNotificationsRead() async throws {
        struct EmptyBody: Encodable, Sendable {}
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/notifications/read-all",
            pathTemplate: "/v1/asset-workbench/notifications/read-all",
            body: EmptyBody()
        )
    }

    public func globalSearch(query: String, scope: String = "all", limit: Int = 15) async throws -> GlobalSearchResponseDTO {
        let path = YongboHTTPTransport.buildQuery(
            "/v1/search",
            parameters: [("q", query), ("scope", scope), ("limit", String(limit))]
        )
        return try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/search"
        )
    }

    public func listShops() async throws -> [OaShopRecord] {
        let resp: ApiDataEnvelope<OaOrderResultDTO<OaShopDTO>> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/oa-api/orders/shops",
            pathTemplate: "/oa-api/orders/shops"
        )
        return (resp.data?.rows ?? []).map { $0.toRecord() }.filter { !$0.shopId.isEmpty }
    }
}
