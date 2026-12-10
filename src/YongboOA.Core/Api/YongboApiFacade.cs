namespace YongboOA.Core.Api;

/// <summary>永箔 Windows 客户端统一 API 门面，聚合各业务领域客户端与独立传输实例。</summary>
public sealed class YongboApiFacade : IDisposable
{
    public YongboHttpTransport Transport { get; }
    public TransferClient Transfer { get; }
    public MediaDeliveryClient MediaDelivery { get; }
    public SessionClient Session { get; }
    public TaskClient Tasks { get; }
    public ResourceClient Resources { get; }
    public AssetResourceClient AssetResources { get; }
    public WorkbenchDriveClient Workbench { get; }
    public WorkbenchSettlementClient WorkbenchSettlement { get; }
    public WorkbenchPricingClient WorkbenchPricing { get; }
    public WorkbenchAdminClient WorkbenchAdmin { get; }
    public FinanceClient Finance { get; }
    public PeopleClient People { get; }
    public OnboardingClient Onboarding { get; }
    public CostAndSettlementClient CostAndSettlement { get; }
    public DashboardClient Dashboard { get; }
    public ScmClient Scm { get; }
    public NotificationAndSearchClient Notifications { get; }
    public RealtimeClient Realtime { get; }
    public AppGrantsClient AppGrants { get; }

    public YongboApiFacade(
        string baseUrl = "https://oa.yongbo.cloud",
        ApiAuthMode authMode = ApiAuthMode.UnifiedOaCookie,
        Func<HttpMessageHandler>? customBusinessHandlerFactory = null,
        HttpMessageHandler? customExternalTransferHandler = null,
        Action<string>? traceLogger = null)
    {
        Transport = new YongboHttpTransport(baseUrl, authMode, customBusinessHandlerFactory, traceLogger);
        Transfer = new TransferClient(Transport, customExternalTransferHandler);
        MediaDelivery = new MediaDeliveryClient(Transport, customExternalTransferHandler);
        Session = new SessionClient(Transport);
        Tasks = new TaskClient(Transport);
        Resources = new ResourceClient(Transport);
        AssetResources = new AssetResourceClient(Transport, MediaDelivery);
        Workbench = new WorkbenchDriveClient(Transport, Transfer);
        WorkbenchSettlement = new WorkbenchSettlementClient(Transport);
        WorkbenchPricing = new WorkbenchPricingClient(Transport);
        WorkbenchAdmin = new WorkbenchAdminClient(Transport);
        Finance = new FinanceClient(Transport);
        People = new PeopleClient(Transport);
        Onboarding = new OnboardingClient(Transport);
        CostAndSettlement = new CostAndSettlementClient(Transport);
        Dashboard = new DashboardClient(Transport);
        Scm = new ScmClient(Transport);
        Notifications = new NotificationAndSearchClient(Transport);
        Realtime = new RealtimeClient(Transport);
        AppGrants = new AppGrantsClient(Transport);
    }

    public void Reconfigure(string baseUrl, ApiAuthMode authMode)
    {
        Realtime.Stop();
        MediaDelivery.ResetSession();
        Transfer.ClearPreviewCache();
        Transport.Reconfigure(baseUrl, authMode);
    }

    public void Dispose()
    {
        Realtime.Dispose();
        MediaDelivery.Dispose();
        Transfer.Dispose();
        Transport.Dispose();
    }
}
