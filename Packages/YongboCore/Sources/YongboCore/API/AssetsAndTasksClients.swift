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

public struct WorkbenchDriveDirectoryDTO: Equatable, Sendable, Codable {
    public var directoryId: Int64?
    public var name: String
    public var prefix: String?
    public var difficultyClass: String?
    public var fileCount: Int
    public var orderCount: Int

    enum CodingKeys: String, CodingKey {
        case name, prefix
        case directoryId = "directory_id"
        case difficultyClass = "difficulty_class"
        case fileCount = "file_count"
        case orderCount = "order_count"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        directoryId = try? c.decode(Int64.self, forKey: .directoryId)
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        prefix = try? c.decode(String.self, forKey: .prefix)
        difficultyClass = try? c.decode(String.self, forKey: .difficultyClass)
        fileCount = (try? c.decode(Int.self, forKey: .fileCount)) ?? 0
        orderCount = (try? c.decode(Int.self, forKey: .orderCount)) ?? 0
    }
}

public struct WorkbenchDriveFileFullDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var submissionId: Int64
    public var submissionNo: String
    public var ownerUserId: Int64
    public var ownerName: String?
    public var ownerUsername: String?
    public var supplementDate: String?
    public var uploadDirectoryId: Int64?
    public var uploadDirectoryName: String
    public var difficultyClass: String?
    public var orderNo: String
    public var originalFilename: String
    public var displayName: String?
    public var relativePath: String?
    public var fileType: String
    public var mimeType: String
    public var fileSize: Int64
    public var previewStatus: String
    public var operationSource: String?
    public var createdAt: String

    public var effectiveName: String {
        if let d = displayName?.trimmingCharacters(in: .whitespacesAndNewlines), !d.isEmpty { return d }
        return originalFilename
    }

    enum CodingKeys: String, CodingKey {
        case id
        case submissionId = "submission_id"
        case submissionNo = "submission_no"
        case ownerUserId = "owner_user_id"
        case ownerName = "owner_name"
        case ownerUsername = "owner_username"
        case supplementDate = "supplement_date"
        case uploadDirectoryId = "upload_directory_id"
        case uploadDirectoryName = "upload_directory_name"
        case difficultyClass = "difficulty_class"
        case orderNo = "order_no"
        case originalFilename = "original_filename"
        case displayName = "display_name"
        case relativePath = "relative_path"
        case fileType = "file_type"
        case mimeType = "mime_type"
        case fileSize = "file_size"
        case previewStatus = "preview_status"
        case operationSource = "operation_source"
        case createdAt = "created_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        submissionId = (try? c.decode(Int64.self, forKey: .submissionId)) ?? 0
        submissionNo = (try? c.decode(String.self, forKey: .submissionNo)) ?? ""
        ownerUserId = (try? c.decode(Int64.self, forKey: .ownerUserId)) ?? 0
        ownerName = try? c.decode(String.self, forKey: .ownerName)
        ownerUsername = try? c.decode(String.self, forKey: .ownerUsername)
        supplementDate = try? c.decode(String.self, forKey: .supplementDate)
        uploadDirectoryId = try? c.decode(Int64.self, forKey: .uploadDirectoryId)
        uploadDirectoryName = (try? c.decode(String.self, forKey: .uploadDirectoryName)) ?? ""
        difficultyClass = try? c.decode(String.self, forKey: .difficultyClass)
        orderNo = (try? c.decode(String.self, forKey: .orderNo)) ?? ""
        originalFilename = (try? c.decode(String.self, forKey: .originalFilename)) ?? ""
        displayName = try? c.decode(String.self, forKey: .displayName)
        relativePath = try? c.decode(String.self, forKey: .relativePath)
        fileType = (try? c.decode(String.self, forKey: .fileType)) ?? ""
        mimeType = (try? c.decode(String.self, forKey: .mimeType)) ?? ""
        fileSize = (try? c.decode(Int64.self, forKey: .fileSize)) ?? 0
        previewStatus = (try? c.decode(String.self, forKey: .previewStatus)) ?? ""
        operationSource = try? c.decode(String.self, forKey: .operationSource)
        createdAt = (try? c.decode(String.self, forKey: .createdAt)) ?? ""
    }
}

public struct MaterialFolderRowDTO: Equatable, Sendable, Codable {
    public var path: String
    public var name: String
    public var sourceType: String
    public var fileCount: Int

    enum CodingKeys: String, CodingKey {
        case path, name
        case sourceType = "source_type"
        case fileCount = "file_count"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        path = (try? c.decode(String.self, forKey: .path)) ?? ""
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        sourceType = (try? c.decode(String.self, forKey: .sourceType)) ?? ""
        fileCount = (try? c.decode(Int.self, forKey: .fileCount)) ?? 0
    }
}

public struct SystemAssetRowDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var resourceId: String?
    public var sourceType: String?
    public var sourceLabel: String?
    public var skuCode: String?
    public var primarySkuCode: String?
    public var fileName: String?
    public var originalFilename: String?
    public var productName: String?
    public var previewUrl: String?
    public var downloadUrl: String?
    public var createdByName: String?
    public var originPath: String?
    public var createdAt: String?

    public var displayName: String {
        for cand in [fileName, originalFilename, productName] {
            if let s = cand?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty { return s }
        }
        return "素材 #\(id)"
    }

    enum CodingKeys: String, CodingKey {
        case id
        case resourceId = "resource_id"
        case sourceType = "source_type"
        case sourceLabel = "source_label"
        case skuCode = "sku_code"
        case primarySkuCode = "primary_sku_code"
        case fileName = "file_name"
        case originalFilename = "original_filename"
        case productName = "product_name"
        case previewUrl = "preview_url"
        case downloadUrl = "download_url"
        case createdByName = "created_by_name"
        case originPath = "origin_path"
        case createdAt = "created_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        resourceId = try? c.decode(String.self, forKey: .resourceId)
        sourceType = try? c.decode(String.self, forKey: .sourceType)
        sourceLabel = try? c.decode(String.self, forKey: .sourceLabel)
        skuCode = try? c.decode(String.self, forKey: .skuCode)
        primarySkuCode = try? c.decode(String.self, forKey: .primarySkuCode)
        fileName = try? c.decode(String.self, forKey: .fileName)
        originalFilename = try? c.decode(String.self, forKey: .originalFilename)
        productName = try? c.decode(String.self, forKey: .productName)
        previewUrl = try? c.decode(String.self, forKey: .previewUrl)
        downloadUrl = try? c.decode(String.self, forKey: .downloadUrl)
        createdByName = try? c.decode(String.self, forKey: .createdByName)
        originPath = try? c.decode(String.self, forKey: .originPath)
        createdAt = try? c.decode(String.self, forKey: .createdAt)
    }
}

public struct MaterialBrowseResultDTO: Equatable, Sendable, Codable {
    public var path: String
    public var folders: [MaterialFolderRowDTO]
    public var files: [SystemAssetRowDTO]
    public var total: Int

    public init(path: String = "", folders: [MaterialFolderRowDTO] = [], files: [SystemAssetRowDTO] = [], total: Int = 0) {
        self.path = path
        self.folders = folders
        self.files = files
        self.total = total
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        path = (try? c.decode(String.self, forKey: .path)) ?? ""
        folders = (try? c.decode([MaterialFolderRowDTO].self, forKey: .folders)) ?? []
        files = (try? c.decode([SystemAssetRowDTO].self, forKey: .files)) ?? []
        total = (try? c.decode(Int.self, forKey: .total)) ?? files.count
    }
}

public struct WorkbenchFilePreviewDTO: Equatable, Sendable, Codable {
    public var fileId: Int64
    public var status: String
    public var preparing: Bool
    public var previewUrl: String?
    public var downloadUrl: String?
    public var filename: String?
    public var fileSize: Int64?

    enum CodingKeys: String, CodingKey {
        case status, preparing, filename
        case fileId = "file_id"
        case previewUrl = "preview_url"
        case downloadUrl = "download_url"
        case fileSize = "file_size"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        fileId = (try? c.decode(Int64.self, forKey: .fileId)) ?? 0
        status = (try? c.decode(String.self, forKey: .status)) ?? ""
        preparing = (try? c.decode(Bool.self, forKey: .preparing)) ?? false
        previewUrl = try? c.decode(String.self, forKey: .previewUrl)
        downloadUrl = try? c.decode(String.self, forKey: .downloadUrl)
        filename = try? c.decode(String.self, forKey: .filename)
        fileSize = try? c.decode(Int64.self, forKey: .fileSize)
    }
}

public struct TaskAndAssetClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    /// 1:1 对齐 Windows WorkbenchClient.ListDriveDirectoriesAsync (`/v1/asset-workbench/drive/directories`)
    public func listDriveDirectories() async throws -> [AssetDirectoryNodeDTO] {
        let resp: ApiDataEnvelope<[WorkbenchDriveDirectoryDTO]> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/drive/directories",
            pathTemplate: "/v1/asset-workbench/drive/directories"
        )
        return (resp.data ?? []).enumerated().map { idx, d in
            AssetDirectoryNodeDTO(
                id: d.directoryId ?? Int64(-(idx + 1)),
                name: d.name.isEmpty ? "未分组目录" : d.name,
                path: d.prefix ?? "/\(d.name)",
                itemCount: d.fileCount
            )
        }
    }

    /// 1:1 对齐 Windows WorkbenchClient.ListDriveFilesFullAsync (`/v1/asset-workbench/drive/files`)
    public func listDriveItems(
        dirIds: [Int64] = [],
        operationSource: String? = nil,
        supplementDate: String? = nil,
        query: String? = nil,
        page: Int = 1,
        pageSize: Int = 50
    ) async throws -> [AssetExplorerItemDTO] {
        let positiveDirIds = dirIds.filter { $0 > 0 }
        let dirParam = positiveDirIds.isEmpty ? nil : positiveDirIds.map(String.init).joined(separator: ",")
        let unassigned = dirIds.contains(where: { $0 <= 0 }) && positiveDirIds.isEmpty
        let path = YongboHTTPTransport.buildQuery("/v1/asset-workbench/drive/files", parameters: [
            ("unassigned", unassigned ? "1" : nil),
            ("dir_ids", dirParam),
            ("operation_source", operationSource),
            ("supplement_date", supplementDate),
            ("q", query),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiPagedEnvelope<WorkbenchDriveFileFullDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/asset-workbench/drive/files",
            timeout: 30
        )
        return resp.data.map { row in
            let name = row.effectiveName
            let ext = (name as NSString).pathExtension.lowercased()
            return AssetExplorerItemDTO(
                id: row.id,
                directoryId: row.uploadDirectoryId ?? 0,
                directoryName: row.uploadDirectoryName.isEmpty ? "未分组" : row.uploadDirectoryName,
                fileName: name,
                fileExt: ext.isEmpty ? (row.fileType.isEmpty ? "file" : row.fileType) : ext,
                fileSize: row.fileSize,
                uploaderName: row.ownerName ?? row.ownerUsername ?? "成员",
                difficultyLevel: row.difficultyClass ?? "标准",
                operationSource: row.operationSource ?? "client_upload",
                supplementDate: row.supplementDate,
                uploadedAt: TaskMapper.formatShortTime(TaskMapper.parseDate(row.createdAt)),
                previewUrl: nil,
                downloadUrl: nil,
                isDeleted: false
            )
        }
    }

    /// 1:1 对齐 Windows WorkbenchAdminClient.ListAllDeletionTracesAsync (`/v1/asset-workbench/events?view=deletions&before_id=...`)
    public func listDeletionItems(
        date: String? = nil,
        maxRows: Int = 500
    ) async throws -> [AssetExplorerItemDTO] {
        struct EventRow: Decodable, Sendable {
            let id: Int64
            let event_type: String?
            let entity_id: Int64?
            let actor_name: String?
            let actor_username: String?
            let created_at: String?
            let payload: [String: JSONValue]?
        }
        var results: [AssetExplorerItemDTO] = []
        var beforeId: Int64? = nil
        while results.count < maxRows {
            let url = YongboHTTPTransport.buildQuery("/v1/asset-workbench/events", parameters: [
                ("view", "deletions"),
                ("date", date?.isEmpty == true ? nil : date),
                ("before_id", beforeId.map(String.init)),
                ("page", "1"),
                ("page_size", "100")
            ])
            let resp: ApiPagedEnvelope<EventRow> = try await transport.sendJSON(
                method: "GET",
                pathAndQuery: url,
                pathTemplate: "/v1/asset-workbench/events",
                timeout: 30
            )
            if resp.data.isEmpty { break }
            var advanced = false
            for ev in resp.data {
                if let prev = beforeId, ev.id >= prev { continue }
                beforeId = ev.id
                advanced = true
                let p = ev.payload
                let nameCand = p?["original_filename"]?.stringValue
                    ?? p?["filename"]?.stringValue
                    ?? p?["file_name"]?.stringValue
                    ?? p?["submission_no"]?.stringValue
                let name = (nameCand?.isEmpty == false ? nameCand! : "删除记录 #\(ev.id)")
                let ext = (name as NSString).pathExtension.lowercased()
                let dirName = p?["upload_directory_name"]?.stringValue
                    ?? p?["directory_name"]?.stringValue
                    ?? "删除溯源"
                let actor = ev.actor_name ?? ev.actor_username ?? "系统"
                let reason = p?["reason"]?.stringValue ?? p?["delete_reason"]?.stringValue ?? "已删除"
                let fileSizeBytes = Int64(p?["file_size"]?.stringValue ?? "0") ?? 0
                results.append(AssetExplorerItemDTO(
                    id: ev.entity_id ?? ev.id,
                    directoryId: 0,
                    directoryName: dirName,
                    fileName: name,
                    fileExt: ext.isEmpty ? "file" : ext,
                    fileSize: fileSizeBytes,
                    uploaderName: p?["owner_name"]?.stringValue ?? actor,
                    difficultyLevel: p?["difficulty_class"]?.stringValue ?? "标准",
                    operationSource: p?["operation_source"]?.stringValue ?? "client_upload",
                    supplementDate: p?["supplement_date"]?.stringValue,
                    uploadedAt: TaskMapper.formatLocalDateTime(ev.created_at),
                    isDeleted: true,
                    deletedBy: actor,
                    deleteReason: reason
                ))
            }
            if !advanced || resp.data.count < 100 { break }
        }
        return results
    }

    /// 1:1 对齐 Windows AssetResourceClient.BrowseMaterialsAsync (`/v1/asset-workbench/materials/browse`, `page_size`)
    public func browseMaterials(
        path folderPath: String = "",
        source: String? = nil,
        page: Int = 1,
        pageSize: Int = 40
    ) async throws -> MaterialBrowseResultDTO {
        let url = YongboHTTPTransport.buildQuery("/v1/asset-workbench/materials/browse", parameters: [
            ("path", folderPath.isEmpty ? nil : folderPath),
            ("source", source == nil || source == "all" ? nil : source),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiDataEnvelope<MaterialBrowseResultDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: url,
            pathTemplate: "/v1/asset-workbench/materials/browse",
            timeout: 30
        )
        return resp.data ?? MaterialBrowseResultDTO()
    }

    /// 1:1 对齐 Windows AssetResourceClient.SearchSystemAssetsAsync (`/v1/asset-workbench/system-search`)
    public func searchSystemAssets(
        query: String? = nil,
        page: Int = 1,
        pageSize: Int = 40
    ) async throws -> [SystemAssetRowDTO] {
        struct Result: Decodable, Sendable { let items: [SystemAssetRowDTO]? }
        let url = YongboHTTPTransport.buildQuery("/v1/asset-workbench/system-search", parameters: [
            ("q", query),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiDataEnvelope<Result> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: url,
            pathTemplate: "/v1/asset-workbench/system-search",
            timeout: 30
        )
        return resp.data?.items ?? []
    }

    /// 1:1 对齐 Windows AssetResourceClient.SearchClientMaterialsAsync (`/v1/asset-workbench/client-materials/search`)
    public func searchClientMaterials(
        query: String? = nil,
        page: Int = 1,
        pageSize: Int = 40
    ) async throws -> [SystemAssetRowDTO] {
        struct ClientRow: Decodable, Sendable {
            let id: Int64
            let asset_id: Int64?
            let title: String?
            let filename_snapshot: String?
            let source_label: String?
            let source_type: String?
            let created_at: String?
        }
        struct Result: Decodable, Sendable { let items: [ClientRow]? }
        let url = YongboHTTPTransport.buildQuery("/v1/asset-workbench/client-materials/search", parameters: [
            ("q", query),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        let resp: ApiDataEnvelope<Result> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: url,
            pathTemplate: "/v1/asset-workbench/client-materials/search",
            timeout: 30
        )
        return (resp.data?.items ?? []).map { r in
            let encoded = try? JSONEncoder().encode([
                "id": String(r.asset_id ?? r.id),
                "file_name": r.filename_snapshot ?? r.title ?? "素材 #\(r.id)",
                "product_name": r.title ?? "",
                "source_label": r.source_label ?? "客户端素材",
                "source_type": r.source_type ?? "client_material",
                "created_at": r.created_at ?? ""
            ])
            if let encoded, let row = try? JSONDecoder().decode(SystemAssetRowDTO.self, from: encoded) {
                return row
            }
            return try! JSONDecoder().decode(SystemAssetRowDTO.self, from: Data("{\"id\":\(r.id)}".utf8))
        }
    }

    /// 真实分片/直传上传并提交计件提交单（1:1 对齐 Windows UploadLocalFileAsync + SubmitUploadedSessionsAsync）
    public func uploadAndSubmitCandidates(
        _ candidates: [LocalUploadCandidate],
        uploadDirectoryId: Int64?,
        orderNo: String? = nil,
        notes: String? = nil
    ) async throws -> Int {
        guard !candidates.isEmpty else { return 0 }

        struct CreateSessionBody: Encodable, Sendable {
            let filename: String
            let file_size: Int64
            let mime_type: String
            let upload_directory_id: Int64?
            let relative_path: String
            let is_folder_upload: Bool
            let expected_business_month: String
            let upload_batch_id: String
        }
        struct UploadSessionObj: Decodable, Sendable {
            let session_id: String?
            let id: String?
            var effectiveId: String { session_id ?? id ?? "" }
        }
        struct UploadPartPlan: Decodable, Sendable {
            let part_number: Int?
            let upload_url: String?
            let url: String?
        }
        struct UploadPlanObj: Decodable, Sendable {
            let mode: String?
            let upload_url: String?
            let put_url: String?
            let parts: [UploadPartPlan]?
            let headers: [String: String]?
        }
        struct CreateSessionResp: Decodable, Sendable {
            let session: UploadSessionObj?
            let plan: UploadPlanObj?
        }
        struct CompletedPart: Encodable, Sendable {
            let part_number: Int
            let etag: String
        }
        struct CompleteBody: Encodable, Sendable {
            let parts: [CompletedPart]
        }
        struct SubItem: Encodable, Sendable {
            let order_no: String?
            let difficulty_class: String?
            let finalized: Bool
            let page_count: Int
            let item_count: Int
            let upload_session_ids: [String]
        }
        struct SubReq: Encodable, Sendable {
            let notes: String?
            let expected_business_month: String
            let items: [SubItem]
        }

        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM"
        let bizMonth = df.string(from: Date())
        let batchId = UUID().uuidString

        let groups = DriveUploadPlanner.groupByTopLevelWork(candidates)
        var submissionItems: [SubItem] = []

        for group in groups {
            var sessionIds: [String] = []
            let diff = group.items.first?.difficultyLevel ?? "标准"
            for candidate in group.items {
                let data = try Data(contentsOf: candidate.fullURL)
                let body = CreateSessionBody(
                    filename: candidate.displayName,
                    file_size: Int64(data.count),
                    mime_type: "application/octet-stream",
                    upload_directory_id: uploadDirectoryId,
                    relative_path: candidate.relativePath,
                    is_folder_upload: candidate.isFolderUpload,
                    expected_business_month: bizMonth,
                    upload_batch_id: batchId
                )
                let created: ApiDataEnvelope<CreateSessionResp> = try await transport.sendJSON(
                    method: "POST",
                    pathAndQuery: "/v1/asset-workbench/upload-sessions",
                    pathTemplate: "/v1/asset-workbench/upload-sessions",
                    body: body,
                    timeout: 30
                )
                guard let sess = created.data?.session, !sess.effectiveId.isEmpty,
                      let plan = created.data?.plan else {
                    throw YongboAPIError(info: ApiErrorInfo(
                        statusCode: 500, code: "UPLOAD_PLAN_MISSING",
                        message: "服务端未返回有效上传计划（\(candidate.displayName)）。",
                        traceId: "", method: "POST", pathTemplate: "/v1/asset-workbench/upload-sessions"
                    ))
                }

                var completedParts: [CompletedPart] = []
                if let directStr = plan.upload_url ?? plan.put_url ?? plan.parts?.first?.upload_url ?? plan.parts?.first?.url,
                   let directURL = URL(string: directStr) {
                    var req = URLRequest(url: directURL)
                    req.httpMethod = "PUT"
                    req.httpBody = data
                    req.timeoutInterval = 180
                    for (k, v) in (plan.headers ?? [:]) {
                        req.setValue(v, forHTTPHeaderField: k)
                    }
                    let (_, resp) = try await URLSession.shared.data(for: req)
                    if let http = resp as? HTTPURLResponse {
                        guard (200..<300).contains(http.statusCode) else {
                            throw YongboAPIError(info: ApiErrorInfo(
                                statusCode: http.statusCode, code: "OSS_PUT_FAILED",
                                message: "对象存储直传失败（HTTP \(http.statusCode)）。",
                                traceId: "", method: "PUT", pathTemplate: "oss"
                            ))
                        }
                        let etag = (http.value(forHTTPHeaderField: "ETag") ?? "").trimmingCharacters(in: CharacterSet(charactersIn: "\""))
                        completedParts.append(CompletedPart(part_number: 1, etag: etag))
                    }
                }

                let esc = sess.effectiveId.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? sess.effectiveId
                try await transport.sendNoContent(
                    method: "POST",
                    pathAndQuery: "/v1/asset-workbench/upload-sessions/\(esc)/complete",
                    pathTemplate: "/v1/asset-workbench/upload-sessions/{session_id}/complete",
                    body: CompleteBody(parts: completedParts),
                    timeout: 30
                )
                sessionIds.append(sess.effectiveId)
            }
            if !sessionIds.isEmpty {
                submissionItems.append(SubItem(
                    order_no: orderNo,
                    difficulty_class: diff,
                    finalized: true,
                    page_count: 1,
                    item_count: 1,
                    upload_session_ids: sessionIds
                ))
            }
        }

        guard !submissionItems.isEmpty else { return 0 }
        try await transport.sendNoContent(
            method: "POST",
            pathAndQuery: "/v1/asset-workbench/submissions",
            pathTemplate: "/v1/asset-workbench/submissions",
            body: SubReq(notes: notes, expected_business_month: bizMonth, items: submissionItems),
            timeout: 45
        )
        return candidates.count
    }

    public func getDriveFilePreview(fileId: Int64) async throws -> WorkbenchFilePreviewDTO? {
        let resp: ApiDataEnvelope<WorkbenchFilePreviewDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/files/\(fileId)/preview",
            pathTemplate: "/v1/asset-workbench/files/{file_id}/preview"
        )
        return resp.data
    }

    public func getDriveFileDownload(fileId: Int64) async throws -> WorkbenchFilePreviewDTO? {
        let resp: ApiDataEnvelope<WorkbenchFilePreviewDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/files/\(fileId)/download",
            pathTemplate: "/v1/asset-workbench/files/{file_id}/download"
        )
        return resp.data
    }

    public func getSystemAssetPreview(assetId: Int64) async throws -> WorkbenchFilePreviewDTO? {
        let resp: ApiDataEnvelope<WorkbenchFilePreviewDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/system-assets/\(assetId)/preview?rendition=preview",
            pathTemplate: "/v1/asset-workbench/system-assets/{asset_id}/preview"
        )
        return resp.data
    }

    public func getSystemAssetDownload(assetId: Int64) async throws -> WorkbenchFilePreviewDTO? {
        let resp: ApiDataEnvelope<WorkbenchFilePreviewDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/asset-workbench/system-assets/\(assetId)/download",
            pathTemplate: "/v1/asset-workbench/system-assets/{asset_id}/download"
        )
        return resp.data
    }
}
