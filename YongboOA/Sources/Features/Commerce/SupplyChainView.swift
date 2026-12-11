import SwiftUI
import YongboCore

/// 供应链 360° 全景工作台（OaModule.goods，覆盖 12 个 /oa-api/scm/* 视图 + 右侧实时详情检查器）。
public struct SupplyChainView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var activeSection: ScmSection = .skus
    @State private var searchQuery: String = ""
    @State private var isLoading = false
    @State private var skuRows: [ScmSku360RowDTO] = []
    @State private var genericRows: [ScmGenericRowDTO] = []
    @State private var selectedSku: ScmSku360RowDTO?
    @State private var selectedGeneric: ScmGenericRowDTO?
    @State private var skuWarehouses: [ScmGenericRowDTO] = []
    @State private var skuBom: [ScmGenericRowDTO] = []
    @State private var skuCombos: [ScmGenericRowDTO] = []
    @State private var skuOpenPOs: [ScmGenericRowDTO] = []
    @State private var isLoadingSkuDetail = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            sectionRibbon
            Divider().overlay(p.lineColor)

            HStack(spacing: 0) {
                mainDataPane
                    .frame(maxWidth: .infinity, maxHeight: .infinity)

                Rectangle().fill(p.lineColor).frame(width: 1)

                inspectorPane
                    .frame(width: 348)
                    .frame(maxHeight: .infinity)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(p.bgColor)
        .onAppear {
            if let pending = coordinator.pendingScmSection {
                activeSection = pending
                coordinator.pendingScmSection = nil
            }
        }
        .onChange(of: coordinator.pendingScmSection) { _, newValue in
            if let newValue {
                activeSection = newValue
                coordinator.pendingScmSection = nil
            }
        }
        .task(id: "\(activeSection.rawValue)-\(coordinator.selectedShopId ?? "all")-\(coordinator.isDemoMode)") {
            await loadSection()
        }
        .task(id: "\(selectedSku?.sku ?? "")-\(coordinator.isDemoMode)") {
            guard !coordinator.isDemoMode, let sku = selectedSku?.sku, !sku.isEmpty else {
                skuWarehouses = []
                skuBom = []
                skuCombos = []
                skuOpenPOs = []
                return
            }
            isLoadingSkuDetail = true
            let bundle = await coordinator.facade.scm.getSkuInspectorDetails(sku: sku)
            skuWarehouses = bundle.warehouses
            skuBom = bundle.bom
            skuCombos = bundle.combinations
            skuOpenPOs = bundle.openPOs
            isLoadingSkuDetail = false
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text("供应链与库存 360°")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    YongboStatusPill("12 视图全景", tone: .accent, settings: settings, icon: "shippingbox.fill")
                }
                Text("覆盖 SKU 库存、缺货瓶颈、供应商、采购在途、BOM 拆解、组合装与商品链接映射")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            TextField("搜索 SKU / 品名 / 采购单 / 供应商…", text: $searchQuery)
                .textFieldStyle(.roundedBorder)
                .frame(width: 220)
                .onSubmit { Task { await loadSection() } }

            Button {
                Task { await loadSection() }
            } label: {
                Label(isLoading ? "同步中…" : "查询", systemImage: "arrow.clockwise")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            .disabled(isLoading)
        }
        .padding(.horizontal, 22)
        .padding(.top, 14)
        .padding(.bottom, 10)
    }

    private var sectionRibbon: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(ScmSection.topLevelTabs) { section in
                    let selected = activeSection == section
                    Button {
                        withAnimation(.snappy(duration: 0.18)) {
                            activeSection = section
                        }
                    } label: {
                        Label(section.title, systemImage: section.sfSymbol)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: selected ? .semibold : .regular))
                            .foregroundStyle(selected ? p.accentColor : p.subColor)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 6)
                            .background(selected ? p.accentSoftColor : p.feedColor, in: Capsule())
                            .overlay(Capsule().strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.2 : 0.75))
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 22)
            .padding(.bottom, 10)
        }
    }

    private var mainDataPane: some View {
        VStack(spacing: 14) {
            if activeSection == .skus {
                skuOverviewList
            } else {
                genericSectionList
            }
        }
        .padding(18)
    }

    private var skuOverviewList: some View {
        VStack(spacing: 12) {
            let bottleneckCount = skuRows.filter { $0.isUrgentRisk }.count
            let totalAvail = skuRows.reduce(Int64(0)) { $0 + $1.availableQty }
            let totalOnOrder = skuRows.reduce(Int64(0)) { $0 + $1.onOrderQty }

            LazyVGrid(columns: [GridItem(.adaptive(minimum: 160), spacing: 10)], spacing: 10) {
                YongboKpiCard(title: "SKU 总数", value: skuRows.count.formatted(), subtitle: "当前检索结果", sfSymbol: "cube.box", tone: .accent, settings: settings)
                YongboKpiCard(title: "可用现货", value: totalAvail.formatted(), subtitle: "全仓可售库存", sfSymbol: "checkmark.circle", tone: .good, settings: settings)
                YongboKpiCard(title: "在途采购", value: totalOnOrder.formatted(), subtitle: "待入库采购数量", sfSymbol: "shippingbox", tone: .neutral, settings: settings)
                YongboKpiCard(title: "风险预警", value: bottleneckCount.formatted(), subtitle: "急补 / 催单 / 跨仓调拨", sfSymbol: "exclamationmark.triangle.fill", tone: bottleneckCount > 0 ? .bad : .good, settings: settings)
            }

            VStack(spacing: 0) {
                HStack {
                    Text("SKU / 品名").frame(maxWidth: .infinity, alignment: .leading)
                    Text("可用").frame(width: 64, alignment: .trailing)
                    Text("在途").frame(width: 64, alignment: .trailing)
                    Text("可售天数").frame(width: 72, alignment: .trailing)
                    if coordinator.canViewCostData {
                        Text("单价成本").frame(width: 82, alignment: .trailing)
                    }
                    Text("状态").frame(width: 72, alignment: .center)
                }
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
                .foregroundStyle(p.mutedColor)
                .padding(.horizontal, 14)
                .padding(.vertical, 9)
                .background(p.feedColor)

                Divider().overlay(p.lineColor)

                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(skuRows) { row in
                            let selected = selectedSku?.id == row.id
                            let lowStock = row.isUrgentRisk
                            Button {
                                selectedSku = row
                            } label: {
                                HStack {
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(row.sku)
                                            .font(.system(size: settings.scaleUI(12.5), weight: .semibold, design: .monospaced))
                                            .foregroundStyle(p.fgColor)
                                        Text("\(row.name)\(row.supplierName.isEmpty ? "" : " · \(row.supplierName)")")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                            .foregroundStyle(p.mutedColor)
                                            .lineLimit(1)
                                    }
                                    .frame(maxWidth: .infinity, alignment: .leading)

                                    Text(row.availableQty.formatted())
                                        .foregroundStyle(lowStock ? p.badColor : p.fgColor)
                                        .frame(width: 64, alignment: .trailing)

                                    Text(row.onOrderQty.formatted())
                                        .foregroundStyle(p.subColor)
                                        .frame(width: 64, alignment: .trailing)

                                    let rawDays = NSDecimalNumber(decimal: row.daysOfSupply.value).doubleValue
                                    let safeDays = rawDays.isNaN || rawDays <= 0 ? 0.0 : rawDays
                                    Text(safeDays > 0 ? String(format: "%.0f 天", safeDays) : "—")
                                        .foregroundStyle(safeDays > 0 && safeDays < 10 ? p.badColor : p.fgColor)
                                        .frame(width: 72, alignment: .trailing)

                                    if coordinator.canViewCostData {
                                        Text(ApiValueHelpers.formatYuan(row.unitCost.value))
                                            .foregroundStyle(p.subColor)
                                            .frame(width: 82, alignment: .trailing)
                                    }

                                    YongboStatusPill(
                                        row.actionTagLabel,
                                        tone: scmTagTone(row.actionTagToneKey),
                                        settings: settings
                                    )
                                    .frame(width: 86)
                                }
                                .font(.system(size: settings.scaleUI(12), design: .rounded))
                                .padding(.horizontal, 14)
                                .padding(.vertical, 10)
                                .background(selected ? p.accentSoftColor : Color.clear)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            Divider().overlay(p.lineColor.opacity(0.5))
                        }
                    }
                }
            }
            .yongboSurface(settings: settings, cornerRadius: 14)
            .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        }
    }

    private var genericSectionList: some View {
        VStack(spacing: 0) {
            HStack {
                Text("\(activeSection.title)明细")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Text("共 \(genericRows.count) 条")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)
            .background(p.feedColor)

            Divider().overlay(p.lineColor)

            if genericRows.isEmpty {
                YongboEmptyStateCard(
                    symbol: activeSection.sfSymbol,
                    title: "暂无\(activeSection.title)数据",
                    detail: "可尝试更换搜索词或切换上方其他供应链视图。",
                    settings: settings
                )
                .padding(20)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(genericRows) { row in
                            let selected = selectedGeneric?.id == row.id
                            Button {
                                selectedGeneric = row
                            } label: {
                                HStack(spacing: 12) {
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(row.primary)
                                            .font(.system(size: settings.scaleUI(12.5), weight: .semibold, design: .monospaced))
                                            .foregroundStyle(p.fgColor)
                                        if !row.secondary.isEmpty {
                                            Text(row.secondary)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                                .foregroundStyle(p.mutedColor)
                                                .lineLimit(1)
                                        }
                                    }
                                    Spacer()
                                    if !row.metricLeft.isEmpty {
                                        Text(row.metricLeft)
                                            .font(.system(size: settings.scaleUI(12), weight: .medium, design: .rounded))
                                            .foregroundStyle(p.fgColor)
                                    }
                                    if !row.metricRight.isEmpty {
                                        Text(row.metricRight)
                                            .font(.system(size: settings.scaleUI(12), design: .rounded))
                                            .foregroundStyle(p.subColor)
                                    }
                                    YongboStatusPill(row.status, tone: row.status.contains("缺") || row.status.contains("紧") ? .bad : .neutral, settings: settings)
                                }
                                .padding(.horizontal, 14)
                                .padding(.vertical, 10)
                                .background(selected ? p.accentSoftColor : Color.clear)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            Divider().overlay(p.lineColor.opacity(0.5))
                        }
                    }
                }
            }
        }
        .yongboSurface(settings: settings, cornerRadius: 14)
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
    }

    private var inspectorPane: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack {
                    Label("实时详情检查器", systemImage: "sidebar.right")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    Spacer()
                }

                if activeSection == .skus, let sku = selectedSku {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(sku.name)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15), weight: .semibold))
                            .foregroundStyle(p.fgColor)
                        Text(sku.sku)
                            .font(.system(size: settings.scaleUI(12), design: .monospaced))
                            .foregroundStyle(p.accentColor)
                    }

                    VStack(spacing: 8) {
                        kv("品 类", sku.category.isEmpty ? "标准物料" : sku.category)
                        kv("主力供应商", sku.supplierName.isEmpty ? "—" : sku.supplierName)
                        kv("可用库存", "\(sku.availableQty)")
                        kv("安全库存线", "\(sku.safetyStock)")
                        kv("在途采购", "\(sku.onOrderQty)")
                        kv("日均消耗", "\(sku.avgDailySales.value)")
                        kv("预计可售天数", String(format: "%.1f 天", NSDecimalNumber(decimal: sku.daysOfSupply.value).doubleValue))
                        if coordinator.canViewCostData {
                            kv("采购单价", ApiValueHelpers.formatYuan(sku.unitCost.value))
                        }
                    }
                    .padding(14)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))

                    if sku.isUrgentRisk {
                        HStack(alignment: .top, spacing: 8) {
                            Image(systemName: "exclamationmark.triangle.fill")
                                .foregroundStyle(p.badColor)
                            Text("当前 SKU 处于「\(sku.actionTagLabel)」状态，建议优先核对在途采购或跨仓调拨。")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                .foregroundStyle(p.badColor)
                        }
                        .padding(12)
                        .background(p.badBgColor, in: RoundedRectangle(cornerRadius: 10))
                    }

                    if isLoadingSkuDetail {
                        ProgressView("正在加载分仓、BOM 与在途 PO…")
                            .controlSize(.small)
                    } else {
                        if !skuWarehouses.isEmpty {
                            inspectorSubList("多仓库存分布（\(skuWarehouses.count)）", rows: skuWarehouses)
                        }
                        if !skuOpenPOs.isEmpty {
                            inspectorSubList("在途采购单（\(skuOpenPOs.count)）", rows: skuOpenPOs)
                        }
                        if !skuBom.isEmpty {
                            inspectorSubList("材料包 BOM（\(skuBom.count)）", rows: skuBom)
                        }
                        if !skuCombos.isEmpty {
                            inspectorSubList("关联组合装（\(skuCombos.count)）", rows: skuCombos)
                        }
                    }
                } else if let generic = selectedGeneric {
                    Text(generic.primary)
                        .font(.system(size: settings.scaleUI(14), weight: .bold, design: .monospaced))
                        .foregroundStyle(p.fgColor)
                    if !generic.secondary.isEmpty {
                        Text(generic.secondary)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                            .foregroundStyle(p.subColor)
                    }
                    VStack(spacing: 6) {
                        ForEach(generic.rawFields.keys.sorted(), id: \.self) { key in
                            if coordinator.canViewCostData || !OaDataAlertRecord.isCostOrProfitText(key) {
                                kv(key, generic.rawFields[key] ?? "")
                            }
                        }
                    }
                    .padding(14)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))
                } else {
                    Text("在左侧列表选择任意条目查看多维库存、BOM 与供应商字段。")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(p.mutedColor)
                }
            }
            .padding(18)
        }
        .background(p.cardColor)
    }

    private func inspectorSubList(_ title: String, rows: [ScmGenericRowDTO]) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .semibold))
                .foregroundStyle(p.subColor)
            ForEach(rows.prefix(8)) { r in
                HStack {
                    Text(r.primary)
                        .font(.system(size: settings.scaleUI(11.5), weight: .medium, design: .monospaced))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                    Spacer()
                    if !r.metricLeft.isEmpty {
                        Text(r.metricLeft)
                            .font(.system(size: settings.scaleUI(11.5), design: .rounded))
                            .foregroundStyle(p.subColor)
                    }
                }
            }
        }
        .padding(12)
        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
    }

    private func scmTagTone(_ key: String) -> SemanticTone {
        switch key {
        case "bad": .bad
        case "gold": .gold
        case "good": .good
        case "accent": .accent
        default: .neutral
        }
    }

    private func kv(_ k: String, _ v: String) -> some View {
        HStack {
            Text(k)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                .foregroundStyle(p.mutedColor)
            Spacer()
            Text(v)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                .foregroundStyle(p.fgColor)
                .textSelection(.enabled)
        }
    }

    private func loadSection() async {
        if coordinator.isDemoMode {
            let demoSkus: [ScmSku360RowDTO] = [
                ScmSku360RowDTO(sku: "MAT-PAPER-300G", name: "300g 艺术棉纸（60×80）", category: "特种纸材", supplierName: "杭州永昌纸业", availableQty: 42, onOrderQty: 300, safetyStock: 100, avgDailySales: SafeDecimal(14), daysOfSupply: SafeDecimal(3), unitCost: SafeDecimal(12.5), riskLevel: "high"),
                ScmSku360RowDTO(sku: "FRAME-WOOD-80100", name: "北美黑胡桃实木框 80×100", category: "画框耗材", supplierName: "湖州木艺工坊", availableQty: 186, onOrderQty: 80, safetyStock: 60, avgDailySales: SafeDecimal(9), daysOfSupply: SafeDecimal(20.6), unitCost: SafeDecimal(68.0), riskLevel: "normal"),
                ScmSku360RowDTO(sku: "KT-BOARD-5MM", name: "5mm 高密度哑光 KT 板", category: "展示耗材", supplierName: "嘉兴印务供应", availableQty: 520, onOrderQty: 0, safetyStock: 150, avgDailySales: SafeDecimal(24), daysOfSupply: SafeDecimal(21.7), unitCost: SafeDecimal(8.4), riskLevel: "normal"),
                ScmSku360RowDTO(sku: "PKG-TUBE-80", name: "加厚防压海报纸筒 80cm", category: "包材", supplierName: "义乌迅达包装", availableQty: 68, onOrderQty: 200, safetyStock: 120, avgDailySales: SafeDecimal(18), daysOfSupply: SafeDecimal(3.8), unitCost: SafeDecimal(3.2), riskLevel: "high")
            ]
            let q = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines)
            skuRows = demoSkus.filter { q.isEmpty || $0.sku.localizedCaseInsensitiveContains(q) || $0.name.localizedCaseInsensitiveContains(q) }
            selectedSku = skuRows.first

            genericRows = [
                ScmGenericRowDTO(primary: "PO-20261209-014", secondary: "杭州永昌纸业 · 300g 艺术棉纸", metricLeft: "300 张", metricRight: "¥3,750.00", status: "在途待收", rawFields: ["po_no": "PO-20261209-014", "supplier": "杭州永昌纸业", "eta": "2026-12-12", "qty": "300"]),
                ScmGenericRowDTO(primary: "PO-20261208-009", secondary: "湖州木艺工坊 · 实木画框", metricLeft: "80 套", metricRight: "¥5,440.00", status: "已部分入库", rawFields: ["po_no": "PO-20261208-009", "supplier": "湖州木艺工坊", "eta": "2026-12-11", "qty": "80"])
            ]
            selectedGeneric = genericRows.first
            return
        }

        isLoading = true
        defer { isLoading = false }
        let q = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            if activeSection == .skus {
                let res = try await coordinator.facade.scm.listSkus(query: q.isEmpty ? nil : q)
                skuRows = res.rows
                selectedSku = skuRows.first
            } else {
                genericRows = try await coordinator.facade.scm.listGenericSection(
                    activeSection,
                    query: q.isEmpty ? nil : q,
                    shopId: coordinator.selectedShopId,
                    sku: selectedSku?.sku
                )
                selectedGeneric = genericRows.first
            }
        } catch {
            coordinator.showToast("供应链数据加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }
}
