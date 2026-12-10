import CryptoKit
import Foundation

/// Ed25519 签名热更新清单（对齐 origin/windows 6023fe7 UpdateVerifier.cs 协议）。
public struct UpdateManifest: Equatable, Sendable, Codable {
    public var version: String
    public var build: Int
    public var minimumSystem: String?
    public var arch: String?
    public var file: String
    public var size: Int64
    public var sha256: String
    public var notes: [String]
    public var publishedAt: String?
    public var forceUpdate: Bool
    public var minSupportedBuild: Int?
    public var minSupportedVersion: String?
    public var forceReason: String?

    public init(
        version: String,
        build: Int,
        minimumSystem: String? = nil,
        arch: String? = nil,
        file: String,
        size: Int64,
        sha256: String,
        notes: [String] = [],
        publishedAt: String? = nil,
        forceUpdate: Bool = false,
        minSupportedBuild: Int? = nil,
        minSupportedVersion: String? = nil,
        forceReason: String? = nil
    ) {
        self.version = version
        self.build = build
        self.minimumSystem = minimumSystem
        self.arch = arch
        self.file = file
        self.size = size
        self.sha256 = sha256
        self.notes = notes
        self.publishedAt = publishedAt
        self.forceUpdate = forceUpdate
        self.minSupportedBuild = minSupportedBuild
        self.minSupportedVersion = minSupportedVersion
        self.forceReason = forceReason
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = (try? c.decode(String.self, forKey: .version)) ?? ""
        build = (try? c.decode(Int.self, forKey: .build)) ?? 0
        minimumSystem = try? c.decode(String.self, forKey: .minimumSystem)
        arch = try? c.decode(String.self, forKey: .arch)
        file = (try? c.decode(String.self, forKey: .file)) ?? ""
        size = (try? c.decode(Int64.self, forKey: .size)) ?? 0
        sha256 = (try? c.decode(String.self, forKey: .sha256)) ?? ""
        notes = (try? c.decode([String].self, forKey: .notes)) ?? []
        publishedAt = try? c.decode(String.self, forKey: .publishedAt)
        forceUpdate = (try? c.decode(Bool.self, forKey: .forceUpdate)) ?? false
        minSupportedBuild = try? c.decode(Int.self, forKey: .minSupportedBuild)
        minSupportedVersion = try? c.decode(String.self, forKey: .minSupportedVersion)
        forceReason = try? c.decode(String.self, forKey: .forceReason)
    }
}

public enum UpdateDecision: Equatable, Sendable {
    case upToDate
    case optionalUpdate(UpdateManifest)
    case forcedUpdate(UpdateManifest, reason: String)
}

public enum UpdateVerifyError: Error, LocalizedError, Equatable, Sendable {
    case notConfigured
    case badSignature
    case badManifest(String)
    case badPackage(String)

    public var errorDescription: String? {
        switch self {
        case .notConfigured: "当前版本尚未配置 macOS 更新服务器地址或公钥。"
        case .badSignature: "更新清单 Ed25519 数字签名校验失败，已中止更新。"
        case .badManifest(let r): "更新清单格式异常：\(r)"
        case .badPackage(let r): "更新包校验失败：\(r)"
        }
    }
}

/// 永箔工作台 macOS 热更新校验器（原生 CryptoKit Ed25519 + SHA-256 + SemVer + 双重强更判定）。
public enum UpdateVerifier {
    public static let currentAppVersion = "1.0.3"
    public static let currentAppBuild = 4

    /// 比较标准三段式语义化版本号（如 "1.0.3" vs "1.0.10"）。
    public static func compareSemVer(_ lhs: String, _ rhs: String) -> Int {
        let a = parseSemVer(lhs)
        let b = parseSemVer(rhs)
        for i in 0..<3 {
            if a[i] != b[i] { return a[i] < b[i] ? -1 : 1 }
        }
        return 0
    }

    private static func parseSemVer(_ raw: String) -> [Int] {
        let clean = raw
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "vV"))
            .split(separator: "-", maxSplits: 1)
            .first
            .map(String.init) ?? ""
        let parts = clean.split(separator: ".").compactMap { Int($0) }
        return [
            parts.count > 0 ? parts[0] : 0,
            parts.count > 1 ? parts[1] : 0,
            parts.count > 2 ? parts[2] : 0
        ]
    }

    /// 校验 Ed25519 签名（支持 Base64 编码的 32 字节原始公钥与 64 字节签名）并解析清单。
    public static func verifyAndDecodeManifest(
        manifestData: Data,
        signatureBase64: String,
        publicKeyBase64: String
    ) throws -> UpdateManifest {
        guard let pubBytes = Data(base64Encoded: publicKeyBase64.trimmingCharacters(in: .whitespacesAndNewlines)),
              let sigBytes = Data(base64Encoded: signatureBase64.trimmingCharacters(in: .whitespacesAndNewlines)),
              let publicKey = try? Curve25519.Signing.PublicKey(rawRepresentation: pubBytes) else {
            throw UpdateVerifyError.badSignature
        }
        guard publicKey.isValidSignature(sigBytes, for: manifestData) else {
            throw UpdateVerifyError.badSignature
        }
        do {
            let manifest = try YongboJSON.decoder.decode(UpdateManifest.self, from: manifestData)
            guard !manifest.version.isEmpty, manifest.build > 0, !manifest.file.isEmpty else {
                throw UpdateVerifyError.badManifest("缺少 version / build / file 必填字段")
            }
            return manifest
        } catch let err as UpdateVerifyError {
            throw err
        } catch {
            throw UpdateVerifyError.badManifest(error.localizedDescription)
        }
    }

    /// 判定更新策略（完整对齐 SemVer + build + minSupportedBuild + minSupportedVersion + forceUpdate）。
    public static func evaluate(
        manifest: UpdateManifest,
        currentVersion: String = currentAppVersion,
        currentBuild: Int = currentAppBuild
    ) -> UpdateDecision {
        let verCmp = compareSemVer(manifest.version, currentVersion)
        let isNewer = verCmp > 0 || (verCmp == 0 && manifest.build > currentBuild)
        guard isNewer else { return .upToDate }

        var forcedReasons: [String] = []
        if manifest.forceUpdate {
            forcedReasons.append(manifest.forceReason?.isEmpty == false ? manifest.forceReason! : "服务端要求升级至最新版本以保持业务兼容。")
        }
        if let minBuild = manifest.minSupportedBuild, currentBuild < minBuild {
            forcedReasons.append("当前内部版本号（build \(currentBuild)）低于最低支持要求（build \(minBuild)）。")
        }
        if let minVer = manifest.minSupportedVersion,
           !minVer.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
           compareSemVer(currentVersion, minVer) < 0 {
            forcedReasons.append("当前版本（v\(currentVersion)）低于最低支持版本（v\(minVer)）。")
        }

        if let reason = forcedReasons.first {
            return .forcedUpdate(manifest, reason: reason)
        }
        return .optionalUpdate(manifest)
    }

    /// 校验本地下载更新包的字节大小与 SHA-256 摘要（流式分块读取，支持大包低内存校验）。
    public static func verifyPackageFile(at fileURL: URL, expectedSize: Int64, expectedSha256: String) throws {
        guard FileManager.default.fileExists(atPath: fileURL.path) else {
            throw UpdateVerifyError.badPackage("安装包文件不存在")
        }
        let attrs = try FileManager.default.attributesOfItem(atPath: fileURL.path)
        let actualSize = (attrs[.size] as? NSNumber)?.int64Value ?? 0
        if expectedSize > 0 && actualSize != expectedSize {
            throw UpdateVerifyError.badPackage("文件大小不匹配（预期 \(expectedSize)，实际 \(actualSize)）")
        }

        let handle = try FileHandle(forReadingFrom: fileURL)
        defer { try? handle.close() }
        var hasher = SHA256()
        while autoreleasepool(invoking: {
            let chunk = handle.readData(ofLength: 1024 * 1024)
            guard !chunk.isEmpty else { return false }
            hasher.update(data: chunk)
            return true
        }) {}

        let digestHex = hasher.finalize().map { String(format: "%02x", $0) }.joined()
        let expected = expectedSha256.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard digestHex == expected else {
            throw UpdateVerifyError.badPackage("SHA-256 校验未通过")
        }
    }
}
