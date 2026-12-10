using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.State;

/// <summary>
/// 统一「计件结算」域状态管理（7 大子工作台 + 脱敏隐藏态精确处理 + 批次生命周期 + 出错纠错导入 + 补录 + 计件统计 + 5 类计价规则与批量重算 + 定级审计）。
/// </summary>
public sealed partial class WorkspaceStore
{
    // ---- 计件结算子 Tab 与过滤参数 ----
    public string SettleActiveTab { get; private set; } = "my"; // my | monthly | errors | supplements | stats | pricing | profiles
    public string SettlePricingSubTab { get; private set; } = "price_matrix"; // difficulty | price_matrix | deduction | welfare | promo | reprice
    public string SettleBusinessMonth { get; set; } = DriveUploadPlanner.CurrentBusinessMonth();
    public string SettleStatsWorkerFilter { get; set; } = "all"; // all | fulltime | parttime
    public string SettleProfilesQuery { get; set; } = "";
    public bool SettleProfilesHideDisabled { get; set; } = true;
    public string SettleEventsTypeFilter { get; set; } = "";
    public string SettleEventsViewMode { get; set; } = "deletions"; // all | deletions
    public string SettleEventsDateFilter { get; set; } = "";

    // ---- 补录台账多维筛选（对齐 38475819） ----
    public string SettleSuppDifficultyFilter { get; set; } = "";
    public string SettleSuppStatusFilter { get; set; } = "";
    public string SettleSuppOrderQuery { get; set; } = "";
    public string SettleSuppDateFrom { get; set; } = "";
    public string SettleSuppDateTo { get; set; } = "";

    // ---- 批量重算多人范围与确认回执（对齐 ef6b5eb2） ----
    public HashSet<long> SettleRepriceSelectedPayeeIds { get; } = [];
    public BatchRepriceResultDto? LastBatchRepriceReceipt { get; private set; }
    public string? LastBatchRepriceReceiptSummary { get; private set; }

    // ---- 批次生成 / 确认失败的克制诊断提示（指出缺失资料的人员及具体缺项） ----
    public sealed record SettlementMissingProfileIssue(
        long UserId,
        string DisplayName,
        List<string> MissingFields,
        AssetWorkbenchProfileDto? Profile);

    public sealed class SettlementBatchIssueNotice
    {
        public string Title { get; init; } = "";
        public string Summary { get; init; } = "";
        public List<SettlementMissingProfileIssue> Issues { get; init; } = [];
        public bool Expanded { get; set; }
    }

    public SettlementBatchIssueNotice? MonthlyBatchIssueNotice { get; private set; }

    // ---- 个人收入与隐藏态 ----
    public MySettlementAccessState MySettlementState { get; private set; } = MySettlementAccessState.Visible;
    public string? MySettlementHiddenMessage { get; private set; }
    public WorkbenchMySettlementFullDto? MySettlementDetail { get; private set; }
    public List<string> MySupplementMonths { get; private set; } = [];

    // ---- 管理员全套数据 ----
    public SettlementPreviewDto? CurrentMonthPreview { get; private set; }
    public List<SettlementBatchFullDto> SettlementBatchesFull { get; private set; } = [];
    public SettlementBatchDetailDto? SelectedBatchDetail { get; private set; }
    public long? SelectedBatchId { get; private set; }

    public List<ErrorImportBatchDto> ErrorImportBatches { get; private set; } = [];
    public ErrorImportBatchDto? SelectedErrorImportDetail { get; private set; }
    public QualityActualDeductionsResponseDto? QualityActualDeductions { get; private set; }

    public List<SupplementPermissionDto> SupplementPermissions { get; private set; } = [];
    public List<SettlementSupplementDto> SettlementSupplements { get; private set; } = [];
    public HashSet<long> SelectedSupplementIds { get; } = [];

    public SettlementReportDto? CurrentSettlementReport { get; private set; }

    // ---- 5 类计价规则与批量重算 ----
    public List<DifficultyClassDto> PricingDifficultyClasses { get; private set; } = [];
    public List<PriceMatrixRowDto> PricingMatrixRows { get; private set; } = [];
    public List<DeductionRuleRowDto> PricingDeductionRules { get; private set; } = [];
    public List<WelfareRuleRowDto> PricingWelfareRules { get; private set; } = [];
    public List<PromoCouponRowDto> PricingPromoCoupons { get; private set; } = [];
    public BatchRepricePreviewDto? LastBatchRepricePreview { get; private set; }
    public BatchRepriceScopeDto? LastBatchRepriceScope { get; private set; }

    // ---- 定级与审计 ----
    public List<AssetWorkbenchProfileDto> WorkbenchProfiles { get; private set; } = [];
    public List<WorkbenchEventDto> WorkbenchAuditEvents { get; private set; } = [];

    // ---- 计件结算权限门禁 ----
    public bool IsSuperAdminUser =>
        LiveSession?.User?.FrontendAccess?.IsSuperAdmin == true
        || LiveSession?.OaActor?.SuperAdmin == true
        || HasWorkbenchRole("super_admin");

    public bool IsSettlementAdmin =>
        IsSuperAdminUser || HasWorkbenchRole("asset_settlement");

    public bool IsPricingAdmin =>
        IsSuperAdminUser || HasWorkbenchRole("asset_template_admin", "asset_settlement");

    public bool IsProfileAdmin =>
        IsSuperAdminUser || HasWorkbenchRole("hr_admin", "asset_settlement");

    public bool IsPersonalSettlementExplicitlyHidden =>
        LiveSession?.WorkbenchBootstrap?.Profile?.SettlementVisible == false
        || MySettlementState == MySettlementAccessState.HiddenByPolicy;

    // ---- 计件结算短时缓存（60s TTL）与请求序号防竞态 ----
    private static readonly TimeSpan SettleTabCacheTtl = TimeSpan.FromSeconds(60);
    private readonly Dictionary<string, DateTimeOffset> _settleTabCacheAt = new(StringComparer.Ordinal);
    private long _settleTabLoadSeq;

    public void ClearSettlementState()
    {
        _settleTabCacheAt.Clear();
        MySettlementState = MySettlementAccessState.Visible;
        MySettlementHiddenMessage = null;
        MySettlementDetail = null;
        MySupplementMonths = [];
        CurrentMonthPreview = null;
        SettlementBatchesFull = [];
        SelectedBatchDetail = null;
        SelectedBatchId = null;
        ErrorImportBatches = [];
        SelectedErrorImportDetail = null;
        QualityActualDeductions = null;
        SupplementPermissions = [];
        SettlementSupplements = [];
        SelectedSupplementIds.Clear();
        CurrentSettlementReport = null;
        PricingDifficultyClasses = [];
        PricingMatrixRows = [];
        PricingDeductionRules = [];
        PricingWelfareRules = [];
        PricingPromoCoupons = [];
        LastBatchRepricePreview = null;
        LastBatchRepriceScope = null;
        LastBatchRepriceReceipt = null;
        LastBatchRepriceReceiptSummary = null;
        MonthlyBatchIssueNotice = null;
        SettleRepriceSelectedPayeeIds.Clear();
        WorkbenchProfiles = [];
        WorkbenchAuditEvents = [];
        SettlementMetrics = [];
    }

    public void ClearBatchRepriceReceipt()
    {
        LastBatchRepriceReceipt = null;
        LastBatchRepriceReceiptSummary = null;
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    public void DismissMonthlyBatchIssueNotice()
    {
        MonthlyBatchIssueNotice = null;
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    public void ToggleMonthlyBatchIssueExpanded()
    {
        if (MonthlyBatchIssueNotice == null) return;
        MonthlyBatchIssueNotice.Expanded = !MonthlyBatchIssueNotice.Expanded;
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    /// <summary>生成结算批次；若失败则自动诊断当月涉及人员的缺项资料并输出克制摘要。</summary>
    public async Task GenerateSettlementBatchWithDiagnosticsAsync()
    {
        var month = SettleBusinessMonth;
        try
        {
            var batch = await Api.WorkbenchSettlement.GenerateBatchAsync(month).ConfigureAwait(false);
            RunOnUi(() =>
            {
                MonthlyBatchIssueNotice = null;
                ShowToast($"已生成结算批次 {batch?.BatchNo}", "checkmark");
            });
            await RefreshActiveSettlementTabAsync(force: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var notice = await BuildBatchFailureNoticeAsync(isConfirmAction: false, month, ex, targetBatchPayees: null).ConfigureAwait(false);
            RunOnUi(() =>
            {
                MonthlyBatchIssueNotice = notice;
                ShowToast(notice.Title, "warn");
                ModuleDataChanged?.Invoke(OaModule.Settle);
            });
        }
    }

    /// <summary>确认锁定结算批次；若因人员资料不全等原因失败，则精准列出具体缺项人员供克制展示。</summary>
    public async Task ConfirmSettlementBatchWithDiagnosticsAsync(SettlementBatchFullDto batch)
    {
        try
        {
            await Api.WorkbenchSettlement.ConfirmBatchAsync(batch.Id).ConfigureAwait(false);
            RunOnUi(() =>
            {
                MonthlyBatchIssueNotice = null;
                ShowToast($"批次 {batch.BatchNo} 已确认锁定", "checkmark");
            });
            await RefreshActiveSettlementTabAsync(force: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var payees = SelectedBatchDetail?.Batch?.Id == batch.Id
                ? SelectedBatchDetail.PayrollRows.Select(r => r.PayeeUserId).Distinct().ToList()
                : null;
            var notice = await BuildBatchFailureNoticeAsync(isConfirmAction: true, batch.BusinessMonth, ex, payees).ConfigureAwait(false);
            RunOnUi(() =>
            {
                MonthlyBatchIssueNotice = notice;
                ShowToast(notice.Title, "warn");
                ModuleDataChanged?.Invoke(OaModule.Settle);
            });
        }
    }

    private async Task<SettlementBatchIssueNotice> BuildBatchFailureNoticeAsync(
        bool isConfirmAction,
        string businessMonth,
        Exception ex,
        List<long>? targetBatchPayees)
    {
        var apiEx = ex as YongboApiException;
        var rawMsg = apiEx?.Info.Message ?? ex.Message ?? "";
        var flaggedPayeeId = apiEx?.Info.TryGetDetailInt64("payee_user_id");

        // 收集当月/该批次涉及的人员 ID
        var candidateIds = new List<long>();
        void AddId(long id) { if (id > 0 && !candidateIds.Contains(id)) candidateIds.Add(id); }
        if (flaggedPayeeId.HasValue) AddId(flaggedPayeeId.Value);
        if (targetBatchPayees != null) foreach (var id in targetBatchPayees) AddId(id);
        if (CurrentMonthPreview?.PayrollRows != null) foreach (var r in CurrentMonthPreview.PayrollRows) AddId(r.PayeeUserId);
        if (SelectedBatchDetail?.PayrollRows != null) foreach (var r in SelectedBatchDetail.PayrollRows) AddId(r.PayeeUserId);

        // 补拉工作台档案以便精准识别缺项（仅拉一次，容错）
        var profiles = WorkbenchProfiles.ToList();
        if (profiles.Count == 0 && (IsProfileAdmin || IsSettlementAdmin))
        {
            var fetched = await SafeCallAsync(() => Api.WorkbenchAdmin.ListProfilesAsync(page: 1, pageSize: 200)).ConfigureAwait(false);
            if (fetched?.Data is { Count: > 0 } list)
            {
                profiles = list;
                RunOnUi(() => WorkbenchProfiles = list);
            }
        }
        var profByUid = profiles.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.First());

        // 若后端明确点名某 payee_user_id 且列表未命中，单独拉该人档案
        if (flaggedPayeeId.HasValue && !profByUid.ContainsKey(flaggedPayeeId.Value))
        {
            var single = await SafeCallAsync(() => Api.WorkbenchAdmin.GetProfileAsync(flaggedPayeeId.Value)).ConfigureAwait(false);
            if (single != null) profByUid[flaggedPayeeId.Value] = single;
        }

        // 若没有拿到当月预览人员（例如全部未定级未定价），回退检查全部在用档案中资料不全的人
        if (candidateIds.Count == 0 && profiles.Count > 0)
        {
            foreach (var prof in profiles.Where(x => !x.AccessDisabled))
                AddId(prof.UserId);
        }

        var issues = new List<SettlementMissingProfileIssue>();
        foreach (var uid in candidateIds)
        {
            profByUid.TryGetValue(uid, out var prof);
            var missing = InspectMissingFieldsForProfile(prof);
            if (missing.Count == 0 && flaggedPayeeId == uid)
                missing.Add("收款/实名资料未完善");
            if (missing.Count > 0)
            {
                var name = prof != null && !string.IsNullOrWhiteSpace(prof.RealName)
                    ? (string.IsNullOrWhiteSpace(prof.PersonnelNo) ? prof.RealName : $"{prof.RealName} ({prof.PersonnelNo})")
                    : ResolveSettlementPayeeName(uid);
                issues.Add(new SettlementMissingProfileIssue(uid, name, missing, prof));
            }
        }

        var hasOpenGeneratedBatch = SettlementBatchesFull.Any(b =>
            string.Equals(b.BusinessMonth, businessMonth, StringComparison.OrdinalIgnoreCase)
            && string.Equals(b.Status, "generated", StringComparison.OrdinalIgnoreCase));

        var summary = TranslateSettlementBatchError(rawMsg, isConfirmAction, businessMonth, hasOpenGeneratedBatch, issues.Count);
        var title = isConfirmAction
            ? $"批次确认未通过（{businessMonth}）"
            : $"无法生成 {businessMonth} 结算批次";

        return new SettlementBatchIssueNotice
        {
            Title = title,
            Summary = summary,
            Issues = issues,
            Expanded = false
        };
    }

    public static List<string> InspectMissingFieldsForProfile(AssetWorkbenchProfileDto? prof)
    {
        if (prof == null) return ["未建工作台档案"];
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(prof.RealName)) missing.Add("真实姓名");
        if (string.IsNullOrWhiteSpace(prof.WorkerType) || string.IsNullOrWhiteSpace(prof.JobGrade)) missing.Add("工种/职级");
        if (string.IsNullOrWhiteSpace(prof.AlipayAccount)) missing.Add("支付宝账号");
        if (string.IsNullOrWhiteSpace(prof.IdCard) && !prof.PiiCompleted) missing.Add("身份证号");
        else if (!prof.PiiCompleted && missing.Count == 0) missing.Add("实名收款信息");
        return missing;
    }

    private static string TranslateSettlementBatchError(
        string rawMsg,
        bool isConfirmAction,
        string businessMonth,
        bool hasOpenGeneratedBatch,
        int issueCount)
    {
        var lower = (rawMsg ?? "").Trim().ToLowerInvariant();
        if (lower.Contains("payout profile is incomplete") || lower.Contains("profile not found"))
            return issueCount > 0
                ? $"检测到 {issueCount} 位收款人结算资料不完整，补齐后可重新操作。"
                : "部分收款人实名或收款资料不完整，请补全姓名、支付宝账号与身份证号。";

        if (lower.Contains("no settleable items or supplements"))
        {
            if (hasOpenGeneratedBatch)
                return $"{businessMonth} 待结算明细已归入当前「待确认」批次，请先确认锁定或取消现有批次，无需重复生成。";
            return issueCount > 0
                ? $"{businessMonth} 暂无可直接入批的已定价明细（同时发现 {issueCount} 位人员资料待完善，未定级作品不会进入可结算队列）。"
                : $"{businessMonth} 暂无已定价且未结算的计件明细或补录记录（请确认作品是否已完成定级计价或已被历史批次锁定）。";
        }

        if (lower.Contains("permission"))
            return "当前账号缺少结算批处理权限，请联系管理员授权。";

        if (!string.IsNullOrWhiteSpace(rawMsg))
            return issueCount > 0 ? $"{rawMsg}（另有 {issueCount} 位人员资料待补全）" : rawMsg;

        return isConfirmAction ? "批次确认未通过，请核对人员资料与批次状态。" : "批次生成未成功，请核对当月待结算明细与人员资料。";
    }

    public void InvalidateSettlementCache() => _settleTabCacheAt.Clear();

    private void ClearSettlementErrorBanner()
    {
        if (_moduleBanners.TryGetValue(OaModule.Settle, out var cur) && cur.State == ModuleAccessState.Error)
            _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
    }

    /// <summary>收集当前会话已知的计件人员选项（用于下拉选人，替代手填 UID）。</summary>
    public List<(long UserId, string Label)> GetSettlementPayeeOptions()
    {
        var map = new Dictionary<long, string>();
        foreach (var prof in WorkbenchProfiles)
        {
            if (prof.UserId <= 0) continue;
            var label = string.IsNullOrWhiteSpace(prof.PersonnelNo)
                ? $"{prof.RealName} (ID {prof.UserId})"
                : $"{prof.RealName} · {prof.PersonnelNo}";
            map[prof.UserId] = label;
        }
        void AddPayroll(IEnumerable<SettlementPayrollRowDto>? rows)
        {
            if (rows == null) return;
            foreach (var r in rows)
            {
                if (r.PayeeUserId <= 0 || map.ContainsKey(r.PayeeUserId)) continue;
                var name = string.IsNullOrWhiteSpace(r.PayeeName) ? $"用户 {r.PayeeUserId}" : r.PayeeName!;
                map[r.PayeeUserId] = string.IsNullOrWhiteSpace(r.PersonnelNo) ? name : $"{name} · {r.PersonnelNo}";
            }
        }
        AddPayroll(SelectedBatchDetail?.PayrollRows);
        AddPayroll(CurrentMonthPreview?.PayrollRows);
        if (CurrentSettlementReport?.Rows != null)
        {
            foreach (var r in CurrentSettlementReport.Rows)
            {
                if (r.PayeeUserId <= 0 || map.ContainsKey(r.PayeeUserId)) continue;
                var name = string.IsNullOrWhiteSpace(r.CreatorName) ? $"用户 {r.PayeeUserId}" : r.CreatorName;
                map[r.PayeeUserId] = string.IsNullOrWhiteSpace(r.PersonnelNo) ? name : $"{name} · {r.PersonnelNo}";
            }
        }
        return map.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
    }

    public string ResolveSettlementPayeeName(long userId)
    {
        var prof = WorkbenchProfiles.FirstOrDefault(x => x.UserId == userId);
        if (prof != null && !string.IsNullOrWhiteSpace(prof.RealName))
            return string.IsNullOrWhiteSpace(prof.PersonnelNo) ? prof.RealName : $"{prof.RealName} ({prof.PersonnelNo})";

        var pr = SelectedBatchDetail?.PayrollRows.FirstOrDefault(x => x.PayeeUserId == userId)
            ?? CurrentMonthPreview?.PayrollRows.FirstOrDefault(x => x.PayeeUserId == userId);
        if (pr != null && !string.IsNullOrWhiteSpace(pr.PayeeName))
            return string.IsNullOrWhiteSpace(pr.PersonnelNo) ? pr.PayeeName! : $"{pr.PayeeName} ({pr.PersonnelNo})";

        var sr = CurrentSettlementReport?.Rows.FirstOrDefault(x => x.PayeeUserId == userId);
        if (sr != null && !string.IsNullOrWhiteSpace(sr.CreatorName))
            return sr.CreatorName;

        return $"员工 #{userId}";
    }

    public void SetSettleActiveTab(string tab)
    {
        if (SettleActiveTab == tab) return;
        SettleActiveTab = tab;
        ClearSettlementErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Settle);
        _ = RefreshActiveSettlementTabAsync(force: false);
    }

    public void SetSettlePricingSubTab(string subTab)
    {
        if (SettlePricingSubTab == subTab) return;
        SettlePricingSubTab = subTab;
        ClearSettlementErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Settle);
        _ = RefreshActiveSettlementTabAsync(force: false);
    }

    public void SetSettleBusinessMonth(string month)
    {
        var normalized = (month ?? "").Trim();
        if (string.IsNullOrWhiteSpace(normalized) || SettleBusinessMonth == normalized) return;
        SettleBusinessMonth = normalized;
        SelectedBatchId = null;
        SelectedBatchDetail = null;
        SelectedErrorImportDetail = null;
        MonthlyBatchIssueNotice = null;
        ClearSettlementErrorBanner();
        ModuleDataChanged?.Invoke(OaModule.Settle);
        _ = RefreshActiveSettlementTabAsync(force: false);
    }

    public void ClearSelectedErrorImportDetail()
    {
        SelectedErrorImportDetail = null;
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    public void ToggleSelectSupplement(long id)
    {
        if (!SelectedSupplementIds.Add(id))
            SelectedSupplementIds.Remove(id);
        ModuleDataChanged?.Invoke(OaModule.Settle);
    }

    public async Task RefreshUnifiedSettlementAsync(bool force = false)
    {
        if (!IsLiveConnected) return;
        if (force) InvalidateSettlementCache();
        if (_moduleLoadingFlags.AddOrUpdate(OaModule.Settle, 1, (_, cur) => cur == 1 ? 2 : 1) == 2) return;

        var seq = Interlocked.Increment(ref _settleTabLoadSeq);
        try
        {
            var entryState = LiveSession?.WorkbenchEntry?.State;
            if (!string.IsNullOrEmpty(entryState) && !string.Equals(entryState, "ready", StringComparison.OrdinalIgnoreCase))
            {
                SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(
                    ModuleAccessState.Restricted,
                    "当前账号未开通计件结算工作台",
                    LiveSession?.WorkbenchEntry?.Message ?? LiveSession?.WorkbenchEntry?.Access?.DeniedReason ?? $"入口状态：{entryState}"));
                return;
            }

            SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Loading, "正在同步计件结算数据..."));

            // 若管理员登录且当前仍在默认 my 且被隐藏，自动定位到 monthly
            if (SettleActiveTab == "my" && IsSettlementAdmin && LiveSession?.WorkbenchBootstrap?.Profile?.SettlementVisible == false)
                SettleActiveTab = "monthly";

            await LoadCurrentSettlementTabCoreAsync(seq, force).ConfigureAwait(false);
            if (Volatile.Read(ref _settleTabLoadSeq) == seq)
                _moduleLastLoaded[OaModule.Settle] = DateTimeOffset.UtcNow;
        }
        catch (YongboApiException ex)
        {
            if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshUnifiedSettlement", ex);
            SetModuleErrorBanner(OaModule.Settle, ex);
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshUnifiedSettlement", ex);
            SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Error, "计件结算加载失败", FormatUserFriendlyError(ex)));
        }
        finally
        {
            _moduleLoadingFlags[OaModule.Settle] = 0;
        }
    }

    public async Task RefreshActiveSettlementTabAsync(bool force = false)
    {
        if (!IsLiveConnected) return;
        if (force) InvalidateSettlementCache();
        var seq = Interlocked.Increment(ref _settleTabLoadSeq);
        try
        {
            await LoadCurrentSettlementTabCoreAsync(seq, force).ConfigureAwait(false);
        }
        catch (YongboApiException ex)
        {
            if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshActiveSettlementTab", ex);
            SetModuleErrorBanner(OaModule.Settle, ex);
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
            CrashLogger.Log("WorkspaceStore.RefreshActiveSettlementTab", ex);
            SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Error, "计件结算加载失败", FormatUserFriendlyError(ex)));
        }
    }

    private bool IsSettleCacheFresh(string cacheKey, bool force)
        => !force && _settleTabCacheAt.TryGetValue(cacheKey, out var at) && (DateTimeOffset.UtcNow - at) < SettleTabCacheTtl;

    private async Task LoadCurrentSettlementTabCoreAsync(long seq, bool force)
    {
        var tab = SettleActiveTab;
        var month = SettleBusinessMonth;
        var cacheKey = tab switch
        {
            "profiles" => $"{tab}|{month}|{SettleProfilesQuery}|{SettleEventsViewMode}|{SettleEventsDateFilter}|{SettleEventsTypeFilter}",
            "supplements" => $"{tab}|{month}|{SettleSuppDifficultyFilter}|{SettleSuppStatusFilter}|{SettleSuppOrderQuery}|{SettleSuppDateFrom}|{SettleSuppDateTo}",
            _ => $"{tab}|{month}"
        };
        if (IsSettleCacheFresh(cacheKey, force))
        {
            RunOnUi(() =>
            {
                _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                ModuleDataChanged?.Invoke(OaModule.Settle);
            });
            return;
        }

        switch (tab)
        {
            case "my":
            {
                var myTask = Api.WorkbenchSettlement.GetMySettlementCheckedAsync();
                var monthsTask = SafeCallAsync(() => Api.WorkbenchSettlement.GetMySupplementMonthsAsync());
                var diffTask = SafeCallAsync(() => Api.WorkbenchPricing.ListDifficultyClassesAsync(admin: false));
                await Task.WhenAll(myTask, monthsTask, diffTask).ConfigureAwait(false);

                var res = myTask.Result;
                var suppMonths = monthsTask.Result ?? [];
                var diffs = diffTask.Result ?? [];

                RunOnUi(() =>
                {
                    MySettlementState = res.State;
                    MySettlementHiddenMessage = res.Message;
                    MySettlementDetail = res.Data;
                    MySupplementMonths = suppMonths;
                    if (diffs.Count > 0) AssetDifficultyClasses = diffs;

                    // 兼容旧字段给首页汇总卡使用（严禁隐藏态误显 ¥0.00）
                    if (res.State == MySettlementAccessState.Visible && res.Data != null)
                    {
                        var months = res.Data.Months;
                        var confirmedTotal = months.Where(m => m.Confirmed).Sum(m => m.ActualNetAmount ?? m.NetAmount);
                        var totalItems = months.Sum(m => m.ItemCount);
                        SettlementMetrics =
                        [
                            ("当月预估净额", ApiValueHelpers.FormatYuan(res.Data.EstimatedNetAmount), res.Data.CurrentMonth, true),
                            ("已确认累计", ApiValueHelpers.FormatYuan(confirmedTotal), $"累计 {totalItems} 件", false),
                            ("可补录月份", suppMonths.Count.ToString(), suppMonths.Count > 0 ? string.Join(" / ", suppMonths.Take(3)) : "暂无开放补录", false),
                            ("历史月度", months.Count.ToString(), "计件结算月份数", false)
                        ];
                    }
                    else if (res.State == MySettlementAccessState.HiddenByPolicy)
                    {
                        SettlementMetrics =
                        [
                            ("个人结算金额", "已隐藏", "按企业策略脱敏展示", true)
                        ];
                    }

                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "monthly":
            {
                if (!IsSettlementAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅结算专员或超级管理员可管理月度结算"));
                    return;
                }

                var previewTask = SafeCallAsync(() => Api.WorkbenchSettlement.PreviewSettlementAsync(SettleBusinessMonth));
                var batchesTask = SafeCallAsync(() => Api.WorkbenchSettlement.ListBatchesAsync(businessMonth: SettleBusinessMonth, page: 1, pageSize: 30));
                await Task.WhenAll(previewTask, batchesTask).ConfigureAwait(false);

                var preview = previewTask.Result;
                var batches = batchesTask.Result?.Data ?? [];

                SettlementBatchDetailDto? detail = null;
                var targetBatchId = SelectedBatchId ?? batches.FirstOrDefault()?.Id;
                if (targetBatchId.HasValue)
                    detail = await SafeCallAsync(() => Api.WorkbenchSettlement.GetBatchDetailAsync(targetBatchId.Value)).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    CurrentMonthPreview = preview;
                    SettlementBatchesFull = batches;
                    SelectedBatchId = targetBatchId;
                    SelectedBatchDetail = detail;
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "errors":
            {
                if (!IsSettlementAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅结算专员或超级管理员可管理出错与扣款"));
                    return;
                }

                var importsTask = SafeCallAsync(() => Api.WorkbenchSettlement.ListErrorImportsAsync(businessMonth: SettleBusinessMonth, page: 1, pageSize: 30));
                var dedTask = SafeCallAsync(() => Api.WorkbenchSettlement.GetQualityActualDeductionsAsync(SettleBusinessMonth));
                var previewTask = SafeCallAsync(() => Api.WorkbenchSettlement.PreviewSettlementAsync(SettleBusinessMonth));
                await Task.WhenAll(importsTask, dedTask, previewTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    ErrorImportBatches = importsTask.Result?.Data ?? [];
                    QualityActualDeductions = dedTask.Result;
                    if (previewTask.Result != null) CurrentMonthPreview = previewTask.Result;
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "supplements":
            {
                if (!IsSettlementAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅结算专员或超级管理员可管理补录台账"));
                    return;
                }

                var permTask = SafeCallAsync(() => Api.WorkbenchSettlement.ListSupplementPermissionsAsync(businessMonth: SettleBusinessMonth, page: 1, pageSize: 60));
                var listTask = SafeCallAsync(() => Api.WorkbenchSettlement.ListSupplementsAsync(
                    businessMonth: SettleBusinessMonth,
                    page: 1,
                    pageSize: 100,
                    difficultyClass: string.IsNullOrWhiteSpace(SettleSuppDifficultyFilter) ? null : SettleSuppDifficultyFilter.Trim(),
                    orderNo: string.IsNullOrWhiteSpace(SettleSuppOrderQuery) ? null : SettleSuppOrderQuery.Trim(),
                    status: string.IsNullOrWhiteSpace(SettleSuppStatusFilter) ? null : SettleSuppStatusFilter.Trim(),
                    supplementDateFrom: string.IsNullOrWhiteSpace(SettleSuppDateFrom) ? null : SettleSuppDateFrom.Trim(),
                    supplementDateTo: string.IsNullOrWhiteSpace(SettleSuppDateTo) ? null : SettleSuppDateTo.Trim(),
                    sortBy: "supplement_date",
                    sortDir: "desc"));
                var diffTask = SafeCallAsync(() => Api.WorkbenchPricing.ListDifficultyClassesAsync(admin: false));
                var profTask = WorkbenchProfiles.Count == 0 && IsProfileAdmin
                    ? SafeCallAsync(() => Api.WorkbenchAdmin.ListProfilesAsync(page: 1, pageSize: 100))
                    : Task.FromResult<ApiPagedEnvelope<AssetWorkbenchProfileDto>?>(null);
                await Task.WhenAll(permTask, listTask, diffTask, profTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    SupplementPermissions = permTask.Result?.Data ?? [];
                    SettlementSupplements = listTask.Result?.Data ?? [];
                    if (diffTask.Result is { Count: > 0 } diffs) AssetDifficultyClasses = diffs;
                    if (profTask.Result?.Data is { Count: > 0 } profs) WorkbenchProfiles = profs;
                    SelectedSupplementIds.Clear();
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "stats":
            {
                if (!IsSettlementAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅结算专员或超级管理员可查看计件统计"));
                    return;
                }

                var report = await Api.WorkbenchSettlement.GetSettlementReportAsync(SettleBusinessMonth).ConfigureAwait(false);
                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    CurrentSettlementReport = report;
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "pricing":
            {
                if (!IsPricingAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅规则管理员或结算管理员可维护计价规则"));
                    return;
                }

                var diffTask = SafeCallAsync(() => Api.WorkbenchPricing.ListDifficultyClassesAsync(admin: true));
                var matrixTask = SafeCallAsync(() => Api.WorkbenchPricing.ListPriceMatrixAsync(page: 1, pageSize: 200));
                var dedTask = SafeCallAsync(() => Api.WorkbenchPricing.ListDeductionRulesAsync(page: 1, pageSize: 200));
                var welTask = SafeCallAsync(() => Api.WorkbenchPricing.ListWelfareRulesAsync(page: 1, pageSize: 200));
                var promoTask = SafeCallAsync(() => Api.WorkbenchPricing.ListPromoCouponsAsync(page: 1, pageSize: 200));
                var profTask = WorkbenchProfiles.Count == 0 && IsProfileAdmin
                    ? SafeCallAsync(() => Api.WorkbenchAdmin.ListProfilesAsync(page: 1, pageSize: 150))
                    : Task.FromResult<ApiPagedEnvelope<AssetWorkbenchProfileDto>?>(null);
                await Task.WhenAll(diffTask, matrixTask, dedTask, welTask, promoTask, profTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    PricingDifficultyClasses = diffTask.Result ?? [];
                    PricingMatrixRows = matrixTask.Result?.Data ?? [];
                    PricingDeductionRules = dedTask.Result?.Data ?? [];
                    PricingWelfareRules = welTask.Result?.Data ?? [];
                    PricingPromoCoupons = promoTask.Result?.Data ?? [];
                    if (profTask.Result?.Data is { Count: > 0 } profs) WorkbenchProfiles = profs;
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }

            case "profiles":
            {
                if (!IsProfileAdmin && !IsWorkbenchAdmin)
                {
                    SetModuleBanner(OaModule.Settle, new ModuleStatusBanner(ModuleAccessState.Restricted, "仅人事/结算/超级管理员可管理定级与审计"));
                    return;
                }

                var profTask = IsProfileAdmin
                    ? SafeCallAsync(() => Api.WorkbenchAdmin.ListProfilesAsync(q: string.IsNullOrWhiteSpace(SettleProfilesQuery) ? null : SettleProfilesQuery.Trim(), page: 1, pageSize: 120))
                    : Task.FromResult<ApiPagedEnvelope<AssetWorkbenchProfileDto>?>(null);
                var evTask = SafeCallAsync(() => Api.WorkbenchAdmin.ListEventsAsync(
                    eventType: string.IsNullOrWhiteSpace(SettleEventsTypeFilter) ? null : SettleEventsTypeFilter,
                    page: 1,
                    pageSize: 80,
                    view: SettleEventsViewMode == "deletions" ? "deletions" : null,
                    date: string.IsNullOrWhiteSpace(SettleEventsDateFilter) ? null : SettleEventsDateFilter.Trim()));
                await Task.WhenAll(profTask, evTask).ConfigureAwait(false);

                RunOnUi(() =>
                {
                    if (Volatile.Read(ref _settleTabLoadSeq) != seq) return;
                    WorkbenchProfiles = profTask.Result?.Data ?? [];
                    WorkbenchAuditEvents = evTask.Result?.Data ?? [];
                    _settleTabCacheAt[cacheKey] = DateTimeOffset.UtcNow;
                    _moduleBanners[OaModule.Settle] = new ModuleStatusBanner(ModuleAccessState.Ready, "");
                    ModuleDataChanged?.Invoke(OaModule.Settle);
                });
                break;
            }
        }
        if (Volatile.Read(ref _settleTabLoadSeq) == seq)
            _settleTabCacheAt[cacheKey] = DateTimeOffset.UtcNow;
    }

    public async Task SelectSettlementBatchAsync(long batchId)
    {
        SelectedBatchId = batchId;
        try
        {
            var detail = await Api.WorkbenchSettlement.GetBatchDetailAsync(batchId).ConfigureAwait(false);
            RunOnUi(() =>
            {
                SelectedBatchDetail = detail;
                ModuleDataChanged?.Invoke(OaModule.Settle);
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"加载批次详情失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task LoadErrorImportDetailAsync(long importId)
    {
        try
        {
            var detail = await Api.WorkbenchSettlement.GetErrorImportDetailAsync(importId).ConfigureAwait(false);
            RunOnUi(() =>
            {
                SelectedErrorImportDetail = detail;
                ModuleDataChanged?.Invoke(OaModule.Settle);
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"加载出错批次详情失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task RunBatchRepricePreviewAsync(BatchRepriceScopeDto scope)
    {
        try
        {
            var preview = await Api.WorkbenchPricing.PreviewBatchRepriceAsync(scope).ConfigureAwait(false);
            RunOnUi(() =>
            {
                LastBatchRepriceScope = scope;
                LastBatchRepricePreview = preview;
                ModuleDataChanged?.Invoke(OaModule.Settle);
                ShowToast($"预检完成：影响 {preview?.Count ?? 0} 条计件记录，请核对差额后再确认重算", "info");
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"批量重算预检失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public async Task ConfirmBatchRepriceAsync()
    {
        if (LastBatchRepriceScope == null || LastBatchRepricePreview == null || string.IsNullOrWhiteSpace(LastBatchRepricePreview.PreviewToken))
        {
            ShowToast("请先执行批量重算预检", "warn");
            return;
        }
        try
        {
            var scopeSnapshot = LastBatchRepriceScope;
            var res = await Api.WorkbenchPricing.ConfirmBatchRepriceAsync(scopeSnapshot, LastBatchRepricePreview.PreviewToken).ConfigureAwait(false);
            RunOnUi(() =>
            {
                LastBatchRepriceReceipt = res;
                var rangeText = string.IsNullOrWhiteSpace(scopeSnapshot.SubmittedFrom) && string.IsNullOrWhiteSpace(scopeSnapshot.SubmittedTo)
                    ? "整月"
                    : $"{scopeSnapshot.SubmittedFrom ?? "月初"} ~ {scopeSnapshot.SubmittedTo ?? "月末"}";
                var peopleText = scopeSnapshot.PayeeUserIds is { Count: > 0 } pids
                    ? $"指定 {pids.Count} 人"
                    : "全部适用人员";
                LastBatchRepriceReceiptSummary = $"规则 #{scopeSnapshot.RuleId} · {scopeSnapshot.BusinessMonth}（{rangeText} · {peopleText}）";
                LastBatchRepricePreview = null;
                LastBatchRepriceScope = null;
                InvalidateSettlementCache();
                ModuleDataChanged?.Invoke(OaModule.Settle);
                ShowToast($"批量重算完成！共更新 {res?.Updated ?? 0} 条记录（原 {ApiValueHelpers.FormatYuan(res?.OldGross ?? 0)} -> 新 {ApiValueHelpers.FormatYuan(res?.NewGross ?? 0)}）", "checkmark");
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => ShowToast($"确认重算失败：{FormatUserFriendlyError(ex)}", "warn"));
        }
    }

    public static string MapWorkerTypeLabel(string? wt) => (wt ?? "").Trim().ToLowerInvariant() switch
    {
        "fulltime" => "全职",
        "parttime" => "兼职",
        "" => "全部",
        var other => other
    };
}
