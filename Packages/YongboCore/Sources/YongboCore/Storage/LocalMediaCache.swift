import CryptoKit
import Foundation

/// 客户端统一本地多级缓存（Swift actor：内存 LRU + SSD 磁盘持久化）：
/// - 缩略图：内存硬上限 48 MB（240 条 LRU），单张 > 2 MB 仅落盘；磁盘上限 400 MB；
/// - 大预览文件（高清图 / PDF / 任务稿件）：按稳定业务 ID 落盘，磁盘上限 512 MB，二次查看零网络流量。
public actor LocalMediaCache {
    public static let shared = LocalMediaCache()

    public let thumbsDirectory: URL
    public let previewDirectory: URL

    private let maxMemoryThumbEntries: Int
    private let maxMemoryThumbBytes: Int
    private let maxSingleMemoryThumbBytes: Int
    private let maxDiskThumbBytes: Int64
    private let maxDiskPreviewBytes: Int64

    private var memStore: [String: Data] = [:]
    private var memOrder: [String] = [] // 最旧在头部，最新在尾部
    private var memTotalBytes: Int = 0
    private var writeCounter: Int = 0

    public init(
        rootDirectory: URL = AppPaths.cachesDirectory,
        maxMemoryThumbEntries: Int = 240,
        maxMemoryThumbBytes: Int = 48 * 1024 * 1024,
        maxSingleMemoryThumbBytes: Int = 2 * 1024 * 1024,
        maxDiskThumbBytes: Int64 = 400 * 1024 * 1024,
        maxDiskPreviewBytes: Int64 = 512 * 1024 * 1024
    ) {
        try? AppPaths.ensureDirectoryExists(rootDirectory)
        let resolvedRoot = rootDirectory.standardizedFileURL.resolvingSymlinksInPath()
        self.thumbsDirectory = resolvedRoot.appendingPathComponent("Thumbs", isDirectory: true)
        self.previewDirectory = resolvedRoot.appendingPathComponent("Preview", isDirectory: true)
        self.maxMemoryThumbEntries = maxMemoryThumbEntries
        self.maxMemoryThumbBytes = maxMemoryThumbBytes
        self.maxSingleMemoryThumbBytes = maxSingleMemoryThumbBytes
        self.maxDiskThumbBytes = maxDiskThumbBytes
        self.maxDiskPreviewBytes = maxDiskPreviewBytes
        try? AppPaths.ensureDirectoryExists(thumbsDirectory)
        try? AppPaths.ensureDirectoryExists(previewDirectory)
    }

    // MARK: - 1. 缩略图二级缓存

    public func memoryThumb(forKey key: String) -> Data? {
        guard let data = memStore[key] else { return nil }
        touchMemoryOrder(key)
        return data
    }

    public func thumb(forKey key: String) -> Data? {
        if let hit = memoryThumb(forKey: key) {
            return hit
        }
        let fileURL = thumbFileURL(forKey: key)
        guard FileManager.default.fileExists(atPath: fileURL.path),
              let data = try? Data(contentsOf: fileURL),
              !data.isEmpty else {
            return nil
        }
        if data.count <= maxSingleMemoryThumbBytes {
            putMemoryThumb(key: key, data: data)
        }
        touchFileModificationDate(fileURL)
        return data
    }

    public func putThumb(key: String, data: Data) {
        guard !data.isEmpty else { return }
        if data.count <= maxSingleMemoryThumbBytes {
            putMemoryThumb(key: key, data: data)
        }
        let fileURL = thumbFileURL(forKey: key)
        do {
            try AppPaths.ensureDirectoryExists(thumbsDirectory)
            try data.write(to: fileURL, options: .atomic)
            writeCounter += 1
            if writeCounter % 60 == 0 {
                pruneDiskDirectory(thumbsDirectory, maxBytes: maxDiskThumbBytes)
            }
        } catch {
            // 磁盘写入失败不影响内存命中
        }
    }

    // MARK: - 2. 大预览文件 SSD 持久化

    public func previewFileURL(forKey key: String) -> URL? {
        let trimmed = key.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let hash = Self.shortHash(trimmed)
        let suffix = "_\(hash)."
        guard let files = try? FileManager.default.contentsOfDirectory(
            at: previewDirectory,
            includingPropertiesForKeys: [.fileSizeKey],
            options: [.skipsHiddenFiles]
        ) else {
            return nil
        }
        for file in files {
            if file.lastPathComponent.contains(suffix) {
                let size = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
                if size > 0 {
                    touchFileModificationDate(file)
                    return Self.canonicalURL(file)
                }
            }
        }
        return nil
    }

    @discardableResult
    public func putPreviewFile(key: String, fileName: String, data: Data) throws -> URL {
        try AppPaths.ensureDirectoryExists(previewDirectory)
        let ext = URL(fileURLWithPath: fileName).pathExtension
        let safeExt = ext.isEmpty ? "bin" : ext.lowercased()
        let stem = Self.sanitizeStem(URL(fileURLWithPath: fileName).deletingPathExtension().lastPathComponent)
        let hash = Self.shortHash(key)
        let destination = previewDirectory.appendingPathComponent("\(stem)_\(hash).\(safeExt)")
        try data.write(to: destination, options: .atomic)
        pruneDiskDirectory(previewDirectory, maxBytes: maxDiskPreviewBytes)
        return Self.canonicalURL(destination)
    }

    public func clearAll() {
        memStore.removeAll()
        memOrder.removeAll()
        memTotalBytes = 0
        try? FileManager.default.removeItem(at: thumbsDirectory)
        try? FileManager.default.removeItem(at: previewDirectory)
        try? AppPaths.ensureDirectoryExists(thumbsDirectory)
        try? AppPaths.ensureDirectoryExists(previewDirectory)
    }

    public func memoryUsageSummary() -> (count: Int, bytes: Int) {
        (memStore.count, memTotalBytes)
    }

    // MARK: - Internals

    private func putMemoryThumb(key: String, data: Data) {
        if let existing = memStore[key] {
            memTotalBytes -= existing.count
            memOrder.removeAll { $0 == key }
        }
        memStore[key] = data
        memOrder.append(key)
        memTotalBytes += data.count

        while (memOrder.count > maxMemoryThumbEntries || memTotalBytes > maxMemoryThumbBytes),
              let oldest = memOrder.first {
            memOrder.removeFirst()
            if let removed = memStore.removeValue(forKey: oldest) {
                memTotalBytes -= removed.count
            }
        }
    }

    private func touchMemoryOrder(_ key: String) {
        if let idx = memOrder.firstIndex(of: key) {
            memOrder.remove(at: idx)
            memOrder.append(key)
        }
    }

    private func thumbFileURL(forKey key: String) -> URL {
        thumbsDirectory.appendingPathComponent("\(Self.shortHash(key)).cache")
    }

    private func touchFileModificationDate(_ url: URL) {
        try? FileManager.default.setAttributes([.modificationDate: Date()], ofItemAtPath: url.path)
    }

    private func pruneDiskDirectory(_ directory: URL, maxBytes: Int64) {
        guard let urls = try? FileManager.default.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.fileSizeKey, .contentModificationDateKey],
            options: [.skipsHiddenFiles]
        ) else { return }

        struct FileMeta {
            let url: URL
            let size: Int64
            let modified: Date
        }

        var entries: [FileMeta] = []
        var total: Int64 = 0
        for url in urls {
            let vals = try? url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey])
            let size = Int64(vals?.fileSize ?? 0)
            let mod = vals?.contentModificationDate ?? .distantPast
            entries.append(FileMeta(url: url, size: size, modified: mod))
            total += size
        }

        guard total > maxBytes else { return }
        let target = Int64(Double(maxBytes) * 0.8)
        entries.sort { $0.modified < $1.modified }
        for entry in entries where total > target {
            if (try? FileManager.default.removeItem(at: entry.url)) != nil {
                total -= entry.size
            }
        }
    }

    private static func canonicalURL(_ url: URL) -> URL {
        if let canonicalPath = try? url.resourceValues(forKeys: [.canonicalPathKey]).canonicalPath {
            return URL(fileURLWithPath: canonicalPath)
        }
        return url.standardizedFileURL
    }

    private static func shortHash(_ input: String) -> String {
        let digest = SHA256.hash(data: Data(input.utf8))
        return digest.prefix(12).map { String(format: "%02x", $0) }.joined()
    }

    private static func sanitizeStem(_ raw: String) -> String {
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-_"))
        let cleaned = raw.unicodeScalars.map { allowed.contains($0) ? Character($0) : "_" }
        let result = String(cleaned.prefix(24)).trimmingCharacters(in: CharacterSet(charactersIn: "_"))
        return result.isEmpty ? "preview" : result
    }
}
