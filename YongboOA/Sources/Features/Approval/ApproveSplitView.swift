import AppKit
import SwiftUI
import UniformTypeIdentifiers
import YongboCore

/// 财务审批中心（OaModule.approve，1:1 对齐 Windows ApproveSplitView.cs 与 /oa-api/finance/*）：
/// - 左侧 332pt 固定宽队列（待我处理 / 我发起的 / 抄送我的 / 已处理 / 全部单据 + 计数 + 搜索）；
/// - 右侧完整单据详情水合（收款信息 + 解密账号、报销明细、审批流程节点、流转历史、审批/退回/拒绝/出纳付款 + Vision OCR 发起）。
public struct ApproveSplitView: View {
    public enum QueueTab: String, CaseIterable, Identifiable, Sendable {
        case todo = "todo"
        case mine = "mine"
        case cc = "cc"
        case done = "done"
        case all = "all"

        public var id: String { rawValue }

        var title: String {
            switch self {
            case .todo: "待我处理"
            case .mine: "我发起的"
            case .cc: "抄送我的"
            case .done: "我已处理"
            case .all: "全部单据"
            }
        }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var queue: QueueTab = .todo
    @State private var searchText: String = ""
    @State private var documents: [OaFinanceDocumentDTO] = []
    @State private var counts: OaFinanceDocumentCountsDTO = OaFinanceDocumentCountsDTO()
    @State private var templates: [OaFinanceTemplateDTO] = []
    @State private var selectedId: String?
    @State private var hydratedDoc: OaFinanceDocumentDTO?
    @State private var isLoadingList = false
    @State private var isHydrating = false
    @State private var isRevealed = false
    @State private var listError: String?
    @State private var showComposeSheet = false
    @State private var decisionComment: String = ""
    @State private var isSubmittingAction = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var canApprove: Bool {
        coordinator.grants.hasAtLeast(AppGrantCodes.financeApproval, minimumLevel: AppGrantLevels.approve)
    }

    private var filteredDocs: [OaFinanceDocumentDTO] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return documents }
        return documents.filter { doc in
            doc.displayTitle.localizedCaseInsensitiveContains(q)
                || doc.id.localizedCaseInsensitiveContains(q)
                || doc.applicantName.localizedCaseInsensitiveContains(q)
                || doc.categoryName.localizedCaseInsensitiveContains(q)
        }
    }

    private var selectedSummaryDoc: OaFinanceDocumentDTO? {
        filteredDocs.first { $0.id == selectedId } ?? filteredDocs.first
    }

    private var activeDetailDoc: OaFinanceDocumentDTO? {
        if let hydratedDoc, hydratedDoc.id == selectedSummaryDoc?.id {
            return hydratedDoc
        }
        return selectedSummaryDoc
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Rectangle().fill(p.lineColor).frame(height: 1)

            HStack(spacing: 0) {
                leftListPane
                    .frame(width: 336)
                    .frame(maxHeight: .infinity)

                Rectangle().fill(p.lineColor).frame(width: 1)

                rightDetailPane
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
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
        .task(id: "\(queue.rawValue)-\(coordinator.isDemoMode)") {
            await loadDocuments()
        }
        .task(id: "\(selectedSummaryDoc?.id ?? "")-\(coordinator.isDemoMode)") {
            isRevealed = false
            if let doc = selectedSummaryDoc {
                await hydrateDocument(id: doc.id, reveal: false)
            } else {
                hydratedDoc = nil
            }
        }
        .sheet(isPresented: $showComposeSheet) {
            ApprovalComposeSheet(coordinator: coordinator, templates: templates) { created in
                documents.insert(created, at: 0)
                selectedId = created.id
                hydratedDoc = created
                coordinator.showToast("审批单「\(created.displayTitle)」已提交", symbol: "checkmark.seal.fill")
                Task { await coordinator.refreshLiveFinanceSummary() }
            }
        }
    }

    // MARK: - 顶部标题与操作栏

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text("财务审批")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    if counts.todo > 0 {
                        YongboStatusPill("待处理 \(counts.todo)", tone: .gold, settings: settings)
                    }
                }
                Text("费用报销、采购付款审批流转、审批记录追溯与 Apple Vision 发票截图 OCR 填单")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Button {
                Task { await loadDocuments() }
            } label: {
                Label(isLoadingList ? "同步中…" : "刷新", systemImage: "arrow.clockwise")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            .disabled(isLoadingList)

            Button {
                showComposeSheet = true
            } label: {
                Label("发起审批（支持 OCR）", systemImage: "plus.circle.fill")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 13)
    }

    // MARK: - 左侧固定宽单据队列

    private var leftListPane: some View {
        VStack(spacing: 0) {
            // 5 队列切换胶囊（2 行紧凑等宽网格，彻底杜绝右侧截断）
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 3), spacing: 6) {
                ForEach(QueueTab.allCases) { tab in
                    let active = queue == tab
                    let cnt = count(for: tab)
                    Button {
                        queue = tab
                    } label: {
                        HStack(spacing: 4) {
                            Text(tab.title)
                                .lineLimit(1)
                            if cnt > 0 {
                                Text("\(cnt)")
                                    .font(.system(size: 10, weight: .semibold, design: .rounded))
                                    .padding(.horizontal, 4.5)
                                    .padding(.vertical, 1)
                                    .background(active ? p.accentColor.opacity(0.18) : p.lineColor.opacity(0.6), in: Capsule())
                            }
                        }
                        .frame(maxWidth: .infinity)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: active ? .semibold : .regular))
                        .foregroundStyle(active ? p.accentColor : p.subColor)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 6)
                        .background(active ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 7, style: .continuous)
                                .strokeBorder(active ? p.accentColor : p.lineColor, lineWidth: active ? 1.1 : 0.75)
                        )
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 10)

            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 12))
                    .foregroundStyle(p.mutedColor)
                TextField("搜索单号、事由、申请人…", text: $searchText)
                    .textFieldStyle(.plain)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .onSubmit { Task { await loadDocuments() } }
                if !searchText.isEmpty {
                    Button {
                        searchText = ""
                        Task { await loadDocuments() }
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(p.mutedColor)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .background(p.cardColor, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(p.lineColor, lineWidth: 0.75))
            .padding(.horizontal, 10)
            .padding(.bottom, 10)

            Rectangle().fill(p.lineColor).frame(height: 1)

            if isLoadingList && documents.isEmpty {
                VStack(spacing: 10) {
                    ProgressView()
                    Text("正在拉取审批单据…")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.mutedColor)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let listError, documents.isEmpty {
                YongboEmptyStateCard(
                    symbol: "exclamationmark.triangle",
                    title: "审批单据加载失败",
                    detail: listError,
                    settings: settings
                )
                .padding(14)
                Spacer()
            } else if filteredDocs.isEmpty {
                YongboEmptyStateCard(
                    symbol: "checkmark.seal",
                    title: "「\(queue.title)」暂无单据",
                    detail: "可切换上方其他队列（我发起的 / 已处理 / 全部单据）或发起新审批。",
                    settings: settings
                )
                .padding(14)
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(spacing: 6) {
                        ForEach(filteredDocs) { doc in
                            let selected = selectedSummaryDoc?.id == doc.id
                            Button {
                                selectedId = doc.id
                            } label: {
                                HStack(spacing: 0) {
                                    RoundedRectangle(cornerRadius: 2)
                                        .fill(selected ? p.accentColor : Color.clear)
                                        .frame(width: 3)
                                        .padding(.vertical, 6)

                                    VStack(alignment: .leading, spacing: 5) {
                                        HStack(spacing: 6) {
                                            Text(doc.id)
                                                .font(.system(size: settings.scaleUI(10.5), weight: .semibold, design: .monospaced))
                                                .foregroundStyle(selected ? p.accentColor : p.mutedColor)
                                                .lineLimit(1)
                                            Spacer()
                                            YongboStatusPill(doc.displayState, tone: tone(for: doc.displayState), settings: settings)
                                        }

                                        Text(doc.displayTitle)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                            .foregroundStyle(p.fgColor)
                                            .lineLimit(2)
                                            .multilineTextAlignment(.leading)

                                        HStack(spacing: 6) {
                                            Text("\(doc.applicantName.isEmpty ? "申请人" : doc.applicantName) · \(doc.categoryName.isEmpty ? (doc.templateName ?? "费用审批") : doc.categoryName)")
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                                .foregroundStyle(p.mutedColor)
                                                .lineLimit(1)
                                            Spacer()
                                            Text(ApiValueHelpers.formatCents(doc.effectiveAmountCents))
                                                .font(.system(size: settings.scaleUI(12.5), weight: .bold, design: .rounded))
                                                .foregroundStyle(p.fgColor)
                                        }
                                    }
                                    .padding(.leading, 8)
                                    .padding(.trailing, 10)
                                    .padding(.vertical, 9)
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                                .overlay(
                                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                                        .strokeBorder(selected ? p.accentColor.opacity(0.75) : p.lineColor, lineWidth: selected ? 1.2 : 0.75)
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(10)
                }
            }
        }
        .background(p.feedColor.opacity(0.55))
    }

    // MARK: - 右侧单据详情与审批流区

    private var rightDetailPane: some View {
        Group {
            if let doc = activeDetailDoc {
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        // 头部摘要
                        HStack(alignment: .top, spacing: 14) {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack(spacing: 8) {
                                    Text(doc.displayTitle)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                                        .foregroundStyle(p.fgColor)
                                    YongboStatusPill(doc.displayState, tone: tone(for: doc.displayState), settings: settings)
                                    if let tplName = doc.templateName, !tplName.isEmpty {
                                        YongboStatusPill(tplName, tone: .neutral, settings: settings)
                                    }
                                    if isHydrating {
                                        ProgressView().controlSize(.small)
                                    }
                                }
                                Text("单号 \(doc.id) · 申请人 \(doc.applicantName.isEmpty ? "—" : doc.applicantName)\(doc.displayDepartment.isEmpty ? "" : "（\(doc.displayDepartment)）") · 提交 \(doc.displaySubmittedAt)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()
                            VStack(alignment: .trailing, spacing: 2) {
                                Text(ApiValueHelpers.formatCents(doc.effectiveAmountCents))
                                    .font(.system(size: settings.scaleUI(24), weight: .bold, design: .rounded))
                                    .foregroundStyle(p.accentColor)
                                if let approved = doc.approvedAmountCents, approved > 0, approved != doc.effectiveAmountCents {
                                    Text("核定 \(ApiValueHelpers.formatCents(approved))")
                                        .font(.system(size: settings.scaleUI(11.5), weight: .semibold, design: .rounded))
                                        .foregroundStyle(p.goodColor)
                                }
                            }
                        }

                        // 收款与基础信息卡片
                        VStack(alignment: .leading, spacing: 10) {
                            HStack {
                                Text("收款与单据信息")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)
                                Spacer()
                                if !coordinator.isDemoMode && !doc.payeeAccount.isEmpty {
                                    Button(isRevealed ? "已显示完整账号" : "显示完整账号") {
                                        Task {
                                            isRevealed = true
                                            await hydrateDocument(id: doc.id, reveal: true)
                                        }
                                    }
                                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                                    .disabled(isRevealed || isHydrating)
                                }
                            }

                            detailRow("归属科目", doc.categoryName.isEmpty ? "未归类" : doc.categoryName)
                            detailRow("付款渠道", doc.displayChannel)
                            detailRow("收款户名", doc.payeeName.isEmpty ? "—" : doc.payeeName)
                            detailRow("收款账号", doc.payeeAccount.isEmpty ? "—" : doc.payeeAccount, mono: true)
                            detailRow("开户银行", doc.bankName.isEmpty ? "—" : doc.bankName)
                            detailRow("事由说明", doc.note.isEmpty ? "—" : doc.note)
                        }
                        .padding(16)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .yongboSurface(settings: settings, cornerRadius: 14)

                        // 费用明细行（如有）
                        if !doc.items.isEmpty {
                            VStack(alignment: .leading, spacing: 10) {
                                Text("费用明细（\(doc.items.count) 项）")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)

                                ForEach(doc.items) { item in
                                    HStack {
                                        VStack(alignment: .leading, spacing: 2) {
                                            Text(item.category.isEmpty ? (item.l2Category ?? "费用项") : item.category)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                                .foregroundStyle(p.fgColor)
                                            let desc = [item.occurredOn, item.description, item.invoiceNo.isEmpty ? "" : "发票 \(item.invoiceNo)"]
                                                .filter { !$0.isEmpty }
                                                .joined(separator: " · ")
                                            if !desc.isEmpty {
                                                Text(desc)
                                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                                    .foregroundStyle(p.mutedColor)
                                            }
                                        }
                                        Spacer()
                                        Text(ApiValueHelpers.formatCents(item.amountCents))
                                            .font(.system(size: settings.scaleUI(13), weight: .semibold, design: .rounded))
                                            .foregroundStyle(p.fgColor)
                                    }
                                    .padding(10)
                                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                                }
                            }
                            .padding(16)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }

                        // 审批流程节点（如有）
                        if !doc.approvalSteps.isEmpty {
                            VStack(alignment: .leading, spacing: 10) {
                                Text("审批流程节点")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)

                                ForEach(doc.approvalSteps) { step in
                                    HStack(spacing: 10) {
                                        Circle()
                                            .fill(stepColor(step.status))
                                            .frame(width: 8, height: 8)
                                        Text(step.name ?? "第 \(step.index + 1) 步")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                            .foregroundStyle(p.fgColor)
                                        if let names = step.approvers?.map(\.name), !names.isEmpty {
                                            Text(names.joined(separator: "、"))
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                                .foregroundStyle(p.mutedColor)
                                        }
                                        Spacer()
                                        YongboStatusPill(stepLabel(step.status), tone: stepTone(step.status), settings: settings)
                                    }
                                    .padding(.vertical, 2)
                                }
                            }
                            .padding(16)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }

                        // 审批与出纳操作区
                        if canApprove && (doc.displayState == "待审批" || doc.displayState == "待付款") {
                            VStack(alignment: .leading, spacing: 12) {
                                Text("审批与出纳操作")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)

                                TextField("填写审批意见、退回原因或付款备注…", text: $decisionComment)
                                    .textFieldStyle(.roundedBorder)

                                HStack(spacing: 10) {
                                    if doc.displayState == "待审批" {
                                        Button {
                                            Task { await handleDecision(doc: doc, decision: "approve") }
                                        } label: {
                                            Label(isSubmittingAction ? "提交中…" : "同意通过", systemImage: "checkmark.circle.fill")
                                        }
                                        .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                                        .disabled(isSubmittingAction)

                                        Button {
                                            Task { await handleDecision(doc: doc, decision: "return") }
                                        } label: {
                                            Label("退回修改", systemImage: "arrow.uturn.backward")
                                        }
                                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                                        .disabled(isSubmittingAction)

                                        Button(role: .destructive) {
                                            Task { await handleDecision(doc: doc, decision: "reject") }
                                        } label: {
                                            Label("拒绝单据", systemImage: "xmark.circle")
                                        }
                                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                                        .disabled(isSubmittingAction)
                                    } else if doc.displayState == "待付款" {
                                        Button {
                                            Task { await handleRecordPayment(doc: doc) }
                                        } label: {
                                            Label(isSubmittingAction ? "提交中…" : "确认已付款", systemImage: "yensign.circle.fill")
                                        }
                                        .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                                        .disabled(isSubmittingAction)
                                    }
                                    Spacer()
                                }
                            }
                            .padding(16)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }

                        // 审批流转历史（如有）
                        if !doc.history.isEmpty {
                            VStack(alignment: .leading, spacing: 8) {
                                Text("流转历史（\(doc.history.count)）")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)

                                ForEach(doc.history) { entry in
                                    HStack(alignment: .top, spacing: 10) {
                                        Circle()
                                            .fill(p.accentColor)
                                            .frame(width: 7, height: 7)
                                            .padding(.top, 5)
                                        VStack(alignment: .leading, spacing: 2) {
                                            HStack {
                                                Text("\(entry.operatorName ?? "系统") · \(entry.displayAction)")
                                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                                    .foregroundStyle(p.fgColor)
                                                Spacer()
                                                Text(TaskMapper.formatLocalDateTime(entry.effectiveTime))
                                                    .font(.system(size: settings.scaleUI(11), design: .monospaced))
                                                    .foregroundStyle(p.mutedColor)
                                            }
                                            if let cmt = entry.comment ?? entry.reason, !cmt.isEmpty {
                                                Text(cmt)
                                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                                    .foregroundStyle(p.mutedColor)
                                            }
                                        }
                                    }
                                    .padding(.vertical, 3)
                                }
                            }
                            .padding(16)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }
                    }
                    .padding(22)
                }
            } else {
                VStack {
                    YongboEmptyStateCard(
                        symbol: "doc.text.magnifyingglass",
                        title: isLoadingList ? "正在加载审批单据…" : "请选择一条审批单",
                        detail: "点击左侧任意财务单据查看明细、收款账号、审批节点与流转记录。",
                        settings: settings
                    )
                    .frame(maxWidth: 460)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(p.bgColor)
    }

    private func detailRow(_ label: String, _ value: String, mono: Bool = false) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text(label)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
                .frame(width: 78, alignment: .leading)
            Text(value)
                .font(mono ? .system(size: settings.scaleUI(12.5), weight: .medium, design: .monospaced) : MacFontCatalog.font(settings.font, size: settings.scaleUI(13)))
                .foregroundStyle(p.fgColor)
                .textSelection(.enabled)
            Spacer()
        }
    }

    private func count(for tab: QueueTab) -> Int64 {
        switch tab {
        case .todo: counts.todo
        case .mine: counts.mine
        case .cc: counts.cc
        case .done: counts.done
        case .all: counts.all
        }
    }

    private func tone(for state: String) -> SemanticTone {
        switch state {
        case "待审批": .gold
        case "待付款": .accent
        case "已付款": .good
        case "已退回", "已拒绝", "已驳回", "已作废": .bad
        default: .neutral
        }
    }

    private func stepColor(_ status: String?) -> Color {
        switch (status ?? "").lowercased() {
        case "approved": p.goodColor
        case "waiting", "pending": p.goldColor
        case "rejected", "returned": p.badColor
        default: p.mutedColor
        }
    }

    private func stepTone(_ status: String?) -> SemanticTone {
        switch (status ?? "").lowercased() {
        case "approved": .good
        case "waiting", "pending": .gold
        case "rejected", "returned": .bad
        default: .neutral
        }
    }

    private func stepLabel(_ status: String?) -> String {
        switch (status ?? "").lowercased() {
        case "approved": "已同意"
        case "waiting", "pending": "审批中"
        case "rejected": "已拒绝"
        case "returned": "已退回"
        default: "待到达"
        }
    }

    // MARK: - 实况加载与操作

    private func loadDocuments() async {
        listError = nil
        if coordinator.isDemoMode {
            let demoDocs = [
                OaFinanceDocumentDTO(id: "F-1203-018", kind: "reimburse", title: "客户打样差旅报销", reason: "客户打样差旅报销", applicantName: "陈安", department: "运营一组", channel: "person", amountCents: 48600, state: "pending", categoryName: "差旅交通", payeeName: "陈安", payeeAccount: "6225880192837461", bankName: "招商银行杭州支行", note: "现场核对山野集市春季主视觉特种纸样", createdAt: "2026-12-10 10:20"),
                OaFinanceDocumentDTO(id: "F-1202-012", kind: "purchase", title: "十二月 300g 艺术棉纸采购", reason: "十二月 300g 艺术棉纸采购", applicantName: "林禾", department: "设计一组", channel: "bank", amountCents: 276000, state: "approved", categoryName: "物料采购", payeeName: "杭州永昌纸业有限公司", payeeAccount: "33001616727053011223", bankName: "中国建设银行杭州西湖支行", note: "300g 艺术棉纸与哑膜打样备料", createdAt: "2026-12-09 15:40"),
                OaFinanceDocumentDTO(id: "F-1201-006", kind: "reimburse", title: "花间设计店样品顺丰快递", reason: "花间设计店样品顺丰快递", applicantName: "沈青", department: "设计二组", channel: "wallet", amountCents: 9600, state: "paid", categoryName: "物流快递", payeeName: "沈青", payeeAccount: "138****9921（支付宝）", bankName: "支付宝", note: "寄往花间设计店门头打样样稿", createdAt: "2026-12-08 09:15")
            ]
            documents = switch queue {
            case .todo: demoDocs.filter { $0.displayState == "待审批" || $0.displayState == "待付款" }
            default: demoDocs
            }
            counts = OaFinanceDocumentCountsDTO(todo: 2, mine: 3, cc: 0, done: 1, all: 3)
            if selectedId == nil || !documents.contains(where: { $0.id == selectedId }) {
                selectedId = documents.first?.id
            }
            return
        }

        isLoadingList = true
        defer { isLoadingList = false }
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            async let pageReq = coordinator.facade.finance.listDocuments(
                queue: queue.rawValue,
                page: 1,
                size: 40,
                q: q.isEmpty ? nil : q
            )
            async let cntReq: OaFinanceDocumentCountsDTO? = try? coordinator.facade.finance.getDocumentCounts()
            async let tplReq: OaFinanceTemplatesResponseDTO? = try? coordinator.facade.finance.listTemplates(includeDrafts: false)

            let (page, cnt, tplResp) = try await (pageReq, cntReq, tplReq)
            documents = page.items
            if let cnt { counts = cnt }
            if let tpls = tplResp?.items, !tpls.isEmpty { templates = tpls }

            if selectedId == nil || !documents.contains(where: { $0.id == selectedId }) {
                selectedId = documents.first?.id
            }
        } catch {
            listError = error.localizedDescription
            coordinator.showToast("审批列表拉取失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func hydrateDocument(id: String, reveal: Bool) async {
        if coordinator.isDemoMode {
            hydratedDoc = documents.first(where: { $0.id == id })
            return
        }
        isHydrating = true
        defer { isHydrating = false }
        if let full = try? await coordinator.facade.finance.getDocument(id: id, reveal: reveal) {
            if selectedSummaryDoc?.id == id {
                hydratedDoc = full
            }
        }
    }

    private func handleDecision(doc: OaFinanceDocumentDTO, decision: String) async {
        if coordinator.isDemoMode {
            let nextState = decision == "approve" ? "approved" : (decision == "return" ? "returned" : "rejected")
            if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx].state = nextState
                hydratedDoc = documents[idx]
            }
            decisionComment = ""
            coordinator.showToast("演示审批操作已生效", symbol: "checkmark.seal.fill")
            return
        }

        isSubmittingAction = true
        defer { isSubmittingAction = false }
        do {
            let updated = try await coordinator.facade.finance.decideDocument(
                id: doc.id,
                decision: decision,
                comment: decisionComment,
                current: doc.current,
                version: doc.version
            )
            if let updated {
                hydratedDoc = updated
                if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                    documents[idx] = updated
                }
            }
            decisionComment = ""
            coordinator.showToast("审批动作已提交", symbol: "checkmark.circle.fill")
            await loadDocuments()
            await coordinator.refreshLiveFinanceSummary()
        } catch {
            coordinator.showToast("审批操作失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func handleRecordPayment(doc: OaFinanceDocumentDTO) async {
        if coordinator.isDemoMode {
            if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                documents[idx].state = "paid"
                hydratedDoc = documents[idx]
            }
            decisionComment = ""
            coordinator.showToast("已登记付款完成", symbol: "yensign.circle.fill")
            return
        }

        isSubmittingAction = true
        defer { isSubmittingAction = false }
        do {
            let updated = try await coordinator.facade.finance.recordPayment(
                id: doc.id,
                note: decisionComment,
                version: doc.version
            )
            if let updated {
                hydratedDoc = updated
                if let idx = documents.firstIndex(where: { $0.id == doc.id }) {
                    documents[idx] = updated
                }
            }
            decisionComment = ""
            coordinator.showToast("付款记录已保存", symbol: "checkmark.circle.fill")
            await loadDocuments()
            await coordinator.refreshLiveFinanceSummary()
        } catch {
            coordinator.showToast("登记付款失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}

private struct ApprovalComposeSheet: View {
    @Bindable var coordinator: AppCoordinator
    let templates: [OaFinanceTemplateDTO]
    let onSubmitted: (OaFinanceDocumentDTO) -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var selectedTemplateId: String = ""
    @State private var rawPasteOrOCR: String = ""
    @State private var reason: String = ""
    @State private var amountText: String = ""
    @State private var channel: String = "person"
    @State private var categoryName: String = "物料采购"
    @State private var payeeName: String = ""
    @State private var payeeAccount: String = ""
    @State private var bankName: String = ""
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
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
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
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    .disabled(rawPasteOrOCR.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                TextEditor(text: $rawPasteOrOCR)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .scrollContentBackground(.hidden)
                    .frame(height: 68)
                    .padding(6)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8))
                    .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(p.lineColor, lineWidth: 0.75))
            }

            Form {
                if !templates.isEmpty {
                    Picker("审批模板", selection: $selectedTemplateId) {
                        ForEach(templates) { tpl in
                            Text(tpl.name).tag(tpl.id)
                        }
                    }
                }
                TextField("申请事由", text: $reason, prompt: Text("请输入报销或付款事由"))
                    .textFieldStyle(.roundedBorder)
                TextField("金额（元）", text: $amountText, prompt: Text("例如 486.00"))
                    .textFieldStyle(.roundedBorder)
                Picker("付款渠道", selection: $channel) {
                    Text("对私银行卡").tag("person")
                    Text("对公银行转账").tag("bank")
                    Text("对私收款平台").tag("wallet")
                }
                Picker("费用类目", selection: $categoryName) {
                    Text("物料采购").tag("物料采购")
                    Text("差旅交通").tag("差旅交通")
                    Text("物流快递").tag("物流快递")
                    Text("外包设计费").tag("外包设计费")
                    Text("办公与软件").tag("办公与软件")
                }
                TextField("收款户名", text: $payeeName, prompt: Text("收款人姓名或公司全称"))
                    .textFieldStyle(.roundedBorder)
                TextField("收款账号 / 卡号", text: $payeeAccount, prompt: Text("银行卡号 / 对公账号 / 支付宝"))
                    .textFieldStyle(.roundedBorder)
                TextField("开户银行", text: $bankName, prompt: Text("例如 招商银行杭州支行"))
                    .textFieldStyle(.roundedBorder)
            }
            .formStyle(.grouped)

            HStack {
                Spacer()
                Button("取消") { dismiss() }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                Button {
                    Task { await submit() }
                } label: {
                    Label(isSubmitting ? "提交中…" : "提交审批单", systemImage: "paperplane.fill")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(isSubmitting || reason.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 560, height: 610)
        .background(p.bgColor)
        .onAppear {
            if selectedTemplateId.isEmpty, let first = templates.first {
                selectedTemplateId = first.id
            }
        }
    }

    private func pickImageAndRunVisionOCR() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image, .pdf]
        panel.allowsMultipleSelection = false
        panel.title = "选择发票、收款码或转账截图进行本地 Vision OCR 识别"
        guard panel.runModal() == .OK, let url = panel.url else { return }

        isRunningOCR = true
        Task {
            defer { isRunningOCR = false }
            do {
                let text = try await VisionOCRService.recognizeText(from: url)
                rawPasteOrOCR = text
                applyParsedText(text)
                coordinator.showToast("Vision OCR 识别完成并自动回填表单", symbol: "doc.viewfinder.fill")
            } catch {
                coordinator.showToast("OCR 识别失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
            }
        }
    }

    private func applyParsedText(_ text: String) {
        let parsed = ApprovalTextParser.parse(text)
        if let yuan = parsed.amountYuan { amountText = "\(yuan)" }
        if let payee = parsed.payeeName, !payee.isEmpty { payeeName = payee }
        if let acc = parsed.payeeAccount, !acc.isEmpty { payeeAccount = acc }
        if let bank = parsed.bankName, !bank.isEmpty { bankName = bank }
        if let suggested = parsed.suggestedTitle, !suggested.isEmpty, reason.isEmpty { reason = suggested }
    }

    private func submit() async {
        let yuan = ApiValueHelpers.parseDecimal(amountText) ?? 0
        let cents = NSDecimalNumber(decimal: PieceworkMoneyMath.roundToCent(yuan) * 100).int64Value

        if coordinator.isDemoMode {
            let doc = OaFinanceDocumentDTO(
                id: "F-\(Int.random(in: 1205...1299))-\(Int.random(in: 100...999))",
                kind: "finance",
                title: reason,
                reason: reason,
                applicantName: coordinator.currentUserDisplayName,
                department: coordinator.currentUserDepartment,
                channel: channel,
                amountCents: cents,
                state: "pending",
                categoryName: categoryName,
                payeeName: payeeName,
                payeeAccount: payeeAccount,
                bankName: bankName,
                note: reason,
                createdAt: "刚刚"
            )
            onSubmitted(doc)
            dismiss()
            return
        }

        isSubmitting = true
        defer { isSubmitting = false }
        do {
            if let created = try await coordinator.facade.finance.submitDocument(
                templateId: selectedTemplateId.isEmpty ? nil : selectedTemplateId,
                reason: reason,
                amountCents: cents,
                channel: channel,
                holder: payeeName,
                account: payeeAccount,
                bank: bankName,
                l2Category: categoryName
            ) {
                onSubmitted(created)
                dismiss()
            }
        } catch {
            coordinator.showToast("提交失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
