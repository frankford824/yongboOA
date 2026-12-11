import SwiftUI
import YongboCore

/// 工作台首页（1:1 对齐 origin/windows HomeWorkbenchView.cs 全部 7 大区块与交互体验）：
/// 1. Hero 问候区：店铺范围 AnchorPill + 中文日期 + 行动聚焦问候 + 动态摘要 + 「今天 / 近 7 天 / 本月 / 刷新」区间切换；
/// 2. 「我的工作台应用」启动器卡片（4 列等宽网格 / 窄屏 2 列，按 8 大应用权限动态裁剪）；
/// 3. 核心经营指标行（4 列等宽卡片，首卡金色渐变顶边，按 can_view_cost 自动隐藏成本与毛利）；
/// 4. 「供应链实时态势 · 全链路直达」条（缺货待发订单 / 跨仓调拨 / 需催在途 PO / 紧急补货 / 滞销积压 / 采购单中心 / 在售链接）；
/// 5. 「定制交稿与计件」卡片（4 列个人计件 KPI + 主次直达按钮）；
/// 6. 非对称两栏（1.1 : 0.9，窄屏单栏）：左栏「等你审批」+「待审核/最近设计任务」，右栏「需要看一眼」+「店铺排行（带比例进度条，点击直达店铺订单）」。
public struct HomeWorkbenchView: View {
    @Bindable var coordinator: AppCoordinator

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var canCommerce: Bool { coordinator.grants.isGranted(AppGrantCodes.commerceOrders) }
    private var canScm: Bool { coordinator.grants.isGranted(AppGrantCodes.scmInventory) }
    private var canSales: Bool { canCommerce || canScm }
    private var canTasks: Bool { coordinator.grants.isGranted(AppGrantCodes.designTasks) }
    private var canApprove: Bool { coordinator.grants.isGranted(AppGrantCodes.financeApproval) }
    private var canDelivery: Bool { coordinator.grants.isGranted(AppGrantCodes.customDelivery) }
    private var canSettle: Bool { coordinator.grants.isGranted(AppGrantCodes.pieceworkSettlement) }

    private var pendingBills: [ApprovalBill] {
        canApprove ? coordinator.homeBills.filter { $0.state == "待审批" } : []
    }

    private var pendingTasks: [DesignTask] {
        canTasks ? coordinator.homeTasks.filter { $0.state == "待审核" || $0.state == "已退回" } : []
    }

    private var visibleAlerts: [OaDataAlertRecord] {
        guard canSales else { return [] }
        return coordinator.homeAlerts.filter { alert in
            coordinator.canViewCostData || !OaDataAlertRecord.isCostOrProfitText(alert.title + alert.detail)
        }
    }

    private var zhDateString: String {
        let df = DateFormatter()
        df.locale = Locale(identifier: "zh_CN")
        df.dateFormat = "今天 M 月 d 日 · EEEE"
        return df.string(from: Date())
    }

    private var greetFocus: String {
        if !pendingBills.isEmpty {
            return "有 \(pendingBills.count) 张单据等你审批"
        }
        if !pendingTasks.isEmpty {
            return "有 \(pendingTasks.count) 个设计任务待审核"
        }
        if canDelivery && canSettle {
            return "交稿和计件都在手边"
        }
        if canDelivery {
            return "可以去交稿了"
        }
        if canSettle {
            return "计件结算在手边"
        }
        return "今天手头很清爽"
    }

    private var briefSubtitle: String {
        var parts: [String] = []
        if !visibleAlerts.isEmpty { parts.append("\(visibleAlerts.count) 条经营异常待看") }
        if !pendingTasks.isEmpty { parts.append("\(pendingTasks.count) 项设计任务待审") }
        if coordinator.unreadNotificationCount > 0 { parts.append("\(coordinator.unreadNotificationCount) 条未读通知") }
        if !parts.isEmpty {
            return parts.joined(separator: " · ")
        }
        return coordinator.showShopScopeSelector
            ? "当前工作区覆盖 \(coordinator.scopeDisplayName)。"
            : "已按你的应用权限收好今天的入口。"
    }

    public var body: some View {
        GeometryReader { geo in
            let isNarrow = geo.size.width < 900
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    // 1. Hero 问候与区间切换
                    heroSection(isNarrow: isNarrow)

                    // 2. 核心经营指标条（4 列等宽 + 首卡金色顶边，置顶直出首屏）
                    if canSales {
                        let visibleMetrics = coordinator.canViewCostData
                            ? coordinator.dashboardMetrics
                            : coordinator.dashboardMetrics.filter { !OaDataAlertRecord.isCostOrProfitText($0.label) }
                        if !visibleMetrics.isEmpty {
                            YongboMetricsRow(metrics: visibleMetrics, settings: settings)
                        }
                    }

                    // 3. 高优待办与排行双栏（等你审批 / 待审任务 | 需要看一眼 / 店铺排行）
                    twoColumnContentSection(isNarrow: isNarrow, totalWidth: max(geo.size.width - 60, 400))

                    // 4. 供应链实时态势 · 全链路直达
                    if canScm {
                        scmActionStripCard
                    }

                    // 5. 定制交稿与计件专属卡片
                    if canDelivery || canSettle {
                        deliverySettleCard
                    }

                    // 6. 我的工作台应用（收置底部，避免与左侧导航重复挤占首屏）
                    appLauncherCard(isNarrow: isNarrow)
                }
                .padding(.horizontal, 30)
                .padding(.top, 24)
                .padding(.bottom, 36)
            }
            .background(p.bgColor)
        }
    }

    // MARK: - 1. Hero 问候栏

    @ViewBuilder
    private func heroSection(isNarrow: Bool) -> some View {
        let left = VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                if coordinator.showShopScopeSelector {
                    YongboAnchorPill(text: coordinator.scopeDisplayName, settings: settings)
                }
                Text(zhDateString)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
                if coordinator.isDemoMode {
                    YongboStatusPill("离线演示", tone: .gold, settings: settings)
                }
            }

            Text("\(coordinator.currentUserDisplayName)，\(greetFocus)。")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(22), weight: .bold))
                .foregroundStyle(p.fgColor)
                .fixedSize(horizontal: false, vertical: true)

            Text(briefSubtitle)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13)))
                .foregroundStyle(p.subColor)
                .fixedSize(horizontal: false, vertical: true)
        }

        let right = HStack(spacing: 6) {
            if canSales {
                ForEach([("today", "今天"), ("week", "近 7 天"), ("month", "本月")], id: \.0) { key, label in
                    YongboQuietButton(label, active: coordinator.dashboardRange == key, settings: settings) {
                        coordinator.setDashboardRange(key)
                    }
                }
            }

            if coordinator.isDemoMode {
                Menu {
                    ForEach(AppGrantsCatalogDefaults.buildDefault().presets) { preset in
                        Button {
                            coordinator.switchDemoPreset(preset.code)
                        } label: {
                            if preset.code == coordinator.demoPresetCode {
                                Label(preset.name, systemImage: "checkmark")
                            } else {
                                Text(preset.name)
                            }
                        }
                    }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "person.2.badge.key")
                            .font(.system(size: 11.5))
                        Text("切换岗位")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                    }
                    .foregroundStyle(p.fgColor)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(p.cardColor, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 7, style: .continuous).strokeBorder(p.lineColor, lineWidth: 1))
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
            }

            YongboQuietButton(coordinator.isRefreshingHome ? "刷新中…" : "刷新", active: false, settings: settings) {
                Task { await coordinator.refreshCurrentContext() }
            }
        }

        if isNarrow {
            VStack(alignment: .leading, spacing: 12) {
                left
                right
            }
        } else {
            HStack(alignment: .bottom, spacing: 18) {
                left
                Spacer(minLength: 12)
                right
            }
        }
    }

    // MARK: - 2. 我的工作台应用启动器

    private func appLauncherCard(isNarrow: Bool) -> some View {
        let apps = OaModuleCatalog.all.filter {
            $0.module != .work && $0.module != .inbox && coordinator.canAccess(module: $0.module)
        }
        let colCount = isNarrow ? 2 : 4
        let columns = Array(repeating: GridItem(.flexible(), spacing: 8), count: colCount)

        return VStack(alignment: .leading, spacing: 10) {
            Text("我的工作台应用")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                .foregroundStyle(p.fgColor)

            if apps.isEmpty {
                Text("当前账号还没有额外的业务应用。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
            } else {
                LazyVGrid(columns: columns, spacing: 8) {
                    ForEach(apps) { app in
                        AppLauncherTileButton(descriptor: app, settings: settings) {
                            coordinator.openModule(app.module)
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    // MARK: - 4. 供应链实时态势 · 全链路直达

    private var scmActionStripCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text("供应链实时态势 · 全链路直达")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                if !coordinator.scmFreshnessLabel.isEmpty {
                    Text(coordinator.scmFreshnessLabel)
                        .font(.system(size: settings.scaleUI(11), design: .monospaced))
                        .foregroundStyle(coordinator.scmFreshnessIsStale ? p.goldColor : p.goodColor)
                }
                Spacer()
                YongboGhostButton("进入供应链 360° ›", settings: settings) {
                    coordinator.openModule(.goods)
                }
            }

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    YongboQuietButton("缺货待发订单", active: true, settings: settings) {
                        coordinator.openModule(.orders)
                    }
                    YongboQuietButton("可跨仓调拨 (\(coordinator.scmTransferCount))", settings: settings) {
                        coordinator.openScmSection(.allocations)
                    }
                    YongboQuietButton("需催在途 PO (\(coordinator.scmExpediteCount))", settings: settings) {
                        coordinator.openScmSection(.purchaseOrders)
                    }
                    YongboQuietButton("紧急补货 (\(coordinator.scmUrgentCount))", settings: settings) {
                        coordinator.openScmSection(.bottlenecks)
                    }
                    if coordinator.scmOverstockCount > 0 {
                        YongboQuietButton("滞销积压 (\(coordinator.scmOverstockCount))", settings: settings) {
                            coordinator.openScmSection(.skus)
                        }
                    }
                    YongboQuietButton("采购单中心", settings: settings) {
                        coordinator.openScmSection(.purchaseOrderList)
                    }
                    YongboQuietButton("在售宝贝链接", settings: settings) {
                        coordinator.openScmSection(.listingLinks)
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    // MARK: - 5. 定制交稿与计件专属卡片

    private var deliverySettleCard: some View {
        let subtitle: String = if canDelivery && canSettle {
            "上传作品、浏览交稿目录，或直接进入计件与结算。"
        } else if canDelivery {
            "上传作品，或浏览定制交稿目录。"
        } else {
            "查看本人计件，或办理结算。"
        }

        let visibleFigures = coordinator.grants.visibility.settlementVisible
            ? coordinator.settlementMetrics.filter { coordinator.canViewCostData || !OaDataAlertRecord.isCostOrProfitText($0.label) }
            : []

        return VStack(alignment: .leading, spacing: 10) {
            Text("定制交稿与计件")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                .foregroundStyle(p.fgColor)

            Text(subtitle)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                .foregroundStyle(p.subColor)

            if !visibleFigures.isEmpty {
                let cols = Array(repeating: GridItem(.flexible(), spacing: 12), count: min(visibleFigures.count, 4))
                LazyVGrid(columns: cols, spacing: 10) {
                    ForEach(visibleFigures.prefix(4)) { fig in
                        VStack(alignment: .leading, spacing: 2) {
                            Text(fig.label)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                .foregroundStyle(p.mutedColor)
                                .lineLimit(1)
                            Text(fig.value)
                                .font(.system(size: settings.scaleUI(16), weight: .semibold, design: .monospaced))
                                .foregroundStyle(fig.goldTop ? p.goldColor : p.fgColor)
                                .lineLimit(1)
                            if !fig.sub.isEmpty {
                                Text(fig.sub)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10.5)))
                                    .foregroundStyle(p.mutedColor)
                                    .lineLimit(1)
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                .padding(.vertical, 4)
            }

            HStack(spacing: 8) {
                if canDelivery {
                    YongboPrimaryButton("定制交稿台", settings: settings, icon: "tray.and.arrow.up") {
                        coordinator.openModule(.delivery)
                    }
                }
                if canSettle {
                    if canDelivery {
                        YongboQuietButton("计件与结算", settings: settings) {
                            coordinator.openModule(.settle)
                        }
                    } else {
                        YongboPrimaryButton("计件与结算", settings: settings, icon: "yensign.circle") {
                            coordinator.openModule(.settle)
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    // MARK: - 6. 下方非对称双栏（1.1 : 0.9）

    @ViewBuilder
    private func twoColumnContentSection(isNarrow: Bool, totalWidth: CGFloat) -> some View {
        let hasLeft = canApprove || canTasks
        let hasRight = canSales || canCommerce

        let leftStack = VStack(spacing: 14) {
            if canApprove {
                approveBriefCard
            }
            if canTasks {
                taskBriefCard
            }
        }

        let rightStack = VStack(spacing: 14) {
            if canSales {
                alertsCard
            }
            if canCommerce {
                shopRankingsCard
            }
        }

        if hasLeft && hasRight {
            if isNarrow {
                VStack(spacing: 14) {
                    leftStack
                    rightStack
                }
            } else {
                let leftWidth = max(320, (totalWidth - 14) * 0.55)
                let rightWidth = max(280, (totalWidth - 14) * 0.45)
                HStack(alignment: .top, spacing: 14) {
                    leftStack.frame(width: leftWidth)
                    rightStack.frame(width: rightWidth)
                }
            }
        } else if hasLeft {
            leftStack
        } else if hasRight {
            rightStack
        }
    }

    private var approveBriefCard: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("等你审批")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                YongboGhostButton("全部审批", settings: settings) {
                    coordinator.openModule(.approve)
                }
            }
            .padding(.bottom, 6)

            if pendingBills.isEmpty {
                Text("暂无待你审批的单据。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 10)
            } else {
                let top = Array(pendingBills.prefix(5))
                ForEach(Array(top.enumerated()), id: \.element.id) { idx, bill in
                    HomeListRowButton(
                        title: bill.title,
                        subtitle: "\(bill.applicant) · ¥\(bill.amount)",
                        state: bill.state,
                        isLast: idx == top.count - 1,
                        settings: settings
                    ) {
                        coordinator.openApprovalBill(id: bill.id)
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 14)
        .padding(.bottom, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var taskBriefCard: some View {
        let recent = !pendingTasks.isEmpty ? Array(pendingTasks.prefix(5)) : Array(coordinator.homeTasks.prefix(5))
        return VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(!pendingTasks.isEmpty ? "待审核设计任务" : "最近设计任务")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                YongboGhostButton("进入任务中心", settings: settings) {
                    coordinator.openModule(.tasks)
                }
            }
            .padding(.bottom, 6)

            if recent.isEmpty {
                Text("当前暂无设计任务。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 10)
            } else {
                ForEach(Array(recent.enumerated()), id: \.element.id) { idx, task in
                    HomeListRowButton(
                        title: task.title,
                        subtitle: "\(task.id) · \(task.assignee) · \(task.dueLabel)",
                        state: task.state,
                        isLast: idx == recent.count - 1,
                        settings: settings
                    ) {
                        coordinator.openModule(.tasks)
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 14)
        .padding(.bottom, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var alertsCard: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("需要看一眼")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                if canScm {
                    YongboGhostButton("供应链 360°", settings: settings) {
                        coordinator.openModule(.goods)
                    }
                } else if canCommerce {
                    YongboGhostButton("订单与履约", settings: settings) {
                        coordinator.openModule(.orders)
                    }
                }
            }
            .padding(.bottom, 6)

            if visibleAlerts.isEmpty {
                Text("当前经营数据无异常提醒。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 10)
            } else {
                let top = Array(visibleAlerts.prefix(5))
                ForEach(Array(top.enumerated()), id: \.element.id) { idx, alert in
                    let severityLabel: String = switch alert.severity.lowercased() {
                    case "critical", "error", "high": "高优"
                    case "warning", "warn", "medium": "待关注"
                    case "info", "low": "提示"
                    case "ok", "resolved": "已恢复"
                    default: "提醒"
                    }
                    let routedModule: OaModule = if alert.title.contains("成本") || alert.title.contains("供应链") || alert.title.contains("缺货") || alert.title.contains("调拨") || alert.title.contains("库存") {
                        canScm ? .goods : .orders
                    } else if alert.title.contains("账") {
                        .recon
                    } else {
                        alert.targetModule
                    }

                    HomeListRowButton(
                        title: alert.title,
                        subtitle: alert.detail,
                        state: severityLabel,
                        isLast: idx == top.count - 1,
                        settings: settings
                    ) {
                        if coordinator.canAccess(module: routedModule) {
                            coordinator.openModule(routedModule)
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 14)
        .padding(.bottom, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var shopRankingsCard: some View {
        let maxVal = max(coordinator.homeRankings.map(\.payableAmount.value).max() ?? 1, Decimal(1))

        return VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("店铺排行")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                YongboGhostButton("看对账单", settings: settings) {
                    coordinator.openModule(.recon)
                }
            }

            if coordinator.homeRankings.isEmpty {
                Text("当前区间暂无店铺排行数据。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 8)
            } else {
                ForEach(coordinator.homeRankings.prefix(8)) { rank in
                    let ratio = min(max(NSDecimalNumber(decimal: rank.payableAmount.value / maxVal).doubleValue, 0.05), 1.0)
                    ShopRankingRowButton(rank: rank, ratio: ratio, settings: settings) {
                        if !rank.shopId.isEmpty {
                            coordinator.openShopOrders(shopId: rank.shopId)
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }
}

// MARK: - Home Subcomponents (Clean Hover States, Zero Overflow)

private struct AppLauncherTileButton: View {
    let descriptor: ModuleDescriptor
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: descriptor.sfSymbol)
                    .font(.system(size: settings.scaleUI(13.5), weight: .semibold))
                    .foregroundStyle(p.accentFgColor)
                    .frame(width: 18)
                Text(descriptor.title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                    .lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 11)
            .frame(minHeight: 40)
            .background(isHovered ? p.feedColor : p.cardColor, in: RoundedRectangle(cornerRadius: 9, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .strokeBorder(isHovered ? p.lineStrongColor : p.lineColor, lineWidth: 1)
            )
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .help("打开\(descriptor.title)")
    }
}

private struct HomeListRowButton: View {
    let title: String
    let subtitle: String
    let state: String
    let isLast: Bool
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            VStack(spacing: 0) {
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(title)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                            .foregroundStyle(p.fgColor)
                            .lineLimit(1)
                        Text(subtitle)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.mutedColor)
                            .lineLimit(1)
                    }
                    Spacer(minLength: 8)
                    YongboStatusPill(state, settings: settings)
                }
                .padding(.horizontal, 6)
                .padding(.vertical, 10)
                .background(isHovered ? p.feedColor : Color.clear, in: RoundedRectangle(cornerRadius: 6))

                if !isLast {
                    Divider().overlay(p.lineColor.opacity(0.75))
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

private struct ShopRankingRowButton: View {
    let rank: OaOrderRankingRowDTO
    let ratio: Double
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            HStack(spacing: 10) {
                HStack(spacing: 6) {
                    YongboPlatformChip(platform: rank.platform, settings: settings)
                    Text(rank.name)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                }
                .frame(width: 146, alignment: .leading)

                GeometryReader { geo in
                    ZStack(alignment: .leading) {
                        RoundedRectangle(cornerRadius: 3.5)
                            .fill(Color.gray.opacity(p.isDark ? 0.22 : 0.13))
                        RoundedRectangle(cornerRadius: 3.5)
                            .fill(p.accentColor.opacity(0.85))
                            .frame(width: max(8, geo.size.width * ratio))
                    }
                }
                .frame(height: 7)

                Text(ApiValueHelpers.formatYuan(rank.payableAmount.value))
                    .font(.system(size: settings.scaleUI(12), weight: .semibold, design: .monospaced))
                    .foregroundStyle(p.fgColor)
                    .fixedSize()
            }
            .padding(.horizontal, 6)
            .padding(.vertical, 6)
            .background(isHovered ? p.feedColor : Color.clear, in: RoundedRectangle(cornerRadius: 7))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .help("点击进入「\(rank.name)」订单与履约")
    }
}
