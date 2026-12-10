import Foundation

// MARK: - Drive Upload Planner (aligned with DriveUploadPlanner.cs)

public struct LocalUploadCandidate: Identifiable, Equatable, Sendable {
    public let id: UUID
    public let displayName: String
    public let relativePath: String
    public let sizeBytes: Int64
    public let fullURL: URL
    public let isFolderUpload: Bool
    public var difficultyLevel: String

    public init(
        id: UUID = UUID(),
        displayName: String,
        relativePath: String,
        sizeBytes: Int64,
        fullURL: URL,
        isFolderUpload: Bool,
        difficultyLevel: String = "标准"
    ) {
        self.id = id
        self.displayName = displayName
        self.relativePath = relativePath
        self.sizeBytes = sizeBytes
        self.fullURL = fullURL
        self.isFolderUpload = isFolderUpload
        self.difficultyLevel = difficultyLevel
    }
}

public struct PieceworkUploadGroup: Identifiable, Equatable, Sendable {
    public let key: String
    public let isFolder: Bool
    public let items: [LocalUploadCandidate]
    public var id: String { key }

    public init(key: String, isFolder: Bool, items: [LocalUploadCandidate]) {
        self.key = key
        self.isFolder = isFolder
        self.items = items
    }
}

/// 资产网盘上传路径安全校验、无限层级递归扫描、自动过滤 macOS/NAS 杂项文件与按顶层作品文件夹计件分组。
public enum DriveUploadPlanner {
    private static let blockedSegments: Set<String> = [
        ".", "..", "@eadir", "#recycle", "__macosx", "thumbs.db", "desktop.ini", ".ds_store"
    ]

    public static func normalizeRelativePath(_ value: String?) -> String {
        guard let value else { return "" }
        return value
            .replacingOccurrences(of: "\\", with: "/")
            .trimmingCharacters(in: CharacterSet(charactersIn: "/ "))
    }

    public static func isPathAllowed(_ relativePath: String) -> Bool {
        let normalized = normalizeRelativePath(relativePath)
        guard !normalized.isEmpty else { return false }
        let segments = normalized.split(separator: "/").map { String($0) }
        for seg in segments {
            let lower = seg.lowercased()
            if blockedSegments.contains(lower) || lower.hasPrefix("._") {
                return false
            }
        }
        return true
    }

    /// 递归扫描拖入或选中的本地文件/文件夹，过滤系统垃圾文件并保留相对路径。
    public static func scanLocalURLs(_ urls: [URL]) -> [LocalUploadCandidate] {
        var results: [LocalUploadCandidate] = []
        let fm = FileManager.default

        for url in urls {
            var isDir: ObjCBool = false
            guard fm.fileExists(atPath: url.path, isDirectory: &isDir) else { continue }
            if !isDir.boolValue {
                let name = url.lastPathComponent
                guard isPathAllowed(name) else { continue }
                let size = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize).map(Int64.init) ?? 0
                results.append(LocalUploadCandidate(
                    displayName: name,
                    relativePath: name,
                    sizeBytes: size,
                    fullURL: url,
                    isFolderUpload: false
                ))
            } else {
                let rootName = url.lastPathComponent
                guard isPathAllowed(rootName),
                      let enumerator = fm.enumerator(
                          at: url,
                          includingPropertiesForKeys: [.isRegularFileKey, .fileSizeKey],
                          options: [.skipsHiddenFiles]
                      ) else { continue }

                let basePath = url.standardizedFileURL.path
                for case let childURL as URL in enumerator {
                    let vals = try? childURL.resourceValues(forKeys: [.isRegularFileKey, .fileSizeKey])
                    guard vals?.isRegularFile == true else { continue }
                    let childPath = childURL.standardizedFileURL.path
                    let suffix = childPath.hasPrefix(basePath)
                        ? String(childPath.dropFirst(basePath.count)).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
                        : childURL.lastPathComponent
                    let rel = normalizeRelativePath("\(rootName)/\(suffix)")
                    guard isPathAllowed(rel) else { continue }
                    results.append(LocalUploadCandidate(
                        displayName: childURL.lastPathComponent,
                        relativePath: rel,
                        sizeBytes: Int64(vals?.fileSize ?? 0),
                        fullURL: childURL,
                        isFolderUpload: true
                    ))
                }
            }
        }
        return results
    }

    /// 按顶层作品文件夹分组（同一顶层目录计为 1 组作品，散文件各自独立分组）。
    public static func groupByTopLevelWork(_ items: [LocalUploadCandidate]) -> [PieceworkUploadGroup] {
        var order: [String] = []
        var map: [String: (isFolder: Bool, items: [LocalUploadCandidate])] = [:]

        for item in items {
            let norm = normalizeRelativePath(item.relativePath)
            let parts = norm.split(separator: "/").map(String.init)
            let isFolder = item.isFolderUpload && parts.count > 1
            let key = isFolder ? parts[0] : norm
            if map[key] == nil {
                order.append(key)
                map[key] = (isFolder, [])
            }
            map[key]?.items.append(item)
        }

        return order.compactMap { key in
            guard let bucket = map[key] else { return nil }
            return PieceworkUploadGroup(key: key, isFolder: bucket.isFolder, items: bucket.items)
        }
    }
}

// MARK: - Media Delivery Client (LAN NAS Acceleration + Strict 409/410/403)

public struct MediaDeliveryInfoDTO: Equatable, Sendable, Codable {
    public var channel: String // lan | cloud
    public var url: String
    public var previewUrl: String?
    public var fileName: String?
    public var fileSize: Int64?

    enum CodingKeys: String, CodingKey {
        case channel, url
        case previewUrl = "preview_url"
        case fileName = "file_name"
        case fileSize = "file_size"
    }

    public init(channel: String = "cloud", url: String = "", previewUrl: String? = nil, fileName: String? = nil, fileSize: Int64? = nil) {
        self.channel = channel
        self.url = url
        self.previewUrl = previewUrl
        self.fileName = fileName
        self.fileSize = fileSize
    }
}

public protocol MediaHeadProber: Sendable {
    func headStatus(for url: URL, timeoutSeconds: TimeInterval) async throws -> Int
}

private struct DefaultMediaHeadProber: MediaHeadProber {
    func headStatus(for url: URL, timeoutSeconds: TimeInterval) async throws -> Int {
        var req = URLRequest(url: url)
        req.httpMethod = "HEAD"
        req.timeoutInterval = timeoutSeconds
        let (_, resp) = try await URLSession.shared.data(for: req)
        return (resp as? HTTPURLResponse)?.statusCode ?? 0
    }
}

/// 内网 NAS 媒体加速客户端（严格对齐 MediaDeliveryClient.cs）：
/// - 409/410/403 严格报错（绝不静默降级），仅网络超时或 5xx 降级云端；
/// - 60 秒 TTL 内存缓存（最多 512 项）。
public actor MediaDeliveryClient {
    public static let expectedGatewayOrigin = "https://media-cache.yongbo.cloud"

    private let transport: YongboHTTPTransport
    private let prober: any MediaHeadProber
    private var previewCache: [String: (info: MediaDeliveryInfoDTO, expiresAt: Date)] = [:]
    public private(set) var lanEnabled: Bool = false
    public private(set) var lastProbeAvailable: Bool = false

    public init(transport: YongboHTTPTransport, prober: (any MediaHeadProber)? = nil) {
        self.transport = transport
        self.prober = prober ?? DefaultMediaHeadProber()
    }

    public func setLanEnabled(_ enabled: Bool) {
        lanEnabled = enabled
        if !enabled { lastProbeAvailable = false }
    }

    public func probeLanGateway() async -> Bool {
        guard lanEnabled, let pingURL = URL(string: "\(Self.expectedGatewayOrigin)/edge/v1/ping") else {
            lastProbeAvailable = false
            return false
        }
        do {
            let status = try await prober.headStatus(for: pingURL, timeoutSeconds: 2.0)
            lastProbeAvailable = (200..<300).contains(status)
        } catch {
            lastProbeAvailable = false
        }
        return lastProbeAvailable
    }

    public func resolveDelivery(assetId: Int64, purpose: String = "preview") async throws -> MediaDeliveryInfoDTO {
        let cacheKey = "\(assetId):\(purpose):\(lanEnabled)"
        let now = Date()
        if let hit = previewCache[cacheKey], hit.expiresAt > now {
            return hit.info
        }

        struct DeliveryBody: Encodable, Sendable {
            let asset_id: Int64
            let purpose: String
            let prefer_lan: Bool
        }

        let resp: ApiDataEnvelope<MediaDeliveryInfoDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/assets/media/delivery",
            pathTemplate: "/v1/assets/media/delivery",
            body: DeliveryBody(asset_id: assetId, purpose: purpose, prefer_lan: lanEnabled)
        )
        var info = resp.data ?? MediaDeliveryInfoDTO()

        if info.channel.lowercased() == "lan", let lanURL = URL(string: info.url) {
            do {
                let status = try await prober.headStatus(for: lanURL, timeoutSeconds: 2.0)
                if status == 403 || status == 409 || status == 410 {
                    throw YongboAPIError(info: ApiErrorInfo(
                        statusCode: status,
                        code: "MEDIA_DELIVERY_REJECTED",
                        message: "媒体访问被拒绝或文件已失效（HTTP \(status)）。",
                        traceId: "",
                        method: "HEAD",
                        pathTemplate: "/v1/assets/media/delivery"
                    ))
                }
                if status >= 500 || status == 0 {
                    // 仅 5xx 降级云端
                    let cloudResp: ApiDataEnvelope<MediaDeliveryInfoDTO> = try await transport.sendJSON(
                        method: "POST",
                        pathAndQuery: "/v1/assets/media/delivery",
                        pathTemplate: "/v1/assets/media/delivery",
                        body: DeliveryBody(asset_id: assetId, purpose: purpose, prefer_lan: false)
                    )
                    info = cloudResp.data ?? info
                }
            } catch let apiErr as YongboAPIError {
                throw apiErr
            } catch {
                // 超时/连接失败降级云端
                let cloudResp: ApiDataEnvelope<MediaDeliveryInfoDTO> = try await transport.sendJSON(
                    method: "POST",
                    pathAndQuery: "/v1/assets/media/delivery",
                    pathTemplate: "/v1/assets/media/delivery",
                    body: DeliveryBody(asset_id: assetId, purpose: purpose, prefer_lan: false)
                )
                info = cloudResp.data ?? info
            }
        }

        if previewCache.count >= 512 {
            previewCache.removeAll()
        }
        previewCache[cacheKey] = (info, now.addingTimeInterval(60))
        return info
    }
}

// MARK: - Asset Explorer & Design Task DTOs & Client

public enum AssetWorkbenchMode: String, Sendable {
    case materialLibrary
    case customDelivery

    public var title: String {
        switch self {
        case .materialLibrary: "成品素材库"
        case .customDelivery: "定制交稿台"
        }
    }
}

public struct AssetDirectoryNodeDTO: Identifiable, Equatable, Hashable, Sendable, Codable {
    public var id: Int64
    public var parentId: Int64?
    public var name: String
    public var path: String
    public var itemCount: Int

    enum CodingKeys: String, CodingKey {
        case id, name, path
        case parentId = "parent_id"
        case itemCount = "item_count"
    }

    public init(id: Int64, parentId: Int64? = nil, name: String, path: String, itemCount: Int = 0) {
        self.id = id
        self.parentId = parentId
        self.name = name
        self.path = path
        self.itemCount = itemCount
    }
}

public struct AssetExplorerItemDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var directoryId: Int64
    public var directoryName: String
    public var fileName: String
    public var fileExt: String
    public var fileSize: Int64
    public var uploaderName: String
    public var difficultyLevel: String
    public var operationSource: String // client_upload | self_supplement | task_archive | deletion_trace
    public var supplementDate: String?
    public var uploadedAt: String
    public var previewUrl: String?
    public var downloadUrl: String?
    public var isDeleted: Bool
    public var deletedBy: String?
    public var deleteReason: String?

    enum CodingKeys: String, CodingKey {
        case id
        case directoryId = "directory_id"
        case directoryName = "directory_name"
        case fileName = "file_name"
        case fileExt = "file_ext"
        case fileSize = "file_size"
        case uploaderName = "uploader_name"
        case difficultyLevel = "difficulty_level"
        case operationSource = "operation_source"
        case supplementDate = "supplement_date"
        case uploadedAt = "uploaded_at"
        case previewUrl = "preview_url"
        case downloadUrl = "download_url"
        case isDeleted = "is_deleted"
        case deletedBy = "deleted_by"
        case deleteReason = "delete_reason"
    }

    public init(
        id: Int64,
        directoryId: Int64,
        directoryName: String,
        fileName: String,
        fileExt: String,
        fileSize: Int64,
        uploaderName: String,
        difficultyLevel: String = "标准",
        operationSource: String = "client_upload",
        supplementDate: String? = nil,
        uploadedAt: String = "",
        previewUrl: String? = nil,
        downloadUrl: String? = nil,
        isDeleted: Bool = false,
        deletedBy: String? = nil,
        deleteReason: String? = nil
    ) {
        self.id = id
        self.directoryId = directoryId
        self.directoryName = directoryName
        self.fileName = fileName
        self.fileExt = fileExt
        self.fileSize = fileSize
        self.uploaderName = uploaderName
        self.difficultyLevel = difficultyLevel
        self.operationSource = operationSource
        self.supplementDate = supplementDate
        self.uploadedAt = uploadedAt
        self.previewUrl = previewUrl
        self.downloadUrl = downloadUrl
        self.isDeleted = isDeleted
        self.deletedBy = deletedBy
        self.deleteReason = deleteReason
    }
}

public struct TaskAndAssetClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func listDriveItems(
        dirIds: [Int64] = [],
        operationSource: String? = nil,
        supplementDate: String? = nil,
        view: String? = nil,
        beforeId: Int64? = nil,
        query: String? = nil
    ) async throws -> [AssetExplorerItemDTO] {
        struct Page: Decodable, Sendable { let items: [AssetExplorerItemDTO]? }
        let dirParam = dirIds.isEmpty ? nil : dirIds.map(String.init).joined(separator: ",")
        let path = YongboHTTPTransport.buildQuery("/v1/asset-workbench/drive/items", parameters: [
            ("dir_ids", dirParam),
            ("operation_source", operationSource),
            ("supplement_date", supplementDate),
            ("view", view),
            ("before_id", beforeId.map(String.init)),
            ("q", query)
        ])
        let resp: ApiDataEnvelope<Page> = try await transport.sendJSON(
            method: "GET", pathAndQuery: path, pathTemplate: "/v1/asset-workbench/drive/items"
        )
        return resp.data?.items ?? []
    }
}
