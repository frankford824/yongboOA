import AppKit
import SwiftUI
import YongboCore

@main
struct YongboOAApp: App {
    @NSApplicationDelegateAdaptor(YongboAppDelegate.self) private var appDelegate
    @State private var coordinator = AppCoordinator()

    init() {
        // 限制全局 URLCache 内存占用，避免大图预览与接口响应无限滞留堆内存
        URLCache.shared = URLCache(
            memoryCapacity: 16 * 1024 * 1024,
            diskCapacity: 64 * 1024 * 1024,
            directory: nil
        )
    }

    var body: some Scene {
        WindowGroup("永箔工作台", id: "main") {
            RootWindowView(coordinator: coordinator, appDelegate: appDelegate)
                .frame(minWidth: 1020, minHeight: 680)
                .preferredColorScheme(coordinator.settings.currentPalette.preferredColorScheme)
                .tint(coordinator.settings.currentPalette.accentColor)
        }
        .windowToolbarStyle(.unified)
        .defaultSize(width: 1320, height: 840)
        .commands {
            CommandGroup(after: .appInfo) {
                Button("刷新工作区") {
                    Task { await coordinator.refreshCurrentContext() }
                }
                .keyboardShortcut("r", modifiers: .command)
                .disabled(!coordinator.isAuthenticated)
            }

            CommandMenu("导航") {
                Button("全局搜索与跳转…") {
                    coordinator.isGlobalSearchPresented = true
                }
                .keyboardShortcut("k", modifiers: .command)
                .disabled(!coordinator.isAuthenticated)

                Button("关闭当前标签页") {
                    coordinator.closeActiveTab()
                }
                .keyboardShortcut("w", modifiers: .command)
                .disabled(!coordinator.isAuthenticated || coordinator.tabs.count <= 1)

                Divider()

                Button("工作台首页") {
                    coordinator.openModule(.work)
                }
                .keyboardShortcut("1", modifiers: .command)
                .disabled(!coordinator.isAuthenticated)

                Button("通知中心") {
                    coordinator.openModule(.inbox)
                }
                .keyboardShortcut("2", modifiers: .command)
                .disabled(!coordinator.isAuthenticated)
            }
        }

        Settings {
            SettingsView(coordinator: coordinator)
                .preferredColorScheme(coordinator.settings.currentPalette.preferredColorScheme)
                .tint(coordinator.settings.currentPalette.accentColor)
        }

        MenuBarExtra {
            menuBarContent
        } label: {
            HStack(spacing: 4) {
                Image(systemName: coordinator.unreadNotificationCount > 0 ? "bell.badge.fill" : "building.2.crop.circle")
                if coordinator.unreadNotificationCount > 0 {
                    Text(coordinator.unreadNotificationCount > 99 ? "99+" : "\(coordinator.unreadNotificationCount)")
                }
            }
        }
    }

    @ViewBuilder
    private var menuBarContent: some View {
        Text(coordinator.isAuthenticated ? "\(coordinator.currentUserDisplayName) · \(coordinator.currentUserDepartment)" : "永箔工作台 · 未登录")

        if coordinator.isAuthenticated {
            Text("未读通知：\(coordinator.unreadNotificationCount) 条")
        }

        Divider()

        Button("打开主窗口") {
            appDelegate.activateMainWindow()
        }

        if coordinator.isAuthenticated {
            Button("前往工作台首页") {
                coordinator.openModule(.work)
                appDelegate.activateMainWindow()
            }
            Button("查看通知中心（\(coordinator.unreadNotificationCount)）") {
                coordinator.openModule(.inbox)
                appDelegate.activateMainWindow()
            }
        }

        Divider()

        Toggle("关闭主窗口时最小化到菜单栏", isOn: Binding(
            get: { coordinator.settings.minimizeToMenuBarOnClose },
            set: { coordinator.settings.minimizeToMenuBarOnClose = $0 }
        ))

        Divider()

        Button("彻底退出永箔工作台") {
            appDelegate.isExplicitlyQuitting = true
            NSApp.terminate(nil)
        }
        .keyboardShortcut("q", modifiers: .command)
    }
}

private struct RootWindowView: View {
    @Bindable var coordinator: AppCoordinator
    let appDelegate: YongboAppDelegate

    var body: some View {
        ZStack(alignment: .top) {
            Group {
                if coordinator.isAuthenticated {
                    MainWorkspaceView(coordinator: coordinator)
                } else {
                    AuthLandingView(coordinator: coordinator)
                }
            }

            ToastOverlayHost(toastCenter: coordinator.toastCenter, settings: coordinator.settings)
        }
        .onAppear {
            appDelegate.shouldMinimizeToMenuBarOnClose = { [settings = coordinator.settings] in
                settings.minimizeToMenuBarOnClose
            }
            appDelegate.attachCloseDelegateToMainWindows()
        }
        .task {
            await coordinator.tryAutoLoginIfEnabled()
        }
        .sheet(isPresented: Bindable(coordinator.updater).isDialogPresented) {
            UpdateDialogView(updater: coordinator.updater, settings: coordinator.settings)
        }
    }
}

private struct ToastOverlayHost: View {
    let toastCenter: ToastCenter
    let settings: AppSettings

    var body: some View {
        ToastOverlayView(toasts: toastCenter.toasts, settings: settings)
    }
}
