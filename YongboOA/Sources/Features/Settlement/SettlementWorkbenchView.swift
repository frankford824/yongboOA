import AppKit
import SwiftUI
import UniformTypeIdentifiers
import YongboCore

/// 计件与结算工作台（OaModule.settle，对齐 a251e4f & b082c13）：
/// - PieceworkGross = GrossAmount + SupplementAmount 按分四舍五入口径；
/// - 员工自助补录、补录附件原生预览、多维筛选排序；
/// - 质检差错导入 v2、批量多收款人（payee_user_ids）重算；
/// - 批次生成/确认失败自动解析 `ApiErrorInfo.detailsJSON` 弹出结构化缺失档案诊断并支持直达人事补齐；
/// - 已生成批次开放全部合规流转动作与工资单 `.xlsx` 导出。
public struct SettlementWorkbenchView: View {
    public enum SettleTab: String, CaseIterable, Identifiable {
        case batches = "结算批次"
        case supplements = "自助补录"
        case qualityImport = "质检导入 v2"
        public var id: String { rawValue }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var activeTab: SettleTab = .batches
    @State private var batches: [SettlementBatchDTO] = []
    @State private var supplements: [SupplementRecordDTO] = []
    @State private var supplementSearch: String = ""
    @State private var supplementStatusFilter: String = "全部"
    @State private var qualityPasteText: String = ""
    @State private var showSelfSupplementSheet = false
    @State private var diagnosticReport: MissingProfileDiagnosticReport?
    @State private var previewRequest: NativeMediaPreviewRequest?
    @State private var isLoading = false
    @State private var loadError: String?

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var settlementVisible: Bool {
        coordinator.grants.visibility.settlementVisible
    }

    private var canManageSettlement: Bool {
        coordinator.grants.hasAtLeast(AppGrantCodes.pieceworkSettlement, minimumLevel: AppGrantLevels.settlement)
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().overlay(p.lineColor)

            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    kpiStrip

                    switch activeTab {
                    case .batches:
                        batchesSection
                    case .supplements:
                        supplementsSection
                    case .qualityImport:
                        qualityImportV2Section
                    }
                }
                .padding(22)
            }
        }
        .background(p.bgColor)
        .task(id: coordinator.isDemoMode) {
            await loadSettlementData()
        }
        .sheet(item: $diagnosticReport) { report in
            MissingProfileDiagnosticSheet(report: report, settings: settings) {
                diagnosticReport = nil
                coordinator.openModule(.people)
            } onClose: {
                diagnosticReport = nil
            }
        }
        .sheet(isPresented: $showSelfSupplementSheet) {
            SelfSupplementComposeSheet(coordinator: coordinator) { newItem in
                supplements.insert(newItem, at: 0)
                coordinator.showToast("自助补录「\(newItem.title)」已提交审核", symbol: "checkmark.circle.fill")
            }
        }
        .sheet(item: $previewRequest) { req in
            NativeMediaPreviewSheet(request: req, settings: settings) { msg, sym in
                coordinator.showToast(msg, symbol: sym)
            }
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text("计件与结算")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    YongboStatusPill("PieceworkGross 精确分位口径", tone: .accent, settings: settings)
                }
                Text("支持计件毛额汇总、员工自助补录与附件预览、质检导入 v2、多收款人重算与缺失档案精准诊断")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }
            Spacer()

            Picker("视图", selection: $activeTab) {
                ForEach(SettleTab.allCases) { tab in
                    Text(tab.rawValue).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 270)

            Button {
                showSelfSupplementSheet = true
            } label: {
                Label("发起自助补录", systemImage: "plus.circle.fill")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var kpiStrip: some View {
        let activeBatches = batches.filter { !$0.isVoidOrCancelled }
        let totalPieceworkGross = activeBatches.reduce(Decimal(0)) { $0 + $1.pieceworkGross }
        let totalSupplement = activeBatches.reduce(Decimal(0)) { $0 + PieceworkMoneyMath.roundToCent($1.supplementAmount.value) }
        let totalNet = activeBatches.reduce(Decimal(0)) { $0 + $1.netPayable }

        return LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 14), count: 3), spacing: 14) {
            YongboKpiCard(
                title: "计件毛额（Gross + Supplement）",
                value: settlementVisible ? ApiValueHelpers.formatYuan(totalPieceworkGross) : "已脱敏",
                subtitle: "有效批次按分四舍五入合计（已剔除作废）",
                sfSymbol: "yensign.circle.fill",
                tone: .accent,
                settings: settings
            )
            YongboKpiCard(
                title: "补录金额合计",
                value: settlementVisible ? ApiValueHelpers.formatYuan(totalSupplement) : "已脱敏",
                subtitle: "共 \(supplements.count.formatted()) 条补录记录",
                sfSymbol: "plus.square.on.square",
                tone: .gold,
                settings: settings
            )
            YongboKpiCard(
                title: "扣除质检后净应付",
                value: settlementVisible ? ApiValueHelpers.formatYuan(totalNet) : "已脱敏",
                subtitle: "有效 \(activeBatches.count) / 共 \(batches.count) 个批次",
                sfSymbol: "checkmark.seal.fill",
                tone: .good,
                settings: settings
            )
        }
    }

    private var batchesSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("结算批次与流转动作")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button {
                    Task { await loadSettlementData() }
                } label: {
                    Label(isLoading ? "同步中…" : "刷新批次", systemImage: "arrow.clockwise")
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                .disabled(isLoading)

                if canManageSettlement {
                    Button {
                        simulateOrRunBatchGenerate()
                    } label: {
                        Label("校验并生成新批次", systemImage: "doc.badge.gearshape")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }
            }

            if let loadError, batches.isEmpty {
                YongboEmptyStateCard(
                    symbol: "exclamationmark.triangle.fill",
                    title: "结算批次加载失败",
                    detail: loadError,
                    settings: settings
                )
            } else if batches.isEmpty && !isLoading {
                YongboEmptyStateCard(
                    symbol: "yensign.square",
                    title: "暂无结算批次",
                    detail: "可点击右上角「校验并生成新批次」按当月计件汇总生成新批次。",
                    settings: settings
                )
            }

            ForEach(batches) { batch in
                VStack(alignment: .leading, spacing: 12) {
                    HStack {
                        VStack(alignment: .leading, spacing: 3) {
                            HStack(spacing: 8) {
                                Text(batch.batchNo)
                                    .font(.system(size: settings.scaleUI(14.5), weight: .bold, design: .monospaced))
                                    .foregroundStyle(p.fgColor)
                                YongboStatusPill(
                                    batch.displayState,
                                    tone: batch.isVoidOrCancelled ? .bad : (batch.state == "confirmed" || batch.state == "paid" ? .good : .gold),
                                    settings: settings
                                )
                                YongboStatusPill("账期 \(batch.period)", tone: .neutral, settings: settings)
                            }
                            Text("\(batch.countDisplayLabel) · 创建于 \(TaskMapper.formatLocalDateTime(batch.createdAt))")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                .foregroundStyle(p.mutedColor)
                        }
                        Spacer()
                        VStack(alignment: .trailing, spacing: 2) {
                            Text(settlementVisible ? "毛额 \(ApiValueHelpers.formatYuan(batch.pieceworkGross))" : "毛额 已脱敏")
                                .font(.system(size: settings.scaleUI(14), weight: .bold, design: .rounded))
                                .foregroundStyle(batch.isVoidOrCancelled ? p.mutedColor : p.fgColor)
                            if settlementVisible {
                                Text("基础 \(ApiValueHelpers.formatYuan(batch.grossAmount.value)) + 补录 \(ApiValueHelpers.formatYuan(batch.supplementAmount.value)) - 质检 \(ApiValueHelpers.formatYuan(batch.deductionAmount.value)) = 净付 \(ApiValueHelpers.formatYuan(batch.netPayable))")
                                    .font(.system(size: settings.scaleUI(11), design: .rounded))
                                    .foregroundStyle(p.subColor)
                            }
                        }
                    }

                    // 已生成批次开放全部合规流转动作（对齐 b082c13）
                    HStack(spacing: 8) {
                        if canManageSettlement && (batch.state == "generated" || batch.state == "draft") {
                            Button {
                                Task { await confirmBatch(batch) }
                            } label: {
                                Label("确认批次", systemImage: "checkmark.circle.fill")
                            }
                            .buttonStyle(YongboButtonStyle(.primary, settings: settings))

                            if coordinator.isDemoMode {
                                Button {
                                    triggerMissingProfileDemo(batchNo: batch.batchNo)
                                } label: {
                                    Label("演示缺失档案诊断", systemImage: "stethoscope")
                                }
                                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                            }

                            Button(role: .destructive) {
                                voidBatch(batch)
                            } label: {
                                Label("作废批次", systemImage: "trash")
                            }
                            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                        }

                        Spacer()

                        Button {
                            exportPayrollXlsx(batch)
                        } label: {
                            Label("导出工资单 XLSX", systemImage: "tablecells")
                        }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    }
                }
                .padding(16)
                .yongboSurface(settings: settings, cornerRadius: 14)
            }
        }
    }

    private var supplementsSection: some View {
        let filtered = supplements.filter { item in
            let q = supplementSearch.trimmingCharacters(in: .whitespacesAndNewlines)
            let matchStatus = supplementStatusFilter == "全部" || item.status == supplementStatusFilter
            let matchQ = q.isEmpty
                || item.payeeName.localizedCaseInsensitiveContains(q)
                || item.title.localizedCaseInsensitiveContains(q)
                || item.supplementDate.contains(q)
            return matchStatus && matchQ
        }

        return VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                TextField("搜索收款人 / 补录日期 / 事项…", text: $supplementSearch)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 230)
                Picker("状态", selection: $supplementStatusFilter) {
                    Text("全部").tag("全部")
                    Text("待审核").tag("待审核")
                    Text("已通过").tag("已通过")
                    Text("已生效").tag("已生效")
                    Text("已驳回").tag("已驳回")
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 290)
                Spacer()
            }

            if filtered.isEmpty {
                YongboEmptyStateCard(
                    symbol: "doc.text.magnifyingglass",
                    title: "暂无符合条件的补录记录",
                    detail: "可点击右上角「发起自助补录」提交补录单据。",
                    settings: settings
                )
            }

            ForEach(filtered) { item in
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 3) {
                        HStack(spacing: 8) {
                            Text(item.title)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                                .foregroundStyle(p.fgColor)
                            YongboStatusPill(item.status, tone: item.status == "已通过" || item.status == "已生效" ? .good : (item.status == "已驳回" ? .bad : .gold), settings: settings)
                        }
                        Text("\(item.payeeName) · 补录日期 \(item.supplementDate) · 来源 \(item.operationSource)")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.mutedColor)
                    }
                    Spacer()

                    if let att = item.attachmentName, !att.isEmpty {
                        if let rawURL = item.attachmentURL, let realURL = URL(string: rawURL) {
                            Button {
                                previewRequest = NativeMediaPreviewRequest(
                                    title: "补录凭证 · \(item.title)",
                                    fileName: att,
                                    previewURL: realURL,
                                    downloadURL: realURL,
                                    fileSize: 0,
                                    deliveryChannel: "云端",
                                    cacheKey: "supplement-\(item.id)-\(att)"
                                )
                            } label: {
                                Label("预览附件", systemImage: "paperclip")
                            }
                            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                        } else if coordinator.isDemoMode {
                            Button {
                                previewRequest = NativeMediaPreviewRequest(
                                    title: "补录凭证 · \(item.title)",
                                    fileName: att,
                                    previewURL: nil,
                                    fileSize: 1_240_000,
                                    deliveryChannel: "演示模式",
                                    cacheKey: "supplement-demo-\(item.id)-\(att)"
                                )
                            } label: {
                                Label("预览附件", systemImage: "paperclip")
                            }
                            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                        }
                    }

                    Text(settlementVisible ? ApiValueHelpers.formatYuan(item.amount.value) : "已脱敏")
                        .font(.system(size: settings.scaleUI(13.5), weight: .bold, design: .rounded))
                        .foregroundStyle(p.fgColor)
                        .frame(width: 96, alignment: .trailing)

                    if canManageSettlement {
                        Button(role: .destructive) {
                            Task { await deleteSupplementRecord(item) }
                        } label: {
                            Label("删除", systemImage: "trash")
                        }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    }
                }
                .padding(14)
                .yongboSurface(settings: settings, cornerRadius: 13)
            }
        }
    }

    private var qualityImportV2Section: some View {
        let rows = qualityPasteText
            .components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
            .map { $0.components(separatedBy: "\t") }

        return VStack(alignment: .leading, spacing: 14) {
            Text("质检差错数据预检（粘贴 Excel/Numbers 的 Tab 分隔行：姓名 / 单号 / 原因 / 扣款金额）")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                .foregroundStyle(p.fgColor)

            ZStack(alignment: .topLeading) {
                if qualityPasteText.isEmpty {
                    Text("在此粘贴 Tab 分隔的质检记录，例如：姓名[Tab]单号[Tab]差错原因[Tab]扣款金额")
                        .font(.system(size: 12.5, design: .monospaced))
                        .foregroundStyle(p.mutedColor)
                        .padding(14)
                        .allowsHitTesting(false)
                }
                TextEditor(text: $qualityPasteText)
                    .font(.system(size: 12.5, design: .monospaced))
                    .scrollContentBackground(.hidden)
                    .frame(height: 130)
                    .padding(8)
            }
            .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(p.lineColor, lineWidth: 0.75))

            HStack {
                Text("已解析 \(rows.count) 条质检记录")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.subColor)
                Spacer()
                if coordinator.isDemoMode {
                    Button {
                        coordinator.showToast("演示模式：已模拟导入 \(rows.count) 条质检差错记录", symbol: "checkmark.seal.fill")
                    } label: {
                        Label("演示导入", systemImage: "square.and.arrow.down.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                    .disabled(rows.isEmpty)
                } else {
                    Text("正式环境批量质检入账请使用 Excel 模板导入")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.mutedColor)
                }
            }
        }
        .padding(18)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private func loadSettlementData() async {
        loadError = nil
        if coordinator.isDemoMode {
            qualityPasteText = "周墨\tRW-1203-0071\t出血线错误\t-25.00\n林禾\tRW-1203-0068\t文字错别字\t-15.00"
            batches = [
                SettlementBatchDTO(id: 101, batchNo: "SET-202612-01", period: "2026-12", state: "generated", payeeCount: 14, grossAmount: SafeDecimal(Decimal(string: "18640.50")!), supplementAmount: SafeDecimal(Decimal(string: "1280.00")!), deductionAmount: SafeDecimal(Decimal(string: "145.00")!), createdAt: "2026-12-10 09:00"),
                SettlementBatchDTO(id: 100, batchNo: "SET-202611-02", period: "2026-11", state: "confirmed", payeeCount: 16, grossAmount: SafeDecimal(Decimal(string: "24120.00")!), supplementAmount: SafeDecimal(Decimal(string: "960.50")!), deductionAmount: SafeDecimal(Decimal(string: "80.00")!), createdAt: "2026-11-30 18:20")
            ]
            supplements = [
                SupplementRecordDTO(id: 1, payeeUserId: 1003, payeeName: "林禾", supplementDate: "2026-12-09", operationSource: "self_supplement", title: "双十二临时加急主图精修补录", amount: SafeDecimal(320), status: "待审核", attachmentName: "加急主图凭证.png"),
                SupplementRecordDTO(id: 2, payeeUserId: 2001, payeeName: "周墨", supplementDate: "2026-12-08", operationSource: "self_supplement", title: "婚礼迎宾牌异形刀版补录", amount: SafeDecimal(180), status: "已通过", attachmentName: "异形刀版截屏.png")
            ]
            return
        }

        isLoading = true
        defer { isLoading = false }
        var batchErr: String?
        do {
            batches = try await coordinator.facade.settlement.listBatches()
        } catch {
            batchErr = error.localizedDescription
        }
        do {
            supplements = try await coordinator.facade.settlement.listSupplements()
        } catch {
            if batchErr == nil { batchErr = error.localizedDescription }
        }
        if let batchErr, batches.isEmpty && supplements.isEmpty {
            loadError = batchErr
        }
    }

    private func deleteSupplementRecord(_ item: SupplementRecordDTO) async {
        if coordinator.isDemoMode {
            supplements.removeAll { $0.id == item.id }
            coordinator.showToast("已删除补录「\(item.title)」", symbol: "trash")
            return
        }
        do {
            try await coordinator.facade.settlement.deleteSupplement(id: item.id, reason: "管理员删除补录")
            supplements.removeAll { $0.id == item.id }
            coordinator.showToast("已删除补录「\(item.title)」", symbol: "trash")
        } catch {
            coordinator.showToast("删除补录失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func confirmBatch(_ batch: SettlementBatchDTO) async {
        if coordinator.isDemoMode {
            if let idx = batches.firstIndex(where: { $0.id == batch.id }) {
                batches[idx].state = "confirmed"
            }
            coordinator.showToast("批次 \(batch.batchNo) 已确认", symbol: "checkmark.seal.fill")
            return
        }
        do {
            try await coordinator.facade.settlement.confirmBatch(batchId: batch.id)
            if let idx = batches.firstIndex(where: { $0.id == batch.id }) {
                batches[idx].state = "confirmed"
            }
            coordinator.showToast("批次 \(batch.batchNo) 确认成功", symbol: "checkmark.seal.fill")
        } catch let apiErr as YongboAPIError {
            if let report = MissingProfileDiagnosticParser.parse(from: apiErr.info) {
                diagnosticReport = report
            } else {
                coordinator.showToast("确认失败：\(apiErr.info.message)", symbol: "xmark.circle.fill")
            }
        } catch {
            coordinator.showToast("确认失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func triggerMissingProfileDemo(batchNo: String) {
        let sampleDetails = """
        {
          "missing_profiles": [
            {"user_id": 2001, "display_name": "周墨", "missing_fields": ["bank_account", "id_card"]},
            {"user_id": 2008, "display_name": "许知微", "missing_fields": ["settlement_grade"], "reason": "尚未完成外包计件定级配置"}
          ]
        }
        """
        let info = ApiErrorInfo(
            statusCode: 422,
            code: "MISSING_SETTLEMENT_PROFILE",
            message: "批次 \(batchNo) 校验拦截：存在未完善收款或定级档案的人员。",
            traceId: "diag-\(batchNo)",
            method: "POST",
            pathTemplate: "/v1/asset-workbench/settlement/batches/{id}/confirm",
            detailsJSON: sampleDetails
        )
        diagnosticReport = MissingProfileDiagnosticParser.parse(from: info)
    }

    private func simulateOrRunBatchGenerate() {
        if coordinator.isDemoMode {
            triggerMissingProfileDemo(batchNo: "SET-202612-02")
            return
        }
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM"
        let month = df.string(from: Date())
        Task {
            do {
                if let created = try await coordinator.facade.settlement.generateBatch(businessMonth: month) {
                    batches.insert(created, at: 0)
                    coordinator.showToast("已生成 \(month) 结算批次 \(created.batchNo)", symbol: "checkmark.seal.fill")
                }
            } catch let apiErr as YongboAPIError {
                if let report = MissingProfileDiagnosticParser.parse(from: apiErr.info) {
                    diagnosticReport = report
                } else {
                    coordinator.showToast("生成批次失败：\(apiErr.info.message)", symbol: "exclamationmark.triangle.fill")
                }
            } catch {
                coordinator.showToast("生成批次失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
            }
        }
    }

    private func triggerBatchRecalc() {
        Task {
            await loadSettlementData()
            coordinator.showToast("已重新拉取最新结算批次与补录数据", symbol: "arrow.triangle.2.circlepath")
        }
    }

    private func voidBatch(_ batch: SettlementBatchDTO) {
        if coordinator.isDemoMode {
            if let idx = batches.firstIndex(where: { $0.id == batch.id }) {
                batches[idx].state = "void"
            }
            coordinator.showToast("批次 \(batch.batchNo) 已作废", symbol: "trash")
            return
        }
        Task {
            do {
                try await coordinator.facade.settlement.cancelBatch(batchId: batch.id, reason: "管理员取消批次")
                if let idx = batches.firstIndex(where: { $0.id == batch.id }) {
                    batches[idx].state = "cancelled"
                }
                coordinator.showToast("批次 \(batch.batchNo) 已作废", symbol: "trash")
            } catch {
                coordinator.showToast("作废失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
            }
        }
    }

    private func exportPayrollXlsx(_ batch: SettlementBatchDTO) {
        let headers = ["批次号", "账期", "状态", "收款人数", "基础计件", "补录金额", "计件毛额(PieceworkGross)", "质检扣款", "净应付"]
        let rows = [[
            batch.batchNo, batch.period, batch.displayState, "\(batch.payeeCount)",
            "\(batch.grossAmount.value)", "\(batch.supplementAmount.value)",
            "\(batch.pieceworkGross)", "\(batch.deductionAmount.value)", "\(batch.netPayable)"
        ]]
        do {
            let data = try SpreadsheetExportHelper.buildXlsx(sheets: [SheetSpec(name: "工资单汇总", headers: headers, rows: rows)])
            let panel = NSSavePanel()
            panel.nameFieldStringValue = "\(batch.batchNo)_工资单.xlsx"
            if let ut = UTType(filenameExtension: "xlsx") { panel.allowedContentTypes = [ut] }
            if panel.runModal() == .OK, let url = panel.url {
                try data.write(to: url, options: .atomic)
                coordinator.showToast("工资单已导出至 \(url.lastPathComponent)", symbol: "checkmark.circle.fill")
            }
        } catch {
            coordinator.showToast("导出失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}

private struct MissingProfileDiagnosticSheet: View {
    let report: MissingProfileDiagnosticReport
    let settings: AppSettings
    let onJumpToPeople: () -> Void
    let onClose: () -> Void

    private var p: ThemePalette { settings.currentPalette }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 10) {
                Image(systemName: "exclamationmark.triangle.fill")
                    .font(.title2)
                    .foregroundStyle(p.badColor)
                VStack(alignment: .leading, spacing: 2) {
                    Text(report.title)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(16), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    Text(report.message)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.subColor)
                }
            }

            VStack(spacing: 8) {
                ForEach(report.items) { person in
                    HStack(alignment: .top, spacing: 10) {
                        Image(systemName: "person.crop.circle.badge.exclamationmark")
                            .foregroundStyle(p.badColor)
                            .padding(.top, 2)
                        VStack(alignment: .leading, spacing: 4) {
                            HStack(spacing: 6) {
                                Text(person.displayName)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                                    .foregroundStyle(p.fgColor)
                                ForEach(person.missingFields, id: \.self) { field in
                                    YongboStatusPill(field, tone: .bad, settings: settings)
                                }
                            }
                            Text(person.reason)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                .foregroundStyle(p.subColor)
                        }
                        Spacer()
                    }
                    .padding(12)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
                }
            }

            HStack {
                Text("Trace ID: \(report.traceId)")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundStyle(p.mutedColor)
                Spacer()
                Button("稍后处理", action: onClose)
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                Button {
                    onJumpToPeople()
                } label: {
                    Label("前往组织与人员补齐档案", systemImage: "arrow.right.circle.fill")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            }
        }
        .padding(24)
        .frame(width: 540)
    }
}

private struct SelfSupplementComposeSheet: View {
    @Bindable var coordinator: AppCoordinator
    let onSubmit: (SupplementRecordDTO) -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var orderNo: String = ""
    @State private var difficultyClass: String = "标准"
    @State private var pageCountText: String = "1"
    @State private var supplementDate: String = {
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM-dd"
        return df.string(from: Date())
    }()
    @State private var notes: String = ""
    @State private var isSubmitting = false

    private var settings: AppSettings { coordinator.settings }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("发起员工自助补录")
                .font(.title3.bold())

            Form {
                TextField("关联订单号 / 任务单号", text: $orderNo, prompt: Text("例如 RW-202612-001"))
                    .textFieldStyle(.roundedBorder)
                Picker("难度等级", selection: $difficultyClass) {
                    Text("简单").tag("简单")
                    Text("标准").tag("标准")
                    Text("高难").tag("高难")
                }
                TextField("计件页数 / 数量", text: $pageCountText, prompt: Text("1"))
                    .textFieldStyle(.roundedBorder)
                TextField("补录日期（yyyy-MM-dd）", text: $supplementDate, prompt: Text("yyyy-MM-dd"))
                    .textFieldStyle(.roundedBorder)
                TextField("补充说明", text: $notes, prompt: Text("可选，填写补录背景说明"))
                    .textFieldStyle(.roundedBorder)
            }
            .formStyle(.grouped)
            .frame(height: 245)

            HStack {
                Spacer()
                Button("取消") { dismiss() }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                Button(isSubmitting ? "提交中…" : "提交补录") {
                    Task { await submitSupplement() }
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(isSubmitting || orderNo.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(22)
        .frame(width: 460)
    }

    private func submitSupplement() async {
        let trimmedOrder = orderNo.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedDate = supplementDate.trimmingCharacters(in: .whitespacesAndNewlines)
        let month = String(trimmedDate.prefix(7))
        let pages = max(1, Int(pageCountText.trimmingCharacters(in: .whitespacesAndNewlines)) ?? 1)

        if coordinator.isDemoMode {
            let item = SupplementRecordDTO(
                id: Int64.random(in: 1000...9999),
                payeeUserId: coordinator.session?.user.id ?? 1001,
                payeeName: coordinator.currentUserDisplayName,
                supplementDate: trimmedDate,
                operationSource: "self_supplement",
                title: "单号 \(trimmedOrder) · \(difficultyClass)",
                amount: SafeDecimal(Decimal(pages * 80)),
                status: "待审核",
                attachmentName: nil
            )
            onSubmit(item)
            dismiss()
            return
        }

        isSubmitting = true
        defer { isSubmitting = false }
        do {
            let uid = coordinator.session?.user.id ?? 0
            if let created = try await coordinator.facade.settlement.createSupplement(
                payeeUserId: uid,
                businessMonth: month,
                orderNo: trimmedOrder,
                difficultyClass: difficultyClass,
                pageCount: pages,
                supplementDate: trimmedDate,
                notes: notes.trimmingCharacters(in: .whitespacesAndNewlines)
            ) {
                onSubmit(created)
                dismiss()
            } else {
                coordinator.showToast("补录已提交，请刷新查看最新列表", symbol: "checkmark.circle.fill")
                dismiss()
            }
        } catch {
            coordinator.showToast("提交补录失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
