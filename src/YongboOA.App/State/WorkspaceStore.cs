using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.State;

public enum ServerReachabilityState
{
    Checking,
    Reachable,
    Unreachable
}

/// <summary>永箔工作台全局状态容器（线程安全防崩溃 + 第二版店铺范围/查数/双栏审批/看板 + 纯真实在线数据）。</summary>
public sealed partial class WorkspaceStore : ObservableObject, IDisposable
{
    private static readonly TimeSpan ModuleCacheTtl = TimeSpan.FromSeconds(45);

    private CancellationTokenSource? _toastCts;
    private CancellationTokenSource? _tasksRefreshCts;
    private long _tasksRefreshSeq;
    private CancellationTokenSource? _taskDetailCts;
    private CancellationTokenSource? _probeCts;
    private DispatcherQueue? _dispatcher;
    private readonly SemaphoreSlim _liveUploadSlots = new(3, 3);
    private readonly ConcurrentDictionary<UploadItem, CancellationTokenSource> _activeUploadCts = new();
    private readonly ConcurrentDictionary<OaModule, DateTimeOffset> _moduleLastLoaded = new();
    private readonly ConcurrentDictionary<OaModule, int> _moduleLoadingFlags = new();
    private int _reconLoadSeq;

    public YongboApiFacade Api { get; }
    public AppSettings Settings { get; }

    public List<DesignTask> Tasks { get; private set; } = [];
    public Dictionary<string, List<ThreadMessage>> Threads { get; } = [];
    public Dictionary<string, List<TaskFileEntry>> TaskFilesByTaskId { get; } = [];
    public Dictionary<string, byte[]> TaskPreviewBytesByTaskId { get; } = [];
    private readonly Queue<string> _taskPreviewOrder = new();
    private long _taskPreviewTotalBytes;
    private const int MaxTaskPreviewCount = 16;
    private const long MaxTaskPreviewBytes = 32L * 1024 * 1024;

    private void CacheTaskPreviewBytes(string taskId, byte[] bytes)
    {
        if (TaskPreviewBytesByTaskId.TryGetValue(taskId, out var old))
            _taskPreviewTotalBytes -= old.Length;
        else
            _taskPreviewOrder.Enqueue(taskId);

        TaskPreviewBytesByTaskId[taskId] = bytes;
        _taskPreviewTotalBytes += bytes.Length;

        while ((TaskPreviewBytesByTaskId.Count > MaxTaskPreviewCount || _taskPreviewTotalBytes > MaxTaskPreviewBytes) && _taskPreviewOrder.Count > 1)
        {
            var oldest = _taskPreviewOrder.Dequeue();
            if (oldest == taskId) { _taskPreviewOrder.Enqueue(oldest); break; }
            if (TaskPreviewBytesByTaskId.Remove(oldest, out var evicted))
                _taskPreviewTotalBytes -= evicted.Length;
        }
    }
    public HashSet<string> LoadingPreviewTaskIds { get; } = [];
    public List<ApprovalBill> Bills { get; private set; } = [];
    public List<UploadItem> Uploads { get; private set; } = [];
    public List<NotificationItem> Notifications { get; private set; } = [];
    public string InboxFilter { get; private set; } = "all"; // all | unread | urgent_high | approve | tasks | asset
    public string InboxSortMode { get; private set; } = "time"; // time | unread | priority
    private HashSet<string> _knownUnreadNotificationIds = new(StringComparer.Ordinal);
    private bool _hasInitialNotificationSnapshot;
    public event Action<NotificationItem?>? NewNotificationArrived;

    private List<OaShopRecord> _shops = [];
    private List<OaOrderRecord> _orders = [];
    private List<OaLedgerShopRecord> _ledgerShops = [];
    private List<OaReconListingRecord> _reconListings = [];
    private readonly ConcurrentDictionary<string, (List<OaLedgerShopRecord> Rows, DateTimeOffset At)> _reconShopCache = new();
    private readonly ConcurrentDictionary<string, (List<OaReconListingRecord> Rows, DateTimeOffset At)> _reconListingCache = new();
    public bool IsReconLoading { get; private set; }
    public string ReconDimension { get; private set; } = "shop"; // "shop" | "listing"
    public string ReconListingQuery { get; set; } = "";
    public string ReconListingSort { get; private set; } = "sales"; // "sales" | "gross" | "margin" | "missing"
    public string? SelectedReconListingKey { get; private set; }
    public IReadOnlyList<OaReconListingRecord> ReconListings => _reconListings;
    private List<OaProductRecord> _products = [];
    private List<OaRankingRecord> _rankings = [];
    private List<OaDataAlertRecord> _alerts = [];
    private List<PersonRecord> _livePeople = [];
    private List<SettlementRow> _liveSettlements = [];
    private List<SettlementBatchRecord> _liveSettlementBatches = [];
    private List<SettlementMonthRecord> _liveSettlementMonths = [];
    private List<SkuCostReviewRecord> _liveSkuCostReviews = [];
    private List<SalesPoint> _liveSalesTrend = [];
    private List<WorkbenchDriveFileDto> _liveDriveFiles = [];
    private List<WorkbenchUploadDirectoryDto> _uploadDirectories = [];
    private readonly Dictionary<OaModule, ModuleStatusBanner> _moduleBanners = [];

    public IReadOnlyList<OaShopRecord> Shops => _shops;
    public IReadOnlyList<OaOrderRecord> Orders => _orders;
    public IReadOnlyList<OaLedgerShopRecord> LedgerShops => _ledgerShops;
    public IReadOnlyList<OaProductRecord> Products => _products;
    public IReadOnlyList<OaRankingRecord> Rankings => _rankings;
    public IReadOnlyList<OaDataAlertRecord> Alerts => _alerts;
    public IReadOnlyList<PersonRecord> People => _livePeople;
    public IReadOnlyList<SettlementRow> Settlements => _liveSettlements;
    public IReadOnlyList<SettlementBatchRecord> SettlementBatches => _liveSettlementBatches;
    public IReadOnlyList<SettlementMonthRecord> SettlementMonths => _liveSettlementMonths;
    public IReadOnlyList<SkuCostReviewRecord> SkuCostReviews => _liveSkuCostReviews;
    public IReadOnlyList<SalesPoint> SalesTrend => _liveSalesTrend;
    public IReadOnlyList<WorkbenchDriveFileDto> LiveDriveFiles => _liveDriveFiles;
    public IReadOnlyList<WorkbenchUploadDirectoryDto> UploadDirectories => _uploadDirectories;

    // 店铺范围 & 时间区间 & 审批筛选
    public string? SelectedShopId { get; private set; }
    public string DashboardRange { get; private set; } = "week"; // "today" | "week" | "month"
    public string FinanceQueue { get; private set; } = "todo";
    public string FinanceSearchQuery { get; private set; } = "";
    public string FinanceTemplateLevel { get; private set; } = "none"; // "none" | "edit" | "publish"
    public List<OaFinanceTemplateDto> FinanceTemplates { get; private set; } = [];
    public List<OaFinanceTemplateDto> FinancePublishedTemplates { get; private set; } = [];
    public OaFinanceDocumentCountsDto? FinanceDocCounts { get; private set; }
    public long CurrentUserId => LiveSession?.OaActor?.Id > 0 ? LiveSession.OaActor.Id : (LiveSession?.User?.Id ?? 0);

    public DataVisibilityDto EffectiveDataVisibility => ResolveEffectiveGrants().Visibility;

    public bool CanViewCostData => EffectiveDataVisibility.CanViewCost;

    public bool ShowShopScopeSelector =>
        !string.Equals(EffectiveDataVisibility.ShopScopeMode, "none", StringComparison.OrdinalIgnoreCase)
        && (HasAppAccess(AppGrantCodes.CommerceOrders) || HasAppAccess(AppGrantCodes.ScmInventory) || HasAppAccess(AppGrantCodes.OrgManagement));

    public bool CanManageAppGrants =>
        IsSuperAdminUser
        || string.Equals(GetAppAccessLevel(AppGrantCodes.OrgManagement), AppGrantLevels.Super, StringComparison.OrdinalIgnoreCase)
        || HasRawAction("access.manage");

    public string GetAppAccessLevel(string appCode)
    {
        var apps = ResolveEffectiveGrants().Apps;
        if (!string.IsNullOrWhiteSpace(appCode) && apps.TryGetValue(appCode.Trim(), out var level) && !string.IsNullOrWhiteSpace(level))
            return level;
        return AppGrantLevels.None;
    }

    public bool HasAppAccess(string appCode) => AppGrantCodes.IsGranted(GetAppAccessLevel(appCode));

    public bool CanAccessModule(OaModule module)
    {
        if (module is OaModule.Work or OaModule.Im or OaModule.Inbox)
            return true;
        if (!IsLiveConnected || Api.Transport.AuthMode == ApiAuthMode.DemoOffline)
            return true;
        var code = OaModuleCatalog.AppCodeForModule(module);
        return string.IsNullOrEmpty(code) || HasAppAccess(code);
    }
    public string? SelectedBillId { get; private set; }
    public string? SelectedOrderId { get; private set; }
    public string? SelectedReconShopId { get; private set; }
    public string ReconBusinessMonth { get; private set; } = ResolveDefaultReconMonth();

    private static string ResolveDefaultReconMonth()
    {
        var now = DateTimeOffset.Now;
        // 遵循业务口径：每月 1~12 号当月站外账单尚未导完，默认先看上月已出数账期；13 号起默认看当月
        var target = now.Day <= 12
            ? new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset).AddMonths(-1)
            : now;
        return target.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }
    public string RequestedPeopleTab { get; set; } = "roster";
    public string OrderSearchQuery { get; set; } = "";
    public string OrderFilterView { get; private set; } = "全部";
    public string GoodsFilter { get; private set; } = "全部";
    public string SettleSegment { get; private set; } = "结算批次";

    public string ScopeDisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(SelectedShopId))
            {
                var found = _shops.FirstOrDefault(s => s.ShopId == SelectedShopId);
                if (found != null) return found.ShopName;
            }
            return _shops.Count > 0 ? $"全部 {_shops.Count} 家店铺" : "全部店铺";
        }
    }

    public decimal DashTotalRevenue { get; private set; }
    public decimal DashTotalCost { get; private set; }
    public decimal DashTotalGross { get; private set; }
    public long DashTotalOrders { get; private set; }

    public (string Label, string Value, string Sub, bool GoldTop)[] SettlementMetrics { get; private set; } =
    [
        ("当月预估净额", "—", "等待同步", true),
        ("已确认汇总", "—", "—", false),
        ("待审 SKU 成本", "—", "—", false),
        ("结算批次", "—", "—", false)
    ];

    public (string Label, string Value, string Sub, bool GoldTop)[] DashboardMetrics { get; private set; } =
    [
        ("销售额", "—", "等待同步", true),
        ("有效订单", "—", "—", false),
        ("已核实成本", "—", "—", false),
        ("核实毛利", "—", "—", false)
    ];

    public SessionBootstrapSnapshot? LiveSession { get; private set; }
    public TaskOperationalOverviewDto? BoardOverview { get; private set; }

    public List<WorkspaceTab> Tabs { get; } =
    [
        new WorkspaceTab { Key = "work", Module = OaModule.Work, TaskIndex = 0, Section = "讨论", Filter = "全部", SelectedSpecIndex = 0 }
    ];

    private string _activeTabKey = "work";
    public string ActiveTabKey { get => _activeTabKey; set => SetProperty(ref _activeTabKey, value); }

    private bool _isSidebarHidden;
    public bool IsSidebarHidden { get => _isSidebarHidden; set => SetProperty(ref _isSidebarHidden, value); }

    private bool _isFocusMode;
    public bool IsFocusMode { get => _isFocusMode; set => SetProperty(ref _isFocusMode, value); }

    private bool _isPaletteOpen;
    public bool IsPaletteOpen { get => _isPaletteOpen; set => SetProperty(ref _isPaletteOpen, value); }

    private string _paletteQuery = "";
    public string PaletteQuery { get => _paletteQuery; set => SetProperty(ref _paletteQuery, value); }

    private int _paletteIndex;
    public int PaletteIndex { get => _paletteIndex; set => SetProperty(ref _paletteIndex, value); }

    private bool _isGuideOpen;
    public bool IsGuideOpen { get => _isGuideOpen; set => SetProperty(ref _isGuideOpen, value); }

    private bool _isShortcutsOpen;
    public bool IsShortcutsOpen { get => _isShortcutsOpen; set => SetProperty(ref _isShortcutsOpen, value); }

    private bool _isProfileOpen;
    public bool IsProfileOpen { get => _isProfileOpen; set => SetProperty(ref _isProfileOpen, value); }

    private bool _isLoginOpen;
    public bool IsLoginOpen { get => _isLoginOpen; set => SetProperty(ref _isLoginOpen, value); }

    private bool _isConcealed;
    public bool IsConcealed { get => _isConcealed; set => SetProperty(ref _isConcealed, value); }

    private bool _isLiveConnected;
    public bool IsLiveConnected { get => _isLiveConnected; set => SetProperty(ref _isLiveConnected, value); }

    private bool _isConnecting;
    public bool IsConnecting { get => _isConnecting; set => SetProperty(ref _isConnecting, value); }

    private bool _isRealtimeConnected;
    public bool IsRealtimeConnected { get => _isRealtimeConnected; set => SetProperty(ref _isRealtimeConnected, value); }

    private bool _isRefreshingLive;
    public bool IsRefreshingLive { get => _isRefreshingLive; set => SetProperty(ref _isRefreshingLive, value); }

    private string _loginErrorMessage = "";
    public string LoginErrorMessage { get => _loginErrorMessage; set => SetProperty(ref _loginErrorMessage, value); }

    private ServerReachabilityState _serverReachability = ServerReachabilityState.Checking;
    public ServerReachabilityState ServerReachability { get => _serverReachability; set => SetProperty(ref _serverReachability, value); }

    private string _serverReachabilityText = "正在检测云端服务状态...";
    public string ServerReachabilityText { get => _serverReachabilityText; set => SetProperty(ref _serverReachabilityText, value); }

    private long? _activeUploadDirectoryId;
    public long? ActiveUploadDirectoryId { get => _activeUploadDirectoryId; set => SetProperty(ref _activeUploadDirectoryId, value); }

    private LightboxState? _lightbox;
    public LightboxState? Lightbox { get => _lightbox; set => SetProperty(ref _lightbox, value); }

    private ToastNotice? _toast;
    public ToastNotice? Toast { get => _toast; set => SetProperty(ref _toast, value); }

    // 精准作用域事件（杜绝无关模块重建与卡顿）
    public event Action? TabsChanged;
    public event Action<OaModule>? ModuleDataChanged;
    public event Action? TaskSelectionChanged;
    public event Action<string>? TaskDetailUpdated;
    public event Action? BillSelectionChanged;
    public event Action? OrderSelectionChanged;
    public event Action? ReconSelectionChanged;
    public event Action? ChromeChanged;
    public event Action? UploadsTicked;
    public event Action<int>? BadgeCountChanged;
    public event Action<SettingsTab>? OpenSettingsRequested;
    public event Action? LocalFolderPickRequested;
    public event Action<string, string>? SystemNotificationRequested;

    public WorkspaceTab ActiveTab => Tabs.FirstOrDefault(t => t.Key == ActiveTabKey) ?? Tabs[0];

    public int UnreadNotificationCount => Notifications.Count(n => !n.IsRead);

    public int PendingOnboardingApprovalCount { get; private set; }
    public int PendingApprovalCount => (FinanceDocCounts != null ? FinanceDocCounts.Todo : Bills.Count(b => b.ItemKind == "finance" && b.State == "待审批")) + PendingOnboardingApprovalCount;

    // 首次登录强制改密上下文（当新入职账号 must_change_password=true 时触发）
    private (string BaseUrl, ApiAuthMode Mode, string Username, string OldPassword, bool? RememberAutoLogin)? _pendingPasswordRotation;
    public event Action<string, string>? MustChangePasswordRequested;

    public (int Running, int Failed, int Done) UploadSummary => (
        Uploads.Count(u => u.State == "上传中"),
        Uploads.Count(u => u.State == "失败"),
        Uploads.Count(u => u.State == "完成")
    );

    public WorkspaceStore(AppSettings settings, YongboApiFacade? api = null)
    {
        Settings = settings;
        var baseUrl = string.IsNullOrWhiteSpace(settings.ApiBaseUrl) ? "https://oa.yongbo.cloud" : settings.ApiBaseUrl;
        var mode = settings.ApiAuthMode == ApiAuthMode.MainBearer ? ApiAuthMode.MainBearer : ApiAuthMode.UnifiedOaCookie;

        Api = api ?? new YongboApiFacade(baseUrl, mode);

        Api.Transport.UnauthorizedObserved += OnTransportUnauthorized;
        Api.Realtime.ConnectionStateChanged += OnRealtimeConnectionChanged;
        Api.Realtime.EventReceived += OnRealtimeEventReceived;
        Api.Realtime.FallbackPollDue += OnRealtimeFallbackPollDue;
    }

    public ModuleStatusBanner? GetModuleBanner(OaModule module)
        => _moduleBanners.TryGetValue(module, out var b) ? b : null;

    public IReadOnlyList<TaskFileEntry> GetFilesForTask(DesignTask task)
        => TaskFilesByTaskId.TryGetValue(task.Id, out var liveFiles) ? liveFiles : [];

    public byte[]? GetTaskPreviewBytes(string taskId)
        => TaskPreviewBytesByTaskId.TryGetValue(taskId, out var bytes) ? bytes : null;

    public bool IsTaskPreviewLoading(string taskId) => LoadingPreviewTaskIds.Contains(taskId);

    public string ResolveShopName(string? shopId)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return "全部店铺";
        var found = _shops.FirstOrDefault(s => s.ShopId == shopId);
        return found != null ? found.ShopName : $"店铺 #{shopId}";
    }

    private bool _isAutoLoggingIn;
    public bool IsAutoLoggingIn { get => _isAutoLoggingIn; set => SetProperty(ref _isAutoLoggingIn, value); }

    public void AttachDispatcher(DispatcherQueue dq)
    {
        _dispatcher = dq;
        BadgeCountChanged?.Invoke(UnreadNotificationCount);
        _ = TryAutoLoginAsync();
    }

    public async Task TryAutoLoginAsync()
    {
        if (IsLiveConnected || IsConnecting || !Settings.AutoLoginEnabled) return;
        if (!AutoLoginVault.TryLoad(out var saved) || saved == null) return;

        RunOnUi(() => IsAutoLoggingIn = true);
        try
        {
            await LoginToServerAsync(saved.BaseUrl, saved.AuthMode, saved.Username, saved.Password, rememberAutoLogin: true).ConfigureAwait(false);
        }
        finally
        {
            RunOnUi(() => IsAutoLoggingIn = false);
        }
    }

    public void DisableAutoLogin()
    {
        Settings.AutoLoginEnabled = false;
        AutoLoginVault.Clear();
    }

    private void RunOnUi(Action action) => UiDispatch.Run(_dispatcher, "WorkspaceStore", action);

    // ==================== 服务端连通性探测（仅未登录页） ====================

    public async Task ProbeServerReachabilityAsync(string? overrideBaseUrl = null)
    {
        _probeCts?.Cancel();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        _probeCts = cts;

        var rawUrl = string.IsNullOrWhiteSpace(overrideBaseUrl)
            ? (string.IsNullOrWhiteSpace(Settings.ApiBaseUrl) ? "https://oa.yongbo.cloud" : Settings.ApiBaseUrl)
            : overrideBaseUrl.Trim();
        if (!Uri.TryCreate(rawUrl.TrimEnd('/'), UriKind.Absolute, out var uri))
        {
            RunOnUi(() =>
            {
                ServerReachability = ServerReachabilityState.Unreachable;
                ServerReachabilityText = "服务端地址格式无效";
            });
            return;
        }

        RunOnUi(() =>
        {
            ServerReachability = ServerReachabilityState.Checking;
            ServerReachabilityText = "正在检测云端服务状态...";
        });

        try
        {
            using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/v1/auth/me"));
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var resp = await probeClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (cts.IsCancellationRequested) return;

            RunOnUi(() =>
            {
                ServerReachability = ServerReachabilityState.Reachable;
                ServerReachabilityText = "云端服务正常，等待登录";
            });
        }
        catch
        {
            if (cts.IsCancellationRequested) return;
            RunOnUi(() =>
            {
                ServerReachability = ServerReachabilityState.Unreachable;
                ServerReachabilityText = "暂时无法连接云端服务，请检查网络";
            });
        }
    }

    // ==================== 个人中心与登录生命周期 ====================

    public void OpenProfile()
    {
        if (!IsLiveConnected) return;
        IsPaletteOpen = false;
        IsGuideOpen = false;
        IsShortcutsOpen = false;
        IsLoginOpen = false;
        IsProfileOpen = true;
    }

    public void CloseProfile() => IsProfileOpen = false;

    public void OpenLoginDialog(string? reason = null)
    {
        LoginErrorMessage = reason ?? "";
        IsPaletteOpen = false;
        IsGuideOpen = false;
        IsShortcutsOpen = false;
        IsProfileOpen = false;
        if (IsLiveConnected)
            IsLoginOpen = true;
    }

    public async Task<bool> LoginToServerAsync(
        string baseUrl,
        ApiAuthMode authMode,
        string username,
        string password,
        bool? rememberAutoLogin = null)
    {
        if (IsConnecting) return false;

        var normalizedUrl = string.IsNullOrWhiteSpace(baseUrl) ? "https://oa.yongbo.cloud" : baseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != "https" && !parsed.IsLoopback))
        {
            RunOnUi(() => LoginErrorMessage = "服务端地址无效，请使用有效的 HTTPS 地址。");
            return false;
        }

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            RunOnUi(() => LoginErrorMessage = "请输入永箔账号和密码。");
            return false;
        }

        var effectiveMode = authMode == ApiAuthMode.MainBearer ? ApiAuthMode.MainBearer : ApiAuthMode.UnifiedOaCookie;

        RunOnUi(() =>
        {
            IsConnecting = true;
            LoginErrorMessage = "";
        });

        try
        {
            Api.Reconfigure(normalizedUrl, effectiveMode);
            var snapshot = await Api.Session.LoginAsync(username.Trim(), password).ConfigureAwait(false);

            var displayName = !string.IsNullOrWhiteSpace(snapshot.User.EffectiveName)
                ? snapshot.User.EffectiveName
                : (!string.IsNullOrWhiteSpace(snapshot.OaActor?.Name) ? snapshot.OaActor.Name : username.Trim());

            var deptOrRole = ResolveCleanDeptOrRole(snapshot);

            // 关键修复：所有 Settings 属性写入与内存清空都在 UI 线程执行，并等待完成后再并发拉取首屏数据，
            // 杜绝后台线程在 IsLiveConnected=true 之前就跳过刷新、或拉取结果被晚到的 ClearInMemoryBusinessData() 清空！
            var uiReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUi(() =>
            {
                try
                {
                    Settings.ApiBaseUrl = normalizedUrl;
                    Settings.ApiAuthMode = effectiveMode;
                    Settings.LastLoginUsername = username.Trim();
                    if (rememberAutoLogin == true)
                    {
                        Settings.AutoLoginEnabled = true;
                        AutoLoginVault.Save(new SavedLoginCredentials(normalizedUrl, effectiveMode, username.Trim(), password));
                    }
                    else if (rememberAutoLogin == false)
                    {
                        Settings.AutoLoginEnabled = false;
                        AutoLoginVault.Clear();
                    }
                    Settings.CurrentUserName = displayName;
                    Settings.CurrentUserDept = deptOrRole;
                    Settings.CurrentShopName = deptOrRole;

                    LiveSession = snapshot;
                    ServerReachability = ServerReachabilityState.Reachable;
                    ServerReachabilityText = "云端服务正常";
                    IsConnecting = false;
                    IsLoginOpen = false;
                    IsProfileOpen = false;

                    ClearInMemoryBusinessData();
                    _moduleBanners[OaModule.Work] = new ModuleStatusBanner(ModuleAccessState.Loading, "正在同步今日工作台...");

                    Tabs.Clear();
                    Tabs.Add(new WorkspaceTab { Key = "work", Module = OaModule.Work, TaskIndex = 0, Section = "讨论", Filter = "全部", SelectedSpecIndex = 0 });
                    ActiveTabKey = "work";

                    IsLiveConnected = true;
                    if (Program.LaunchOptions.InitialModule is { } initialModule) OpenModule(initialModule);
                    TabsChanged?.Invoke();
                    ChromeChanged?.Invoke();
                    ShowToast($"欢迎回来，{displayName}", "checkmark");
                }
                finally
                {
                    uiReady.TrySetResult();
                }
            });
            await uiReady.Task.ConfigureAwait(false);

            Api.Realtime.Start();
            StartImBackground(snapshot);

            // 登录首屏并发拉取轻量核心数据：可访问店铺 + 待办审批 + 任务 + 通知 + 经营摘要
            var bootTasks = new List<Task>
            {
                RefreshLiveShopsAsync(),
                RefreshLiveTasksAsync(),
                RefreshLiveNotificationsAsync()
            };
            if (effectiveMode == ApiAuthMode.UnifiedOaCookie)
            {
                bootTasks.Add(RefreshLiveFinanceAsync());
                bootTasks.Add(RefreshLiveDashboardAsync());
                bootTasks.Add(RefreshLiveScmOverviewSummaryAsync());
            }
            await Task.WhenAll(bootTasks).ConfigureAwait(false);

            // 兜底清除工作台加载态：无论单个子接口成功或异常，避免顶部永远卡在“正在同步今日工作台...”
            RunOnUi(() =>
            {
                if (_moduleBanners.TryGetValue(OaModule.Work, out var wb) && wb.State == ModuleAccessState.Loading)
                {
                    _moduleBanners[OaModule.Work] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Work);
                }
            });

            return true;
        }
        catch (MustChangePasswordException mce)
        {
            _pendingPasswordRotation = (normalizedUrl, effectiveMode, username.Trim(), password, rememberAutoLogin);
            RunOnUi(() =>
            {
                IsConnecting = false;
                LoginErrorMessage = "";
                MustChangePasswordRequested?.Invoke(mce.Username, mce.DisplayName);
            });
            return false;
        }
        catch (YongboApiException ex)
        {
            RunOnUi(() =>
            {
                IsConnecting = false;
                LoginErrorMessage = ex.UserFriendlyMessage;
            });
            return false;
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoginToServer", ex);
            RunOnUi(() =>
            {
                IsConnecting = false;
                LoginErrorMessage = $"登录失败：{FormatUserFriendlyError(ex)}";
            });
            return false;
        }
    }

    /// <summary>完成首次登录强制改密（PUT /v1/auth/password），随后自动以新密码重新登录进入工作台。</summary>
    public async Task<(bool Ok, string? Error)> ChangeInitialPasswordAndReloginAsync(string newPassword)
    {
        if (_pendingPasswordRotation is not { } pending)
            return (false, "当前无待修改初始密码的登录会话，请重新登录。");
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            return (false, "新密码长度不能少于 8 位。");
        if (string.Equals(newPassword, pending.OldPassword, StringComparison.Ordinal))
            return (false, "新密码不能与初始密码相同。");

        try
        {
            await Api.Session.ChangePasswordAsync(pending.OldPassword, newPassword).ConfigureAwait(false);
            _pendingPasswordRotation = null;
            var ok = await LoginToServerAsync(pending.BaseUrl, pending.Mode, pending.Username, newPassword, pending.RememberAutoLogin).ConfigureAwait(false);
            return ok ? (true, null) : (false, string.IsNullOrWhiteSpace(LoginErrorMessage) ? "改密成功，但自动重新登录失败，请使用新密码手动登录。" : LoginErrorMessage);
        }
        catch (YongboApiException ex)
        {
            return (false, ex.UserFriendlyMessage);
        }
        catch (Exception ex)
        {
            return (false, FormatUserFriendlyError(ex));
        }
    }

    private static string ResolveCleanDeptOrRole(SessionBootstrapSnapshot snap)
    {
        var rawDept = snap.User.Department ?? snap.OaActor?.Department ?? "";
        if (!string.IsNullOrWhiteSpace(rawDept) && rawDept != "未分配" && rawDept != "-")
            return rawDept;

        if (snap.User.FrontendAccess?.IsSuperAdmin == true || snap.OaActor?.SuperAdmin == true)
            return "超级管理员";
        if (snap.User.FrontendAccess?.IsDepartmentAdmin == true)
            return "部门管理员";

        var role = snap.User.Roles.FirstOrDefault() ?? snap.OaActor?.Roles.FirstOrDefault() ?? "";
        return role.ToLowerInvariant() switch
        {
            "super_admin" or "admin" => "管理员",
            "designer" => "设计团队",
            "auditor" => "审稿团队",
            "operator" or "ops" => "运营团队",
            "finance" => "财务团队",
            _ => string.IsNullOrWhiteSpace(role) ? "永箔成员" : role
        };
    }

    public async Task LogoutAsync()
    {
        StopImBackground();
        CancelAllLiveUploads();
        _tasksRefreshCts?.Cancel();
        _taskDetailCts?.Cancel();
        Api.Realtime.Stop();

        if (IsLiveConnected)
        {
            try { await Api.Session.LogoutAsync().ConfigureAwait(false); } catch { }
        }
        else
        {
            Api.Transport.ClearSession();
        }

        RunOnUi(() =>
        {
            LiveSession = null;
            BoardOverview = null;
            IsLiveConnected = false;
            IsConnecting = false;
            IsRealtimeConnected = false;
            IsLoginOpen = false;
            IsProfileOpen = false;
            IsPaletteOpen = false;
            IsGuideOpen = false;
            IsShortcutsOpen = false;
            Lightbox = null;
            LoginErrorMessage = "";

            ClearInMemoryBusinessData();
            AutoLoginVault.Clear();
            Settings.AutoLoginEnabled = false;
            Settings.CurrentUserName = "未登录";
            Settings.CurrentUserDept = "永箔工作台";
            Settings.CurrentShopName = "永箔工作台";

            BadgeCountChanged?.Invoke(0);
            ChromeChanged?.Invoke();
            ShowToast("已安全退出登录", "info");
        });
    }

    private void ClearInMemoryBusinessData()
    {
        Tasks = [];
        Threads.Clear();
        TaskFilesByTaskId.Clear();
        TaskPreviewBytesByTaskId.Clear();
        LoadingPreviewTaskIds.Clear();
        Bills = [];
        Uploads = [];
        Notifications = [];
        _knownUnreadNotificationIds.Clear();
        _hasInitialNotificationSnapshot = false;
        _shops = [];
        _orders = [];
        _ledgerShops = [];
        _reconListings = [];
        _reconShopCache.Clear();
        _reconListingCache.Clear();
        IsReconLoading = false;
        SelectedReconListingKey = null;
        _products = [];
        _rankings = [];
        _alerts = [];
        _livePeople = [];
        _knownPeopleById.Clear();
        PersonnelQuery = new();
        SelectedPersonId = null;
        _liveSettlements = [];
        _liveSettlementBatches = [];
        _liveSettlementMonths = [];
        _liveSkuCostReviews = [];
        _liveSalesTrend = [];
        _liveDriveFiles = [];
        _uploadDirectories = [];
        _moduleBanners.Clear();
        _moduleLastLoaded.Clear();
        _moduleLoadingFlags.Clear();
        SelectedShopId = null;
        SelectedBillId = null;
        SelectedOrderId = null;
        SelectedReconShopId = null;
        DashTotalRevenue = 0;
        DashTotalCost = 0;
        DashTotalGross = 0;
        DashTotalOrders = 0;
        ClearScmState();
        InvalidateAssetsBrowseCache(includeMeta: true);
        ClearSettlementState();
        TaskPreviewBytesByTaskId.Clear();
        _taskPreviewOrder.Clear();
        _taskPreviewTotalBytes = 0;
    }

    private void OnTransportUnauthorized(YongboApiException ex)
    {
        if (!IsLiveConnected) return;
        Api.Realtime.Stop();
        CancelAllLiveUploads();
        RunOnUi(() =>
        {
            IsLiveConnected = false;
            IsRealtimeConnected = false;
            IsLoginOpen = false;
            IsProfileOpen = false;
            ClearInMemoryBusinessData();
            LoginErrorMessage = $"登录会话已失效，请重新登录：{ex.UserFriendlyMessage}";
            BadgeCountChanged?.Invoke(0);
            ChromeChanged?.Invoke();
        });
    }

    private void OnRealtimeConnectionChanged(bool connected) => RunOnUi(() => IsRealtimeConnected = connected);

    private void OnRealtimeEventReceived(RealtimeEventFrame frame)
    {
        if (!IsLiveConnected) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (frame.Type is "task_pool_count_changed" or "my_task_updated")
                    await RefreshLiveTasksAsync().ConfigureAwait(false);
                else if (frame.Type == "notification_arrived")
                    await RefreshLiveNotificationsAsync().ConfigureAwait(false);
            }
            catch { }
        });
    }

    private void OnRealtimeFallbackPollDue()
    {
        if (!IsLiveConnected) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshLiveNotificationsAsync().ConfigureAwait(false);
            }
            catch { }
        });
    }

    // ==================== 店铺范围 & 筛选切换 ====================

    public void SetShopScope(string? shopId)
    {
        if (SelectedShopId == shopId) return;
        SelectedShopId = shopId;
        SelectedOrderId = null;
        SelectedReconShopId = null;
        foreach (var m in new[] { OaModule.Orders, OaModule.Recon, OaModule.Goods, OaModule.Dash, OaModule.Work })
            _moduleLastLoaded.TryRemove(m, out _);

        ChromeChanged?.Invoke();
        _ = EnsureModuleLoadedAsync(ActiveTab.Module, force: true);
    }

    public void SetDashboardRange(string range)
    {
        if (DashboardRange == range) return;
        DashboardRange = range;
        _moduleLastLoaded.TryRemove(OaModule.Dash, out _);
        _moduleLastLoaded.TryRemove(OaModule.Work, out _);
        _ = RefreshLiveDashboardAsync();
    }

    public void SetOrderFilterView(string view)
    {
        if (OrderFilterView == view) return;
        OrderFilterView = view;
        ModuleDataChanged?.Invoke(OaModule.Orders);
    }

    public void SelectOrder(string orderId)
    {
        if (SelectedOrderId == orderId) return;
        SelectedOrderId = orderId;
        OrderSelectionChanged?.Invoke();
    }

    public void SelectReconShop(string shopId)
    {
        if (SelectedReconShopId == shopId) return;
        SelectedReconShopId = shopId;
        ReconSelectionChanged?.Invoke();
    }

    public void SelectReconListing(string key)
    {
        if (SelectedReconListingKey == key) return;
        SelectedReconListingKey = key;
        ReconSelectionChanged?.Invoke();
    }

    public void SetReconDimension(string dimension)
    {
        var next = dimension == "listing" ? "listing" : "shop";
        if (ReconDimension == next) return;
        ReconDimension = next;
        ModuleDataChanged?.Invoke(OaModule.Recon);
        _ = RefreshLiveReconAsync(force: false);
    }

    public void SetReconListingSort(string sort)
    {
        if (ReconListingSort == sort) return;
        ReconListingSort = sort;
        ReconSelectionChanged?.Invoke();
    }

    public void SetReconListingQuery(string query)
    {
        ReconListingQuery = (query ?? "").Trim();
        ReconSelectionChanged?.Invoke();
    }

    public void SetGoodsFilter(string filter)
    {
        if (GoodsFilter == filter) return;
        GoodsFilter = filter;
        ModuleDataChanged?.Invoke(OaModule.Goods);
    }

    public void SetSettleSegment(string seg)
    {
        if (SettleSegment == seg) return;
        SettleSegment = seg;
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    public void SelectBill(string billId)
    {
        if (SelectedBillId == billId) return;
        SelectedBillId = billId;
        BillSelectionChanged?.Invoke();
    }

    public void OpenShopOrders(string shopId)
    {
        SelectedShopId = shopId;
        SelectedOrderId = null;
        _moduleLastLoaded.TryRemove(OaModule.Orders, out _);
        ChromeChanged?.Invoke();
        OpenModule(OaModule.Orders);
    }

    public void OpenShopRecon(string shopId)
    {
        SelectedShopId = shopId;
        SelectedReconShopId = shopId;
        _moduleLastLoaded.TryRemove(OaModule.Recon, out _);
        ChromeChanged?.Invoke();
        OpenModule(OaModule.Recon);
    }

    public void SetReconBusinessMonth(string month)
    {
        var normalized = NormalizeYearMonth(month);
        if (normalized == null || ReconBusinessMonth == normalized) return;
        ReconBusinessMonth = normalized;
        _moduleLastLoaded.TryRemove(OaModule.Recon, out _);
        ModuleDataChanged?.Invoke(OaModule.Recon);
        _ = RefreshLiveReconAsync(force: false);
    }

    public void OpenMaterialLibraryForSku(string skuCode)
    {
        AssetsActiveTab = "sku";
        AssetsSkuQuery = (skuCode ?? "").Trim();
        _moduleLastLoaded.TryRemove(OaModule.Assets, out _);
        OpenModule(OaModule.Assets);
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshUnifiedAssetsWorkbenchAsync(force: true);
    }

    public void OpenScmForSku(string skuCode)
    {
        var sku = (skuCode ?? "").Trim();
        if (sku.Length == 0) return;
        var known = _scmSkus.FirstOrDefault(row => string.Equals(row.SkuId, sku, StringComparison.OrdinalIgnoreCase));
        ScmActiveTab = "skus";
        ScmPageOffset = 0;
        ScmSearchQuery = sku;
        OpenModule(OaModule.Goods);
        SubmitScmSearch(sku);
        SelectScmSku(known?.SkuId ?? sku, known);
    }

    public void OpenSettlementForMonth(string month)
    {
        var normalized = NormalizeYearMonth(month);
        if (normalized != null && SettleBusinessMonth != normalized)
            SettleBusinessMonth = normalized;
        _moduleLastLoaded.TryRemove(OaModule.Settle, out _);
        OpenModule(OaModule.Settle);
        ModuleDataChanged?.Invoke(OaModule.Settle);
        _ = RefreshUnifiedSettlementAsync(force: true);
    }

    public void OpenPeopleOutsourceGrading()
    {
        RequestedPeopleTab = "outsource";
        OpenModule(OaModule.People);
        ModuleDataChanged?.Invoke(OaModule.People);
    }

    public void OpenDeliveryModule()
    {
        AssetsActiveTab = "drive";
        AssetsDriveZone = "upload_dirs";
        _moduleLastLoaded.TryRemove(OaModule.Delivery, out _);
        OpenModule(OaModule.Delivery);
        ModuleDataChanged?.Invoke(OaModule.Delivery);
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    // ==================== 按需模块加载 ====================

    public Task EnsureModuleLoadedAsync(OaModule module, bool force = false)
    {
        if (!IsLiveConnected) return Task.CompletedTask;
        if (!force && _moduleLastLoaded.TryGetValue(module, out var ts) && (DateTimeOffset.UtcNow - ts) < ModuleCacheTtl)
            return Task.CompletedTask;

        return module switch
        {
            OaModule.Work => Task.WhenAll(RefreshLiveDashboardAsync(), RefreshLiveFinanceAsync(), RefreshLiveTasksAsync(), RefreshLiveScmOverviewSummaryAsync()),
            OaModule.Orders => OrdersUseScmChain ? RefreshLiveScmOrdersAsync() : RefreshLiveOrdersAsync(),
            OaModule.Recon => RefreshLiveReconAsync(force),
            OaModule.Goods => RefreshLiveScmAsync(reloadMeta: true),
            OaModule.Approve => RefreshLiveFinanceAsync(),
            OaModule.Tasks => RefreshLiveTasksAsync(),
            OaModule.Assets => RefreshUnifiedAssetsWorkbenchAsync(force),
            OaModule.Delivery => RefreshDeliveryWorkbenchAsync(force),
            OaModule.Settle => RefreshUnifiedSettlementAsync(force),
            OaModule.People => force ? RefreshLivePeopleAsync() : Task.CompletedTask,
            OaModule.Dash => RefreshLiveDashboardAsync(),
            OaModule.Inbox => RefreshLiveNotificationsAsync(),
            _ => Task.CompletedTask
        };
    }

    private async Task RefreshDeliveryWorkbenchAsync(bool force)
    {
        await RefreshUnifiedAssetsWorkbenchAsync(force).ConfigureAwait(false);
        _moduleLastLoaded[OaModule.Delivery] = DateTimeOffset.UtcNow;
    }

    public async Task RefreshActiveModuleAsync()
    {
        if (!IsLiveConnected) return;
        RunOnUi(() => { IsRefreshingLive = true; ChromeChanged?.Invoke(); });
        try
        {
            await EnsureModuleLoadedAsync(ActiveTab.Module, force: true).ConfigureAwait(false);
        }
        finally
        {
            RunOnUi(() => { IsRefreshingLive = false; ChromeChanged?.Invoke(); });
        }
    }

    private (string From, string To) GetDateRangeStrings()
    {
        var today = DateTimeOffset.Now;
        return DashboardRange switch
        {
            "today" => (today.ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd")),
            "month" => (new DateTimeOffset(today.Year, today.Month, 1, 0, 0, 0, today.Offset).ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd")),
            _ => (today.AddDays(-6).ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"))
        };
    }

    public async Task RefreshLiveShopsAsync()
    {
        if (!IsLiveConnected || Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie) return;
        try
        {
            var resp = await Api.Dashboard.ListShopsAsync().ConfigureAwait(false);
            var mapped = resp.Rows
                .Where(r => !string.IsNullOrWhiteSpace(r.ShopId))
                .Select(r => new OaShopRecord(
                    r.ShopId,
                    string.IsNullOrWhiteSpace(r.ShopName) ? $"店铺 #{r.ShopId}" : r.ShopName,
                    NormalizePlatform(r.Platform)))
                .ToList();

            RunOnUi(() =>
            {
                _shops = mapped;
                ChromeChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveShops", ex);
        }
    }

    public async Task RefreshLiveOrdersAsync(string? onlineOrderNo = null)
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetModuleBanner(OaModule.Orders, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前入口不支持订单查询", "请使用统一 OA 账号登录。"));
            return;
        }
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Orders, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            if (_orders.Count == 0)
                SetModuleBanner(OaModule.Orders, new ModuleStatusBanner(ModuleAccessState.Loading, "正在查询订单数据..."));

            var (from, to) = GetDateRangeStrings();
            var q = string.IsNullOrWhiteSpace(onlineOrderNo) ? (string.IsNullOrWhiteSpace(OrderSearchQuery) ? null : OrderSearchQuery.Trim()) : onlineOrderNo.Trim();
            var res = await Api.Dashboard.ListOrderDetailsAsync(from, to, SelectedShopId, q).ConfigureAwait(false);

            var mapped = res.Rows.Select(r =>
            {
                var sid = JsonStr(r.ShopId);
                return new OaOrderRecord(
                    JsonStr(r.OrderId),
                    string.IsNullOrWhiteSpace(r.OnlineOrderNo) ? JsonStr(r.OrderId) : r.OnlineOrderNo!,
                    sid,
                    ResolveShopName(sid),
                    NormalizePlatform(r.Platform),
                    FormatShortTime(r.OrderTime),
                    MapOrderStatus(r.Status),
                    JsonBool(r.IsValid, defaultVal: true),
                    JsonBool(r.IsBrush, defaultVal: false),
                    JsonDec(r.PayableAmount),
                    JsonDec(r.CollectedAmount));
            }).ToList();

            _moduleLastLoaded[OaModule.Orders] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                _orders = mapped;
                if (SelectedOrderId == null || !mapped.Any(o => o.OrderId == SelectedOrderId))
                    SelectedOrderId = mapped.FirstOrDefault()?.OrderId;
                _moduleBanners[OaModule.Orders] = mapped.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, $"所选区间（{from} ~ {to}）暂无订单记录", "可切换右上角时间区间、店铺范围或搜索条件。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Orders);
            });
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveOrders", ex);
            SetModuleErrorBanner(OaModule.Orders, ex);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveOrders", ex);
            SetModuleBanner(OaModule.Orders, new ModuleStatusBanner(ModuleAccessState.Error, "订单数据加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Orders] = 0;
        }
    }

    public async Task RefreshLiveReconAsync(bool force = false)
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetModuleBanner(OaModule.Recon, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前入口不支持对账台账", "请使用统一 OA 账号登录。"));
            return;
        }

        var gen = Interlocked.Increment(ref _reconLoadSeq);
        var month = ReconBusinessMonth;
        var dimension = ReconDimension;
        var shopScope = SelectedShopId ?? "";
        var cacheKey = $"{month}|{shopScope}";
        var (from, to) = ResolveReconRange(month);

        if (force)
        {
            _reconShopCache.TryRemove(cacheKey, out _);
            _reconListingCache.TryRemove(cacheKey, out _);
        }

        // 命中 60 秒本地按月缓存 -> 0ms 秒切，无需等待
        var now = DateTimeOffset.UtcNow;
        if (!force && dimension == "shop" && _reconShopCache.TryGetValue(cacheKey, out var cachedShops) && (now - cachedShops.At) < TimeSpan.FromSeconds(60))
        {
            RunOnUi(() =>
            {
                IsReconLoading = false;
                _ledgerShops = cachedShops.Rows;
                if (SelectedReconShopId == null || !cachedShops.Rows.Any(x => x.ShopId == SelectedReconShopId))
                    SelectedReconShopId = cachedShops.Rows.FirstOrDefault()?.ShopId;
                _moduleBanners[OaModule.Recon] = cachedShops.Rows.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, $"{month} 暂无对账台账数据", $"查询区间 {from} ~ {to}。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Recon);
            });
            return;
        }
        if (!force && dimension == "listing" && _reconListingCache.TryGetValue(cacheKey, out var cachedListings) && (now - cachedListings.At) < TimeSpan.FromSeconds(60))
        {
            RunOnUi(() =>
            {
                IsReconLoading = false;
                _reconListings = cachedListings.Rows;
                if (SelectedReconListingKey == null || !cachedListings.Rows.Any(x => x.Key == SelectedReconListingKey))
                    SelectedReconListingKey = cachedListings.Rows.FirstOrDefault()?.Key;
                _moduleBanners[OaModule.Recon] = cachedListings.Rows.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, $"{month} 暂无宝贝链接盈亏数据", $"查询区间 {from} ~ {to}。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Recon);
            });
            return;
        }

        _moduleLoadingFlags[OaModule.Recon] = 1;
        RunOnUi(() =>
        {
            IsReconLoading = true;
            if (_moduleBanners.TryGetValue(OaModule.Recon, out var cur) && cur.State == ModuleAccessState.Error)
                _moduleBanners[OaModule.Recon] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
            ReconSelectionChanged?.Invoke();
        });

        try
        {
            if (dimension == "listing")
            {
                await LoadReconListingsCoreAsync(gen, month, from, to, cacheKey).ConfigureAwait(false);
                return;
            }

            // 并行启动：1) 当月订单核实成本汇总（用于补充 8 月以后 finance-win 尚未结转商品成本时的参考口径）；2) 财务台账首页
            var summaryTask = SafeCallAsync(() => Api.Dashboard.GetOrderSummaryAsync(from, to, SelectedShopId));
            var firstPage = await Api.Dashboard.ListOrderLedgerAsync(from, to, SelectedShopId, offset: 0).ConfigureAwait(false);
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;

            var allRows = new List<OaOrderLedgerRowDto>();
            if (firstPage.Rows is { Count: > 0 }) allRows.AddRange(firstPage.Rows);

            const int pageSize = 100;
            if (firstPage.HasMore && firstPage.Rows is { Count: >= pageSize })
            {
                // 4 路并发批拉剩余页，把 11 页耗时压缩到原来的 1/4
                var offset = pageSize;
                for (var batch = 0; batch < 7; batch++)
                {
                    var batchOffsets = Enumerable.Range(0, 4).Select(i => offset + i * pageSize).ToArray();
                    var pageTasks = batchOffsets.Select(off => Api.Dashboard.ListOrderLedgerAsync(from, to, SelectedShopId, offset: off)).ToArray();
                    var pages = await Task.WhenAll(pageTasks).ConfigureAwait(false);
                    if (gen != Volatile.Read(ref _reconLoadSeq)) return;

                    var reachedEnd = false;
                    foreach (var pRes in pages)
                    {
                        if (pRes.Rows is { Count: > 0 }) allRows.AddRange(pRes.Rows);
                        if (!pRes.HasMore || pRes.Rows == null || pRes.Rows.Count < pageSize)
                            reachedEnd = true;
                    }
                    if (reachedEnd) break;
                    offset += 4 * pageSize;
                }
            }

            var summaryRes = await summaryTask.ConfigureAwait(false);
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;

            var summaryByShop = (summaryRes?.Rows ?? [])
                .GroupBy(r => JsonStr(r.ShopId))
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var sales = g.Sum(x => JsonDec(x.ItemPayTotal));
                        var verifiedSales = g.Sum(x => JsonDec(x.ItemPayVerifiedTotal));
                        var cost = g.Sum(x => JsonDec(x.CostVerifiedTotal));
                        var gross = g.Sum(x => JsonDec(x.VerifiedGross));
                        var cov = sales > 0 ? Math.Round(verifiedSales / sales * 100m, 1) : 0m;
                        return (Sales: sales, Cost: cost, Gross: gross, Coverage: cov);
                    },
                    StringComparer.Ordinal);

            var grouped = allRows
                .GroupBy(r => (ShopId: JsonStr(r.ShopId), Period: r.Period ?? ""))
                .Select(g =>
                {
                    var lines = g.Select(x =>
                    {
                        var lid = (x.LineId ?? "").Trim();
                        var name = string.IsNullOrWhiteSpace(x.Name) ? (string.IsNullOrWhiteSpace(lid) ? "科目" : lid) : x.Name!;
                        var val = JsonNullableDec(x.Value);
                        var isRatio = string.Equals(lid, "net_margin", StringComparison.OrdinalIgnoreCase);
                        var isGroup = lid.StartsWith("g_", StringComparison.OrdinalIgnoreCase)
                            || lid is "gross_profit" or "net_profit" or "net_margin";
                        return new OaLedgerLine(lid, name, val, isGroup, isRatio);
                    }).ToList();

                    decimal? LineVal(string id) => lines.FirstOrDefault(l => string.Equals(l.LineId, id, StringComparison.OrdinalIgnoreCase))?.Value;
                    var revenue = LineVal("g_revenue") ?? LineVal("n_receipt");
                    var platformFee = LineVal("g_platform");
                    var fulfillment = LineVal("g_fulfillment");
                    var promotion = LineVal("g_promotion");
                    decimal? fulfillAndPromo = (fulfillment.HasValue || promotion.HasValue)
                        ? (fulfillment ?? 0m) + (promotion ?? 0m)
                        : null;
                    var goodsCost = LineVal("g_goods");
                    var netProfit = LineVal("net_profit");

                    var first = g.First();
                    var shopRec = _shops.FirstOrDefault(s => s.ShopId == g.Key.ShopId);
                    var hasSum = summaryByShop.TryGetValue(g.Key.ShopId, out var ordSum);
                    return new OaLedgerShopRecord(
                        g.Key.ShopId,
                        shopRec?.ShopName ?? $"店铺 #{g.Key.ShopId}",
                        shopRec?.Platform ?? "平台",
                        string.IsNullOrWhiteSpace(g.Key.Period) ? month : g.Key.Period,
                        string.IsNullOrWhiteSpace(first.State) ? "open" : first.State!,
                        revenue,
                        platformFee,
                        fulfillAndPromo,
                        goodsCost,
                        netProfit,
                        lines,
                        hasSum ? ordSum.Sales : null,
                        hasSum ? ordSum.Cost : null,
                        hasSum ? ordSum.Gross : null,
                        hasSum ? ordSum.Coverage : null);
                })
                .OrderByDescending(x => x.Period)
                .ThenByDescending(x => x.Revenue ?? x.OrderSalesTotal ?? decimal.MinValue)
                .ThenBy(x => x.ShopName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (_reconShopCache.Count >= 24) _reconShopCache.Clear();
            _reconShopCache[cacheKey] = (grouped, DateTimeOffset.UtcNow);
            _moduleLastLoaded[OaModule.Recon] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                if (gen != Volatile.Read(ref _reconLoadSeq)) return;
                IsReconLoading = false;
                _ledgerShops = grouped;
                if (SelectedReconShopId == null || !grouped.Any(x => x.ShopId == SelectedReconShopId))
                    SelectedReconShopId = grouped.FirstOrDefault()?.ShopId;
                _moduleBanners[OaModule.Recon] = grouped.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, $"{month} 暂无对账台账数据", $"查询区间 {from} ~ {to}。后端生成该月台账后会在此展示店铺资金流向。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Recon);
            });
        }
        catch (YongboApiException ex)
        {
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;
            CrashLogger.Log("WorkspaceStore.RefreshLiveRecon", ex);
            RunOnUi(() => IsReconLoading = false);
            SetModuleErrorBanner(OaModule.Recon, ex);
        }
        catch (Exception ex)
        {
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;
            CrashLogger.Log("WorkspaceStore.RefreshLiveRecon", ex);
            RunOnUi(() => IsReconLoading = false);
            SetModuleBanner(OaModule.Recon, new ModuleStatusBanner(ModuleAccessState.Error, "对账台账加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            if (gen == Volatile.Read(ref _reconLoadSeq))
                _moduleLoadingFlags[OaModule.Recon] = 0;
        }
    }

    private async Task LoadReconListingsCoreAsync(long gen, string month, string from, string to, string cacheKey)
    {
        // 拉取当月前 500 条高销售额 店铺×宝贝链接×SKU 盈亏明细（4 并发翻页）
        var first = await Api.Dashboard.ListOrderProductsAsync(from, to, SelectedShopId, offset: 0).ConfigureAwait(false);
        if (gen != Volatile.Read(ref _reconLoadSeq)) return;

        var rows = new List<OaOrderProductRowDto>();
        if (first.Rows is { Count: > 0 }) rows.AddRange(first.Rows);

        const int pageSize = 100;
        if (first.HasMore && first.Rows is { Count: >= pageSize })
        {
            var nextOffsets = new[] { 100, 200, 300, 400 };
            var tasks = nextOffsets.Select(off => Api.Dashboard.ListOrderProductsAsync(from, to, SelectedShopId, offset: off)).ToArray();
            var pages = await Task.WhenAll(tasks).ConfigureAwait(false);
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;
            foreach (var pRes in pages)
            {
                if (pRes.Rows is { Count: > 0 }) rows.AddRange(pRes.Rows);
                if (!pRes.HasMore || pRes.Rows == null || pRes.Rows.Count < pageSize) break;
            }
        }

        var grouped = rows
            .GroupBy(r =>
            {
                var sid = JsonStr(r.ShopId);
                var itemId = JsonStr(r.ShopItemId);
                if (string.IsNullOrWhiteSpace(itemId)) itemId = string.IsNullOrWhiteSpace(r.Sku) ? "未关联链接" : r.Sku!;
                return (ShopId: sid, ItemId: itemId);
            })
            .Select(g =>
            {
                var skuLines = g.Select(x =>
                {
                    var sales = JsonDec(x.ItemPayTotal);
                    var verSales = JsonDec(x.ItemPayVerifiedTotal);
                    var cost = JsonDec(x.CostVerifiedTotal);
                    var gross = JsonDec(x.VerifiedGross);
                    var cov = sales > 0 ? Math.Round(verSales / sales * 100m, 1) : 0m;
                    return new OaReconListingSkuLine(
                        x.Sku ?? "",
                        string.IsNullOrWhiteSpace(x.ProductName) ? (x.Sku ?? g.Key.ItemId) : x.ProductName!,
                        JsonLong(x.Quantity),
                        sales,
                        verSales,
                        cost,
                        gross,
                        cov,
                        JsonLong(x.MissingCostLines));
                }).OrderByDescending(s => s.SalesTotal).ToList();

                var totSales = skuLines.Sum(s => s.SalesTotal);
                var totVerSales = skuLines.Sum(s => s.VerifiedSalesTotal);
                var totCost = skuLines.Sum(s => s.VerifiedCost);
                var totGross = skuLines.Sum(s => s.VerifiedGross);
                var totQty = skuLines.Sum(s => s.Quantity);
                var totMissing = skuLines.Sum(s => s.MissingCostLines);
                var covPct = totSales > 0 ? Math.Round(totVerSales / totSales * 100m, 1) : 0m;
                var shopRec = _shops.FirstOrDefault(s => s.ShopId == g.Key.ShopId);
                var bestName = skuLines.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.ProductName))?.ProductName ?? g.Key.ItemId;
                var key = $"{g.Key.ShopId}|{g.Key.ItemId}";

                return new OaReconListingRecord(
                    key,
                    g.Key.ShopId,
                    shopRec?.ShopName ?? $"店铺 #{g.Key.ShopId}",
                    shopRec?.Platform ?? "平台",
                    g.Key.ItemId,
                    bestName,
                    totQty,
                    totSales,
                    totVerSales,
                    totCost,
                    totGross,
                    covPct,
                    totMissing,
                    skuLines);
            })
            .OrderByDescending(x => x.SalesTotal)
            .ToList();

        if (_reconListingCache.Count >= 24) _reconListingCache.Clear();
        _reconListingCache[cacheKey] = (grouped, DateTimeOffset.UtcNow);
        _moduleLastLoaded[OaModule.Recon] = DateTimeOffset.UtcNow;

        RunOnUi(() =>
        {
            if (gen != Volatile.Read(ref _reconLoadSeq)) return;
            IsReconLoading = false;
            _reconListings = grouped;
            if (SelectedReconListingKey == null || !grouped.Any(x => x.Key == SelectedReconListingKey))
                SelectedReconListingKey = grouped.FirstOrDefault()?.Key;
            _moduleBanners[OaModule.Recon] = grouped.Count == 0
                ? new ModuleStatusBanner(ModuleAccessState.Empty, $"{month} 暂无宝贝链接盈亏数据", $"查询区间 {from} ~ {to}。")
                : new ModuleStatusBanner(ModuleAccessState.Ready, "");
            ModuleDataChanged?.Invoke(OaModule.Recon);
        });
    }

    private static (string From, string To) ResolveReconRange(string businessMonth)
    {
        var now = DateTimeOffset.Now;
        var monthStart = DateTime.TryParseExact(
            (businessMonth ?? "").Trim(),
            "yyyy-MM",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed
            : new DateTime(now.Year, now.Month, 1);
        var from = monthStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var isCurrent = monthStart.Year == now.Year && monthStart.Month == now.Month;
        var to = isCurrent
            ? now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : new DateTime(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month))
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return (from, to);
    }

    private static string? NormalizeYearMonth(string? month)
    {
        var text = (month ?? "").Trim();
        if (text.Length < 7) return null;
        var head = text[..7];
        return DateTime.TryParseExact(head, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? head
            : null;
    }

    private AppGrantEvaluation ResolveEffectiveGrants()
        => AppGrantEvaluator.Evaluate(LiveSession?.OaActor, MergeFrontendAccess(LiveSession), LiveSession?.WorkbenchBootstrap);

    private static FrontendAccessDto? MergeFrontendAccess(SessionBootstrapSnapshot? session)
    {
        if (session == null) return null;
        var access = session.User.FrontendAccess;
        var userRoles = session.User.Roles;
        if (userRoles == null || userRoles.Count == 0) return access;

        var roles = new List<string>();
        if (access?.Roles != null) roles.AddRange(access.Roles);
        roles.AddRange(userRoles);
        return new FrontendAccessDto
        {
            IsSuperAdmin = access?.IsSuperAdmin ?? false,
            IsDepartmentAdmin = access?.IsDepartmentAdmin ?? false,
            Department = access?.Department,
            Team = access?.Team,
            Roles = roles,
            Scopes = access?.Scopes?.ToList() ?? [],
            Menus = access?.Menus?.ToList() ?? [],
            Pages = access?.Pages?.ToList() ?? [],
            Actions = access?.Actions?.ToList() ?? [],
            Modules = access?.Modules?.ToList() ?? []
        };
    }

    private bool HasRawAction(string key)
    {
        var actor = LiveSession?.OaActor;
        if (actor?.Actions != null)
        {
            foreach (var pair in actor.Actions)
            {
                if (pair.Value && string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        var actions = LiveSession?.User?.FrontendAccess?.Actions;
        return actions != null && actions.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
    }

    public async Task RefreshLiveGoodsAsync()
    {
        if (!IsLiveConnected) return;
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Goods, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            if (_products.Count == 0)
                SetModuleBanner(OaModule.Goods, new ModuleStatusBanner(ModuleAccessState.Loading, "正在加载商品经营与 SKU 成本数据..."));

            var (from, to) = GetDateRangeStrings();
            var list = new List<OaProductRecord>();

            if (Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
            {
                var prodRes = await SafeCallAsync(() => Api.Dashboard.ListOrderProductsAsync(from, to, SelectedShopId)).ConfigureAwait(false);
                if (prodRes?.Rows != null)
                {
                    foreach (var r in prodRes.Rows)
                    {
                        var sid = JsonStr(r.ShopId);
                        list.Add(new OaProductRecord(
                            r.Sku ?? "—",
                            string.IsNullOrWhiteSpace(r.ProductName) ? (r.Sku ?? "未命名商品") : r.ProductName!,
                            sid,
                            ResolveShopName(sid),
                            JsonLong(r.Quantity),
                            JsonDec(r.ItemPayTotal),
                            JsonDec(r.CostVerifiedTotal),
                            JsonDec(r.VerifiedGross),
                            JsonDec(r.VerifiedCoverage),
                            JsonLong(r.MissingCostLines)));
                    }
                }
            }

            if (list.Count == 0)
            {
                var skuCosts = await SafeCallAsync(() => Api.CostAndSettlement.ListSkuCostsAsync("pending", pageSize: 40)).ConfigureAwait(false);
                if (skuCosts?.Data != null)
                {
                    foreach (var s in skuCosts.Data)
                    {
                        list.Add(new OaProductRecord(
                            s.SkuCode,
                            string.IsNullOrWhiteSpace(s.ProductName) ? s.SkuCode : s.ProductName,
                            "",
                            s.StyleCode,
                            0,
                            0,
                            s.CostPrice ?? s.ErpCost ?? 0,
                            0,
                            s.Reviewed ? 1m : 0m,
                            s.Reviewed ? 0 : 1));
                    }
                }
            }

            _moduleLastLoaded[OaModule.Goods] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                _products = list;
                _moduleBanners[OaModule.Goods] = list.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, "当前区间暂无商品经营或待核价 SKU 数据")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Goods);
            });
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveGoods", ex);
            SetModuleErrorBanner(OaModule.Goods, ex);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveGoods", ex);
            SetModuleBanner(OaModule.Goods, new ModuleStatusBanner(ModuleAccessState.Error, "商品库存数据加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Goods] = 0;
        }
    }

    public async Task RefreshLiveTasksAsync()
    {
        if (!IsLiveConnected) return;

        var seq = Interlocked.Increment(ref _tasksRefreshSeq);
        var prevCts = Interlocked.Exchange(ref _tasksRefreshCts, new CancellationTokenSource());
        try { prevCts?.Cancel(); } catch { }
        prevCts?.Dispose();
        var ct = _tasksRefreshCts!.Token;

        try
        {
            if (Tasks.Count == 0)
                SetModuleBanner(OaModule.Tasks, new ModuleStatusBanner(ModuleAccessState.Loading, "正在加载任务列表..."));

            var filter = ActiveTab.Filter;
            var sort = TaskSortCatalog.Normalize(ActiveTab.TaskSort);
            string? apiFilter = filter == "我的" ? "mine" : null;
            string? apiStatus = filter == "待审" ? "PendingAudit" : null;

            var pageTask = Api.Tasks.ListTasksAsync(apiFilter, apiStatus, sort: sort, page: 1, pageSize: 30, ct: ct);
            var overviewTask = SafeCallAsync(() => Api.Tasks.GetBoardOverviewAsync(ct));
            await Task.WhenAll(pageTask, overviewTask).ConfigureAwait(false);
            if (ct.IsCancellationRequested || seq != Interlocked.Read(ref _tasksRefreshSeq)) return;

            var resp = pageTask.Result;
            var overview = overviewTask.Result;
            var mapped = resp.Data.Select(MapTaskItem).ToList();
            _moduleLastLoaded[OaModule.Tasks] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                if (seq != Interlocked.Read(ref _tasksRefreshSeq)) return;
                BoardOverview = overview;
                Tasks = mapped;
                _moduleBanners[OaModule.Tasks] = mapped.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, "当前筛选下暂无设计任务", "可切换「全部 / 我的 / 待审」或点击刷新。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                _moduleBanners[OaModule.Work] = new ModuleStatusBanner(ModuleAccessState.Ready, "");

                if (ActiveTab.TaskIndex >= Tasks.Count)
                    ActiveTab.TaskIndex = Math.Max(0, Tasks.Count - 1);

                ModuleDataChanged?.Invoke(OaModule.Tasks);
                ModuleDataChanged?.Invoke(OaModule.Work);
            });

            if (mapped.Count > 0 && ActiveTab.Module == OaModule.Tasks && seq == Interlocked.Read(ref _tasksRefreshSeq))
            {
                var idx = Math.Clamp(ActiveTab.TaskIndex, 0, mapped.Count - 1);
                await LoadLiveTaskDetailAsync(mapped[idx]).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 已被更新的筛选或排序请求取代
        }
        catch (YongboApiException ex)
        {
            if (seq != Interlocked.Read(ref _tasksRefreshSeq)) return;
            CrashLogger.Log("WorkspaceStore.RefreshLiveTasks", ex);
            SetModuleErrorBanner(OaModule.Tasks, ex);
        }
        catch (Exception ex)
        {
            if (seq != Interlocked.Read(ref _tasksRefreshSeq)) return;
            CrashLogger.Log("WorkspaceStore.RefreshLiveTasks", ex);
            SetModuleBanner(OaModule.Tasks, new ModuleStatusBanner(ModuleAccessState.Error, "任务列表加载失败", FormatUserFriendlyError(ex)));
        }
    }

    public async Task LoadLiveTaskDetailAsync(DesignTask task)
    {
        if (!IsLiveConnected || task.BackendId <= 0) return;

        _taskDetailCts?.Cancel();
        var cts = new CancellationTokenSource();
        _taskDetailCts = cts;
        var ct = cts.Token;

        try
        {
            var detailTask = SafeCallAsync(() => Api.Tasks.GetTaskDetailAsync(task.BackendId, ct));
            var bundleTask = SafeCallAsync(() => Api.Tasks.GetResourceBundleAsync(task.BackendId, ct));
            var eventsTask = SafeCallAsync(() => Api.Tasks.ListTaskEventsAsync(task.BackendId, ct));

            await Task.WhenAll(detailTask, bundleTask, eventsTask).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;

            var detail = detailTask.Result;
            var bundle = bundleTask.Result;
            var events = eventsTask.Result ?? [];

            var files = new List<TaskFileEntry>();
            long? previewAssetId = null;
            string? directPreviewUrl = null;
            string previewAvailability = "";

            if (bundle != null)
            {
                task.WorkflowRevision = bundle.WorkflowRevision;
                if (bundle.Groups.Count > 0)
                {
                    var firstGroup = bundle.Groups[0];
                    task.ResourceGroupId = firstGroup.Id;
                    task.GroupLockVersion = firstGroup.LockVersion;

                    foreach (var grp in bundle.Groups)
                    {
                        var rev = grp.WorkingRevision ?? grp.FinalizedRevision;
                        if (rev == null) continue;

                        task.Version = Math.Max(task.Version, rev.RevisionNo);
                        task.GroupMode = rev.Mode;
                        task.SourceTaskAssetId = rev.SourceTaskAssetId;
                        var revItems = rev.Items ?? [];
                        task.FinalTaskAssetIds = revItems.Select(x => x.TaskAssetId).ToList();

                        if (rev.SourceFile != null)
                        {
                            var sf = rev.SourceFile;
                            var sfName = string.IsNullOrWhiteSpace(sf.FileName) ? $"source-{sf.TaskAssetId}" : sf.FileName;
                            files.Add(new TaskFileEntry(
                                ExtractExt(sfName),
                                sfName,
                                ApiValueHelpers.FormatBytes(sf.FileSize),
                                MapAssetRoleStatus("source", sf.Availability),
                                sf.TaskAssetId,
                                sf.Availability,
                                sf.PreviewUrl,
                                sf.DownloadUrl));
                        }

                        foreach (var item in revItems)
                        {
                            var rf = item.File;
                            var name = rf?.FileName ?? item.ItemName ?? $"asset-{item.TaskAssetId}";
                            files.Add(new TaskFileEntry(
                                ExtractExt(name),
                                name,
                                ApiValueHelpers.FormatBytes(rf?.FileSize),
                                MapAssetRoleStatus("final", rf?.Availability),
                                item.TaskAssetId,
                                rf?.Availability,
                                rf?.PreviewUrl,
                                rf?.DownloadUrl));
                        }
                    }
                }
            }

            // 优先选择图片类成稿/文件用于大图预览（避免源文件为 PSD/TIF 时预览失败导致误报“未上传设计稿”）
            var preferredPreview = files.FirstOrDefault(f => IsPreviewableImageExt(f.Ext) && f.Status == "成稿" && (f.TaskAssetId is > 0 || !string.IsNullOrWhiteSpace(f.PreviewUrl) || !string.IsNullOrWhiteSpace(f.DownloadUrl)))
                ?? files.FirstOrDefault(f => IsPreviewableImageExt(f.Ext) && (f.TaskAssetId is > 0 || !string.IsNullOrWhiteSpace(f.PreviewUrl) || !string.IsNullOrWhiteSpace(f.DownloadUrl)))
                ?? files.FirstOrDefault(f => f.TaskAssetId is > 0 || !string.IsNullOrWhiteSpace(f.PreviewUrl));
            if (preferredPreview != null)
            {
                previewAssetId = preferredPreview.TaskAssetId;
                directPreviewUrl = !string.IsNullOrWhiteSpace(preferredPreview.PreviewUrl) ? preferredPreview.PreviewUrl : preferredPreview.DownloadUrl;
                previewAvailability = preferredPreview.Availability ?? "";
            }

            if (detail?.Task != null)
            {
                task.WorkflowRevision = Math.Max(task.WorkflowRevision, detail.Task.WorkflowRevision);
                task.RawStatus = detail.Task.TaskStatus;
                task.State = MapTaskStatus(detail.Task.TaskStatus);
                if (!string.IsNullOrWhiteSpace(detail.Task.ProductNameSnapshot))
                    task.Title = detail.Task.ProductNameSnapshot!;
                if (!string.IsNullOrWhiteSpace(detail.Task.SkuCode))
                    task.SkuCode = detail.Task.SkuCode!;
                if (detail.Task.AllowedActions is { Count: > 0 } acts)
                    task.AllowedActions = acts;
                var detailCreated = ApiValueHelpers.NormalizeMistaggedUtcTimestamp(detail.Task.CreatedAt, task.UpdatedAt);
                if (detailCreated.HasValue)
                {
                    task.CreatedAt = detailCreated;
                    task.CreatedLabel = FormatShortTime(detailCreated);
                }
                var detailUpdated = ApiValueHelpers.NormalizeMistaggedUtcTimestamp(detail.Task.UpdatedAt);
                if (detailUpdated.HasValue && (!task.UpdatedAt.HasValue || detailUpdated.Value > task.UpdatedAt.Value))
                {
                    task.UpdatedAt = detailUpdated;
                    task.UpdatedLabel = FormatShortTime(detailUpdated);
                }
                var detailDue = detail.Task.DeadlineAt ?? detail.Task.DueAt;
                if (detailDue.HasValue)
                {
                    task.DeadlineAt = detailDue;
                    task.DueLabel = FormatShortTime(detailDue);
                }
            }
            if (detail?.TaskDetail != null)
            {
                var td = detail.TaskDetail;
                task.DemandText = td.DemandText ?? td.DesignRequirement ?? td.Remark ?? td.Note ?? "";
                task.SpecText = td.SpecText ?? td.SizeText ?? "";
                task.MaterialText = string.Join(" · ", new[] { td.Material, td.CraftText }.Where(x => !string.IsNullOrWhiteSpace(x)));
                task.CategoryName = td.CategoryName ?? "";
            }

            task.PreviewTaskAssetId = previewAssetId;
            task.PreviewAvailability = previewAvailability;
            task.DetailLoaded = true;

            var threadMessages = events
                .OrderByDescending(e => e.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(e => e.Sequence)
                .Select(e => new ThreadMessage
                {
                    Kind = e.EventType.Contains("approved", StringComparison.OrdinalIgnoreCase)
                        ? MessageKind.Result
                        : (e.EventType.Contains("submitted", StringComparison.OrdinalIgnoreCase) ? MessageKind.Version : MessageKind.Note),
                    Author = !string.IsNullOrWhiteSpace(e.OperatorName)
                        ? e.OperatorName!
                        : (!string.IsNullOrWhiteSpace(e.ActorName) ? e.ActorName! : "系统"),
                    Role = MapEventTypeLabel(e.EventType, e.Title),
                    Text = ExtractEventSummary(e),
                    Anchor = $"v{task.Version} · rev.{task.WorkflowRevision}",
                    Time = FormatShortTime(e.CreatedAt)
                })
                .ToList();

            if (threadMessages.Count == 0)
            {
                threadMessages.Add(new ThreadMessage
                {
                    Kind = MessageKind.Version,
                    Author = "系统",
                    Role = "任务记录",
                    Text = !string.IsNullOrWhiteSpace(task.DemandText) ? task.DemandText : $"当前状态：{task.State}（暂无流转记录）。",
                    Anchor = $"v{task.Version}",
                    Time = !string.IsNullOrWhiteSpace(task.UpdatedLabel) && task.UpdatedLabel != "—" ? task.UpdatedLabel : task.DueLabel
                });
            }

            RunOnUi(() =>
            {
                TaskFilesByTaskId[task.Id] = files;
                Threads[task.Id] = threadMessages;
                if ((previewAssetId is > 0 || !string.IsNullOrWhiteSpace(directPreviewUrl)) && !TaskPreviewBytesByTaskId.ContainsKey(task.Id))
                    LoadingPreviewTaskIds.Add(task.Id);
                TaskDetailUpdated?.Invoke(task.Id);
            });

            if ((previewAssetId is > 0 || !string.IsNullOrWhiteSpace(directPreviewUrl)) && !TaskPreviewBytesByTaskId.ContainsKey(task.Id))
            {
                try
                {
                    var diskCacheKey = previewAssetId is > 0 ? $"task_asset:{previewAssetId.Value}" : null;
                    if (diskCacheKey != null && LocalMediaCache.TryGetThumb(diskCacheKey, out var diskBytes) && diskBytes is { Length: > 0 })
                    {
                        RunOnUi(() =>
                        {
                            CacheTaskPreviewBytes(task.Id, diskBytes);
                            LoadingPreviewTaskIds.Remove(task.Id);
                            TaskDetailUpdated?.Invoke(task.Id);
                        });
                        return;
                    }

                    string? previewUrl = directPreviewUrl;
                    if (previewAssetId is > 0)
                    {
                        try
                        {
                            var previewInfo = await Api.Resources.GetTaskAssetPreviewAsync(previewAssetId.Value, "preview", ct).ConfigureAwait(false);
                            if (!string.IsNullOrWhiteSpace(previewInfo?.DownloadUrl))
                                previewUrl = previewInfo!.DownloadUrl;
                        }
                        catch { }
                    }
                    if (!string.IsNullOrWhiteSpace(previewUrl) && !ct.IsCancellationRequested)
                    {
                        var bytes = await Api.Transfer.DownloadPreviewImageBytesAsync(previewUrl!, ct: ct).ConfigureAwait(false);
                        if (bytes.Length > 0 && !ct.IsCancellationRequested)
                        {
                            if (diskCacheKey != null) LocalMediaCache.PutThumb(diskCacheKey, bytes);
                            RunOnUi(() =>
                            {
                                CacheTaskPreviewBytes(task.Id, bytes);
                                LoadingPreviewTaskIds.Remove(task.Id);
                                TaskDetailUpdated?.Invoke(task.Id);
                            });
                            return;
                        }
                    }
                }
                catch { }
                finally
                {
                    RunOnUi(() =>
                    {
                        if (LoadingPreviewTaskIds.Remove(task.Id))
                            TaskDetailUpdated?.Invoke(task.Id);
                    });
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoadLiveTaskDetail", ex);
        }
    }

    public event Action<Views.NativeMediaPreviewRequest>? NativePreviewRequested;

    public void RequestNativePreview(Views.NativeMediaPreviewRequest request)
        => RunOnUi(() => NativePreviewRequested?.Invoke(request));

    /// <summary>点击任务资源文件行时：若为图片则加载预览图并切换显示；否则通过客户端登录态换取签名直链并在内置原生多媒体预览器中打开（绝不向外部浏览器暴露需鉴权的 API 路径）。</summary>
    public async Task OpenTaskFileAsync(DesignTask task, TaskFileEntry file)
    {
        if (!IsLiveConnected) return;
        try
        {
            var isImage = IsPreviewableImageExt(file.Ext);
            var diskKey = file.TaskAssetId is > 0 ? $"task_asset:{file.TaskAssetId.Value}" : null;

            if (isImage && diskKey != null && LocalMediaCache.TryGetThumb(diskKey, out var cachedImgBytes) && cachedImgBytes is { Length: > 0 })
            {
                RunOnUi(() =>
                {
                    CacheTaskPreviewBytes(task.Id, cachedImgBytes);
                    TaskDetailUpdated?.Invoke(task.Id);
                    ShowToast($"已切换预览：{file.Name}", "img");
                });
                return;
            }

            string? signedPreviewUrl = null;
            string? signedDownloadUrl = null;
            long resolvedSize = 0;

            var previewCacheKey = file.TaskAssetId is > 0 ? $"task_asset_full:{file.TaskAssetId.Value}" : null;
            var hasDiskFullPreview = !isImage && previewCacheKey != null && LocalMediaCache.TryGetPreviewFilePath(previewCacheKey, out _);

            if (file.TaskAssetId is > 0 && !hasDiskFullPreview)
            {
                try
                {
                    var prevInfo = await Api.Resources.GetTaskAssetPreviewAsync(file.TaskAssetId.Value, "preview").ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(prevInfo?.DownloadUrl))
                    {
                        signedPreviewUrl = prevInfo!.DownloadUrl;
                        resolvedSize = prevInfo.FileSize;
                    }
                }
                catch { }
            }

            if (isImage)
            {
                RunOnUi(() =>
                {
                    LoadingPreviewTaskIds.Add(task.Id);
                    TaskDetailUpdated?.Invoke(task.Id);
                });

                try
                {
                    var imgUrl = !string.IsNullOrWhiteSpace(signedPreviewUrl)
                        ? signedPreviewUrl
                        : (!string.IsNullOrWhiteSpace(file.PreviewUrl) ? file.PreviewUrl : file.DownloadUrl);
                    if (!string.IsNullOrWhiteSpace(imgUrl))
                    {
                        var bytes = await Api.Transfer.DownloadPreviewImageBytesAsync(imgUrl!).ConfigureAwait(false);
                        if (bytes.Length > 0)
                        {
                            if (diskKey != null) LocalMediaCache.PutThumb(diskKey, bytes);
                            RunOnUi(() =>
                            {
                                CacheTaskPreviewBytes(task.Id, bytes);
                                LoadingPreviewTaskIds.Remove(task.Id);
                                TaskDetailUpdated?.Invoke(task.Id);
                                ShowToast($"已切换预览：{file.Name}", "img");
                            });
                            return;
                        }
                    }
                    ShowToast("暂无法加载该图片预览", "warn");
                }
                finally
                {
                    RunOnUi(() =>
                    {
                        if (LoadingPreviewTaskIds.Remove(task.Id))
                            TaskDetailUpdated?.Invoke(task.Id);
                    });
                }
                return;
            }

            // PSD / PSB / TIF / PDF / 音视频 / 其它源文件：使用客户端原生预览器（命中本机磁盘缓存时 0 服务端请求）
            var extLower = (file.Ext ?? "").Trim().ToLowerInvariant();
            var isStreamOrPdf = extLower is "mp4" or "mov" or "mkv" or "avi" or "webm" or "wmv" or "m4v"
                or "mp3" or "wav" or "m4a" or "flac" or "ogg" or "aac" or "pdf";

            if (file.TaskAssetId is > 0 && !hasDiskFullPreview && (isStreamOrPdf || string.IsNullOrWhiteSpace(signedPreviewUrl)))
            {
                try
                {
                    var dlInfo = await Api.Resources.GetTaskAssetDownloadAsync(file.TaskAssetId.Value).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(dlInfo?.DownloadUrl))
                    {
                        signedDownloadUrl = dlInfo!.DownloadUrl;
                        if (dlInfo.FileSize > 0) resolvedSize = dlInfo.FileSize;
                    }
                }
                catch { }
            }

            // 如果既没有 TaskAssetId 也没换到外链，保留后端提供的相对 URL 作为带认证流式访问源（绝不抛给外部浏览器！）
            if (string.IsNullOrWhiteSpace(signedPreviewUrl) && !string.IsNullOrWhiteSpace(file.PreviewUrl) && !file.PreviewUrl.Contains("/preview", StringComparison.OrdinalIgnoreCase))
                signedPreviewUrl = file.PreviewUrl;
            if (string.IsNullOrWhiteSpace(signedDownloadUrl) && !string.IsNullOrWhiteSpace(file.DownloadUrl) && !file.DownloadUrl.Contains("/download", StringComparison.OrdinalIgnoreCase))
                signedDownloadUrl = file.DownloadUrl;

            var capturedAssetId = file.TaskAssetId;
            var fallbackName = file.Name;
            var req = new Views.NativeMediaPreviewRequest(
                Title: file.Name,
                FileName: file.Name,
                PreviewUrl: signedPreviewUrl,
                DownloadUrl: signedDownloadUrl,
                FileSize: resolvedSize,
                DeliveryChannel: "设计任务",
                ResolveDownloadAsync: capturedAssetId is > 0
                    ? async () =>
                    {
                        var dl = await Api.Resources.GetTaskAssetDownloadAsync(capturedAssetId.Value).ConfigureAwait(false);
                        return (dl?.DownloadUrl, string.IsNullOrWhiteSpace(dl?.Filename) ? fallbackName : dl!.Filename, dl?.FileSize ?? 0);
                    }
                    : null,
                CacheKey: previewCacheKey);

            RequestNativePreview(req);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.OpenTaskFile", ex);
            ShowToast("文件打开失败，请稍后重试", "warn");
        }
    }

    private static bool IsPreviewableImageExt(string ext) => ext.Trim().ToUpperInvariant() is "JPG" or "JPEG" or "PNG" or "WEBP" or "GIF" or "BMP";

    public Task RefreshLiveWorkbenchAsync() => RefreshUnifiedAssetsWorkbenchAsync();

    public void SetFinanceQueue(string queue)
    {
        if (FinanceQueue == queue) return;
        FinanceQueue = queue;
        SelectedBillId = null;
        _ = RefreshLiveFinanceAsync();
    }

    public void SetFinanceSearch(string query)
    {
        var normalized = (query ?? "").Trim();
        if (FinanceSearchQuery == normalized) return;
        FinanceSearchQuery = normalized;
        _ = RefreshLiveFinanceAsync();
    }

    public async Task RefreshFinanceTemplatesAsync()
    {
        if (!IsLiveConnected || Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie) return;
        try
        {
            var draftResp = await SafeCallAsync(() => Api.Finance.ListTemplatesAsync(includeDrafts: true)).ConfigureAwait(false);
            var pubResp = await SafeCallAsync(() => Api.Finance.ListTemplatesAsync(includeDrafts: false)).ConfigureAwait(false);

            var level = !string.IsNullOrWhiteSpace(draftResp?.Level) ? draftResp!.Level
                : (!string.IsNullOrWhiteSpace(pubResp?.Level) ? pubResp!.Level : "none");
            var allItems = draftResp?.Items ?? pubResp?.Items ?? [];
            var pubItems = pubResp?.Items ?? allItems.Where(t => t.IsPublished).ToList();

            RunOnUi(() =>
            {
                FinanceTemplateLevel = level;
                FinanceTemplates = allItems;
                FinancePublishedTemplates = pubItems;
                ModuleDataChanged?.Invoke(OaModule.Approve);
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshFinanceTemplates", ex);
        }
    }

    public async Task RefreshLiveFinanceAsync()
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetModuleBanner(OaModule.Approve, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前入口不支持审批模块", "请使用统一 OA 账号登录。"));
            return;
        }
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Approve, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            SetModuleBanner(OaModule.Approve, new ModuleStatusBanner(ModuleAccessState.Loading, "正在加载审批单据..."));

            var docsTask = Api.Finance.ListDocumentsAsync(FinanceQueue, page: 1, size: 40, q: string.IsNullOrWhiteSpace(FinanceSearchQuery) ? null : FinanceSearchQuery);
            var draftTplTask = SafeCallAsync(() => Api.Finance.ListTemplatesAsync(includeDrafts: true));
            var pubTplTask = SafeCallAsync(() => Api.Finance.ListTemplatesAsync(includeDrafts: false));
            var countsTask = SafeCallAsync(() => Api.Finance.GetDocumentCountsAsync());
            var catsTask = SafeCallAsync(() => Api.Finance.GetCategoriesAsync());
            var finNotifyTask = SafeCallAsync(() => Api.Finance.GetNotificationsAsync(limit: 50));

            await Task.WhenAll(docsTask, draftTplTask, pubTplTask, countsTask, catsTask, finNotifyTask).ConfigureAwait(false);
            var page = await docsTask.ConfigureAwait(false);
            var draftResp = await draftTplTask.ConfigureAwait(false);
            var pubResp = await pubTplTask.ConfigureAwait(false);
            var counts = await countsTask.ConfigureAwait(false);
            var serverCategories = await catsTask.ConfigureAwait(false);
            var finNotify = await finNotifyTask.ConfigureAwait(false);
            if (serverCategories is { Count: > 0 })
                FinanceTaxonomy.SyncFromServer(serverCategories);

            var level = !string.IsNullOrWhiteSpace(draftResp?.Level) ? draftResp!.Level
                : (!string.IsNullOrWhiteSpace(pubResp?.Level) ? pubResp!.Level : FinanceTemplateLevel);
            var allTemplates = draftResp?.Items ?? pubResp?.Items ?? FinanceTemplates;
            var pubTemplates = pubResp?.Items ?? allTemplates.Where(t => t.IsPublished).ToList();

            var onboardingTodos = (finNotify?.Todos ?? [])
                .Where(t => string.Equals(t.NotificationType, "oa_onboarding_case", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(t.Payload?.Kind, "onboarding_approve", StringComparison.OrdinalIgnoreCase))
                .Where(t => !string.IsNullOrWhiteSpace(t.Payload?.DocumentId))
                .ToList();

            var mapped = new List<ApprovalBill>();
            if (FinanceQueue is "todo" or "all")
            {
                foreach (var ot in onboardingTodos)
                {
                    var docId = ot.Payload!.DocumentId;
                    var cand = string.IsNullOrWhiteSpace(ot.Payload.Title) ? "候选人" : ot.Payload.Title;
                    if (!string.IsNullOrWhiteSpace(FinanceSearchQuery)
                        && !cand.Contains(FinanceSearchQuery, StringComparison.OrdinalIgnoreCase)
                        && !docId.Contains(FinanceSearchQuery, StringComparison.OrdinalIgnoreCase))
                        continue;

                    mapped.Add(new ApprovalBill
                    {
                        Id = docId,
                        ItemKind = "onboarding",
                        Title = $"员工入职审批 · {cand}",
                        Applicant = cand,
                        Amount = "入职单",
                        AmountCents = 0,
                        RawState = ot.Payload.State ?? "pending_approval",
                        State = "待审批",
                        Note = $"人事入职 · {FormatShortTime(ot.CreatedAt)}".Trim(' ', '·'),
                        DocumentVersion = 1
                    });
                }
            }

            mapped.AddRange(page.Items.Select(doc =>
            {
                var cents = doc.EffectiveAmountCents;
                return new ApprovalBill
                {
                    Id = doc.Id,
                    ItemKind = "finance",
                    Title = doc.DisplayTitle,
                    Applicant = string.IsNullOrWhiteSpace(doc.ApplicantName) ? "申请人" : doc.ApplicantName!,
                    Amount = ApiValueHelpers.CentsToYuan(cents).ToString("N2", CultureInfo.InvariantCulture),
                    AmountCents = cents,
                    RawState = doc.State,
                    State = MapFinanceState(doc.State),
                    Note = string.Join(" · ", new[] { doc.Template?.Name ?? doc.TemplateName, doc.DepartmentName, doc.DisplaySubmittedAt }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    DocumentCurrent = doc.Current,
                    DocumentVersion = doc.Version
                };
            }));
            _moduleLastLoaded[OaModule.Approve] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                FinanceTemplateLevel = level;
                FinanceTemplates = allTemplates;
                FinancePublishedTemplates = pubTemplates;
                if (counts != null) FinanceDocCounts = counts;
                PendingOnboardingApprovalCount = onboardingTodos.Count;
                Bills = mapped;
                if (SelectedBillId == null || !mapped.Any(b => b.Id == SelectedBillId))
                    SelectedBillId = mapped.FirstOrDefault()?.Id;
                _moduleBanners[OaModule.Approve] = mapped.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, FinanceQueue == "todo" ? "没有等你审批的单据" : "当前分类下暂无单据", "可切换队列或点击右上角「+ 发起申请」。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Approve);
                ModuleDataChanged?.Invoke(OaModule.Work);
                ChromeChanged?.Invoke();
            });
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveFinance", ex);
            SetModuleErrorBanner(OaModule.Approve, ex);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveFinance", ex);
            SetModuleBanner(OaModule.Approve, new ModuleStatusBanner(ModuleAccessState.Error, "审批单据加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Approve] = 0;
        }
    }

    private readonly Dictionary<long, PersonRecord> _knownPeopleById = new();

    public RosterQuery PersonnelQuery { get; set; } = new();
    public long? SelectedPersonId { get; set; }

    internal void RememberRoster(IEnumerable<OaPersonDto> people, bool clearExisting = false)
    {
        if (clearExisting) _knownPeopleById.Clear();
        foreach (var p in people)
        {
            if (p.Id <= 0) continue;
            var deptTeam = string.IsNullOrWhiteSpace(p.Team)
                ? (p.Department ?? "")
                : (string.IsNullOrWhiteSpace(p.Department) ? p.Team : $"{p.Department} / {p.Team}");
            _knownPeopleById[p.Id] = new PersonRecord(
                p.Name,
                p.EmployeeNo?.ToString() ?? "—",
                deptTeam,
                string.IsNullOrWhiteSpace(p.JobTitle) ? "成员" : p.JobTitle!,
                p.Team ?? "",
                p.Id);
        }
        _livePeople = _knownPeopleById.Values.ToList();
    }

    public string ResolvePersonName(long id)
    {
        if (id <= 0) return "—";
        if (_knownPeopleById.TryGetValue(id, out var rec) && !string.IsNullOrWhiteSpace(rec.Name))
            return rec.Name;
        if (LiveSession?.User.Id == id && !string.IsNullOrWhiteSpace(LiveSession.User.DisplayName))
            return LiveSession.User.DisplayName;
        return $"成员 #{id}";
    }

    private void OpenPerson(long id)
    {
        SelectedPersonId = id;
        if (PersonnelQuery.Department != null || PersonnelQuery.Team != null ||
            !string.IsNullOrWhiteSpace(PersonnelQuery.Search) ||
            !string.IsNullOrWhiteSpace(PersonnelQuery.HrStatus) ||
            !string.IsNullOrWhiteSpace(PersonnelQuery.Missing) ||
            !string.IsNullOrWhiteSpace(PersonnelQuery.Employment))
        {
            PersonnelQuery = new();
        }
        OpenModule(OaModule.People);
        RunOnUi(() => ModuleDataChanged?.Invoke(OaModule.People));
    }

    public Task RefreshLivePeopleAsync()
    {
        RunOnUi(() => ModuleDataChanged?.Invoke(OaModule.People));
        return Task.CompletedTask;
    }

    public Task RefreshLiveSettlementAsync() => RefreshUnifiedSettlementAsync();

    public async Task RefreshLiveDashboardAsync()
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetModuleBanner(OaModule.Dash, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前入口不支持经营看板", "请使用统一 OA 账号登录。"));
            return;
        }
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Dash, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            if (_liveSalesTrend.Count == 0 && _rankings.Count == 0)
                SetModuleBanner(OaModule.Dash, new ModuleStatusBanner(ModuleAccessState.Loading, "正在聚合经营看板数据..."));

            var (from, to) = GetDateRangeStrings();
            var summaryTask = Api.Dashboard.GetOrderSummaryAsync(from, to, SelectedShopId);
            var rankTask = SafeCallAsync(() => Api.Dashboard.ListOrderRankingsAsync(from, to, SelectedShopId, group: "shop"));
            var alertTask = SafeCallAsync(() => Api.Dashboard.GetDataAlertsRawAsync());
            await Task.WhenAll(summaryTask, rankTask, alertTask).ConfigureAwait(false);

            var summary = summaryTask.Result;
            var rankRes = rankTask.Result;
            var alertEl = alertTask.Result;

            decimal totalRevenue = 0m, totalCost = 0m, totalGross = 0m;
            long totalOrders = 0;
            var byDay = new SortedDictionary<string, decimal>(StringComparer.Ordinal);

            foreach (var r in summary.Rows)
            {
                var rev = JsonDec(r.PayableAmount);
                if (rev == 0m) rev = JsonDec(r.ItemPayTotal);
                var cost = JsonDec(r.CostVerifiedTotal);
                var gross = r.VerifiedGross.HasValue ? JsonDec(r.VerifiedGross) : Math.Max(0m, rev - cost);
                totalRevenue += rev;
                totalCost += cost;
                totalGross += gross;
                totalOrders += JsonLong(r.OrderCount);
                var dayKey = r.Day.Length >= 10 ? r.Day[..10] : r.Day;
                if (!string.IsNullOrWhiteSpace(dayKey))
                    byDay[dayKey] = byDay.TryGetValue(dayKey, out var cur) ? cur + rev : rev;
            }

            var maxVal = byDay.Values.DefaultIfEmpty(1m).Max();
            if (maxVal <= 0m) maxVal = 1m;
            var points = new List<SalesPoint>();
            var idx = 0;
            foreach (var kv in byDay)
            {
                var label = kv.Key.Length >= 10 ? kv.Key[5..10] : kv.Key;
                var norm = (int)Math.Round(Math.Clamp((double)(kv.Value / maxVal * 92m), 8, 96));
                points.Add(new SalesPoint(label, norm, ApiValueHelpers.FormatYuan(kv.Value), Math.Min(idx, Math.Max(0, Tasks.Count - 1))));
                idx++;
            }

            var rankings = new List<OaRankingRecord>();
            if (rankRes?.Rows != null)
            {
                foreach (var r in rankRes.Rows.Take(12))
                {
                    var sid = JsonStr(r.ShopId);
                    var title = !string.IsNullOrWhiteSpace(r.Title) ? r.Title!
                        : (!string.IsNullOrWhiteSpace(r.Name) ? r.Name! : ResolveShopName(sid));
                    var rev = JsonDec(r.PayableAmount);
                    if (rev == 0) rev = JsonDec(r.ItemPayTotal);
                    decimal? growth = r.GrowthRate.HasValue && r.GrowthRate.Value.ValueKind is JsonValueKind.Number or JsonValueKind.String
                        ? JsonDec(r.GrowthRate) : null;
                    rankings.Add(new OaRankingRecord(
                        sid, title, NormalizePlatform(r.Platform),
                        JsonLong(r.OrderCount), rev, JsonDec(r.VerifiedGross), growth));
                }
            }

            var alerts = ParseDataAlerts(alertEl);
            _moduleLastLoaded[OaModule.Dash] = DateTimeOffset.UtcNow;
            _moduleLastLoaded[OaModule.Work] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                DashTotalRevenue = totalRevenue;
                DashTotalCost = totalCost;
                DashTotalGross = totalGross;
                DashTotalOrders = totalOrders;
                _liveSalesTrend = points;
                _rankings = rankings;
                _alerts = alerts;

                var grossRate = totalRevenue > 0 ? $"毛利率 {totalGross / totalRevenue:P1}" : "—";
                DashboardMetrics =
                [
                    ("销售额", ApiValueHelpers.FormatYuan(totalRevenue), $"{from} ~ {to}", true),
                    ("有效订单", totalOrders.ToString("N0"), $"覆盖 {byDay.Count} 天", false),
                    ("已核实成本", ApiValueHelpers.FormatYuan(totalCost), totalRevenue > 0 ? $"成本率 {totalCost / totalRevenue:P1}" : "—", false),
                    ("核实毛利", ApiValueHelpers.FormatYuan(totalGross), grossRate, false)
                ];

                _moduleBanners[OaModule.Dash] = summary.Rows.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, $"所选区间（{from} ~ {to}）暂无订单数据", summary.ScopeState == "unassigned" ? "当前账号尚未分配可查看店铺范围。" : "可切换今天 / 本周 / 本月查看。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                _moduleBanners[OaModule.Work] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Dash);
                ModuleDataChanged?.Invoke(OaModule.Work);
            });
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveDashboard", ex);
            SetModuleErrorBanner(OaModule.Dash, ex);
            ClearWorkLoadingBanner();
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveDashboard", ex);
            SetModuleBanner(OaModule.Dash, new ModuleStatusBanner(ModuleAccessState.Error, "经营看板加载失败", FormatUserFriendlyError(ex)));
            ClearWorkLoadingBanner();
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Dash] = 0;
        }
    }

    private void ClearWorkLoadingBanner()
    {
        RunOnUi(() =>
        {
            if (_moduleBanners.TryGetValue(OaModule.Work, out var wb) && wb.State == ModuleAccessState.Loading)
            {
                _moduleBanners[OaModule.Work] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Work);
            }
        });
    }

    public void SetInboxFilter(string filter)
    {
        if (InboxFilter == filter) return;
        InboxFilter = filter;
        ModuleDataChanged?.Invoke(OaModule.Inbox);
    }

    public void SetInboxSortMode(string sortMode)
    {
        if (InboxSortMode == sortMode) return;
        InboxSortMode = sortMode;
        Notifications = NotificationHelper.SortNotifications(Notifications, InboxSortMode);
        ModuleDataChanged?.Invoke(OaModule.Inbox);
    }

    public List<NotificationItem> GetFilteredNotifications()
    {
        var sorted = NotificationHelper.SortNotifications(Notifications, InboxSortMode);
        return InboxFilter switch
        {
            "unread" => sorted.Where(n => !n.IsRead).ToList(),
            "urgent_high" => sorted.Where(n => n.Priority is NotificationPriority.Urgent or NotificationPriority.High).ToList(),
            "approve" => sorted.Where(n => n.SourceKind == "finance" || n.TargetModule == OaModule.Approve).ToList(),
            "tasks" => sorted.Where(n => n.TargetModule == OaModule.Tasks).ToList(),
            "asset" => sorted.Where(n => n.SourceKind == "workbench" || n.TargetModule is OaModule.Settle or OaModule.Assets or OaModule.Delivery).ToList(),
            _ => sorted
        };
    }

    public async Task RefreshLiveNotificationsAsync()
    {
        if (!IsLiveConnected) return;
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Inbox, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            var mainTask = SafeCallAsync(() => Api.Notifications.ListMainNotificationsAsync(limit: 40));
            var oaTask = Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie
                ? SafeCallAsync(() => Api.Finance.GetNotificationsAsync(limit: 30))
                : Task.FromResult<OaFinanceNotificationsDto?>(null);
            var wbTask = HasWorkbenchAccess
                ? SafeCallAsync(() => Api.WorkbenchAdmin.ListNotificationsAsync(limit: 30))
                : Task.FromResult<ApiCursorEnvelope<WorkbenchNotificationDto>?>(null);

            await Task.WhenAll(mainTask, oaTask, wbTask).ConfigureAwait(false);
            var list = new List<NotificationItem>();

            if (mainTask.Result?.Data != null)
            {
                foreach (var n in mainTask.Result.Data)
                {
                    var rawTitle = ExtractPayloadString(n.Payload, "title");
                    var title = string.IsNullOrWhiteSpace(rawTitle) || rawTitle!.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-')
                        ? MapEventTypeLabel(string.IsNullOrWhiteSpace(rawTitle) ? n.NotificationType : rawTitle!)
                        : rawTitle!;
                    var taskNo = ExtractPayloadString(n.Payload, "task_no")
                        ?? ExtractPayloadString(n.Payload, "sku_code")
                        ?? ExtractPayloadString(n.Payload, "document_id")
                        ?? "";
                    var msgBody = ExtractPayloadString(n.Payload, "message")
                        ?? ExtractPayloadString(n.Payload, "reason")
                        ?? ExtractPayloadString(n.Payload, "error_message")
                        ?? ExtractPayloadString(n.Payload, "due_date")
                        ?? ExtractPayloadString(n.Payload, "planned_join_date")
                        ?? "";
                    var hasTask = n.Payload != null && n.Payload.ContainsKey("task_id");
                    var nType = (n.NotificationType ?? "").Trim().ToLowerInvariant();
                    var targetMod = hasTask ? OaModule.Tasks
                        : nType == "oa_onboarding_approval" ? OaModule.Approve
                        : nType is "oa_onboarding_arrival" or "oa_contract_expiring" or "oa_probation_review" or "oa_onboarding_welcome" ? OaModule.People
                        : OaModule.Inbox;

                    var category = nType.Contains("sync") || title.Contains("同步") ? "同步异常"
                        : targetMod == OaModule.Approve ? "审批待办"
                        : targetMod == OaModule.People ? "人事提醒"
                        : targetMod == OaModule.Tasks ? "任务协作"
                        : "系统通知";

                    var summaryParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(taskNo)) summaryParts.Add(taskNo);
                    if (!string.IsNullOrWhiteSpace(msgBody) && !string.Equals(msgBody, taskNo, StringComparison.OrdinalIgnoreCase))
                        summaryParts.Add(msgBody);

                    var priority = NotificationHelper.InferPriority("main", n.NotificationType, title, msgBody, !n.IsRead);
                    list.Add(new NotificationItem
                    {
                        Id = $"main-{n.Id}",
                        BackendId = n.Id,
                        SourceKind = "main",
                        NotificationType = n.NotificationType ?? "",
                        Priority = priority,
                        Category = category,
                        ReferenceCode = taskNo,
                        Title = string.IsNullOrWhiteSpace(title) ? "工作台通知" : title,
                        Subtitle = summaryParts.Count > 0 ? string.Join(" · ", summaryParts) : category,
                        DetailSummary = !string.IsNullOrWhiteSpace(msgBody) ? msgBody : (string.IsNullOrWhiteSpace(taskNo) ? title : $"关联单号：{taskNo}"),
                        State = n.IsRead ? "已读" : "未读",
                        CreatedAt = n.CreatedAt,
                        TargetModule = targetMod,
                        TargetTaskIndex = 0,
                        IsRead = n.IsRead
                    });
                }
            }

            if (oaTask.Result?.Items != null)
            {
                foreach (var fn in oaTask.Result.Items)
                {
                    var docId = fn.Payload?.DocumentId ?? "";
                    var finTitle = string.IsNullOrWhiteSpace(fn.Payload?.Title) ? "审批动态" : fn.Payload!.Title;
                    var finCreated = NotificationHelper.ParseTimestamp(fn.CreatedAt);
                    var priority = NotificationHelper.InferPriority("finance", "approval", finTitle, docId, fn.Unread);
                    list.Add(new NotificationItem
                    {
                        Id = $"fin-{fn.Id}",
                        BackendId = fn.Id,
                        SourceKind = "finance",
                        NotificationType = "finance_approval",
                        Priority = priority,
                        Category = "审批待办",
                        ReferenceCode = docId,
                        Title = finTitle,
                        Subtitle = string.IsNullOrWhiteSpace(docId) ? "财务/流程审批动态" : $"单号 {docId}",
                        DetailSummary = string.IsNullOrWhiteSpace(docId) ? finTitle : $"审批单据 {docId}：{finTitle}",
                        State = fn.Unread ? "待审批" : "已读",
                        CreatedAt = finCreated,
                        TargetModule = OaModule.Approve,
                        TargetTaskIndex = 0,
                        IsRead = !fn.Unread
                    });
                }
            }

            if (wbTask.Result?.Data != null)
            {
                foreach (var wn in wbTask.Result.Data)
                {
                    var isSettle = wn.NotificationType.Contains("settlement", StringComparison.OrdinalIgnoreCase)
                        || wn.NotificationType.Contains("supplement", StringComparison.OrdinalIgnoreCase)
                        || wn.NotificationType.Contains("price", StringComparison.OrdinalIgnoreCase);
                    var msg = "";
                    var refCode = "";
                    if (wn.Payload is { ValueKind: JsonValueKind.Object } pl)
                    {
                        if (pl.TryGetProperty("message", out var mProp) && mProp.ValueKind == JsonValueKind.String)
                            msg = mProp.GetString() ?? "";
                        if (pl.TryGetProperty("batch_no", out var bProp) && bProp.ValueKind == JsonValueKind.String)
                            refCode = bProp.GetString() ?? "";
                        else if (pl.TryGetProperty("business_month", out var bmProp) && bmProp.ValueKind == JsonValueKind.String)
                            refCode = bmProp.GetString() ?? "";
                        else if (pl.TryGetProperty("submission_no", out var sProp) && sProp.ValueKind == JsonValueKind.String)
                            refCode = sProp.GetString() ?? "";
                    }
                    var wbTitle = MapEventTypeLabel(wn.NotificationType);
                    var created = NotificationHelper.ParseTimestamp(wn.CreatedAt);
                    var priority = NotificationHelper.InferPriority("workbench", wn.NotificationType, wbTitle, msg, !wn.IsRead);
                    var subParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(refCode)) subParts.Add(refCode);
                    if (!string.IsNullOrWhiteSpace(msg)) subParts.Add(msg);

                    list.Add(new NotificationItem
                    {
                        Id = $"wb-{wn.Id}",
                        BackendId = wn.Id,
                        SourceKind = "workbench",
                        NotificationType = wn.NotificationType,
                        Priority = priority,
                        Category = isSettle ? "计件结算" : "资产工作台",
                        ReferenceCode = refCode,
                        Title = wbTitle,
                        Subtitle = subParts.Count > 0 ? string.Join(" · ", subParts) : (isSettle ? "计件结算动态" : "资产工作台动态"),
                        DetailSummary = !string.IsNullOrWhiteSpace(msg) ? msg : (string.IsNullOrWhiteSpace(refCode) ? wbTitle : $"{wbTitle}（{refCode}）"),
                        State = wn.IsRead ? "已读" : "未读",
                        CreatedAt = created,
                        TargetModule = isSettle ? OaModule.Settle : OaModule.Assets,
                        TargetTaskIndex = 0,
                        IsRead = wn.IsRead
                    });
                }
            }

            var sorted = NotificationHelper.SortNotifications(list, InboxSortMode);
            _moduleLastLoaded[OaModule.Inbox] = DateTimeOffset.UtcNow;

            RunOnUi(() =>
            {
                var currentUnreadIds = sorted.Where(n => !n.IsRead).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
                var newlyArrived = _hasInitialNotificationSnapshot
                    ? sorted.FirstOrDefault(n => !n.IsRead && !_knownUnreadNotificationIds.Contains(n.Id))
                    : null;
                var hadMoreUnread = _hasInitialNotificationSnapshot && currentUnreadIds.Count > _knownUnreadNotificationIds.Count;
                _knownUnreadNotificationIds = currentUnreadIds;
                _hasInitialNotificationSnapshot = true;

                Notifications = sorted;
                _moduleBanners[OaModule.Inbox] = sorted.Count == 0
                    ? new ModuleStatusBanner(ModuleAccessState.Empty, "暂无新通知", "有新单据或任务动态后会第一时间同步。")
                    : new ModuleStatusBanner(ModuleAccessState.Ready, "");
                BadgeCountChanged?.Invoke(UnreadNotificationCount);
                ModuleDataChanged?.Invoke(OaModule.Inbox);
                ChromeChanged?.Invoke();

                if (newlyArrived != null || hadMoreUnread)
                {
                    NewNotificationArrived?.Invoke(newlyArrived);
                    if (newlyArrived != null && Settings.SystemNotificationsEnabled)
                        SystemNotificationRequested?.Invoke($"[{NotificationHelper.PriorityLabel(newlyArrived.Priority)}] {newlyArrived.Title}", newlyArrived.Subtitle);
                }
            });
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshLiveNotifications", ex);
            SetModuleErrorBanner(OaModule.Inbox, ex);
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Inbox] = 0;
        }
    }

    private void SetModuleErrorBanner(OaModule module, YongboApiException ex)
    {
        var state = ex.IsForbidden ? ModuleAccessState.Restricted : ModuleAccessState.Error;
        var title = ex.IsForbidden ? "当前账号无此模块访问权限" : "数据加载失败";
        SetModuleBanner(module, new ModuleStatusBanner(state, title, ex.UserFriendlyMessage, ex.TraceId));
    }

    private void SetModuleBanner(OaModule module, ModuleStatusBanner banner)
    {
        RunOnUi(() =>
        {
            _moduleBanners[module] = banner;
            ModuleDataChanged?.Invoke(module);
        });
    }

    private static async Task<T?> SafeCallAsync<T>(Func<Task<T>> call) where T : class?
    {
        try { return await call().ConfigureAwait(false); }
        catch (Exception ex) { CrashLogger.Log("WorkspaceStore.SafeCall", ex); return null; }
    }

    private static async Task<JsonElement?> SafeCallAsync(Func<Task<JsonElement?>> call)
    {
        try { return await call().ConfigureAwait(false); }
        catch { return null; }
    }

    // ==================== 核心交互与业务写入 ====================

    public List<ThreadMessage> GetThread(string taskId)
    {
        if (!Threads.TryGetValue(taskId, out var list))
        {
            list =
            [
                new ThreadMessage
                {
                    Kind = MessageKind.Version,
                    Author = "系统",
                    Role = "同步中",
                    Text = "正在加载任务流转与事件记录...",
                    Anchor = "加载中",
                    Time = ""
                }
            ];
            Threads[taskId] = list;
        }
        return list;
    }

    public string GetTabDisplayTitle(WorkspaceTab tab)
    {
        if (tab.Key.StartsWith("tasks:", StringComparison.Ordinal) && tab.TaskIndex >= 0 && tab.TaskIndex < Tasks.Count)
            return Tasks[tab.TaskIndex].Title;
        return OaModuleCatalog.Get(tab.Module).Title;
    }

    public void OpenModule(OaModule module)
    {
        if (!IsLiveConnected) return;
        var key = OaModuleCatalog.Get(module).Key;
        OpenTab(module, key, 0);
        _ = EnsureModuleLoadedAsync(module);
        if (module == OaModule.Tasks && Tasks.Count > 0)
        {
            var idx = Math.Clamp(ActiveTab.TaskIndex, 0, Tasks.Count - 1);
            if (!Tasks[idx].DetailLoaded)
                _ = LoadLiveTaskDetailAsync(Tasks[idx]);
        }
    }

    public void OpenTaskTab(int taskIndex)
    {
        if (!IsLiveConnected) return;
        if (Tasks.Count == 0) { OpenModule(OaModule.Tasks); return; }
        var idx = Math.Clamp(taskIndex, 0, Math.Max(0, Tasks.Count - 1));
        var key = $"tasks:{idx}";
        OpenTab(OaModule.Tasks, key, idx);
        ActiveTab.Section = "讨论";
        _ = LoadLiveTaskDetailAsync(Tasks[idx]);
    }

    public void OpenBill(string billId)
    {
        SelectedBillId = billId;
        OpenModule(OaModule.Approve);
        BillSelectionChanged?.Invoke();
    }

    public void OpenTab(OaModule module, string key, int taskIndex)
    {
        var existing = Tabs.FirstOrDefault(t => t.Key == key);
        if (existing == null)
        {
            Tabs.Add(new WorkspaceTab
            {
                Key = key,
                Module = module,
                TaskIndex = taskIndex,
                Section = "讨论",
                Filter = "全部",
                SelectedSpecIndex = 0
            });
        }
        ActiveTabKey = key;
        IsPaletteOpen = false;
        IsGuideOpen = false;
        IsShortcutsOpen = false;
        IsProfileOpen = false;
        TabsChanged?.Invoke();
    }

    public void SwitchToTab(string key)
    {
        var tab = Tabs.FirstOrDefault(t => t.Key == key);
        if (tab != null)
        {
            ActiveTabKey = key;
            TabsChanged?.Invoke();
            _ = EnsureModuleLoadedAsync(tab.Module);
        }
    }

    public void SwitchAdjacentTab(int delta)
    {
        if (Tabs.Count <= 1) return;
        var idx = Tabs.FindIndex(t => t.Key == ActiveTabKey);
        if (idx < 0) idx = 0;
        var next = (idx + delta + Tabs.Count) % Tabs.Count;
        ActiveTabKey = Tabs[next].Key;
        TabsChanged?.Invoke();
        _ = EnsureModuleLoadedAsync(Tabs[next].Module);
    }

    public void CloseTab(string key)
    {
        if (Tabs.Count <= 1) return;
        var idx = Tabs.FindIndex(t => t.Key == key);
        if (idx < 0) return;
        Tabs.RemoveAt(idx);
        if (ActiveTabKey == key)
            ActiveTabKey = Tabs[Math.Max(0, idx - 1)].Key;
        TabsChanged?.Invoke();
    }

    public void CloseActiveTab() => CloseTab(ActiveTabKey);

    public void CloseOtherTabs(string keepKey)
    {
        var keep = Tabs.FirstOrDefault(t => t.Key == keepKey);
        if (keep == null) return;
        Tabs.Clear();
        Tabs.Add(keep);
        ActiveTabKey = keep.Key;
        TabsChanged?.Invoke();
    }

    public void SelectTaskInQueue(int taskIndex)
    {
        if (taskIndex < 0 || taskIndex >= Tasks.Count) return;
        var tab = ActiveTab;
        if (tab.TaskIndex == taskIndex) return;
        tab.TaskIndex = taskIndex;
        TaskSelectionChanged?.Invoke();
        _ = LoadLiveTaskDetailAsync(Tasks[taskIndex]);
    }

    public void SetQueueFilter(string filter)
    {
        if (ActiveTab.Filter == filter) return;
        ActiveTab.Filter = filter;
        ActiveTab.TaskIndex = 0;
        ModuleDataChanged?.Invoke(OaModule.Tasks);
        _ = RefreshLiveTasksAsync();
    }

    public void SetQueueSort(string sort)
    {
        var normalized = TaskSortCatalog.Normalize(sort);
        if (TaskSortCatalog.Normalize(ActiveTab.TaskSort) == normalized) return;
        ActiveTab.TaskSort = normalized;
        ActiveTab.TaskIndex = 0;
        ModuleDataChanged?.Invoke(OaModule.Tasks);
        _ = RefreshLiveTasksAsync();
    }

    public void SetTaskSection(string section)
    {
        if (ActiveTab.Section == section) return;
        ActiveTab.Section = section;
        TaskSelectionChanged?.Invoke();
    }

    public void PostTaskNote(string rawText)
    {
        var text = rawText.Trim();
        if (string.IsNullOrEmpty(text))
        {
            ShowToast("请先填写审稿说明或退回原因", "warn");
            return;
        }
        if (Tasks.Count == 0) return;
        var tab = ActiveTab;
        var task = Tasks[Math.Clamp(tab.TaskIndex, 0, Tasks.Count - 1)];
        GetThread(task.Id).Add(new ThreadMessage
        {
            Kind = MessageKind.Note,
            Author = Settings.CurrentUserName,
            Role = "待提交退回原因",
            Text = text,
            Anchor = $"v{task.Version}",
            Time = "刚刚"
        });
        TaskDetailUpdated?.Invoke(task.Id);
        ShowToast("已记入备注，点击「退回重做」将同步提交至服务端", "checkmark");
    }

    public void SubmitNextVersion(string taskId)
    {
        ShowToast("请先在「设计资产」完成本地目录上传，再通过资源组交稿", "info");
        OpenModule(OaModule.Assets);
    }

    public void ReviewTask(string taskId, bool pass)
    {
        if (Tasks.Count == 0 || !IsLiveConnected) return;
        var task = Tasks.FirstOrDefault(x => x.Id == taskId) ?? Tasks[Math.Clamp(ActiveTab.TaskIndex, 0, Tasks.Count - 1)];
        _ = ReviewTaskLiveAsync(task, pass);
    }

    private async Task ReviewTaskLiveAsync(DesignTask task, bool pass)
    {
        if (task.BackendId <= 0) { ShowToast("当前任务缺少服务端编号", "warn"); return; }

        try
        {
            if (!pass)
            {
                var reason = ActiveTab.DraftNote.Trim();
                if (string.IsNullOrEmpty(reason)) reason = "退回修改，请按审稿要求调整后重新交稿。";
                await Api.Tasks.ReturnTaskToDesignAsync(task.BackendId, task.WorkflowRevision, reason).ConfigureAwait(false);
                RunOnUi(() => { ActiveTab.DraftNote = ""; ShowToast("已退回设计重做", "warn"); });
                await RefreshLiveTasksAsync().ConfigureAwait(false);
                return;
            }

            if (task.ResourceGroupId is null || task.FinalTaskAssetIds.Count == 0)
            {
                RunOnUi(() => ShowToast("审核定稿需先挂接资源组最终稿文件", "warn"));
                return;
            }

            var groups = new List<SubmitResourceGroupInputDto>
            {
                new()
                {
                    GroupId = task.ResourceGroupId.Value,
                    ExpectedGroupLockVersion = task.GroupLockVersion,
                    Mode = string.IsNullOrWhiteSpace(task.GroupMode) ? "single" : task.GroupMode,
                    SourceTaskAssetId = task.SourceTaskAssetId,
                    FinalTaskAssetIds = task.FinalTaskAssetIds
                }
            };
            await Api.Tasks.ApproveTaskAuditAsync(task.BackendId, task.WorkflowRevision, groups).ConfigureAwait(false);
            RunOnUi(() => ShowToast("审核通过并已定稿", "checkmark"));
            await RefreshLiveTasksAsync().ConfigureAwait(false);
        }
        catch (YongboApiException ex)
        {
            RunOnUi(() => ShowToast(ex.UserFriendlyMessage, "warn"));
            if (ex.IsConflict) await LoadLiveTaskDetailAsync(task).ConfigureAwait(false);
        }
    }

    public void DecideBill(string billId, bool approve, string? customComment = null)
    {
        var bill = Bills.FirstOrDefault(b => b.Id == billId);
        if (bill == null || !IsLiveConnected) return;
        if (!approve && string.IsNullOrWhiteSpace(customComment))
        {
            ShowToast("请先填写退回理由", "warn");
            return;
        }
        _ = DecideBillLiveAsync(bill, approve, customComment);
    }

    private async Task DecideBillLiveAsync(ApprovalBill bill, bool approve, string? customComment)
    {
        try
        {
            var latest = await Api.Finance.GetDocumentAsync(bill.Id).ConfigureAwait(false);
            var req = new OaFinanceDecisionRequestDto
            {
                Decision = approve ? "approve" : "return",
                Comment = string.IsNullOrWhiteSpace(customComment) ? (approve ? "审批通过" : "退回修改") : customComment.Trim(),
                Current = latest?.Current ?? bill.DocumentCurrent,
                Version = latest?.Version ?? bill.DocumentVersion
            };
            await Api.Finance.DecideDocumentAsync(bill.Id, req).ConfigureAwait(false);
            RunOnUi(() => ShowToast(approve ? "已审批通过" : "已退回申请单", approve ? "checkmark" : "warn"));
            await RefreshLiveFinanceAsync().ConfigureAwait(false);
        }
        catch (YongboApiException ex)
        {
            RunOnUi(() => ShowToast(ex.UserFriendlyMessage, "warn"));
            if (ex.IsConflict) await RefreshLiveFinanceAsync().ConfigureAwait(false);
        }
    }

    public void RequestLocalFolderPick() => LocalFolderPickRequested?.Invoke();

    public void AddLocalFilesToUploadQueue(string folderName, IReadOnlyList<(string Name, long SizeBytes, string FullPath)> files)
    {
        var candidates = files.Select(f => new LocalUploadCandidate(
            f.Name,
            DriveUploadPlanner.NormalizeRelativePath(string.IsNullOrWhiteSpace(folderName) ? f.Name : $"{folderName}/{f.Name}"),
            f.SizeBytes,
            f.FullPath,
            !string.IsNullOrWhiteSpace(folderName))).ToList();
        QueueLocalCandidatesForUploadAndSubmit(folderName, candidates);
    }

    private void CancelAllLiveUploads()
    {
        foreach (var kv in _activeUploadCts) { try { kv.Value.Cancel(); } catch { } }
        _activeUploadCts.Clear();
    }

    public void RetryFailedUploads()
    {
        var failed = Uploads.Where(u => u.State == "失败").ToList();
        if (failed.Count == 0) { ShowToast("没有失败项", "info"); return; }

        // 若已有 UploadSessionId 仅提交单失败，直接补提；否则重新上传并提交
        var needReupload = failed.Where(u => string.IsNullOrWhiteSpace(u.UploadSessionId)).ToList();
        var readyToSubmit = failed.Where(u => !string.IsNullOrWhiteSpace(u.UploadSessionId)).ToList();

        foreach (var u in failed) { u.State = "上传中"; u.Progress = 2; u.ErrorMessage = null; }
        UploadsTicked?.Invoke();
        ShowToast($"正在重试 {failed.Count} 个失败文件", "refresh");

        if (needReupload.Count > 0)
        {
            _ = ExecuteUploadBatchAndSubmitAsync(
                needReupload,
                DriveUploadPlanner.CurrentBusinessMonth(),
                AssetsUploadDifficultyClass,
                AssetsUploadOrderNo,
                AssetsUploadNotes);
        }
        if (readyToSubmit.Count > 0)
        {
            var sessions = readyToSubmit.Select(u => new UploadedSessionItem(u.Id, u.RelativePath, u.UploadSessionId, u.UploadBatchId, u.UploadBatchId)).ToList();
            _ = FinalizeSubmissionForSessionsAsync(readyToSubmit, sessions, DriveUploadPlanner.CurrentBusinessMonth(), AssetsUploadDifficultyClass, AssetsUploadOrderNo, AssetsUploadNotes, monthRolloverAck: false);
        }
    }

    public void ClearCompletedUploads()
    {
        var removed = Uploads.RemoveAll(u => u.State == "完成");
        if (removed > 0)
        {
            UploadsTicked?.Invoke();
            ChromeChanged?.Invoke();
            ShowToast($"已清理 {removed} 个已完成记录", "checkmark");
        }
    }

    public void MarkNotificationRead(NotificationItem item)
    {
        if (item.IsRead) return;
        item.IsRead = true;
        item.State = "已读";
        _knownUnreadNotificationIds.Remove(item.Id);
        BadgeCountChanged?.Invoke(UnreadNotificationCount);
        ModuleDataChanged?.Invoke(OaModule.Inbox);
        ChromeChanged?.Invoke();
        if (IsLiveConnected && item.BackendId > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (item.SourceKind == "finance") await Api.Finance.MarkNotificationReadAsync(item.BackendId).ConfigureAwait(false);
                    else if (item.SourceKind == "workbench") await Api.WorkbenchAdmin.MarkNotificationReadAsync(item.BackendId).ConfigureAwait(false);
                    else await Api.Notifications.MarkMainNotificationReadAsync(item.BackendId).ConfigureAwait(false);
                }
                catch { }
            });
        }
    }

    public void MarkNotificationUnreadLocal(NotificationItem item)
    {
        item.IsRead = false;
        item.State = item.SourceKind == "finance" ? "待审批" : "未读";
        _knownUnreadNotificationIds.Add(item.Id);
        BadgeCountChanged?.Invoke(UnreadNotificationCount);
        ModuleDataChanged?.Invoke(OaModule.Inbox);
        ChromeChanged?.Invoke();
    }

    public void NavigateToNotificationTarget(NotificationItem item)
    {
        MarkNotificationRead(item);
        if (item.TargetModule == OaModule.Tasks) OpenTaskTab(item.TargetTaskIndex);
        else if (item.TargetModule != OaModule.Inbox) OpenModule(item.TargetModule);
    }

    public void OpenNotification(NotificationItem item)
    {
        NavigateToNotificationTarget(item);
    }

    public void MarkAllNotificationsRead()
    {
        var count = 0;
        foreach (var n in Notifications) { if (!n.IsRead) { n.IsRead = true; n.State = "已读"; count++; } }
        if (count > 0)
        {
            _ = Task.Run(async () =>
            {
                try { await Api.Notifications.MarkAllMainNotificationsReadAsync().ConfigureAwait(false); } catch { }
                if (HasWorkbenchAccess)
                    try { await Api.WorkbenchAdmin.MarkAllNotificationsReadAsync().ConfigureAwait(false); } catch { }
            });
            BadgeCountChanged?.Invoke(UnreadNotificationCount);
            ModuleDataChanged?.Invoke(OaModule.Inbox);
            ChromeChanged?.Invoke();
            ShowToast("通知已全部标为已读", "checkmark");
        }
    }

    public void OpenPalette()
    {
        if (!IsLiveConnected) return;
        PaletteQuery = "";
        PaletteIndex = 0;
        IsGuideOpen = false;
        IsShortcutsOpen = false;
        IsLoginOpen = false;
        IsProfileOpen = false;
        IsPaletteOpen = true;
    }

    public void ClosePalette() => IsPaletteOpen = false;

    public void OpenLightbox(int taskIndex, int variantIndex)
    {
        if (Tasks.Count == 0) return;
        Lightbox = new LightboxState(Math.Clamp(taskIndex, 0, Tasks.Count - 1), variantIndex % 2);
    }

    public void CloseLightbox() => Lightbox = null;

    public void ToggleSidebar()
    {
        if (!IsLiveConnected) return;
        if (IsFocusMode) { IsFocusMode = false; IsSidebarHidden = false; return; }
        IsSidebarHidden = !IsSidebarHidden;
    }

    public void ToggleFocusMode()
    {
        if (!IsLiveConnected) return;
        IsFocusMode = !IsFocusMode;
    }

    public void OpenSettings(SettingsTab tab = SettingsTab.Appearance) => OpenSettingsRequested?.Invoke(tab);

    public void ShowToast(string text, string icon = "checkmark")
    {
        RunOnUi(() =>
        {
            _toastCts?.Cancel();
            var cts = new CancellationTokenSource();
            _toastCts = cts;
            Toast = new ToastNotice(text, icon);
            _ = Task.Delay(2600, cts.Token).ContinueWith(_ =>
            {
                if (!cts.IsCancellationRequested)
                    RunOnUi(() => Toast = null);
            });
        });
    }

    public List<PaletteItem> BuildPaletteItems()
    {
        var q = PaletteQuery.Trim();
        var items = new List<PaletteItem>();

        foreach (var mod in OaModuleCatalog.All)
        {
            if (string.IsNullOrEmpty(q) || mod.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || mod.Group.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                var captured = mod.Module;
                items.Add(new PaletteItem("页面", mod.Title, string.IsNullOrEmpty(mod.Group) ? "首页" : mod.Group, mod.Icon, null, () => OpenModule(captured)));
            }
        }

        if (!string.IsNullOrEmpty(q))
        {
            if (Api.Transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
            {
                var trimmedQ = q.Trim();
                if (trimmedQ.Length is >= 5 and <= 10 && trimmedQ.All(char.IsDigit) && !ScmPoAdminForbidden)
                {
                    items.Add(new PaletteItem("采购单", $"查采购单 PO #{trimmedQ}", "直达供应链 360° 采购单中心并展开单头、商品明细与进出仓核销", "box", null, () => { ClosePalette(); OpenScmPurchaseOrder(trimmedQ); }));
                }
                items.Add(new PaletteItem("全链路订单", $"在订单全链路搜索「{trimmedQ}」", "按订单号 / 原子 SKU / 商品名穿透订单库存与采购单", "list", null, () => { ClosePalette(); OpenOrdersScmChain(query: trimmedQ); }));
                items.Add(new PaletteItem("供应链 360°", $"在供应链 360° 搜索「{trimmedQ}」", "查询 SKU 11 仓实时库存、跨仓调拨、在途 PO 与历史入库价", "box", null, () => { ClosePalette(); OpenScmWithFilter(tag: "", query: trimmedQ, tab: ScmCompanyScopeForbidden ? "shop" : "skus", autoSelectSku: true); }));
            }

            foreach (var s in _shops)
            {
                if (s.ShopName.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Platform.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    var sid = s.ShopId;
                    items.Add(new PaletteItem("店铺", s.ShopName, $"切换店铺范围 · {s.Platform}", "list", null, () => { ClosePalette(); OpenShopOrders(sid); }));
                }
            }
            foreach (var b in Bills)
            {
                if (b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Id.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Applicant.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    var bid = b.Id;
                    items.Add(new PaletteItem("审批单据", b.Title, $"{b.Id} · {b.Applicant} · ¥{b.Amount}", "check", null, () => { ClosePalette(); OpenBill(bid); }));
                }
            }
            foreach (var p in _livePeople)
            {
                if (p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Department.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new PaletteItem("同事", p.Name, $"{p.Department} · {p.Role}", "people", null, () => { ClosePalette(); OpenPerson(p.BackendId); }));
                }
            }
        }

        for (var i = 0; i < Tasks.Count; i++)
        {
            var d = Tasks[i];
            if (string.IsNullOrEmpty(q)
                || d.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || d.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                || d.Assignee.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                var capturedIdx = i;
                items.Add(new PaletteItem("设计任务", d.Title, $"{d.Id} · {d.Assignee} · {d.State}", "todo", null, () => OpenTaskTab(capturedIdx)));
            }
        }

        var commands = new List<(string Title, string Sub, string Icon, string? Sc, Action Act)>
        {
            ("打开个人中心", "查看个人资料、权限与账号管理", "people", null, () => { ClosePalette(); OpenProfile(); }),
            ("刷新当前页面", "重新拉取最新业务数据", "refresh", null, () => { ClosePalette(); _ = RefreshActiveModuleAsync(); ShowToast("正在刷新当前页面...", "refresh"); }),
            ("切换专注模式", "仅保留当前主视图", "focus", "Ctrl+Shift+F", () => { ClosePalette(); ToggleFocusMode(); }),
            ("显示 / 隐藏左侧导航栏", "扩展工作区宽度", "panel", "Ctrl+Shift+B", () => { ClosePalette(); ToggleSidebar(); }),
            ("打开偏好设置", "点睛色、皮肤、字体与通知", "gear", "Ctrl+,", () => { ClosePalette(); OpenSettings(SettingsTab.Appearance); }),
            ("退出登录", "安全退出当前会话", "logout", null, () => { ClosePalette(); _ = LogoutAsync(); })
        };

        foreach (var c in commands)
        {
            if (string.IsNullOrEmpty(q) || c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Sub.Contains(q, StringComparison.OrdinalIgnoreCase))
                items.Add(new PaletteItem("快捷操作", c.Title, c.Sub, c.Icon, c.Sc, c.Act));
        }

        return items;
    }

    public static string FormatBytes(long bytes) => ApiValueHelpers.FormatBytes(bytes);

    // ==================== 契约字段映射辅助 ====================

    private static List<OaDataAlertRecord> ParseDataAlerts(JsonElement? el)
    {
        var list = new List<OaDataAlertRecord>();
        if (!el.HasValue) return list;
        try
        {
            JsonElement arr = el.Value;
            if (arr.ValueKind == JsonValueKind.Object)
            {
                if (arr.TryGetProperty("items", out var it)) arr = it;
                else if (arr.TryGetProperty("alerts", out var al)) arr = al;
                else if (arr.TryGetProperty("rows", out var rw)) arr = rw;
            }
            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray().Take(8))
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var kind = TryProp(item, "kind") ?? "";
                    var title = TryProp(item, "title") ?? TryProp(item, "name") ?? TryProp(item, "shop_name") ?? TryProp(item, "code") ?? "数据异常提示";
                    var detail = TryProp(item, "message") ?? TryProp(item, "detail") ?? TryProp(item, "reason") ?? "";
                    if (string.Equals(kind, "scm_daily_brief", StringComparison.OrdinalIgnoreCase) &&
                        string.IsNullOrWhiteSpace(detail) &&
                        item.TryGetProperty("details", out var detailsEl) &&
                        detailsEl.ValueKind == JsonValueKind.Object)
                    {
                        var briefParts = new List<string>();
                        if (detailsEl.TryGetProperty("top_transfers", out var tr) && tr.ValueKind == JsonValueKind.Array && tr.GetArrayLength() > 0)
                            briefParts.Add($"可优先调拨 {tr.GetArrayLength()} 款");
                        if (detailsEl.TryGetProperty("top_bottlenecks", out var bn) && bn.ValueKind == JsonValueKind.Array && bn.GetArrayLength() > 0)
                            briefParts.Add($"材料包瓶颈 {bn.GetArrayLength()} 款");
                        if (detailsEl.TryGetProperty("top_stockouts", out var so) && so.ValueKind == JsonValueKind.Array && so.GetArrayLength() > 0)
                            briefParts.Add($"紧急缺货 {so.GetArrayLength()} 款");
                        if (briefParts.Count > 0) detail = string.Join(" · ", briefParts);
                        if (title == "数据异常提示") title = "供应链 360° 每日简报";
                    }
                    var sev = TryProp(item, "severity") ?? TryProp(item, "level") ?? "warn";
                    list.Add(new OaDataAlertRecord(title, detail, sev));
                }
            }
        }
        catch { }
        return list;
    }

    private static string? TryProp(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string JsonStr(JsonElement? el)
    {
        if (!el.HasValue) return "";
        return el.Value.ValueKind switch
        {
            JsonValueKind.String => el.Value.GetString() ?? "",
            JsonValueKind.Number => el.Value.GetRawText(),
            _ => ""
        };
    }

    private static decimal JsonDec(JsonElement? el) => JsonNullableDec(el) ?? 0m;

    private static decimal? JsonNullableDec(JsonElement? el)
    {
        if (!el.HasValue) return null;
        if (el.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (el.Value.ValueKind == JsonValueKind.Number && el.Value.TryGetDecimal(out var d)) return d;
        if (el.Value.ValueKind == JsonValueKind.String)
        {
            var s = el.Value.GetString();
            if (string.IsNullOrWhiteSpace(s)) return null;
            return ApiValueHelpers.ParseDecimal(s);
        }
        return null;
    }

    private static long JsonLong(JsonElement? el)
    {
        if (!el.HasValue) return 0;
        if (el.Value.ValueKind == JsonValueKind.Number && el.Value.TryGetInt64(out var l)) return l;
        if (el.Value.ValueKind == JsonValueKind.String) return ApiValueHelpers.ParseLong(el.Value.GetString());
        return 0;
    }

    private static bool JsonBool(JsonElement? el, bool defaultVal = false)
    {
        if (!el.HasValue) return defaultVal;
        return el.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => el.Value.TryGetInt64(out var n) && n != 0,
            JsonValueKind.String => el.Value.GetString() is "1" or "true" or "True",
            _ => defaultVal
        };
    }

    private static string NormalizePlatform(string? platform) => (platform ?? "").Trim().ToLowerInvariant() switch
    {
        "tmall" or "天猫" => "天猫",
        "taobao" or "淘宝" => "淘宝",
        "pdd" or "pinduoduo" or "拼多多" => "拼多多",
        "douyin" or "doudian" or "抖店" or "抖音" => "抖店",
        "jd" or "jingdong" or "京东" => "京东",
        "xhs" or "xiaohongshu" or "小红书" => "小红书",
        "kuaishou" or "快手" => "快手",
        var s when !string.IsNullOrWhiteSpace(s) => platform!,
        _ => "平台"
    };

    private static string MapOrderStatus(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "paid" or "wait_ship" or "unshipped" or "pending_ship" => "待发货",
        "shipped" or "sent" or "delivering" => "已发货",
        "completed" or "finished" or "success" => "已完成",
        "refund" or "refunding" or "refunded" => "退款中",
        "cancelled" or "closed" => "已关闭",
        var s when !string.IsNullOrWhiteSpace(s) => status!,
        _ => "正常"
    };

    private static DesignTask MapTaskItem(TaskListItemDto dto)
    {
        var code = string.IsNullOrWhiteSpace(dto.TaskNo) ? $"TASK-{dto.Id}" : dto.TaskNo;
        var sku = !string.IsNullOrWhiteSpace(dto.SkuCode) ? dto.SkuCode : dto.PrimarySkuCode;
        var title = !string.IsNullOrWhiteSpace(dto.ProductNameSnapshot)
            ? dto.ProductNameSnapshot!
            : (!string.IsNullOrWhiteSpace(sku) ? sku! : code);
        var createdAt = ApiValueHelpers.NormalizeMistaggedUtcTimestamp(dto.CreatedAt, dto.UpdatedAt);
        var deadline = dto.DeadlineAt ?? dto.DueAt;
        return new DesignTask
        {
            Id = code,
            BackendId = dto.Id,
            Title = title,
            Shop = !string.IsNullOrWhiteSpace(dto.OwnerDepartment)
                ? dto.OwnerDepartment!
                : (!string.IsNullOrWhiteSpace(sku) ? sku! : "默认部门"),
            Assignee = !string.IsNullOrWhiteSpace(dto.DesignerName)
                ? dto.DesignerName!
                : (!string.IsNullOrWhiteSpace(dto.CurrentHandlerName) ? dto.CurrentHandlerName! : "待指派"),
            Version = 1,
            State = MapTaskStatus(dto.TaskStatus),
            RawStatus = dto.TaskStatus,
            SkuCode = sku ?? "",
            WorkflowRevision = dto.WorkflowRevision,
            AllowedActions = dto.AllowedActions ?? [],
            CreatedAt = createdAt,
            UpdatedAt = dto.UpdatedAt,
            DeadlineAt = deadline,
            CreatedLabel = FormatShortTime(createdAt),
            UpdatedLabel = FormatShortTime(dto.UpdatedAt),
            DueLabel = FormatShortTime(deadline)
        };
    }

    private static string ExtractEventSummary(TaskEventDto e)
    {
        var reason = ExtractPayloadString(e.Payload, "reason")
            ?? ExtractPayloadString(e.Payload, "comment")
            ?? ExtractPayloadString(e.Payload, "summary")
            ?? ExtractPayloadString(e.Payload, "message");
        if (!string.IsNullOrWhiteSpace(reason))
            return reason!;

        var parts = new List<string>();
        var fileName = ExtractPayloadString(e.Payload, "file_name") ?? ExtractPayloadString(e.Payload, "filename");
        if (!string.IsNullOrWhiteSpace(fileName)) parts.Add($"文件：{fileName}");

        var designer = ExtractPayloadString(e.Payload, "designer_name") ?? ExtractPayloadString(e.Payload, "assignee_name");
        if (!string.IsNullOrWhiteSpace(designer)) parts.Add($"负责人：{designer}");

        var sku = ExtractPayloadString(e.Payload, "sku_code");
        if (!string.IsNullOrWhiteSpace(sku)) parts.Add($"SKU：{sku}");

        var count = ExtractPayloadString(e.Payload, "count") ?? ExtractPayloadString(e.Payload, "item_count") ?? ExtractPayloadString(e.Payload, "batch_item_count");
        if (!string.IsNullOrWhiteSpace(count)) parts.Add($"共 {count} 项");

        var toStatus = ExtractPayloadString(e.Payload, "to_status") ?? ExtractPayloadString(e.Payload, "task_status");
        if (!string.IsNullOrWhiteSpace(toStatus)) parts.Add($"状态更新为「{MapTaskStatus(toStatus!)}」");

        if (parts.Count > 0)
            return string.Join(" · ", parts);

        // 当服务端未附带补充说明时返回空字符串，前端仅展示操作人 + 中文动作标签，避免重复两遍
        return "";
    }

    public static string MapEventTypeLabel(string? eventType, string? title = null)
    {
        var key = (eventType ?? "").Trim().ToLowerInvariant().Replace('-', '_');
        var mapped = key switch
        {
            "task.created" or "task_created" or "created" => "创建了任务",
            "task.assigned" or "task_assigned" or "assigned" => "指派了负责人",
            "task.reassigned" or "task_reassigned" => "调整了负责人",
            "task.assigned_to_me" or "task_assigned_to_me" => "新设计任务指派给你",
            "task.claimed" or "task_claimed" or "claimed" or "module.claimed" => "领取了任务",
            "task.batch_items_created" or "task_batch_items_created" => "批量创建子项",
            "task.reference.asset.formalized" or "task_reference_asset_formalized" or "task.reference.asset.finalized" or "task_reference_asset_finalized" => "归档了参考图素材",
            "task.reference.asset.uploaded" or "task_reference_asset_uploaded" => "上传了参考图素材",
            "task.asset.uploaded" or "task_asset_uploaded" or "asset.uploaded" => "上传了设计稿文件",
            "task.asset.deleted" or "task_asset_deleted" => "移除了任务文件",
            "task.design.submitted" or "design_submitted" or "submitted" or "task.submitted" => "提交了设计稿待审",
            "task.audit.approved" or "audit_approved" or "approved" or "task.approved" => "审核通过并定稿",
            "task.audit.returned" or "audit_returned" or "task.audit.returned_to_design" or "returned" or "return_to_design" or "task.returned" => "审核退回修改",
            "task.reopened" or "task_reopened" or "reopened" => "重新打开了任务",
            "task.completed" or "task_completed" or "completed" or "task.closed" or "task_closed" => "完成了任务",
            "task.cancelled" or "task_cancelled" or "cancelled" => "取消了任务",
            "task.updated" or "task_updated" => "更新了任务信息",
            "task.status_changed" or "task_status_changed" => "变更了任务状态",
            "task.filing.triggered" or "task_filing_triggered" => "资料已安排同步到 ERP",
            "task.sku_sync_failed" or "task_sku_sync_failed" => "SKU 同步失败提醒",
            "task.sku_synced" or "task_sku_synced" => "SKU 信息同步完成",
            "task.handover" or "task_handover" => "发起了任务交接",
            "task.deadline_updated" or "task_deadline_updated" => "调整了截止时间",
            "task.comment_added" or "task_comment_added" or "comment.created" => "发表了评论",
            "finance.todo" or "finance_todo" => "有新的费用审批待处理",
            "finance.approved" or "finance_approved" => "费用审批已通过",
            "finance.returned" or "finance_returned" => "费用审批已退回",
            "oa_onboarding_approval" => "有新的员工入职单待你审批",
            "oa_onboarding_arrival" => "明日有新员工计划报到，请做好入职准备",
            "oa_onboarding_welcome" => "欢迎加入永箔工作台",
            "oa_contract_expiring" => "员工劳动合同即将到期提醒",
            "oa_probation_review" => "员工试用期转正评估提醒",
            _ when key.Contains("cost") => "更新了成本信息",
            _ when key.Contains("filing") => "触发了 ERP 建档同步",
            _ when key.Contains("sku_sync_failed") => "SKU 同步失败提醒",
            _ when key.Contains("sku_sync") => "同步了 SKU 信息",
            _ when key.Contains("reference") && (key.Contains("formaliz") || key.Contains("finaliz")) => "归档了参考图素材",
            _ when key.Contains("batch") && key.Contains("created") => "批量创建子项",
            _ when key.Contains("assign") => "指派了负责人",
            _ when key.Contains("submit") => "提交了设计稿",
            _ when key.Contains("approv") => "审核通过",
            _ when key.Contains("return") => "审核退回",
            _ when key.Contains("upload") => "上传了文件",
            _ when key.Contains("create") => "创建了记录",
            _ => ""
        };
        if (!string.IsNullOrEmpty(mapped)) return mapped;
        var cleanTitle = (title ?? "").Trim();
        if (!string.IsNullOrEmpty(cleanTitle) && !cleanTitle.Contains('.') && !string.Equals(cleanTitle, eventType, StringComparison.OrdinalIgnoreCase))
            return cleanTitle;
        return "状态流转更新";
    }

    public static string MapRoleName(string role) => (role ?? "").Trim().ToLowerInvariant() switch
    {
        "superadmin" or "super_admin" => "超级管理员",
        "admin" or "department_admin" => "管理员",
        "designer" => "设计师",
        "auditor" or "reviewer" => "审稿员",
        "ops" or "operator" or "operation" => "运营",
        "finance" or "accountant" => "财务",
        "hr" or "people" => "人事",
        "member" or "staff" or "user" => "成员",
        "leader" or "manager" => "主管",
        var s when !string.IsNullOrWhiteSpace(s) => role!,
        _ => "成员"
    };

    public static string MapSettlementStatus(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "confirmed" or "approved" or "settled" => "已确认",
        "paid" or "completed" => "已发放",
        "cancelled" or "canceled" or "voided" => "已取消",
        "pending" or "reviewing" or "waiting" => "待复核",
        "draft" => "草稿",
        "locked" => "已锁定",
        var s when !string.IsNullOrWhiteSpace(s) => status!,
        _ => "待复核"
    };

    public static string FormatUserFriendlyError(Exception ex)
    {
        if (ex is YongboApiException apiEx) return apiEx.UserFriendlyMessage;
        if (ex is JsonException) return "云端返回的数据格式暂不兼容，请稍后重试或联系管理员。";
        if (ex is TaskCanceledException or TimeoutException) return "网络请求超时，请检查网络连接后重试。";
        if (ex is HttpRequestException) return "无法连接到云端服务，请检查网络或代理设置。";
        return "数据加载时遇到临时异常，请点击重新拉取或稍后再试。";
    }

    private static string? ExtractPayloadString(Dictionary<string, JsonElement>? payload, string key)
    {
        if (payload == null || !payload.TryGetValue(key, out var el)) return null;
        return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
    }

    private static string MapTaskStatus(string status) => status.Trim().ToLowerInvariant() switch
    {
        "pendingaudit" or "pending_audit" or "in_audit" or "audit" => "待审核",
        "returned" or "rejected" or "revision_required" => "已退回",
        "completed" or "approved" or "done" => "已完成",
        "archived" => "已归档",
        "cancelled" => "已取消",
        "blocked" => "已阻塞",
        "inprogress" or "in_progress" or "in_design" => "设计中",
        "assigned" => "已分配",
        "pendingassign" or "pending_assign" or "pool" or "pending_claim" => "待分配",
        "draft" => "草稿",
        _ => string.IsNullOrWhiteSpace(status) ? "进行中" : status
    };

    public async Task<bool> DecideBillExtendedAsync(
        string billId,
        string decision,
        string? comment,
        long? approvedAmountCents = null,
        string? adjustmentReason = null,
        string? l1Category = null,
        string? l2Category = null)
    {
        if (!IsLiveConnected) return false;
        try
        {
            var latest = await Api.Finance.GetDocumentAsync(billId).ConfigureAwait(false);
            var req = new OaFinanceDecisionRequestDto
            {
                Decision = decision,
                Comment = string.IsNullOrWhiteSpace(comment)
                    ? decision switch { "approve" => "审批通过", "reject" => "审批拒绝", _ => "退回修改" }
                    : comment.Trim(),
                Current = latest?.Current ?? 0,
                Version = latest?.Version ?? 1,
                ApprovedAmountCents = approvedAmountCents,
                AdjustmentReason = string.IsNullOrWhiteSpace(adjustmentReason) ? null : adjustmentReason.Trim(),
                L1Category = string.IsNullOrWhiteSpace(l1Category) ? null : l1Category.Trim(),
                L2Category = string.IsNullOrWhiteSpace(l2Category) ? null : l2Category.Trim()
            };
            await Api.Finance.DecideDocumentAsync(billId, req).ConfigureAwait(false);
            var toast = decision switch
            {
                "approve" => approvedAmountCents.HasValue ? "已核准金额并审批通过" : "已审批通过",
                "reject" => "已拒绝该申请单",
                _ => "已退回申请单"
            };
            RunOnUi(() => ShowToast(toast, decision == "approve" ? "checkmark" : "warn"));
            await RefreshLiveFinanceAsync().ConfigureAwait(false);
            return true;
        }
        catch (YongboApiException ex)
        {
            RunOnUi(() => ShowToast(ex.UserFriendlyMessage, "warn"));
            if (ex.IsConflict) await RefreshLiveFinanceAsync().ConfigureAwait(false);
            return false;
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast(FormatUserFriendlyError(ex), "warn"));
            return false;
        }
    }

    public static string MapFinanceState(string state) => state.Trim().ToLowerInvariant() switch
    {
        "pending" or "in_review" or "submitted" or "todo" or "waiting" => "待审批",
        "approved" or "pending_payment" => "待付款",
        "paid" or "completed" => "已付款",
        "returned" => "已退回",
        "rejected" => "已拒绝",
        "cancelled" or "withdrawn" => "已撤回",
        "voided" => "已作废",
        _ => string.IsNullOrWhiteSpace(state) ? "待审批" : state
    };

    private static string MapAssetRoleStatus(string role, string? availability)
    {
        if (string.Equals(availability, "archived", StringComparison.OrdinalIgnoreCase)) return "归档";
        if (string.Equals(availability, "missing", StringComparison.OrdinalIgnoreCase)) return "缺失";
        return role.ToLowerInvariant() switch
        {
            "source" => "源文件",
            "final" => "成稿",
            "reference" => "参考图",
            _ => "最新"
        };
    }

    private static string ExtractExt(string filename)
    {
        var ext = Path.GetExtension(filename).TrimStart('.').ToUpperInvariant();
        return string.IsNullOrWhiteSpace(ext) ? "FILE" : (ext.Length > 4 ? ext[..4] : ext);
    }

    private static string FormatShortTime(DateTimeOffset? dt)
    {
        if (!dt.HasValue) return "—";
        var local = dt.Value.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date ? local.ToString("HH:mm") : local.ToString("MM-dd HH:mm");
    }

    private static string FormatShortTime(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "—";
        if (DateTimeOffset.TryParse(iso, out var dt)) return FormatShortTime(dt);
        return iso.Length > 16 ? iso[..16] : iso;
    }

    public void Dispose()
    {
        StopImBackground();
        CancelAllLiveUploads();
        _probeCts?.Cancel();
        _probeCts?.Dispose();
        _tasksRefreshCts?.Cancel();
        _tasksRefreshCts?.Dispose();
        _taskDetailCts?.Cancel();
        _taskDetailCts?.Dispose();
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        Api.Realtime.Stop();
        _liveUploadSlots.Dispose();
        Api.Dispose();
    }
}
