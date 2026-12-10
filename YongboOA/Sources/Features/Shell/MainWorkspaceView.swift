import SwiftUI
import YongboCore

/// 主工作区壳层：左侧四域权限导航 + 店铺范围选择器 + 顶部多标签栏 + 液态玻璃工具栏摇铃 + 内容路由。
public struct MainWorkspaceView: View {
    @Bindable var coordinator: AppCoordinator
    @Environment(\.openSettings) private var openSettings

    @State private var showAppearancePopover: Bool = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        NavigationSplitView {
            sidebarContent
                .navigationSplitViewColumnWidth(min: 205, ideal: settings.sidebarWidth, max: 280)
        } detail: {
            VStack(spacing: 0) {
                tabStripBar
                Divider().overlay(p.lineColor)
                detailContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .background(p.bgColor)
        }
        .toolbar {
            ToolbarItemGroup(placement: .navigation) {
                Button {
                    coordinator.isGlobalSearchPresented = true
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "magnifyingglass")
                        Text("搜索任务、资产或跳转模块…")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        Text("⌘K")
                            .font(.system(size: 10.5, weight: .semibold, design: .rounded))
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(p.lineColor.opacity(0.6), in: RoundedRectangle(cornerRadius: 4))
                    }
                    .foregroundStyle(p.subColor)
                    .padding(.horizontal, 8)
                }
                .help("全局搜索与快速跳转 (⌘K)")
            }

            ToolbarItemGroup(placement: .primaryAction) {
                Button {
                    Task { await coordinator.refreshCurrentContext() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .help("刷新当前工作区 (⌘R)")

                Button {
                    showAppearancePopover.toggle()
                } label: {
                    Image(systemName: "paintpalette")
                }
                .help("外观与液态玻璃设置")
                .popover(isPresented: $showAppearancePopover, arrowEdge: .bottom) {
                    AppearancePopoverView(settings: settings)
                }

                // 顶栏通知铃铛：原生 SF Symbols .symbolEffect(.wiggle) + .contentTransition(.numericText())
                Button {
                    coordinator.openModule(.inbox)
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: coordinator.unreadNotificationCount > 0 ? "bell.badge.fill" : "bell")
                            .symbolEffect(.wiggle, value: coordinator.bellWiggleTrigger)
                            .foregroundStyle(coordinator.unreadNotificationCount > 0 ? p.accentColor : p.fgColor)

                        if coordinator.unreadNotificationCount > 0 {
                            Text(coordinator.unreadNotificationCount > 99 ? "99+" : "\(coordinator.unreadNotificationCount)")
                                .font(.system(size: 11, weight: .bold, design: .rounded))
                                .contentTransition(.numericText())
                                .foregroundStyle(p.accentFgColor)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 1.5)
                                .background(p.accentColor, in: Capsule())
                        }
                    }
                }
                .help("通知中心（\(coordinator.unreadNotificationCount) 条未读）")
            }
        }
        .sheet(item: $coordinator.previewingNotification) { item in
            NotificationPreviewSheet(item: item, coordinator: coordinator)
        }
        .sheet(isPresented: $coordinator.isGlobalSearchPresented) {
            GlobalSearchSheet(coordinator: coordinator)
        }
    }

    // MARK: - 左侧导航栏

    private var sidebarContent: some View {
        VStack(spacing: 0) {
            if coordinator.showShopScopeSelector {
                shopScopeSelector
                    .padding(.horizontal, 12)
                    .padding(.top, 10)
                    .padding(.bottom, 8)
                Divider().overlay(p.lineColor)
            }

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    ForEach(OaModuleCatalog.groups, id: \.self) { group in
                        let items = coordinator.visibleModules(in: group)
                        if !items.isEmpty {
                            VStack(alignment: .leading, spacing: 3) {
                                if !group.isEmpty {
                                    Text(group)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11), weight: .semibold))
                                        .foregroundStyle(p.mutedColor)
                                        .padding(.horizontal, 10)
                                        .padding(.bottom, 2)
                                }

                                ForEach(items) { item in
                                    sidebarRow(item)
                                }
                            }
                        }
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 12)
            }

            Divider().overlay(p.lineColor)
            sidebarFooter
                .padding(12)
        }
        .background(p.feedColor)
    }

    private var shopScopeSelector: some View {
        Menu {
            Button {
                coordinator.selectedShopId = nil
            } label: {
                if coordinator.selectedShopId == nil {
                    Label("全部店铺", systemImage: "checkmark")
                } else {
                    Text("全部店铺")
                }
            }

            if !coordinator.shops.isEmpty {
                Divider()
                ForEach(coordinator.shops) { shop in
                    Button {
                        coordinator.selectedShopId = shop.shopId
                    } label: {
                        let labelText = shop.platform.isEmpty ? shop.shopName : "\(shop.shopName)（\(shop.platform)）"
                        if coordinator.selectedShopId == shop.shopId {
                            Label(labelText, systemImage: "checkmark")
                        } else {
                            Text(labelText)
                        }
                    }
                }
            }
        } label: {
            HStack(spacing: 8) {
                Image(systemName: "storefront.fill")
                    .font(.system(size: 12))
                    .foregroundStyle(p.accentColor)
                VStack(alignment: .leading, spacing: 1) {
                    Text("当前店铺范围")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10)))
                        .foregroundStyle(p.mutedColor)
                    Text(coordinator.scopeDisplayName)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                }
                Spacer()
                Image(systemName: "chevron.up.chevron.down")
                    .font(.caption2)
                    .foregroundStyle(p.mutedColor)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 8)
            .background(p.cardColor, in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(p.lineColor, lineWidth: 0.75))
        }
        .menuStyle(.borderlessButton)
    }

    private func sidebarRow(_ descriptor: ModuleDescriptor) -> some View {
        let isActive = coordinator.activeModule == descriptor.module
        let badgeCount: Int = switch descriptor.module {
        case .approve: coordinator.pendingApprovalCount
        case .tasks: coordinator.pendingTaskCount
        case .inbox: coordinator.unreadNotificationCount
        default: 0
        }

        return Button {
            coordinator.openModule(descriptor.module)
        } label: {
            HStack(spacing: 9) {
                RoundedRectangle(cornerRadius: 2)
                    .fill(isActive ? p.accentColor : Color.clear)
                    .frame(width: 3, height: 16)

                Image(systemName: descriptor.sfSymbol)
                    .font(.system(size: settings.scaleUI(13.5), weight: isActive ? .semibold : .regular))
                    .foregroundStyle(isActive ? p.accentColor : p.subColor)
                    .frame(width: 18)

                Text(descriptor.title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: isActive ? .semibold : .regular))
                    .foregroundStyle(isActive ? p.fgColor : p.subColor)
                    .lineLimit(1)

                Spacer()

                if badgeCount > 0 {
                    Text(badgeCount > 99 ? "99+" : "\(badgeCount)")
                        .font(.system(size: 10.5, weight: .semibold, design: .rounded))
                        .contentTransition(.numericText())
                        .foregroundStyle(isActive ? p.accentFgColor : p.accentColor)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(isActive ? p.accentColor : p.accentSoftColor, in: Capsule())
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 7)
            .background(
                isActive ? p.accentSoftColor : Color.clear,
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private var sidebarFooter: some View {
        HStack(spacing: 10) {
            ZStack {
                Circle()
                    .fill(p.accentSoftColor)
                    .frame(width: 32, height: 32)
                Text(String(coordinator.currentUserDisplayName.prefix(1)))
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .bold))
                    .foregroundStyle(p.accentColor)
            }

            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 5) {
                    Text(coordinator.currentUserDisplayName)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                    Circle()
                        .fill(coordinator.isDemoMode ? p.goldColor : (coordinator.realtimeConnected ? p.goodColor : p.mutedColor))
                        .frame(width: 6, height: 6)
                }
                Text(coordinator.currentUserDepartment)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                    .foregroundStyle(p.mutedColor)
                    .lineLimit(1)
            }

            Spacer()

            Menu {
                Button {
                    openSettings()
                } label: {
                    Label("偏好设置…", systemImage: "gearshape")
                }

                Button {
                    coordinator.openModule(.inbox)
                } label: {
                    Label("通知中心（\(coordinator.unreadNotificationCount)）", systemImage: "bell")
                }

                Divider()

                Button(role: .destructive) {
                    Task { await coordinator.logout(clearSavedCredential: false) }
                } label: {
                    Label("退出登录", systemImage: "rectangle.portrait.and.arrow.right")
                }

                if settings.autoLoginEnabled {
                    Button(role: .destructive) {
                        Task { await coordinator.logout(clearSavedCredential: true) }
                    } label: {
                        Label("退出并清除钥匙串密码", systemImage: "key.slash")
                    }
                }
            } label: {
                Image(systemName: "ellipsis.circle")
                    .font(.system(size: 16))
                    .foregroundStyle(p.subColor)
            }
            .menuStyle(.borderlessButton)
            .frame(width: 24)
        }
    }

    // MARK: - 顶部多标签栏

    private var tabStripBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(coordinator.tabs) { tab in
                    let desc = OaModuleCatalog.descriptor(for: tab.module)
                    let active = tab.key == coordinator.activeTabKey
                    HStack(spacing: 6) {
                        Button {
                            coordinator.selectTab(key: tab.key)
                        } label: {
                            HStack(spacing: 6) {
                                Image(systemName: desc.sfSymbol)
                                    .font(.system(size: 11.5))
                                    .foregroundStyle(active ? p.accentColor : p.subColor)
                                Text(desc.title)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: active ? .semibold : .regular))
                                    .foregroundStyle(active ? p.fgColor : p.subColor)
                                    .lineLimit(1)
                            }
                        }
                        .buttonStyle(.plain)

                        if coordinator.tabs.count > 1 {
                            Button {
                                coordinator.closeTab(key: tab.key)
                            } label: {
                                Image(systemName: "xmark")
                                    .font(.system(size: 9.5, weight: .semibold))
                                    .foregroundStyle(p.mutedColor)
                                    .frame(width: 16, height: 16)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(
                        active ? p.cardColor : Color.clear,
                        in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .strokeBorder(active ? p.lineStrongColor : Color.clear, lineWidth: 0.75)
                    )
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 6)
        }
        .background(p.feedColor.opacity(0.65))
    }

    // MARK: - 模块主内容路由

    @ViewBuilder
    private var detailContent: some View {
        switch coordinator.activeModule {
        case .work:
            HomeWorkbenchView(coordinator: coordinator)
        case .inbox:
            InboxView(coordinator: coordinator)
        case .orders:
            OrdersView(coordinator: coordinator)
        case .recon:
            ReconView(coordinator: coordinator)
        case .dash:
            DashboardView(coordinator: coordinator)
        case .goods:
            SupplyChainView(coordinator: coordinator)
        case .approve:
            ApproveSplitView(coordinator: coordinator)
        case .people:
            PersonnelView(coordinator: coordinator)
        case .tasks:
            TaskCenterView(coordinator: coordinator)
        case .assets:
            AssetWorkbenchView(mode: .materialLibrary, coordinator: coordinator)
        case .delivery:
            AssetWorkbenchView(mode: .customDelivery, coordinator: coordinator)
        default:
            StageModuleWorkspaceShell(module: coordinator.activeModule, coordinator: coordinator)
        }
    }
}

/// 阶段 3~6 业务模块占位壳（实时展示生效应用权限等级、数据可见范围与当前店铺范围，便于阶段 2 实机全链路验证权限路由）。
private struct StageModuleWorkspaceShell: View {
    let module: OaModule
    @Bindable var coordinator: AppCoordinator

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var stageBadgeText: String {
        switch module {
        case .orders, .recon, .goods, .dash: "阶段 3 · 电商与供应链域"
        case .approve, .people: "阶段 4 · 中台与管理域"
        case .tasks, .assets, .delivery: "阶段 5 · 视觉素材与定制交付域"
        case .settle, .im: "阶段 6 · 计件结算与企业消息"
        case .work, .inbox: "阶段 2 · 已完成"
        }
    }

    var body: some View {
        let desc = OaModuleCatalog.descriptor(for: module)
        let appCode = OaModuleCatalog.appCode(for: module)
        let grantLevel = appCode.map { coordinator.grants.level(for: $0) } ?? "base"

        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                HStack(spacing: 14) {
                    Image(systemName: desc.sfSymbol)
                        .font(.system(size: 26, weight: .semibold))
                        .foregroundStyle(p.accentColor)
                        .frame(width: 52, height: 52)
                        .background(p.accentSoftColor, in: RoundedRectangle(cornerRadius: 14))

                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 8) {
                            Text(desc.title)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(22), weight: .bold))
                                .foregroundStyle(p.fgColor)
                            YongboStatusPill(stageBadgeText, tone: .accent, settings: settings)
                        }
                        Text("权限校验已通过 · 应用码：\(appCode ?? "基础模块") · 当前等级：\(grantLevel)")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                            .foregroundStyle(p.subColor)
                    }
                    Spacer()
                }

                LazyVGrid(columns: [GridItem(.adaptive(minimum: 220), spacing: 14)], spacing: 14) {
                    YongboKpiCard(
                        title: "生效权限等级",
                        value: grantLevel,
                        subtitle: appCode ?? "全员基础能力",
                        sfSymbol: "checkmark.shield.fill",
                        tone: .good,
                        settings: settings
                    )
                    YongboKpiCard(
                        title: "当前店铺范围",
                        value: coordinator.scopeDisplayName,
                        subtitle: "scope_mode: \(coordinator.grants.visibility.shopScopeMode)",
                        sfSymbol: "storefront.fill",
                        tone: .accent,
                        settings: settings
                    )
                    YongboKpiCard(
                        title: "成本与结算可见",
                        value: coordinator.canViewCostData ? "允许查看" : "已脱敏隐藏",
                        subtitle: "settlement_visible: \(coordinator.grants.visibility.settlementVisible ? "true" : "false")",
                        sfSymbol: "eye.fill",
                        tone: coordinator.canViewCostData ? .good : .gold,
                        settings: settings
                    )
                }

                YongboEmptyStateCard(
                    symbol: desc.sfSymbol,
                    title: "「\(desc.title)」壳层路由与权限门禁已就绪",
                    detail: "当前阶段 2 已打通该模块的 8 应用权限裁剪、多标签切换、通知直达与店铺范围上下文；业务视图与专属后端接口将在对应开发阶段逐一落地。",
                    settings: settings,
                    actionTitle: "返回工作台首页",
                    action: { coordinator.openModule(.work) }
                )
            }
            .padding(28)
        }
        .background(p.bgColor)
    }
}
