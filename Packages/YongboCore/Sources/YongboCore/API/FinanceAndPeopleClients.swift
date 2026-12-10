import Foundation

// MARK: - Finance Approval DTOs & Smart Parser

public struct OaFinanceDocumentDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: String
    public var kind: String
    public var title: String
    public var applicantName: String
    public var department: String
    public var amountCents: Int64
    public var state: String
    public var categoryName: String
    public var payeeName: String
    public var payeeAccount: String
    public var bankName: String
    public var note: String
    public var createdAt: String
    public var version: Int

    enum CodingKeys: String, CodingKey {
        case id, kind, title, department, state, note, version
        case applicantName = "applicant_name"
        case amountCents = "amount_cents"
        case categoryName = "category_name"
        case payeeName = "payee_name"
        case payeeAccount = "payee_account"
        case bankName = "bank_name"
        case createdAt = "created_at"
    }

    public init(
        id: String = "",
        kind: String = "reimburse",
        title: String = "",
        applicantName: String = "",
        department: String = "",
        amountCents: Int64 = 0,
        state: String = "waiting",
        categoryName: String = "",
        payeeName: String = "",
        payeeAccount: String = "",
        bankName: String = "",
        note: String = "",
        createdAt: String = "",
        version: Int = 1
    ) {
        self.id = id
        self.kind = kind
        self.title = title
        self.applicantName = applicantName
        self.department = department
        self.amountCents = amountCents
        self.state = state
        self.categoryName = categoryName
        self.payeeName = payeeName
        self.payeeAccount = payeeAccount
        self.bankName = bankName
        self.note = note
        self.createdAt = createdAt
        self.version = version
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(String.self, forKey: .id)) ?? ""
        kind = (try? c.decode(String.self, forKey: .kind)) ?? "reimburse"
        title = (try? c.decode(String.self, forKey: .title)) ?? ""
        applicantName = (try? c.decode(String.self, forKey: .applicantName)) ?? ""
        department = (try? c.decode(String.self, forKey: .department)) ?? ""
        amountCents = (try? c.decode(Int64.self, forKey: .amountCents)) ?? 0
        state = (try? c.decode(String.self, forKey: .state)) ?? "waiting"
        categoryName = (try? c.decode(String.self, forKey: .categoryName)) ?? ""
        payeeName = (try? c.decode(String.self, forKey: .payeeName)) ?? ""
        payeeAccount = (try? c.decode(String.self, forKey: .payeeAccount)) ?? ""
        bankName = (try? c.decode(String.self, forKey: .bankName)) ?? ""
        note = (try? c.decode(String.self, forKey: .note)) ?? ""
        createdAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
        version = (try? c.decode(Int.self, forKey: .version)) ?? 1
    }

    public var displayState: String {
        switch state.lowercased() {
        case "waiting", "pending", "待审批": "待审批"
        case "approved", "waiting_payment", "待付款": "待付款"
        case "paid", "已付款": "已付款"
        case "rejected", "已驳回": "已驳回"
        case "withdrawn", "已撤回": "已撤回"
        case "void", "已作废": "已作废"
        default: state
        }
    }
}

public struct OaFinanceDocumentsPageDTO: Equatable, Sendable, Codable {
    public var items: [OaFinanceDocumentDTO]
    public var total: Int64

    public init(items: [OaFinanceDocumentDTO] = [], total: Int64 = 0) {
        self.items = items
        self.total = total
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        items = (try? c.decode([OaFinanceDocumentDTO].self, forKey: .items)) ?? []
        total = (try? c.decode(Int64.self, forKey: .total)) ?? Int64(items.count)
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

        // 1. 金额提取：优先 ¥ / 金额 / 合计 / 元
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

        // 2. 收款人 / 户名
        let payeePattern = #"(?:收款人|户名|开户名|收款方|姓名)[:：\s]*([^\n\r,，;；\s]{2,24})"#
        if let payee = firstCapture(in: text, pattern: payeePattern) {
            result.payeeName = payee
        }

        // 3. 银行卡号 / 支付宝 / 账号（12~25位连续数字或邮箱/手机号）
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

        // 4. 开户行
        let bankPattern = #"(?:开户行|开户银行|银行)[:：\s]*([^\n\r,，;；]{2,30})"#
        if let bank = firstCapture(in: text, pattern: bankPattern) {
            result.bankName = bank.trimmingCharacters(in: .whitespacesAndNewlines)
        }

        // 5. 事由 / 标题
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

    public func listDocuments(scope: String = "todo", limit: Int = 40) async throws -> OaFinanceDocumentsPageDTO {
        let path = YongboHTTPTransport.buildQuery("/oa-api/finance/documents", parameters: [
            ("scope", scope), ("limit", String(limit))
        ])
        let resp: ApiDataEnvelope<OaFinanceDocumentsPageDTO> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/finance/documents"
        )
        return resp.data ?? OaFinanceDocumentsPageDTO()
    }

    public func submitDocument(
        kind: String,
        title: String,
        amountCents: Int64,
        categoryName: String,
        payeeName: String,
        payeeAccount: String,
        bankName: String,
        note: String
    ) async throws -> OaFinanceDocumentDTO? {
        struct SubmitBody: Encodable, Sendable {
            let kind: String
            let title: String
            let amount_cents: Int64
            let category_name: String
            let payee_name: String
            let payee_account: String
            let bank_name: String
            let note: String
        }
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents",
            pathTemplate: "/oa-api/finance/documents",
            body: SubmitBody(
                kind: kind,
                title: title,
                amount_cents: amountCents,
                category_name: categoryName,
                payee_name: payeeName,
                payee_account: payeeAccount,
                bank_name: bankName,
                note: note
            )
        )
        return resp.data
    }

    public func decideDocument(id: String, action: String, comment: String) async throws -> OaFinanceDocumentDTO? {
        struct DecisionBody: Encodable, Sendable {
            let action: String
            let comment: String
        }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents/\(escaped)/decision",
            pathTemplate: "/oa-api/finance/documents/{id}/decision",
            body: DecisionBody(action: action, comment: comment)
        )
        return resp.data
    }

    public func recordPayment(id: String, note: String) async throws -> OaFinanceDocumentDTO? {
        struct PayBody: Encodable, Sendable { let note: String }
        let escaped = id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id
        let resp: ApiDataEnvelope<OaFinanceDocumentDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/finance/documents/\(escaped)/payment",
            pathTemplate: "/oa-api/finance/documents/{id}/payment",
            body: PayBody(note: note)
        )
        return resp.data
    }
}

// MARK: - People & Onboarding DTOs & Client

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

    enum CodingKeys: String, CodingKey {
        case id, username, department, team, mobile, grade, status
        case displayName = "display_name"
        case employeeNo = "employee_no"
        case jobTitle = "job_title"
        case employmentType = "employment_type"
        case shopNames = "shop_names"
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
        shopNames: [String] = []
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
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        username = (try? c.decode(String.self, forKey: .username)) ?? ""
        displayName = (try? c.decode(String.self, forKey: .displayName)) ?? username
        employeeNo = (try? c.decode(String.self, forKey: .employeeNo)) ?? ""
        department = (try? c.decode(String.self, forKey: .department)) ?? ""
        team = (try? c.decode(String.self, forKey: .team)) ?? ""
        jobTitle = (try? c.decode(String.self, forKey: .jobTitle)) ?? ""
        mobile = (try? c.decode(String.self, forKey: .mobile)) ?? ""
        employmentType = (try? c.decode(String.self, forKey: .employmentType)) ?? "internal"
        grade = (try? c.decode(String.self, forKey: .grade)) ?? ""
        status = (try? c.decode(String.self, forKey: .status)) ?? "在职"
        shopNames = (try? c.decode([String].self, forKey: .shopNames)) ?? []
    }
}

public struct OnboardingApplicationDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var candidateName: String
    public var department: String
    public var position: String
    public var plannedJoinDate: String
    public var state: String
    public var presetCode: String

    enum CodingKeys: String, CodingKey {
        case id, department, position, state
        case candidateName = "candidate_name"
        case plannedJoinDate = "planned_join_date"
        case presetCode = "preset_code"
    }

    public init(id: Int64 = 0, candidateName: String = "", department: String = "", position: String = "", plannedJoinDate: String = "", state: String = "待审批", presetCode: String = "") {
        self.id = id
        self.candidateName = candidateName
        self.department = department
        self.position = position
        self.plannedJoinDate = plannedJoinDate
        self.state = state
        self.presetCode = presetCode
    }
}

public struct PeopleClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listPeople(query: String? = nil, limit: Int = 200) async throws -> [OaPersonRecordDTO] {
        struct Page: Decodable, Sendable { let items: [OaPersonRecordDTO]? }
        let path = YongboHTTPTransport.buildQuery("/oa-api/people", parameters: [
            ("q", query), ("limit", String(limit))
        ])
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/oa-api/people"
        )
        return resp.data?.items ?? []
    }

    public func listOnboardingApplications() async throws -> [OnboardingApplicationDTO] {
        struct Page: Decodable, Sendable { let items: [OnboardingApplicationDTO]? }
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/oa-api/onboarding/applications",
            pathTemplate: "/oa-api/onboarding/applications"
        )
        return resp.data?.items ?? []
    }
}
