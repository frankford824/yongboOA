import Foundation

/// 可测试的网络执行器抽象，允许单元测试零网络注入，生产环境使用原生 URLSession。
public protocol HTTPExecutor: Sendable {
    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse)
}

/// 禁用自动 3xx 重定向的原生 URLSession 执行器（防止会话失效跳转 HTML 被误判为 200）。
public final class URLSessionHTTPExecutor: NSObject, HTTPExecutor, URLSessionTaskDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var _session: URLSession

    public init(configuration: URLSessionConfiguration) {
        self._session = URLSession(configuration: configuration)
        super.init()
        let configured = URLSession(configuration: configuration, delegate: self, delegateQueue: nil)
        lock.withLock {
            let old = self._session
            self._session = configured
            old.invalidateAndCancel()
        }
    }

    public func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let session = lock.withLock { _session }
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else {
            throw URLError(.badServerResponse)
        }
        return (data, http)
    }

    public func invalidate() {
        lock.withLock {
            _session.invalidateAndCancel()
        }
    }

    public func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping (URLRequest?) -> Void
    ) {
        // 严格禁止自动重定向（对齐 AllowAutoRedirect = false）
        completionHandler(nil)
    }
}

public struct HTTPBinaryResponse: Sendable {
    public let data: Data
    public let contentType: String
    public let fileName: String?

    public init(data: Data, contentType: String, fileName: String?) {
        self.data = data
        self.contentType = contentType
        self.fileName = fileName
    }
}

/// 业务 API 统一 HTTP 传输层（Swift 6 actor）：
/// - 统一 OA 模式：同源专属 HTTPCookieStorage + Origin + X-OA-Error-Format: v2
/// - 主站 Bearer 模式：Authorization: Bearer <token>（不发送 OA Cookie）
/// - 严格校验 application/json / *+json 媒体类型，防止静态站点 HTML 200 误解析
/// - 会话切换或登出时立即取消所有在途请求，绝不记录密码或敏感凭证
public actor YongboHTTPTransport {
    public typealias TraceLogger = @Sendable (String) -> Void
    public typealias UnauthorizedHandler = @Sendable (YongboAPIError) -> Void
    public typealias ExecutorFactory = @Sendable (URL, ApiAuthMode, HTTPCookieStorage) -> any HTTPExecutor

    public private(set) var baseURL: URL
    public private(set) var authMode: ApiAuthMode
    public private(set) var cookieStorage: HTTPCookieStorage
    public private(set) var bearerToken: String?
    private var oaSessionEstablished: Bool = false

    private let executorFactory: ExecutorFactory?
    private let traceLogger: TraceLogger?
    private var unauthorizedHandler: UnauthorizedHandler?
    private var executor: any HTTPExecutor
    private var activeTasks: [UUID: Task<(Data, HTTPURLResponse), Error>] = [:]
    private var sessionGeneration: UInt64 = 0

    public var isAuthenticated: Bool {
        switch authMode {
        case .unifiedOaCookie:
            return !(cookieStorage.cookies(for: baseURL) ?? []).isEmpty || oaSessionEstablished
        case .mainBearer:
            return !(bearerToken ?? "").trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        case .demoOffline:
            return false
        }
    }

    public var originHeaderValue: String {
        Self.originString(from: baseURL)
    }

    public init(
        baseURL: String = "https://oa.yongbo.cloud",
        authMode: ApiAuthMode = .unifiedOaCookie,
        executorFactory: ExecutorFactory? = nil,
        traceLogger: TraceLogger? = nil,
        unauthorizedHandler: UnauthorizedHandler? = nil
    ) {
        let normalized = Self.normalizeBaseURL(baseURL)
        let cookies = Self.makeIsolatedCookieStorage()
        self.baseURL = normalized
        self.authMode = authMode
        self.cookieStorage = cookies
        self.executorFactory = executorFactory
        self.traceLogger = traceLogger
        self.unauthorizedHandler = unauthorizedHandler
        self.executor = Self.makeExecutor(
            baseURL: normalized,
            authMode: authMode,
            cookieStorage: cookies,
            customFactory: executorFactory
        )
    }

    public func setUnauthorizedHandler(_ handler: UnauthorizedHandler?) {
        self.unauthorizedHandler = handler
    }

    public static func normalizeBaseURL(_ raw: String) -> URL {
        var trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            trimmed = "https://oa.yongbo.cloud"
        }
        let lower = trimmed.lowercased()
        if !lower.hasPrefix("http://") && !lower.hasPrefix("https://") {
            trimmed = "https://" + trimmed
        }
        guard let parsed = URL(string: trimmed),
              let scheme = parsed.scheme,
              let host = parsed.host else {
            return URL(string: "https://oa.yongbo.cloud")!
        }
        var comps = URLComponents()
        comps.scheme = scheme
        comps.host = host
        comps.port = parsed.port
        return comps.url ?? URL(string: "https://oa.yongbo.cloud")!
    }

    public static func originString(from url: URL) -> String {
        let scheme = url.scheme ?? "https"
        let host = url.host ?? "oa.yongbo.cloud"
        if let port = url.port {
            let isDefault = (scheme == "https" && port == 443) || (scheme == "http" && port == 80)
            return isDefault ? "\(scheme)://\(host)" : "\(scheme)://\(host):\(port)"
        }
        return "\(scheme)://\(host)"
    }

    public static func buildQuery(_ path: String, parameters: [(String, String?)]) -> String {
        var queryItems: [URLQueryItem] = []
        for (key, value) in parameters {
            guard let v = value?.trimmingCharacters(in: .whitespacesAndNewlines), !v.isEmpty else { continue }
            queryItems.append(URLQueryItem(name: key, value: v))
        }
        if queryItems.isEmpty { return path }
        var comps = URLComponents()
        comps.path = path
        comps.queryItems = queryItems
        return comps.string ?? path
    }

    public func reconfigure(baseURL rawURL: String, authMode: ApiAuthMode) {
        cancelAllInFlight()
        self.bearerToken = nil
        self.oaSessionEstablished = false
        let normalized = Self.normalizeBaseURL(rawURL)
        let cookies = Self.makeIsolatedCookieStorage()
        self.baseURL = normalized
        self.authMode = authMode
        self.cookieStorage = cookies
        replaceExecutor(Self.makeExecutor(
            baseURL: normalized,
            authMode: authMode,
            cookieStorage: cookies,
            customFactory: executorFactory
        ))
    }

    public func setBearerToken(_ token: String?) {
        let trimmed = token?.trimmingCharacters(in: .whitespacesAndNewlines)
        self.bearerToken = (trimmed?.isEmpty == false) ? trimmed : nil
    }

    public func markOaSessionEstablished(_ established: Bool) {
        self.oaSessionEstablished = established
    }

    public func clearSession() {
        cancelAllInFlight()
        self.bearerToken = nil
        self.oaSessionEstablished = false
        let cookies = Self.makeIsolatedCookieStorage()
        self.cookieStorage = cookies
        replaceExecutor(Self.makeExecutor(
            baseURL: baseURL,
            authMode: authMode,
            cookieStorage: cookies,
            customFactory: executorFactory
        ))
    }

    // MARK: - Typed Request Helpers

    public func sendJSON<T: Decodable & Sendable>(
        method: String,
        pathAndQuery: String,
        pathTemplate: String,
        body: (any Encodable & Sendable)? = nil,
        extraHeaders: [String: String] = [:],
        timeout: TimeInterval = 15
    ) async throws -> T {
        let encodedBody = try body.map { try YongboJSON.encoder.encode(AnyEncodable($0)) }
        let (data, http) = try await sendRaw(
            method: method,
            pathAndQuery: pathAndQuery,
            pathTemplate: pathTemplate,
            bodyData: encodedBody,
            contentType: encodedBody == nil ? nil : "application/json",
            extraHeaders: extraHeaders,
            timeout: timeout
        )
        return try decodeJSONResponse(
            T.self,
            data: data,
            response: http,
            method: method,
            pathTemplate: pathTemplate
        )
    }

    public func sendRawJSON(
        method: String,
        pathAndQuery: String,
        pathTemplate: String,
        body: (any Encodable & Sendable)? = nil,
        extraHeaders: [String: String] = [:],
        timeout: TimeInterval = 15
    ) async throws -> Data {
        let encodedBody = try body.map { try YongboJSON.encoder.encode(AnyEncodable($0)) }
        let (data, http) = try await sendRaw(
            method: method,
            pathAndQuery: pathAndQuery,
            pathTemplate: pathTemplate,
            bodyData: encodedBody,
            contentType: encodedBody == nil ? nil : "application/json",
            extraHeaders: extraHeaders,
            timeout: timeout
        )
        try validateJSONMediaType(response: http, data: data, method: method, pathTemplate: pathTemplate)
        return data
    }

    public func sendNoContent(
        method: String,
        pathAndQuery: String,
        pathTemplate: String,
        body: (any Encodable & Sendable)? = nil,
        extraHeaders: [String: String] = [:],
        timeout: TimeInterval = 15
    ) async throws {
        let encodedBody = try body.map { try YongboJSON.encoder.encode(AnyEncodable($0)) }
        _ = try await sendRaw(
            method: method,
            pathAndQuery: pathAndQuery,
            pathTemplate: pathTemplate,
            bodyData: encodedBody,
            contentType: encodedBody == nil ? nil : "application/json",
            extraHeaders: extraHeaders,
            timeout: timeout
        )
    }

    public func sendBytes(
        method: String,
        pathAndQuery: String,
        pathTemplate: String,
        bodyData: Data? = nil,
        contentType: String? = nil,
        extraHeaders: [String: String] = [:],
        timeout: TimeInterval = 60
    ) async throws -> HTTPBinaryResponse {
        let (data, http) = try await sendRaw(
            method: method,
            pathAndQuery: pathAndQuery,
            pathTemplate: pathTemplate,
            bodyData: bodyData,
            contentType: contentType,
            extraHeaders: extraHeaders,
            timeout: timeout
        )
        let mediaType = Self.extractMediaType(from: http) ?? "application/octet-stream"
        let fileName = Self.extractContentDispositionFileName(from: http)
        return HTTPBinaryResponse(data: data, contentType: mediaType, fileName: fileName)
    }

    public func sendRaw(
        method: String,
        pathAndQuery: String,
        pathTemplate: String,
        bodyData: Data? = nil,
        contentType: String? = nil,
        extraHeaders: [String: String] = [:],
        timeout: TimeInterval = 15
    ) async throws -> (Data, HTTPURLResponse) {
        let url = try resolveURL(pathAndQuery: pathAndQuery)
        var req = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
        req.httpMethod = method
        req.setValue("application/json", forHTTPHeaderField: "Accept")
        req.setValue("v2", forHTTPHeaderField: "X-OA-Error-Format")

        switch authMode {
        case .unifiedOaCookie:
            req.httpShouldHandleCookies = true
            req.mainDocumentURL = baseURL
            req.setValue(originHeaderValue, forHTTPHeaderField: "Origin")
            if let stored = cookieStorage.cookies(for: url), !stored.isEmpty {
                let cookieHeaders = HTTPCookie.requestHeaderFields(with: stored)
                for (k, v) in cookieHeaders {
                    req.setValue(v, forHTTPHeaderField: k)
                }
            }
        case .mainBearer:
            req.httpShouldHandleCookies = false
            if let bearerToken, !bearerToken.isEmpty {
                req.setValue("Bearer \(bearerToken)", forHTTPHeaderField: "Authorization")
            }
        case .demoOffline:
            req.httpShouldHandleCookies = false
        }

        if let contentType {
            req.setValue(contentType, forHTTPHeaderField: "Content-Type")
        }
        for (k, v) in extraHeaders {
            req.setValue(v, forHTTPHeaderField: k)
        }
        req.httpBody = bodyData

        let requestId = UUID()
        let generation = sessionGeneration
        let currentExecutor = executor
        let requestSnapshot = req

        let task = Task<(Data, HTTPURLResponse), Error> {
            try await currentExecutor.data(for: requestSnapshot)
        }
        activeTasks[requestId] = task

        let (data, http): (Data, HTTPURLResponse)
        do {
            (data, http) = try await withTaskCancellationHandler {
                try await task.value
            } onCancel: {
                task.cancel()
            }
        } catch {
            activeTasks.removeValue(forKey: requestId)
            throw error
        }
        activeTasks.removeValue(forKey: requestId)

        let traceId = http.value(forHTTPHeaderField: "X-Trace-ID") ?? ""
        traceLogger?("\(method) \(pathTemplate) -> \(http.statusCode)" + (traceId.isEmpty ? "" : " [trace=\(traceId)]"))

        // 统一 OA 模式显式同步 Set-Cookie 到独立内存容器，确保登录后的 /v1/auth/me 与 /oa-api/me 100% 携带会话 Cookie
        if authMode == .unifiedOaCookie, generation == sessionGeneration {
            var stringHeaders: [String: String] = [:]
            for (k, v) in http.allHeaderFields {
                if let ks = k as? String, let vs = v as? String {
                    stringHeaders[ks] = vs
                }
            }
            let receivedCookies = HTTPCookie.cookies(withResponseHeaderFields: stringHeaders, for: url)
            if !receivedCookies.isEmpty {
                cookieStorage.setCookies(receivedCookies, for: url, mainDocumentURL: baseURL)
            }
        }

        guard (200...299).contains(http.statusCode) else {
            let rawBody = String(data: data, encoding: .utf8)
            let retryAfter = http.value(forHTTPHeaderField: "Retry-After").flatMap(TimeInterval.init)
            let info = YongboAPIError.parseError(
                statusCode: http.statusCode,
                method: method,
                pathTemplate: pathTemplate,
                rawBody: rawBody,
                headerTraceId: traceId,
                retryAfter: retryAfter
            )
            let apiError = YongboAPIError(info: info)
            if apiError.isUnauthorized && generation == sessionGeneration && pathTemplate != "/v1/auth/login" {
                unauthorizedHandler?(apiError)
            }
            throw apiError
        }

        return (data, http)
    }

    // MARK: - Internals

    private func cancelAllInFlight() {
        sessionGeneration &+= 1
        let tasks = activeTasks.values
        activeTasks.removeAll()
        for task in tasks {
            task.cancel()
        }
    }

    private func replaceExecutor(_ newExecutor: any HTTPExecutor) {
        if let oldSession = executor as? URLSessionHTTPExecutor {
            oldSession.invalidate()
        }
        executor = newExecutor
    }

    private func resolveURL(pathAndQuery: String) throws -> URL {
        if pathAndQuery.hasPrefix("http://") || pathAndQuery.hasPrefix("https://"),
           let absolute = URL(string: pathAndQuery) {
            return absolute
        }
        let normalized = pathAndQuery.hasPrefix("/") ? pathAndQuery : "/\(pathAndQuery)"
        guard let url = URL(string: normalized, relativeTo: baseURL)?.absoluteURL else {
            throw URLError(.badURL)
        }
        return url
    }

    private func validateJSONMediaType(
        response: HTTPURLResponse,
        data: Data,
        method: String,
        pathTemplate: String
    ) throws {
        let mediaType = Self.extractMediaType(from: response) ?? ""
        let lower = mediaType.lowercased()
        let isJSON = lower == "application/json" || lower.hasSuffix("+json")
        let traceId = response.value(forHTTPHeaderField: "X-Trace-ID") ?? ""
        if !isJSON {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: response.statusCode,
                code: "UNEXPECTED_MEDIA_TYPE",
                message: "服务端返回了非 JSON 内容类型（\(mediaType.isEmpty ? "未知" : mediaType)），请确认接口地址与会话配置是否正确。",
                traceId: traceId,
                method: method,
                pathTemplate: pathTemplate
            ))
        }
        if data.isEmpty || (String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ?? true) {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: response.statusCode,
                code: "EMPTY_RESPONSE",
                message: "服务端返回了空响应正文。",
                traceId: traceId,
                method: method,
                pathTemplate: pathTemplate
            ))
        }
    }

    private func decodeJSONResponse<T: Decodable>(
        _ type: T.Type,
        data: Data,
        response: HTTPURLResponse,
        method: String,
        pathTemplate: String
    ) throws -> T {
        try validateJSONMediaType(response: response, data: data, method: method, pathTemplate: pathTemplate)
        do {
            return try YongboJSON.decoder.decode(type, from: data)
        } catch {
            let traceId = response.value(forHTTPHeaderField: "X-Trace-ID") ?? ""
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: response.statusCode,
                code: "DESERIALIZE_FAILED",
                message: "响应数据结构解析失败。",
                traceId: traceId,
                method: method,
                pathTemplate: pathTemplate
            ))
        }
    }

    private static func extractMediaType(from response: HTTPURLResponse) -> String? {
        guard let raw = response.value(forHTTPHeaderField: "Content-Type") else { return nil }
        return raw.split(separator: ";").first?.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static func extractContentDispositionFileName(from response: HTTPURLResponse) -> String? {
        guard let raw = response.value(forHTTPHeaderField: "Content-Disposition") else { return nil }
        for part in raw.split(separator: ";") {
            let trimmed = part.trimmingCharacters(in: .whitespacesAndNewlines)
            if trimmed.lowercased().hasPrefix("filename*=") {
                let value = String(trimmed.dropFirst("filename*=".count))
                if let range = value.range(of: "''") {
                    let encoded = String(value[range.upperBound...])
                    return encoded.removingPercentEncoding ?? encoded
                }
                return value.trimmingCharacters(in: CharacterSet(charactersIn: "\""))
            }
            if trimmed.lowercased().hasPrefix("filename=") {
                return String(trimmed.dropFirst("filename=".count))
                    .trimmingCharacters(in: CharacterSet(charactersIn: "\""))
            }
        }
        return nil
    }

    /// 创建真正可用的隔离内存 HTTPCookieStorage（macOS 下直接调用 `HTTPCookieStorage()` 会返回空壳导致 Set-Cookie 全部丢失）。
    private static func makeIsolatedCookieStorage() -> HTTPCookieStorage {
        let ephemeral = URLSessionConfiguration.ephemeral
        if let storage = ephemeral.httpCookieStorage {
            storage.cookieAcceptPolicy = .always
            return storage
        }
        let shared = HTTPCookieStorage.shared
        shared.cookieAcceptPolicy = .always
        return shared
    }

    private static func makeExecutor(
        baseURL: URL,
        authMode: ApiAuthMode,
        cookieStorage: HTTPCookieStorage,
        customFactory: ExecutorFactory?
    ) -> any HTTPExecutor {
        if let customFactory {
            return customFactory(baseURL, authMode, cookieStorage)
        }
        let config = URLSessionConfiguration.ephemeral
        config.httpCookieStorage = authMode == .unifiedOaCookie ? cookieStorage : nil
        config.httpShouldSetCookies = authMode == .unifiedOaCookie
        config.httpCookieAcceptPolicy = authMode == .unifiedOaCookie ? .always : .never
        config.httpMaximumConnectionsPerHost = 16
        config.timeoutIntervalForRequest = 15
        config.timeoutIntervalForResource = 300
        return URLSessionHTTPExecutor(configuration: config)
    }
}

private struct AnyEncodable: Encodable {
    private let _encode: (Encoder) throws -> Void

    init(_ wrapped: any Encodable) {
        self._encode = { encoder in
            try wrapped.encode(to: encoder)
        }
    }

    func encode(to encoder: Encoder) throws {
        try _encode(encoder)
    }
}
