import AppKit
import SwiftUI
import UniformTypeIdentifiers
import YongboCore

/// 店铺对账与盈亏升级版（完整对齐 5c267c3 & c0ea9e1）：
/// - 全量分页拉取店铺台账 + 父子行 KPI 准确汇总口径；
/// - 订单成本回退参考（OrderSalesTotal / OrderVerifiedCost / OrderVerifiedGross / OrderCostCoverage）；
/// - 店铺链接盈亏视图（Shop-Listing P&L：OaReconListingRecord → OaReconListingSkuLine 展开明细）；
/// - 原生零依赖多 Sheet `.xlsx` 与 UTF-8 BOM `.csv` 导出。
public struct ReconView: View {
    public enum ReconTab: String, CaseIterable, Identifiable {
        case shopLedger = "店铺台账"
        case listingPnL = "店铺链接 P&L"
        public var id: String { rawValue }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var activeTab: ReconTab = .shopLedger
    @State private var periodDays: Int = 30
    @State private var searchText: String = ""
    @State private var isLoading = false
    @State private var ledgerShops: [OaLedgerShopRecord] = []
    @State private var listings: [OaReconListingRecord] = []
    @State private var expandedShopIds: Set<String> = []
    @State private var expandedListingIds: Set<String> = []

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var filteredShops: [OaLedgerShopRecord] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return ledgerShops }
        return ledgerShops.filter {
            $0.shopName.localizedCaseInsensitiveContains(q) || $0.platform.localizedCaseInsensitiveContains(q)
        }
    }

    private var filteredListings: [OaReconListingRecord] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return listings }
        return listings.filter {
            $0.productName.localizedCaseInsensitiveContains(q)
                || $0.shopItemId.localizedCaseInsensitiveContains(q)
                || $0.shopName.localizedCaseInsensitiveContains(q)
                || $0.skus.contains { $0.sku.localizedCaseInsensitiveContains(q) }
        }
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().overlay(p.lineColor)

            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    kpiSummaryStrip

                    if isLoading {
                        VStack(spacing: 12) {
                            ProgressView("正在全量分页汇总对账与链接 P&L 数据…")
                            RoundedRectangle(cornerRadius: 14)
                                .fill(p.feedColor)
                                .frame(height: 180)
                                .redacted(reason: .placeholder)
                        }
                        .padding(.vertical, 12)
                    } else if activeTab == .shopLedger {
                        shopLedgerSection
                    } else {
                        listingPnLSection
                    }
                }
                .padding(22)
                .animation(.snappy(duration: 0.22), value: activeTab)
            }
        }
        .background(p.bgColor)
        .task(id: "\(periodDays)-\(coordinator.selectedShopId ?? "all")-\(coordinator.isDemoMode)") {
            await loadReconData()
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text("店铺对账与盈亏")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    YongboStatusPill(coordinator.scopeDisplayName, tone: .accent, settings: settings, icon: "storefront")
                }
                Text("全量分页台账、父子行 KPI 校验、订单成本回退参考与店铺链接 P&L 多 Sheet 导出")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Picker("视图", selection: $activeTab) {
                ForEach(ReconTab.allCases) { tab in
                    Text(tab.rawValue).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 220)

            Picker("周期", selection: $periodDays) {
                Text("近 7 天").tag(7)
                Text("近 30 天").tag(30)
                Text("近 90 天").tag(90)
            }
            .labelsHidden()
            .frame(width: 96)

            TextField("筛选店铺 / 链接 / SKU…", text: $searchText)
                .textFieldStyle(.roundedBorder)
                .frame(width: 175)

            Button {
                exportXlsx()
            } label: {
                Label("导出 XLSX", systemImage: "tablecells.badge.ellipsis")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))

            Button {
                exportCsv()
            } label: {
                Label("CSV", systemImage: "square.and.arrow.up")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var kpiSummaryStrip: some View {
        let totalPrimary = filteredShops.reduce(Decimal(0)) { $0 + $1.primaryAmount }
        let totalCost = filteredShops.reduce(Decimal(0)) { acc, shop in
            if let gc = shop.goodsCost {
                return acc + (gc < 0 ? -gc : gc)
            }
            if let oc = shop.orderVerifiedCost {
                return acc + (oc < 0 ? -oc : oc)
            }
            return acc
        }
        let totalProfit = filteredShops.reduce(Decimal(0)) { $0 + ($1.netProfit ?? $1.orderVerifiedGross ?? 0) }
        let totalListingSales = filteredListings.reduce(Decimal(0)) { $0 + $1.salesTotal }

        return LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 14), count: 4), spacing: 14) {
            YongboKpiCard(
                title: "台账实收汇总（父行口径）",
                value: ApiValueHelpers.formatYuan(totalPrimary),
                subtitle: "已合并 \(filteredShops.count.formatted()) 个店铺账期",
                sfSymbol: "scalemass.fill",
                tone: .accent,
                settings: settings
            )
            YongboKpiCard(
                title: "货品 / 订单参考成本",
                value: coordinator.canViewCostData ? ApiValueHelpers.formatYuan(totalCost) : "已脱敏",
                subtitle: coordinator.canViewCostData ? "支出按正数口径汇总，支持订单成本回退" : "无成本查看权限",
                sfSymbol: "shippingbox.fill",
                tone: coordinator.canViewCostData ? .neutral : .gold,
                settings: settings
            )
            YongboKpiCard(
                title: "估算净利 / 核验毛利",
                value: coordinator.canViewCostData ? ApiValueHelpers.formatYuan(totalProfit) : "已脱敏",
                subtitle: coordinator.canViewCostData ? "台账净利优先，缺失时回退订单毛利" : "无成本查看权限",
                sfSymbol: "chart.bar.fill",
                tone: coordinator.canViewCostData ? (totalProfit >= 0 ? .good : .bad) : .gold,
                settings: settings
            )
            YongboKpiCard(
                title: "店铺链接 P&L 销售额",
                value: ApiValueHelpers.formatYuan(totalListingSales),
                subtitle: "共 \(filteredListings.count.formatted()) 个商品链接",
                sfSymbol: "link",
                tone: .accent,
                settings: settings
            )
        }
    }

    private var shopLedgerSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            if filteredShops.isEmpty {
                YongboEmptyStateCard(
                    symbol: "scalemass",
                    title: "暂无店铺对账台账",
                    detail: "当前筛选范围内未找到已生成的店铺对账数据。",
                    settings: settings
                )
            } else {
                ForEach(filteredShops) { shop in
                    let isExpanded = Binding(
                        get: { expandedShopIds.contains(shop.id) },
                        set: { expanded in
                            if expanded { expandedShopIds.insert(shop.id) } else { expandedShopIds.remove(shop.id) }
                        }
                    )

                    DisclosureGroup(isExpanded: isExpanded) {
                        VStack(spacing: 8) {
                            if let refSales = shop.orderSalesTotal, coordinator.canViewCostData {
                                HStack(spacing: 12) {
                                    YongboStatusPill("订单成本回退参考", tone: .gold, settings: settings, icon: "sparkles")
                                    Text("订单额 \(ApiValueHelpers.formatYuan(refSales))")
                                    if let refCost = shop.orderVerifiedCost {
                                        Text("核验成本 \(ApiValueHelpers.formatYuan(refCost))")
                                    }
                                    if let refGross = shop.orderVerifiedGross {
                                        Text("核验毛利 \(ApiValueHelpers.formatYuan(refGross))")
                                    }
                                    if let cov = shop.orderCostCoverage {
                                        Text(String(format: "覆盖率 %.1f%%", NSDecimalNumber(decimal: cov).doubleValue))
                                            .foregroundStyle(cov >= 90 ? p.goodColor : p.goldColor)
                                    }
                                    Spacer()
                                }
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                .foregroundStyle(p.subColor)
                                .padding(10)
                                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8))
                            }

                            ForEach(Array(shop.lines.enumerated()), id: \.offset) { _, line in
                                let hideCost = !coordinator.canViewCostData && OaDataAlertRecord.isCostOrProfitText(line.lineName)
                                HStack {
                                    Text(line.lineName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: line.isSummary ? .semibold : .regular))
                                        .foregroundStyle(line.isSummary ? p.fgColor : p.subColor)
                                        .padding(.leading, line.isSummary ? 0 : 14)
                                    if line.isSummary {
                                        YongboStatusPill("汇总行", tone: .neutral, settings: settings)
                                    }
                                    Spacer()
                                    Text(hideCost ? "已脱敏" : ApiValueHelpers.formatYuan(line.value))
                                        .font(.system(size: settings.scaleUI(12.5), weight: line.isSummary ? .semibold : .regular, design: .rounded))
                                        .foregroundStyle(line.value < 0 ? p.badColor : p.fgColor)
                                }
                                .padding(.vertical, 4)
                                Divider().overlay(p.lineColor.opacity(0.45))
                            }
                        }
                        .padding(.top, 10)
                    } label: {
                        HStack(spacing: 12) {
                            VStack(alignment: .leading, spacing: 2) {
                                HStack(spacing: 8) {
                                    Text(shop.shopName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                                        .foregroundStyle(p.fgColor)
                                    YongboStatusPill(shop.platform, tone: .neutral, settings: settings)
                                    YongboStatusPill(shop.period, tone: .accent, settings: settings)
                                }
                                Text("状态：\(shop.state) · 共 \(shop.lines.count) 条明细科目")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()
                            VStack(alignment: .trailing, spacing: 2) {
                                if shop.primaryAmount == 0, let refSales = shop.orderSalesTotal, refSales > 0 {
                                    Text("订单参考额 \(ApiValueHelpers.formatYuan(refSales))")
                                        .font(.system(size: settings.scaleUI(13.5), weight: .bold, design: .rounded))
                                        .foregroundStyle(p.fgColor)
                                } else {
                                    Text("实收 \(ApiValueHelpers.formatYuan(shop.primaryAmount))")
                                        .font(.system(size: settings.scaleUI(14), weight: .bold, design: .rounded))
                                        .foregroundStyle(p.fgColor)
                                }
                                if coordinator.canViewCostData, let profit = shop.netProfit ?? shop.orderVerifiedGross {
                                    Text("盈亏 \(ApiValueHelpers.formatYuan(profit))")
                                        .font(.system(size: settings.scaleUI(12), weight: .semibold, design: .rounded))
                                        .foregroundStyle(profit >= 0 ? p.goodColor : p.badColor)
                                }
                            }
                        }
                    }
                    .padding(16)
                    .yongboSurface(settings: settings, cornerRadius: 14)
                }
            }
        }
    }

    private var listingPnLSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            if filteredListings.isEmpty {
                YongboEmptyStateCard(
                    symbol: "link",
                    title: "暂无店铺链接盈亏数据",
                    detail: "当前时间范围下尚未汇总到商品链接与 SKU 盈亏记录。",
                    settings: settings
                )
            } else {
                ForEach(filteredListings) { listing in
                    let isExpanded = Binding(
                        get: { expandedListingIds.contains(listing.id) },
                        set: { expanded in
                            if expanded { expandedListingIds.insert(listing.id) } else { expandedListingIds.remove(listing.id) }
                        }
                    )

                    DisclosureGroup(isExpanded: isExpanded) {
                        VStack(spacing: 6) {
                            HStack {
                                Text("SKU 编码").frame(width: 140, alignment: .leading)
                                Text("规格名称").frame(maxWidth: .infinity, alignment: .leading)
                                Text("销量").frame(width: 60, alignment: .trailing)
                                Text("销售额").frame(width: 96, alignment: .trailing)
                                if coordinator.canViewCostData {
                                    Text("核验成本").frame(width: 96, alignment: .trailing)
                                    Text("核验毛利").frame(width: 96, alignment: .trailing)
                                }
                                Text("覆盖率").frame(width: 68, alignment: .trailing)
                            }
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11), weight: .semibold))
                            .foregroundStyle(p.mutedColor)
                            .padding(.vertical, 6)

                            ForEach(listing.skus) { sku in
                                HStack {
                                    Text(sku.sku)
                                        .font(.system(size: settings.scaleUI(11.5), weight: .medium, design: .monospaced))
                                        .frame(width: 140, alignment: .leading)
                                    Text(sku.productName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                        .lineLimit(1)
                                        .frame(maxWidth: .infinity, alignment: .leading)
                                    Text("\(sku.quantity)")
                                        .frame(width: 60, alignment: .trailing)
                                    Text(ApiValueHelpers.formatYuan(sku.salesTotal))
                                        .frame(width: 96, alignment: .trailing)
                                    if coordinator.canViewCostData {
                                        Text(ApiValueHelpers.formatYuan(sku.verifiedCost))
                                            .frame(width: 96, alignment: .trailing)
                                        Text(ApiValueHelpers.formatYuan(sku.verifiedGross))
                                            .foregroundStyle(sku.verifiedGross >= 0 ? p.goodColor : p.badColor)
                                            .frame(width: 96, alignment: .trailing)
                                    }
                                    Text(String(format: "%.0f%%", NSDecimalNumber(decimal: sku.costCoverage).doubleValue))
                                        .foregroundStyle(sku.missingCostLines > 0 ? p.goldColor : p.goodColor)
                                        .frame(width: 68, alignment: .trailing)
                                }
                                .font(.system(size: settings.scaleUI(12), design: .rounded))
                                .foregroundStyle(p.fgColor)
                                .padding(.vertical, 5)
                                Divider().overlay(p.lineColor.opacity(0.45))
                            }
                        }
                        .padding(.top, 10)
                    } label: {
                        HStack(spacing: 12) {
                            VStack(alignment: .leading, spacing: 3) {
                                HStack(spacing: 8) {
                                    Text(listing.productName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                                        .foregroundStyle(p.fgColor)
                                        .lineLimit(1)
                                    YongboStatusPill(listing.shopName, tone: .neutral, settings: settings)
                                    if listing.missingCostLines > 0 {
                                        YongboStatusPill("缺成本 \(listing.missingCostLines) 行", tone: .gold, settings: settings)
                                    }
                                }
                                Text("链接 ID：\(listing.shopItemId) · \(listing.skus.count) 个 SKU · 销量 \(listing.quantity) 件")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()
                            VStack(alignment: .trailing, spacing: 2) {
                                Text(ApiValueHelpers.formatYuan(listing.salesTotal))
                                    .font(.system(size: settings.scaleUI(14), weight: .bold, design: .rounded))
                                    .foregroundStyle(p.fgColor)
                                if coordinator.canViewCostData {
                                    Text("毛利 \(ApiValueHelpers.formatYuan(listing.verifiedGross)) · 覆盖 \(String(format: "%.0f%%", NSDecimalNumber(decimal: listing.costCoverage).doubleValue))")
                                        .font(.system(size: settings.scaleUI(11.5), weight: .medium, design: .rounded))
                                        .foregroundStyle(listing.verifiedGross >= 0 ? p.goodColor : p.badColor)
                                }
                            }
                        }
                    }
                    .padding(16)
                    .yongboSurface(settings: settings, cornerRadius: 14)
                }
            }
        }
    }

    private func loadReconData() async {
        if coordinator.isDemoMode {
            let demoLedgerRows: [OaOrderLedgerRowDTO] = [
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "实收营业额", amount: SafeDecimal(148620), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "履约与推广扣费", amount: SafeDecimal(-22410), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "商品成本", amount: SafeDecimal(-51200), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "净利润", amount: SafeDecimal(75010), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-102"), shopName: "花间设计店", platform: "淘宝", period: "2026-12", state: "核对中", lineName: "实收营业额", amount: SafeDecimal(86400), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-102"), shopName: "花间设计店", platform: "淘宝", period: "2026-12", state: "核对中", lineName: "履约与推广扣费", amount: SafeDecimal(-11200), isSummary: true),
                OaOrderLedgerRowDTO(shopIdRaw: .string("S-102"), shopName: "花间设计店", platform: "淘宝", period: "2026-12", state: "核对中", lineName: "净利润", amount: SafeDecimal(44120), isSummary: true)
            ]
            let demoSummary: [OaOrderSummaryRowDTO] = [
                OaOrderSummaryRowDTO(day: "2026-12-10", shopIdRaw: .string("S-101"), platform: "天猫", orderCount: SafeDecimal(210), payableAmount: SafeDecimal(148620), itemPayVerifiedTotal: SafeDecimal(139400), costVerifiedTotal: SafeDecimal(49800), verifiedGross: SafeDecimal(89600)),
                OaOrderSummaryRowDTO(day: "2026-12-10", shopIdRaw: .string("S-102"), platform: "淘宝", orderCount: SafeDecimal(132), payableAmount: SafeDecimal(86400), itemPayVerifiedTotal: SafeDecimal(76000), costVerifiedTotal: SafeDecimal(29100), verifiedGross: SafeDecimal(46900))
            ]
            let demoProducts: [OaOrderProductRowDTO] = [
                OaOrderProductRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", shopItemId: "TM-892011", sku: "SY-POSTER-80X100", productName: "山野集市春季主视觉精装海报", quantity: 142, salesTotal: SafeDecimal(54800), verifiedSalesTotal: SafeDecimal(54800), verifiedCost: SafeDecimal(18200), verifiedGross: SafeDecimal(36600), missingCostLines: 0),
                OaOrderProductRowDTO(shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", shopItemId: "TM-892011", sku: "SY-POSTER-60X80", productName: "山野集市春季主视觉精装海报", quantity: 96, salesTotal: SafeDecimal(28400), verifiedSalesTotal: SafeDecimal(24100), verifiedCost: SafeDecimal(8900), verifiedGross: SafeDecimal(15200), missingCostLines: 3),
                OaOrderProductRowDTO(shopIdRaw: .string("S-102"), shopName: "花间设计店", platform: "淘宝", shopItemId: "TB-774102", sku: "HJ-WED-KT01", productName: "花间来信定制婚礼迎宾牌", quantity: 68, salesTotal: SafeDecimal(46200), verifiedSalesTotal: SafeDecimal(46200), verifiedCost: SafeDecimal(15400), verifiedGross: SafeDecimal(30800), missingCostLines: 0)
            ]

            let selected = coordinator.selectedShopId
            ledgerShops = ReconAggregator.buildShopLedger(
                rows: demoLedgerRows.filter { selected == nil || $0.shopId == selected },
                orderSummaryRows: demoSummary.filter { selected == nil || $0.shopId == selected }
            )
            listings = ReconAggregator.buildListingPnL(
                rows: demoProducts.filter { selected == nil || $0.shopId == selected }
            )
            if let firstShop = ledgerShops.first { expandedShopIds.insert(firstShop.id) }
            if let firstListing = listings.first { expandedListingIds.insert(firstListing.id) }
            return
        }

        isLoading = true
        defer { isLoading = false }
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM-dd"
        let end = Date()
        let start = Calendar.current.date(byAdding: .day, value: -periodDays, to: end) ?? end
        let from = df.string(from: start)
        let to = df.string(from: end)

        do {
            async let ledgerRows = coordinator.facade.dashboard.fetchAllOrderLedger(from: from, to: to, shopId: coordinator.selectedShopId)
            async let summaryRes = coordinator.facade.dashboard.listOrderSummary(from: from, to: to, shopId: coordinator.selectedShopId)
            async let productsRes = coordinator.facade.dashboard.listOrderProducts(from: from, to: to, shopId: coordinator.selectedShopId)

            let (lRows, sRes, pRes) = try await (ledgerRows, summaryRes, productsRes)
            let lookup = coordinator.shopLookup
            ledgerShops = ReconAggregator.buildShopLedger(rows: lRows, orderSummaryRows: sRes.rows, shopLookup: lookup)
            listings = ReconAggregator.buildListingPnL(rows: pRes.rows, shopLookup: lookup)
        } catch {
            coordinator.showToast("对账数据拉取失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func exportXlsx() {
        let shopHeaders = coordinator.canViewCostData
            ? ["店铺", "平台", "账期", "状态", "实收汇总", "货品/参考成本", "盈亏/核验毛利", "成本覆盖率(%)"]
            : ["店铺", "平台", "账期", "状态", "实收汇总"]

        let shopRows = filteredShops.map { s -> [String] in
            if coordinator.canViewCostData {
                let cost = s.goodsCost ?? s.orderVerifiedCost ?? 0
                let profit = s.netProfit ?? s.orderVerifiedGross ?? 0
                let cov = s.orderCostCoverage.map { String(format: "%.1f", NSDecimalNumber(decimal: $0).doubleValue) } ?? ""
                return [s.shopName, s.platform, s.period, s.state, "\(s.primaryAmount)", "\(cost)", "\(profit)", cov]
            }
            return [s.shopName, s.platform, s.period, s.state, "\(s.primaryAmount)"]
        }

        let listingHeaders = coordinator.canViewCostData
            ? ["店铺", "链接ID", "商品名称", "销量", "销售额", "核验成本", "核验毛利", "覆盖率(%)", "缺成本行数"]
            : ["店铺", "链接ID", "商品名称", "销量", "销售额"]

        let listingRows = filteredListings.map { l -> [String] in
            if coordinator.canViewCostData {
                return [l.shopName, l.shopItemId, l.productName, "\(l.quantity)", "\(l.salesTotal)", "\(l.verifiedCost)", "\(l.verifiedGross)", String(format: "%.1f", NSDecimalNumber(decimal: l.costCoverage).doubleValue), "\(l.missingCostLines)"]
            }
            return [l.shopName, l.shopItemId, l.productName, "\(l.quantity)", "\(l.salesTotal)"]
        }

        do {
            let data = try SpreadsheetExportHelper.buildXlsx(sheets: [
                SheetSpec(name: "店铺对账台账", headers: shopHeaders, rows: shopRows),
                SheetSpec(name: "店铺链接P&L", headers: listingHeaders, rows: listingRows)
            ])
            presentSavePanel(defaultName: "永箔对账与链接PnL.xlsx", data: data, ext: "xlsx")
        } catch {
            coordinator.showToast("导出失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func exportCsv() {
        let headers = ["店铺", "链接ID", "商品名称", "销量", "销售额"]
        let rows = filteredListings.map { [$0.shopName, $0.shopItemId, $0.productName, "\($0.quantity)", "\($0.salesTotal)"] }
        let data = SpreadsheetExportHelper.buildCsvUtf8Bom(headers: headers, rows: rows)
        presentSavePanel(defaultName: "永箔店铺链接PnL.csv", data: data, ext: "csv")
    }

    private func presentSavePanel(defaultName: String, data: Data, ext: String) {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = defaultName
        panel.canCreateDirectories = true
        if let utType = UTType(filenameExtension: ext) {
            panel.allowedContentTypes = [utType]
        }
        if panel.runModal() == .OK, let url = panel.url {
            do {
                try data.write(to: url, options: .atomic)
                coordinator.showToast("已导出至 \(url.lastPathComponent)", symbol: "checkmark.circle.fill")
            } catch {
                coordinator.showToast("写入文件失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
            }
        }
    }
}
