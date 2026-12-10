import Foundation
import Testing
@testable import YongboCore

@Suite("LocalMediaCache 二级缓存")
struct LocalMediaCacheTests {
    @Test("缩略图内存 LRU 淘汰与 SSD 磁盘命中")
    func thumbLruAndDiskFallback() async {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-cache-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }

        let cache = LocalMediaCache(
            rootDirectory: dir,
            maxMemoryThumbEntries: 2,
            maxMemoryThumbBytes: 1024,
            maxSingleMemoryThumbBytes: 512
        )

        let d1 = Data(repeating: 0x11, count: 64)
        let d2 = Data(repeating: 0x22, count: 64)
        let d3 = Data(repeating: 0x33, count: 64)

        await cache.putThumb(key: "k1", data: d1)
        await cache.putThumb(key: "k2", data: d2)
        await cache.putThumb(key: "k3", data: d3) // 淘汰内存中的 k1

        #expect(await cache.memoryThumb(forKey: "k1") == nil)
        #expect(await cache.memoryThumb(forKey: "k3") == d3)
        // 从磁盘重新命中 k1 并回填内存
        #expect(await cache.thumb(forKey: "k1") == d1)
    }

    @Test("大预览文件按稳定业务 Key 落盘并命中")
    func previewFilePersistence() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-preview-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }

        let cache = LocalMediaCache(rootDirectory: dir)
        let sample = Data("PDF-PREVIEW-BYTES".utf8)
        let saved = try await cache.putPreviewFile(key: "task-asset-42", fileName: "海报稿件.pdf", data: sample)
        #expect(FileManager.default.fileExists(atPath: saved.path))

        let hit = await cache.previewFileURL(forKey: "task-asset-42")
        #expect(hit == saved)
    }
}
