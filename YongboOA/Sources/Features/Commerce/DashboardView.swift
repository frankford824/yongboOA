import Charts
import SwiftUI
import YongboCore

private struct DailyTrendPoint: Identifiable, Equatable {
    let day: String
    let sales: Double
    let gross: Double
    let orders: Int
    var id: String { day }
}

/// 经营看板（OaModule.dash）：原生 Swift Charts 营收/毛利趋势 + 店铺排行对比 + 成本权限脱敏。
public struct DashboardView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var rangeDays: Int = 14
    @State private var isLoading = false
    @State private var trendPoints: [DailyTrendPoint] = []
    @State private var rankings: [OaOrderRankingRowDTO] = []

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                HStack(alignment: .center) {
                    HStack(spacing: 10) {
                        Text("经营看板")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(20), weight: .bold))
                            .foregroundStyle(p.fgColor)
                        YongboStatusPill(coordinator.scopeDisplayName, tone: .neutral, settings: settings, icon: "storefront")
                    }
                    Spacer()
                    Picker("周期", selection: $rangeDays) {
                        Text("近 7 天").tag(7)
                        Text("近 14 天").tag(14)
                        Text("近 30 天").tag(30)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .frame(width: 210)
                }

                kpiRow
                salesTrendChartCard
                shopRankingCard
            }
            .padding(24)
        }
        .background(p.bgColor)
        .task(id: "\(rangeDays)-\(coordinator.selectedShopId ?? "all")-\(coordinator.isDemoMode)") {
            await loadDashboard()
        }
    }

    private var kpiRow: some View {
        let totalSales = trendPoints.reduce(0.0) { $0 + $1.sales }
        let totalGross = trendPoints.reduce(0.0) { $0 + $1.gross }
        let totalOrders = trendPoints.reduce(0) { $0 + $1.orders }
        let avgOrder = totalOrders > 0 ? totalSales / Double(totalOrders) : 0

        return LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 14), count: 4), spacing: 14) {
            YongboKpiCard(
                title: "周期总销售额",
                value: ApiValueHelpers.formatYuan(Decimal(totalSales)),
                subtitle: "近 \(rangeDays) 天累计实付",
                sfSymbol: "yensign.circle.fill",
                tone: .accent,
                settings: settings
            )
            YongboKpiCard(
                title: "累计订单量",
                value: "\(totalOrders.formatted()) 单",
                subtitle: "客单价 \(ApiValueHelpers.formatYuan(Decimal(avgOrder)))",
                sfSymbol: "bag.fill",
                tone: .good,
                settings: settings
            )
            YongboKpiCard(
                title: "核验毛利总额",
                value: coordinator.canViewCostData ? ApiValueHelpers.formatYuan(Decimal(totalGross)) : "已脱敏",
                subtitle: coordinator.canViewCostData ? String(format: "毛利率 %.1f%%", totalSales > 0 ? (totalGross / totalSales * 100) : 0) : "需开启成本可见权限",
                sfSymbol: "chart.line.uptrend.xyaxis",
                tone: coordinator.canViewCostData ? .good : .gold,
                settings: settings
            )
            YongboKpiCard(
                title: "活跃店铺数",
                value: "\(rankings.count)",
                subtitle: "按销售额降序排名",
                sfSymbol: "storefront.fill",
                tone: .neutral,
                settings: settings
            )
        }
    }

    private var salesTrendChartCard: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("每日营收与毛利走势")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                if isLoading {
                    ProgressView().controlSize(.small)
                }
            }

            if trendPoints.isEmpty {
                YongboEmptyStateCard(
                    symbol: "chart.xyaxis.line",
                    title: "暂无趋势数据",
                    detail: "选定周期内未查询到订单统计记录。",
                    settings: settings
                )
            } else {
                Chart {
                    ForEach(trendPoints) { pt in
                        AreaMark(
                            x: .value("日期", pt.day),
                            y: .value("金额", pt.sales),
                            series: .value("指标", "销售额")
                        )
                        .foregroundStyle(
                            LinearGradient(
                                colors: [p.accentColor.opacity(0.24), p.accentColor.opacity(0.02)],
                                startPoint: .top,
                                endPoint: .bottom
                            )
                        )
                        .interpolationMethod(.catmullRom)

                        LineMark(
                            x: .value("日期", pt.day),
                            y: .value("金额", pt.sales),
                            series: .value("指标", "销售额")
                        )
                        .foregroundStyle(p.accentColor)
                        .lineStyle(StrokeStyle(lineWidth: 2.4))
                        .interpolationMethod(.catmullRom)

                        if coordinator.canViewCostData {
                            LineMark(
                                x: .value("日期", pt.day),
                                y: .value("金额", pt.gross),
                                series: .value("指标", "核验毛利")
                            )
                            .foregroundStyle(p.goodColor)
                            .lineStyle(StrokeStyle(lineWidth: 2.0, dash: [5, 4]))
                            .interpolationMethod(.catmullRom)
                        }
                    }
                }
                .chartYAxis {
                    AxisMarks(position: .leading)
                }
                .frame(height: 250)
            }
        }
        .padding(18)
        .yongboSurface(settings: settings, cornerRadius: 16)
    }

    private var shopRankingCard: some View {
        let topRows = Array(rankings.prefix(12))
        let maxVal = max(topRows.map { NSDecimalNumber(decimal: $0.payableAmount.value).doubleValue }.max() ?? 1, 1)

        return VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("店铺销售排行")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                if !topRows.isEmpty {
                    Text("Top \(topRows.count)")
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(p.mutedColor)
                }
            }

            if topRows.isEmpty {
                Text("暂无店铺排行记录。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
            } else {
                LazyVStack(spacing: 10) {
                    ForEach(Array(topRows.enumerated()), id: \.element.id) { index, row in
                        let val = NSDecimalNumber(decimal: row.payableAmount.value).doubleValue
                        let ratio = min(max(val / maxVal, 0.04), 1.0)
                        HStack(spacing: 12) {
                            Text("\(index + 1)")
                                .font(.system(size: 11, weight: .semibold, design: .monospaced))
                                .foregroundStyle(index < 3 ? p.accentColor : p.mutedColor)
                                .frame(width: 20, alignment: .trailing)

                            HStack(spacing: 6) {
                                Text(row.name)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: index < 3 ? .semibold : .regular))
                                    .foregroundStyle(p.fgColor)
                                    .lineLimit(1)
                                    .truncationMode(.tail)
                                if !row.platform.isEmpty && row.platform != "平台" {
                                    Text(row.platform)
                                        .font(MacFontCatalog.font(settings.font, size: 10))
                                        .foregroundStyle(p.mutedColor)
                                        .padding(.horizontal, 5)
                                        .padding(.vertical, 1)
                                        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 4))
                                        .fixedSize()
                                }
                            }
                            .frame(width: 240, alignment: .leading)

                            GeometryReader { geo in
                                ZStack(alignment: .leading) {
                                    RoundedRectangle(cornerRadius: 5, style: .continuous)
                                        .fill(p.feedColor)
                                        .frame(height: 12)
                                    RoundedRectangle(cornerRadius: 5, style: .continuous)
                                        .fill(p.accentColor.opacity(index < 3 ? 0.90 : 0.65))
                                        .frame(width: max(8, geo.size.width * ratio), height: 12)
                                }
                                .frame(maxHeight: .infinity, alignment: .center)
                            }
                            .frame(height: 20)

                            Text(ApiValueHelpers.formatYuan(row.payableAmount.value))
                                .font(.system(size: 12, weight: .semibold, design: .monospaced))
                                .foregroundStyle(p.fgColor)
                                .frame(width: 116, alignment: .trailing)
                        }
                    }
                }
            }
        }
        .padding(18)
        .yongboSurface(settings: settings, cornerRadius: 16)
    }

    private func loadDashboard() async {
        if coordinator.isDemoMode {
            trendPoints = [
                DailyTrendPoint(day: "12/01", sales: 18400, gross: 9200, orders: 42),
                DailyTrendPoint(day: "12/02", sales: 22100, gross: 11400, orders: 51),
                DailyTrendPoint(day: "12/03", sales: 19800, gross: 10100, orders: 47),
                DailyTrendPoint(day: "12/04", sales: 28600, gross: 14800, orders: 64),
                DailyTrendPoint(day: "12/05", sales: 25400, gross: 12900, orders: 58),
                DailyTrendPoint(day: "12/06", sales: 31200, gross: 16400, orders: 72),
                DailyTrendPoint(day: "12/07", sales: 29500, gross: 15100, orders: 68),
                DailyTrendPoint(day: "12/08", sales: 34800, gross: 18200, orders: 81),
                DailyTrendPoint(day: "12/09", sales: 32900, gross: 17100, orders: 76),
                DailyTrendPoint(day: "12/10", sales: 39400, gross: 20600, orders: 92)
            ]
            rankings = [
                OaOrderRankingRowDTO(key: "S-101", name: "山野旗舰店", platform: "天猫", orderCount: 312, payableAmount: SafeDecimal(148620), verifiedGross: SafeDecimal(75010)),
                OaOrderRankingRowDTO(key: "S-102", name: "花间设计店", platform: "淘宝", orderCount: 208, payableAmount: SafeDecimal(86400), verifiedGross: SafeDecimal(44120)),
                OaOrderRankingRowDTO(key: "S-103", name: "漫游工作室", platform: "小红书", orderCount: 131, payableAmount: SafeDecimal(47080), verifiedGross: SafeDecimal(24150))
            ]
            return
        }

        isLoading = true
        defer { isLoading = false }
        let end = Date()
        let start = Calendar.current.date(byAdding: .day, value: -rangeDays, to: end) ?? end
        let from = ApiValueHelpers.formatDateYMD(start)
        let to = ApiValueHelpers.formatDateYMD(end)

        do {
            async let sumRes = coordinator.facade.dashboard.listOrderSummary(from: from, to: to, shopId: coordinator.selectedShopId)
            async let rankRes = coordinator.facade.dashboard.listOrderRankings(from: from, to: to, shopId: coordinator.selectedShopId)
            let (summary, rank) = try await (sumRes, rankRes)

            let byDay = Dictionary(grouping: summary.rows) { String($0.day.prefix(10)) }
            trendPoints = byDay.keys.sorted().map { day in
                let rows = byDay[day] ?? []
                let sales = rows.reduce(0.0) { $0 + NSDecimalNumber(decimal: $1.effectiveRevenue).doubleValue }
                let gross = rows.reduce(0.0) { $0 + NSDecimalNumber(decimal: $1.effectiveGross).doubleValue }
                let cnt = rows.reduce(0) { $0 + Int(NSDecimalNumber(decimal: $1.orderCount.value).intValue) }
                return DailyTrendPoint(day: String(day.suffix(5)), sales: sales, gross: gross, orders: cnt)
            }
            let lookup = coordinator.shopLookup
            rankings = rank.rows.map { row in
                var copy = row
                if copy.name.isEmpty {
                    copy.name = lookup[copy.shopId]?.shopName ?? (copy.shopId.isEmpty ? "默认店铺" : "店铺 #\(copy.shopId)")
                }
                if copy.platform == "平台", let p = lookup[copy.shopId]?.platform {
                    copy.platform = p
                }
                return copy
            }
        } catch {
            coordinator.showToast("经营看板加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }
}
