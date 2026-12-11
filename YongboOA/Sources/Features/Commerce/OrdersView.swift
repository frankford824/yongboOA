import SwiftUI
import YongboCore

/// 订单与履约视图（OaModule.orders）：日期范围切换、店铺范围联动、订单检索、分页与成本字段按权限脱敏。
public struct OrdersView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var rangeDays: Int = 7
    @State private var searchOrderNo: String = ""
    @State private var isLoading = false
    @State private var orders: [OaOrderDetailRowDTO] = []
    @State private var selectedOrder: OaOrderDetailRowDTO?
    @State private var orderLines: [OaOrderHistoricalLineDTO] = []
    @State private var isLoadingLines = false
    @State private var hasMore = false
    @State private var offset = 0

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var totalSales: Decimal {
        orders.reduce(0) { $0 + $1.payableAmount.value }
    }

    private var totalCollected: Decimal {
        orders.reduce(0) { $0 + $1.collectedAmount.value }
    }

    private var brushOrAbnormalCount: Int {
        orders.filter { $0.isBrush || !$0.isValid || $0.status.contains("退") || $0.status.contains("异") }.count
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerToolbar
            Divider().overlay(p.lineColor)

            HStack(spacing: 0) {
                VStack(spacing: 14) {
                    kpiRow
                    orderListCard
                }
                .padding(20)
                .frame(maxWidth: .infinity, maxHeight: .infinity)

                if let order = selectedOrder {
                    Rectangle().fill(p.lineColor).frame(width: 1)
                    orderInspector(order)
                        .frame(width: 356)
                        .frame(maxHeight: .infinity)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(p.bgColor)
        .task(id: "\(rangeDays)-\(coordinator.selectedShopId ?? "all")-\(coordinator.isDemoMode)") {
            await loadOrders(reset: true)
        }
        .task(id: "\(selectedOrder?.id ?? "")-\(coordinator.isDemoMode)") {
            if let order = selectedOrder {
                await loadOrderLines(for: order)
            } else {
                orderLines = []
            }
        }
    }

    private var headerToolbar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text("订单与履约")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    YongboStatusPill(coordinator.scopeDisplayName, tone: .accent, settings: settings, icon: "storefront")
                }
                Text("实时同步多平台订单实付、履约状态与核验毛利（受成本可见权限控制）")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Picker("时间范围", selection: $rangeDays) {
                Text("近 7 天").tag(7)
                Text("近 15 天").tag(15)
                Text("近 30 天").tag(30)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 210)

            TextField("网店单号搜索…", text: $searchOrderNo)
                .textFieldStyle(.roundedBorder)
                .frame(width: 180)
                .onSubmit { Task { await loadOrders(reset: true) } }

            Button {
                Task { await loadOrders(reset: true) }
            } label: {
                Label(isLoading ? "加载中…" : "查询", systemImage: "magnifyingglass")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            .disabled(isLoading)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var kpiRow: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 4), spacing: 12) {
            YongboKpiCard(
                title: "已加载订单数",
                value: orders.count.formatted(),
                subtitle: hasMore ? "还有更多分页记录" : "已展示当前范围全部记录",
                sfSymbol: "list.bullet.rectangle.portrait",
                tone: .accent,
                settings: settings
            )
            YongboKpiCard(
                title: "实付销售额",
                value: ApiValueHelpers.formatYuan(totalSales),
                subtitle: "近 \(rangeDays) 天实付汇总",
                sfSymbol: "yensign.circle",
                tone: .good,
                settings: settings
            )
            YongboKpiCard(
                title: "实收金额汇总",
                value: ApiValueHelpers.formatYuan(totalCollected),
                subtitle: "ERP 实收 / 支付到账口径",
                sfSymbol: "banknote",
                tone: .neutral,
                settings: settings
            )
            YongboKpiCard(
                title: "补单 / 异常单数",
                value: brushOrAbnormalCount.formatted(),
                subtitle: "选中订单可查看商品 SKU 成本行",
                sfSymbol: "exclamationmark.bubble",
                tone: brushOrAbnormalCount > 0 ? .gold : .good,
                settings: settings
            )
        }
    }

    private var orderListCard: some View {
        VStack(spacing: 0) {
            HStack {
                Text("单号 / 店铺")
                    .frame(maxWidth: .infinity, alignment: .leading)
                Text("下单时间")
                    .frame(width: 130, alignment: .leading)
                Text("状态")
                    .frame(width: 84, alignment: .center)
                Text("实付金额")
                    .frame(width: 100, alignment: .trailing)
                Text("实收金额")
                    .frame(width: 100, alignment: .trailing)
            }
            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
            .foregroundStyle(p.mutedColor)
            .padding(.horizontal, 14)
            .padding(.vertical, 10)
            .background(p.feedColor)

            Divider().overlay(p.lineColor)

            if isLoading && orders.isEmpty {
                ProgressView("正在拉取订单数据…")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .padding(40)
            } else if orders.isEmpty {
                YongboEmptyStateCard(
                    symbol: "tray",
                    title: "当前范围暂无订单",
                    detail: "请调整时间范围、店铺筛选或输入其他单号重新查询。",
                    settings: settings
                )
                .padding(20)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(orders) { row in
                            let selected = selectedOrder?.id == row.id
                            Button {
                                selectedOrder = row
                            } label: {
                                HStack {
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(row.onlineOrderNo)
                                            .font(.system(size: settings.scaleUI(12.5), weight: .semibold, design: .monospaced))
                                            .foregroundStyle(p.fgColor)
                                        Text("\(row.resolvedShopName(using: coordinator.shopLookup)) · \(row.platform)\(row.itemCount > 0 ? " · \(row.itemCount) 件" : "")\(row.isBrush ? " · 补单" : "")")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                            .foregroundStyle(p.mutedColor)
                                    }
                                    .frame(maxWidth: .infinity, alignment: .leading)

                                    Text(row.orderTime)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                        .foregroundStyle(p.subColor)
                                        .frame(width: 130, alignment: .leading)

                                    YongboStatusPill(
                                        row.status.isEmpty ? "已发货" : row.status,
                                        tone: row.status.contains("退") || row.status.contains("取消") ? .bad : (row.status.contains("待") || row.status.contains("异") ? .gold : .good),
                                        settings: settings
                                    )
                                    .frame(width: 84)

                                    Text(ApiValueHelpers.formatYuan(row.payableAmount.value))
                                        .font(.system(size: settings.scaleUI(12.5), weight: .semibold, design: .rounded))
                                        .foregroundStyle(p.fgColor)
                                        .frame(width: 100, alignment: .trailing)

                                    Text(row.collectedAmount.value > 0 ? ApiValueHelpers.formatYuan(row.collectedAmount.value) : "—")
                                        .font(.system(size: settings.scaleUI(12), weight: .medium, design: .rounded))
                                        .foregroundStyle(row.collectedAmount.value > 0 ? p.goodColor : p.mutedColor)
                                        .frame(width: 100, alignment: .trailing)
                                }
                                .padding(.horizontal, 14)
                                .padding(.vertical, 10)
                                .background(selected ? p.accentSoftColor : Color.clear)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            Divider().overlay(p.lineColor.opacity(0.6))
                        }

                        if hasMore {
                            Button("加载下一页") {
                                Task { await loadOrders(reset: false) }
                            }
                            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                            .padding(14)
                        }
                    }
                }
            }
        }
        .yongboSurface(settings: settings, cornerRadius: 14)
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
    }

    private func orderInspector(_ order: OaOrderDetailRowDTO) -> some View {
        let lineCostTotal = orderLines.reduce(Decimal(0)) { acc, line in
            acc + (ApiValueHelpers.parseDecimal(line.costAmount) ?? 0)
        }
        let effectiveCost = lineCostTotal > 0 ? lineCostTotal : order.costVerifiedTotal.value
        let effectiveGross = lineCostTotal > 0 ? (order.payableAmount.value - lineCostTotal) : order.verifiedGross.value

        return ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack {
                    Text("订单详情")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    Spacer()
                    Button {
                        selectedOrder = nil
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(p.mutedColor)
                    }
                    .buttonStyle(.plain)
                }

                VStack(alignment: .leading, spacing: 8) {
                    inspectorKV("网店单号", order.onlineOrderNo, mono: true)
                    inspectorKV("归属店铺", "\(order.resolvedShopName(using: coordinator.shopLookup))（\(order.platform)）")
                    inspectorKV("下单时间", order.orderTime)
                    inspectorKV("履约状态", order.status)
                    inspectorKV("有效订单", order.isValid ? (order.isBrush ? "补单" : "有效") : "无效")
                    if !order.buyerNick.isEmpty {
                        inspectorKV("买家昵称", order.buyerNick)
                    }
                    if order.itemCount > 0 {
                        inspectorKV("商品件数", "\(order.itemCount) 件")
                    }
                }
                .padding(14)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))

                VStack(alignment: .leading, spacing: 8) {
                    Text("财务核验")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                        .foregroundStyle(p.subColor)
                    inspectorKV("订单实付", ApiValueHelpers.formatYuan(order.payableAmount.value))
                    if order.collectedAmount.value > 0 {
                        inspectorKV("实收金额", ApiValueHelpers.formatYuan(order.collectedAmount.value))
                    }
                    if coordinator.canViewCostData {
                        inspectorKV("核验成本", effectiveCost > 0 ? ApiValueHelpers.formatYuan(effectiveCost) : "未核验 / 暂无")
                        inspectorKV("核验毛利", effectiveCost > 0 ? ApiValueHelpers.formatYuan(effectiveGross) : "—")
                    } else {
                        Text("当前账号未开启成本可见权限，成本与毛利字段已自动脱敏。")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.goldColor)
                    }
                }
                .padding(14)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))

                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("商品 SKU 明细（\(orderLines.count)）")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                            .foregroundStyle(p.subColor)
                        Spacer()
                        if isLoadingLines {
                            ProgressView().controlSize(.small)
                        }
                    }

                    if orderLines.isEmpty && !isLoadingLines {
                        Text("该订单暂未返回 SKU 成本明细行。")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.mutedColor)
                    } else {
                        ForEach(orderLines) { line in
                            VStack(alignment: .leading, spacing: 4) {
                                HStack {
                                    Text(line.sku.isEmpty ? "未编码 SKU" : line.sku)
                                        .font(.system(size: settings.scaleUI(11.5), weight: .semibold, design: .monospaced))
                                        .foregroundStyle(p.fgColor)
                                        .lineLimit(1)
                                    Spacer()
                                    Text("×\(line.quantity)")
                                        .font(.system(size: settings.scaleUI(11.5), weight: .bold, design: .rounded))
                                        .foregroundStyle(p.accentColor)
                                }
                                if !line.productName.isEmpty {
                                    Text(line.productName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                        .foregroundStyle(p.subColor)
                                        .lineLimit(2)
                                }
                                if coordinator.canViewCostData {
                                    HStack(spacing: 8) {
                                        Text("单价成本 \(line.unitCost.isEmpty ? "—" : "¥\(line.unitCost)")")
                                        Text("小计 \(line.costAmount.isEmpty ? "—" : "¥\(line.costAmount)")")
                                        if !line.costStatus.isEmpty {
                                            Text("· \(line.costStatus)")
                                        }
                                    }
                                    .font(.system(size: settings.scaleUI(10.5), design: .monospaced))
                                    .foregroundStyle(p.mutedColor)
                                }
                            }
                            .padding(9)
                            .background(p.cardColor, in: RoundedRectangle(cornerRadius: 8))
                        }
                    }
                }
                .padding(14)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))
            }
            .padding(18)
        }
        .background(p.cardColor)
    }

    private func inspectorKV(_ key: String, _ value: String, mono: Bool = false) -> some View {
        HStack {
            Text(key)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
            Spacer()
            Text(value)
                .font(mono ? .system(size: settings.scaleUI(12), weight: .semibold, design: .monospaced) : MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                .foregroundStyle(p.fgColor)
                .textSelection(.enabled)
        }
    }

    private func dateRangeStrings() -> (String, String) {
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM-dd"
        let end = Date()
        let start = Calendar.current.date(byAdding: .day, value: -rangeDays, to: end) ?? end
        return (df.string(from: start), df.string(from: end))
    }

    private func loadOrders(reset: Bool) async {
        if coordinator.isDemoMode {
            let demoRows: [OaOrderDetailRowDTO] = [
                OaOrderDetailRowDTO(onlineOrderNo: "TB-20261210-8801", shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", orderTime: "2026-12-10 14:22", status: "已发货", payableAmount: SafeDecimal(688), costVerifiedTotal: SafeDecimal(245), verifiedGross: SafeDecimal(443), itemCount: 2, buyerNick: "momo_design"),
                OaOrderDetailRowDTO(onlineOrderNo: "TB-20261210-8802", shopIdRaw: .string("S-102"), shopName: "花间设计店", platform: "淘宝", orderTime: "2026-12-10 11:05", status: "待发货", payableAmount: SafeDecimal(1290), costVerifiedTotal: SafeDecimal(480), verifiedGross: SafeDecimal(810), itemCount: 4, buyerNick: "wedding_studio"),
                OaOrderDetailRowDTO(onlineOrderNo: "XHS-20261209-3319", shopIdRaw: .string("S-103"), shopName: "漫游工作室", platform: "小红书", orderTime: "2026-12-09 19:40", status: "已签收", payableAmount: SafeDecimal(328), costVerifiedTotal: SafeDecimal(118), verifiedGross: SafeDecimal(210), itemCount: 1, buyerNick: "camp_lover"),
                OaOrderDetailRowDTO(onlineOrderNo: "TB-20261209-7720", shopIdRaw: .string("S-101"), shopName: "山野旗舰店", platform: "天猫", orderTime: "2026-12-09 16:15", status: "售后退款", payableAmount: SafeDecimal(240), costVerifiedTotal: SafeDecimal(96), verifiedGross: SafeDecimal(-96), itemCount: 1, buyerNick: "buyer_09")
            ]
            let filtered = demoRows.filter { row in
                let matchShop = coordinator.selectedShopId == nil || row.shopId == coordinator.selectedShopId
                let matchQuery = searchOrderNo.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    || row.onlineOrderNo.localizedCaseInsensitiveContains(searchOrderNo)
                return matchShop && matchQuery
            }
            orders = filtered
            hasMore = false
            selectedOrder = filtered.first
            return
        }

        isLoading = true
        defer { isLoading = false }
        let (from, to) = dateRangeStrings()
        let nextOffset = reset ? 0 : offset
        let query = searchOrderNo.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            let page = try await coordinator.facade.dashboard.listOrderDetails(
                from: from,
                to: to,
                shopId: coordinator.selectedShopId,
                onlineOrderNo: query.isEmpty ? nil : query,
                offset: nextOffset
            )
            if reset {
                orders = page.rows
            } else {
                orders.append(contentsOf: page.rows)
            }
            hasMore = page.hasMore
            offset = orders.count
            if selectedOrder == nil { selectedOrder = orders.first }
        } catch {
            coordinator.showToast("订单拉取失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func loadOrderLines(for order: OaOrderDetailRowDTO) async {
        if coordinator.isDemoMode {
            orderLines = []
            return
        }
        guard !order.onlineOrderNo.isEmpty else {
            orderLines = []
            return
        }
        isLoadingLines = true
        defer { isLoadingLines = false }
        let (from, to) = dateRangeStrings()
        do {
            orderLines = try await coordinator.facade.dashboard.listOrderLines(
                from: from,
                to: to,
                shopId: order.shopId,
                onlineOrderNo: order.onlineOrderNo
            )
        } catch {
            orderLines = []
        }
    }
}
