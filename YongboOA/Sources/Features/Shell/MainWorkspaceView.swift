import SwiftUI
import YongboCore

/// 主工作区壳层（对齐 Windows MainWindow + SidebarView + TabStripView + 28px 底部状态栏，同时保持 macOS 26 原生质感）：
/// - 消除 NavigationSplitView 侧边栏系统 vibrancy 与纸墨皮肤打架问题；
/// - 顶部工具栏精炼简洁，避免超长自定义按钮被系统挤压截断；
/// - 底部状态栏实时显示连接态、服务器主机、当前视角与快捷键提示。
public struct MainWorkspaceView: View {
    @Bindable var coordinator: AppCoordinator
    @Environment(\.openSettings) private var openSettings

    @State private var showAppearancePopover: Bool = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        HStack(spacing: 0) {
            sidebarContent
                .frame(width: min(max(settings.sidebarWidth, 208), 260))
                .frame(maxHeight: .infinity)

            Rectangle()
                .fill(p.lineColor)
                .frame(width: 1)

            VStack(spacing: 0) {
                tabStripBar
                Rectangle().fill(p.lineColor).frame(height: 1)
                detailContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                Rectangle().fill(p.lineColor).frame(height: 1)
                bottomStatusBar
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(p.bgColor)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(p.bgColor)
        .navigationTitle(OaModuleCatalog.descriptor(for: coordinator.activeModule).title)
        .toolbar {
            ToolbarItem(placement: .principal) {
                Button {
                    coordinator.isGlobalSearchPresented = true
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "magnifyingglass")
                            .font(.system(size: 12))
                        Text("搜索单据、任务或模块…")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        Text("⌘K")
                            .font(.system(size: 10, weight: .semibold, design: .monospaced))
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(p.lineColor.opacity(0.75), in: RoundedRectangle(cornerRadius: 4))
                    }
                    .foregroundStyle(p.subColor)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 4)
                }
                .buttonStyle(.plain)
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
                    Text("Aa")
                        .font(.system(size: 13, weight: .bold))
                }
                .help("外观与排版（皮肤 / 点睛色 / 字体 / 缩放）")
                .popover(isPresented: $showAppearancePopover, arrowEdge: .bottom) {
                    AppearancePopoverView(settings: settings)
                }

                // 顶栏通知铃铛：原生 SF Symbols .symbolEffect(.wiggle) + .contentTransition(.numericText())
                Button {
                    coordinator.openModule(.inbox)
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: coordinator.unreadNotificationCount > 0 ? "bell.badge.fill" : "bell")
                            .symbolEffect(.wiggle, value: coordinator.bellWiggleTrigger)
                            .foregroundStyle(coordinator.unreadNotificationCount > 0 ? p.accentColor : p.fgColor)

                        if coordinator.unreadNotificationCount > 0 {
                            Text(coordinator.unreadNotificationCount > 99 ? "99+" : "\(coordinator.unreadNotificationCount)")
                                .font(.system(size: 10.5, weight: .bold, design: .rounded))
                                .contentTransition(.numericText())
                                .foregroundStyle(Color.white)
                                .padding(.horizontal, 5.5)
                                .padding(.vertical, 1)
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

    // MARK: - 左侧导航栏（消除系统侧栏色差，精准遵循 6 套主题色板）

    private var sidebarContent: some View {
        VStack(spacing: 0) {
            // 品牌顶头
            HStack(spacing: 9) {
                YongboBrandMark(size: 24)
                VStack(alignment: .leading, spacing: 0) {
                    Text("永箔工作台")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    Text(coordinator.isDemoMode ? "离线演示" : "v1.0.3")
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundStyle(p.mutedColor)
                }
                Spacer()
            }
            .padding(.horizontal, 14)
            .padding(.top, 10)
            .padding(.bottom, 10)

            if coordinator.showShopScopeSelector {
                shopScopeSelector
                    .padding(.horizontal, 10)
                    .padding(.bottom, 8)
            }

            Divider().overlay(p.lineColor)

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    ForEach(OaModuleCatalog.groups, id: \.self) { group in
                        let items = coordinator.visibleModules(in: group)
                        if !items.isEmpty {
                            VStack(alignment: .leading, spacing: 2) {
                                if !group.isEmpty {
                                    Text(group)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11), weight: .semibold))
                                        .foregroundStyle(p.mutedColor)
                                        .padding(.horizontal, 10)
                                        .padding(.bottom, 2)
                                }

                                ForEach(items) { item in
                                    SidebarNavRow(
                                        descriptor: item,
                                        isActive: coordinator.activeModule == item.module,
                                        badgeCount: badgeCount(for: item.module),
                                        settings: settings
                                    ) {
                                        coordinator.openModule(item.module)
                                    }
                                }
                            }
                        }
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 10)
            }
            .scrollContentBackground(.hidden)

            Divider().overlay(p.lineColor)
            sidebarFooter
                .padding(12)
        }
        .background(p.feedColor)
    }

    private func badgeCount(for module: OaModule) -> Int {
        switch module {
        case .approve: coordinator.pendingApprovalCount
        case .tasks: coordinator.pendingTaskCount
        case .inbox: coordinator.unreadNotificationCount
        default: 0
        }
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
                    Text("店铺范围")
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
            .padding(.vertical, 7)
            .background(p.cardColor, in: RoundedRectangle(cornerRadius: 9, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).strokeBorder(p.lineColor, lineWidth: 1))
        }
        .menuStyle(.borderlessButton)
    }

    private var sidebarFooter: some View {
        HStack(spacing: 10) {
            ZStack {
                Circle()
                    .fill(p.accentGradient)
                    .frame(width: 30, height: 30)
                Text(String(coordinator.currentUserDisplayName.prefix(1)))
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .bold))
                    .foregroundStyle(Color.white)
            }

            VStack(alignment: .leading, spacing: 1) {
                Text(coordinator.currentUserDisplayName)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                    .lineLimit(1)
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
                    .font(.system(size: 15))
                    .foregroundStyle(p.subColor)
            }
            .menuStyle(.borderlessButton)
            .frame(width: 24)
        }
    }

    // MARK: - 顶部多标签栏（对齐 Windows TabStripView：40px 精致高度、悬停高亮与右键关闭）

    private var tabStripBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(coordinator.tabs) { tab in
                    WorkspaceTabPill(
                        tab: tab,
                        isActive: tab.key == coordinator.activeTabKey,
                        canClose: coordinator.tabs.count > 1,
                        settings: settings,
                        onSelect: { coordinator.selectTab(key: tab.key) },
                        onClose: { coordinator.closeTab(key: tab.key) },
                        onCloseOthers: {
                            coordinator.tabs = [tab]
                            coordinator.selectTab(key: tab.key)
                        }
                    )
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 6)
        }
        .frame(height: 40)
        .background(p.feedColor)
    }

    // MARK: - 28px 底部状态栏（对齐 Windows MainWindow 底部状态栏）

    private var bottomStatusBar: some View {
        HStack(spacing: 12) {
            HStack(spacing: 6) {
                Circle()
                    .fill(coordinator.isDemoMode ? p.goldColor : (coordinator.realtimeConnected ? p.goodColor : p.mutedColor))
                    .frame(width: 7, height: 7)
                Text(coordinator.isDemoMode ? "离线演示模式" : (coordinator.realtimeConnected ? "实时推送已连接" : "轮询同步中"))
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                    .foregroundStyle(p.subColor)
            }

            Text("·").foregroundStyle(p.mutedColor)

            Text(settings.currentShopName)
                .font(.system(size: 11, design: .monospaced))
                .foregroundStyle(p.mutedColor)

            if coordinator.showShopScopeSelector {
                Text("·").foregroundStyle(p.mutedColor)
                Text("范围：\(coordinator.scopeDisplayName)")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Text("⌘K 全局查找 · ⌘R 刷新 · ⌘W 关闭标签")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10.5)))
                .foregroundStyle(p.mutedColor)
        }
        .padding(.horizontal, 14)
        .frame(height: 28)
        .background(p.feedColor)
    }

    // MARK: - 全量 13 模块主内容路由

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
        case .settle:
            SettlementWorkbenchView(coordinator: coordinator)
        case .im:
            ImView(coordinator: coordinator)
        }
    }
}

private struct SidebarNavRow: View {
    let descriptor: ModuleDescriptor
    let isActive: Bool
    let badgeCount: Int
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            HStack(spacing: 9) {
                RoundedRectangle(cornerRadius: 2)
                    .fill(isActive ? p.accentColor : Color.clear)
                    .frame(width: 3, height: 15)

                Image(systemName: descriptor.sfSymbol)
                    .font(.system(size: settings.scaleUI(13), weight: isActive ? .semibold : .regular))
                    .foregroundStyle(isActive ? p.accentColor : p.subColor)
                    .frame(width: 18)

                Text(descriptor.title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: isActive ? .semibold : .regular))
                    .foregroundStyle(isActive ? p.fgColor : p.subColor)
                    .lineLimit(1)

                Spacer(minLength: 4)

                if badgeCount > 0 {
                    Text(badgeCount > 99 ? "99+" : "\(badgeCount)")
                        .font(.system(size: 10, weight: .bold, design: .rounded))
                        .contentTransition(.numericText())
                        .foregroundStyle(isActive ? Color.white : p.accentFgColor)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(isActive ? p.accentColor : p.accentSoftColor, in: Capsule())
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 6.5)
            .background(
                isActive ? p.accentSoftColor : (isHovered ? p.cardColor.opacity(0.85) : Color.clear),
                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

private struct WorkspaceTabPill: View {
    let tab: WorkspaceTab
    let isActive: Bool
    let canClose: Bool
    let settings: AppSettings
    let onSelect: () -> Void
    let onClose: () -> Void
    let onCloseOthers: () -> Void

    @State private var isHovered = false

    var body: some View {
        let p = settings.currentPalette
        let desc = OaModuleCatalog.descriptor(for: tab.module)

        HStack(spacing: 6) {
            Button(action: onSelect) {
                HStack(spacing: 6) {
                    Image(systemName: desc.sfSymbol)
                        .font(.system(size: 11.5))
                        .foregroundStyle(isActive ? p.accentColor : p.subColor)
                    Text(desc.title)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: isActive ? .semibold : .regular))
                        .foregroundStyle(isActive ? p.fgColor : p.subColor)
                        .lineLimit(1)
                }
            }
            .buttonStyle(.plain)

            if canClose {
                Button(action: onClose) {
                    Image(systemName: "xmark")
                        .font(.system(size: 9, weight: .bold))
                        .foregroundStyle(isHovered || isActive ? p.subColor : p.mutedColor.opacity(0.65))
                        .frame(width: 15, height: 15)
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 5)
        .background(
            isActive ? p.cardColor : (isHovered ? p.cardColor.opacity(0.6) : Color.clear),
            in: RoundedRectangle(cornerRadius: 7, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .strokeBorder(isActive ? p.lineStrongColor : Color.clear, lineWidth: 1)
        )
        .onHover { isHovered = $0 }
        .contextMenu {
            if canClose {
                Button("关闭当前标签", action: onClose)
                Button("关闭其他标签", action: onCloseOthers)
            }
        }
    }
}
