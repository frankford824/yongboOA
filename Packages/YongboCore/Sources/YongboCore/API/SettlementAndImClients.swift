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

// MARK: - Settlement DTOs & Client

public struct SettlementBatchDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var batchNo: String
    public var period: String
    public var state: String // draft | generated | confirmed | paid | void
    public var payeeCount: Int
    public var grossAmount: SafeDecimal
    public var supplementAmount: SafeDecimal
    public var deductionAmount: SafeDecimal
    public var createdAt: String

    public var pieceworkGross: Decimal {
        PieceworkMoneyMath.pieceworkGross(grossAmount: grossAmount.value, supplementAmount: supplementAmount.value)
    }

    public var netPayable: Decimal {
        pieceworkGross - PieceworkMoneyMath.roundToCent(deductionAmount.value)
    }

    public var displayState: String {
        switch state.lowercased() {
        case "draft": "草稿"
        case "generated": "已生成"
        case "confirmed": "已确认"
        case "paid": "已发放"
        case "void": "已作废"
        default: state
        }
    }

    enum CodingKeys: String, CodingKey {
        case id, period, state
        case batchNo = "batch_no"
        case payeeCount = "payee_count"
        case grossAmount = "gross_amount"
        case supplementAmount = "supplement_amount"
        case deductionAmount = "deduction_amount"
        case createdAt = "created_at"
    }

    public init(
        id: Int64,
        batchNo: String,
        period: String,
        state: String,
        payeeCount: Int,
        grossAmount: SafeDecimal,
        supplementAmount: SafeDecimal,
        deductionAmount: SafeDecimal = SafeDecimal(0),
        createdAt: String = ""
    ) {
        self.id = id
        self.batchNo = batchNo
        self.period = period
        self.state = state
        self.payeeCount = payeeCount
        self.grossAmount = grossAmount
        self.supplementAmount = supplementAmount
        self.deductionAmount = deductionAmount
        self.createdAt = createdAt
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
}

public struct SettlementClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listBatches(page: Int = 1, pageSize: Int = 30) async throws -> [SettlementBatchDTO] {
        let path = YongboHTTPTransport.buildQuery("/v1/asset-workbench/settlement/batches", parameters: [
            ("page", String(page)), ("page_size", String(pageSize))
        ])
        let resp: ApiPagedEnvelope<SettlementBatchDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/v1/asset-workbench/settlement/batches"
        )
        return resp.data
    }

    public func recalculate(payeeUserIds: [Int64], period: String) async throws {
        struct RecalcBody: Encodable, Sendable {
            let payee_user_ids: [Int64]
            let period: String
        }
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/settlement/recalculate",
            pathTemplate: "/v1/asset-workbench/settlement/recalculate",
            body: RecalcBody(payee_user_ids: payeeUserIds, period: period)
        )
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
}

// MARK: - Enterprise IM DTOs, Client & Local Cache

public struct ImConversationDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var title: String
    public var isGroup: Bool
    public var memberCount: Int
    public var unreadCount: Int
    public var isPinned: Bool
    public var lastMessagePreview: String
    public var lastMessageTime: String

    public init(
        id: String,
        title: String,
        isGroup: Bool = false,
        memberCount: Int = 2,
        unreadCount: Int = 0,
        isPinned: Bool = false,
        lastMessagePreview: String = "",
        lastMessageTime: String = ""
    ) {
        self.id = id
        self.title = title
        self.isGroup = isGroup
        self.memberCount = memberCount
        self.unreadCount = unreadCount
        self.isPinned = isPinned
        self.lastMessagePreview = lastMessagePreview
        self.lastMessageTime = lastMessageTime
    }
}

public struct ImMessageDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var conversationId: String
    public var senderName: String
    public var isSelf: Bool
    public var text: String
    public var attachmentFileName: String?
    public var sentAtLabel: String

    public init(
        id: String = UUID().uuidString,
        conversationId: String,
        senderName: String,
        isSelf: Bool,
        text: String,
        attachmentFileName: String? = nil,
        sentAtLabel: String = "刚刚"
    ) {
        self.id = id
        self.conversationId = conversationId
        self.senderName = senderName
        self.isSelf = isSelf
        self.text = text
        self.attachmentFileName = attachmentFileName
        self.sentAtLabel = sentAtLabel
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

    public func listConversations() async throws -> [ImConversationDTO] {
        struct Page: Decodable, Sendable { let items: [ImConversationDTO]? }
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/im/conversations",
            pathTemplate: "/v1/im/conversations"
        )
        return resp.data?.items ?? []
    }
}
