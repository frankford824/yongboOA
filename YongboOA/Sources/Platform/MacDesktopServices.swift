import AppKit
import Foundation
import UserNotifications
import YongboCore

/// macOS 桌面原生通知与 Dock 徽标服务。
@MainActor
public final class MacDesktopNotifier {
    public static let shared = MacDesktopNotifier()

    private var authorizationRequested = false

    private init() {}

    /// 仅在真实 .app Bundle 环境下访问 UNUserNotificationCenter，避免测试或 CLI 启动崩溃。
    private var canUseUserNotifications: Bool {
        Bundle.main.bundleURL.pathExtension == "app" && Bundle.main.bundleIdentifier != nil
    }

    public func requestAuthorizationIfNeeded() {
        guard canUseUserNotifications, !authorizationRequested else { return }
        authorizationRequested = true
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .badge, .sound]) { _, _ in }
    }

    public func updateDockBadge(unreadCount: Int) {
        NSApp.dockTile.badgeLabel = unreadCount > 0 ? (unreadCount > 99 ? "99+" : "\(unreadCount)") : nil
        NSApp.dockTile.display()
    }

    public func postNotification(title: String, body: String) {
        guard canUseUserNotifications else { return }
        requestAuthorizationIfNeeded()
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.sound = .default
        let request = UNNotificationRequest(
            identifier: "yongbo-oa-\(UUID().uuidString)",
            content: content,
            trigger: nil
        )
        UNUserNotificationCenter.current().add(request)
    }
}

/// 管理主窗口关闭隐藏到菜单栏与 Dock 点击唤醒行为。
@MainActor
public final class YongboAppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    public var shouldMinimizeToMenuBarOnClose: @MainActor () -> Bool = { true }
    public var isExplicitlyQuitting: Bool = false

    public func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        MacDesktopNotifier.shared.requestAuthorizationIfNeeded()
        DispatchQueue.main.async { [weak self] in
            self?.attachCloseDelegateToMainWindows()
        }
    }

    public func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        isExplicitlyQuitting = true
        return .terminateNow
    }

    public func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag {
            activateMainWindow()
        }
        return true
    }

    public func attachCloseDelegateToMainWindows() {
        for window in NSApp.windows where window.canBecomeMain && window.title != "设置" {
            if window.delegate !== self {
                window.delegate = self
            }
        }
    }

    public func windowShouldClose(_ sender: NSWindow) -> Bool {
        if !isExplicitlyQuitting && shouldMinimizeToMenuBarOnClose() {
            sender.orderOut(nil)
            return false
        }
        return true
    }

    public func activateMainWindow() {
        NSApp.activate(ignoringOtherApps: true)
        if let main = NSApp.windows.first(where: { $0.canBecomeMain && $0.title != "设置" }) {
            main.makeKeyAndOrderFront(nil)
        }
    }
}
