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

/// 阶段 2 根业务协调器：集中管理认证、权限矩阵、多标签路由、店铺范围、实时推送与分级通知中心。
@MainActor
@Observable
public final class AppCoordinator {
    public let settings: AppSettings
    public let facade: YongboAPIFacade
    public let updater: MacUpdater = MacUpdater()

    // MARK: - 会话与认证状态
    public var session: SessionBootstrapSnapshot?
    public var isDemoMode: Bool = false
    public var demoPresetCode: String = "executive"
    public var isLoggingIn: Bool = false
    public var loginErrorMessage: String?
    public var mandatoryPasswordChange: MandatoryPasswordChangeContext?
    public var realtimeConnected: Bool = false

    // MARK: - 店铺范围与多标签工作区
    public var shops: [OaShopRecord] = []
    public var selectedShopId: String? = nil {
        didSet { persistWorkspaceState() }
    }
    public var tabs: [WorkspaceTab] = [WorkspaceTab(key: "work", module: .work)]
    public var activeTabKey: String = "work"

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

    // MARK: - 首页摘要数据（阶段 2 演示/实况共用容器，阶段 3~6 接入全量接口）
    public var homeTasks: [DesignTask] = []
    public var homeBills: [ApprovalBill] = []
    public var homeAlerts: [OaDataAlertRecord] = []

    // MARK: - 轻提示
    public var toasts: [ToastNotice] = []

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
        syncDesktopBadge()
        showToast("已进入离线演示（\(demoSession.user.department ?? "管理层")）", symbol: "sparkles")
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
        async let shopsLoad: Void = refreshShops()
        async let notifLoad: Void = refreshNotifications()
        _ = await (shopsLoad, notifLoad)
        startRealtime()
    }

    public func refreshCurrentContext() async {
        if isDemoMode {
            bellWiggleTrigger += 1
            showToast("演示数据已刷新", symbol: "arrow.clockwise")
            return
        }
        await refreshShops()
        await refreshNotifications()
        showToast("工作区数据已同步", symbol: "checkmark.circle.fill")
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
        case "notification_arrived", "task_pool_count_changed", "my_task_updated":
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
        persistWorkspaceState()
    }

    public func selectTab(key: String) {
        guard tabs.contains(where: { $0.key == key }) else { return }
        activeTabKey = key
        persistWorkspaceState()
    }

    public func selectTab(at index: Int) {
        guard tabs.indices.contains(index) else { return }
        activeTabKey = tabs[index].key
        persistWorkspaceState()
    }

    public func closeTab(key: String) {
        guard tabs.count > 1, let idx = tabs.firstIndex(where: { $0.key == key }) else { return }
        tabs.remove(at: idx)
        if activeTabKey == key {
            let nextIdx = min(idx, tabs.count - 1)
            activeTabKey = tabs[nextIdx].key
        }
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
        let notice = ToastNotice(text: text, sfSymbol: symbol)
        toasts.append(notice)
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(2.6))
            self?.toasts.removeAll { $0.id == notice.id }
        }
    }

    private func restoreWorkspaceState() {
        isRestoringWorkspace = true
        defer { isRestoringWorkspace = false }
        let saved = WorkspacePersistence.load()
        if !saved.tabs.isEmpty {
            tabs = saved.tabs
            activeTabKey = saved.activeTabKey
        }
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
