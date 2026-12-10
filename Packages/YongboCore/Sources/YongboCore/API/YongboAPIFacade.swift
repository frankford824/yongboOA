import Foundation

/// 永箔工作台 macOS 客户端统一 API 门面，聚合底层传输层与各业务领域客户端。
public final class YongboAPIFacade: Sendable {
    public let transport: YongboHTTPTransport
    public let session: SessionClient
    public let appGrants: AppGrantsClient

    public init(
        baseURL: String = "https://oa.yongbo.cloud",
        authMode: ApiAuthMode = .unifiedOaCookie,
        executorFactory: YongboHTTPTransport.ExecutorFactory? = nil,
        traceLogger: YongboHTTPTransport.TraceLogger? = nil,
        unauthorizedHandler: YongboHTTPTransport.UnauthorizedHandler? = nil
    ) {
        let transport = YongboHTTPTransport(
            baseURL: baseURL,
            authMode: authMode,
            executorFactory: executorFactory,
            traceLogger: traceLogger,
            unauthorizedHandler: unauthorizedHandler
        )
        self.transport = transport
        self.session = SessionClient(transport: transport)
        self.appGrants = AppGrantsClient(transport: transport)
    }

    public func reconfigure(baseURL: String, authMode: ApiAuthMode) async {
        await transport.reconfigure(baseURL: baseURL, authMode: authMode)
    }
}
