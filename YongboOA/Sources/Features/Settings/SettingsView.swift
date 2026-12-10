import SwiftUI
import YongboCore

/// macOS 原生设置窗口（⌘,）：通用与服务器、外观与材质、缓存与网络、关于与版本。
public struct SettingsView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var memoryCacheSummary: (count: Int, bytes: Int) = (0, 0)
    @State private var clearingCache = false

    private var settings: AppSettings { coordinator.settings }

    public var body: some View {
        TabView {
            generalTab
                .tabItem { Label("通用与服务器", systemImage: "gearshape") }

            appearanceTab
                .tabItem { Label("外观与材质", systemImage: "paintpalette") }

            cacheAndNetworkTab
                .tabItem { Label("缓存与网络", systemImage: "internaldrive") }

            aboutTab
                .tabItem { Label("关于", systemImage: "info.circle") }
        }
        .frame(width: 540, height: 390)
        .task {
            await refreshCacheStats()
        }
    }

    private var generalTab: some View {
        Form {
            Section("连接与登录") {
                TextField("服务器地址", text: Binding(
                    get: { settings.apiBaseURL },
                    set: { settings.apiBaseURL = $0 }
                ))
                Picker("认证模式", selection: Binding(
                    get: { settings.apiAuthMode },
                    set: { settings.apiAuthMode = $0 }
                )) {
                    Text("统一 OA 工作台 (Cookie)").tag(ApiAuthMode.unifiedOaCookie)
                    Text("主站模式 (Bearer)").tag(ApiAuthMode.mainBearer)
                }
                HStack {
                    Toggle("启动时使用钥匙串自动登录", isOn: Binding(
                        get: { settings.autoLoginEnabled },
                        set: { settings.autoLoginEnabled = $0 }
                    ))
                    Spacer()
                    Button("清除已存凭证") {
                        KeychainVault.clear()
                        settings.autoLoginEnabled = false
                        coordinator.showToast("已清除钥匙串中的自动登录凭证", symbol: "key.slash")
                    }
                }
            }

            Section("桌面与通知行为") {
                Toggle("关闭主窗口时最小化到顶部菜单栏（推荐）", isOn: Binding(
                    get: { settings.minimizeToMenuBarOnClose },
                    set: { settings.minimizeToMenuBarOnClose = $0 }
                ))
                Toggle("收到新通知时弹出 macOS 系统横幅通知", isOn: Binding(
                    get: { settings.systemNotificationsEnabled },
                    set: { settings.systemNotificationsEnabled = $0 }
                ))
                Toggle("启动时自动检查应用更新", isOn: Binding(
                    get: { settings.autoCheckUpdates },
                    set: { settings.autoCheckUpdates = $0 }
                ))
            }
        }
        .formStyle(.grouped)
    }

    private var appearanceTab: some View {
        Form {
            Section("主题皮肤与点睛色") {
                Picker("皮肤", selection: Binding(
                    get: { settings.skin },
                    set: { settings.skin = $0 }
                )) {
                    ForEach(AppSkin.allCases) { skin in
                        Text(skin.label).tag(skin)
                    }
                }

                Picker("点睛色", selection: Binding(
                    get: { settings.accent },
                    set: { settings.accent = $0 }
                )) {
                    ForEach(AccentTheme.allCases) { accent in
                        Text(accent.label).tag(accent)
                    }
                }
                .pickerStyle(.segmented)

                Picker("界面字体", selection: Binding(
                    get: { settings.font },
                    set: { settings.font = $0 }
                )) {
                    ForEach(AppFont.allCases) { font in
                        Text(font.label).tag(font)
                    }
                }
                .pickerStyle(.segmented)
            }

            Section("缩放与液态玻璃") {
                Stepper("界面缩放：\(settings.uiScalePercent)%", value: Binding(
                    get: { settings.uiScalePercent },
                    set: { settings.uiScalePercent = $0 }
                ), in: 85...125, step: 5)

                Picker("渲染材质", selection: Binding(
                    get: { settings.renderMode },
                    set: { settings.renderMode = $0 }
                )) {
                    ForEach(RenderPerformanceMode.allCases) { mode in
                        Text(mode.label).tag(mode)
                    }
                }

                HStack {
                    Spacer()
                    Button("恢复默认外观") {
                        settings.resetAppearance()
                    }
                }
            }
        }
        .formStyle(.grouped)
    }

    private var cacheAndNetworkTab: some View {
        Form {
            Section("内网加速") {
                Toggle("启用公司内网 NAS 媒体加速（media-cache.yongbo.cloud）", isOn: Binding(
                    get: { settings.lanMediaAccelerationEnabled },
                    set: { settings.lanMediaAccelerationEnabled = $0 }
                ))
            }

            Section("本地二级媒体缓存（LocalMediaCache）") {
                LabeledContent("内存缩略图 LRU") {
                    Text("\(memoryCacheSummary.count) 项 · \(ApiValueHelpers.formatBytes(Int64(memoryCacheSummary.bytes))) / 48 MB")
                        .monospacedDigit()
                }
                LabeledContent("磁盘缓存目录") {
                    Text(AppPaths.cachesDirectory.path)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
                HStack {
                    Button("在访达中显示") {
                        try? AppPaths.ensureDirectoryExists(AppPaths.cachesDirectory)
                        NSWorkspace.shared.open(AppPaths.cachesDirectory)
                    }
                    Spacer()
                    Button(role: .destructive) {
                        clearMediaCache()
                    } label: {
                        Text(clearingCache ? "清理中…" : "清空全部媒体缓存")
                    }
                    .disabled(clearingCache)
                }
            }
        }
        .formStyle(.grouped)
    }

    private var aboutTab: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: "building.2.crop.circle.fill")
                .font(.system(size: 56))
                .foregroundStyle(settings.currentPalette.accentColor)
                .symbolRenderingMode(.hierarchical)

            Text("永箔工作台")
                .font(.title2.bold())

            Text("版本 1.0.3 (build 4) · 业务基线 6023fe7")
                .font(.subheadline)
                .foregroundStyle(.secondary)

            Text("Swift 6 原生 macOS 客户端 · Apple Silicon 硬件加速与 Liquid Glass")
                .font(.caption)
                .foregroundStyle(.secondary)

            HStack(spacing: 10) {
                Button("检查更新") {
                    Task {
                        await coordinator.updater.checkForUpdates()
                        if coordinator.updater.phase == .upToDate {
                            coordinator.showToast("当前版本 v\(UpdateVerifier.currentAppVersion) (build \(UpdateVerifier.currentAppBuild)) 已是最新基线", symbol: "checkmark.seal.fill")
                        }
                    }
                }
                .buttonStyle(.glassProminent)

                Button("演示可选更新") {
                    coordinator.updater.presentSimulatedUpdate(forced: false)
                }
                .buttonStyle(.glass)

                Button("演示强制更新") {
                    coordinator.updater.presentSimulatedUpdate(forced: true)
                }
                .buttonStyle(.glass)
            }
            .padding(.top, 6)

            Spacer()
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func refreshCacheStats() async {
        memoryCacheSummary = await LocalMediaCache.shared.memoryUsageSummary()
    }

    private func clearMediaCache() {
        clearingCache = true
        Task {
            await LocalMediaCache.shared.clearAll()
            await refreshCacheStats()
            clearingCache = false
            coordinator.showToast("本地媒体缓存已清空", symbol: "trash")
        }
    }
}
