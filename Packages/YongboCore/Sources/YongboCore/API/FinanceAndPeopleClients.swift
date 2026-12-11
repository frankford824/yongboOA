import Foundation

// MARK: - Finance Approval DTOs (1:1 aligned with /oa-api/finance/* in origin/windows @ 6023fe7)

public struct OaFinanceTemplateDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var name: String
    public var type: String?
    public var version: Int
    public var status: String?
    public var published: Bool?
    public var channels: [String]?
    public var defaultL1Category: String?
    public var defaultL2Category: String?

    enum CodingKeys: String, CodingKey {
        case id, name, type, version, status, published, channels
        case defaultL1Category = "default_l1_category"
        case defaultL2Category = "default_l2_category"
    }

    public var isPublished: Bool {
        if published == true { return true }
        if status?.caseInsensitiveCompare("published") == .orderedSame { return true }
        return published == nil && (status ?? "").isEmpty && version > 0
    }

    public init(id: String = "", name: String = "", type: String? = nil, version: Int = 1, status: String? = nil, published: Bool? = nil, channels: [String]? = nil, defaultL1Category: String? = nil, defaultL2Category: String? = nil) {
        self.id = id
        self.name = name
        self.type = type
        self.version = version
        self.status = status
        self.published = published
        self.channels = channels
        self.defaultL1Category = defaultL1Category
        self.defaultL2Category = defaultL2Category
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(String.self, forKey: .id)) ?? ""
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        type = try? c.decode(String.self, forKey: .type)
        version = (try? c.decode(Int.self, forKey: .version)) ?? 1
        status = try? c.decode(String.self, forKey: .status)
        published = try? c.decode(Bool.self, forKey: .published)
        channels = try? c.decode([String].self, forKey: .channels)
        defaultL1Category = try? c.decode(String.self, forKey: .defaultL1Category)
        defaultL2Category = try? c.decode(String.self, forKey: .defaultL2Category)
    }
}

public struct OaFinanceTemplatesResponseDTO: Equatable, Sendable, Codable {
    public var level: String
    public var items: [OaFinanceTemplateDTO]

    public init(level: String = "", items: [OaFinanceTemplateDTO] = []) {
        self.level = level
        self.items = items
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        level = (try? c.decode(String.self, forKey: .level)) ?? ""
        items = (try? c.decode([OaFinanceTemplateDTO].self, forKey: .items)) ?? []
    }
}

public struct OaFinanceExpenseItemDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String { "\(category)-\(occurredOn)-\(amountCents)-\(description)" }
    public var category: String
    public var l1Category: String?
    public var l2Category: String?
    public var occurredOn: String
    public var amountCents: Int64
    public var taxCents: Int64
    public var invoiceNo: String
    public var description: String

    enum CodingKeys: String, CodingKey {
        case category, description
        case l1Category = "l1_category"
        case l2Category = "l2_category"
        case occurredOn = "occurred_on"
        case amountCents = "amount_cents"
        case taxCents = "tax_cents"
        case invoiceNo = "invoice_no"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        category = (try? c.decode(String.self, forKey: .category)) ?? ""
        l1Category = try? c.decode(String.self, forKey: .l1Category)
        l2Category = try? c.decode(String.self, forKey: .l2Category)
        occurredOn = (try? c.decode(String.self, forKey: .occurredOn)) ?? ""
        amountCents = (try? c.decode(Int64.self, forKey: .amountCents)) ?? 0
        taxCents = (try? c.decode(Int64.self, forKey: .taxCents)) ?? 0
        invoiceNo = (try? c.decode(String.self, forKey: .invoiceNo)) ?? ""
        description = (try? c.decode(String.self, forKey: .description)) ?? ""
    }
}

public struct OaFinanceApproverDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var name: String
    public var department: String?

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        department = try? c.decode(String.self, forKey: .department)
    }
}

public struct OaFinanceApprovalStepDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String { "\(index)-\(name ?? "")" }
    public var index: Int
    public var name: String?
    public var mode: String?
    public var status: String?
    public var approverIds: [Int64]?
    public var approvers: [OaFinanceApproverDTO]?
    public var approvedIds: [Int64]?
    public var pendingIds: [Int64]?

    enum CodingKeys: String, CodingKey {
        case index, name, mode, status, approvers
        case approverIds = "approver_ids"
        case approvedIds = "approved_ids"
        case pendingIds = "pending_ids"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        index = (try? c.decode(Int.self, forKey: .index)) ?? 0
        name = try? c.decode(String.self, forKey: .name)
        mode = try? c.decode(String.self, forKey: .mode)
        status = try? c.decode(String.self, forKey: .status)
        approverIds = try? c.decode([Int64].self, forKey: .approverIds)
        approvers = try? c.decode([OaFinanceApproverDTO].self, forKey: .approvers)
        approvedIds = try? c.decode([Int64].self, forKey: .approvedIds)
        pendingIds = try? c.decode([Int64].self, forKey: .pendingIds)
    }
}

public struct OaFinanceHistoryEntryDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String { "\(action)-\(effectiveTime)-\(operatorName ?? "")-\(comment ?? "")" }
    public var action: String
    public var nodeName: String?
    public var operatorName: String?
    public var operatorDepartment: String?
    public var comment: String?
    public var reason: String?
    public var approvedAmountCents: Int64?
    public var adjustmentReason: String?
    public var createdAt: String?
    public var at: String?

    public var effectiveTime: String {
        if let createdAt, !createdAt.isEmpty { return createdAt }
        return at ?? ""
    }

    public var displayAction: String {
        switch action.lowercased() {
        case "submit", "submitted": "提交申请"
        case "resubmit", "resubmitted": "重新提交"
        case "approve", "approved": "审批同意"
        case "return", "returned": "退回修改"
        case "reject", "rejected": "审批拒绝"
        case "pay", "paid", "payment": "登记付款"
        case "withdraw", "withdrawn": "撤回单据"
        case "void", "voided": "作废单据"
        default: action
        }
    }

    enum CodingKeys: String, CodingKey {
        case action, comment, reason, at
        case nodeName = "node_name"
        case operatorName = "operator_name"
        case operatorDepartment = "operator_department"
        case approvedAmountCents = "approved_amount_cents"
        case adjustmentReason = "adjustment_reason"
        case createdAt = "created_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        action = (try? c.decode(String.self, forKey: .action)) ?? ""
        nodeName = try? c.decode(String.self, forKey: .nodeName)
        operatorName = try? c.decode(String.self, forKey: .operatorName)
        operatorDepartment = try? c.decode(String.self, forKey: .operatorDepartment)
        comment = try? c.decode(String.self, forKey: .comment)
        reason = try? c.decode(String.self, forKey: .reason)
        approvedAmountCents = try? c.decode(Int64.self, forKey: .approvedAmountCents)
        adjustmentReason = try? c.decode(String.self, forKey: .adjustmentReason)
        createdAt = try? c.decode(String.self, forKey: .createdAt)
        at = try? c.decode(String.self, forKey: .at)
    }
}

public struct OaFinancePaymentInfoDTO: Equatable, Sendable, Codable {
    public var paidAt: String?
    public var payerName: String?
    public var reference: String?
    public var note: String?
    public var amountCents: Int64?

    enum CodingKeys: String, CodingKey {
        case reference, note
        case paidAt = "paid_at"
        case payerName = "payer_name"
        case amountCents = "amount_cents"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        paidAt = try? c.decode(String.self, forKey: .paidAt)
        payerName = try? c.decode(String.self, forKey: .payerName)
        reference = try? c.decode(String.self, forKey: .reference)
        note = try? c.decode(String.self, forKey: .note)
        amountCents = try? c.decode(Int64.self, forKey: .amountCents)
    }
}

public struct OaFinanceDocumentCountsDTO: Equatable, Sendable, Codable {
    public var todo: Int64
    public var mine: Int64
    public var cc: Int64
    public var done: Int64
    public var all: Int64

    public init(todo: Int64 = 0, mine: Int64 = 0, cc: Int64 = 0, done: Int64 = 0, all: Int64 = 0) {
        self.todo = todo
        self.mine = mine
        self.cc = cc
        self.done = done
        self.all = all
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        todo = (try? c.decode(Int64.self, forKey: .todo)) ?? 0
        mine = (try? c.decode(Int64.self, forKey: .mine)) ?? 0
        cc = (try? c.decode(Int64.self, forKey: .cc)) ?? 0
        done = (try? c.decode(Int64.self, forKey: .done)) ?? 0
        all = (try? c.decode(Int64.self, forKey: .all)) ?? 0
    }
}

public struct OaFinanceDocumentDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var kind: String
    public var templateId: String?
    public var template: OaFinanceTemplateDTO?
    public var templateName: String?
    public var title: String
    public var reason: String?
    public var purposeSummary: String?
    public var applicantId: Int64?
    public var applicantName: String
    public var department: String
    public var teamName: String?
    public var channel: String?
    public var amountCents: Int64
    public var approvedAmountCents: Int64?
    public var requestedCentsText: String?
    public var state: String
    public var current: Int
    public var version: Int
    public var categoryName: String
    public var l1Category: String?
    public var l2Category: String?
    public var payeeName: String
    public var payeeAccount: String
    public var bankName: String
    public var note: String
    public var createdAt: String
    public var approvedAt: String?
    public var files: [String]
    public var items: [OaFinanceExpenseItemDTO]
    public var extra: [String: JSONValue]?
    public var routeNodes: [String]
    public var approvalSteps: [OaFinanceApprovalStepDTO]
    public var history: [OaFinanceHistoryEntryDTO]
    public var payment: OaFinancePaymentInfoDTO?
    public var pendingApproverIds: [Int64]

    enum CodingKeys: String, CodingKey {
        case id, kind, template, title, reason, channel, state, current, version, note
        case department, holder, account, bank, files, items, extra, history, payment
        case templateId = "template_id"
        case templateName = "template_name"
        case purposeSummary = "purpose_summary"
        case applicantId = "applicant_id"
        case applicantName = "applicant_name"
        case departmentName = "department_name"
        case teamName = "team_name"
        case amountCents = "amount_cents"
        case approvedAmountCents = "approved_amount_cents"
        case requestedCentsText = "requested_cents"
        case categoryName = "category_name"
        case l1Category = "l1_category"
        case l2Category = "l2_category"
        case payeeName = "payee_name"
        case payeeAccount = "payee_account"
        case bankName = "bank_name"
        case createdAt = "created_at"
        case submittedAt = "submitted_at"
        case approvedAt = "approved_at"
        case routeNodes = "route_nodes"
        case approvalSteps = "approval_steps"
        case pendingApproverIds = "pending_approver_ids"
    }

    public init(
        id: String = "",
        kind: String = "finance",
        templateId: String? = nil,
        template: OaFinanceTemplateDTO? = nil,
        templateName: String? = nil,
        title: String = "",
        reason: String? = nil,
        purposeSummary: String? = nil,
        applicantId: Int64? = nil,
        applicantName: String = "",
        department: String = "",
        teamName: String? = nil,
        channel: String? = nil,
        amountCents: Int64 = 0,
        approvedAmountCents: Int64? = nil,
        requestedCentsText: String? = nil,
        state: String = "pending",
        current: Int = 0,
        version: Int = 1,
        categoryName: String = "",
        l1Category: String? = nil,
        l2Category: String? = nil,
        payeeName: String = "",
        payeeAccount: String = "",
        bankName: String = "",
        note: String = "",
        createdAt: String = "",
        approvedAt: String? = nil,
        files: [String] = [],
        items: [OaFinanceExpenseItemDTO] = [],
        extra: [String: JSONValue]? = nil,
        routeNodes: [String] = [],
        approvalSteps: [OaFinanceApprovalStepDTO] = [],
        history: [OaFinanceHistoryEntryDTO] = [],
        payment: OaFinancePaymentInfoDTO? = nil,
        pendingApproverIds: [Int64] = []
    ) {
        self.id = id
        self.kind = kind
        self.templateId = templateId
        self.template = template
        self.templateName = templateName
        self.title = title
        self.reason = reason
        self.purposeSummary = purposeSummary
        self.applicantId = applicantId
        self.applicantName = applicantName
        self.department = department
        self.teamName = teamName
        self.channel = channel
        self.amountCents = amountCents
        self.approvedAmountCents = approvedAmountCents
        self.requestedCentsText = requestedCentsText
        self.state = state
        self.current = current
        self.version = version
        self.categoryName = categoryName
        self.l1Category = l1Category
        self.l2Category = l2Category
        self.payeeName = payeeName
        self.payeeAccount = payeeAccount
        self.bankName = bankName
        self.note = note
        self.createdAt = createdAt
        self.approvedAt = approvedAt
        self.files = files
        self.items = items
        self.extra = extra
        self.routeNodes = routeNodes
        self.approvalSteps = approvalSteps
        self.history = history
        self.payment = payment
        self.pendingApproverIds = pendingApproverIds
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(String.self, forKey: .id)) ?? ""
        kind = (try? c.decode(String.self, forKey: .kind)) ?? "finance"
        templateId = try? c.decode(String.self, forKey: .templateId)
        template = try? c.decode(OaFinanceTemplateDTO.self, forKey: .template)
        templateName = (try? c.decode(String.self, forKey: .templateName)) ?? template?.name
        reason = try? c.decode(String.self, forKey: .reason)
        purposeSummary = try? c.decode(String.self, forKey: .purposeSummary)

        let rawTitle = (try? c.decode(String.self, forKey: .title)) ?? ""
        if let r = reason, !r.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            title = r
        } else if let ps = purposeSummary, !ps.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            title = ps
        } else if !rawTitle.isEmpty {
            title = rawTitle
        } else if let tn = templateName, !tn.isEmpty {
            title = tn
        } else {
            title = id
        }

        applicantId = try? c.decode(Int64.self, forKey: .applicantId)
        applicantName = (try? c.decode(String.self, forKey: .applicantName)) ?? ""
        let dept1 = (try? c.decode(String.self, forKey: .departmentName)) ?? ""
        let dept2 = (try? c.decode(String.self, forKey: .department)) ?? ""
        department = !dept1.isEmpty ? dept1 : dept2
        teamName = try? c.decode(String.self, forKey: .teamName)
        channel = try? c.decode(String.self, forKey: .channel)

        let rawAmt = (try? c.decode(Int64.self, forKey: .amountCents)) ?? 0
        let reqRaw = try? c.decode(JSONValue.self, forKey: .requestedCentsText)
        requestedCentsText = reqRaw?.stringValue
        amountCents = rawAmt > 0 ? rawAmt : ApiValueHelpers.parseInt64(requestedCentsText)
        approvedAmountCents = try? c.decode(Int64.self, forKey: .approvedAmountCents)

        state = (try? c.decode(String.self, forKey: .state)) ?? "pending"
        current = (try? c.decode(Int.self, forKey: .current)) ?? 0
        version = (try? c.decode(Int.self, forKey: .version)) ?? 1

        l1Category = try? c.decode(String.self, forKey: .l1Category)
        l2Category = try? c.decode(String.self, forKey: .l2Category)
        let rawCat = (try? c.decode(String.self, forKey: .categoryName)) ?? ""
        if let l1 = l1Category, !l1.isEmpty, let l2 = l2Category, !l2.isEmpty {
            categoryName = "\(l1) · \(l2)"
        } else if let l2 = l2Category, !l2.isEmpty {
            categoryName = l2
        } else if let l1 = l1Category, !l1.isEmpty {
            categoryName = l1
        } else if !rawCat.isEmpty {
            categoryName = rawCat
        } else {
            categoryName = templateName ?? ""
        }

        let holderVal = (try? c.decode(String.self, forKey: .holder)) ?? ""
        let legacyPayee = (try? c.decode(String.self, forKey: .payeeName)) ?? ""
        payeeName = !holderVal.isEmpty ? holderVal : legacyPayee

        let acctVal = (try? c.decode(String.self, forKey: .account)) ?? ""
        let legacyAcct = (try? c.decode(String.self, forKey: .payeeAccount)) ?? ""
        payeeAccount = !acctVal.isEmpty ? acctVal : legacyAcct

        let bankVal = (try? c.decode(String.self, forKey: .bank)) ?? ""
        let legacyBank = (try? c.decode(String.self, forKey: .bankName)) ?? ""
        bankName = !bankVal.isEmpty ? bankVal : legacyBank

        let rawNote = (try? c.decode(String.self, forKey: .note)) ?? ""
        note = !rawNote.isEmpty ? rawNote : (reason ?? purposeSummary ?? "")

        let subAt = (try? c.decode(String.self, forKey: .submittedAt)) ?? ""
        let creAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
        createdAt = !subAt.isEmpty ? subAt : creAt
        approvedAt = try? c.decode(String.self, forKey: .approvedAt)

        files = (try? c.decode([String].self, forKey: .files)) ?? []
        items = (try? c.decode([OaFinanceExpenseItemDTO].self, forKey: .items)) ?? []
        extra = try? c.decode([String: JSONValue].self, forKey: .extra)
        routeNodes = (try? c.decode([String].self, forKey: .routeNodes)) ?? []
        approvalSteps = (try? c.decode([OaFinanceApprovalStepDTO].self, forKey: .approvalSteps)) ?? []
        history = (try? c.decode([OaFinanceHistoryEntryDTO].self, forKey: .history)) ?? []
        payment = try? c.decode(OaFinancePaymentInfoDTO.self, forKey: .payment)
        pendingApproverIds = (try? c.decode([Int64].self, forKey: .pendingApproverIds)) ?? []
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(kind, forKey: .kind)
        try c.encode(title, forKey: .title)
        try c.encodeIfPresent(reason, forKey: .reason)
        try c.encode(applicantName, forKey: .applicantName)
        try c.encode(department, forKey: .departmentName)
        try c.encode(amountCents, forKey: .amountCents)
        try c.encode(state, forKey: .state)
        try c.encode(current, forKey: .current)
        try c.encode(version, forKey: .version)
        try c.encode(payeeName, forKey: .holder)
        try c.encode(payeeAccount, forKey: .account)
        try c.encode(bankName, forKey: .bank)
        try c.encode(createdAt, forKey: .submittedAt)
    }

    public var effectiveAmountCents: Int64 {
        amountCents > 0 ? amountCents : ApiValueHelpers.parseInt64(requestedCentsText)
    }

    public var displayTitle: String {
        if let r = reason, !r.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return r }
        if let ps = purposeSummary, !ps.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return ps }
        if !title.isEmpty { return title }
        if let tn = template?.name, !tn.isEmpty { return tn }
        if let tn = templateName, !tn.isEmpty { return tn }
        return id
    }

    public var displayDepartment: String {
        [department, teamName ?? ""].filter { !$0.isEmpty }.joined(separator: " / ")
    }

    public var displayChannel: String {
        switch (channel ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "bank": "对公银行转账"
        case "person": "对私银行卡"
        case "wallet": "对私收款平台"
        case "": "—"
        default: channel ?? "—"
        }
    }

    public var displaySubmittedAt: String {
        guard !createdAt.isEmpty else { return "—" }
        if let dt = TaskMapper.parseDate(createdAt) {
            return DateFormatting.yyyyMMddHHmm(dt, timeZone: .current)
        }
        return createdAt.count > 16 ? String(createdAt.prefix(16)) : createdAt
    }

    /// 1:1 对齐 Windows WorkspaceStore.MapFinanceState
    public var displayState: String {
        Self.mapFinanceState(state)
    }

    public static func mapFinanceState(_ raw: String) -> String {
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "pending", "in_review", "submitted", "todo", "waiting", "待审批": "待审批"
        case "approved", "pending_payment", "waiting_payment", "待付款": "待付款"
        case "paid", "completed", "已付款": "已付款"
        case "returned", "已退回": "已退回"
        case "rejected", "已拒绝", "已驳回": "已拒绝"
        case "cancelled", "withdrawn", "已撤回": "已撤回"
        case "voided", "void", "已作废": "已作废"
        default: raw.isEmpty ? "待审批" : raw
        }
    }
}

public struct OaFinanceDocumentsPageDTO: Equatable, Sendable, Codable {
    public var items: [OaFinanceDocumentDTO]
    public var total: Int64
    public var count: Int64
    public var page: Int
    public var size: Int

    public init(items: [OaFinanceDocumentDTO] = [], total: Int64 = 0, count: Int64 = 0, page: Int = 1, size: Int = 30) {
        self.items = items
        self.total = total
        self.count = count
        self.page = page
        self.size = size
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        items = (try? c.decode([OaFinanceDocumentDTO].self, forKey: .items)) ?? []
        let t = (try? c.decode(Int64.self, forKey: .total)) ?? 0
        let cnt = (try? c.decode(Int64.self, forKey: .count)) ?? 0
        total = t > 0 ? t : (cnt > 0 ? cnt : Int64(items.count))
        count = cnt > 0 ? cnt : total
        page = (try? c.decode(Int.self, forKey: .page)) ?? 1
        size = (try? c.decode(Int.self, forKey: .size)) ?? items.count
    }
}

public struct ParsedApprovalText: Equatable, Sendable {
    public var amountYuan: Decimal?
    public var payeeName: String?
    public var payeeAccount: String?
    public var bankName: String?
    public var suggestedTitle: String?

    public init(amountYuan: Decimal? = nil, payeeName: String? = nil, payeeAccount: String? = nil, bankName: String? = nil, suggestedTitle: String? = nil) {
        self.amountYuan = amountYuan
        self.payeeName = payeeName
        self.payeeAccount = payeeAccount
        self.bankName = bankName
        self.suggestedTitle = suggestedTitle
    }
}

/// 审批与票据文本智能解析器（配合 Apple Vision OCR 与粘贴板一键填单）。
public enum ApprovalTextParser {
    public static func parse(_ rawText: String) -> ParsedApprovalText {
        let text = rawText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return ParsedApprovalText() }

        var result = ParsedApprovalText()

        let amountPatterns = [
            #"(?:金额|合计|实付|总计|费用|报销)[:：\s]*[¥￥]?\s*([0-9,]+(?:\.[0-9]{1,2})?)"#,
            #"[¥￥]\s*([0-9,]+(?:\.[0-9]{1,2})?)"#,
            #"([0-9,]+(?:\.[0-9]{1,2})?)\s*元"#
        ]
        for pattern in amountPatterns {
            if let match = firstCapture(in: text, pattern: pattern),
               let dec = ApiValueHelpers.parseDecimal(match), dec > 0 {
                result.amountYuan = dec
                break
            }
        }

        let payeePattern = #"(?:收款人|户名|开户名|收款方|姓名)[:：\s]*([^\n\r,，;；\s]{2,24})"#
        if let payee = firstCapture(in: text, pattern: payeePattern) {
            result.payeeName = payee
        }

        let accountPatterns = [
            #"(?:账号|卡号|银行卡|支付宝|收款账号)[:：\s]*([0-9A-Za-z@._-]{6,32})"#,
            #"\b([0-9]{16,22})\b"#
        ]
        for pattern in accountPatterns {
            if let acc = firstCapture(in: text, pattern: pattern) {
                result.payeeAccount = acc.replacingOccurrences(of: " ", with: "")
                break
            }
        }

        let bankPattern = #"(?:开户行|开户银行|银行)[:：\s]*([^\n\r,，;；]{2,30})"#
        if let bank = firstCapture(in: text, pattern: bankPattern) {
            result.bankName = bank.trimmingCharacters(in: .whitespacesAndNewlines)
        }

        let titlePattern = #"(?:事由|用途|摘要|备注|项目)[:：\s]*([^\n\r]{2,40})"#
        if let title = firstCapture(in: text, pattern: titlePattern) {
            result.suggestedTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
        } else if let firstLine = text.components(separatedBy: .newlines).first?.trimmingCharacters(in: .whitespacesAndNewlines),
                  firstLine.count >= 2 && firstLine.count <= 32 {
            result.suggestedTitle = firstLine
        }

        return result
    }

    private static func firstCapture(in text: String, pattern: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: []) else { return nil }
        let nsRange = NSRange(text.startIndex..<text.endIndex, in: text)
        guard let match = regex.firstMatch(in: text, options: [], range: nsRange),
              match.numberOfRanges >= 2,
              let range = Range(match.range(at: 1), in: text) else {
            return nil
        }
        return String(text[range])
    }
}

public struct FinanceClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    /// 严格对齐 Windows FinanceClient.ListDocumentsAsync：使用 `queue`（todo/mine/cc/done/all）+ `page` + `size` + `q`。
    public func listDocuments(
        queue: String = "todo",
        page: Int = 1,
        size: Int = 40,
        q: String? = nil,
        state: String? = nil,
        type: String? = nil
    ) async throws -> OaFinanceDocumentsPageDTO {
        let path = YongboHTTPTransport.buildQuery("/oa-api/finance/documents", parameters: [
            ("queue", queue),
            ("page", String(page)),
            ("size", String(size)),
            ("q", q),
            ("state", state),
            ("type", type)
        ])
        let resp: ApiDataEnvelope<OaFinanceDocumentsPageDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/finance/documents"
        )
        return resp.data ?? OaFinanceDocumentsPageDTO()
    }

    public func getDocument(id: String, reveal: Bool = false) async throws -> OaFinanceDocumentDTO? {
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let path = YongboHTTPTransport.buildQuery("/oa-api/finance/documents/\(escaped)", parameters: [
            ("reveal", reveal ? "1" : nil)
        ])
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/finance/documents/{id}"
        )
        return resp.data
    }

    public func getDocumentCounts() async throws -> OaFinanceDocumentCountsDTO {
        let resp: ApiDataEnvelope<OaFinanceDocumentCountsDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/oa-api/finance/documents/counts",
            pathTemplate: "/oa-api/finance/documents/counts"
        )
        return resp.data ?? OaFinanceDocumentCountsDTO()
    }

    public func listTemplates(includeDrafts: Bool = false) async throws -> OaFinanceTemplatesResponseDTO? {
        let path = includeDrafts ? "/oa-api/finance/templates?draft=1" : "/oa-api/finance/templates"
        let resp: ApiDataEnvelope<OaFinanceTemplatesResponseDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/finance/templates"
        )
        return resp.data
    }

    public func submitDocument(
        templateId: String?,
        reason: String,
        amountCents: Int64,
        channel: String = "person",
        holder: String,
        account: String,
        bank: String,
        l1Category: String? = nil,
        l2Category: String? = nil
    ) async throws -> OaFinanceDocumentDTO? {
        struct SubmitBody: Encodable, Sendable {
            let template_id: String?
            let reason: String
            let amount_cents: Int64
            let channel: String
            let holder: String
            let account: String
            let bank: String
            let l1_category: String?
            let l2_category: String?
        }
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents",
            pathTemplate: "/oa-api/finance/documents",
            body: SubmitBody(
                template_id: templateId,
                reason: reason,
                amount_cents: amountCents,
                channel: channel,
                holder: holder,
                account: account,
                bank: bank,
                l1_category: l1Category,
                l2_category: l2Category
            )
        )
        return resp.data
    }

    /// 严格对齐 Windows OaFinanceDecisionRequestDto：{ decision, comment, current, version }
    public func decideDocument(
        id: String,
        decision: String,
        comment: String?,
        current: Int,
        version: Int
    ) async throws -> OaFinanceDocumentDTO? {
        struct DecisionBody: Encodable, Sendable {
            let decision: String
            let comment: String?
            let current: Int
            let version: Int
        }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents/\(escaped)/decision",
            pathTemplate: "/oa-api/finance/documents/{id}/decision",
            body: DecisionBody(
                decision: decision,
                comment: comment?.isEmpty == true ? nil : comment,
                current: current,
                version: version
            )
        )
        return resp.data
    }

    public func recordPayment(id: String, note: String, version: Int = 1) async throws -> OaFinanceDocumentDTO? {
        struct PayBody: Encodable, Sendable {
            let note: String
            let version: Int
        }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents/\(escaped)/payment",
            pathTemplate: "/oa-api/finance/documents/{id}/payment",
            body: PayBody(note: note, version: version)
        )
        return resp.data
    }

    public func withdrawDocument(id: String, version: Int) async throws -> OaFinanceDocumentDTO? {
        struct WithdrawBody: Encodable, Sendable { let version: Int }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents/\(escaped)/withdraw",
            pathTemplate: "/oa-api/finance/documents/{id}/withdraw",
            body: WithdrawBody(version: version)
        )
        return resp.data
    }
}

// MARK: - People & Onboarding DTOs & Client (1:1 aligned with /oa-api/people)

public struct OaPersonTermDTO: Equatable, Sendable, Codable {
    public var shopId: String
    public var from: String?
    public var to: String?
    public var pendingHandover: Bool

    enum CodingKeys: String, CodingKey {
        case shopId = "shop_id"
        case from, to
        case pendingHandover = "pending_handover"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        shopId = (try? c.decode(JSONValue.self, forKey: .shopId))?.stringValue ?? ""
        from = try? c.decode(String.self, forKey: .from)
        to = try? c.decode(String.self, forKey: .to)
        pendingHandover = (try? c.decode(Bool.self, forKey: .pendingHandover)) ?? false
    }
}

public struct OaPersonRecordDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var username: String
    public var displayName: String
    public var employeeNo: String
    public var department: String
    public var team: String
    public var jobTitle: String
    public var mobile: String
    public var employmentType: String // internal | outsource
    public var grade: String
    public var status: String
    public var shopNames: [String]
    public var managerName: String?
    public var joined: String?

    enum CodingKeys: String, CodingKey {
        case id, username, name, department, team, mobile, grade, status, joined, terms
        case displayName = "display_name"
        case employeeNo = "employee_no"
        case jobTitle = "job_title"
        case jobLevel = "job_level"
        case hrStatus = "hr_status"
        case employmentType = "employment_type"
        case shopNames = "shop_names"
        case managerName = "manager_name"
    }

    public init(
        id: Int64 = 0,
        username: String = "",
        displayName: String = "",
        employeeNo: String = "",
        department: String = "",
        team: String = "",
        jobTitle: String = "",
        mobile: String = "",
        employmentType: String = "internal",
        grade: String = "",
        status: String = "在职",
        shopNames: [String] = [],
        managerName: String? = nil,
        joined: String? = nil
    ) {
        self.id = id
        self.username = username
        self.displayName = displayName
        self.employeeNo = employeeNo
        self.department = department
        self.team = team
        self.jobTitle = jobTitle
        self.mobile = mobile
        self.employmentType = employmentType
        self.grade = grade
        self.status = status
        self.shopNames = shopNames
        self.managerName = managerName
        self.joined = joined
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        username = (try? c.decode(String.self, forKey: .username)) ?? ""
        let rawName = (try? c.decode(String.self, forKey: .name)) ?? ""
        let rawDisplay = (try? c.decode(String.self, forKey: .displayName)) ?? ""
        displayName = !rawName.isEmpty ? rawName : (!rawDisplay.isEmpty ? rawDisplay : username)
        employeeNo = (try? c.decode(JSONValue.self, forKey: .employeeNo))?.stringValue ?? ""
        department = (try? c.decode(String.self, forKey: .department)) ?? ""
        team = (try? c.decode(String.self, forKey: .team)) ?? ""
        jobTitle = (try? c.decode(String.self, forKey: .jobTitle)) ?? ""
        mobile = (try? c.decode(String.self, forKey: .mobile)) ?? ""
        employmentType = (try? c.decode(String.self, forKey: .employmentType)) ?? "internal"
        let jl = (try? c.decode(String.self, forKey: .jobLevel)) ?? ""
        let gr = (try? c.decode(String.self, forKey: .grade)) ?? ""
        grade = !jl.isEmpty ? jl : gr
        let hr = (try? c.decode(String.self, forKey: .hrStatus)) ?? ""
        let st = (try? c.decode(String.self, forKey: .status)) ?? ""
        let rawStatus = !hr.isEmpty ? hr : st
        status = Self.mapHrStatus(rawStatus)

        let directShops = (try? c.decode([String].self, forKey: .shopNames)) ?? []
        if !directShops.isEmpty {
            shopNames = directShops
        } else {
            let terms = (try? c.decode([OaPersonTermDTO].self, forKey: .terms)) ?? []
            shopNames = terms.map(\.shopId).filter { !$0.isEmpty }
        }
        managerName = try? c.decode(String.self, forKey: .managerName)
        joined = try? c.decode(String.self, forKey: .joined)
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(username, forKey: .username)
        try c.encode(displayName, forKey: .name)
        try c.encode(employeeNo, forKey: .employeeNo)
        try c.encode(department, forKey: .department)
        try c.encode(team, forKey: .team)
        try c.encode(jobTitle, forKey: .jobTitle)
        try c.encode(mobile, forKey: .mobile)
        try c.encode(employmentType, forKey: .employmentType)
        try c.encode(grade, forKey: .jobLevel)
        try c.encode(status, forKey: .status)
        try c.encode(shopNames, forKey: .shopNames)
    }

    private static func mapHrStatus(_ raw: String) -> String {
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "active", "regular", "confirmed", "在职": "在职"
        case "probation", "试用", "试用期": "试用期"
        case "left", "resigned", "departed", "离职": "已离职"
        case "pending", "待入职": "待入职"
        case "": "在职"
        default: raw
        }
    }
}

public struct OnboardingApplicationDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var caseNo: String
    public var candidateName: String
    public var department: String
    public var position: String
    public var plannedJoinDate: String
    public var state: String
    public var presetCode: String
    public var version: Int

    enum CodingKeys: String, CodingKey {
        case id, department, position, state, status, version
        case caseNo = "case_no"
        case candidateName = "candidate_name"
        case departmentName = "department_name"
        case jobTitle = "job_title"
        case plannedJoinDate = "planned_join_date"
        case presetCode = "preset_code"
    }

    public init(id: String = "", caseNo: String = "", candidateName: String = "", department: String = "", position: String = "", plannedJoinDate: String = "", state: String = "审批中", presetCode: String = "", version: Int = 1) {
        self.id = id
        self.caseNo = caseNo
        self.candidateName = candidateName
        self.department = department
        self.position = position
        self.plannedJoinDate = plannedJoinDate
        self.state = state
        self.presetCode = presetCode
        self.version = version
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(JSONValue.self, forKey: .id))?.stringValue ?? UUID().uuidString
        caseNo = (try? c.decode(String.self, forKey: .caseNo)) ?? id
        candidateName = (try? c.decode(String.self, forKey: .candidateName)) ?? "候选人"
        let dept1 = (try? c.decode(String.self, forKey: .departmentName)) ?? ""
        let dept2 = (try? c.decode(String.self, forKey: .department)) ?? ""
        department = !dept1.isEmpty ? dept1 : dept2
        let job1 = (try? c.decode(String.self, forKey: .jobTitle)) ?? ""
        let job2 = (try? c.decode(String.self, forKey: .position)) ?? ""
        position = !job1.isEmpty ? job1 : job2
        plannedJoinDate = (try? c.decode(String.self, forKey: .plannedJoinDate)) ?? ""
        let st1 = (try? c.decode(String.self, forKey: .status)) ?? ""
        let st2 = (try? c.decode(String.self, forKey: .state)) ?? ""
        let rawSt = !st1.isEmpty ? st1 : st2
        state = Self.mapStatus(rawSt)
        presetCode = (try? c.decode(String.self, forKey: .presetCode)) ?? ""
        version = (try? c.decode(Int.self, forKey: .version)) ?? 1
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(caseNo, forKey: .caseNo)
        try c.encode(candidateName, forKey: .candidateName)
        try c.encode(department, forKey: .departmentName)
        try c.encode(position, forKey: .jobTitle)
        try c.encode(plannedJoinDate, forKey: .plannedJoinDate)
        try c.encode(state, forKey: .status)
        try c.encode(presetCode, forKey: .presetCode)
        try c.encode(version, forKey: .version)
    }

    private static func mapStatus(_ raw: String) -> String {
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "draft": "草稿"
        case "pending_approval", "pending": "审批中"
        case "pre_onboarding": "待报到"
        case "provisioning": "办理中"
        case "completed": "已入职"
        case "rejected": "已拒绝"
        case "cancelled": "已取消"
        case "": "审批中"
        default: raw
        }
    }
}

public struct PeopleClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    /// 1:1 对齐 Windows Personnel.cs:91：花名册真实接口是 `GET /oa-api/people/roster`，服务端 `page_size` 上限为 50。
    public func listPeoplePage(query: String? = nil, page: Int = 1, pageSize: Int = 50) async throws -> (items: [OaPersonRecordDTO], total: Int) {
        struct Page: Decodable, Sendable {
            let items: [OaPersonRecordDTO]?
            let total: Int?
        }
        let clampedSize = min(max(pageSize, 1), 50)
        let path = YongboHTTPTransport.buildQuery("/oa-api/people/roster", parameters: [
            ("page", String(max(1, page))),
            ("page_size", String(clampedSize)),
            ("q", query)
        ])
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/people/roster"
        )
        let items = resp.data?.items ?? []
        return (items, resp.data?.total ?? items.count)
    }

    public func listPeople(query: String? = nil, page: Int = 1, pageSize: Int = 50) async throws -> [OaPersonRecordDTO] {
        try await listPeoplePage(query: query, page: page, pageSize: pageSize).items
    }

    /// 1:1 对齐 Windows PersonnelView.cs:1760：按 `page_size=50` 分页拉取全量花名册（最多 10 页 = 500 人）。
    public func listAllPeople(query: String? = nil, maxPages: Int = 10) async throws -> [OaPersonRecordDTO] {
        var collected: [OaPersonRecordDTO] = []
        var page = 1
        while page <= maxPages {
            let res = try await listPeoplePage(query: query, page: page, pageSize: 50)
            collected.append(contentsOf: res.items)
            if res.items.isEmpty || collected.count >= res.total || res.items.count < 50 {
                break
            }
            page += 1
        }
        return collected
    }

    /// 1:1 对齐 Windows OnboardingClient.ListCasesAsync (`/oa-api/onboarding/cases`)
    public func listOnboardingApplications(page: Int = 1, size: Int = 30) async throws -> [OnboardingApplicationDTO] {
        struct Page: Decodable, Sendable { let items: [OnboardingApplicationDTO]? }
        let path = YongboHTTPTransport.buildQuery("/oa-api/onboarding/cases", parameters: [
            ("page", String(page)),
            ("size", String(size))
        ])
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/oa-api/onboarding/cases"
        )
        return resp.data?.items ?? []
    }

    /// 1:1 对齐 Windows OnboardingClient.DecideCaseAsync (`POST /oa-api/onboarding/cases/{id}/decision`)
    public func decideOnboardingCase(id: String, action: String, comment: String = "", version: Int = 1) async throws -> OnboardingApplicationDTO? {
        struct DecisionBody: Encodable, Sendable {
            let action: String
            let comment: String
            let version: Int
        }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OnboardingApplicationDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/onboarding/cases/\(escaped)/decision",
            pathTemplate: "/oa-api/onboarding/cases/{id}/decision",
            body: DecisionBody(action: action, comment: comment, version: version)
        )
        return resp.data
    }
}
