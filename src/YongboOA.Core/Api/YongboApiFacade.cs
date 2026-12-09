namespace YongboOA.Core.Api;

/// <summary>永箔 Windows 客户端统一 API 门面，聚合各业务领域客户端与独立传输实例。</summary>
public sealed class YongboApiFacade : IDisposable
{
    public YongboHttpTransport Transport { get; }
    public TransferClient Transfer { get; }
    public SessionClient Session { get; }
    public TaskClient Tasks { get; }
    public ResourceClient Resources { get; }
    public WorkbenchDriveClient Workbench { get; }
    public FinanceClient Finance { get; }
    public PeopleClient People { get; }
    public OnboardingClient Onboarding { get; }
    public CostAndSettlementClient CostAndSettlement { get; }
    public DashboardClient Dashboard { get; }
    public ScmClient Scm { get; }
    public NotificationAndSearchClient Notifications { get; }
    public RealtimeClient Realtime { get; }

    public YongboApiFacade(
        string baseUrl = "https://oa.yongbo.cloud",
        ApiAuthMode authMode = ApiAuthMode.UnifiedOaCookie,
        Func<HttpMessageHandler>? customBusinessHandlerFactory = null,
        HttpMessageHandler? customExternalTransferHandler = null,
        Action<string>? traceLogger = null)
    {
        Transport = new YongboHttpTransport(baseUrl, authMode, customBusinessHandlerFactory, traceLogger);
        Transfer = new TransferClient(Transport, customExternalTransferHandler);
        Session = new SessionClient(Transport);
        Tasks = new TaskClient(Transport);
        Resources = new ResourceClient(Transport);
        Workbench = new WorkbenchDriveClient(Transport, Transfer);
        Finance = new FinanceClient(Transport);
        People = new PeopleClient(Transport);
        Onboarding = new OnboardingClient(Transport);
        CostAndSettlement = new CostAndSettlementClient(Transport);
        Dashboard = new DashboardClient(Transport);
        Scm = new ScmClient(Transport);
        Notifications = new NotificationAndSearchClient(Transport);
        Realtime = new RealtimeClient(Transport);
    }

    public void Reconfigure(string baseUrl, ApiAuthMode authMode)
    {
        Realtime.Stop();
        Transport.Reconfigure(baseUrl, authMode);
    }

    public void Dispose()
    {
        Realtime.Dispose();
        Transfer.Dispose();
        Transport.Dispose();
    }
}
