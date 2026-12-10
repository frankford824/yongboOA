import Foundation
import Observation

/// 永箔工作台本地偏好设置（原子落盘至 ~/Library/Application Support/YongboOA/settings.json；绝不保存密码或会话凭证）。
@Observable
@MainActor
public final class AppSettings {
    private let fileURL: URL?
    private var rawStore: [String: Any] = [:]
    private var isLoading = false

    public var accent: AccentTheme = .red {
        didSet { save("oa.accent", accent.rawValue) }
    }

    public var skin: AppSkin = .light {
        didSet { save("oa.skin", skin.rawValue) }
    }

    public var font: AppFont = .hei {
        didSet { save("oa.font", font.rawValue) }
    }

    public var uiScalePercent: Int = 100 {
        didSet {
            let clamped = min(max(uiScalePercent, 85), 125)
            if clamped != uiScalePercent {
                uiScalePercent = clamped
                return
            }
            save("oa.scale", clamped)
        }
    }

    public var renderMode: RenderPerformanceMode = .auto {
        didSet { save("oa.render.mode", renderMode.rawValue) }
    }

    public var minimizeToMenuBarOnClose: Bool = true {
        didSet { save("oa.tray.minimizeOnClose", minimizeToMenuBarOnClose) }
    }

    public var systemNotificationsEnabled: Bool = true {
        didSet { save("oa.notifications", systemNotificationsEnabled) }
    }

    public var autoCheckUpdates: Bool = true {
        didSet { save("oa.update.autoCheck", autoCheckUpdates) }
    }

    public var sidebarWidth: Double = 220 {
        didSet { save("oa.layout.sidebarWidth", min(max(sidebarWidth, 180), 300)) }
    }

    public var queueWidth: Double = 300 {
        didSet { save("oa.layout.queueWidth", min(max(queueWidth, 240), 460)) }
    }

    public var currentUserName: String = "未登录"
    public var currentUserDept: String = "永箔工作台"
    public var currentShopName: String = "oa.yongbo.cloud"

    public var apiBaseURL: String = "https://oa.yongbo.cloud" {
        didSet { save("oa.api.baseUrl", apiBaseURL) }
    }

    public var apiAuthMode: ApiAuthMode = .unifiedOaCookie {
        didSet { save("oa.api.authMode", apiAuthMode.rawValue) }
    }

    public var lastLoginUsername: String = "" {
        didSet { save("oa.api.lastUsername", lastLoginUsername) }
    }

    public var autoLoginEnabled: Bool = false {
        didSet { save("oa.api.autoLogin", autoLoginEnabled) }
    }

    public var lanMediaAccelerationEnabled: Bool = false {
        didSet { save("oa.media.lanEnabled", lanMediaAccelerationEnabled) }
    }

    public var uiScale: Double {
        min(max(Double(uiScalePercent) / 100.0, 0.85), 1.25)
    }

    public func scaleUI(_ baseSize: Double) -> Double {
        (baseSize * uiScale * 2.0).rounded() / 2.0
    }

    public var currentPalette: ThemePalette {
        ThemePalette.build(skin: skin, accent: accent)
    }

    public var usesLiquidGlass: Bool {
        switch renderMode {
        case .hardware: true
        case .software: false
        case .auto: skin.prefersLiquidGlass
        }
    }

    public init(fileURL: URL? = AppPaths.settingsFile) {
        self.fileURL = fileURL
        loadFromDisk()
    }

    public func adjustScale(deltaPercent: Int) {
        uiScalePercent = min(max(uiScalePercent + deltaPercent, 85), 125)
    }

    public func resetAppearance() {
        accent = .red
        skin = .light
        font = .hei
        uiScalePercent = 100
    }

    private func loadFromDisk() {
        isLoading = true
        defer { isLoading = false }

        guard let fileURL, FileManager.default.fileExists(atPath: fileURL.path) else { return }
        do {
            let data = try Data(contentsOf: fileURL)
            guard let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { return }
            rawStore = obj

            if let s = obj["oa.accent"] as? String, let v = AccentTheme(rawValue: s.lowercased()) { accent = v }
            if let s = obj["oa.skin"] as? String, let v = AppSkin(rawValue: s.lowercased()) { skin = v }
            if let s = obj["oa.font"] as? String, let v = AppFont(rawValue: s.lowercased()) { font = v }
            if let s = obj["oa.render.mode"] as? String, let v = RenderPerformanceMode(rawValue: s.lowercased()) { renderMode = v }
            if let n = obj["oa.scale"] as? Int { uiScalePercent = min(max(n, 85), 125) }
            if let b = obj["oa.tray.minimizeOnClose"] as? Bool { minimizeToMenuBarOnClose = b }
            if let b = obj["oa.notifications"] as? Bool { systemNotificationsEnabled = b }
            if let b = obj["oa.update.autoCheck"] as? Bool { autoCheckUpdates = b }
            if let d = obj["oa.layout.sidebarWidth"] as? Double { sidebarWidth = min(max(d, 180), 300) }
            if let d = obj["oa.layout.queueWidth"] as? Double { queueWidth = min(max(d, 240), 460) }
            if let s = obj["oa.api.baseUrl"] as? String, !s.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                apiBaseURL = s
            }
            if let s = obj["oa.api.authMode"] as? String,
               let parsed = ApiAuthMode.parse(s),
               parsed != .demoOffline {
                apiAuthMode = parsed
            }
            if let s = obj["oa.api.lastUsername"] as? String { lastLoginUsername = s }
            if let b = obj["oa.api.autoLogin"] as? Bool { autoLoginEnabled = b }
            if let b = obj["oa.media.lanEnabled"] as? Bool { lanMediaAccelerationEnabled = b }
        } catch {
            // 配置文件损坏时安全回退默认值
        }
    }

    private func save(_ key: String, _ value: Any) {
        guard !isLoading, let fileURL else { return }
        rawStore[key] = value
        do {
            try AppPaths.ensureDirectoryExists(fileURL.deletingLastPathComponent())
            let data = try JSONSerialization.data(withJSONObject: rawStore, options: [.prettyPrinted, .sortedKeys])
            let tmp = fileURL.appendingPathExtension("tmp")
            try data.write(to: tmp, options: .atomic)
            _ = try? FileManager.default.replaceItemAt(fileURL, withItemAt: tmp)
            if FileManager.default.fileExists(atPath: tmp.path) {
                try? FileManager.default.removeItem(at: fileURL)
                try FileManager.default.moveItem(at: tmp, to: fileURL)
            }
        } catch {
            // 静默忽略非关键持久化失败
        }
    }
}
