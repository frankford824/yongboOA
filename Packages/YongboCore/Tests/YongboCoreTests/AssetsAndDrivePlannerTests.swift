import Foundation
import Testing
@testable import YongboCore

private struct StubHeadProber: MediaHeadProber {
    let status: Int
    func headStatus(for url: URL, timeoutSeconds: TimeInterval) async throws -> Int { status }
}

private struct MockMediaExecutor: HTTPExecutor {
    let handler: @Sendable (URLRequest) throws -> (Int, Data)
    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (status, data) = try handler(request)
        let resp = HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: "HTTP/1.1", headerFields: ["Content-Type": "application/json"])!
        return (data, resp)
    }
}

@Suite("资产网盘上传规划与内网 NAS 媒体分发")
struct AssetsAndDrivePlannerTests {
    @Test("DriveUploadPlanner 过滤 macOS/NAS 杂项文件并按顶层作品文件夹计件分组")
    func plannerFilteringAndGrouping() {
        #expect(!DriveUploadPlanner.isPathAllowed(".DS_Store"))
        #expect(!DriveUploadPlanner.isPathAllowed("作品A/__MACOSX/._cover.psd"))
        #expect(!DriveUploadPlanner.isPathAllowed("@eaDir/thumb.jpg"))
        #expect(DriveUploadPlanner.isPathAllowed("山野春季海报/主图-v4.psd"))

        let items = [
            LocalUploadCandidate(displayName: "主图.psd", relativePath: "山野春季/主图.psd", sizeBytes: 1000, fullURL: URL(fileURLWithPath: "/tmp/a"), isFolderUpload: true),
            LocalUploadCandidate(displayName: "详情.jpg", relativePath: "山野春季/子目录/详情.jpg", sizeBytes: 500, fullURL: URL(fileURLWithPath: "/tmp/b"), isFolderUpload: true),
            LocalUploadCandidate(displayName: "单张海报.png", relativePath: "单张海报.png", sizeBytes: 300, fullURL: URL(fileURLWithPath: "/tmp/c"), isFolderUpload: false)
        ]

        let groups = DriveUploadPlanner.groupByTopLevelWork(items)
        #expect(groups.count == 2)
        #expect(groups[0].key == "山野春季")
        #expect(groups[0].isFolder)
        #expect(groups[0].items.count == 2)
        #expect(groups[1].key == "单张海报.png")
        #expect(!groups[1].isFolder)
    }

    @Test("MediaDeliveryClient 对 403/409/410 严格报错不静默降级，5xx 时自动降级云端")
    func mediaDeliveryStrictVsFallback() async throws {
        let executor = MockMediaExecutor { req in
            let body = String(data: req.httpBody ?? Data(), encoding: .utf8) ?? ""
            if body.contains("\"prefer_lan\":true") {
                return (200, Data(#"{"data":{"channel":"lan","url":"https://media-cache.yongbo.cloud/obj/1"}}"#.utf8))
            }
            return (200, Data(#"{"data":{"channel":"cloud","url":"https://cdn.yongbo.cloud/obj/1"}}"#.utf8))
        }

        let transport = YongboHTTPTransport(baseURL: "https://oa.yongbo.cloud", authMode: .unifiedOaCookie, executorFactory: { _, _, _ in executor })

        // 409 严格报错
        let strictClient = MediaDeliveryClient(transport: transport, prober: StubHeadProber(status: 409))
        await strictClient.setLanEnabled(true)
        await #expect(throws: YongboAPIError.self) {
            _ = try await strictClient.resolveDelivery(assetId: 1)
        }

        // 502 自动降级云端
        let fallbackClient = MediaDeliveryClient(transport: transport, prober: StubHeadProber(status: 502))
        await fallbackClient.setLanEnabled(true)
        let info = try await fallbackClient.resolveDelivery(assetId: 2)
        #expect(info.channel == "cloud")
    }
}
