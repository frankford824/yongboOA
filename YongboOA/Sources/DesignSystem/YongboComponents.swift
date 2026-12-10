import SwiftUI
import YongboCore

public enum SemanticTone {
    case accent
    case good
    case gold
    case bad
    case neutral
}

public struct YongboStatusPill: View {
    let text: String
    let tone: SemanticTone
    let settings: AppSettings
    var icon: String? = nil

    public init(_ text: String, tone: SemanticTone = .neutral, settings: AppSettings, icon: String? = nil) {
        self.text = text
        self.tone = tone
        self.settings = settings
        self.icon = icon
    }

    public var body: some View {
        let p = settings.currentPalette
        let (fg, bg, line): (Color, Color, Color) = switch tone {
        case .accent: (p.accentColor, p.accentSoftColor, p.accentLineColor)
        case .good: (p.goodColor, p.goodBgColor, p.goodColor.opacity(0.28))
        case .gold: (p.goldColor, p.goldBgColor, p.goldLineColor)
        case .bad: (p.badColor, p.badBgColor, p.badColor.opacity(0.28))
        case .neutral: (p.subColor, p.feedColor, p.lineColor)
        }

        HStack(spacing: 4) {
            if let icon {
                Image(systemName: icon)
                    .font(.system(size: settings.scaleUI(10.5), weight: .semibold))
            }
            Text(text)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11), weight: .medium))
                .lineLimit(1)
        }
        .foregroundStyle(fg)
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .background(bg, in: Capsule())
        .overlay(Capsule().strokeBorder(line, lineWidth: 0.75))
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

    public var body: some View {
        let p = settings.currentPalette
        let tint: Color = switch tone {
        case .accent: p.accentColor
        case .good: p.goodColor
        case .gold: p.goldColor
        case .bad: p.badColor
        case .neutral: p.subColor
        }

        let content = VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                    .foregroundStyle(p.subColor)
                Spacer()
                Image(systemName: sfSymbol)
                    .font(.system(size: settings.scaleUI(14), weight: .semibold))
                    .foregroundStyle(tint)
            }

            Text(value)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(24), weight: .bold))
                .foregroundStyle(p.fgColor)
                .contentTransition(.numericText())

            Text(subtitle)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                .foregroundStyle(p.mutedColor)
                .lineLimit(1)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14, interactive: onTap != nil)

        if let onTap {
            Button(action: onTap) {
                content
            }
            .buttonStyle(.plain)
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
                Button(actionTitle, action: action)
                    .buttonStyle(.glass)
                    .padding(.top, 4)
            }
        }
        .padding(32)
        .frame(maxWidth: .infinity)
        .yongboSurface(settings: settings, cornerRadius: 16)
    }
}

/// 顶栏 / 侧边栏通用外观切换浮层（6 皮肤 × 3 点睛色 × 字体 × 缩放 × 液态玻璃模式）。
public struct AppearancePopoverView: View {
    @Bindable var settings: AppSettings

    public var body: some View {
        let p = settings.currentPalette
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("外观与液态玻璃")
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
                    .buttonStyle(.glass)
                    Button { settings.adjustScale(deltaPercent: 5) } label: {
                        Image(systemName: "plus")
                    }
                    .buttonStyle(.glass)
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
                .yongboSurface(settings: settings, cornerRadius: 12)
                .shadow(color: .black.opacity(0.12), radius: 10, y: 4)
                .transition(.move(edge: .top).combined(with: .opacity))
            }
        }
        .padding(.top, 14)
        .animation(.snappy(duration: 0.25), value: toasts)
        .allowsHitTesting(false)
    }
}
