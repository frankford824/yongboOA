using System.Collections.Concurrent;
using System.Diagnostics;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.State;

/// <summary>
/// 统一「设计资产」域状态管理（5 大子工作台 + 完整上传提交闭环 + 压缩包浏览 + 全站搜索 + 下载中心 + 内网加速）。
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
    public string AssetsUploadDifficultyClass { get; set; } = "";
    public string AssetsUploadOrderNo { get; set; } = "";
    public string AssetsUploadNotes { get; set; } = "";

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

    // ---- 下载中心与内网加速 ----
    public List<DownloadTransferItem> Downloads { get; private set; } = [];
    public bool LanMediaProbing { get; private set; }
    public string LanMediaStatusText { get; private set; } = "云端直连";
    public event Action? DownloadsTicked;
    public event Action? LocalFilesPickRequested;
    public event Action<string, List<UploadedSessionItem>, string?, string?, string?>? MonthRolloverConfirmRequested;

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

    public (int Running, int Failed, int Done) DownloadSummary => (
        Downloads.Count(d => d.State == "下载中"),
        Downloads.Count(d => d.State == "失败"),
        Downloads.Count(d => d.State == "完成"));

    public void RequestLocalFilesPick() => LocalFilesPickRequested?.Invoke();

    public void SetAssetsActiveTab(string tab)
    {
        if (AssetsActiveTab == tab) return;
        AssetsActiveTab = tab;
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void SetAssetsDriveZone(string zone)
    {
        if (AssetsDriveZone == zone) return;
        AssetsDriveZone = zone;
        SelectedDriveFileIds.Clear();
        ModuleDataChanged?.Invoke(OaModule.Assets);
        _ = RefreshActiveAssetsTabAsync();
    }

    public void SetAssetsBrowseDirectory(long? dirId, bool unassigned = false)
    {
        AssetsBrowseDirectoryId = unassigned ? null : dirId;
        AssetsBrowseUnassigned = unassigned;
        AssetsDriveFolderPath = "";
        SelectedDriveFileIds.Clear();
        _ = RefreshActiveAssetsTabAsync();
    }

    public void NavigateDriveFolder(string path)
    {
        AssetsDriveFolderPath = path ?? "";
        SelectedDriveFileIds.Clear();
        _ = RefreshActiveAssetsTabAsync();
    }

    public void NavigateMaterialFolder(string path)
    {
        AssetsMaterialPath = path ?? "";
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

    public async Task RefreshUnifiedAssetsWorkbenchAsync()
    {
        if (!IsLiveConnected) return;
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

            await LoadCurrentAssetsTabCoreAsync(workbenchReady).ConfigureAwait(false);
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

    public async Task RefreshActiveAssetsTabAsync()
    {
        if (!IsLiveConnected) return;
        try
        {
            var entryState = LiveSession?.WorkbenchEntry?.State;
            var workbenchReady = string.IsNullOrEmpty(entryState) || string.Equals(entryState, "ready", StringComparison.OrdinalIgnoreCase);
            await LoadCurrentAssetsTabCoreAsync(workbenchReady).ConfigureAwait(false);
        }
        catch (YongboApiException ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshActiveAssetsTab", ex);
            SetModuleErrorBanner(OaModule.Assets, ex);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceStore.RefreshActiveAssetsTab", ex);
            SetModuleBanner(OaModule.Assets, new ModuleStatusBanner(ModuleAccessState.Error, "设计资产加载失败", FormatUserFriendlyError(ex)));
        }
    }

    private async Task LoadCurrentAssetsTabCoreAsync(bool workbenchReady)
    {
        switch (AssetsActiveTab)
        {
            case "sku":
            {
                var groupsResp = await Api.Resources.ListResourceGroupsAsync(
                    q: string.IsNullOrWhiteSpace(AssetsSkuQuery) ? null : AssetsSkuQuery.Trim(),
                    page: 1,
                    pageSize: 40).ConfigureAwait(false);
                var items = groupsResp?.Items ?? [];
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
                    else
                    {
                        var browse = await Api.Workbench.BrowseDriveFolderAsync(
                            dirId: AssetsBrowseDirectoryId,
                            unassigned: AssetsBrowseUnassigned,
                            path: string.IsNullOrWhiteSpace(AssetsDriveFolderPath) ? null : AssetsDriveFolderPath,
                            page: 1,
                            pageSize: 60).ConfigureAwait(false);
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
                        var browse = await Api.AssetResources.BrowseMaterialsAsync(
                            path: string.IsNullOrWhiteSpace(AssetsMaterialPath) ? null : AssetsMaterialPath,
                            source: AssetsMaterialSource,
                            formatCategory: AssetsMaterialFormat,
                            page: 1,
                            pageSize: 50).ConfigureAwait(false);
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
                    var res = await Api.AssetResources.SearchClientMaterialsAsync(
                        q: string.IsNullOrWhiteSpace(AssetsSearchQuery) ? null : AssetsSearchQuery.Trim(),
                        admin: CanPublishClientMaterials,
                        page: 1,
                        pageSize: 50).ConfigureAwait(false);
                    var jobs = CanPublishClientMaterials
                        ? await SafeCallAsync(() => Api.AssetResources.ListBatchJobsAsync(page: 1, pageSize: 10)).ConfigureAwait(false)
                        : null;
                    RunOnUi(() =>
                    {
                        ClientMaterials = res.Items;
                        AssetBatchJobs = jobs?.Items ?? [];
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
                var subTask = SafeCallAsync(() => Api.Workbench.ListSubmissionsAsync(
                    businessMonth: string.IsNullOrWhiteSpace(AssetsLedgerMonth) ? null : AssetsLedgerMonth,
                    page: 1,
                    pageSize: 40));
                var filesTask = SafeCallAsync(() => Api.Workbench.ListDriveFilesFullAsync(
                    dirId: AssetsBrowseDirectoryId,
                    q: string.IsNullOrWhiteSpace(AssetsSearchQuery) ? null : AssetsSearchQuery.Trim(),
                    page: 1,
                    pageSize: 50));
                await Task.WhenAll(subTask, filesTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    AssetSubmissions = subTask.Result?.Data ?? [];
                    DriveFilesFull = filesTask.Result?.Data ?? [];
                    _moduleBanners[OaModule.Assets] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Assets);
                });
                break;
            }

            case "dirs":
            {
                if (!CanManageUploadDirectories)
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
                        item.UploadBatchId));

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

            _ = RefreshActiveAssetsTabAsync();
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

    public async Task EnqueueDownloadAsync(string fileName, string url, long fileSize = 0, string deliveryChannel = "云端", string? targetFolder = null)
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
