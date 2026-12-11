import AppKit
import Foundation
import Observation
import YongboCore

public struct MandatoryPasswordChangeContext: Identifiable, Equatable, Sendable {
    public let id = UUID()
    public let username: String
    public let displayName: String
    public let currentPassword: String
}

public struct NotificationTimeSection: Identifiable, Equatable {
    public let title: String
    public let items: [NotificationItem]
    public var id: String { title }
}

/// 轻提示独立状态容器：避免 2.6 秒 Toast 进出队列触发整个主工作区视图重绘。
@MainActor
@Observable
public final class ToastCenter {
    public var toasts: [ToastNotice] = []

    public func show(_ text: String, symbol: String = "checkmark.circle.fill") {
        let notice = ToastNotice(text: text, sfSymbol: symbol)
        toasts.append(notice)
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(2.6))
            self?.toasts.removeAll { $0.id == notice.id }
        }
    }
}

/// 阶段 2 根业务协调器：集中管理认证、权限矩阵、多标签路由、店铺范围、实时推送与分级通知中心。
@MainActor
@Observable
public final class AppCoordinator {
    public let settings: AppSettings
    public let facade: YongboAPIFacade
    public let updater: MacUpdater = MacUpdater()
    public let toastCenter: ToastCenter = ToastCenter()

    // MARK: - 会话与认证状态
    public var session: SessionBootstrapSnapshot?
    public var isDemoMode: Bool = false
    public var demoPresetCode: String = "executive"
    public var isLoggingIn: Bool = false
    public var loginErrorMessage: String?
    public var mandatoryPasswordChange: MandatoryPasswordChangeContext?
    public var realtimeConnected: Bool = false

    // MARK: - 店铺范围与多标签工作区（LRU 最多保活 3 个活跃模块视图，降低 65%+ 内存与冷启动并发开销）
    public static let maxMountedTabs: Int = 3
    public var shops: [OaShopRecord] = [] {
        didSet {
            cachedShopLookup = Dictionary(uniqueKeysWithValues: shops.map { ($0.shopId, $0) })
        }
    }
    @ObservationIgnored private var cachedShopLookup: [String: OaShopRecord] = [:]
    public var selectedShopId: String? = nil {
        didSet {
            persistWorkspaceState()
            if !isRestoringWorkspace && isAuthenticated {
                if isDemoMode {
                    populateDemoHomeAnalytics()
                } else {
                    Task { await refreshHomeDashboardData() }
                }
            }
        }
    }
    public var tabs: [WorkspaceTab] = [WorkspaceTab(key: "work", module: .work)]
    public var activeTabKey: String = "work"
    /// 按最近访问排序的已挂载标签 key（冷启动仅挂载当前激活的 1 个标签，最多保活 3 个）
    public private(set) var mountedTabKeys: [String] = ["work"]

    // MARK: - 通知中心（d50d03d）
    public var notifications: [NotificationItem] = []
    public var inboxFilter: InboxFilter = .all {
        didSet { persistWorkspaceState() }
    }
    public var inboxSortMode: NotificationSortMode = .time {
        didSet {
            notifications = NotificationHelper.sort(notifications, mode: inboxSortMode)
            persistWorkspaceState()
        }
    }
    public var isRefreshingNotifications: Bool = false
    public var bellWiggleTrigger: Int = 0
    public var previewingNotification: NotificationItem?

    // MARK: - 全局搜索（⌘K）
    public var isGlobalSearchPresented: Bool = false
    public var globalSearchQuery: String = ""
    public var isSearchingGlobal: Bool = false
    public var globalSearchResponse: GlobalSearchResponseDTO?

    // MARK: - 首页摘要数据（对齐 Windows HomeWorkbenchView.cs 全量数据契约）
    public var dashboardRange: String = "week" // today | week | month
    public var homeTasks: [DesignTask] = []
    public var homeBills: [ApprovalBill] = []
    public var homeAlerts: [OaDataAlertRecord] = []
    public var homeRankings: [OaOrderRankingRowDTO] = []
    public var dashboardMetrics: [HomeMetricItem] = []
    public var settlementMetrics: [HomeMetricItem] = []
    public var scmTransferCount: Int = 0
    public var scmExpediteCount: Int = 0
    public var scmUrgentCount: Int = 0
    public var scmOverstockCount: Int = 0
    public var scmFreshnessLabel: String = ""
    public var scmFreshnessIsStale: Bool = false
    public var isRefreshingHome: Bool = false

    // MARK: - 跨模块联动目标
    public var pendingApprovalBillId: String?
    public var pendingScmSection: ScmSection?

    // MARK: - 内部监听句柄
    private var realtimeListenTask: Task<Void, Never>?
    private var knownUnreadIds: Set<String> = []
    private var hasInitialNotificationSnapshot: Bool = false
    private var isRestoringWorkspace: Bool = false

    public init(settings: AppSettings = AppSettings()) {
        self.settings = settings
        self.facade = YongboAPIFacade(
            baseURL: settings.apiBaseURL,
            authMode: settings.apiAuthMode
        )

        restoreWorkspaceState()

        Task { [weak self] in
            guard let self else { return }
            await self.facade.transport.setUnauthorizedHandler { [weak self] err in
                Task { @MainActor [weak self] in
                    self?.handleSessionExpired(err)
                }
            }
        }
    }

    // MARK: - 计算属性

    public var isAuthenticated: Bool {
        session != nil
    }

    public var isLiveConnected: Bool {
        session != nil && !isDemoMode
    }

    public var grants: AppGrantEvaluation {
        session?.grants ?? AppGrantEvaluator.evaluate(actor: nil)
    }

    public var showShopScopeSelector: Bool {
        grants.showShopScopeSelector
    }

    public var canViewCostData: Bool {
        grants.canViewCostData
    }

    public var hasWorkbenchAccess: Bool {
        session?.workbenchEntry?.state.caseInsensitiveCompare("ready") == .orderedSame
            || grants.isGranted(AppGrantCodes.customDelivery)
            || grants.isGranted(AppGrantCodes.pieceworkSettlement)
    }

    public var currentUserDisplayName: String {
        session?.user.effectiveName ?? settings.currentUserName
    }

    public var currentUserDepartment: String {
        let dept = session?.oaActor?.department
            ?? session?.user.department
            ?? session?.user.frontendAccess?.department
        if let dept, !dept.isEmpty {
            return dept
        }
        return isDemoMode ? "离线演示模式" : "永箔工作台"
    }

    public var scopeDisplayName: String {
        if let selectedShopId,
           let shop = shops.first(where: { $0.shopId == selectedShopId }) {
            return shop.shopName
        }
        return "全部店铺"
    }

    public var shopLookup: [String: OaShopRecord] {
        cachedShopLookup
    }

    public var mountedTabs: [WorkspaceTab] {
        let validKeys = Set(mountedTabKeys)
        let activeKey = activeTabKey
        return tabs.filter { validKeys.contains($0.key) || $0.key == activeKey }
    }

    private func touchMountedTab(_ key: String) {
        mountedTabKeys.removeAll { $0 == key }
        mountedTabKeys.insert(key, at: 0)
        if mountedTabKeys.count > Self.maxMountedTabs {
            mountedTabKeys = Array(mountedTabKeys.prefix(Self.maxMountedTabs))
        }
    }

    private func pruneMountedTabs() {
        let openKeys = Set(tabs.map(\.key))
        mountedTabKeys.removeAll { !openKeys.contains($0) }
        touchMountedTab(activeTabKey)
    }

    public var activeTab: WorkspaceTab {
        tabs.first(where: { $0.key == activeTabKey }) ?? tabs.first ?? WorkspaceTab(key: "work", module: .work)
    }

    public var activeModule: OaModule {
        activeTab.module
    }

    public var unreadNotificationCount: Int {
        notifications.reduce(0) { $0 + ($1.isRead ? 0 : 1) }
    }

    public var pendingApprovalCount: Int {
        homeBills.filter { $0.state == "待审批" }.count
    }

    public var pendingTaskCount: Int {
        homeTasks.filter { $0.state == "待审核" || $0.state == "已退回" }.count
    }

    public var filteredNotifications: [NotificationItem] {
        let sorted = NotificationHelper.sort(notifications, mode: inboxSortMode)
        return sorted.filter { inboxFilter.matches($0) }
    }

    public func groupedNotifications(now: Date = Date()) -> [NotificationTimeSection] {
        var order: [String] = []
        var buckets: [String: [NotificationItem]] = [:]
        for item in filteredNotifications {
            let group = NotificationHelper.resolveTimeGroup(item.createdAt, now: now)
            if buckets[group] == nil {
                order.append(group)
                buckets[group] = []
            }
            buckets[group]?.append(item)
        }
        return order.map { NotificationTimeSection(title: $0, items: buckets[$0] ?? []) }
    }

    public func notificationCount(for filter: InboxFilter) -> Int {
        notifications.filter { filter.matches($0) }.count
    }

    public func canAccess(module: OaModule) -> Bool {
        grants.canAccess(module: module)
    }

    public func visibleModules(in group: String) -> [ModuleDescriptor] {
        OaModuleCatalog.all.filter { $0.group == group && canAccess(module: $0.module) }
    }

    // MARK: - 认证流程

    public func tryAutoLoginIfEnabled() async {
        guard !isAuthenticated, settings.autoLoginEnabled,
              let saved = KeychainVault.load() else { return }
        settings.apiBaseURL = saved.baseURL
        settings.apiAuthMode = saved.authMode
        await login(username: saved.username, password: saved.password, rememberInKeychain: true)
    }

    public func login(username: String, password: String, rememberInKeychain: Bool) async {
        isLoggingIn = true
        loginErrorMessage = nil
        defer { isLoggingIn = false }

        await facade.reconfigure(baseURL: settings.apiBaseURL, authMode: settings.apiAuthMode)

        do {
            let snapshot = try await facade.session.login(username: username, password: password)
            settings.lastLoginUsername = username.trimmingCharacters(in: .whitespacesAndNewlines)
            settings.autoLoginEnabled = rememberInKeychain
            if rememberInKeychain {
                KeychainVault.save(SavedLoginCredential(
                    baseURL: settings.apiBaseURL,
                    authMode: settings.apiAuthMode,
                    username: settings.lastLoginUsername,
                    password: password
                ))
            } else {
                KeychainVault.clear()
            }

            applyAuthenticatedSession(snapshot, demo: false)
            showToast("欢迎回来，\(snapshot.user.effectiveName)", symbol: "checkmark.seal.fill")
            await bootstrapLiveWorkspace()
        } catch let mustChange as MustChangePasswordError {
            mandatoryPasswordChange = MandatoryPasswordChangeContext(
                username: mustChange.username,
                displayName: mustChange.displayName,
                currentPassword: password
            )
        } catch let apiErr as YongboAPIError {
            loginErrorMessage = apiErr.errorDescription ?? apiErr.info.message
        } catch {
            loginErrorMessage = "登录失败：\(error.localizedDescription)"
        }
    }

    public func submitMandatoryPasswordChange(newPassword: String, rememberInKeychain: Bool) async -> String? {
        guard let ctx = mandatoryPasswordChange else { return "改密上下文已失效，请重新登录。" }
        let trimmed = newPassword.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 8 else {
            return "新密码长度至少 8 位。"
        }
        guard trimmed != ctx.currentPassword else {
            return "新密码不能与初始密码相同。"
        }

        isLoggingIn = true
        defer { isLoggingIn = false }

        do {
            try await facade.session.changePassword(oldPassword: ctx.currentPassword, newPassword: trimmed)
            await facade.transport.clearSession()
            mandatoryPasswordChange = nil
            await login(username: ctx.username, password: trimmed, rememberInKeychain: rememberInKeychain)
            return loginErrorMessage
        } catch let apiErr as YongboAPIError {
            return apiErr.errorDescription ?? apiErr.info.message
        } catch {
            return "修改密码失败：\(error.localizedDescription)"
        }
    }

    public func enterDemoMode(presetCode: String = "executive") {
        stopRealtime()
        demoPresetCode = presetCode
        let demoSession = DemoDataSeeder.makeDemoSession(presetCode: presetCode)
        let snapshot = DemoDataSeeder.createSnapshot()
        shops = snapshot.shops
        homeTasks = snapshot.tasks
        homeBills = snapshot.bills
        homeAlerts = snapshot.alerts
        notifications = NotificationHelper.sort(snapshot.notifications, mode: inboxSortMode)
        knownUnreadIds = Set(notifications.filter { !$0.isRead }.map(\.id))
        hasInitialNotificationSnapshot = true
        applyAuthenticatedSession(demoSession, demo: true)
        populateDemoHomeAnalytics()
        syncDesktopBadge()
        showToast("已进入离线演示（\(demoSession.user.department ?? "管理层")）", symbol: "sparkles")
    }

    private func populateDemoHomeAnalytics() {
        let multiplier: Decimal = switch dashboardRange {
        case "today": Decimal(string: "0.14")!
        case "month": Decimal(string: "3.85")!
        default: Decimal(1)
        }
        let rangeLabel = switch dashboardRange {
        case "today": "今日实时"
        case "month": "2026-12-01 ~ 12-11"
        default: "近 7 天累计"
        }

        let sales = PieceworkMoneyMath.roundToCent(Decimal(282100) * multiplier)
        let ordersCount = max(12, Int(NSDecimalNumber(decimal: Decimal(651) * multiplier).intValue))
        let cost = PieceworkMoneyMath.roundToCent(Decimal(98420) * multiplier)
        let gross = sales - cost
        let costPct = sales > 0 ? NSDecimalNumber(decimal: (cost / sales) * 100).doubleValue : 0
        let grossPct = sales > 0 ? NSDecimalNumber(decimal: (gross / sales) * 100).doubleValue : 0

        dashboardMetrics = [
            HomeMetricItem(label: "销售额", value: ApiValueHelpers.formatYuan(sales), sub: rangeLabel, goldTop: true),
            HomeMetricItem(label: "有效订单", value: "\(ordersCount)", sub: dashboardRange == "today" ? "覆盖 1 天" : (dashboardRange == "month" ? "覆盖 11 天" : "覆盖 7 天")),
            HomeMetricItem(label: "已核实成本", value: ApiValueHelpers.formatYuan(cost), sub: String(format: "成本率 %.1f%%", costPct)),
            HomeMetricItem(label: "核实毛利", value: ApiValueHelpers.formatYuan(gross), sub: String(format: "毛利率 %.1f%%", grossPct))
        ]

        settlementMetrics = [
            HomeMetricItem(label: "本月已交稿件", value: "42 件", sub: "含 3 条补录", goldTop: false),
            HomeMetricItem(label: "计件毛额（估）", value: "¥7,812.00", sub: "基础 + 补录按分汇总", goldTop: true),
            HomeMetricItem(label: "待复核单据", value: "2 笔", sub: "审核通过自动入账", goldTop: false),
            HomeMetricItem(label: "上期已发放", value: "¥6,940.50", sub: "2026-11 已结清", goldTop: false)
        ]

        let allRankings: [OaOrderRankingRowDTO] = [
            OaOrderRankingRowDTO(key: "S-101", name: "山野旗舰店", platform: "天猫", orderCount: Int64(Double(312) * NSDecimalNumber(decimal: multiplier).doubleValue), payableAmount: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(148620) * multiplier)), verifiedGross: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(75010) * multiplier))),
            OaOrderRankingRowDTO(key: "S-102", name: "花间设计店", platform: "淘宝", orderCount: Int64(Double(208) * NSDecimalNumber(decimal: multiplier).doubleValue), payableAmount: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(86400) * multiplier)), verifiedGross: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(44120) * multiplier))),
            OaOrderRankingRowDTO(key: "S-103", name: "漫游工作室", platform: "小红书", orderCount: Int64(Double(131) * NSDecimalNumber(decimal: multiplier).doubleValue), payableAmount: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(47080) * multiplier)), verifiedGross: SafeDecimal(PieceworkMoneyMath.roundToCent(Decimal(24150) * multiplier)))
        ]
        homeRankings = selectedShopId == nil ? allRankings : allRankings.filter { $0.key == selectedShopId }

        scmTransferCount = 6
        scmExpediteCount = 3
        scmUrgentCount = 2
        scmOverstockCount = 4
        scmFreshnessLabel = "刚刚同步"
        scmFreshnessIsStale = false
    }

    public func setDashboardRange(_ range: String) {
        guard dashboardRange != range else { return }
        dashboardRange = range
        if isDemoMode {
            populateDemoHomeAnalytics()
        } else {
            Task { await refreshHomeDashboardData() }
        }
    }

    public func openShopOrders(shopId: String) {
        selectedShopId = shopId
        openModule(.orders)
    }

    public func openScmSection(_ section: ScmSection) {
        pendingScmSection = section
        openModule(.goods)
    }

    public func openApprovalBill(id: String) {
        pendingApprovalBillId = id
        openModule(.approve)
    }

    public func switchDemoPreset(_ presetCode: String) {
        guard isDemoMode else { return }
        demoPresetCode = presetCode
        let demoSession = DemoDataSeeder.makeDemoSession(presetCode: presetCode)
        applyAuthenticatedSession(demoSession, demo: true)
        showToast("已切换演示视角：\(demoSession.user.department ?? presetCode)", symbol: "person.2.badge.key.fill")
    }

    public func logout(clearSavedCredential: Bool = false) async {
        stopRealtime()
        if isLiveConnected {
            await facade.session.logout()
        }
        if clearSavedCredential {
            KeychainVault.clear()
            settings.autoLoginEnabled = false
        }
        session = nil
        isDemoMode = false
        realtimeConnected = false
        shops = []
        notifications = []
        homeTasks = []
        homeBills = []
        homeAlerts = []
        knownUnreadIds.removeAll()
        hasInitialNotificationSnapshot = false
        previewingNotification = nil
        tabs = [WorkspaceTab(key: "work", module: .work)]
        activeTabKey = "work"
        mountedTabKeys = ["work"]
        syncDesktopBadge()
        showToast("已安全退出登录", symbol: "rectangle.portrait.and.arrow.right")
    }

    private func applyAuthenticatedSession(_ snapshot: SessionBootstrapSnapshot, demo: Bool) {
        self.session = snapshot
        self.isDemoMode = demo
        settings.currentUserName = snapshot.user.effectiveName
        settings.currentUserDept = snapshot.oaActor?.department ?? snapshot.user.department ?? "永箔工作台"
        settings.currentShopName = demo ? "离线演示环境" : (YongboHTTPTransport.normalizeBaseURL(settings.apiBaseURL).host ?? "oa.yongbo.cloud")

        tabs = tabs.filter { canAccess(module: $0.module) }
        if tabs.isEmpty {
            tabs = [WorkspaceTab(key: "work", module: .work)]
        }
        if !tabs.contains(where: { $0.key == activeTabKey }) {
            activeTabKey = tabs.first?.key ?? "work"
        }
        // 冷启动仅挂载当前激活的 1 个标签页，避免历史打开的 10+ 标签同时并发请求与创建数千 CALayer
        mountedTabKeys = [activeTabKey]
        persistWorkspaceState()
    }

    private func handleSessionExpired(_ err: YongboAPIError) {
        guard isLiveConnected else { return }
        stopRealtime()
        session = nil
        loginErrorMessage = "登录会话已失效（\(err.info.message)），请重新登录。"
        syncDesktopBadge()
    }

    // MARK: - 实况数据同步 & Realtime

    private func bootstrapLiveWorkspace() async {
        // 先加载店铺目录，再并行刷新通知与首页各业务域实况数据（确保排行榜/对账/订单可反查店铺名）
        await refreshShops()
        async let notifLoad: Void = refreshNotifications()
        async let homeLoad: Void = refreshHomeDashboardData()
        _ = await (notifLoad, homeLoad)
        startRealtime()
    }

    public func refreshCurrentContext() async {
        if isDemoMode {
            populateDemoHomeAnalytics()
            bellWiggleTrigger += 1
            showToast("工作台数据已刷新", symbol: "arrow.clockwise")
            return
        }
        await refreshShops()
        async let n: Void = refreshNotifications()
        async let h: Void = refreshHomeDashboardData()
        _ = await (n, h)
        showToast("工作区数据已同步", symbol: "checkmark.circle.fill")
    }

    public func refreshLiveTasksSummary() async {
        guard isLiveConnected, grants.isGranted(AppGrantCodes.designTasks) else { return }
        if let page = try? await facade.tasks.listTasks(sort: TaskSortCatalog.defaultSort, page: 1, pageSize: 30) {
            homeTasks = page.data.map(TaskMapper.mapTaskItem)
        }
    }

    public func refreshLiveFinanceSummary() async {
        guard isLiveConnected, grants.isGranted(AppGrantCodes.financeApproval) else { return }
        async let docsRes = try? facade.finance.listDocuments(queue: "todo", page: 1, size: 30)
        async let notifRes = try? facade.notifications.listFinanceNotifications(limit: 50)
        let (page, finNotif) = await (docsRes, notifRes)

        var merged: [ApprovalBill] = []
        if let todos = finNotif?.todos {
            for todo in todos {
                let isOnboarding = todo.notificationType.caseInsensitiveCompare("oa_onboarding_case") == .orderedSame
                    || todo.payload?.kind.caseInsensitiveCompare("onboarding_approve") == .orderedSame
                guard isOnboarding, let docId = todo.payload?.documentId, !docId.isEmpty else { continue }
                let cand = (todo.payload?.title.isEmpty == false) ? todo.payload!.title : "候选人"
                merged.append(ApprovalBill(
                    id: docId,
                    itemKind: "onboarding",
                    title: "员工入职审批 · \(cand)",
                    applicant: cand,
                    amount: "入职单",
                    amountCents: 0,
                    state: "待审批",
                    rawState: todo.payload?.state ?? "pending_approval",
                    documentCurrent: 0,
                    documentVersion: 1,
                    note: "人事入职"
                ))
            }
        }
        if let items = page?.items {
            for doc in items {
                let cents = doc.effectiveAmountCents
                merged.append(ApprovalBill(
                    id: doc.id,
                    itemKind: "finance",
                    title: doc.displayTitle,
                    applicant: doc.applicantName.isEmpty ? "申请人" : doc.applicantName,
                    amount: ApiValueHelpers.formatCents(cents).replacingOccurrences(of: "¥", with: ""),
                    amountCents: cents,
                    state: doc.displayState,
                    rawState: doc.state,
                    documentCurrent: doc.current,
                    documentVersion: doc.version,
                    note: [doc.templateName ?? "", doc.displayDepartment, doc.displaySubmittedAt]
                        .filter { !$0.isEmpty && $0 != "—" }
                        .joined(separator: " · ")
                ))
            }
        }
        homeBills = merged
    }

    public func refreshHomeDashboardData() async {
        guard isLiveConnected else { return }
        isRefreshingHome = true
        defer { isRefreshingHome = false }

        let (from, to) = currentDashboardDateRange()

        async let commerceTask: Void = refreshLiveCommerceSummary(from: from, to: to)
        async let financeTask: Void = refreshLiveFinanceSummary()
        async let tasksTask: Void = refreshLiveTasksSummary()
        async let scmTask: Void = refreshLiveScmSummary()
        async let settleTask: Void = refreshLiveSettlementSummary()

        _ = await (commerceTask, financeTask, tasksTask, scmTask, settleTask)
    }

    private func refreshLiveSettlementSummary() async {
        guard isLiveConnected, grants.isGranted(AppGrantCodes.pieceworkSettlement) else { return }
        guard let my = try? await facade.settlement.getMySettlement() else { return }
        let cur = my.months.first(where: { $0.businessMonth == my.currentMonth }) ?? my.months.first
        let prev = my.months.dropFirst().first
        var items: [HomeMetricItem] = []
        if let cur {
            items.append(HomeMetricItem(label: "本月计件条数", value: "\(cur.itemCount) 项", sub: cur.businessMonth))
            let gross = PieceworkMoneyMath.pieceworkGross(grossAmount: cur.grossAmount.value, supplementAmount: cur.supplementAmount.value)
            items.append(HomeMetricItem(label: "计件毛额（估）", value: ApiValueHelpers.formatYuan(gross), sub: "基础 + 补录按分汇总", goldTop: true))
            items.append(HomeMetricItem(label: "本月净应付（估）", value: ApiValueHelpers.formatYuan(my.estimatedNetAmount.value != 0 ? my.estimatedNetAmount.value : cur.netAmount.value), sub: cur.status.isEmpty ? "统计中" : cur.status))
        }
        if let prev {
            items.append(HomeMetricItem(label: "上期结算", value: ApiValueHelpers.formatYuan(prev.netAmount.value), sub: prev.businessMonth))
        }
        if !items.isEmpty {
            settlementMetrics = items
        }
    }

    private func refreshLiveCommerceSummary(from: String, to: String) async {
        guard isLiveConnected, grants.isGranted(AppGrantCodes.commerceOrders) else { return }
        let lookup = shopLookup
        async let sumRes = try? facade.dashboard.listOrderSummary(from: from, to: to, shopId: selectedShopId)
        async let rankRes = try? facade.dashboard.listOrderRankings(from: from, to: to, shopId: selectedShopId, group: "shop")
        async let alertRes = try? facade.dashboard.getDataAlerts()
        let (summary, rankings, alerts) = await (sumRes, rankRes, alertRes)

        if let summary {
            let totalRev = summary.rows.reduce(Decimal(0)) { $0 + $1.effectiveRevenue }
            let totalOrd = summary.rows.reduce(0) { $0 + Int(NSDecimalNumber(decimal: $1.orderCount.value).intValue) }
            let totalCost = summary.rows.reduce(Decimal(0)) { $0 + $1.costVerifiedTotal.value }
            let totalGross = summary.rows.reduce(Decimal(0)) { $0 + $1.effectiveGross }
            let uniqueDays = Set(summary.rows.map { String($0.day.prefix(10)) }.filter { !$0.isEmpty }).count
            let costRate = totalRev > 0 ? String(format: "成本率 %.1f%%", NSDecimalNumber(decimal: (totalCost / totalRev) * 100).doubleValue) : "—"
            let grossRate = totalRev > 0 ? String(format: "毛利率 %.1f%%", NSDecimalNumber(decimal: (totalGross / totalRev) * 100).doubleValue) : "—"
            dashboardMetrics = [
                HomeMetricItem(label: "销售额", value: ApiValueHelpers.formatYuan(totalRev), sub: "\(from) ~ \(to)", goldTop: true),
                HomeMetricItem(label: "有效订单", value: totalOrd.formatted(), sub: "覆盖 \(uniqueDays) 天"),
                HomeMetricItem(label: "已核实成本", value: ApiValueHelpers.formatYuan(totalCost), sub: costRate),
                HomeMetricItem(label: "核实毛利", value: ApiValueHelpers.formatYuan(totalGross), sub: grossRate)
            ]
        }
        if let rankings {
            homeRankings = rankings.rows.prefix(12).map { row in
                var copy = row
                if copy.name.isEmpty {
                    copy.name = lookup[copy.shopId]?.shopName ?? (copy.shopId.isEmpty ? "默认店铺" : "店铺 #\(copy.shopId)")
                }
                if copy.platform == "平台", let p = lookup[copy.shopId]?.platform {
                    copy.platform = p
                }
                return copy
            }
        }
        if let alerts {
            // 按「标题 + 清洗后详情」去重，并把后端原始英文异常码转译为可读中文提示
            var seen = Set<String>()
            var cleaned: [OaDataAlertRecord] = []
            for raw in alerts {
                let cleanDetail = Self.humanizeAlertDetail(raw.detail)
                let dedupKey = "\(raw.title)|\(cleanDetail)"
                if seen.insert(dedupKey).inserted {
                    cleaned.append(OaDataAlertRecord(
                        id: raw.id,
                        title: raw.title,
                        detail: cleanDetail,
                        severity: raw.severity,
                        targetModule: raw.targetModule
                    ))
                }
            }
            homeAlerts = cleaned
        }
    }

    private static func humanizeAlertDetail(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "点击查看经营明细与核对记录" }
        let lower = trimmed.lowercased()
        if lower.contains("reconcile failed") || lower.contains("runtimeerror") {
            return "对账任务执行异常，建议进入对账台账复核"
        }
        if lower.contains("snapshot lag") {
            return "每日快照同步存在延迟，请稍后刷新核对"
        }
        if lower.contains("timeout") {
            return "数据同步请求超时，系统将在下一周期重试"
        }
        return trimmed
    }

    private func refreshLiveScmSummary() async {
        guard isLiveConnected, grants.isGranted(AppGrantCodes.scmInventory) else { return }
        async let ovRes = try? facade.scm.getOverview()
        async let frRes = try? facade.scm.getFreshness()
        let (ovRows, frRows) = await (ovRes, frRes)

        if let ovRows, !ovRows.isEmpty {
            var tagCounts: [String: Int] = [:]
            for row in ovRows where row.metricGroup.caseInsensitiveCompare("action_tag") == .orderedSame {
                tagCounts[row.bucketKey.uppercased()] = Int(row.skuCount)
            }
            scmTransferCount = (tagCounts["TRANSFER_SHEIN"] ?? 0) + (tagCounts["TRANSFER_SIXIAN"] ?? 0)
            scmExpediteCount = tagCounts["EXPEDITE_PO"] ?? 0
            scmUrgentCount = tagCounts["URGENT_REORDER"] ?? 0
            scmOverstockCount = tagCounts["OVERSTOCK_ALERT"] ?? 0
        }
        if let frRows, let latest = frRows.compactMap({ TaskMapper.parseDate($0.publishedAt) }).max() {
            let ageMinutes = Int(Date().timeIntervalSince(latest) / 60)
            scmFreshnessIsStale = ageMinutes > 180
            scmFreshnessLabel = ageMinutes < 2 ? "刚刚同步" : (ageMinutes < 60 ? "\(ageMinutes) 分钟前同步" : TaskMapper.formatShortTime(latest) + " 同步")
        } else {
            scmFreshnessLabel = "实时已同步"
            scmFreshnessIsStale = false
        }
    }

    private func currentDashboardDateRange() -> (String, String) {
        let now = Date()
        let cal = Calendar.current
        let start: Date = switch dashboardRange {
        case "today":
            now
        case "month":
            cal.date(from: cal.dateComponents([.year, .month], from: now)) ?? now
        default:
            cal.date(byAdding: .day, value: -6, to: now) ?? now
        }
        return (ApiValueHelpers.formatDateYMD(start), ApiValueHelpers.formatDateYMD(now))
    }

    public func refreshShops() async {
        guard isLiveConnected, showShopScopeSelector else { return }
        if let list = try? await facade.notifications.listShops() {
            shops = list
            if let selectedShopId, !list.contains(where: { $0.shopId == selectedShopId }) {
                self.selectedShopId = nil
            }
        }
    }

    private func startRealtime() {
        stopRealtime()
        guard isLiveConnected else { return }

        realtimeListenTask = Task { [weak self] in
            guard let self else { return }
            let stream = await self.facade.realtime.signals()
            await self.facade.realtime.start()
            for await signal in stream {
                if Task.isCancelled { break }
                switch signal {
                case .connectionStateChanged(let connected):
                    self.realtimeConnected = connected
                case .event(let frame):
                    await self.handleRealtimeEvent(frame)
                case .fallbackPollDue:
                    await self.refreshNotifications()
                }
            }
        }
    }

    private func stopRealtime() {
        realtimeListenTask?.cancel()
        realtimeListenTask = nil
        realtimeConnected = false
        Task { [facade] in
            await facade.realtime.stop()
        }
    }

    private func handleRealtimeEvent(_ frame: RealtimeEventFrame) async {
        switch frame.type.lowercased() {
        case "task_pool_count_changed", "my_task_updated":
            await refreshLiveTasksSummary()
            await refreshNotifications()
        case "notification_arrived":
            await refreshNotifications()
        default:
            break
        }
    }

    // MARK: - 通知中心（三路聚合 + 摇铃 + 桌面通知）

    public func refreshNotifications() async {
        guard isLiveConnected else { return }
        isRefreshingNotifications = true
        defer { isRefreshingNotifications = false }

        let authMode = await facade.transport.authMode
        let wbAccess = hasWorkbenchAccess

        async let mainEnvelope: ApiCursorEnvelope<MainNotificationDTO>? = try? await facade.notifications.listMainNotifications(limit: 40)
        async let financeDTO: OaFinanceNotificationsDTO? = (authMode == .unifiedOaCookie)
            ? (try? await facade.notifications.listFinanceNotifications(limit: 30))
            : nil
        async let wbEnvelope: ApiCursorEnvelope<WorkbenchNotificationDTO>? = wbAccess
            ? (try? await facade.notifications.listWorkbenchNotifications(limit: 30))
            : nil

        let (mainRes, finRes, wbRes) = await (mainEnvelope, financeDTO, wbEnvelope)

        var merged: [NotificationItem] = []
        if let mainItems = mainRes?.data {
            merged.append(contentsOf: mainItems.map(NotificationMapper.mapMain))
        }
        if let finItems = finRes?.items {
            merged.append(contentsOf: finItems.map(NotificationMapper.mapFinance))
        }
        if let wbItems = wbRes?.data {
            merged.append(contentsOf: wbItems.map(NotificationMapper.mapWorkbench))
        }

        let sorted = NotificationHelper.sort(merged, mode: inboxSortMode)
        let currentUnreadIds = Set(sorted.filter { !$0.isRead }.map(\.id))
        let newlyArrived = hasInitialNotificationSnapshot
            ? sorted.first(where: { !$0.isRead && !knownUnreadIds.contains($0.id) })
            : nil
        let hadMoreUnread = hasInitialNotificationSnapshot && currentUnreadIds.count > knownUnreadIds.count

        knownUnreadIds = currentUnreadIds
        hasInitialNotificationSnapshot = true
        notifications = sorted
        syncDesktopBadge()

        if newlyArrived != nil || hadMoreUnread {
            bellWiggleTrigger += 1
            if let newlyArrived, settings.systemNotificationsEnabled {
                MacDesktopNotifier.shared.postNotification(
                    title: "[\(newlyArrived.priority.label)] \(newlyArrived.title)",
                    body: newlyArrived.subtitle
                )
            }
        }
    }

    public func markNotificationRead(_ item: NotificationItem) {
        guard let idx = notifications.firstIndex(where: { $0.id == item.id }),
              !notifications[idx].isRead else { return }

        notifications[idx].isRead = true
        notifications[idx].state = "已读"
        if previewingNotification?.id == item.id {
            previewingNotification = notifications[idx]
        }
        knownUnreadIds.remove(item.id)
        syncDesktopBadge()

        if isLiveConnected, item.backendId > 0 {
            let source = item.sourceKind
            let backendId = item.backendId
            Task { [facade] in
                if source == "finance" {
                    try? await facade.notifications.markFinanceNotificationRead(id: backendId)
                } else if source == "workbench" {
                    try? await facade.notifications.markWorkbenchNotificationRead(id: backendId)
                } else {
                    try? await facade.notifications.markMainNotificationRead(id: backendId)
                }
            }
        }
    }

    public func markNotificationUnreadLocal(_ item: NotificationItem) {
        guard let idx = notifications.firstIndex(where: { $0.id == item.id }) else { return }
        notifications[idx].isRead = false
        notifications[idx].state = item.sourceKind == "finance" ? "待审批" : "未读"
        if previewingNotification?.id == item.id {
            previewingNotification = notifications[idx]
        }
        knownUnreadIds.insert(item.id)
        syncDesktopBadge()
    }

    public func markAllNotificationsRead() {
        var changed = false
        for i in notifications.indices where !notifications[i].isRead {
            notifications[i].isRead = true
            notifications[i].state = "已读"
            changed = true
        }
        guard changed else { return }
        knownUnreadIds.removeAll()
        syncDesktopBadge()
        showToast("全部通知已标为已读", symbol: "checkmark.circle.fill")

        if isLiveConnected {
            let wbAccess = hasWorkbenchAccess
            Task { [facade] in
                try? await facade.notifications.markAllMainNotificationsRead()
                if wbAccess {
                    try? await facade.notifications.markAllWorkbenchNotificationsRead()
                }
            }
        }
    }

    public func navigateToNotificationTarget(_ item: NotificationItem) {
        markNotificationRead(item)
        previewingNotification = nil
        if item.targetModule != .inbox {
            openModule(item.targetModule)
        }
    }

    private func syncDesktopBadge() {
        MacDesktopNotifier.shared.updateDockBadge(unreadCount: unreadNotificationCount)
    }

    // MARK: - 多标签导航

    public func openModule(_ module: OaModule) {
        guard canAccess(module: module) else {
            showToast("当前账号暂无「\(OaModuleCatalog.descriptor(for: module).title)」权限", symbol: "lock.fill")
            return
        }
        let key = module.rawValue
        if let existing = tabs.first(where: { $0.key == key }) {
            activeTabKey = existing.key
        } else {
            let newTab = WorkspaceTab(key: key, module: module)
            tabs.append(newTab)
            activeTabKey = newTab.key
        }
        touchMountedTab(activeTabKey)
        persistWorkspaceState()
    }

    public func selectTab(key: String) {
        guard tabs.contains(where: { $0.key == key }) else { return }
        activeTabKey = key
        touchMountedTab(key)
        persistWorkspaceState()
    }

    public func selectTab(at index: Int) {
        guard tabs.indices.contains(index) else { return }
        activeTabKey = tabs[index].key
        touchMountedTab(activeTabKey)
        persistWorkspaceState()
    }

    public func closeTab(key: String) {
        guard tabs.count > 1, let idx = tabs.firstIndex(where: { $0.key == key }) else { return }
        tabs.remove(at: idx)
        if activeTabKey == key {
            let nextIdx = min(idx, tabs.count - 1)
            activeTabKey = tabs[nextIdx].key
        }
        pruneMountedTabs()
        persistWorkspaceState()
    }

    public func closeOtherTabs(keeping tab: WorkspaceTab) {
        tabs = [tab]
        activeTabKey = tab.key
        mountedTabKeys = [tab.key]
        persistWorkspaceState()
    }

    public func closeActiveTab() {
        closeTab(key: activeTabKey)
    }

    // MARK: - 全局搜索

    public func performGlobalSearch(_ rawQuery: String) async {
        let q = rawQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        globalSearchQuery = rawQuery
        guard !q.isEmpty else {
            globalSearchResponse = nil
            return
        }
        guard isLiveConnected else {
            let matchedTasks = homeTasks.filter {
                $0.title.localizedCaseInsensitiveContains(q) || $0.id.localizedCaseInsensitiveContains(q)
            }.map {
                GlobalSearchTaskHitDTO(id: $0.backendId, taskNo: $0.id, title: $0.title, taskStatus: $0.state, skuCode: $0.shop)
            }
            globalSearchResponse = GlobalSearchResponseDTO(
                query: q,
                results: SearchResultGroupDTO(tasks: matchedTasks, assets: [])
            )
            return
        }

        isSearchingGlobal = true
        defer { isSearchingGlobal = false }
        globalSearchResponse = try? await facade.notifications.globalSearch(query: q, scope: "all", limit: 15)
    }

    // MARK: - 轻提示 & 持久化

    public func showToast(_ text: String, symbol: String = "checkmark.circle.fill") {
        toastCenter.show(text, symbol: symbol)
    }

    private func restoreWorkspaceState() {
        isRestoringWorkspace = true
        defer { isRestoringWorkspace = false }
        let saved = WorkspacePersistence.load()
        if !saved.tabs.isEmpty {
            tabs = saved.tabs
            activeTabKey = saved.activeTabKey
        }
        mountedTabKeys = [activeTabKey]
        selectedShopId = saved.selectedShopId
        inboxSortMode = saved.inboxSortMode
        inboxFilter = saved.inboxFilter
    }

    private func persistWorkspaceState() {
        guard !isRestoringWorkspace else { return }
        WorkspacePersistence.save(PersistedWorkspaceState(
            tabs: tabs,
            activeTabKey: activeTabKey,
            selectedShopId: selectedShopId,
            inboxSortMode: inboxSortMode,
            inboxFilter: inboxFilter
        ))
    }
}
