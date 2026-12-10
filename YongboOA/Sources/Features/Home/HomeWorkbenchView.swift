import SwiftUI
import YongboCore

/// 四域统一工作台首页（严格受 8 大应用权限与数据可见范围裁剪）。
public struct HomeWorkbenchView: View {
    @Bindable var coordinator: AppCoordinator

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var zhDateString: String {
        let df = DateFormatter()
        df.locale = Locale(identifier: "zh_CN")
        df.dateFormat = "今天 M 月 d 日 · EEEE"
        return df.string(from: Date())
    }

    private var greetingText: String {
        let hour = Calendar.current.component(.hour, from: Date())
        let prefix = switch hour {
        case 5..<12: "早上好"
        case 12..<14: "中午好"
        case 14..<18: "下午好"
        default: "晚上好"
        }
        return "\(prefix)，\(coordinator.currentUserDisplayName)"
    }

    private var visibleAlerts: [OaDataAlertRecord] {
        guard coordinator.canAccess(module: .orders) || coordinator.canAccess(module: .goods) || coordinator.canAccess(module: .settle) else {
            return []
        }
        return coordinator.homeAlerts.filter { alert in
            guard coordinator.canAccess(module: alert.targetModule) else { return false }
            if !coordinator.canViewCostData && OaDataAlertRecord.isCostOrProfitText(alert.title + alert.detail) {
                return false
            }
            return true
        }
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                heroHeader
                kpiOverviewStrip
                domainLauncherGrid
                briefCardsGrid
            }
            .padding(.horizontal, 26)
            .padding(.vertical, 22)
        }
        .background(p.bgColor)
    }

    private var heroHeader: some View {
        HStack(alignment: .top, spacing: 16) {
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 8) {
                    if coordinator.showShopScopeSelector {
                        YongboStatusPill(coordinator.scopeDisplayName, tone: .accent, settings: settings, icon: "storefront")
                    }
                    if coordinator.isDemoMode {
                        YongboStatusPill("离线演示", tone: .gold, settings: settings, icon: "sparkles")
                    } else {
                        YongboStatusPill(
                            coordinator.realtimeConnected ? "实时推送在线" : "15s 降级轮询",
                            tone: coordinator.realtimeConnected ? .good : .neutral,
                            settings: settings,
                            icon: coordinator.realtimeConnected ? "dot.radiowaves.left.and.right" : "arrow.triangle.2.circlepath"
                        )
                    }
                    Text(zhDateString)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.mutedColor)
                }

                Text(greetingText)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(24), weight: .bold))
                    .foregroundStyle(p.fgColor)

                Text("\(coordinator.currentUserDepartment) · 快捷进入你已授权的业务域工作台")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.subColor)
            }

            Spacer()

            HStack(spacing: 10) {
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
                        Label("切换演示岗位", systemImage: "person.2.badge.key")
                    }
                    .buttonStyle(.glass)
                }

                Button {
                    Task { await coordinator.refreshCurrentContext() }
                } label: {
                    Label("刷新工作台", systemImage: "arrow.clockwise")
                }
                .buttonStyle(.glass)
            }
        }
    }

    private var kpiOverviewStrip: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 200), spacing: 14)], spacing: 14) {
            YongboKpiCard(
                title: "未读通知",
                value: "\(coordinator.unreadNotificationCount)",
                subtitle: "支持分级预览与一键直达",
                sfSymbol: "bell.badge.fill",
                tone: coordinator.unreadNotificationCount > 0 ? .bad : .good,
                settings: settings
            ) {
                coordinator.openModule(.inbox)
            }

            if coordinator.canAccess(module: .approve) {
                YongboKpiCard(
                    title: "待办审批",
                    value: "\(coordinator.pendingApprovalCount)",
                    subtitle: "财务报销与入职审批待处理",
                    sfSymbol: "checkmark.seal.fill",
                    tone: coordinator.pendingApprovalCount > 0 ? .gold : .neutral,
                    settings: settings
                ) {
                    coordinator.openModule(.approve)
                }
            }

            if coordinator.canAccess(module: .tasks) {
                YongboKpiCard(
                    title: "待关注设计任务",
                    value: "\(coordinator.pendingTaskCount)",
                    subtitle: "待审核与已退回设计稿件",
                    sfSymbol: "checklist",
                    tone: coordinator.pendingTaskCount > 0 ? .accent : .neutral,
                    settings: settings
                ) {
                    coordinator.openModule(.tasks)
                }
            }

            if coordinator.canAccess(module: .recon) || coordinator.canAccess(module: .goods) {
                YongboKpiCard(
                    title: "经营与库存提醒",
                    value: "\(visibleAlerts.count)",
                    subtitle: coordinator.canViewCostData ? "含毛利/成本覆盖率监控" : "已按权限隐藏成本敏感项",
                    sfSymbol: "exclamationmark.shield.fill",
                    tone: visibleAlerts.isEmpty ? .good : .gold,
                    settings: settings
                ) {
                    coordinator.openModule(coordinator.canAccess(module: .recon) ? .recon : .goods)
                }
            }
        }
    }

    private var domainLauncherGrid: some View {
        let domains: [(name: String, subtitle: String, icon: String, group: String)] = [
            ("电商与供应链", "订单履约、店铺对账 P&L、供应链 360°", "shippingbox.fill", "电商与供应链"),
            ("商品视觉与素材", "设计任务协作与成品素材库浏览", "photo.stack.fill", "商品视觉与素材"),
            ("定制交付与计件", "定制交稿台与计件结算补录", "tray.and.arrow.up.fill", "定制交付与计件"),
            ("中台与管理", "财务审批、组织人事授权与经营看板", "building.2.fill", "中台与管理")
        ]

        let visibleDomains = domains.compactMap { domain -> (name: String, subtitle: String, icon: String, modules: [ModuleDescriptor])? in
            let mods = coordinator.visibleModules(in: domain.group)
            return mods.isEmpty ? nil : (domain.name, domain.subtitle, domain.icon, mods)
        }

        return VStack(alignment: .leading, spacing: 10) {
            Text("四域业务入口")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                .foregroundStyle(p.fgColor)

            if visibleDomains.isEmpty {
                YongboEmptyStateCard(
                    symbol: "lock.shield",
                    title: "暂未分配业务域应用",
                    detail: "请联系管理员在「组织与人员 → 应用授权」为您配置岗位预设。",
                    settings: settings
                )
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 320), spacing: 14)], spacing: 14) {
                    ForEach(visibleDomains, id: \.name) { domain in
                        VStack(alignment: .leading, spacing: 12) {
                            HStack(spacing: 10) {
                                Image(systemName: domain.icon)
                                    .font(.system(size: 16, weight: .semibold))
                                    .foregroundStyle(p.accentColor)
                                    .frame(width: 32, height: 32)
                                    .background(p.accentSoftColor, in: RoundedRectangle(cornerRadius: 9))

                                VStack(alignment: .leading, spacing: 2) {
                                    Text(domain.name)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                                        .foregroundStyle(p.fgColor)
                                    Text(domain.subtitle)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                        .foregroundStyle(p.mutedColor)
                                }
                            }

                            HStack(spacing: 8) {
                                ForEach(domain.modules) { mod in
                                    Button {
                                        coordinator.openModule(mod.module)
                                    } label: {
                                        Label(mod.title, systemImage: mod.sfSymbol)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                                    }
                                    .buttonStyle(.glass)
                                }
                            }
                        }
                        .padding(16)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .yongboSurface(settings: settings, cornerRadius: 15)
                    }
                }
            }
        }
    }

    private var briefCardsGrid: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 360), spacing: 14)], spacing: 14) {
            recentNotificationsCard

            if coordinator.canAccess(module: .approve) {
                pendingApprovalsCard
            }

            if coordinator.canAccess(module: .tasks) {
                pendingTasksCard
            }

            if !visibleAlerts.isEmpty {
                alertsCard
            }
        }
    }

    private var recentNotificationsCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Label("最新重要通知", systemImage: "bell.badge")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button("进入通知中心") {
                    coordinator.openModule(.inbox)
                }
                .buttonStyle(.plain)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.accentColor)
            }

            let top = Array(NotificationHelper.sort(coordinator.notifications, mode: .unread).prefix(4))
            if top.isEmpty {
                Text("当前暂无未读通知，有新动态将自动实时同步。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 12)
            } else {
                ForEach(top) { item in
                    Button {
                        coordinator.previewingNotification = item
                    } label: {
                        HStack(spacing: 10) {
                            Circle()
                                .fill(item.isRead ? Color.clear : p.accentColor)
                                .frame(width: 7, height: 7)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(item.title)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: item.isRead ? .regular : .semibold))
                                    .foregroundStyle(p.fgColor)
                                    .lineLimit(1)
                                Text(item.subtitle)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                    .foregroundStyle(p.mutedColor)
                                    .lineLimit(1)
                            }
                            Spacer()
                            NotificationPriorityBadge(priority: item.priority, settings: settings)
                        }
                        .padding(.vertical, 6)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .yongboSurface(settings: settings, cornerRadius: 15)
    }

    private var pendingApprovalsCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Label("财务审批待办", systemImage: "checkmark.seal")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button("全部审批") { coordinator.openModule(.approve) }
                    .buttonStyle(.plain)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.accentColor)
            }

            let pending = coordinator.homeBills.filter { $0.state == "待审批" }
            if pending.isEmpty {
                Text("暂无待审批单据。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 12)
            } else {
                ForEach(pending.prefix(4)) { bill in
                    Button {
                        coordinator.openModule(.approve)
                    } label: {
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(bill.title)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                                    .foregroundStyle(p.fgColor)
                                Text("\(bill.id) · \(bill.applicant)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()
                            Text("¥\(bill.amount)")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                .foregroundStyle(p.fgColor)
                        }
                        .padding(.vertical, 6)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .yongboSurface(settings: settings, cornerRadius: 15)
    }

    private var pendingTasksCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Label("设计任务动态", systemImage: "checklist")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button("进入任务中心") { coordinator.openModule(.tasks) }
                    .buttonStyle(.plain)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.accentColor)
            }

            if coordinator.homeTasks.isEmpty {
                Text("当前暂无进行中的设计任务。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(.vertical, 12)
            } else {
                ForEach(coordinator.homeTasks.prefix(4)) { task in
                    Button {
                        coordinator.openModule(.tasks)
                    } label: {
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(task.title)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                                    .foregroundStyle(p.fgColor)
                                    .lineLimit(1)
                                Text("\(task.id) · \(task.shop) · \(task.assignee) · \(task.dueLabel)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                    .foregroundStyle(p.mutedColor)
                                    .lineLimit(1)
                            }
                            Spacer()
                            YongboStatusPill(
                                task.state,
                                tone: task.state == "已退回" ? .bad : (task.state == "待审核" ? .gold : .neutral),
                                settings: settings
                            )
                        }
                        .padding(.vertical, 6)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .yongboSurface(settings: settings, cornerRadius: 15)
    }

    private var alertsCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Label("经营与异常预警", systemImage: "exclamationmark.triangle")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                .foregroundStyle(p.fgColor)

            ForEach(visibleAlerts) { alert in
                Button {
                    coordinator.openModule(alert.targetModule)
                } label: {
                    HStack(alignment: .top, spacing: 10) {
                        Image(systemName: alert.severity == "critical" ? "xmark.octagon.fill" : "exclamationmark.triangle.fill")
                            .foregroundStyle(alert.severity == "critical" ? p.badColor : p.goldColor)
                            .padding(.top, 2)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(alert.title)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                .foregroundStyle(p.fgColor)
                            Text(alert.detail)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                .foregroundStyle(p.subColor)
                        }
                        Spacer()
                        Image(systemName: "chevron.right")
                            .font(.caption)
                            .foregroundStyle(p.mutedColor)
                    }
                    .padding(.vertical, 6)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .yongboSurface(settings: settings, cornerRadius: 15)
    }
}
