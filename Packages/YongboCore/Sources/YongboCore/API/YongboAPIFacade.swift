import Foundation

/// 永箔工作台 macOS 客户端统一 API 门面，聚合底层传输层与各业务领域客户端。
public final class YongboAPIFacade: Sendable {
    public let transport: YongboHTTPTransport
    public let session: SessionClient
    public let appGrants: AppGrantsClient
    public let notifications: NotificationAndSearchClient
    public let realtime: RealtimeClient
    public let dashboard: DashboardClient
    public let scm: ScmClient
    public let finance: FinanceClient
    public let people: PeopleClient
    public let mediaDelivery: MediaDeliveryClient
    public let tasks: TaskClient
    public let tasksAndAssets: TaskAndAssetClient
    public let settlement: SettlementClient
    public let im: ImClient

    public init(
        baseURL: String = "https://oa.yongbo.cloud",
        authMode: ApiAuthMode = .unifiedOaCookie,
        executorFactory: YongboHTTPTransport.ExecutorFactory? = nil,
        traceLogger: YongboHTTPTransport.TraceLogger? = nil,
        unauthorizedHandler: YongboHTTPTransport.UnauthorizedHandler? = nil,
        realtimeConnector: (any RealtimeSocketConnector)? = nil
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
        self.notifications = NotificationAndSearchClient(transport: transport)
        self.realtime = RealtimeClient(transport: transport, connector: realtimeConnector)
        self.dashboard = DashboardClient(transport: transport)
        self.scm = ScmClient(transport: transport)
        self.finance = FinanceClient(transport: transport)
        self.people = PeopleClient(transport: transport)
        self.mediaDelivery = MediaDeliveryClient(transport: transport)
        self.tasks = TaskClient(transport: transport)
        self.tasksAndAssets = TaskAndAssetClient(transport: transport)
        self.settlement = SettlementClient(transport: transport)
        self.im = ImClient(transport: transport)
    }

    public func reconfigure(baseURL: String, authMode: ApiAuthMode) async {
        await realtime.stop()
        await transport.reconfigure(baseURL: baseURL, authMode: authMode)
    }
}
