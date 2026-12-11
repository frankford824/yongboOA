import SwiftUI
import YongboCore

/// 分级通知中心（完整对齐 d50d03d）：
/// - 三级优先级胶囊（紧急 / 重要 / 普通）、分类与单据号摘要；
/// - 时间分组（今天 / 昨天 / 近 7 天 / 月份 / 年份）+ 自动刷新的相对时间；
/// - 三种排序模式（最新时间 / 未读优先 / 紧急优先）+ 6 维筛选；
/// - 点击通知弹出预览详情弹窗，确认后再直达对应业务模块。
public struct InboxView: View {
    @Bindable var coordinator: AppCoordinator

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { context in
            let sections = coordinator.groupedNotifications(now: context.date)
            VStack(spacing: 0) {
                headerBar
                filterAndSortBar
                Divider().overlay(p.lineColor)

                if sections.isEmpty {
                    Spacer()
                    YongboEmptyStateCard(
                        symbol: "bell.slash",
                        title: coordinator.inboxFilter == .all ? "暂无通知" : "当前筛选条件下暂无通知",
                        detail: "有新的审批待办、任务退回、计件结算或人事提醒时，将第一时间实时同步至此。",
                        settings: settings,
                        actionTitle: coordinator.inboxFilter == .all ? nil : "查看全部通知",
                        action: coordinator.inboxFilter == .all ? nil : {
                            coordinator.inboxFilter = .all
                        }
                    )
                    .padding(32)
                    Spacer()
                } else {
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 18) {
                            ForEach(sections) { section in
                                VStack(alignment: .leading, spacing: 8) {
                                    HStack(spacing: 8) {
                                        Text(section.title)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                            .foregroundStyle(p.subColor)
                                        Text("\(section.items.count) 条")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                            .foregroundStyle(p.mutedColor)
                                        Rectangle()
                                            .fill(p.lineColor)
                                            .frame(height: 1)
                                    }
                                    .padding(.horizontal, 4)

                                    VStack(spacing: 8) {
                                        ForEach(section.items) { item in
                                            notificationRow(item, now: context.date)
                                        }
                                    }
                                }
                            }
                        }
                        .padding(.horizontal, 26)
                        .padding(.vertical, 18)
                    }
                }
            }
            .background(p.bgColor)
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 8) {
                    Text("通知中心")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(20), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    if coordinator.unreadNotificationCount > 0 {
                        YongboStatusPill("\(coordinator.unreadNotificationCount) 条未读", tone: .bad, settings: settings)
                    } else {
                        YongboStatusPill("全部已读", tone: .good, settings: settings)
                    }
                }
                Text("聚合主站协作、财务审批与资产计件三路通知，点击任意条目先预览详情再跳转模块")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Button {
                Task { await coordinator.refreshNotifications() }
            } label: {
                Label(coordinator.isRefreshingNotifications ? "同步中…" : "刷新", systemImage: "arrow.clockwise")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            .disabled(coordinator.isRefreshingNotifications)

            Button {
                coordinator.markAllNotificationsRead()
            } label: {
                Label("全部标为已读", systemImage: "checkmark.circle")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            .disabled(coordinator.unreadNotificationCount == 0)
        }
        .padding(.horizontal, 26)
        .padding(.top, 20)
        .padding(.bottom, 12)
    }

    private var filterAndSortBar: some View {
        HStack(spacing: 12) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(InboxFilter.allCases) { filter in
                        let selected = coordinator.inboxFilter == filter
                        let count = coordinator.notificationCount(for: filter)
                        Button {
                            withAnimation(.snappy(duration: 0.18)) {
                                coordinator.inboxFilter = filter
                            }
                        } label: {
                            HStack(spacing: 5) {
                                Text(filter.label)
                                Text("\(count)")
                                    .font(.system(size: settings.scaleUI(10.5), weight: .semibold, design: .rounded))
                                    .padding(.horizontal, 5)
                                    .padding(.vertical, 1)
                                    .background(selected ? p.accentColor.opacity(0.2) : p.lineColor.opacity(0.6), in: Capsule())
                            }
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: selected ? .semibold : .regular))
                            .foregroundStyle(selected ? p.accentColor : p.subColor)
                            .padding(.horizontal, 11)
                            .padding(.vertical, 6)
                            .background(selected ? p.accentSoftColor : p.feedColor, in: Capsule())
                            .overlay(
                                Capsule().strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.2 : 0.75)
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            Spacer()

            HStack(spacing: 6) {
                Image(systemName: "arrow.up.arrow.down")
                    .font(.caption)
                    .foregroundStyle(p.mutedColor)
                Picker("排序", selection: $coordinator.inboxSortMode) {
                    ForEach(NotificationSortMode.allCases) { mode in
                        Text(mode.label).tag(mode)
                    }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 240)
            }
        }
        .padding(.horizontal, 26)
        .padding(.bottom, 12)
    }

    private func notificationRow(_ item: NotificationItem, now: Date) -> some View {
        Button {
            coordinator.previewingNotification = item
        } label: {
            HStack(alignment: .top, spacing: 12) {
                Circle()
                    .fill(item.isRead ? p.lineStrongColor.opacity(0.35) : p.accentColor)
                    .frame(width: 8, height: 8)
                    .padding(.top, 6)

                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 8) {
                        NotificationPriorityBadge(priority: item.priority, settings: settings)
                        YongboStatusPill(item.category, tone: .neutral, settings: settings)
                        if !item.referenceCode.isEmpty {
                            Text(item.referenceCode)
                                .font(.system(size: settings.scaleUI(11), weight: .medium, design: .monospaced))
                                .foregroundStyle(p.subColor)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 5))
                        }
                        Spacer()
                        Text(NotificationHelper.formatRelativeTime(item.createdAt, now: now))
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.mutedColor)
                    }

                    Text(item.title)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: item.isRead ? .regular : .semibold))
                        .foregroundStyle(item.isRead ? p.subColor : p.fgColor)
                        .lineLimit(1)

                    Text(item.subtitle)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.mutedColor)
                        .lineLimit(2)
                }

                VStack(alignment: .trailing, spacing: 8) {
                    Image(systemName: "chevron.right")
                        .font(.caption)
                        .foregroundStyle(p.mutedColor)
                        .padding(.top, 4)

                    if item.targetModule != .inbox {
                        Text(OaModuleCatalog.descriptor(for: item.targetModule).title)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                            .foregroundStyle(p.accentColor)
                    }
                }
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .yongboSurface(settings: settings, cornerRadius: 13, interactive: true)
            .overlay(
                RoundedRectangle(cornerRadius: 13, style: .continuous)
                    .strokeBorder(
                        (!item.isRead && item.priority == .urgent) ? p.badColor.opacity(0.45) : Color.clear,
                        lineWidth: 1.2
                    )
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .contextMenu {
            Button("查看详情") {
                coordinator.previewingNotification = item
            }
            if item.targetModule != .inbox {
                Button("直接前往「\(OaModuleCatalog.descriptor(for: item.targetModule).title)」") {
                    coordinator.navigateToNotificationTarget(item)
                }
            }
            Divider()
            if item.isRead {
                Button("标为未读") { coordinator.markNotificationUnreadLocal(item) }
            } else {
                Button("标为已读") { coordinator.markNotificationRead(item) }
            }
        }
    }
}

/// 通知预览详情弹窗（对齐 d50d03d：先预览完整上下文与精准时间，确认后再直达模块）。
public struct NotificationPreviewSheet: View {
    let item: NotificationItem
    @Bindable var coordinator: AppCoordinator

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack(spacing: 8) {
                NotificationPriorityBadge(priority: item.priority, settings: settings)
                YongboStatusPill(item.category, tone: .neutral, settings: settings)
                if !item.referenceCode.isEmpty {
                    Text(item.referenceCode)
                        .font(.system(size: settings.scaleUI(11.5), weight: .semibold, design: .monospaced))
                        .foregroundStyle(p.fgColor)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 6))
                }
                Spacer()
                YongboStatusPill(item.isRead ? "已读" : "未读", tone: item.isRead ? .good : .accent, settings: settings)
            }

            VStack(alignment: .leading, spacing: 6) {
                Text(item.title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(18), weight: .bold))
                    .foregroundStyle(p.fgColor)
                    .textSelection(.enabled)

                HStack(spacing: 12) {
                    Label(NotificationHelper.formatRelativeTime(item.createdAt), systemImage: "clock")
                    Text("·")
                    Text(NotificationHelper.formatExactTime(item.createdAt))
                }
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
            }

            VStack(alignment: .leading, spacing: 8) {
                Text("通知详情")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .semibold))
                    .foregroundStyle(p.subColor)

                Text(item.detailSummary.isEmpty ? item.subtitle : item.detailSummary)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5)))
                    .foregroundStyle(p.fgColor)
                    .lineSpacing(5)
                    .textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(14)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))
            }

            HStack(spacing: 10) {
                if item.isRead {
                    Button {
                        coordinator.markNotificationUnreadLocal(item)
                    } label: {
                        Label("标为未读", systemImage: "envelope.badge")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                } else {
                    Button {
                        coordinator.markNotificationRead(item)
                    } label: {
                        Label("仅标为已读", systemImage: "checkmark")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                }

                Spacer()

                Button("关闭") {
                    coordinator.previewingNotification = nil
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))

                if item.targetModule != .inbox {
                    let targetTitle = OaModuleCatalog.descriptor(for: item.targetModule).title
                    Button {
                        coordinator.navigateToNotificationTarget(item)
                    } label: {
                        Label("直达「\(targetTitle)」", systemImage: "arrow.right.circle.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }
            }
        }
        .padding(24)
        .frame(width: 520)
        .onAppear {
            if !item.isRead {
                coordinator.markNotificationRead(item)
            }
        }
    }
}
