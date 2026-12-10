import Foundation

/// 客户端连接与认证模式（对齐统一 OA Cookie 与主站 Bearer 双模式契约）。
public enum ApiAuthMode: String, CaseIterable, Identifiable, Sendable, Codable {
    case unifiedOaCookie = "UnifiedOaCookie"
    case mainBearer = "MainBearer"
    case demoOffline = "DemoOffline"

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .unifiedOaCookie: "统一 OA 工作台 (Cookie)"
        case .mainBearer: "主站 / 资产工作台 (Bearer)"
        case .demoOffline: "离线演示"
        }
    }

    public static func parse(_ raw: String?) -> ApiAuthMode? {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else { return nil }
        return allCases.first { $0.rawValue.caseInsensitiveCompare(trimmed) == .orderedSame }
    }
}

public struct ApiValidationViolation: Equatable, Sendable, Codable {
    public let field: String
    public let code: String
    public let message: String

    public init(field: String, code: String, message: String) {
        self.field = field
        self.code = code
        self.message = message
    }
}

public struct ApiErrorInfo: Equatable, Sendable {
    public let statusCode: Int
    public let code: String
    public let message: String
    public let traceId: String
    public let method: String
    public let pathTemplate: String
    public let violations: [ApiValidationViolation]
    public let retryAfter: TimeInterval?
    public let detailsJSON: String?

    public init(
        statusCode: Int,
        code: String,
        message: String,
        traceId: String,
        method: String,
        pathTemplate: String,
        violations: [ApiValidationViolation] = [],
        retryAfter: TimeInterval? = nil,
        detailsJSON: String? = nil
    ) {
        self.statusCode = statusCode
        self.code = code
        self.message = message
        self.traceId = traceId
        self.method = method
        self.pathTemplate = pathTemplate
        self.violations = violations
        self.retryAfter = retryAfter
        self.detailsJSON = detailsJSON
    }

    public func tryGetDetailInt64(_ propertyName: String) -> Int64? {
        guard let detailsJSON, let data = detailsJSON.data(using: .utf8),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let value = obj[propertyName] else {
            return nil
        }
        if let n = value as? NSNumber { return n.int64Value }
        if let s = value as? String { return Int64(s.trimmingCharacters(in: .whitespacesAndNewlines)) }
        return nil
    }

    public func decodeDetails<T: Decodable>(_ type: T.Type, decoder: JSONDecoder = YongboJSON.decoder) -> T? {
        guard let detailsJSON, let data = detailsJSON.data(using: .utf8) else { return nil }
        return try? decoder.decode(type, from: data)
    }
}

/// 统一的永箔后端 API 异常（兼容主站 ErrorResponse、OA v2 StandardError 与旧版字符串错误）。
public struct YongboAPIError: Error, LocalizedError, Equatable, Sendable {
    public let info: ApiErrorInfo

    public var statusCode: Int { info.statusCode }
    public var errorCode: String { info.code }
    public var traceId: String { info.traceId }
    public var isUnauthorized: Bool { statusCode == 401 }
    public var isForbidden: Bool { statusCode == 403 }
    public var isNotFound: Bool { statusCode == 404 }
    public var isConflict: Bool { statusCode == 409 }
    public var isGone: Bool { statusCode == 410 }
    public var isRateLimited: Bool { statusCode == 429 }

    public init(info: ApiErrorInfo) {
        self.info = info
    }

    public var userFriendlyMessage: String {
        let baseMsg: String
        if !info.message.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            baseMsg = info.message
        } else {
            switch statusCode {
            case 401: baseMsg = "登录会话已失效，请重新登录"
            case 403: baseMsg = "当前账号无权执行该操作或超出数据范围"
            case 404: baseMsg = "请求的资源不存在或不在可见范围内"
            case 409: baseMsg = "数据版本已变化，请刷新后再试"
            case 410: baseMsg = "该文件或历史版本已不可用"
            case 429: baseMsg = "请求过于频繁，请稍后重试"
            case 503, 504: baseMsg = "服务暂不可用或上游超时，请稍后重试"
            default: baseMsg = "请求失败（HTTP \(statusCode)）"
            }
        }
        return info.traceId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            ? baseMsg
            : "\(baseMsg)（追踪号 \(info.traceId)）"
    }

    public var errorDescription: String? {
        userFriendlyMessage
    }

    public var technicalDescription: String {
        let tracePart = info.traceId.isEmpty ? "" : " (trace_id=\(info.traceId))"
        return "[\(info.method) \(info.pathTemplate)] HTTP \(info.statusCode) \(info.code): \(info.message)\(tracePart)"
    }

    public static func parseError(
        statusCode: Int,
        method: String,
        pathTemplate: String,
        rawBody: String?,
        headerTraceId: String?,
        retryAfter: TimeInterval? = nil
    ) -> ApiErrorInfo {
        var code = ""
        var message = ""
        var traceId = (headerTraceId ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        var violations: [ApiValidationViolation] = []
        var detailsJSON: String? = nil

        if let rawBody, !rawBody.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            if let data = rawBody.data(using: .utf8),
               let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                if let errObj = root["error"] as? [String: Any] {
                    if let c = errObj["code"] as? String { code = c }
                    if let m = errObj["message"] as? String { message = m }
                    if traceId.isEmpty, let t = errObj["trace_id"] as? String { traceId = t }
                    if let det = errObj["details"], !(det is NSNull),
                       JSONSerialization.isValidJSONObject(det),
                       let detData = try? JSONSerialization.data(withJSONObject: det),
                       let detStr = String(data: detData, encoding: .utf8) {
                        detailsJSON = detStr
                    }
                    if let vArr = errObj["violations"] as? [[String: Any]] {
                        for item in vArr {
                            violations.append(ApiValidationViolation(
                                field: item["field"] as? String ?? "",
                                code: item["code"] as? String ?? "",
                                message: item["message"] as? String ?? ""
                            ))
                        }
                    }
                } else if let errStr = root["error"] as? String {
                    message = errStr
                }

                if code.isEmpty, let c = root["code"] as? String { code = c }
                if message.isEmpty, let m = root["message"] as? String { message = m }
                if traceId.isEmpty, let t = root["trace_id"] as? String { traceId = t }
                if detailsJSON == nil, let det = root["details"], !(det is NSNull),
                   JSONSerialization.isValidJSONObject(det),
                   let detData = try? JSONSerialization.data(withJSONObject: det),
                   let detStr = String(data: detData, encoding: .utf8) {
                    detailsJSON = detStr
                }
            } else {
                let trimmed = rawBody.trimmingCharacters(in: .whitespacesAndNewlines)
                if trimmed.count <= 240 && !trimmed.hasPrefix("<") {
                    message = trimmed
                }
            }
        }

        if code.isEmpty {
            code = "HTTP_\(statusCode)"
        }

        return ApiErrorInfo(
            statusCode: statusCode,
            code: code,
            message: message,
            traceId: traceId,
            method: method,
            pathTemplate: pathTemplate,
            violations: violations,
            retryAfter: retryAfter,
            detailsJSON: detailsJSON
        )
    }
}

/// 当新入职员工使用一次性初始密码首次登录时抛出，服务端仅放行改密与登出接口。
public struct MustChangePasswordError: Error, LocalizedError, Equatable, Sendable {
    public let username: String
    public let displayName: String

    public init(username: String, displayName: String) {
        self.username = username
        self.displayName = displayName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? username : displayName
    }

    public var errorDescription: String? {
        "首次登录必须先修改初始密码。"
    }
}
