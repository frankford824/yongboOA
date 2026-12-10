import Foundation

/// 永箔工作台 macOS 原生数据、缓存与日志路径集合。
public enum AppPaths {
    public static let appSupportDirectory: URL = {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support", isDirectory: true)
        return base.appendingPathComponent("YongboOA", isDirectory: true)
    }()

    public static let cachesDirectory: URL = {
        let base = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Caches", isDirectory: true)
        return base.appendingPathComponent("YongboOA", isDirectory: true)
    }()

    public static let logsDirectory: URL = {
        let base = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library", isDirectory: true)
        return base.appendingPathComponent("Logs/YongboOA", isDirectory: true)
    }()

    public static var settingsFile: URL {
        appSupportDirectory.appendingPathComponent("settings.json")
    }

    public static var mediaThumbsDirectory: URL {
        cachesDirectory.appendingPathComponent("Thumbs", isDirectory: true)
    }

    public static var mediaPreviewDirectory: URL {
        cachesDirectory.appendingPathComponent("Preview", isDirectory: true)
    }

    public static var imCacheDirectory: URL {
        appSupportDirectory.appendingPathComponent("IM", isDirectory: true)
    }

    public static var stickerPacksDirectory: URL {
        appSupportDirectory.appendingPathComponent("Stickers", isDirectory: true)
    }

    public static func ensureDirectoryExists(_ url: URL) throws {
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }
}
