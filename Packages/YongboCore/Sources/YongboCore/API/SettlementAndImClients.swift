import Foundation

// MARK: - Piecework Exact Cent-Level Math (aligned with a251e4f)

public enum PieceworkMoneyMath {
    /// 按分四舍五入（AwayFromZero / plain），确保与服务端与 Windows 端逐分一致。
    public static func roundToCent(_ value: Decimal) -> Decimal {
        var input = value
        var output = Decimal()
        NSDecimalRound(&output, &input, 2, .plain)
        return output
    }

    /// 计件毛额统一口径：PieceworkGross = round2(GrossAmount) + round2(SupplementAmount)
    public static func pieceworkGross(grossAmount: Decimal, supplementAmount: Decimal) -> Decimal {
        roundToCent(grossAmount) + roundToCent(supplementAmount)
    }
}

// MARK: - Missing Profile Diagnostics Parser (aligned with b082c13)

public struct MissingProfilePersonDiagnostic: Identifiable, Equatable, Sendable {
    public let id: String
    public let userId: Int64?
    public let displayName: String
    public let missingFields: [String]
    public let reason: String

    public init(id: String = UUID().uuidString, userId: Int64? = nil, displayName: String, missingFields: [String], reason: String) {
        self.id = id
        self.userId = userId
        self.displayName = displayName
        self.missingFields = missingFields
        self.reason = reason
    }
}

public struct MissingProfileDiagnosticReport: Identifiable, Equatable, Sendable {
    public let id = UUID()
    public let title: String
    public let message: String
    public let traceId: String
    public let items: [MissingProfilePersonDiagnostic]

    public init(title: String, message: String, traceId: String, items: [MissingProfilePersonDiagnostic]) {
        self.title = title
        self.message = message
        self.traceId = traceId
        self.items = items
    }
}

/// 解析结算批次生成/确认失败时后端返回的 `ApiErrorInfo.detailsJSON` 缺失档案诊断信息。
public enum MissingProfileDiagnosticParser {
    public static func parse(from errorInfo: ApiErrorInfo) -> MissingProfileDiagnosticReport? {
        guard let raw = errorInfo.detailsJSON,
              let data = raw.data(using: .utf8),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return nil
        }

        let rawList = (obj["missing_profiles"] as? [[String: Any]])
            ?? (obj["missing_payees"] as? [[String: Any]])
            ?? (obj["items"] as? [[String: Any]])
            ?? []

        guard !rawList.isEmpty else { return nil }

        let items: [MissingProfilePersonDiagnostic] = rawList.enumerated().map { idx, item in
            let uid = (item["user_id"] as? NSNumber)?.int64Value
            let name = (item["display_name"] as? String)
                ?? (item["name"] as? String)
                ?? (item["username"] as? String)
                ?? "人员 #\(idx + 1)"
            let fields = (item["missing_fields"] as? [String])
                ?? (item["fields"] as? [String])
                ?? []
            let reason = (item["reason"] as? String)
                ?? (fields.isEmpty ? "结算档案信息不完整" : "缺少：\(fields.map(mapFieldLabel).joined(separator: "、"))")
            return MissingProfilePersonDiagnostic(
                id: "\(uid ?? Int64(idx))-\(name)",
                userId: uid,
                displayName: name,
                missingFields: fields.map(mapFieldLabel),
                reason: reason
            )
        }

        return MissingProfileDiagnosticReport(
            title: "批次校验未通过 · 发现 \(items.count) 位人员缺失结算档案",
            message: errorInfo.message,
            traceId: errorInfo.traceId,
            items: items
        )
    }

    private static func mapFieldLabel(_ raw: String) -> String {
        switch raw.lowercased() {
        case "bank_account", "payee_account": "收款账号"
        case "bank_name": "开户行"
        case "id_card", "id_number": "身份证号"
        case "settlement_grade", "grade": "外包定级"
        case "tax_profile": "个税申报信息"
        case "mobile", "phone": "手机号"
        default: raw
        }
    }
}

// MARK: - Settlement DTOs & Client (1:1 aligned with WorkbenchSettlementClient.cs)

public struct WorkbenchSettlementMonthDTO: Equatable, Sendable, Codable {
    public var businessMonth: String
    public var itemCount: Int
    public var grossAmount: SafeDecimal
    public var supplementAmount: SafeDecimal
    public var deductionAmount: SafeDecimal
    public var netAmount: SafeDecimal
    public var status: String

    enum CodingKeys: String, CodingKey {
        case status
        case businessMonth = "business_month"
        case itemCount = "item_count"
        case grossAmount = "gross_amount"
        case supplementAmount = "supplement_amount"
        case deductionAmount = "deduction_amount"
        case netAmount = "net_amount"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        businessMonth = (try? c.decode(String.self, forKey: .businessMonth)) ?? ""
        itemCount = (try? c.decode(Int.self, forKey: .itemCount)) ?? 0
        grossAmount = (try? c.decode(SafeDecimal.self, forKey: .grossAmount)) ?? SafeDecimal(0)
        supplementAmount = (try? c.decode(SafeDecimal.self, forKey: .supplementAmount)) ?? SafeDecimal(0)
        deductionAmount = (try? c.decode(SafeDecimal.self, forKey: .deductionAmount)) ?? SafeDecimal(0)
        netAmount = (try? c.decode(SafeDecimal.self, forKey: .netAmount)) ?? SafeDecimal(0)
        status = (try? c.decode(String.self, forKey: .status)) ?? ""
    }
}

public struct WorkbenchMySettlementDTO: Equatable, Sendable, Codable {
    public var currentMonth: String
    public var estimatedNetAmount: SafeDecimal
    public var months: [WorkbenchSettlementMonthDTO]

    enum CodingKeys: String, CodingKey {
        case months
        case currentMonth = "current_month"
        case estimatedNetAmount = "estimated_net_amount"
    }

    public init(currentMonth: String = "", estimatedNetAmount: SafeDecimal = SafeDecimal(0), months: [WorkbenchSettlementMonthDTO] = []) {
        self.currentMonth = currentMonth
        self.estimatedNetAmount = estimatedNetAmount
        self.months = months
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        currentMonth = (try? c.decode(String.self, forKey: .currentMonth)) ?? ""
        estimatedNetAmount = (try? c.decode(SafeDecimal.self, forKey: .estimatedNetAmount)) ?? SafeDecimal(0)
        months = (try? c.decode([WorkbenchSettlementMonthDTO].self, forKey: .months)) ?? []
    }
}

public struct SettlementBatchDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var batchNo: String
    public var period: String
    public var state: String // draft | generated | confirmed | paid | cancelled | void
    public var payeeCount: Int
    public var itemCount: Int
    public var grossAmount: SafeDecimal
    public var supplementAmount: SafeDecimal
    public var deductionAmount: SafeDecimal
    public var netAmount: SafeDecimal?
    public var createdAt: String

    public var isVoidOrCancelled: Bool {
        let s = state.lowercased()
        return s == "void" || s == "cancelled" || s == "canceled" || displayState == "已作废"
    }

    public var countDisplayLabel: String {
        if payeeCount > 0 {
            return "收款人数：\(payeeCount.formatted()) 人"
        }
        return "计件条数：\(itemCount.formatted()) 项"
    }

    public var pieceworkGross: Decimal {
        PieceworkMoneyMath.pieceworkGross(grossAmount: grossAmount.value, supplementAmount: supplementAmount.value)
    }

    public var netPayable: Decimal {
        if let netAmount { return PieceworkMoneyMath.roundToCent(netAmount.value) }
        return pieceworkGross - PieceworkMoneyMath.roundToCent(deductionAmount.value)
    }

    public var displayState: String {
        switch state.lowercased() {
        case "draft": "草稿"
        case "generated", "pending", "open": "已生成"
        case "confirmed": "已确认"
        case "paid", "settled": "已发放"
        case "cancelled", "canceled", "void": "已作废"
        default: state.isEmpty ? "已生成" : state
        }
    }

    enum CodingKeys: String, CodingKey {
        case id, period, state, status
        case batchNo = "batch_no"
        case businessMonth = "business_month"
        case payeeCount = "payee_count"
        case itemCount = "item_count"
        case grossAmount = "gross_amount"
        case supplementAmount = "supplement_amount"
        case deductionAmount = "deduction_amount"
        case netAmount = "net_amount"
        case createdAt = "created_at"
        case confirmedAt = "confirmed_at"
    }

    public init(
        id: Int64,
        batchNo: String,
        period: String,
        state: String,
        payeeCount: Int,
        itemCount: Int = 0,
        grossAmount: SafeDecimal,
        supplementAmount: SafeDecimal,
        deductionAmount: SafeDecimal = SafeDecimal(0),
        netAmount: SafeDecimal? = nil,
        createdAt: String = ""
    ) {
        self.id = id
        self.batchNo = batchNo
        self.period = period
        self.state = state
        self.payeeCount = payeeCount
        self.itemCount = itemCount
        self.grossAmount = grossAmount
        self.supplementAmount = supplementAmount
        self.deductionAmount = deductionAmount
        self.netAmount = netAmount
        self.createdAt = createdAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        let rawBatchNo = (try? c.decode(String.self, forKey: .batchNo)) ?? ""
        batchNo = rawBatchNo.isEmpty ? "BATCH-\(id)" : rawBatchNo
        let bm = (try? c.decode(String.self, forKey: .businessMonth)) ?? ""
        let legacyPeriod = (try? c.decode(String.self, forKey: .period)) ?? ""
        period = !bm.isEmpty ? bm : legacyPeriod
        let realStatus = (try? c.decode(String.self, forKey: .status)) ?? ""
        let legacyState = (try? c.decode(String.self, forKey: .state)) ?? ""
        state = !realStatus.isEmpty ? realStatus : (!legacyState.isEmpty ? legacyState : "generated")
        // 严格区分 payee_count（人数）与 item_count（计件条数），绝不把条数错当成人数
        payeeCount = (try? c.decode(Int.self, forKey: .payeeCount)) ?? 0
        itemCount = (try? c.decode(Int.self, forKey: .itemCount)) ?? 0
        grossAmount = (try? c.decode(SafeDecimal.self, forKey: .grossAmount)) ?? SafeDecimal(0)
        supplementAmount = (try? c.decode(SafeDecimal.self, forKey: .supplementAmount)) ?? SafeDecimal(0)
        deductionAmount = (try? c.decode(SafeDecimal.self, forKey: .deductionAmount)) ?? SafeDecimal(0)
        netAmount = try? c.decode(SafeDecimal.self, forKey: .netAmount)
        let ca = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
        let cfa = (try? c.decode(String.self, forKey: .confirmedAt)) ?? ""
        createdAt = !ca.isEmpty ? ca : cfa
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(batchNo, forKey: .batchNo)
        try c.encode(period, forKey: .businessMonth)
        try c.encode(state, forKey: .status)
        try c.encode(payeeCount, forKey: .itemCount)
        try c.encode(grossAmount, forKey: .grossAmount)
        try c.encode(supplementAmount, forKey: .supplementAmount)
        try c.encode(deductionAmount, forKey: .deductionAmount)
        try c.encodeIfPresent(netAmount, forKey: .netAmount)
        try c.encode(createdAt, forKey: .createdAt)
    }
}

public struct SupplementRecordDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var payeeUserId: Int64
    public var payeeName: String
    public var supplementDate: String
    public var operationSource: String
    public var title: String
    public var amount: SafeDecimal
    public var status: String
    public var attachmentName: String?
    public var attachmentURL: String?

    enum CodingKeys: String, CodingKey {
        case id, title, amount, status
        case payeeUserId = "payee_user_id"
        case payeeName = "payee_name"
        case supplementDate = "supplement_date"
        case businessMonth = "business_month"
        case orderNo = "order_no"
        case difficultyClass = "difficulty_class"
        case grossAmount = "gross_amount"
        case operationSource = "operation_source"
        case attachmentName = "attachment_name"
        case attachmentURL = "attachment_url"
    }

    public init(
        id: Int64,
        payeeUserId: Int64,
        payeeName: String,
        supplementDate: String,
        operationSource: String = "self_supplement",
        title: String,
        amount: SafeDecimal,
        status: String = "待审核",
        attachmentName: String? = nil,
        attachmentURL: String? = nil
    ) {
        self.id = id
        self.payeeUserId = payeeUserId
        self.payeeName = payeeName
        self.supplementDate = supplementDate
        self.operationSource = operationSource
        self.title = title
        self.amount = amount
        self.status = status
        self.attachmentName = attachmentName
        self.attachmentURL = attachmentURL
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        payeeUserId = (try? c.decode(Int64.self, forKey: .payeeUserId)) ?? 0
        let pn = (try? c.decode(String.self, forKey: .payeeName)) ?? ""
        payeeName = pn.isEmpty ? "成员 #\(payeeUserId)" : pn
        let sd = (try? c.decode(String.self, forKey: .supplementDate)) ?? ""
        let bm = (try? c.decode(String.self, forKey: .businessMonth)) ?? ""
        supplementDate = !sd.isEmpty ? sd : bm
        operationSource = (try? c.decode(String.self, forKey: .operationSource)) ?? "self_supplement"

        let rawTitle = (try? c.decode(String.self, forKey: .title)) ?? ""
        let orderNo = (try? c.decode(String.self, forKey: .orderNo)) ?? ""
        let diff = (try? c.decode(String.self, forKey: .difficultyClass)) ?? ""
        if !rawTitle.isEmpty {
            title = rawTitle
        } else {
            let parts = [orderNo.isEmpty ? nil : "单号 \(orderNo)", diff.isEmpty ? nil : diff].compactMap { $0 }
            title = parts.isEmpty ? "计件补录 #\(id)" : parts.joined(separator: " · ")
        }

        if let gross = try? c.decode(SafeDecimal.self, forKey: .grossAmount) {
            amount = gross
        } else {
            amount = (try? c.decode(SafeDecimal.self, forKey: .amount)) ?? SafeDecimal(0)
        }

        let rawSt = (try? c.decode(String.self, forKey: .status)) ?? ""
        status = switch rawSt.lowercased() {
        case "pending", "pending_review", "waiting": "待审核"
        case "approved", "active", "settled": "已通过"
        case "rejected", "cancelled", "deleted": "已驳回"
        default: rawSt.isEmpty ? "已生效" : rawSt
        }
        attachmentName = try? c.decode(String.self, forKey: .attachmentName)
        attachmentURL = try? c.decode(String.self, forKey: .attachmentURL)
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(payeeUserId, forKey: .payeeUserId)
        try c.encode(payeeName, forKey: .payeeName)
        try c.encode(supplementDate, forKey: .supplementDate)
        try c.encode(operationSource, forKey: .operationSource)
        try c.encode(title, forKey: .title)
        try c.encode(amount, forKey: .grossAmount)
        try c.encode(status, forKey: .status)
        try c.encodeIfPresent(attachmentName, forKey: .attachmentName)
        try c.encodeIfPresent(attachmentURL, forKey: .attachmentURL)
    }
}

public struct SettlementClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func getMySettlement() async throws -> WorkbenchMySettlementDTO? {
        let resp: ApiDataEnvelope<WorkbenchMySettlementDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/settlement/my",
            pathTemplate: "/v1/asset-workbench/settlement/my"
        )
        return resp.data
    }

    public func listBatches(businessMonth: String? = nil, page: Int = 1, pageSize: Int = 30) async throws -> [SettlementBatchDTO] {
        let path = YongboHTTPTransport.buildQuery("/v1/asset-workbench/settlement/batches", parameters: [
            ("business_month", businessMonth),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiPagedEnvelope<SettlementBatchDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/v1/asset-workbench/settlement/batches"
        )
        return resp.data
    }

    public func listSupplements(businessMonth: String? = nil, page: Int = 1, pageSize: Int = 50) async throws -> [SupplementRecordDTO] {
        let path = YongboHTTPTransport.buildQuery("/v1/asset-workbench/settlement/supplements", parameters: [
            ("business_month", businessMonth),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiPagedEnvelope<SupplementRecordDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/v1/asset-workbench/settlement/supplements"
        )
        return resp.data
    }

    public func generateBatch(businessMonth: String) async throws -> SettlementBatchDTO? {
        struct GenBody: Encodable, Sendable { let business_month: String }
        let resp: ApiDataEnvelope<SettlementBatchDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/settlement/batches",
            pathTemplate: "/v1/asset-workbench/settlement/batches",
            body: GenBody(business_month: businessMonth),
            timeout: 45
        )
        return resp.data
    }

    public func confirmBatch(batchId: Int64) async throws {
        struct EmptyBody: Encodable, Sendable {}
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/settlement/batches/\(batchId)/confirm",
            pathTemplate: "/v1/asset-workbench/settlement/batches/{id}/confirm",
            body: EmptyBody()
        )
    }

    public func cancelBatch(batchId: Int64, reason: String) async throws {
        struct CancelBody: Encodable, Sendable { let reason: String }
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/settlement/batches/\(batchId)/cancel",
            pathTemplate: "/v1/asset-workbench/settlement/batches/{id}/cancel",
            body: CancelBody(reason: reason)
        )
    }

    public func createSupplement(
        payeeUserId: Int64,
        businessMonth: String,
        orderNo: String,
        difficultyClass: String = "标准",
        pageCount: Int = 1,
        supplementDate: String,
        notes: String = ""
    ) async throws -> SupplementRecordDTO? {
        struct Body: Encodable, Sendable {
            let payee_user_id: Int64
            let business_month: String
            let order_no: String
            let difficulty_class: String
            let finalized: Bool
            let page_count: Int
            let supplement_date: String
            let notes: String
        }
        let resp: ApiDataEnvelope<SupplementRecordDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/settlement/supplements",
            pathTemplate: "/v1/asset-workbench/settlement/supplements",
            body: Body(
                payee_user_id: payeeUserId,
                business_month: businessMonth,
                order_no: orderNo,
                difficulty_class: difficultyClass,
                finalized: true,
                page_count: pageCount,
                supplement_date: supplementDate,
                notes: notes
            )
        )
        return resp.data
    }

    public func deleteSupplement(id: Int64, reason: String) async throws {
        struct Body: Encodable, Sendable { let reason: String }
        try await transport.sendNoContent(
            method: "DELETE",
            pathAndQuery: "/v1/asset-workbench/settlement/supplements/\(id)",
            pathTemplate: "/v1/asset-workbench/settlement/supplements/{id}",
            body: Body(reason: reason)
        )
    }
}

// MARK: - Enterprise IM DTOs, Client & Local Cache (1:1 aligned with ImClient.cs)

public struct ImConversationDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var backendId: Int64
    public var title: String
    public var kind: String
    public var isGroup: Bool
    public var memberCount: Int
    public var unreadCount: Int
    public var isPinned: Bool
    public var isMuted: Bool
    public var lastSeq: Int64
    public var readSeq: Int64
    public var lastMessagePreview: String
    public var lastMessageTime: String

    enum CodingKeys: String, CodingKey {
        case id, kind, name, title, pinned, muted
        case firstSeq = "first_seq"
        case lastSeq = "last_seq"
        case readSeq = "read_seq"
        case isGroup = "is_group"
        case memberCount = "member_count"
        case unreadCount = "unread_count"
        case lastMessagePreview = "last_message_preview"
        case lastMessageTime = "last_message_time"
    }

    public init(
        id: String,
        backendId: Int64 = 0,
        title: String,
        kind: String = "group",
        isGroup: Bool = false,
        memberCount: Int = 2,
        unreadCount: Int = 0,
        isPinned: Bool = false,
        isMuted: Bool = false,
        lastSeq: Int64 = 0,
        readSeq: Int64 = 0,
        lastMessagePreview: String = "",
        lastMessageTime: String = ""
    ) {
        self.id = id
        self.backendId = backendId
        self.title = title
        self.kind = kind
        self.isGroup = isGroup
        self.memberCount = memberCount
        self.unreadCount = unreadCount
        self.isPinned = isPinned
        self.isMuted = isMuted
        self.lastSeq = lastSeq
        self.readSeq = readSeq
        self.lastMessagePreview = lastMessagePreview
        self.lastMessageTime = lastMessageTime
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let idVal = try? c.decode(JSONValue.self, forKey: .id)
        backendId = idVal?.int64Value ?? 0
        id = idVal?.stringValue ?? ""
        kind = (try? c.decode(String.self, forKey: .kind)) ?? "direct"
        let rawName = (try? c.decode(String.self, forKey: .name)) ?? ""
        let rawTitle = (try? c.decode(String.self, forKey: .title)) ?? ""
        title = !rawName.isEmpty ? rawName : (!rawTitle.isEmpty ? rawTitle : "会话 #\(id)")
        if let g = try? c.decode(Bool.self, forKey: .isGroup) {
            isGroup = g
        } else {
            isGroup = kind.lowercased() != "direct"
        }
        memberCount = (try? c.decode(Int.self, forKey: .memberCount)) ?? (isGroup ? 3 : 2)
        lastSeq = (try? c.decode(Int64.self, forKey: .lastSeq)) ?? 0
        readSeq = (try? c.decode(Int64.self, forKey: .readSeq)) ?? 0
        if let explicitUnread = try? c.decode(Int.self, forKey: .unreadCount) {
            unreadCount = explicitUnread
        } else {
            unreadCount = max(0, Int(lastSeq - readSeq))
        }
        isPinned = (try? c.decode(Bool.self, forKey: .pinned)) ?? false
        isMuted = (try? c.decode(Bool.self, forKey: .muted)) ?? false
        lastMessagePreview = (try? c.decode(String.self, forKey: .lastMessagePreview)) ?? (isGroup ? "群聊会话" : "私聊会话")
        lastMessageTime = (try? c.decode(String.self, forKey: .lastMessageTime)) ?? ""
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(title, forKey: .name)
        try c.encode(kind, forKey: .kind)
        try c.encode(isGroup, forKey: .isGroup)
        try c.encode(unreadCount, forKey: .unreadCount)
        try c.encode(isPinned, forKey: .pinned)
        try c.encode(lastMessagePreview, forKey: .lastMessagePreview)
        try c.encode(lastMessageTime, forKey: .lastMessageTime)
    }
}

public struct ImPersonDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var name: String
    public var status: String

    public init(id: Int64 = 0, name: String = "", status: String = "") {
        self.id = id
        self.name = name
        self.status = status
    }
}

public struct ImMessageDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var seq: Int64
    public var conversationId: String
    public var senderId: Int64
    public var senderName: String
    public var isSelf: Bool
    public var text: String
    public var attachmentFileName: String?
    public var chatFileId: Int64
    public var assetId: Int64
    public var sentAtLabel: String
    public var revoked: Bool

    public init(
        id: String = UUID().uuidString,
        seq: Int64 = 0,
        conversationId: String,
        senderId: Int64 = 0,
        senderName: String,
        isSelf: Bool,
        text: String,
        attachmentFileName: String? = nil,
        chatFileId: Int64 = 0,
        assetId: Int64 = 0,
        sentAtLabel: String = "刚刚",
        revoked: Bool = false
    ) {
        self.id = id
        self.seq = seq
        self.conversationId = conversationId
        self.senderId = senderId
        self.senderName = senderName
        self.isSelf = isSelf
        self.text = text
        self.attachmentFileName = attachmentFileName
        self.chatFileId = chatFileId
        self.assetId = assetId
        self.sentAtLabel = sentAtLabel
        self.revoked = revoked
    }
}

private struct ImWireMessageDTO: Decodable, Sendable {
    let seq: Int64
    let senderId: Int64
    let senderName: String
    let clientMsgId: String
    let body: String
    let createdAt: String
    let assetId: Int64
    let assetName: String?
    let chatFileId: Int64
    let revoked: Bool
    let cardTitle: String?

    enum CodingKeys: String, CodingKey {
        case seq, body, revoked
        case senderId = "sender_id"
        case senderName = "sender_name"
        case clientMsgId = "client_msg_id"
        case createdAt = "created_at"
        case assetId = "asset_id"
        case assetName = "asset_name"
        case chatFileId = "chat_file_id"
        case cardTitle = "card_title"
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        seq = (try? c.decode(Int64.self, forKey: .seq)) ?? 0
        senderId = (try? c.decode(Int64.self, forKey: .senderId)) ?? 0
        senderName = (try? c.decode(String.self, forKey: .senderName)) ?? "成员"
        clientMsgId = (try? c.decode(String.self, forKey: .clientMsgId)) ?? "\(seq)"
        body = (try? c.decode(String.self, forKey: .body)) ?? ""
        createdAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
        assetId = (try? c.decode(Int64.self, forKey: .assetId)) ?? 0
        assetName = try? c.decode(String.self, forKey: .assetName)
        chatFileId = (try? c.decode(Int64.self, forKey: .chatFileId)) ?? 0
        revoked = (try? c.decode(Bool.self, forKey: .revoked)) ?? false
        cardTitle = try? c.decode(String.self, forKey: .cardTitle)
    }

    func toDTO(conversationId: String, currentUserId: Int64?) -> ImMessageDTO {
        let content: String
        if revoked {
            content = "[消息已撤回]"
        } else if !body.isEmpty {
            content = body
        } else if let ct = cardTitle, !ct.isEmpty {
            content = "[业务卡片] \(ct)"
        } else if let an = assetName, !an.isEmpty {
            content = "[文件] \(an)"
        } else if chatFileId > 0 {
            content = "[聊天附件]"
        } else {
            content = ""
        }
        return ImMessageDTO(
            id: "\(conversationId)-\(seq)-\(clientMsgId)",
            seq: seq,
            conversationId: conversationId,
            senderId: senderId,
            senderName: senderName,
            isSelf: currentUserId != nil && senderId == currentUserId,
            text: content,
            attachmentFileName: assetName ?? (chatFileId > 0 ? "附件 #\(chatFileId)" : nil),
            chatFileId: chatFileId,
            assetId: assetId,
            sentAtLabel: TaskMapper.formatShortTime(TaskMapper.parseDate(createdAt)),
            revoked: revoked
        )
    }
}

private struct ImWirePageDTO: Decodable, Sendable {
    let messages: [ImWireMessageDTO]
    let lastSeq: Int64
    let hasMore: Bool

    enum CodingKeys: String, CodingKey {
        case messages
        case lastSeq = "last_seq"
        case hasMore = "has_more"
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        messages = (try? c.decode([ImWireMessageDTO].self, forKey: .messages)) ?? []
        lastSeq = (try? c.decode(Int64.self, forKey: .lastSeq)) ?? 0
        hasMore = (try? c.decode(Bool.self, forKey: .hasMore)) ?? false
    }
}

public actor ImLocalCache {
    public static let shared = ImLocalCache()
    private let rootDir: URL

    public init(rootDir: URL = AppPaths.imCacheDirectory) {
        self.rootDir = rootDir
        try? AppPaths.ensureDirectoryExists(rootDir)
    }

    public func saveMessages(_ messages: [ImMessageDTO], for conversationId: String) {
        try? AppPaths.ensureDirectoryExists(rootDir)
        let file = fileURL(for: conversationId)
        if let data = try? YongboJSON.encoder.encode(messages) {
            try? data.write(to: file, options: .atomic)
        }
    }

    public func loadMessages(for conversationId: String) -> [ImMessageDTO] {
        let file = fileURL(for: conversationId)
        guard let data = try? Data(contentsOf: file),
              let msgs = try? YongboJSON.decoder.decode([ImMessageDTO].self, from: data) else {
            return []
        }
        return msgs
    }

    public func searchMessages(keyword: String) -> [ImMessageDTO] {
        let q = keyword.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty,
              let files = try? FileManager.default.contentsOfDirectory(at: rootDir, includingPropertiesForKeys: nil) else {
            return []
        }
        var hits: [ImMessageDTO] = []
        for file in files where file.pathExtension == "json" {
            if let data = try? Data(contentsOf: file),
               let msgs = try? YongboJSON.decoder.decode([ImMessageDTO].self, from: data) {
                hits.append(contentsOf: msgs.filter {
                    $0.text.localizedCaseInsensitiveContains(q) || $0.senderName.localizedCaseInsensitiveContains(q)
                })
            }
        }
        return hits
    }

    private func fileURL(for conversationId: String) -> URL {
        let safe = conversationId.replacingOccurrences(of: "/", with: "_")
        return rootDir.appendingPathComponent("conv_\(safe).json")
    }
}

public struct ImClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    /// 1:1 对齐 Windows ImClient.List：`/v1/im/conversations` 的 data 直接是会话数组。
    public func listConversations() async throws -> [ImConversationDTO] {
        let resp: ApiDataEnvelope<[ImConversationDTO]> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/im/conversations",
            pathTemplate: "/v1/im/conversations"
        )
        return (resp.data ?? []).sorted { lhs, rhs in
            if lhs.isPinned != rhs.isPinned { return lhs.isPinned && !rhs.isPinned }
            return lhs.lastSeq > rhs.lastSeq
        }
    }

    /// 1:1 对齐 Windows ImClient.History：`/v1/im/conversations/{id}/messages?after_seq=...`
    public func listMessages(conversationId: Int64, afterSeq: Int64 = 0, currentUserId: Int64?) async throws -> [ImMessageDTO] {
        let path = YongboHTTPTransport.buildQuery("/v1/im/conversations/\(conversationId)/messages", parameters: [
            ("after_seq", String(afterSeq))
        ])
        let resp: ApiDataEnvelope<ImWirePageDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/im/conversations/{id}/messages"
        )
        let convKey = String(conversationId)
        return (resp.data?.messages ?? []).map { $0.toDTO(conversationId: convKey, currentUserId: currentUserId) }
    }

    /// 1:1 对齐 Windows ImClient.Send：`POST /v1/im/conversations/{id}/messages`
    public func sendMessage(conversationId: Int64, body: String, currentUserId: Int64?) async throws -> ImMessageDTO? {
        struct SendBody: Encodable, Sendable {
            let client_msg_id: String
            let body: String
            let reply_to_seq: Int64
        }
        let resp: ApiDataEnvelope<ImWireMessageDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/im/conversations/\(conversationId)/messages",
            pathTemplate: "/v1/im/conversations/{id}/messages",
            body: SendBody(client_msg_id: UUID().uuidString, body: body, reply_to_seq: 0)
        )
        return resp.data?.toDTO(conversationId: String(conversationId), currentUserId: currentUserId)
    }

    public func searchPeople(query: String) async throws -> [ImPersonDTO] {
        let path = YongboHTTPTransport.buildQuery("/v1/im/people", parameters: [("q", query)])
        let resp: ApiDataEnvelope<[ImPersonDTO]> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/v1/im/people"
        )
        return resp.data ?? []
    }

    public func openDirect(peerId: Int64) async throws -> ImConversationDTO? {
        struct Body: Encodable, Sendable { let peer_id: Int64 }
        let resp: ApiDataEnvelope<ImConversationDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/im/direct",
            pathTemplate: "/v1/im/direct",
            body: Body(peer_id: peerId)
        )
        return resp.data
    }

    public func downloadChatFile(conversationId: Int64, seq: Int64) async throws -> HTTPBinaryResponse {
        try await transport.sendBytes(
            method: "GET",
            pathAndQuery: "/v1/im/conversations/\(conversationId)/messages/\(seq)/file",
            pathTemplate: "/v1/im/conversations/{id}/messages/{seq}/file",
            timeout: 120
        )
    }
}
