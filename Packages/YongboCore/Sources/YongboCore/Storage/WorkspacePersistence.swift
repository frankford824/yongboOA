import Foundation

public struct PersistedWorkspaceState: Equatable, Sendable, Codable {
    public var tabs: [WorkspaceTab]
    public var activeTabKey: String
    public var selectedShopId: String?
    public var inboxSortMode: NotificationSortMode
    public var inboxFilter: InboxFilter

    public init(
        tabs: [WorkspaceTab] = [WorkspaceTab(key: "work", module: .work)],
        activeTabKey: String = "work",
        selectedShopId: String? = nil,
        inboxSortMode: NotificationSortMode = .time,
        inboxFilter: InboxFilter = .all
    ) {
        self.tabs = tabs
        self.activeTabKey = activeTabKey
        self.selectedShopId = selectedShopId
        self.inboxSortMode = inboxSortMode
        self.inboxFilter = inboxFilter
    }
}

/// 工作区布局状态持久化（标签栏、当前选中店铺范围、通知排序与筛选）。
public enum WorkspacePersistence {
    public static var defaultFileURL: URL {
        AppPaths.appSupportDirectory.appendingPathComponent("workspace.json")
    }

    public static func load(from fileURL: URL = defaultFileURL) -> PersistedWorkspaceState {
        guard FileManager.default.fileExists(atPath: fileURL.path),
              let data = try? Data(contentsOf: fileURL),
              let state = try? YongboJSON.decoder.decode(PersistedWorkspaceState.self, from: data) else {
            return PersistedWorkspaceState()
        }
        return state
    }

    public static func save(_ state: PersistedWorkspaceState, to fileURL: URL = defaultFileURL) {
        do {
            try AppPaths.ensureDirectoryExists(fileURL.deletingLastPathComponent())
            let data = try YongboJSON.encoder.encode(state)
            let tmp = fileURL.appendingPathExtension("tmp")
            try data.write(to: tmp, options: .atomic)
            _ = try? FileManager.default.replaceItemAt(fileURL, withItemAt: tmp)
            if FileManager.default.fileExists(atPath: tmp.path) {
                try? FileManager.default.removeItem(at: fileURL)
                try? FileManager.default.moveItem(at: tmp, to: fileURL)
            }
        } catch {
            // 非关键状态持久化失败静默忽略
        }
    }
}
