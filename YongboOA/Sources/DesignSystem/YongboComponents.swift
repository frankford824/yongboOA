import SwiftUI
import YongboCore

public enum SemanticTone {
    case accent
    case good
    case gold
    case bad
    case neutral
}

public struct HomeMetricItem: Identifiable, Equatable, Sendable {
    public let id: String
    public let label: String
    public let value: String
    public let sub: String
    public let goldTop: Bool

    public init(id: String = UUID().uuidString, label: String, value: String, sub: String, goldTop: Bool = false) {
        self.id = id
        self.label = label
        self.value = value
        self.sub = sub
        self.goldTop = goldTop
    }
}

/// 对齐 Windows UiHelpers.StatusPill（按中文业务状态自动匹配语义色）。
public struct YongboStatusPill: View {
    let text: String
    let tone: SemanticTone?
    let settings: AppSettings
    var icon: String? = nil

    public init(_ text: String, tone: SemanticTone? = nil, settings: AppSettings, icon: String? = nil) {
        self.text = text
        self.tone = tone
        self.settings = settings
        self.icon = icon
    }

    private var resolvedTone: SemanticTone {
        if let tone { return tone }
        switch text {
        case "待审核", "上传中", "待复核", "待确认", "试用", "待离职", "待关注", "部分入库":
            return .gold
        case "已退回", "失败", "待审批", "缺成本", "未读", "刷单", "高优", "已作废":
            return .bad
        case "已完成", "已付款", "完成", "已确认", "已审核", "已通过", "已发放", "已核实", "已入库", "在职", "正式", "正常", "已恢复":
            return .good
        case "设计中", "无计件", "提示":
            return .accent
        default:
            return text.hasSuffix("%") ? .gold : .neutral
        }
    }

    public var body: some View {
        let p = settings.currentPalette
        let (fg, bg): (Color, Color) = switch resolvedTone {
        case .accent: (p.accentFgColor, p.accentSoftColor)
        case .good: (p.goodColor, p.goodBgColor)
        case .gold: (p.goldColor, p.goldBgColor)
        case .bad: (p.badColor, p.badBgColor)
        case .neutral: (p.subColor, Color.gray.opacity(p.isDark ? 0.22 : 0.12))
        }

        HStack(spacing: 4) {
            if let icon {
                Image(systemName: icon)
                    .font(.system(size: settings.scaleUI(10), weight: .semibold))
            }
            Text(text)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10.5), weight: .bold))
                .lineLimit(1)
        }
        .foregroundStyle(fg)
        .padding(.horizontal, 7)
        .padding(.vertical, 2.5)
        .background(bg, in: RoundedRectangle(cornerRadius: 5, style: .continuous))
    }
}

/// 对齐 Windows UiHelpers.AnchorPill（金色底+金色粗体，用于店铺范围锚点）。
public struct YongboAnchorPill: View {
    let text: String
    let settings: AppSettings

    public var body: some View {
        let p = settings.currentPalette
        Text(text)
            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10.5), weight: .bold))
            .foregroundStyle(p.goldColor)
            .padding(.horizontal, 8)
            .padding(.vertical, 2.5)
            .background(p.goldBgColor, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
    }
}

/// 对齐 Windows OrdersLookupView.PlatformChip（平台彩色标识小标签）。
public struct YongboPlatformChip: View {
    let platform: String
    let settings: AppSettings

    public var body: some View {
        let lower = platform.lowercased()
        let tint: Color = if lower.contains("天猫") || lower.contains("tmall") {
            Color(.sRGB, red: 0.86, green: 0.18, blue: 0.24, opacity: 1)
        } else if lower.contains("淘宝") || lower.contains("taobao") {
            Color(.sRGB, red: 0.92, green: 0.42, blue: 0.12, opacity: 1)
        } else if lower.contains("拼多多") || lower.contains("pdd") {
            Color(.sRGB, red: 0.85, green: 0.22, blue: 0.22, opacity: 1)
        } else if lower.contains("小红书") || lower.contains("xhs") {
            Color(.sRGB, red: 0.90, green: 0.16, blue: 0.28, opacity: 1)
        } else if lower.contains("抖音") || lower.contains("dy") {
            Color(.sRGB, red: 0.22, green: 0.50, blue: 0.86, opacity: 1)
        } else {
            settings.currentPalette.subColor
        }

        let shortText: String = {
            let trimmed = platform.trimmingCharacters(in: .whitespacesAndNewlines)
            if trimmed.isEmpty { return "店铺" }
            if trimmed.contains("淘宝天猫") || (lower.contains("淘宝") && lower.contains("天猫")) { return "淘天" }
            if lower.contains("天猫") || lower.contains("tmall") { return "天猫" }
            if lower.contains("淘宝") || lower.contains("taobao") { return "淘宝" }
            if lower.contains("拼多多") || lower.contains("pdd") { return "拼多多" }
            if lower.contains("小红书") || lower.contains("xhs") { return "小红书" }
            if lower.contains("抖音") || lower.contains("dy") { return "抖音" }
            if lower.contains("1688") { return "1688" }
            if lower.contains("京东") || lower.contains("jd") { return "京东" }
            return trimmed.count <= 3 ? trimmed : String(trimmed.prefix(2))
        }()
        Text(shortText)
            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(10), weight: .bold))
            .foregroundStyle(tint)
            .padding(.horizontal, 5.5)
            .padding(.vertical, 2)
            .background(tint.opacity(0.13), in: RoundedRectangle(cornerRadius: 4, style: .continuous))
    }
}

/// 对齐 Windows UiHelpers.QuietButton（选中态实底微边框，未选中态柔和卡片底，带无闪烁悬停）。
public struct YongboQuietButton: View {
    let title: String
    let active: Bool
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    public init(_ title: String, active: Bool = false, settings: AppSettings, action: @escaping () -> Void) {
        self.title = title
        self.active = active
        self.settings = settings
        self.action = action
    }

    public var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            Text(title)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: active ? .semibold : .medium))
                .foregroundStyle(active ? p.accentFgColor : p.fgColor)
                .lineLimit(1)
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .background(
                    active ? p.accentSoftColor : (isHovered ? p.feedColor : p.cardColor),
                    in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 7, style: .continuous)
                        .strokeBorder(active ? p.accentLineColor : p.lineColor, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

/// 对齐 Windows UiHelpers.PrimaryButton（品牌点睛色渐变主按钮）。
public struct YongboPrimaryButton: View {
    let title: String
    let settings: AppSettings
    var icon: String? = nil
    let action: () -> Void

    @State private var isHovered = false

    public init(_ title: String, settings: AppSettings, icon: String? = nil, action: @escaping () -> Void) {
        self.title = title
        self.settings = settings
        self.icon = icon
        self.action = action
    }

    public var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            HStack(spacing: 6) {
                if let icon {
                    Image(systemName: icon)
                        .font(.system(size: settings.scaleUI(12), weight: .semibold))
                }
                Text(title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                    .lineLimit(1)
            }
            .foregroundStyle(Color.white)
            .padding(.horizontal, 13)
            .padding(.vertical, 6.5)
            .background(p.accentGradient, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
            .opacity(isHovered ? 0.92 : 1.0)
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

/// 统一按钮样式（对齐 Windows UiHelpers.PrimaryButton / QuietButton / DangerButton，替代内容区里易发糊截断的 .glass）。
public enum YongboButtonVariant {
    case primary
    case secondary
    case destructive
}

public struct YongboButtonStyle: ButtonStyle {
    let variant: YongboButtonVariant
    let settings: AppSettings

    public init(_ variant: YongboButtonVariant = .secondary, settings: AppSettings) {
        self.variant = variant
        self.settings = settings
    }

    public func makeBody(configuration: Configuration) -> some View {
        let p = settings.currentPalette
        let fg: Color = switch variant {
        case .primary: Color.white
        case .secondary: p.fgColor
        case .destructive: p.badColor
        }
        let bg: AnyShapeStyle = switch variant {
        case .primary: AnyShapeStyle(p.accentGradient)
        case .secondary: AnyShapeStyle(configuration.isPressed ? p.feedColor : p.cardColor)
        case .destructive: AnyShapeStyle(p.badBgColor)
        }
        let border: Color = switch variant {
        case .primary: Color.clear
        case .secondary: p.lineColor
        case .destructive: p.badColor.opacity(0.35)
        }

        configuration.label
            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: variant == .primary ? .semibold : .medium))
            .foregroundStyle(fg)
            .lineLimit(1)
            .padding(.horizontal, 12)
            .padding(.vertical, 6.5)
            .background(bg, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .strokeBorder(border, lineWidth: 1)
            )
            .opacity(configuration.isPressed ? 0.84 : 1.0)
            .contentShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
    }
}

/// 对齐 Windows UiHelpers.GhostButton（右对齐轻文字链接按钮）。
public struct YongboGhostButton: View {
    let title: String
    let settings: AppSettings
    let action: () -> Void

    @State private var isHovered = false

    public init(_ title: String, settings: AppSettings, action: @escaping () -> Void) {
        self.title = title
        self.settings = settings
        self.action = action
    }

    public var body: some View {
        let p = settings.currentPalette
        Button(action: action) {
            Text(title)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                .foregroundStyle(isHovered ? p.accentColor : p.subColor)
                .padding(.horizontal, 6)
                .padding(.vertical, 3)
                .background(isHovered ? p.accentSoftColor.opacity(0.6) : Color.clear, in: RoundedRectangle(cornerRadius: 6))
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

/// 对齐 Windows OperationsViews.BuildMetricsRow（等宽核心经营指标条，首卡带 2.5pt 金色渐变顶边）。
public struct YongboMetricsRow: View {
    let metrics: [HomeMetricItem]
    let settings: AppSettings

    public var body: some View {
        let p = settings.currentPalette
        let cols = Array(repeating: GridItem(.flexible(), spacing: 10), count: min(max(metrics.count, 1), 4))
        LazyVGrid(columns: cols, spacing: 10) {
            ForEach(metrics) { metric in
                VStack(alignment: .leading, spacing: 0) {
                    if metric.goldTop {
                        LinearGradient(
                            colors: [p.goldColor, p.goldColor.opacity(0)],
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                        .frame(height: 2.5)
                    } else {
                        Color.clear.frame(height: 2.5)
                    }

                    VStack(alignment: .leading, spacing: 4) {
                        Text(metric.label)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                            .foregroundStyle(p.mutedColor)
                            .lineLimit(1)

                        Text(metric.value)
                            .font(.system(size: settings.scaleUI(20), weight: .bold, design: .monospaced))
                            .foregroundStyle(p.fgColor)
                            .lineLimit(1)
                            .minimumScaleFactor(0.75)
                            .contentTransition(.numericText())

                        Text(metric.sub)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                            .foregroundStyle(p.mutedColor)
                            .lineLimit(1)
                    }
                    .padding(.horizontal, 15)
                    .padding(.top, 12)
                    .padding(.bottom, 14)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .background(p.cardColor, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(p.lineColor, lineWidth: 1))
                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
            }
        }
    }
}

public struct NotificationPriorityBadge: View {
    let priority: NotificationPriority
    let settings: AppSettings

    public var body: some View {
        let tone: SemanticTone = switch priority {
        case .urgent: .bad
        case .high: .gold
        case .normal: .neutral
        }
        let icon: String = switch priority {
        case .urgent: "exclamationmark.triangle.fill"
        case .high: "bolt.fill"
        case .normal: "bell"
        }
        YongboStatusPill(priority.label, tone: tone, settings: settings, icon: icon)
    }
}

public struct YongboKpiCard: View {
    let title: String
    let value: String
    let subtitle: String
    let sfSymbol: String
    let tone: SemanticTone
    let settings: AppSettings
    var onTap: (() -> Void)? = nil

    @State private var isHovered = false

    public var body: some View {
        let p = settings.currentPalette
        let tint: Color = switch tone {
        case .accent: p.accentColor
        case .good: p.goodColor
        case .gold: p.goldColor
        case .bad: p.badColor
        case .neutral: p.subColor
        }

        let content = VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)
                    .lineLimit(1)
                Spacer()
                Image(systemName: sfSymbol)
                    .font(.system(size: settings.scaleUI(13.5), weight: .semibold))
                    .foregroundStyle(tint)
            }

            Text(value)
                .font(.system(size: settings.scaleUI(21), weight: .bold, design: .monospaced))
                .foregroundStyle(p.fgColor)
                .lineLimit(1)
                .minimumScaleFactor(0.75)
                .contentTransition(.numericText())

            Text(subtitle)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                .foregroundStyle(p.mutedColor)
                .lineLimit(1)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(isHovered && onTap != nil ? p.feedColor : p.cardColor, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(p.lineColor, lineWidth: 1))

        if let onTap {
            Button(action: onTap) {
                content
            }
            .buttonStyle(.plain)
            .onHover { isHovered = $0 }
        } else {
            content
        }
    }
}

public struct YongboEmptyStateCard: View {
    let symbol: String
    let title: String
    let detail: String
    let settings: AppSettings
    var actionTitle: String? = nil
    var action: (() -> Void)? = nil

    public var body: some View {
        let p = settings.currentPalette
        VStack(spacing: 12) {
            Image(systemName: symbol)
                .font(.system(size: 34, weight: .light))
                .foregroundStyle(p.mutedColor)
                .symbolRenderingMode(.hierarchical)

            Text(title)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15), weight: .semibold))
                .foregroundStyle(p.fgColor)

            Text(detail)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                .foregroundStyle(p.subColor)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 360)

            if let actionTitle, let action {
                YongboQuietButton(actionTitle, active: true, settings: settings, action: action)
                    .padding(.top, 4)
            }
        }
        .padding(32)
        .frame(maxWidth: .infinity)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }
}

/// 顶栏 / 侧边栏通用外观切换浮层（6 皮肤 × 3 点睛色 × 字体 × 缩放 × 液态玻璃模式）。
public struct AppearancePopoverView: View {
    @Bindable var settings: AppSettings

    public var body: some View {
        let p = settings.currentPalette
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("外观与排版")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Button("恢复默认") {
                    withAnimation(.snappy(duration: 0.2)) {
                        settings.resetAppearance()
                    }
                }
                .buttonStyle(.plain)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                .foregroundStyle(p.accentColor)
            }

            VStack(alignment: .leading, spacing: 8) {
                Text("主题皮肤")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)

                LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                    ForEach(AppSkin.allCases) { skin in
                        let selected = settings.skin == skin
                        Button {
                            withAnimation(.snappy(duration: 0.2)) {
                                settings.skin = skin
                            }
                        } label: {
                            HStack(spacing: 6) {
                                Circle()
                                    .fill(skin.swatchRGB.swiftUIColor)
                                    .frame(width: 12, height: 12)
                                    .overlay(Circle().strokeBorder(p.lineStrongColor, lineWidth: 1))
                                Text(skin.label)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: selected ? .semibold : .regular))
                                    .foregroundStyle(p.fgColor)
                            }
                            .frame(maxWidth: .infinity)
                            .padding(.vertical, 7)
                            .background(selected ? p.accentSoftColor : p.feedColor, in: RoundedRectangle(cornerRadius: 8))
                            .overlay(
                                RoundedRectangle(cornerRadius: 8)
                                    .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.5 : 0.75)
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            VStack(alignment: .leading, spacing: 8) {
                Text("点睛色")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)
                HStack(spacing: 8) {
                    ForEach(AccentTheme.allCases) { accent in
                        let selected = settings.accent == accent
                        Button {
                            settings.accent = accent
                        } label: {
                            HStack(spacing: 6) {
                                Circle()
                                    .fill(accent.swatchRGB.swiftUIColor)
                                    .frame(width: 11, height: 11)
                                Text(accent.label)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: selected ? .semibold : .regular))
                                    .foregroundStyle(p.fgColor)
                            }
                            .frame(maxWidth: .infinity)
                            .padding(.vertical, 6)
                            .background(selected ? p.accentSoftColor : p.feedColor, in: RoundedRectangle(cornerRadius: 8))
                            .overlay(
                                RoundedRectangle(cornerRadius: 8)
                                    .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.5 : 0.75)
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            HStack {
                Text("字体")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)
                Spacer()
                Picker("", selection: $settings.font) {
                    ForEach(AppFont.allCases) { font in
                        Text(font.label).tag(font)
                    }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 165)
            }

            HStack {
                Text("界面缩放 (\(settings.uiScalePercent)%)")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)
                Spacer()
                HStack(spacing: 6) {
                    Button { settings.adjustScale(deltaPercent: -5) } label: {
                        Image(systemName: "minus")
                    }
                    .buttonStyle(.bordered)
                    Button { settings.adjustScale(deltaPercent: 5) } label: {
                        Image(systemName: "plus")
                    }
                    .buttonStyle(.bordered)
                }
            }

            HStack {
                Text("渲染材质")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                    .foregroundStyle(p.subColor)
                Spacer()
                Picker("", selection: $settings.renderMode) {
                    ForEach(RenderPerformanceMode.allCases) { mode in
                        Text(mode.label).tag(mode)
                    }
                }
                .labelsHidden()
                .frame(width: 165)
            }
        }
        .padding(16)
        .frame(width: 310)
        .background(p.cardColor)
    }
}

public struct ToastOverlayView: View {
    let toasts: [ToastNotice]
    let settings: AppSettings

    public var body: some View {
        let p = settings.currentPalette
        VStack(spacing: 8) {
            ForEach(toasts) { toast in
                HStack(spacing: 8) {
                    Image(systemName: toast.sfSymbol)
                        .foregroundStyle(p.accentColor)
                    Text(toast.text)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                        .foregroundStyle(p.fgColor)
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 9)
                .yongboSurface(settings: settings, cornerRadius: 12, floatingGlass: true)
                .shadow(color: .black.opacity(0.14), radius: 12, y: 4)
                .transition(.move(edge: .top).combined(with: .opacity))
            }
        }
        .padding(.top, 14)
        .animation(.snappy(duration: 0.25), value: toasts)
        .allowsHitTesting(false)
    }
}
