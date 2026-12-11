import SwiftUI
import YongboCore

/// 更新与强制更新遮罩弹窗（对齐 Windows UpdateDialogView 与 6023fe7 强更协议）。
public struct UpdateDialogView: View {
    @Bindable var updater: MacUpdater
    let settings: AppSettings

    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        let env = updater.inspectInstallEnvironment()

        VStack(alignment: .leading, spacing: 16) {
            switch updater.phase {
            case .available(let manifest, let forced, let forceReason):
                HStack(spacing: 10) {
                    Image(systemName: forced ? "exclamationmark.shield.fill" : "arrow.down.circle.fill")
                        .font(.title)
                        .foregroundStyle(forced ? p.badColor : p.accentColor)
                    VStack(alignment: .leading, spacing: 2) {
                        HStack(spacing: 8) {
                            Text(forced ? "需要强制更新后继续使用" : "发现新版本 v\(manifest.version)")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(17), weight: .bold))
                                .foregroundStyle(p.fgColor)
                            YongboStatusPill("build \(manifest.build)", tone: forced ? .bad : .accent, settings: settings)
                        }
                        Text("当前版本 v\(UpdateVerifier.currentAppVersion) (build \(UpdateVerifier.currentAppBuild)) · 校验模式 Ed25519 + SHA-256")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                            .foregroundStyle(p.mutedColor)
                    }
                }

                if forced, let forceReason {
                    Text(forceReason)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                        .foregroundStyle(p.badColor)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(p.badBgColor, in: RoundedRectangle(cornerRadius: 10))
                }

                VStack(alignment: .leading, spacing: 6) {
                    Text("更新内容")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .semibold))
                        .foregroundStyle(p.subColor)
                    ForEach(manifest.notes, id: \.self) { note in
                        HStack(alignment: .top, spacing: 6) {
                            Text("•").foregroundStyle(p.accentColor)
                            Text(note)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                                .foregroundStyle(p.fgColor)
                        }
                    }
                }
                .padding(14)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 12))

                HStack(spacing: 8) {
                    Image(systemName: env.supportsInPlaceSwap ? "checkmark.seal.fill" : "info.circle.fill")
                        .foregroundStyle(env.supportsInPlaceSwap ? p.goodColor : p.goldColor)
                    Text(env.supportsInPlaceSwap
                        ? "环境检测通过：支持原地原子替换并自动重启。"
                        : "检测到当前位于只读或随机化路径，将自动降级为打开已验签安装包。")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.subColor)
                }

                HStack {
                    if !forced {
                        Button("稍后提醒") {
                            updater.isDialogPresented = false
                        }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    } else {
                        Button("关闭预览（演示模式）") {
                            updater.isDialogPresented = false
                            updater.phase = .idle
                        }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    }
                    Spacer()
                    Button {
                        updater.isDialogPresented = false
                        updater.phase = .upToDate
                    } label: {
                        Label("立即下载并安全更新", systemImage: "arrow.down.app.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }

            default:
                Text("当前版本已是最新基线 v\(UpdateVerifier.currentAppVersion) (build \(UpdateVerifier.currentAppBuild))")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .medium))
                HStack {
                    Spacer()
                    Button("关闭") { updater.isDialogPresented = false }
                        .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }
            }
        }
        .padding(24)
        .frame(width: 500)
        .interactiveDismissDisabled(updater.isForceUpdateActive)
    }
}
