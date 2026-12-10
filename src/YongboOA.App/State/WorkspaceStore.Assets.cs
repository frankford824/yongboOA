using System.Collections.Concurrent;
using System.Diagnostics;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.State;

/// <summary>
/// 成品素材库与定制交稿台共用的资产域状态（目录浏览、上传提交、压缩包、全站搜索、下载中心、内网加速）。
/// 两个界面共用 <see cref="AssetsActiveTab"/> / <see cref="AssetsDriveZone"/>，进入时用 Ensure* 收回对方的 Tab。
/// </summary>
public sealed partial class WorkspaceStore
{
    // ---- 设计资产子 Tab 与筛选状态 ----
    public string AssetsActiveTab { get; private set; } = "drive"; // sku | drive | upload | ledger | dirs
    public string AssetsDriveZone { get; private set; } = "upload_dirs"; // upload_dirs | materials | client_materials | overview_search
    public string AssetsSearchQuery { get; set; } = "";
    public string AssetsSkuQuery { get; set; } = "";
    public string AssetsMaterialFormat { get; set; } = "all"; // all | image | design | pdf | video | archive
    public string AssetsMaterialSource { get; set; } = "all"; // all | system | external
    public string AssetsMaterialPath { get; private set; } = "";
    public string AssetsDriveFolderPath { get; private set; } = "";
    public long? AssetsBrowseDirectoryId { get; private set; }
    public bool AssetsBrowseUnassigned { get; private set; }
    public string AssetsLedgerMonth { get; set; } = DriveUploadPlanner.CurrentBusinessMonth();
    public HashSet<long> AssetsLedgerDirIds { get; } = [];
    public string AssetsLedgerWorkerType { get; set; } = ""; // "" | fulltime | parttime
    public string AssetsLedgerOperationSource { get; set; } = ""; // "" | normal_upload | supplement
    public string AssetsLedgerSupplementDate { get; set; } = "";
    public string AssetsLedgerCreatedDate { get; set; } = "";
    public List<string> AssetsLedgerUploadDays { get; private set; } = [];
    public string AssetsUploadDifficultyClass { get; set; } = "";
    public string AssetsUploadOrderNo { get; set; } = "";
    public string AssetsUploadNotes { get; set; } = "";

    // ---- 跨目录批量作品文件夹暂存区（对齐 40def955 / 367494a2 / 70ac94b2） ----
    public sealed class StagedWorkFolder
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string FolderName { get; init; } = "";
        public string LocalPath { get; init; } = "";
        public long? UploadDirectoryId { get; set; }
        public string DifficultyClass { get; set; } = "";
        public List<LocalUploadCandidate> Candidates { get; init; } = [];
        public long TotalBytes => Candidates.Sum(c => c.SizeBytes);
    }

    public List<StagedWorkFolder> StagedWorkFolders { get; } = [];

    // ---- 实时数据集合 ----
    public List<TaskAssetGroupDto> AssetSkuGroups { get; private set; } = [];
    public TaskAssetGroupDto? SelectedSkuGroupDetail { get; private set; }
    public List<TaskAssetGroupRevisionDto> SelectedSkuGroupRevisions { get; private set; } = [];

    public List<WorkbenchDriveDirectoryDto> DriveDirectories { get; private set; } = [];
    public List<WorkbenchDriveFolderDto> DriveFolders { get; private set; } = [];
    public List<WorkbenchDriveFileFullDto> DriveFilesFull { get; private set; } = [];
    public HashSet<long> SelectedDriveFileIds { get; } = [];

    public List<MaterialFolderRowDto> MaterialFolders { get; private set; } = [];
    public List<SystemAssetRowDto> MaterialFiles { get; private set; } = [];
    public List<ClientMaterialRowDto> ClientMaterials { get; private set; } = [];
    public List<OverviewSearchRowDto> OverviewSearchResults { get; private set; } = [];
    public List<WorkbenchBatchJobDto> AssetBatchJobs { get; private set; } = [];

    public List<WorkbenchSubmissionRowDto> AssetSubmissions { get; private set; } = [];
    public List<WorkbenchUploadDirectoryDto> AdminUploadDirectories { get; private set; } = [];
    public List<DifficultyClassDto> AssetDifficultyClasses { get; private set; } = [];

    // ---- 下载中心、缩略图二级本地缓存与内网加速 ----
    public List<DownloadTransferItem> Downloads { get; private set; } = [];
    public bool LanMediaProbing { get; private set; }
    public string LanMediaStatusText { get; private set; } = "云端直连";
    private readonly SemaphoreSlim _thumbLoadSlots = new(8, 8);
    public event Action? DownloadsTicked;
    public event Action? LocalFilesPickRequested;
    public event Action<string, List<UploadedSessionItem>, string?, string?, string?>? MonthRolloverConfirmRequested;

    public static string DriveThumbKey(long fileId) => $"drive:{fileId}";
    public static string MaterialThumbKey(SystemAssetRowDto mat) => $"mat:{mat.SourceType}:{mat.Id}:{mat.ResourceId}";
    public static string ClientMaterialThumbKey(long materialId) => $"cm:{materialId}";
    public static string UrlThumbKey(string url) => $"url:{url}";

    public bool TryGetCachedDriveThumb(long fileId, out byte[]? bytes) => LocalMediaCache.TryGetMemoryThumb(DriveThumbKey(fileId), out bytes);
    public bool TryGetCachedMaterialThumb(SystemAssetRowDto mat, out byte[]? bytes) => LocalMediaCache.TryGetMemoryThumb(MaterialThumbKey(mat), out bytes);
    public bool TryGetCachedClientMaterialThumb(long materialId, out byte[]? bytes) => LocalMediaCache.TryGetMemoryThumb(ClientMaterialThumbKey(materialId), out bytes);
    public bool TryGetCachedUrlThumb(string url, out byte[]? bytes) => LocalMediaCache.TryGetMemoryThumb(UrlThumbKey(url), out bytes);

    public static bool CanAttemptDriveThumb(WorkbenchDriveFileFullDto f)
    {
        var ext = Path.GetExtension(f.OriginalFilename).ToLowerInvariant();
        if (ext is ".psb" or ".psd")
            return f.PreviewStatus is "ready" or "pending" or "processing";
        var mime = (f.MimeType ?? "").ToLowerInvariant();
        if (mime == "application/pdf") return true;
        if (mime.StartsWith("image/", StringComparison.Ordinal))
            return !mime.Contains("photoshop", StringComparison.Ordinal) && !mime.Contains("vnd.adobe", StringComparison.Ordinal);
        return ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".pdf";
    }

    public static bool CanAttemptMaterialThumb(SystemAssetRowDto mat)
    {
        if (!string.IsNullOrWhiteSpace(mat.PreviewUrl) || mat.PreviewAvailable) return true;
        var mime = (mat.MimeType ?? "").ToLowerInvariant();
        if (mime.StartsWith("image/", StringComparison.Ordinal) || mime == "application/pdf") return true;
        var name = mat.OriginalFilename ?? mat.FileName ?? mat.DisplayTitle ?? "";
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff" or ".psd" or ".psb" or ".pdf";
    }

    public static bool CanAttemptClientMaterialThumb(ClientMaterialRowDto mat)
    {
        if (mat.PreviewAvailable) return true;
        var mime = (mat.MimeTypeSnapshot ?? "").ToLowerInvariant();
        if (mime.StartsWith("image/", StringComparison.Ordinal) || mime == "application/pdf") return true;
        var ext = Path.GetExtension(mat.FilenameSnapshot ?? "").ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".psd" or ".psb" or ".pdf";
    }

    private async Task<byte[]?> FetchAndNormalizeThumbAsync(string cacheKey, string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            LocalMediaCache.PutThumb(cacheKey, null);
            return null;
        }
        var raw = await Api.Transfer.DownloadPreviewImageBytesAsync(url!, maxBytes: 24 * 1024 * 1024, ct: ct).ConfigureAwait(false);
        if (raw is not { Length: > 0 })
        {
            LocalMediaCache.PutThumb(cacheKey, null);
            return null;
        }
        // 如果是原始 PDF 字节流，调用 WinRT PdfDocument 把第 1 页直接渲染成高清 PNG 缩略图并落盘！
        if (LocalMediaCache.LooksLikePdf(raw))
        {
            var png = await LocalMediaCache.TryRenderPdfFirstPagePngAsync(raw, 360).ConfigureAwait(false);
            LocalMediaCache.PutThumb(cacheKey, png);
            return png;
        }
        LocalMediaCache.PutThumb(cacheKey, raw);
        return raw;
    }

    public async Task<byte[]?> LoadDriveThumbBytesAsync(WorkbenchDriveFileFullDto file, CancellationToken ct = default)
    {
        var key = DriveThumbKey(file.Id);
        if (LocalMediaCache.TryGetThumb(key, out var cached)) return cached;
        if (!CanAttemptDriveThumb(file))
        {
            LocalMediaCache.PutThumb(key, null);
            return null;
        }
        try
        {
            await _thumbLoadSlots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (LocalMediaCache.TryGetThumb(key, out var again)) return again;
                var prev = await Api.Workbench.GetFilePreviewAsync(file.Id, ct).ConfigureAwait(false);
                var url = !string.IsNullOrWhiteSpace(prev?.PreviewUrl) ? prev!.PreviewUrl : prev?.DownloadUrl;
                return await FetchAndNormalizeThumbAsync(key, url, ct).ConfigureAwait(false);
            }
            finally { _thumbLoadSlots.Release(); }
        }
        catch { return null; }
    }

    public async Task<byte[]?> LoadMaterialThumbBytesAsync(SystemAssetRowDto mat, CancellationToken ct = default)
    {
        var key = MaterialThumbKey(mat);
        if (LocalMediaCache.TryGetThumb(key, out var cached)) return cached;
        if (!CanAttemptMaterialThumb(mat))
        {
            LocalMediaCache.PutThumb(key, null);
            return null;
        }
        try
        {
            await _thumbLoadSlots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (LocalMediaCache.TryGetThumb(key, out var again)) return again;
                var url = mat.PreviewUrl;
                if (string.IsNullOrWhiteSpace(url))
                {
                    MediaDeliveryInfoDto? info = null;
                    if (!string.IsNullOrWhiteSpace(mat.ResourceId) && string.Equals(mat.SourceType, "external", StringComparison.OrdinalIgnoreCase))
                    {
                        try { info = await Api.AssetResources.PreviewExternalAssetAsync(mat.ResourceId!, "thumbnail", ct).ConfigureAwait(false); } catch { }
                    }
                    else if (mat.Id > 0)
                    {
                        try { info = await Api.AssetResources.PreviewSystemAssetAsync(mat.Id, "thumbnail", ct).ConfigureAwait(false); } catch { }
                        if (string.IsNullOrWhiteSpace(info?.DownloadUrl))
                        {
                            try { info = await Api.AssetResources.PreviewSystemAssetAsync(mat.Id, "preview", ct).ConfigureAwait(false); } catch { }
                        }
                    }
                    url = info?.DownloadUrl;
                }
                return await FetchAndNormalizeThumbAsync(key, url, ct).ConfigureAwait(false);
            }
            finally { _thumbLoadSlots.Release(); }
        }
        catch { return null; }
    }

    public async Task<byte[]?> LoadClientMaterialThumbBytesAsync(ClientMaterialRowDto mat, CancellationToken ct = default)
    {
        var key = ClientMaterialThumbKey(mat.Id);
        if (LocalMediaCache.TryGetThumb(key, out var cached)) return cached;
        if (!CanAttemptClientMaterialThumb(mat))
        {
            LocalMediaCache.PutThumb(key, null);
            return null;
        }
        try
        {
            await _thumbLoadSlots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (LocalMediaCache.TryGetThumb(key, out var again)) return again;
                MediaDeliveryInfoDto? info = null;
                try { info = await Api.AssetResources.PreviewClientMaterialAsync(mat.Id, "thumbnail", ct).ConfigureAwait(false); } catch { }
                if (string.IsNullOrWhiteSpace(info?.DownloadUrl))
                {
                    try { info = await Api.AssetResources.PreviewClientMaterialAsync(mat.Id, "preview", ct).ConfigureAwait(false); } catch { }
                }
                return await FetchAndNormalizeThumbAsync(key, info?.DownloadUrl, ct).ConfigureAwait(false);
            }
            finally { _thumbLoadSlots.Release(); }
        }
        catch { return null; }
    }

    public async Task<byte[]?> LoadUrlThumbBytesAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var key = UrlThumbKey(url);
        if (LocalMediaCache.TryGetThumb(key, out var cached)) return cached;
        try
        {
            await _thumbLoadSlots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (LocalMediaCache.TryGetThumb(key, out var again)) return again;
                return await FetchAndNormalizeThumbAsync(key, url, ct).ConfigureAwait(false);
            }
            finally { _thumbLoadSlots.Release(); }
        }
        catch { return null; }
    }

    // ---- 统一权限能力检查（主站 + 工作台双源合并） ----
    public bool HasWorkbenchAccess =>
        string.Equals(LiveSession?.WorkbenchEntry?.State, "ready", StringComparison.OrdinalIgnoreCase);

    public bool IsWorkbenchAdmin =>
        LiveSession?.WorkbenchBootstrap?.IsAdmin == true
        || LiveSession?.WorkbenchBootstrap?.Access?.IsAdminShell == true
        || LiveSession?.User?.FrontendAccess?.IsSuperAdmin == true;

    public bool HasWorkbenchRole(params string[] roles)
    {
        if (LiveSession?.User?.FrontendAccess?.IsSuperAdmin == true || LiveSession?.OaActor?.SuperAdmin == true)
            return true;
        var set = LiveSession?.WorkbenchBootstrap?.Access?.AssetRoles;
        if (set == null || set.Count == 0) return false;
        return roles.Any(r => set.Any(x => string.Equals(x, r, StringComparison.OrdinalIgnoreCase)));
    }

    public bool HasWorkbenchCapability(params string[] caps)
    {
        if (LiveSession?.User?.FrontendAccess?.IsSuperAdmin == true || LiveSession?.OaActor?.SuperAdmin == true)
            return true;
        var list = LiveSession?.WorkbenchBootstrap?.Capabilities;
        var accList = LiveSession?.WorkbenchBootstrap?.Access?.Capabilities;
        return caps.Any(c =>
            (list != null && list.Any(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)))
            || (accList != null && accList.Any(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase))));
    }

    public bool CanManageUploadDirectories =>
        IsWorkbenchAdmin || HasWorkbenchRole("asset_manager", "super_admin");

    public bool CanPublishClientMaterials =>
        IsWorkbenchAdmin || HasWorkbenchRole("asset_manager", "super_admin") || HasWorkbenchCapability("asset.publish", "client_materials.manage");

    /// <summary>成品素材库「管理」或原工作台发布权，可上架/下架/移除客户端素材。</summary>
    public bool CanGovernClientMaterials =>
        CanPublishClientMaterials
        || string.Equals(GetAppAccessLevel(AppGrantCodes.MaterialLibrary), AppGrantLevels.Manage, StringComparison.OrdinalIgnoreCase);

    /// <summary>资产管理员，或定制交稿台「管理」，可配置交稿目录。</summary>
    public bool CanConfigureUploadDirectories =>
        CanManageUploadDirectories
        || string.Equals(GetAppAccessLevel(AppGrantCodes.CustomDelivery), AppGrantLevels.Manage, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 进入成品素材库时，把交稿台专属 Tab/分区收回。
    /// 不触发 ModuleDataChanged，由视图在状态真正变化后刷新一次，避免重建循环。
    /// </summary>
    public void EnsureMaterialLibraryMode()
    {
        var tab = AssetsActiveTab;
        var zone = AssetsDriveZone;
        var librarySurface = string.Equals(tab, "sku", StringComparison.Ordinal)
            || (string.Equals(tab, "drive", StringComparison.Ordinal)
                && zone is "materials" or "client_materials" or "overview_search");
        if (librarySurface) return;

        if (!HasWorkbenchAccess)
            AssetsActiveTab = "sku";
        else
        {
            AssetsActiveTab = "drive";
            AssetsDriveZone = "materials";
        }
        SelectedDriveFileIds.Clear();
    }

    /// <summary>
    /// 进入定制交稿台时，把成品素材库专属 Tab/分区收回。
    /// 不触发 ModuleDataChanged，由视图在状态真正变化后刷新一次，避免重建循环。
    /// </summary>
    public void EnsureCustomDeliveryMode()
    {
        var tab = AssetsActiveTab;
        var zone = AssetsDriveZone;
        var deliverySurface = tab is "upload" or "ledger" or "dirs"
            || (string.Equals(tab, "drive", StringComparison.Ordinal)
                && string.Equals(zone, "upload_dirs", StringComparison.Ordinal));
        if (deliverySurface) return;

        AssetsActiveTab = "drive";
        AssetsDriveZone = "upload_dirs";
        SelectedDriveFileIds.Clear();
    }

    public (int Running, int Failed, int Done) DownloadSummary => (
        Downloads.Count(d => d.State == "下载中"),
        Downloads.Count(d => d.State == "失败"),
        Downloads.Count(d => d.State == "完成"));

    public void RequestLocalFilesPick() => LocalFilesPickRequested?.Invoke();

    private void ClearAssetsErrorBanner()
    {
        if (_moduleBanners.TryGetValue(OaModule.Assets, out var cur) && cur.State == ModuleAccessState.Error)
            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
    }

    public void SetAssetsActiveTab(string tab)
    {
        if (AssetsActiveTab == tab) return;
        AssetsActiveTab = tab;
        ClearAssetsErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void SetAssetsDriveZone(string zone)
    {
        if (AssetsDriveZone == zone) return;
        AssetsDriveZone = zone;
        SelectedDriveFileIds.Clear();
        ClearAssetsErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void SetAssetsBrowseDirectory(long? dirId, bool unassigned = false)
    {
        AssetsActiveTab = "drive";
        AssetsDriveZone = "upload_dirs";
        AssetsBrowseDirectoryId = unassigned ? null : dirId;
        AssetsBrowseUnassigned = unassigned;
        AssetsDriveFolderPath = "";
        AssetsSearchQuery = "";
        SelectedDriveFileIds.Clear();
        ClearAssetsErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void NavigateDriveFolder(string path)
    {
        AssetsDriveFolderPath = path ?? "";
        SelectedDriveFileIds.Clear();
        ClearAssetsErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void NavigateMaterialFolder(string path)
    {
        AssetsMaterialPath = path ?? "";
        ClearAssetsErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void ToggleSelectDriveFile(long fileId)
    {
        if (!SelectedDriveFileIds.Add(fileId))
            SelectedDriveFileIds.Remove(fileId);
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    public void ClearDriveSelection()
    {
        SelectedDriveFileIds.Clear();
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    public async Task ToggleLanMediaAccelerationAsync()
    {
        if (LanMediaProbing) return;
        if (Settings.LanMediaAccelerationEnabled)
        {
            Settings.LanMediaAccelerationEnabled = false;
            Api.MediaDelivery.LanEnabled = false;
            LanMediaStatusText = "云端直连";
            ModuleDataChanged?.Invoke(OaModule.Assets);
            ChromeChanged?.Invoke();
            ShowToast("已切换为云端下载", "info");
            return;
        }

        LanMediaProbing = true;
        LanMediaStatusText = "正在探测公司内网网关…";
        ModuleDataChanged?.Invoke(OaModule.Assets);

        try
        {
            var ready = await Api.MediaDelivery.ProbeLanMediaAsync(forceCheck: true).ConfigureAwait(false);
            RunOnUi(() =>
            {
                LanMediaProbing = false;
                if (ready)
                {
                    Settings.LanMediaAccelerationEnabled = true;
                    Api.MediaDelivery.LanEnabled = true;
                    LanMediaStatusText = "内网高速已就绪";
                    ShowToast("已启用公司内网文件服务加速（media-cache）", "checkmark");
                }
                else
                {
                    Settings.LanMediaAccelerationEnabled = false;
                    Api.MediaDelivery.LanEnabled = false;
                    LanMediaStatusText = "内网不可达 · 云端直连";
                    ShowToast("未检测到公司内网文件服务，将继续使用云端通道", "warn");
                }
                ModuleDataChanged?.Invoke(OaModule.Assets);
                ChromeChanged?.Invoke();
            });
        }
        catch
        {
            RunOnUi(() =>
            {
                LanMediaProbing = false;
                LanMediaStatusText = "云端直连";
                ModuleDataChanged?.Invoke(OaModule.Assets);
            });
        }
    }

    // ---- 目录浏览短时内存缓存（60s TTL）与元数据字典缓存（180s TTL），显著降低服务端 DB 查询压力 ----
    private static readonly TimeSpan AssetsDirBrowseCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan AssetsMetaCacheTtl = TimeSpan.FromSeconds(180);
    private DateTimeOffset _assetsMetaLoadedAt = DateTimeOffset.MinValue;
    private readonly ConcurrentDictionary<string, (List<WorkbenchDriveFolderDto> Folders, List<WorkbenchDriveFileFullDto> Files, DateTimeOffset At)> _driveBrowseCache = new();
    private readonly ConcurrentDictionary<string, (List<MaterialFolderRowDto> Folders, List<SystemAssetRowDto> Files, DateTimeOffset At)> _materialBrowseCache = new();
    private readonly ConcurrentDictionary<string, (List<ClientMaterialRowDto> Items, List<WorkbenchBatchJobDto> Jobs, DateTimeOffset At)> _clientMaterialsCache = new();
    private readonly ConcurrentDictionary<string, (List<TaskAssetGroupDto> Items, DateTimeOffset At)> _skuGroupsCache = new();

    /// <summary>清空资产中心目录与列表缓存（手动点刷新、上传、重命名、移动、删除、上下架或切账号时调用）。</summary>
    public void InvalidateAssetsBrowseCache(bool includeMeta = false)
    {
        _driveBrowseCache.Clear();
        _materialBrowseCache.Clear();
        _clientMaterialsCache.Clear();
        _skuGroupsCache.Clear();
        if (includeMeta) _assetsMetaLoadedAt = DateTimeOffset.MinValue;
    }

    public async Task RefreshUnifiedAssetsWorkbenchAsync(bool force = false)
    {
        if (!IsLiveConnected) return;
        if (force) InvalidateAssetsBrowseCache(includeMeta: true);

        Api.MediaDelivery.LanEnabled = Settings.LanMediaAccelerationEnabled;
        LanMediaStatusText = Settings.LanMediaAccelerationEnabled
            ? (Api.MediaDelivery.LastProbeAvailable ? "内网高速已就绪" : "内网加速已开启")
            : "云端直连";

        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Assets, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        try
        {
            var entryState = LiveSession?.WorkbenchEntry?.State;
            var workbenchReady = string.IsNullOrEmpty(entryState) || string.Equals(entryState, "ready", StringComparison.OrdinalIgnoreCase);

            if (!workbenchReady && AssetsActiveTab != "sku")
            {
                // 非工作台成员仍可访问主站 SKU 资产库
                AssetsActiveTab = "sku";
            }

            var metaFresh = !force
                && DriveDirectories.Count > 0
                && (DateTimeOffset.UtcNow - _assetsMetaLoadedAt) < AssetsMetaCacheTtl;

            if (!metaFresh)
            {
                SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Loading, "正在同步设计资产数据..."));

                var uploadDirsTask = workbenchReady
                    ? SafeCallAsync(() => Api.Workbench.ListUploadDirectoriesAsync())
                    : Task.FromResult<List<WorkbenchUploadDirectoryDto>?>([]);
                var driveDirsTask = workbenchReady
                    ? SafeCallAsync(() => Api.Workbench.ListDriveDirectoriesAsync())
                    : Task.FromResult<List<WorkbenchDriveDirectoryDto>?>([]);
                var diffTask = workbenchReady
                    ? SafeCallAsync(() => Api.WorkbenchPricing.ListDifficultyClassesAsync(admin: false))
                    : Task.FromResult<List<DifficultyClassDto>?>([]);

                await Task.WhenAll(uploadDirsTask, driveDirsTask, diffTask).ConfigureAwait(false);

                var uDirs = uploadDirsTask.Result ?? [];
                var dDirs = driveDirsTask.Result ?? [];
                var diffs = diffTask.Result ?? [];

                RunOnUi(() =>
                {
                    _uploadDirectories = uDirs;
                    DriveDirectories = dDirs;
                    AssetDifficultyClasses = diffs;
                    if (ActiveUploadDirectoryId == null && uDirs.Count > 0)
                        ActiveUploadDirectoryId = uDirs[0].Id;
                    if (string.IsNullOrWhiteSpace(AssetsUploadDifficultyClass) && diffs.Count > 0)
                        AssetsUploadDifficultyClass = diffs[0].Code;
                });
                _assetsMetaLoadedAt = DateTimeOffset.UtcNow;
            }

            await LoadCurrentAssetsTabCoreAsync(workbenchReady, force).ConfigureAwait(false);
            _moduleLastLoaded[OaModule.Assets] = DateTimeOffset.UtcNow;
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshUnifiedAssetsWorkbench", ex);
            SetModuleErrorBanner(OaModule.Assets, ex);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshUnifiedAssetsWorkbench", ex);
            SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Error, "设计资产加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Assets] = 0;
        }
    }

    private long _assetsTabLoadSeq;

    public async Task RefreshActiveAssetsTabAsync(bool force = false)
    {
        if (!IsLiveConnected) return;
        if (force) InvalidateAssetsBrowseCache(includeMeta: false);
        var seq = Interlocked.Increment(ref _assetsTabLoadSeq);
        try
        {
            var entryState = LiveSession?.WorkbenchEntry?.State;
            var workbenchReady = string.IsNullOrEmpty(entryState) || string.Equals(entryState, "ready", StringComparison.OrdinalIgnoreCase);
            await LoadCurrentAssetsTabCoreAsync(workbenchReady, force).ConfigureAwait(false);
        }
        catch (YongboApiException ex)
        {
            if (Volatile.Read(ref _assetsTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshActiveAssetsTab", ex);
            SetModuleErrorBanner(OaModule.Assets, ex);
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _assetsTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshActiveAssetsTab", ex);
            SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Error, "设计资产加载失败", FormatUserFriendlyError(ex)));
        }
    }

    private async Task LoadCurrentAssetsTabCoreAsync(bool workbenchReady, bool force = false)
    {
        var now = DateTimeOffset.UtcNow;
        switch (AssetsActiveTab)
        {
            case "sku":
            {
                var skuKey = (AssetsSkuQuery ?? "").Trim();
                if (!force && _skuGroupsCache.TryGetValue(skuKey, out var cachedSku) && (now - cachedSku.At) < AssetsDirBrowseCacheTtl)
                {
                    RunOnUi(() =>
                    {
                        AssetSkuGroups = cachedSku.Items;
                        _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                        ModuleDataChanged?.Invoke(OaModule.Assets);
                    });
                    break;
                }

                var groupsResp = await Api.Resources.ListResourceGroupsAsync(
                    q: string.IsNullOrWhiteSpace(skuKey) ? null : skuKey,
                    page: 1,
                    pageSize: 40).ConfigureAwait(false);
                var items = groupsResp?.Items ?? [];
                if (_skuGroupsCache.Count >= 40) _skuGroupsCache.Clear();
                _skuGroupsCache[skuKey] = (items, DateTimeOffset.UtcNow);
                RunOnUi(() =>
                {
                    AssetSkuGroups = items;
                    _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Assets);
                });
                break;
            }

            case "drive":
            {
                if (!workbenchReady)
                {
                    SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(
                        ModuleAccessState.Restricted,
                        "当前账号未开通素材工作台",
                        LiveSession?.WorkbenchEntry?.Message ?? "您仍可切换到「SKU 资产库」查看主站商品资产。"));
                    return;
                }

                if (AssetsDriveZone == "upload_dirs")
                {
                    if (!string.IsNullOrWhiteSpace(AssetsSearchQuery))
                    {
                        var searched = await Api.Workbench.SearchDriveAsync(AssetsSearchQuery.Trim(), page: 1, pageSize: 60).ConfigureAwait(false);
                        RunOnUi(() =>
                        {
                            DriveFolders = [];
                            DriveFilesFull = searched.Data;
                            _liveDriveFiles = searched.Data.Select(ToLegacyDriveFile).ToList();
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                    else if (AssetsBrowseDirectoryId == null && !AssetsBrowseUnassigned && string.IsNullOrWhiteSpace(AssetsDriveFolderPath))
                    {
                        // 「全部目录」根目录直接展示各上传目录大文件夹卡片，避免全库数万文件跨目录扫描超时
                        RunOnUi(() =>
                        {
                            DriveFolders = [];
                            DriveFilesFull = [];
                            _liveDriveFiles = [];
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                    else
                    {
                        var driveKey = $"{AssetsBrowseDirectoryId?.ToString() ?? "all"}|{(AssetsBrowseUnassigned ? 1 : 0)}|{AssetsDriveFolderPath}";
                        if (!force && _driveBrowseCache.TryGetValue(driveKey, out var cachedDrive) && (now - cachedDrive.At) < AssetsDirBrowseCacheTtl)
                        {
                            RunOnUi(() =>
                            {
                                DriveFolders = cachedDrive.Folders;
                                DriveFilesFull = cachedDrive.Files;
                                _liveDriveFiles = cachedDrive.Files.Select(ToLegacyDriveFile).ToList();
                                _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                                ModuleDataChanged?.Invoke(OaModule.Assets);
                            });
                            break;
                        }

                        var browse = await Api.Workbench.BrowseDriveFolderAsync(
                            dirId: AssetsBrowseDirectoryId,
                            unassigned: AssetsBrowseUnassigned,
                            path: string.IsNullOrWhiteSpace(AssetsDriveFolderPath) ? null : AssetsDriveFolderPath,
                            page: 1,
                            pageSize: 60).ConfigureAwait(false);
                        if (_driveBrowseCache.Count >= 60) _driveBrowseCache.Clear();
                        _driveBrowseCache[driveKey] = (browse.Folders, browse.Files, DateTimeOffset.UtcNow);
                        RunOnUi(() =>
                        {
                            DriveFolders = browse.Folders;
                            DriveFilesFull = browse.Files;
                            _liveDriveFiles = browse.Files.Select(ToLegacyDriveFile).ToList();
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                }
                else if (AssetsDriveZone == "materials")
                {
                    if (!string.IsNullOrWhiteSpace(AssetsSearchQuery))
                    {
                        var sys = await Api.AssetResources.SearchSystemAssetsAsync(
                            q: AssetsSearchQuery.Trim(),
                            source: AssetsMaterialSource,
                            formatCategory: AssetsMaterialFormat,
                            page: 1,
                            pageSize: 50).ConfigureAwait(false);
                        RunOnUi(() =>
                        {
                            MaterialFolders = [];
                            MaterialFiles = sys.Items;
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                    else
                    {
                        var matKey = $"{AssetsMaterialPath}|{AssetsMaterialSource}|{AssetsMaterialFormat}";
                        if (!force && _materialBrowseCache.TryGetValue(matKey, out var cachedMat) && (now - cachedMat.At) < AssetsDirBrowseCacheTtl)
                        {
                            RunOnUi(() =>
                            {
                                MaterialFolders = cachedMat.Folders;
                                MaterialFiles = cachedMat.Files;
                                _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                                ModuleDataChanged?.Invoke(OaModule.Assets);
                            });
                            break;
                        }

                        var browse = await Api.AssetResources.BrowseMaterialsAsync(
                            path: string.IsNullOrWhiteSpace(AssetsMaterialPath) ? null : AssetsMaterialPath,
                            source: AssetsMaterialSource,
                            formatCategory: AssetsMaterialFormat,
                            page: 1,
                            pageSize: 50).ConfigureAwait(false);
                        if (_materialBrowseCache.Count >= 60) _materialBrowseCache.Clear();
                        _materialBrowseCache[matKey] = (browse.Folders, browse.Files, DateTimeOffset.UtcNow);
                        RunOnUi(() =>
                        {
                            MaterialFolders = browse.Folders;
                            MaterialFiles = browse.Files;
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                }
                else if (AssetsDriveZone == "client_materials")
                {
                    var cmKey = $"{(AssetsSearchQuery ?? "").Trim()}|{(CanGovernClientMaterials ? 1 : 0)}";
                    if (!force && _clientMaterialsCache.TryGetValue(cmKey, out var cachedCm) && (now - cachedCm.At) < AssetsDirBrowseCacheTtl)
                    {
                        RunOnUi(() =>
                        {
                            ClientMaterials = cachedCm.Items;
                            AssetBatchJobs = cachedCm.Jobs;
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                        break;
                    }

                    var res = await Api.AssetResources.SearchClientMaterialsAsync(
                        q: string.IsNullOrWhiteSpace(AssetsSearchQuery) ? null : AssetsSearchQuery.Trim(),
                        admin: CanGovernClientMaterials,
                        page: 1,
                        pageSize: 50).ConfigureAwait(false);
                    var jobs = CanGovernClientMaterials
                        ? await SafeCallAsync(() => Api.AssetResources.ListBatchJobsAsync(page: 1, pageSize: 10)).ConfigureAwait(false)
                        : null;
                    var jobList = jobs?.Items ?? [];
                    if (_clientMaterialsCache.Count >= 30) _clientMaterialsCache.Clear();
                    _clientMaterialsCache[cmKey] = (res.Items, jobList, DateTimeOffset.UtcNow);
                    RunOnUi(() =>
                    {
                        ClientMaterials = res.Items;
                        AssetBatchJobs = jobList;
                        _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                        ModuleDataChanged?.Invoke(OaModule.Assets);
                    });
                }
                else if (AssetsDriveZone == "overview_search")
                {
                    if (string.IsNullOrWhiteSpace(AssetsSearchQuery))
                    {
                        RunOnUi(() =>
                        {
                            OverviewSearchResults = [];
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                    else
                    {
                        var ov = await Api.Workbench.OverviewSearchAsync(AssetsSearchQuery.Trim(), page: 1, pageSize: 40).ConfigureAwait(false);
                        RunOnUi(() =>
                        {
                            OverviewSearchResults = ov.Items;
                            _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                            ModuleDataChanged?.Invoke(OaModule.Assets);
                        });
                    }
                }
                break;
            }

            case "upload":
            {
                if (!workbenchReady)
                {
                    SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前账号未开通上传工作台"));
                    return;
                }
                var myMonths = await SafeCallAsync(() => Api.WorkbenchSettlement.GetMySupplementMonthsAsync()).ConfigureAwait(false);
                RunOnUi(() =>
                {
                    MySupplementMonths = myMonths ?? [];
                    _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Assets);
                });
                break;
            }

            case "ledger":
            {
                if (!workbenchReady)
                {
                    SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Restricted, "当前账号无权查看上传台账"));
                    return;
                }
                var dirIdsList = AssetsLedgerDirIds.Count > 0 ? AssetsLedgerDirIds.ToList() : null;
                var workerType = string.IsNullOrWhiteSpace(AssetsLedgerWorkerType) ? null : AssetsLedgerWorkerType.Trim();
                var opSource = string.IsNullOrWhiteSpace(AssetsLedgerOperationSource) ? null : AssetsLedgerOperationSource.Trim();
                var suppDate = string.IsNullOrWhiteSpace(AssetsLedgerSupplementDate) ? null : AssetsLedgerSupplementDate.Trim();
                var createdDay = string.IsNullOrWhiteSpace(AssetsLedgerCreatedDate) ? null : AssetsLedgerCreatedDate.Trim();

                var subTask = SafeCallAsync(() => Api.Workbench.ListSubmissionsAsync(
                    businessMonth: string.IsNullOrWhiteSpace(AssetsLedgerMonth) ? null : AssetsLedgerMonth,
                    page: 1,
                    pageSize: 40));
                var filesTask = SafeCallAsync(() => Api.Workbench.ListDriveFilesFullAsync(
                    dirId: dirIdsList == null ? AssetsBrowseDirectoryId : null,
                    q: string.IsNullOrWhiteSpace(AssetsSearchQuery) ? null : AssetsSearchQuery.Trim(),
                    workerType: workerType,
                    operationSource: opSource,
                    createdFrom: createdDay,
                    createdTo: createdDay,
                    page: 1,
                    pageSize: 60,
                    dirIds: dirIdsList,
                    supplementDate: suppDate));
                var daysTask = SafeCallAsync(() => Api.Workbench.ListDriveUploadDaysAsync(
                    month: string.IsNullOrWhiteSpace(AssetsLedgerMonth) ? DriveUploadPlanner.CurrentBusinessMonth() : AssetsLedgerMonth,
                    dirId: dirIdsList == null ? AssetsBrowseDirectoryId : null,
                    dirIds: dirIdsList,
                    workerType: workerType,
                    supplementDate: suppDate,
                    operationSource: opSource,
                    q: string.IsNullOrWhiteSpace(AssetsSearchQuery) ? null : AssetsSearchQuery.Trim()));
                await Task.WhenAll(subTask, filesTask, daysTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    AssetSubmissions = subTask.Result?.Data ?? [];
                    DriveFilesFull = filesTask.Result?.Data ?? [];
                    AssetsLedgerUploadDays = daysTask.Result ?? [];
                    _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Assets);
                });
                break;
            }

            case "dirs":
            {
                if (!CanConfigureUploadDirectories)
                {
                    SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅资产管理员可配置上传目录"));
                    return;
                }
                var dirs = await Api.WorkbenchAdmin.ListUploadDirectoriesAdminAsync().ConfigureAwait(false);
                RunOnUi(() =>
                {
                    AdminUploadDirectories = dirs;
                    _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Assets);
                });
                break;
            }
        }
    }

    public async Task LoadSkuGroupDetailAsync(long groupId)
    {
        try
        {
            var detailTask = Api.Resources.GetResourceGroupAsync(groupId);
            var revTask = Api.Resources.ListGroupRevisionsAsync(groupId, page: 1, pageSize: 20);
            await Task.WhenAll(detailTask, revTask).ConfigureAwait(false);
            RunOnUi(() =>
            {
                SelectedSkuGroupDetail = detailTask.Result;
                SelectedSkuGroupRevisions = revTask.Result?.Items ?? [];
                ModuleDataChanged?.Invoke(OaModule.Assets);
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"加载 SKU 资源组详情失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    // ---- 完整递归上传 + 按顶层目录计件分组 + POST /submissions 闭环 ----

    public void QueueLocalCandidatesForUploadAndSubmit(
        string batchLabel,
        IReadOnlyList<LocalUploadCandidate> candidates,
        int skippedCount = 0)
    {
        if (!IsLiveConnected) return;
        if (candidates.Count == 0)
        {
            ShowToast($"「{batchLabel}」中没有可上传的有效文件" + (skippedCount > 0 ? $"（已过滤 {skippedCount} 个空文件或隐藏文件）" : ""), "warn");
            return;
        }

        var uploadBatchId = Guid.NewGuid().ToString("N");
        var dirId = ActiveUploadDirectoryId;
        var diff = AssetsUploadDifficultyClass;
        var orderNo = AssetsUploadOrderNo;
        var notes = AssetsUploadNotes;
        var expectedMonth = DriveUploadPlanner.CurrentBusinessMonth();

        var batchItems = new List<UploadItem>(candidates.Count);
        foreach (var c in candidates)
        {
            var item = new UploadItem
            {
                Name = c.DisplayName,
                RelativePath = c.RelativePath,
                Size = FormatBytes(c.SizeBytes),
                SizeBytes = c.SizeBytes,
                Progress = 0,
                State = "上传中",
                SourcePath = c.FullPath,
                UploadBatchId = uploadBatchId,
                IsFolderUpload = c.IsFolderUpload,
                UploadDirectoryId = dirId,
                DifficultyClass = diff,
                OrderNo = orderNo
            };
            Uploads.Insert(0, item);
            batchItems.Add(item);
        }

        UploadsTicked?.Invoke();
        ChromeChanged?.Invoke();
        var skipHint = skippedCount > 0 ? $"（已过滤 {skippedCount} 个系统/隐藏文件）" : "";
        ShowToast($"已开始直传「{batchLabel}」共 {batchItems.Count} 个文件{skipHint}，完成后自动生成计件提交单", "upload");

        _ = ExecuteUploadBatchAndSubmitAsync(batchItems, expectedMonth, diff, orderNo, notes);
    }

    /// <summary>对齐 40def955 / 367494a2 / 70ac94b2：将多个本地作品文件夹加入跨目录暂存区，支持逐个指定目标目录后合并单次提交。</summary>
    public void StageLocalFoldersForMultiDirUpload(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var defaultDir = UploadDirectories.FirstOrDefault(d => d.Id == ActiveUploadDirectoryId) ?? UploadDirectories.FirstOrDefault();
        var added = 0;
        var totalSkipped = 0;

        foreach (var rawPath in paths.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (StagedWorkFolders.Any(f => string.Equals(f.LocalPath, rawPath, StringComparison.OrdinalIgnoreCase)))
                continue;
            var (valid, skipped) = DriveUploadPlanner.EnumerateLocalPaths([rawPath]);
            totalSkipped += skipped;
            if (valid.Count == 0) continue;

            var name = Path.GetFileName(rawPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(name)) name = rawPath;
            StagedWorkFolders.Add(new StagedWorkFolder
            {
                FolderName = name,
                LocalPath = rawPath,
                UploadDirectoryId = defaultDir?.Id,
                DifficultyClass = defaultDir?.DifficultyClass ?? AssetsUploadDifficultyClass,
                Candidates = valid
            });
            added++;
        }

        if (added > 0)
        {
            var skipText = totalSkipped > 0 ? $"（已过滤 {totalSkipped} 个系统文件）" : "";
            ShowToast($"已添加 {added} 个作品到跨目录批量提交区{skipText}，可分别为每个作品指定目录后统一提交", "info");
            ModuleDataChanged?.Invoke(OaModule.Assets);
        }
        else
        {
            ShowToast("未发现可新增的有效作品文件（或已在列表中）", "info");
        }
    }

    public void SetStagedFolderDirectory(string stagedId, long dirId)
    {
        var folder = StagedWorkFolders.FirstOrDefault(x => x.Id == stagedId);
        var dir = UploadDirectories.FirstOrDefault(d => d.Id == dirId);
        if (folder == null || dir == null) return;
        folder.UploadDirectoryId = dir.Id;
        folder.DifficultyClass = dir.DifficultyClass;
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    public void RemoveStagedFolder(string stagedId)
    {
        StagedWorkFolders.RemoveAll(x => x.Id == stagedId);
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    public void ClearStagedFolders()
    {
        StagedWorkFolders.Clear();
        ModuleDataChanged?.Invoke(OaModule.Assets);
    }

    public void SubmitAllStagedFolders()
    {
        if (!IsLiveConnected || StagedWorkFolders.Count == 0) return;
        var expectedMonth = DriveUploadPlanner.CurrentBusinessMonth();
        var orderNo = string.IsNullOrWhiteSpace(AssetsUploadOrderNo) ? null : AssetsUploadOrderNo.Trim();
        var notes = string.IsNullOrWhiteSpace(AssetsUploadNotes) ? null : AssetsUploadNotes.Trim();
        var batchItems = new List<UploadItem>();

        foreach (var folder in StagedWorkFolders)
        {
            var folderBatchId = $"folder-{Guid.NewGuid():N}";
            var dirId = folder.UploadDirectoryId ?? ActiveUploadDirectoryId;
            var diff = !string.IsNullOrWhiteSpace(folder.DifficultyClass)
                ? folder.DifficultyClass
                : (UploadDirectories.FirstOrDefault(d => d.Id == dirId)?.DifficultyClass ?? AssetsUploadDifficultyClass);

            foreach (var c in folder.Candidates)
            {
                var item = new UploadItem
                {
                    Id = $"up-{Guid.NewGuid():N}",
                    Name = c.DisplayName,
                    RelativePath = c.RelativePath,
                    Size = FormatBytes(c.SizeBytes),
                    SizeBytes = c.SizeBytes,
                    Progress = 0,
                    State = "上传中",
                    SourcePath = c.FullPath,
                    UploadBatchId = folderBatchId,
                    IsFolderUpload = c.IsFolderUpload,
                    UploadDirectoryId = dirId,
                    DifficultyClass = diff,
                    OrderNo = orderNo
                };
                Uploads.Insert(0, item);
                batchItems.Add(item);
            }
        }

        var folderCount = StagedWorkFolders.Count;
        StagedWorkFolders.Clear();
        UploadsTicked?.Invoke();
        ChromeChanged?.Invoke();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        ShowToast($"已开始跨目录批量直传 {folderCount} 个作品（共 {batchItems.Count} 个文件），完成后合并生成计件提交单", "upload");

        _ = ExecuteUploadBatchAndSubmitAsync(batchItems, expectedMonth, AssetsUploadDifficultyClass, orderNo, notes);
    }

    private async Task ExecuteUploadBatchAndSubmitAsync(
        List<UploadItem> batchItems,
        string expectedBusinessMonth,
        string? difficultyClass,
        string? orderNo,
        string? notes)
    {
        var uploadedSessions = new ConcurrentBag<UploadedSessionItem>();

        var tasks = batchItems.Select(async item =>
        {
            if (string.IsNullOrWhiteSpace(item.SourcePath) || !File.Exists(item.SourcePath))
            {
                RunOnUi(() => { item.State = "失败"; item.ErrorMessage = "本地文件不存在"; UploadsTicked?.Invoke(); });
                return;
            }

            var cts = new CancellationTokenSource();
            _activeUploadCts[item] = cts;
            try
            {
                await _liveUploadSlots.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    var progress = new Progress<double>(pct =>
                    {
                        RunOnUi(() => { item.Progress = Math.Clamp(pct, 1, 99); UploadsTicked?.Invoke(); });
                    });

                    var completed = await Api.Workbench.UploadLocalFileAsync(
                        item.SourcePath,
                        item.UploadDirectoryId ?? ActiveUploadDirectoryId,
                        progress,
                        cts.Token,
                        relativePath: item.RelativePath,
                        isFolderUpload: item.IsFolderUpload,
                        uploadBatchId: item.UploadBatchId,
                        expectedBusinessMonth: expectedBusinessMonth).ConfigureAwait(false);

                    uploadedSessions.Add(new UploadedSessionItem(
                        item.Id,
                        item.RelativePath,
                        completed.SessionId,
                        item.UploadBatchId,
                        item.UploadBatchId,
                        item.DifficultyClass));

                    RunOnUi(() =>
                    {
                        item.UploadSessionId = completed.SessionId;
                        item.BackendFileId = completed.Id;
                        item.Progress = 99;
                        item.State = "待建单";
                        UploadsTicked?.Invoke();
                    });
                }
                finally { _liveUploadSlots.Release(); }
            }
            catch (OperationCanceledException)
            {
                RunOnUi(() => { item.State = "失败"; item.ErrorMessage = "已取消"; UploadsTicked?.Invoke(); });
            }
            catch (YongboApiException ex)
            {
                RunOnUi(() => { item.State = "失败"; item.ErrorMessage = ex.UserFriendlyMessage; UploadsTicked?.Invoke(); });
            }
            catch (Exception ex)
            {
                CrashLogger.Log("WorkspaceStore.ExecuteUploadBatchAndSubmit", ex);
                RunOnUi(() => { item.State = "失败"; item.ErrorMessage = FormatUserFriendlyError(ex); UploadsTicked?.Invoke(); });
            }
            finally
            {
                _activeUploadCts.TryRemove(item, out _);
                cts.Dispose();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var readyList = uploadedSessions.ToList();
        if (readyList.Count == 0)
        {
            RunOnUi(() =>
            {
                ShowToast("本批文件未能完成直传，失败项已保留可重试", "warn");
                ChromeChanged?.Invoke();
            });
            return;
        }

        await FinalizeSubmissionForSessionsAsync(batchItems, readyList, expectedBusinessMonth, difficultyClass, orderNo, notes, monthRolloverAck: false).ConfigureAwait(false);
    }

    public async Task FinalizeSubmissionForSessionsAsync(
        List<UploadItem>? batchItems,
        List<UploadedSessionItem> sessions,
        string expectedBusinessMonth,
        string? difficultyClass,
        string? orderNo,
        string? notes,
        bool monthRolloverAck)
    {
        try
        {
            var detail = await Api.Workbench.SubmitUploadedSessionsAsync(
                sessions,
                difficultyClass: difficultyClass,
                orderNo: orderNo,
                notes: notes,
                expectedBusinessMonth: expectedBusinessMonth,
                monthRolloverAck: monthRolloverAck).ConfigureAwait(false);

            var subNo = detail?.Submission?.SubmissionNo ?? $"#{detail?.Submission?.Id}";
            var subId = detail?.Submission?.Id;

            RunOnUi(() =>
            {
                if (batchItems != null)
                {
                    var okIds = sessions.Select(s => s.SessionId).ToHashSet();
                    foreach (var it in batchItems.Where(x => x.UploadSessionId != null && okIds.Contains(x.UploadSessionId)))
                    {
                        it.Progress = 100;
                        it.State = "完成";
                        it.SubmissionId = subId;
                    }
                }
                UploadsTicked?.Invoke();
                ChromeChanged?.Invoke();
                ShowToast($"直传并入库成功！已生成计件提交单 {subNo}（{sessions.Count} 个文件）", "checkmark");
                if (Settings.SystemNotificationsEnabled)
                    SystemNotificationRequested?.Invoke("永箔设计资产", $"已生成提交单 {subNo}（{sessions.Count} 个文件）");
            });

            InvalidateAssetsBrowseCache(includeMeta: true);
            _ = RefreshActiveAssetsTabAsync(force: true);
        }
        catch (YongboApiException ex) when (!monthRolloverAck && DriveUploadPlanner.IsMonthRolloverConfirmationRequired(ex))
        {
            RunOnUi(() =>
            {
                MonthRolloverConfirmRequested?.Invoke(expectedBusinessMonth, sessions, difficultyClass, orderNo, notes);
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.FinalizeSubmissionForSessions", ex);
            RunOnUi(() =>
            {
                if (batchItems != null)
                {
                    foreach (var it in batchItems.Where(x => x.State == "待建单"))
                    {
                        it.State = "失败";
                        it.ErrorMessage = $"提交单生成失败：{FormatUserFriendlyError(ex)}";
                    }
                }
                UploadsTicked?.Invoke();
                ShowToast($"文件已直传，但提交单生成失败：{FormatUserFriendlyError(ex)}", "warn");
            });
        }
    }

    // ---- 下载中心任务调度 ----

    public Task EnqueueDownloadAsync(string fileName, string url, long fileSize = 0, string deliveryChannel = "云端", string? targetFolder = null)
        => EnqueueDownloadAndReturnPathAsync(fileName, url, fileSize, deliveryChannel, targetFolder);

    public async Task<string?> EnqueueDownloadAndReturnPathAsync(string fileName, string url, long fileSize = 0, string deliveryChannel = "云端", string? targetFolder = null)
    {
        var safeName = SanitizeLocalFileName(fileName);
        var downloadsDir = string.IsNullOrWhiteSpace(targetFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA")
            : targetFolder!;
        Directory.CreateDirectory(downloadsDir);

        var destPath = Path.Combine(downloadsDir, safeName);
        if (File.Exists(destPath))
        {
            var baseName = Path.GetFileNameWithoutExtension(safeName);
            var ext = Path.GetExtension(safeName);
            destPath = Path.Combine(downloadsDir, $"{baseName}_{DateTime.Now:HHmmss}{ext}");
        }

        var item = new DownloadTransferItem
        {
            FileName = safeName,
            SourceUrl = url,
            SavePath = destPath,
            FileSize = fileSize,
            Progress = 1,
            State = "下载中",
            DeliveryChannel = deliveryChannel
        };

        RunOnUi(() =>
        {
            Downloads.Insert(0, item);
            DownloadsTicked?.Invoke();
            ChromeChanged?.Invoke();
            ShowToast($"开始下载「{safeName}」（{deliveryChannel}）", "download");
        });

        try
        {
            var progress = new Progress<double>(pct =>
            {
                RunOnUi(() => { item.Progress = Math.Clamp(pct, 1, 99); DownloadsTicked?.Invoke(); });
            });
            var bytes = await Api.Transfer.DownloadToFileAsync(url, destPath, progress).ConfigureAwait(false);
            RunOnUi(() =>
            {
                item.FileSize = bytes;
                item.Progress = 100;
                item.State = "完成";
                DownloadsTicked?.Invoke();
                ChromeChanged?.Invoke();
                ShowToast($"已下载「{safeName}」到 {downloadsDir}", "checkmark");
            });
            return destPath;
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.EnqueueDownload", ex);
            RunOnUi(() =>
            {
                item.State = "失败";
                item.ErrorMessage = FormatUserFriendlyError(ex);
                DownloadsTicked?.Invoke();
                ChromeChanged?.Invoke();
                ShowToast($"下载失败：{item.ErrorMessage}", "warn");
            });
            return null;
        }
    }

    public async Task DownloadDriveFileAsync(WorkbenchDriveFileFullDto file)
    {
        try
        {
            var meta = await Api.Workbench.GetFileDownloadAsync(file.Id).ConfigureAwait(false);
            if (meta == null || string.IsNullOrWhiteSpace(meta.DownloadUrl))
            {
                RunOnUi(() => ShowToast("未获取到下载地址", "warn"));
                return;
            }
            await EnqueueDownloadAsync(meta.Filename ?? file.EffectiveName, meta.DownloadUrl, meta.FileSize, "网盘云端").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"获取下载链接失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task DownloadMaterialAssetAsync(SystemAssetRowDto asset)
    {
        try
        {
            MediaDeliveryInfoDto info;
            if (!string.IsNullOrWhiteSpace(asset.ResourceId) && string.Equals(asset.SourceType, "external", StringComparison.OrdinalIgnoreCase))
                info = await Api.AssetResources.DownloadExternalAssetAsync(asset.ResourceId!).ConfigureAwait(false);
            else
                info = await Api.AssetResources.DownloadSystemAssetAsync(asset.Id).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            {
                RunOnUi(() => ShowToast("文件暂未就绪或无下载地址", "warn"));
                return;
            }
            var channel = info.UsedLan ? "公司内网加速" : "云端";
            await EnqueueDownloadAsync(string.IsNullOrWhiteSpace(info.Filename) ? asset.DisplayTitle : info.Filename, info.DownloadUrl!, info.FileSize, channel).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"下载素材失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task DownloadClientMaterialAsync(ClientMaterialRowDto mat)
    {
        try
        {
            var info = await Api.AssetResources.DownloadClientMaterialAsync(mat.Id).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            {
                RunOnUi(() => ShowToast("发布素材无可用下载链接", "warn"));
                return;
            }
            var channel = info.UsedLan ? "公司内网加速" : "云端";
            await EnqueueDownloadAsync(string.IsNullOrWhiteSpace(info.Filename) ? mat.FilenameSnapshot : info.Filename, info.DownloadUrl!, info.FileSize, channel).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"下载素材失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task BatchDownloadSelectedDriveFilesAsync()
    {
        var ids = SelectedDriveFileIds.ToList();
        if (ids.Count == 0) { ShowToast("请先勾选要下载的文件", "info"); return; }
        try
        {
            var manifest = await Api.Workbench.BatchDownloadFilesAsync(ids).ConfigureAwait(false);
            foreach (var it in manifest.Items)
            {
                if (!string.IsNullOrWhiteSpace(it.DownloadUrl))
                    _ = EnqueueDownloadAsync(it.Filename, it.DownloadUrl, it.FileSize, "批量下载");
            }
            RunOnUi(() => ShowToast($"已加入 {manifest.Items.Count} 个下载任务", "download"));
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"批量下载失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public void ClearCompletedDownloads()
    {
        var removed = Downloads.RemoveAll(d => d.State == "完成");
        if (removed > 0)
        {
            DownloadsTicked?.Invoke();
            ChromeChanged?.Invoke();
            ShowToast($"已清理 {removed} 条已完成下载记录", "checkmark");
        }
    }

    public static void OpenLocalPathInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public static string SanitizeLocalFileName(string name)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? "download.bin" : name.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars())
            clean = clean.Replace(ch, '_');
        return clean;
    }

    private static WorkbenchDriveFileDto ToLegacyDriveFile(WorkbenchDriveFileFullDto f) => new()
    {
        Id = f.Id,
        SubmissionId = f.SubmissionId,
        SubmissionNo = f.SubmissionNo,
        OwnerUserId = f.OwnerUserId,
        OwnerName = f.OwnerName,
        UploadDirectoryId = f.UploadDirectoryId,
        UploadDirectoryName = f.UploadDirectoryName,
        DifficultyClass = f.DifficultyClass,
        OrderNo = f.OrderNo,
        OriginalFilename = f.OriginalFilename,
        DisplayName = f.DisplayName,
        RelativePath = f.RelativePath,
        FileType = f.FileType,
        MimeType = f.MimeType,
        FileSize = f.FileSize,
        PreviewStatus = f.PreviewStatus,
        QcStatus = f.QcStatus,
        BusinessMonth = f.BusinessMonth
    };
}
