import AppKit
import SwiftUI
import UniformTypeIdentifiers
import YongboCore

/// 财务审批双栏工作台（OaModule.approve）：待办/已办/发起/付款闭环 + Apple Vision 本地 OCR 填单。
public struct ApproveSplitView: View {
    public enum ScopeFilter: String, CaseIterable, Identifiable {
        case todo = "待我审批"
        case mine = "我发起的"
        case done = "全部记录"
        public var id: String { rawValue }
        var apiScope: String {
            switch self {
            case .todo: "todo"
            case .mine: "mine"
            case .done: "all"
            }
        }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var scope: ScopeFilter = .todo
    @State private var searchText: String = ""
    @State private var documents: [OaFinanceDocumentDTO] = []
    @State private var selectedId: String?
    @State private var isLoading = false
    @State private var showComposeSheet = false
    @State private var decisionComment: String = ""

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var canApprove: Bool {
        coordinator.grants.hasAtLeast(AppGrantCodes.financeApproval, minimumLevel: AppGrantLevels.approve)
    }

    private var filteredDocs: [OaFinanceDocumentDTO] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        return documents.filter { doc in
            let matchScope = switch scope {
            case .todo: doc.displayState == "待审批" || doc.displayState == "待付款"
            case .mine: true
            case .done: true
            }
            let matchQuery = q.isEmpty
                || doc.title.localizedCaseInsensitiveContains(q)
                || doc.id.localizedCaseInsensitiveContains(q)
                || doc.applicantName.localizedCaseInsensitiveContains(q)
            return matchScope && matchQuery
        }
    }

    private var selectedDoc: OaFinanceDocumentDTO? {
        filteredDocs.first { $0.id == selectedId } ?? filteredDocs.first
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().overlay(p.lineColor)

            HSplitView {
                leftListPane
                    .frame(minWidth: 320, idealWidth: 370, maxWidth: 460)

                rightDetailPane
                    .frame(minWidth: 460)
            }
        }
        .background(p.bgColor)
        .onAppear {
            if let pendingId = coordinator.pendingApprovalBillId {
                selectedId = pendingId
                coordinator.pendingApprovalBillId = nil
            }
        }
        .onChange(of: coordinator.pendingApprovalBillId) { _, newId in
            if let newId {
                selectedId = newId
                coordinator.pendingApprovalBillId = nil
            }
        }
        .task(id: "\(scope.rawValue)-\(coordinator.isDemoMode)") {
            await loadDocuments()
        }
        .sheet(isPresented: $showComposeSheet) {
            ApprovalComposeSheet(coordinator: coordinator) { created in
                documents.insert(created, at: 0)
                selectedId = created.id
                coordinator.showToast("审批单「\(created.title)」已提交", symbol: "checkmark.seal.fill")
            }
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text("财务审批")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("支持费用报销、采购付款与 Apple Vision 离线发票截图识别自动填单")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Picker("视图", selection: $scope) {
                ForEach(ScopeFilter.allCases) { item in
                    Text(item.rawValue).tag(item)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 240)

            Button {
                showComposeSheet = true
            } label: {
                Label("发起审批（支持 OCR）", systemImage: "plus.circle.fill")
            }
            .buttonStyle(.glassProminent)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var leftListPane: some View {
        VStack(spacing: 0) {
            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(p.mutedColor)
                TextField("搜索单号、标题或申请人…", text: $searchText)
                    .textFieldStyle(.plain)
            }
            .padding(10)
            .background(p.feedColor)

            Divider().overlay(p.lineColor)

            if isLoading && documents.isEmpty {
                ProgressView("加载审批单…")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if filteredDocs.isEmpty {
                YongboEmptyStateCard(
                    symbol: "checkmark.seal",
                    title: "暂无匹配审批单",
                    detail: "可点击右上角发起新审批，或切换上方筛选标签。",
                    settings: settings
                )
                .padding(18)
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(spacing: 8) {
                        ForEach(filteredDocs) { doc in
                            let selected = selectedDoc?.id == doc.id
                            Button {
                                selectedId = doc.id
                            } label: {
                                VStack(alignment: .leading, spacing: 6) {
                                    HStack {
                                        Text(doc.title)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                                            .foregroundStyle(p.fgColor)
                                            .lineLimit(1)
                                        Spacer()
                                        YongboStatusPill(doc.displayState, tone: tone(for: doc.displayState), settings: settings)
                                    }
                                    HStack {
                                        Text("\(doc.id) · \(doc.applicantName) · \(doc.categoryName)")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                            .foregroundStyle(p.mutedColor)
                                            .lineLimit(1)
                                        Spacer()
                                        Text(ApiValueHelpers.formatCents(doc.amountCents))
                                            .font(.system(size: settings.scaleUI(13), weight: .bold, design: .rounded))
                                            .foregroundStyle(p.fgColor)
                                    }
                                }
                                .padding(12)
                                .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 11))
                                .overlay(
                                    RoundedRectangle(cornerRadius: 11)
                                        .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.3 : 0.75)
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(12)
                }
            }
        }
        .background(p.feedColor.opacity(0.45))
    }

    private var rightDetailPane: some View {
        Group {
            if let doc = selectedDoc {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        HStack(alignment: .top) {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack(spacing: 8) {
                                    Text(doc.title)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(20), weight: .bold))
                                        .foregroundStyle(p.fgColor)
                                    YongboStatusPill(doc.displayState, tone: tone(for: doc.displayState), settings: settings)
                                }
                                Text("单据号：\(doc.id) · 申请人：\(doc.applicantName)（\(doc.department)）· 提交时间：\(doc.createdAt)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()
                            Text(ApiValueHelpers.formatCents(doc.amountCents))
                                .font(.system(size: settings.scaleUI(24), weight: .bold, design: .rounded))
                                .foregroundStyle(p.accentColor)
                        }

                        VStack(alignment: .leading, spacing: 10) {
                            Text("收款与单据信息")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                .foregroundStyle(p.subColor)

                            detailRow("费用类目", doc.categoryName.isEmpty ? "日常费用" : doc.categoryName)
                            detailRow("收款户名", doc.payeeName.isEmpty ? "—" : doc.payeeName)
                            detailRow("收款账号", doc.payeeAccount.isEmpty ? "—" : doc.payeeAccount, mono: true)
                            detailRow("开户银行", doc.bankName.isEmpty ? "—" : doc.bankName)
                            detailRow("事由说明", doc.note.isEmpty ? "—" : doc.note)
                        }
                        .padding(16)
                        .yongboSurface(settings: settings, cornerRadius: 14)

                        if canApprove && (doc.displayState == "待审批" || doc.displayState == "待付款") {
                            VStack(alignment: .leading, spacing: 12) {
                                Text("审批与出纳操作")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)

                                TextField("填写审批意见或付款备注（可选）…", text: $decisionComment)
                                    .textFieldStyle(.roundedBorder)

                                HStack(spacing: 10) {
                                    if doc.displayState == "待审批" {
                                        Button {
                                            Task { await handleDecision(doc: doc, action: "approve") }
                                        } label: {
                                            Label("同意通过", systemImage: "checkmark.circle.fill")
                                        }
                                        .buttonStyle(.glassProminent)

                                        Button(role: .destructive) {
                                            Task { await handleDecision(doc: doc, action: "reject") }
                                        } label: {
                                            Label("驳回修改", systemImage: "xmark.circle")
                                        }
                                        .buttonStyle(.glass)
                                    } else if doc.displayState == "待付款" {
                                        Button {
                                            Task { await handleRecordPayment(doc: doc) }
                                        } label: {
                                            Label("确认已付款", systemImage: "yensign.circle.fill")
                                        }
                                        .buttonStyle(.glassProminent)
                                    }
                                }
                            }
                            .padding(16)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }
                    }
                    .padding(24)
                }
            } else {
                YongboEmptyStateCard(
                    symbol: "doc.text.magnifyingglass",
                    title: "请选择一条审批单",
                    detail: "点击左侧任意财务单据查看明细、收款账号与审批流动作。",
                    settings: settings
                )
                .padding(32)
            }
        }
        .background(p.bgColor)
    }

    private func detailRow(_ label: String, _ value: String, mono: Bool = false) -> some View {
        HStack(alignment: .top) {
            Text(label)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
                .frame(width: 82, alignment: .leading)
            Text(value)
                .font(mono ? .system(size: settings.scaleUI(12.5), weight: .medium, design: .monospaced) : MacFontCatalog.font(settings.font, size: settings.scaleUI(13)))
                .foregroundStyle(p.fgColor)
                .textSelection(.enabled)
            Spacer()
        }
    }

    private func tone(for state: String) -> SemanticTone {
        switch state {
        case "待审批": .gold
        case "待付款": .accent
        case "已付款": .good
        case "已驳回", "已作废": .bad
        default: .neutral
        }
    }

    private func loadDocuments() async {
        if coordinator.isDemoMode {
            documents = [
                OaFinanceDocumentDTO(id: "F-1203-018", kind: "reimburse", title: "客户打样差旅报销", applicantName: "陈安", department: "运营一组", amountCents: 48600, state: "waiting", categoryName: "差旅交通", payeeName: "陈安", payeeAccount: "6225880192837461", bankName: "招商银行杭州支行", note: "现场核对山野集市春季主视觉特种纸样", createdAt: "2026-12-10 10:20"),
                OaFinanceDocumentDTO(id: "F-1202-012", kind: "purchase", title: "十二月 300g 艺术棉纸采购", applicantName: "林禾", department: "设计一组", amountCents: 276000, state: "waiting_payment", categoryName: "物料采购", payeeName: "杭州永昌纸业有限公司", payeeAccount: "33001616727053011223", bankName: "中国建设银行杭州西湖支行", note: "300g 艺术棉纸与哑膜打样备料", createdAt: "2026-12-09 15:40"),
                OaFinanceDocumentDTO(id: "F-1201-006", kind: "reimburse", title: "花间设计店样品顺丰快递", applicantName: "沈青", department: "设计二组", amountCents: 9600, state: "paid", categoryName: "物流快递", payeeName: "沈青", payeeAccount: "138****9921（支付宝）", bankName: "支付宝", note: "寄往花间设计店门头打样样稿", createdAt: "2026-12-08 09:15")
            ]
            if selectedId == nil || !documents.contains(where: { $0.id == selectedId }) {
                selectedId = documents.first?.id
            }
            return
        }

        isLoading = true
        defer { isLoading = false }
        do {
            let page = try await coordinator.facade.finance.listDocuments(scope: scope.apiScope)
            documents = page.items
            if selectedId == nil || !documents.contains(where: { $0.id == selectedId }) {
                selectedId = documents.first?.id
            }
        } catch {
            coordinator.showToast("审批列表拉取失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func handleDecision(doc: OaFinanceDocumentDTO, action: String) async {
        let nextState = action == "approve" ? "waiting_payment" : "rejected"
        if coordinator.isDemoMode {
            if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx].state = nextState
            }
            decisionComment = ""
            coordinator.showToast(action == "approve" ? "已同意，单据流转至待付款" : "已驳回该审批单", symbol: "checkmark.seal.fill")
            return
        }
        do {
            if let updated = try await coordinator.facade.finance.decideDocument(id: doc.id, action: action, comment: decisionComment),
               let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx] = updated
            }
            decisionComment = ""
            coordinator.showToast("审批动作已提交", symbol: "checkmark.circle.fill")
        } catch {
            coordinator.showToast("审批操作失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func handleRecordPayment(doc: OaFinanceDocumentDTO) async {
        if coordinator.isDemoMode {
            if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx].state = "paid"
            }
            decisionComment = ""
            coordinator.showToast("已登记付款完成", symbol: "yensign.circle.fill")
            return
        }
        do {
            if let updated = try await coordinator.facade.finance.recordPayment(id: doc.id, note: decisionComment),
               let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx] = updated
            }
            decisionComment = ""
            coordinator.showToast("付款记录已保存", symbol: "checkmark.circle.fill")
        } catch {
            coordinator.showToast("登记付款失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}

private struct ApprovalComposeSheet: View {
    @Bindable var coordinator: AppCoordinator
    let onSubmitted: (OaFinanceDocumentDTO) -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var rawPasteOrOCR: String = ""
    @State private var title: String = ""
    @State private var amountText: String = ""
    @State private var categoryName: String = "物料采购"
    @State private var payeeName: String = ""
    @State private var payeeAccount: String = ""
    @State private var bankName: String = ""
    @State private var note: String = ""
    @State private var isRunningOCR = false
    @State private var isSubmitting = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("发起财务审批")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(18), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button {
                    pickImageAndRunVisionOCR()
                } label: {
                    Label(isRunningOCR ? "Vision 识别中…" : "导入发票截图 OCR", systemImage: "doc.viewfinder")
                }
                .buttonStyle(.glassProminent)
                .disabled(isRunningOCR)
            }

            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Text("智能文本解析（可粘贴微信/钉钉付款信息或 OCR 识别结果）")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.subColor)
                    Spacer()
                    Button("一键解析回填") {
                        applyParsedText(rawPasteOrOCR)
                    }
                    .buttonStyle(.glass)
                    .disabled(rawPasteOrOCR.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                TextEditor(text: $rawPasteOrOCR)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .frame(height: 68)
                    .padding(6)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8))
            }

            Form {
                TextField("审批标题", text: $title)
                TextField("金额（元）", text: $amountText)
                Picker("费用类目", selection: $categoryName) {
                    Text("物料采购").tag("物料采购")
                    Text("差旅交通").tag("差旅交通")
                    Text("物流快递").tag("物流快递")
                    Text("外包设计费").tag("外包设计费")
                    Text("办公与软件").tag("办公与软件")
                }
                TextField("收款户名", text: $payeeName)
                TextField("收款账号 / 卡号", text: $payeeAccount)
                TextField("开户银行", text: $bankName)
                TextField("事由备注", text: $note)
            }
            .formStyle(.grouped)
            .frame(height: 270)

            HStack {
                Spacer()
                Button("取消") { dismiss() }
                    .buttonStyle(.glass)
                Button {
                    Task { await submit() }
                } label: {
                    Text(isSubmitting ? "提交中…" : "提交审批")
                }
                .buttonStyle(.glassProminent)
                .disabled(isSubmitting || title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(22)
        .frame(width: 560)
    }

    private func pickImageAndRunVisionOCR() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image]
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        isRunningOCR = true
        Task {
            defer { isRunningOCR = false }
            do {
                let text = try await VisionOCRService.recognizeText(from: url)
                rawPasteOrOCR = text
                applyParsedText(text)
                coordinator.showToast("Apple Vision OCR 识别完成并已自动回填", symbol: "doc.viewfinder.fill")
            } catch {
                coordinator.showToast("OCR 识别失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
            }
        }
    }

    private func applyParsedText(_ text: String) {
        let parsed = ApprovalTextParser.parse(text)
        if let amt = parsed.amountYuan { amountText = "\(amt)" }
        if let payee = parsed.payeeName { payeeName = payee }
        if let acc = parsed.payeeAccount { payeeAccount = acc }
        if let bank = parsed.bankName { bankName = bank }
        if let suggested = parsed.suggestedTitle, title.isEmpty { title = suggested }
        if note.isEmpty { note = text.prefix(120).description }
    }

    private func submit() async {
        let amountDec = ApiValueHelpers.parseDecimal(amountText) ?? 0
        let cents = NSDecimalNumber(decimal: amountDec * 100).int64Value
        isSubmitting = true
        defer { isSubmitting = false }

        if coordinator.isDemoMode {
            let created = OaFinanceDocumentDTO(
                id: "F-DEMO-\(Int.random(in: 100...999))",
                kind: "reimburse",
                title: title,
                applicantName: coordinator.currentUserDisplayName,
                department: coordinator.currentUserDepartment,
                amountCents: cents,
                state: "waiting",
                categoryName: categoryName,
                payeeName: payeeName,
                payeeAccount: payeeAccount,
                bankName: bankName,
                note: note,
                createdAt: "刚刚"
            )
            onSubmitted(created)
            dismiss()
            return
        }

        do {
            if let created = try await coordinator.facade.finance.submitDocument(
                kind: "reimburse",
                title: title,
                amountCents: cents,
                categoryName: categoryName,
                payeeName: payeeName,
                payeeAccount: payeeAccount,
                bankName: bankName,
                note: note
            ) {
                onSubmitted(created)
                dismiss()
            }
        } catch {
            coordinator.showToast("提交审批失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
