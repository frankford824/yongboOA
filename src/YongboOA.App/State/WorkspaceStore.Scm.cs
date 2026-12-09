using System.Net;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.State;

/// <summary>供应链 360° 全景看板状态与数据调度（分片扩展 WorkspaceStore，挂载于 OaModule.Goods）。</summary>
public sealed partial class WorkspaceStore
{
    public const int ScmPageSize = 50;

    private List<ScmOverviewRowDto> _scmOverview = [];
    private List<ScmFreshnessRowDto> _scmFreshness = [];
    private List<ScmSku360RowDto> _scmSkus = [];
    private List<ScmShopSkuRowDto> _scmShopSkus = [];
    private List<ScmSupplier360RowDto> _scmSuppliers = [];
    private List<ScmBottleneckRowDto> _scmBottlenecks = [];
    private List<ScmAllocationRowDto> _scmAllocations = [];
    // v3.1 & v4.0 新增数据集
    private List<ScmShopOrderPanoramaRowDto> _scmShopOrders = [];
    private List<ScmListingLinkRowDto> _scmListingLinks = [];
    private List<ScmPurchaseOrderDto> _scmPurchaseOrders = [];
    private readonly Dictionary<string, ScmSkuDetailBundle> _scmDetailCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, IReadOnlyList<ScmOpenPoLineRowDto>> _scmSupplierPosCache = [];
    private readonly Dictionary<string, ScmPurchaseOrderDetailDto> _scmPoDetailCache = new(StringComparer.OrdinalIgnoreCase);

    private int _scmLoadGeneration;
    private int _scmOrdersLoadGeneration;
    private int _scmOrderDetailGeneration;
    private int _scmDetailGeneration;

    // 视图状态（OaModule.Goods = 供应链 360°）
    public string ScmActiveTab { get; private set; } = "skus"; // "skus" | "listings" | "shop" | "po_list" | "suppliers" | "bottlenecks" | "costs"
    public string ScmSelectedTag { get; private set; } = "";   // "" = 全部，单选 action_tag
    public string ScmSearchQuery { get; set; } = "";
    public bool ScmOnlyActiveSuppliers { get; private set; } = true;
    public int ScmAllocationDays { get; private set; } = 14;
    // v4.0 订单模块（OaModule.Orders）全链路状态（与供应链 360° 页签完全解耦，互不串扰）
    public bool OrdersUseScmChain { get; private set; } = true;
    public int ScmOrderDays { get; private set; } = 3;
    public bool ScmOrderOnlyShortage { get; private set; }
    public bool ScmOrderOnlyUnshipped { get; private set; }
    public bool ScmOrderOnlyShein { get; private set; }
    public bool ScmOrderOnlySixian { get; private set; }
    public string ScmOrdersSearchQuery { get; set; } = "";
    public int ScmOrdersPageOffset { get; private set; }
    public bool ScmOrdersHasMore { get; private set; }
    public bool ScmOrdersLoading { get; private set; }
    public string? ScmOrdersError { get; private set; }
    // v4.0 在售宝贝链接筛选
    public bool ScmListingOnlyShortage { get; private set; }
    // v3.1/v4.0 采购单中心筛选
    public int ScmPoDays { get; private set; } = 7;
    public string ScmPoStatus { get; private set; } = "";
    public string ScmPoPurchaserName { get; set; } = "";
    public bool ScmPoAdminForbidden { get; private set; }

    public int ScmPageOffset { get; private set; }
    public bool ScmHasMore { get; private set; }
    public bool ScmIsLoadingTab { get; private set; }
    public bool ScmCompanyScopeForbidden { get; private set; }
    public string? ScmTabError { get; private set; }

    // 新鲜度
    public string ScmFreshnessLabel { get; private set; } = "供应链 360° 等待同步";
    public bool ScmFreshnessIsStale { get; private set; }

    // 右侧检查器选中项（SKU / 供应商 / 实时订单 / 完整采购单）
    public string? ScmSelectedSkuId { get; private set; }
    public ScmSku360RowDto? ScmSelectedSkuSummary { get; private set; }
    public ScmShopSkuRowDto? ScmSelectedShopSkuSummary { get; private set; }
    public ScmBottleneckRowDto? ScmSelectedBottleneckSummary { get; private set; }
    public ScmListingLinkRowDto? ScmSelectedListingSummary { get; private set; }
    public ScmSkuDetailBundle? ScmSelectedSkuDetail { get; private set; }
    public bool ScmDetailLoading { get; private set; }

    public ScmSupplier360RowDto? ScmSelectedSupplier { get; private set; }
    public IReadOnlyList<ScmOpenPoLineRowDto> ScmSelectedSupplierPos { get; private set; } = [];
    public bool ScmSupplierDetailLoading { get; private set; }

    public ScmShopOrderPanoramaRowDto? ScmSelectedOrder { get; private set; }
    public List<ScmOrderDetailLineDto> ScmSelectedOrderLines { get; private set; } = [];
    public string? ScmSelectedOrderSource { get; private set; }
    public bool ScmSelectedOrderHasMore { get; private set; }
    public bool ScmOrderDetailLoading { get; private set; }
    public string? ScmOrderDetailError { get; private set; }

    public string? ScmSelectedPoId { get; private set; }
    public ScmPurchaseOrderDetailDto? ScmSelectedPoDetail { get; private set; }
    public bool ScmPoDetailLoading { get; private set; }
    public string? ScmPoDetailError { get; private set; }

    // 只读数据集
    public IReadOnlyList<ScmOverviewRowDto> ScmOverview => _scmOverview;
    public IReadOnlyList<ScmFreshnessRowDto> ScmFreshness => _scmFreshness;
    public IReadOnlyList<ScmSku360RowDto> ScmSkus => _scmSkus;
    public IReadOnlyList<ScmShopSkuRowDto> ScmShopSkus => _scmShopSkus;
    public IReadOnlyList<ScmSupplier360RowDto> ScmSuppliers => _scmSuppliers;
    public IReadOnlyList<ScmBottleneckRowDto> ScmBottlenecks => _scmBottlenecks;
    public IReadOnlyList<ScmAllocationRowDto> ScmAllocations => _scmAllocations;
    public IReadOnlyList<ScmShopOrderPanoramaRowDto> ScmShopOrders => _scmShopOrders;
    public IReadOnlyList<ScmListingLinkRowDto> ScmListingLinks => _scmListingLinks;
    public IReadOnlyList<ScmPurchaseOrderDto> ScmPurchaseOrders => _scmPurchaseOrders;

    public event Action? ScmDetailChanged;

    private void ClearScmState()
    {
        _scmOverview = [];
        _scmFreshness = [];
        _scmSkus = [];
        _scmShopSkus = [];
        _scmSuppliers = [];
        _scmBottlenecks = [];
        _scmAllocations = [];
        _scmShopOrders = [];
        _scmListingLinks = [];
        _scmPurchaseOrders = [];
        _scmDetailCache.Clear();
        _scmSupplierPosCache.Clear();
        _scmPoDetailCache.Clear();
        ScmActiveTab = "skus";
        ScmSelectedTag = "";
        ScmSearchQuery = "";
        OrdersUseScmChain = true;
        ScmOrderDays = 3;
        ScmOrderOnlyShortage = false;
        ScmOrderOnlyUnshipped = false;
        ScmOrderOnlyShein = false;
        ScmOrderOnlySixian = false;
        ScmOrdersSearchQuery = "";
        ScmOrdersPageOffset = 0;
        ScmOrdersHasMore = false;
        ScmOrdersLoading = false;
        ScmOrdersError = null;
        ScmListingOnlyShortage = false;
        ScmPoDays = 7;
        ScmPoStatus = "";
        ScmPoPurchaserName = "";
        ScmPoAdminForbidden = false;
        ScmPageOffset = 0;
        ScmHasMore = false;
        ScmIsLoadingTab = false;
        ScmCompanyScopeForbidden = false;
        ScmTabError = null;
        ScmFreshnessLabel = "供应链 360° 等待同步";
        ScmFreshnessIsStale = false;
        ClearScmInspectorSelection(includeOrder: true);
    }

    private void ClearScmInspectorSelection(bool includeOrder = false)
    {
        ScmSelectedSkuId = null;
        ScmSelectedSkuSummary = null;
        ScmSelectedShopSkuSummary = null;
        ScmSelectedBottleneckSummary = null;
        ScmSelectedListingSummary = null;
        ScmSelectedSkuDetail = null;
        ScmDetailLoading = false;
        ScmSelectedSupplier = null;
        ScmSelectedSupplierPos = [];
        ScmSupplierDetailLoading = false;
        ScmSelectedPoId = null;
        ScmSelectedPoDetail = null;
        ScmPoDetailLoading = false;
        ScmPoDetailError = null;
        if (includeOrder)
        {
            ScmSelectedOrder = null;
            ScmSelectedOrderLines = [];
            ScmSelectedOrderSource = null;
            ScmSelectedOrderHasMore = false;
            ScmOrderDetailLoading = false;
            ScmOrderDetailError = null;
        }
    }

    public ScmOverviewRowDto? GetScmSummaryRow()
        => _scmOverview.FirstOrDefault(r => string.Equals(r.MetricGroup, "summary", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<ScmOverviewRowDto> GetScmTagBuckets()
        => _scmOverview.Where(r => string.Equals(r.MetricGroup, "action_tag", StringComparison.OrdinalIgnoreCase)).ToList();

    public IReadOnlyList<ScmOverviewRowDto> GetScmExplodeBuckets()
        => _scmOverview.Where(r => string.Equals(r.MetricGroup, "explode_source", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>打开供应链 360° 并可选指定行动标签、搜索词或直接聚焦某款原子 SKU。</summary>
    public void OpenScmWithFilter(string? tag = null, string? query = null, string? tab = null, bool autoSelectSku = false)
    {
        if (!string.IsNullOrWhiteSpace(tab)) ScmActiveTab = tab;
        if (tag != null) ScmSelectedTag = tag;
        if (query != null) ScmSearchQuery = query;
        ScmPageOffset = 0;
        OpenModule(OaModule.Goods);
        _ = RefreshLiveScmAsync(reloadMeta: _scmOverview.Count == 0);
        if (autoSelectSku && !string.IsNullOrWhiteSpace(query))
            SelectScmSku(query.Trim());
    }

    /// <summary>一键跳转到统一「订单」模块（v4.0 全链路视图），支持带搜索词或缺货/待发/可调拨筛选。</summary>
    public void OpenOrdersScmChain(
        string? query = null,
        bool onlyShortage = false,
        bool onlyUnshipped = false,
        bool onlyShein = false,
        bool onlySixian = false,
        int? days = null)
    {
        OrdersUseScmChain = true;
        if (query != null) ScmOrdersSearchQuery = query.Trim();
        ScmOrderOnlyShortage = onlyShortage;
        ScmOrderOnlyUnshipped = onlyUnshipped;
        ScmOrderOnlyShein = onlyShein;
        ScmOrderOnlySixian = onlySixian;
        if (days.HasValue) ScmOrderDays = Math.Clamp(days.Value, 1, 31);
        ScmOrdersPageOffset = 0;
        OpenModule(OaModule.Orders);
        _ = RefreshLiveScmOrdersAsync();
    }

    /// <summary>一键跳转到供应链 360° 采购单中心并直接定位并展开指定 PO 详情。</summary>
    public void OpenScmPurchaseOrder(string poId)
    {
        if (string.IsNullOrWhiteSpace(poId)) return;
        var clean = poId.Trim();
        ScmActiveTab = "po_list";
        ScmSearchQuery = clean;
        ScmPageOffset = 0;
        OpenModule(OaModule.Goods);
        _ = RefreshLiveScmAsync(reloadMeta: _scmOverview.Count == 0);
        SelectScmPurchaseOrder(clean);
    }

    /// <summary>在供应链 360° 中切换到采购单中心并按供应商名检索。</summary>
    public void OpenScmSupplierPurchaseOrders(string supplierName)
    {
        if (string.IsNullOrWhiteSpace(supplierName)) return;
        ScmActiveTab = "po_list";
        ScmSearchQuery = supplierName.Trim();
        ScmPageOffset = 0;
        OpenModule(OaModule.Goods);
        _ = RefreshLiveScmAsync(reloadMeta: _scmOverview.Count == 0);
    }

    /// <summary>切换「订单」模块在 v4.0 全链路视图与传统历史账务订单视图之间切换。</summary>
    public void SetOrdersUseScmChain(bool useScmChain)
    {
        if (OrdersUseScmChain == useScmChain) return;
        OrdersUseScmChain = useScmChain;
        ModuleDataChanged?.Invoke(OaModule.Orders);
        if (useScmChain)
            _ = RefreshLiveScmOrdersAsync();
        else
            _ = RefreshLiveOrdersAsync();
    }

    public void SetScmActiveTab(string tab)
    {
        if (ScmActiveTab == tab) return;
        ScmActiveTab = tab;
        ScmPageOffset = 0;
        ScmTabError = null;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        if (tab == "costs")
            _ = RefreshLiveGoodsAsync();
        else
            _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmSelectedTag(string tag)
    {
        if (ScmSelectedTag == tag) return;
        ScmSelectedTag = tag;
        ScmPageOffset = 0;
        if (ScmActiveTab is not ("skus" or "shop"))
            ScmActiveTab = ScmCompanyScopeForbidden ? "shop" : "skus";
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmOnlyActiveSuppliers(bool onlyActive)
    {
        if (ScmOnlyActiveSuppliers == onlyActive) return;
        ScmOnlyActiveSuppliers = onlyActive;
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmAllocationDays(int days)
    {
        if (ScmAllocationDays == days) return;
        ScmAllocationDays = days;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmOrderDays(int days)
    {
        days = Math.Clamp(days, 1, 31);
        if (ScmOrderDays == days) return;
        ScmOrderDays = days;
        ScmOrdersPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Orders);
        _ = RefreshLiveScmOrdersAsync();
    }

    public void ToggleScmOrderFilter(string filterKey)
    {
        switch (filterKey)
        {
            case "shortage": ScmOrderOnlyShortage = !ScmOrderOnlyShortage; break;
            case "unshipped": ScmOrderOnlyUnshipped = !ScmOrderOnlyUnshipped; break;
            case "shein": ScmOrderOnlyShein = !ScmOrderOnlyShein; break;
            case "sixian": ScmOrderOnlySixian = !ScmOrderOnlySixian; break;
            default: return;
        }
        ScmOrdersPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Orders);
        _ = RefreshLiveScmOrdersAsync();
    }

    public void SubmitScmOrdersSearch(string? query)
    {
        ScmOrdersSearchQuery = (query ?? "").Trim();
        ScmOrdersPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Orders);
        _ = RefreshLiveScmOrdersAsync();
    }

    public void NavigateScmOrdersPage(int deltaPages)
    {
        var next = Math.Max(0, ScmOrdersPageOffset + deltaPages * ScmPageSize);
        if (next == ScmOrdersPageOffset) return;
        ScmOrdersPageOffset = next;
        ModuleDataChanged?.Invoke(OaModule.Orders);
        _ = RefreshLiveScmOrdersAsync();
    }

    /// <summary>刷新「订单」模块 v4.0 全链路视图（/oa-api/scm/shop-orders）。</summary>
    public async Task RefreshLiveScmOrdersAsync()
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            // 非统一 OA 模式自动回落到传统历史订单列表
            RunOnUi(() => OrdersUseScmChain = false);
            await RefreshLiveOrdersAsync().ConfigureAwait(false);
            return;
        }

        var gen = Interlocked.Increment(ref _scmOrdersLoadGeneration);
        var shopId = SelectedShopId is null or "all" or "" ? null : SelectedShopId;
        var q = string.IsNullOrWhiteSpace(ScmOrdersSearchQuery) ? null : ScmOrdersSearchQuery.Trim();
        var offset = ScmOrdersPageOffset;
        var days = ScmOrderDays;

        RunOnUi(() =>
        {
            ScmOrdersLoading = true;
            ScmOrdersError = null;
            ModuleDataChanged?.Invoke(OaModule.Orders);
        });

        try
        {
            var bjToday = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
            var fromDate = bjToday.AddDays(-Math.Clamp(days - 1, 0, 30)).ToString("yyyy-MM-dd");
            var toDate = bjToday.ToString("yyyy-MM-dd");
            var res = await Api.Scm.ListShopOrdersAsync(
                fromDate: fromDate,
                toDate: toDate,
                shopId: shopId,
                q: q,
                onlyShortage: ScmOrderOnlyShortage,
                onlyUnshipped: ScmOrderOnlyUnshipped,
                onlyShein: ScmOrderOnlyShein,
                onlySixian: ScmOrderOnlySixian,
                limit: ScmPageSize,
                offset: offset).ConfigureAwait(false);

            if (gen != _scmOrdersLoadGeneration) return;
            RunOnUi(() =>
            {
                _scmShopOrders = res.Rows;
                ScmOrdersHasMore = res.HasMore;
                ScmOrdersLoading = false;
                _moduleLastLoaded[OaModule.Orders] = DateTimeOffset.UtcNow;
                _moduleBanners.Remove(OaModule.Orders);
                ModuleDataChanged?.Invoke(OaModule.Orders);

                // 如果当前已选中订单不在新列表里，或者尚未选中且列表有结果，则自动加载首条详情（确保 Level 1 → Level 2 零点击盲区）
                if (_scmShopOrders.Count > 0)
                {
                    var keep = ScmSelectedOrder != null && _scmShopOrders.Any(o =>
                        string.Equals(o.BizOrderNo, ScmSelectedOrder.BizOrderNo, StringComparison.OrdinalIgnoreCase));
                    if (!keep)
                        SelectScmOrder(_scmShopOrders[0]);
                }
                else
                {
                    ScmSelectedOrder = null;
                    ScmSelectedOrderLines = [];
                    ScmDetailChanged?.Invoke();
                }
            });
        }
        catch (YongboApiException ex)
        {
            if (gen != _scmOrdersLoadGeneration) return;
            RunOnUi(() =>
            {
                ScmOrdersLoading = false;
                ScmOrdersError = ex.StatusCode == HttpStatusCode.Forbidden
                    ? "当前账号暂无店铺全链路订单查询权限，可切回「历史账务订单」。"
                    : ex.UserFriendlyMessage;
                ModuleDataChanged?.Invoke(OaModule.Orders);
            });
        }
        catch (Exception ex)
        {
            if (gen != _scmOrdersLoadGeneration) return;
            RunOnUi(() =>
            {
                ScmOrdersLoading = false;
                ScmOrdersError = $"拉取全链路订单失败：{ex.Message}";
                ModuleDataChanged?.Invoke(OaModule.Orders);
            });
        }
    }

    /// <summary>轻量预取供应链总览数字（~3ms），供「工作台」首页展示一键行动条。</summary>
    public async Task RefreshLiveScmOverviewSummaryAsync()
    {
        if (!IsLiveConnected || Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie) return;
        try
        {
            var ovTask = Api.Scm.GetOverviewAsync();
            var frTask = Api.Scm.GetFreshnessAsync();
            await Task.WhenAll(ovTask, frTask).ConfigureAwait(false);
            var ovRows = ovTask.Result.Rows ?? [];
            var frRows = frTask.Result.Rows ?? [];
            var (label, isStale, _) = ScmFreshnessHelper.Evaluate(frRows);
            RunOnUi(() =>
            {
                _scmOverview = ovRows;
                _scmFreshness = frRows;
                ScmFreshnessLabel = label;
                ScmFreshnessIsStale = isStale;
                ModuleDataChanged?.Invoke(OaModule.Work);
            });
        }
        catch
        {
            // 非全公司权限或偶发网络波动时静默跳过，不打扰工作台主流程
        }
    }

    public void SetScmListingOnlyShortage(bool onlyShortage)
    {
        if (ScmListingOnlyShortage == onlyShortage) return;
        ScmListingOnlyShortage = onlyShortage;
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmPoDays(int days)
    {
        days = Math.Clamp(days, 1, 31);
        if (ScmPoDays == days) return;
        ScmPoDays = days;
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SetScmPoStatus(string status)
    {
        if (ScmPoStatus == status) return;
        ScmPoStatus = status;
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SubmitScmPoFilter(string? query, string? purchaserName)
    {
        ScmSearchQuery = (query ?? "").Trim();
        ScmPoPurchaserName = (purchaserName ?? "").Trim();
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void SubmitScmSearch(string? query)
    {
        ScmSearchQuery = (query ?? "").Trim();
        ScmPageOffset = 0;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    public void NavigateScmPage(int deltaPages)
    {
        var next = Math.Max(0, ScmPageOffset + deltaPages * ScmPageSize);
        if (next == ScmPageOffset) return;
        ScmPageOffset = next;
        ModuleDataChanged?.Invoke(OaModule.Goods);
        _ = RefreshScmCurrentTabAsync();
    }

    /// <summary>供应链 360° 全量刷新入口（由 OaModule.Goods 加载/切换店铺/刷新按钮触发）。</summary>
    public async Task RefreshLiveScmAsync(bool reloadMeta = true)
    {
        if (!IsLiveConnected) return;
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie)
        {
            SetModuleBanner(OaModule.Goods, new ModuleStatusBanner(
                ModuleAccessState.Restricted,
                "当前入口不支持供应链 360°",
                "请使用统一 OA 工作台 (Cookie) 模式登录以查看实时多仓库存、在途采购与供应商绩效。"));
            return;
        }

        if (reloadMeta)
        {
            try
            {
                var freshTask = SafeCallAsync(() => Api.Scm.GetFreshnessAsync());
                var overviewForbidden = false;
                OaOrderResultDto<ScmOverviewRowDto>? overviewRes = null;
                try
                {
                    overviewRes = await Api.Scm.GetOverviewAsync().ConfigureAwait(false);
                }
                catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
                {
                    overviewForbidden = true;
                }
                catch (Exception ex)
                {
                    CrashLogger.Log("WorkspaceStore.ScmOverview", ex);
                }

                var freshRes = await freshTask.ConfigureAwait(false);
                var freshRows = freshRes?.Rows ?? [];
                var (label, isStale, _) = ScmFreshnessHelper.Evaluate(freshRows);

                RunOnUi(() =>
                {
                    _scmFreshness = freshRows;
                    ScmFreshnessLabel = label;
                    ScmFreshnessIsStale = isStale;
                    ScmCompanyScopeForbidden = overviewForbidden;
                    if (overviewRes?.Rows != null) _scmOverview = overviewRes.Rows;
                    if (overviewForbidden && ScmActiveTab is "skus" or "suppliers")
                        ScmActiveTab = "shop";
                    _moduleBanners.Remove(OaModule.Goods);
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            catch (Exception ex)
            {
                CrashLogger.Log("WorkspaceStore.RefreshLiveScm.Meta", ex);
            }
        }

        if (ScmActiveTab == "costs")
            await RefreshLiveGoodsAsync().ConfigureAwait(false);
        else
            await RefreshScmCurrentTabAsync().ConfigureAwait(false);

        _moduleLastLoaded[OaModule.Goods] = DateTimeOffset.UtcNow;
    }

    public async Task RefreshScmCurrentTabAsync()
    {
        if (!IsLiveConnected || Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie) return;

        var gen = Interlocked.Increment(ref _scmLoadGeneration);
        var tab = ScmActiveTab;
        var tag = string.IsNullOrWhiteSpace(ScmSelectedTag) ? null : ScmSelectedTag;
        var q = string.IsNullOrWhiteSpace(ScmSearchQuery) ? null : ScmSearchQuery;
        var offset = ScmPageOffset;
        var shopId = SelectedShopId;

        RunOnUi(() =>
        {
            ScmIsLoadingTab = true;
            ScmTabError = null;
            ModuleDataChanged?.Invoke(OaModule.Goods);
        });

        try
        {
            if (tab == "skus")
            {
                var res = await Api.Scm.ListSkusAsync(tag: tag, q: q, limit: ScmPageSize, offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmSkus = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "shop")
            {
                var res = await Api.Scm.ListShopSkusAsync(shopId: shopId, tag: tag, q: q, limit: ScmPageSize, offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmShopSkus = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "suppliers")
            {
                var res = await Api.Scm.ListSuppliersAsync(onlyActive: ScmOnlyActiveSuppliers, q: q, limit: ScmPageSize, offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmSuppliers = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "orders")
            {
                var bjToday = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
                var fromDate = bjToday.AddDays(-Math.Clamp(ScmOrderDays - 1, 0, 30)).ToString("yyyy-MM-dd");
                var toDate = bjToday.ToString("yyyy-MM-dd");
                var res = await Api.Scm.ListShopOrdersAsync(
                    fromDate: fromDate,
                    toDate: toDate,
                    shopId: shopId,
                    q: q,
                    onlyShortage: ScmOrderOnlyShortage,
                    onlyUnshipped: ScmOrderOnlyUnshipped,
                    onlyShein: ScmOrderOnlyShein,
                    onlySixian: ScmOrderOnlySixian,
                    limit: ScmPageSize,
                    offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmShopOrders = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "listings")
            {
                var res = await Api.Scm.ListListingLinksAsync(
                    shopId: shopId,
                    onlyShortage: ScmListingOnlyShortage,
                    q: q,
                    limit: ScmPageSize,
                    offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmListingLinks = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "po_list")
            {
                var bjToday = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).Date;
                var fromDate = bjToday.AddDays(-Math.Clamp(ScmPoDays - 1, 0, 30)).ToString("yyyy-MM-dd");
                var toDate = bjToday.ToString("yyyy-MM-dd");
                var res = await Api.Scm.ListPurchaseOrderListAsync(
                    fromDate: fromDate,
                    toDate: toDate,
                    q: q,
                    purchaserName: string.IsNullOrWhiteSpace(ScmPoPurchaserName) ? null : ScmPoPurchaserName,
                    status: string.IsNullOrWhiteSpace(ScmPoStatus) ? null : ScmPoStatus,
                    limit: ScmPageSize,
                    offset: offset).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmPurchaseOrders = res.Rows;
                    ScmHasMore = res.HasMore;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
            else if (tab == "bottlenecks")
            {
                var fromDate = DateTime.Now.AddDays(-ScmAllocationDays).ToString("yyyy-MM-dd");
                var toDate = DateTime.Now.ToString("yyyy-MM-dd");
                var bottleTask = SafeCallAsync(() => Api.Scm.ListBottlenecksAsync(limit: 40, offset: 0));
                var allocTask = SafeCallAsync(() => Api.Scm.ListAllocationsAsync(fromDate, toDate, limit: 40, offset: 0));
                await Task.WhenAll(bottleTask, allocTask).ConfigureAwait(false);
                if (gen != _scmLoadGeneration) return;
                RunOnUi(() =>
                {
                    _scmBottlenecks = bottleTask.Result?.Rows ?? [];
                    _scmAllocations = allocTask.Result?.Rows ?? [];
                    ScmHasMore = false;
                    ScmIsLoadingTab = false;
                    ModuleDataChanged?.Invoke(OaModule.Goods);
                });
            }
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.Forbidden && tab == "po_list")
        {
            if (gen != _scmLoadGeneration) return;
            RunOnUi(() =>
            {
                ScmPoAdminForbidden = true;
                ScmIsLoadingTab = false;
                ScmTabError = "采购单与核销金额仅全局管理员可查看。";
                ModuleDataChanged?.Invoke(OaModule.Goods);
            });
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.Forbidden && tab is "skus" or "suppliers")
        {
            if (gen != _scmLoadGeneration) return;
            RunOnUi(() =>
            {
                ScmCompanyScopeForbidden = true;
                ScmActiveTab = "shop";
                ScmPageOffset = 0;
                ScmIsLoadingTab = false;
                ScmTabError = null;
                ModuleDataChanged?.Invoke(OaModule.Goods);
            });
            await RefreshScmCurrentTabAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (gen != _scmLoadGeneration) return;
            CrashLogger.Log($"WorkspaceStore.RefreshScmTab.{tab}", ex);
            RunOnUi(() =>
            {
                ScmIsLoadingTab = false;
                ScmTabError = ex is YongboApiException y ? y.UserFriendlyMessage : FormatUserFriendlyError(ex);
                ModuleDataChanged?.Invoke(OaModule.Goods);
            });
        }
    }

    public void SelectScmSku(
        string skuId,
        ScmSku360RowDto? skuSummary = null,
        ScmShopSkuRowDto? shopSummary = null,
        ScmBottleneckRowDto? bottleneckSummary = null,
        ScmListingLinkRowDto? listingSummary = null)
    {
        if (string.IsNullOrWhiteSpace(skuId)) return;
        ClearScmInspectorSelection();
        ScmSelectedSkuId = skuId;
        ScmSelectedSkuSummary = skuSummary;
        ScmSelectedShopSkuSummary = shopSummary;
        ScmSelectedBottleneckSummary = bottleneckSummary;
        ScmSelectedListingSummary = listingSummary;

        if (_scmDetailCache.TryGetValue(skuId, out var cached))
        {
            ScmSelectedSkuDetail = cached;
            ScmDetailLoading = false;
            ScmDetailChanged?.Invoke();
            return;
        }

        ScmSelectedSkuDetail = null;
        ScmDetailLoading = true;
        ScmDetailChanged?.Invoke();
        _ = LoadScmSkuDetailAsync(skuId);
    }

    private async Task LoadScmSkuDetailAsync(string skuId)
    {
        var gen = Interlocked.Increment(ref _scmDetailGeneration);
        try
        {
            var bundle = await Api.Scm.GetSkuDetailBundleAsync(skuId).ConfigureAwait(false);
            _scmDetailCache[skuId] = bundle;
            if (gen != _scmDetailGeneration || !string.Equals(ScmSelectedSkuId, skuId, StringComparison.OrdinalIgnoreCase))
                return;
            RunOnUi(() =>
            {
                ScmSelectedSkuDetail = bundle;
                ScmDetailLoading = false;
                ScmDetailChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoadScmSkuDetail", ex);
            if (gen != _scmDetailGeneration) return;
            RunOnUi(() =>
            {
                ScmSelectedSkuDetail = new ScmSkuDetailBundle(skuId, [], [], [], [],
                    ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message);
                ScmDetailLoading = false;
                ScmDetailChanged?.Invoke();
            });
        }
    }

    public void SelectScmSupplier(ScmSupplier360RowDto supplier)
    {
        ClearScmInspectorSelection();
        ScmSelectedSupplier = supplier;

        if (_scmSupplierPosCache.TryGetValue(supplier.SupplierId, out var cached))
        {
            ScmSelectedSupplierPos = cached;
            ScmSupplierDetailLoading = false;
            ScmDetailChanged?.Invoke();
            return;
        }

        ScmSelectedSupplierPos = [];
        ScmSupplierDetailLoading = true;
        ScmDetailChanged?.Invoke();
        _ = LoadScmSupplierPosAsync(supplier.SupplierId);
    }

    private async Task LoadScmSupplierPosAsync(long supplierId)
    {
        var gen = Interlocked.Increment(ref _scmDetailGeneration);
        try
        {
            var res = await Api.Scm.ListPurchaseOrdersAsync(supplierId: supplierId, limit: 50).ConfigureAwait(false);
            _scmSupplierPosCache[supplierId] = res.Rows;
            if (gen != _scmDetailGeneration || ScmSelectedSupplier?.SupplierId != supplierId) return;
            RunOnUi(() =>
            {
                ScmSelectedSupplierPos = res.Rows;
                ScmSupplierDetailLoading = false;
                ScmDetailChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoadScmSupplierPos", ex);
            if (gen != _scmDetailGeneration) return;
            RunOnUi(() =>
            {
                ScmSelectedSupplierPos = [];
                ScmSupplierDetailLoading = false;
                ScmDetailChanged?.Invoke();
            });
        }
    }

    /// <summary>选中实时订单 → 第 2 级：拉取单笔订单全链路（商品链接 → 原子 SKU → 实时库存 → 采购/入库摘要）。</summary>
    public void SelectScmOrder(ScmShopOrderPanoramaRowDto order)
    {
        ScmSelectedOrder = order;
        ScmSelectedOrderLines = [];
        ScmSelectedOrderSource = null;
        ScmSelectedOrderHasMore = false;
        ScmOrderDetailLoading = true;
        ScmOrderDetailError = null;
        ScmDetailChanged?.Invoke();
        _ = LoadScmOrderDetailAsync(order, append: false);
    }

    public Task LoadMoreScmOrderDetailAsync()
    {
        if (ScmSelectedOrder == null || ScmOrderDetailLoading || !ScmSelectedOrderHasMore)
            return Task.CompletedTask;
        ScmOrderDetailLoading = true;
        ScmDetailChanged?.Invoke();
        return LoadScmOrderDetailAsync(ScmSelectedOrder, append: true);
    }

    private async Task LoadScmOrderDetailAsync(ScmShopOrderPanoramaRowDto order, bool append)
    {
        var gen = append ? _scmOrderDetailGeneration : Interlocked.Increment(ref _scmOrderDetailGeneration);
        var offset = append ? ScmSelectedOrderLines.Count : 0;
        var source = append ? ScmSelectedOrderSource : null;
        try
        {
            var res = await Api.Scm.GetOrderDetailAsync(
                shopId: order.ShopId,
                bizOrderNo: order.BizOrderNo,
                source: source,
                limit: 50,
                offset: offset).ConfigureAwait(false);

            if (gen != _scmOrderDetailGeneration || ScmSelectedOrder?.BizOrderNo != order.BizOrderNo) return;
            RunOnUi(() =>
            {
                if (append) ScmSelectedOrderLines.AddRange(res.Rows);
                else ScmSelectedOrderLines = res.Rows;
                ScmSelectedOrderSource = res.Source ?? source;
                ScmSelectedOrderHasMore = res.HasMore;
                ScmOrderDetailLoading = false;
                ScmOrderDetailError = null;
                ScmDetailChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoadScmOrderDetail", ex);
            if (gen != _scmOrderDetailGeneration) return;
            RunOnUi(() =>
            {
                ScmOrderDetailLoading = false;
                ScmOrderDetailError = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                ScmDetailChanged?.Invoke();
            });
        }
    }

    /// <summary>选中采购单 → 第 3 级：拉取完整采购单聚合详情（单头 + 商品明细 + 进出仓核销）。</summary>
    public void SelectScmPurchaseOrder(string poId)
    {
        if (string.IsNullOrWhiteSpace(poId)) return;
        ClearScmInspectorSelection();
        ScmSelectedPoId = poId.Trim();

        if (_scmPoDetailCache.TryGetValue(ScmSelectedPoId, out var cached))
        {
            ScmSelectedPoDetail = cached;
            ScmPoDetailLoading = false;
            ScmPoDetailError = null;
            ScmDetailChanged?.Invoke();
            return;
        }

        ScmSelectedPoDetail = null;
        ScmPoDetailLoading = true;
        ScmPoDetailError = null;
        ScmDetailChanged?.Invoke();
        _ = LoadScmPurchaseOrderDetailAsync(ScmSelectedPoId);
    }

    private async Task LoadScmPurchaseOrderDetailAsync(string poId)
    {
        var gen = Interlocked.Increment(ref _scmDetailGeneration);
        try
        {
            var detail = await Api.Scm.GetPurchaseOrderDetailAsync(poId).ConfigureAwait(false);
            _scmPoDetailCache[poId] = detail;
            if (gen != _scmDetailGeneration || !string.Equals(ScmSelectedPoId, poId, StringComparison.OrdinalIgnoreCase))
                return;
            RunOnUi(() =>
            {
                ScmSelectedPoDetail = detail;
                ScmPoDetailLoading = false;
                ScmPoDetailError = null;
                ScmDetailChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.LoadScmPurchaseOrderDetail", ex);
            if (gen != _scmDetailGeneration) return;
            RunOnUi(() =>
            {
                ScmSelectedPoDetail = null;
                ScmPoDetailLoading = false;
                ScmPoDetailError = ex is YongboApiException y ? y.UserFriendlyMessage : ex.Message;
                ScmDetailChanged?.Invoke();
            });
        }
    }
}
