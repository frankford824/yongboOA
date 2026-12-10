using YongboOA.Core.Api;

namespace YongboOA.Core.Models;

public enum OaModule
{
    Work,
    Orders,
    Recon,
    Goods,
    Approve,
    Tasks,
    Assets,
    Settle,
    People,
    Dash,
    Inbox,
    Im,
    Delivery
}

public sealed record ModuleDescriptor(OaModule Module, string Key, string Title, string Icon, string Group);

public static class OaModuleCatalog
{
    public static readonly IReadOnlyList<ModuleDescriptor> All =
    [
        new(OaModule.Work, "work", "工作台", "home", ""),
        new(OaModule.Im, "im", "企业消息", "chat", "沟通"),
        new(OaModule.Orders, "orders", "订单与履约", "list", "电商与供应链"),
        new(OaModule.Recon, "recon", "店铺对账与盈亏", "scale", "电商与供应链"),
        new(OaModule.Goods, "goods", "供应链与库存", "box", "电商与供应链"),
        new(OaModule.Tasks, "tasks", "设计任务", "todo", "商品视觉与素材"),
        new(OaModule.Assets, "assets", "成品素材库", "img", "商品视觉与素材"),
        new(OaModule.Delivery, "delivery", "定制交稿台", "upload", "定制交付与计件"),
        new(OaModule.Settle, "settle", "计件与结算", "coin", "定制交付与计件"),
        new(OaModule.Approve, "approve", "财务审批", "check", "中台与管理"),
        new(OaModule.People, "people", "组织与人员", "people", "中台与管理"),
        new(OaModule.Dash, "dash", "经营看板", "chart", "中台与管理"),
        new(OaModule.Inbox, "inbox", "通知", "bell", "消息")
    ];

    public static readonly IReadOnlyList<string> Groups = ["", "沟通", "电商与供应链", "商品视觉与素材", "定制交付与计件", "中台与管理"];

    public static readonly IReadOnlyList<string> Specs = ["60×80 cm", "80×100 cm", "40×60 cm"];

    public static ModuleDescriptor Get(OaModule module) => All.First(m => m.Module == module);

    /// <summary>模块对应的应用授权码。工作台、企业消息、通知是基础模块，返回 null。</summary>
    public static string? AppCodeForModule(OaModule module) => module switch
    {
        OaModule.Work or OaModule.Im or OaModule.Inbox => null,
        OaModule.Orders or OaModule.Recon or OaModule.Dash => AppGrantCodes.CommerceOrders,
        OaModule.Goods => AppGrantCodes.ScmInventory,
        OaModule.Tasks => AppGrantCodes.DesignTasks,
        OaModule.Assets => AppGrantCodes.MaterialLibrary,
        OaModule.Delivery => AppGrantCodes.CustomDelivery,
        OaModule.Settle => AppGrantCodes.PieceworkSettlement,
        OaModule.Approve => AppGrantCodes.FinanceApproval,
        OaModule.People => AppGrantCodes.OrgManagement,
        _ => null
    };
}

public enum MessageKind
{
    Version,
    Note,
    Result
}

public enum ModuleAccessState
{
    Ready,
    Loading,
    Empty,
    Restricted,
    Error
}

public sealed record ModuleStatusBanner(ModuleAccessState State, string Title, string? Detail = null, string? TraceId = null);

public sealed class DesignTask
{
    public long BackendId { get; set; }
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Shop { get; set; } = "";
    public string Assignee { get; set; } = "";
    public string State { get; set; } = "设计中";
    public string RawStatus { get; set; } = "";
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? DeadlineAt { get; set; }
    public string CreatedLabel { get; set; } = "";
    public string UpdatedLabel { get; set; } = "";
    public string DueLabel { get; set; } = "";
    public int Version { get; set; } = 1;
    public long WorkflowRevision { get; set; }
    public List<string> AllowedActions { get; set; } = [];
    public string SkuCode { get; set; } = "";
    public long? ResourceGroupId { get; set; }
    public long GroupLockVersion { get; set; }
    public string GroupMode { get; set; } = "single";
    public long? SourceTaskAssetId { get; set; }
    public List<long> FinalTaskAssetIds { get; set; } = [];
    public long? PreviewTaskAssetId { get; set; }
    public string? PreviewAvailability { get; set; }
    public bool DetailLoaded { get; set; }
    public string DemandText { get; set; } = "";
    public string SpecText { get; set; } = "";
    public string MaterialText { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public int SpecIndex { get; set; } = 0;

    public string ShortTitle
    {
        get
        {
            var idx = Title.IndexOf(" · ", StringComparison.Ordinal);
            return idx > 0 ? Title[..idx] : Title;
        }
    }
}

public sealed class ThreadMessage
{
    public MessageKind Kind { get; set; } = MessageKind.Note;
    public string Author { get; set; } = "";
    public string Role { get; set; } = "";
    public string Text { get; set; } = "";
    public string Anchor { get; set; } = "";
    public string Time { get; set; } = "";
}

public sealed record TaskFileEntry(
    string Ext,
    string Name,
    string Size,
    string Status,
    long? TaskAssetId = null,
    string? Availability = null,
    string? PreviewUrl = null,
    string? DownloadUrl = null);

public sealed class ApprovalBill
{
    public string Id { get; set; } = "";
    public string ItemKind { get; set; } = "finance"; // finance | onboarding
    public string Title { get; set; } = "";
    public string Applicant { get; set; } = "";
    public string Amount { get; set; } = "";
    public long AmountCents { get; set; }
    public string State { get; set; } = "待审批";
    public string RawState { get; set; } = "waiting";
    public int DocumentCurrent { get; set; }
    public int DocumentVersion { get; set; } = 1;
    public string? Note { get; set; }
}

public sealed record PersonRecord(string Name, string EmployeeNo, string Department, string Role, string Shop, long BackendId = 0);

public sealed record SettlementRow(string Name, string Role, string Count, string UnitPrice, string Amount, string Status);

public sealed record SettlementBatchRecord(string BatchNo, string BusinessMonth, int ItemCount, decimal GrossAmount, decimal NetAmount, string Status);

public sealed record SettlementMonthRecord(string BusinessMonth, int ItemCount, decimal GrossAmount, decimal AdjustmentAmount, decimal NetAmount, string Status);

public sealed record SkuCostReviewRecord(string SkuCode, string ProductName, string StyleCode, decimal? CostPrice, decimal? ErpCost, string Status);

public sealed record OaShopRecord(string ShopId, string ShopName, string Platform);

public sealed record OaOrderRecord(
    string OrderId,
    string OnlineOrderNo,
    string ShopId,
    string ShopName,
    string Platform,
    string OrderTime,
    string Status,
    bool IsValid,
    bool IsBrush,
    decimal PayableAmount,
    decimal CollectedAmount);

public sealed record OaLedgerLine(
    string LineId,
    string LineName,
    decimal? Value,
    bool IsGroup,
    bool IsRatio);

public sealed record OaLedgerShopRecord(
    string ShopId,
    string ShopName,
    string Platform,
    string Period,
    string State,
    decimal? Revenue,
    decimal? PlatformFee,
    decimal? FulfillmentAndPromo,
    decimal? GoodsCost,
    decimal? NetProfit,
    IReadOnlyList<OaLedgerLine> Lines,
    decimal? OrderSalesTotal = null,
    decimal? OrderVerifiedCost = null,
    decimal? OrderVerifiedGross = null,
    decimal? OrderCostCoverage = null);

public sealed record OaReconListingSkuLine(
    string Sku,
    string ProductName,
    long Quantity,
    decimal SalesTotal,
    decimal VerifiedSalesTotal,
    decimal VerifiedCost,
    decimal VerifiedGross,
    decimal CostCoverage,
    long MissingCostLines);

public sealed record OaReconListingRecord(
    string Key,
    string ShopId,
    string ShopName,
    string Platform,
    string ShopItemId,
    string ProductName,
    long Quantity,
    decimal SalesTotal,
    decimal VerifiedSalesTotal,
    decimal VerifiedCost,
    decimal VerifiedGross,
    decimal CostCoverage,
    long MissingCostLines,
    IReadOnlyList<OaReconListingSkuLine> Skus);

public sealed record OaProductRecord(
    string Sku,
    string ProductName,
    string ShopId,
    string ShopName,
    long Quantity,
    decimal ItemPayTotal,
    decimal CostVerifiedTotal,
    decimal VerifiedGross,
    decimal VerifiedCoverage,
    long MissingCostLines);

public sealed record OaRankingRecord(
    string ShopId,
    string Title,
    string Platform,
    long OrderCount,
    decimal PayableAmount,
    decimal VerifiedGross,
    decimal? GrowthRate);

public sealed record OaDataAlertRecord(string Title, string Detail, string Severity);

public sealed record SalesPoint(string DateLabel, int Value, string AmountText, int LinkedTaskIndex);

public sealed class UploadItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string Size { get; set; } = "";
    public long SizeBytes { get; set; }
    public double Progress { get; set; }
    public string State { get; set; } = "等待中";
    public int FailAt { get; set; }
    public string? SourcePath { get; set; }
    public string? UploadSessionId { get; set; }
    public string? UploadBatchId { get; set; }
    public bool IsFolderUpload { get; set; }
    public long? UploadDirectoryId { get; set; }
    public string? DifficultyClass { get; set; }
    public string? OrderNo { get; set; }
    public long? BackendFileId { get; set; }
    public long? SubmissionId { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class DownloadTransferItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string? SavePath { get; set; }
    public long FileSize { get; set; }
    public double Progress { get; set; }
    public string State { get; set; } = "下载中";
    public string DeliveryChannel { get; set; } = "云端";
    public string? ErrorMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}

public enum NotificationPriority
{
    Normal = 0,
    High = 1,
    Urgent = 2
}

public sealed class NotificationItem
{
    public string Id { get; set; } = "";
    public long BackendId { get; set; }
    public string SourceKind { get; set; } = "demo";
    public string NotificationType { get; set; } = "";
    public NotificationPriority Priority { get; set; } = NotificationPriority.Normal;
    public string Category { get; set; } = "系统通知";
    public string ReferenceCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string DetailSummary { get; set; } = "";
    public string State { get; set; } = "";
    public DateTimeOffset? CreatedAt { get; set; }
    public OaModule TargetModule { get; set; } = OaModule.Tasks;
    public int TargetTaskIndex { get; set; }
    public bool IsRead { get; set; }
}

public static class NotificationHelper
{
    public static NotificationPriority InferPriority(string? sourceKind, string? notificationType, string? title, string? body, bool isUnread)
    {
        var combined = $"{notificationType} {title} {body}".ToLowerInvariant();
        if (combined.Contains("fail") || combined.Contains("失败") || combined.Contains("error") || combined.Contains("异常")
            || combined.Contains("reject") || combined.Contains("驳回") || combined.Contains("overdue") || combined.Contains("超期")
            || combined.Contains("逾期") || combined.Contains("contract_expiring") || combined.Contains("到期")
            || combined.Contains("reverse") || combined.Contains("撤销") || combined.Contains("void"))
        {
            return NotificationPriority.Urgent;
        }

        if (string.Equals(sourceKind, "finance", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("approv") || combined.Contains("审批") || combined.Contains("待审")
            || combined.Contains("settlement") || combined.Contains("结算") || combined.Contains("supplement") || combined.Contains("补录")
            || combined.Contains("assign") || combined.Contains("指派") || combined.Contains("review") || combined.Contains("审核")
            || combined.Contains("probation") || combined.Contains("转正"))
        {
            return NotificationPriority.High;
        }

        return isUnread && combined.Contains("提醒") ? NotificationPriority.High : NotificationPriority.Normal;
    }

    public static string PriorityLabel(NotificationPriority priority) => priority switch
    {
        NotificationPriority.Urgent => "紧急",
        NotificationPriority.High => "重要",
        _ => "普通"
    };

    public static string FormatRelativeTime(DateTimeOffset? createdAt, DateTimeOffset? nowOverride = null)
    {
        if (!createdAt.HasValue) return "时间未知";
        var now = (nowOverride ?? DateTimeOffset.Now).ToLocalTime();
        var local = createdAt.Value.ToLocalTime();
        var diff = now - local;

        if (diff.TotalSeconds >= -60 && diff.TotalMinutes < 1) return "刚刚";
        if (diff.TotalMinutes >= 1 && diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes} 分钟前";
        if (local.Date == now.Date) return $"今天 {local:HH:mm}";
        if (local.Date == now.Date.AddDays(-1)) return $"昨天 {local:HH:mm}";
        if (local.Year == now.Year) return local.ToString("MM-dd HH:mm");
        return local.ToString("yyyy-MM-dd HH:mm");
    }

    public static string FormatExactTime(DateTimeOffset? createdAt)
        => createdAt.HasValue ? createdAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "—";

    public static string ResolveTimeGroup(DateTimeOffset? createdAt, DateTimeOffset? nowOverride = null)
    {
        if (!createdAt.HasValue) return "更早";
        var now = (nowOverride ?? DateTimeOffset.Now).ToLocalTime();
        var local = createdAt.Value.ToLocalTime();
        if (local.Date == now.Date) return "今天";
        if (local.Date == now.Date.AddDays(-1)) return "昨天";
        if (local.Date >= now.Date.AddDays(-7)) return "近 7 天";
        return local.Year == now.Year ? $"{local.Month} 月" : $"{local.Year} 年";
    }

    public static List<NotificationItem> SortNotifications(IEnumerable<NotificationItem> items, string sortMode = "time")
    {
        return sortMode switch
        {
            "unread" => items
                .OrderBy(n => n.IsRead ? 1 : 0)
                .ThenByDescending(n => n.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(n => (int)n.Priority)
                .ThenByDescending(n => n.BackendId)
                .ToList(),
            "priority" => items
                .OrderByDescending(n => (int)n.Priority)
                .ThenBy(n => n.IsRead ? 1 : 0)
                .ThenByDescending(n => n.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(n => n.BackendId)
                .ToList(),
            _ => items
                .OrderByDescending(n => n.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(n => (int)n.Priority)
                .ThenByDescending(n => n.BackendId)
                .ToList()
        };
    }

    public static DateTimeOffset? ParseTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal, out var dto))
            return dto;
        return null;
    }
}

public sealed record TaskSortOption(string Key, string Label);

public static class TaskSortCatalog
{
    public const string DefaultSort = "-updated_at";

    public static readonly IReadOnlyList<TaskSortOption> All =
    [
        new("-updated_at", "最近更新"),
        new("-created_at", "最新创建"),
        new("-due_at", "截止时间"),
        new("-task_no", "任务编号")
    ];

    public static string Normalize(string? sort)
    {
        var key = (sort ?? "").Trim();
        if (string.Equals(key, "due_at", StringComparison.Ordinal))
            return "-due_at";
        return All.Any(x => string.Equals(x.Key, key, StringComparison.Ordinal))
            ? key
            : DefaultSort;
    }

    public static string GetLabel(string? sort)
    {
        var normalized = Normalize(sort);
        return All.First(x => x.Key == normalized).Label;
    }

    public static string GetCardTimeLabel(DesignTask task, string? sort)
    {
        static string Pick(params string?[] candidates)
        {
            foreach (var c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c) && c != "—")
                    return c!;
            }
            return "—";
        }

        return Normalize(sort) switch
        {
            "-created_at" => Pick(task.CreatedLabel, task.UpdatedLabel, task.DueLabel),
            "-due_at" => Pick(task.DueLabel),
            _ => Pick(task.UpdatedLabel, task.CreatedLabel, task.DueLabel)
        };
    }
}

public sealed class WorkspaceTab
{
    public string Key { get; set; } = "work";
    public OaModule Module { get; set; } = OaModule.Work;
    public int TaskIndex { get; set; }
    public string Section { get; set; } = "讨论";
    public string Filter { get; set; } = "全部";
    public string TaskSort { get; set; } = TaskSortCatalog.DefaultSort;
    public int SelectedSpecIndex { get; set; }
    public string DraftNote { get; set; } = "";
}

public sealed record ToastNotice(string Text, string Icon = "checkmark");

public sealed record PaletteItem(string Section, string Title, string? Subtitle, string Icon, string? Shortcut, Action Action);

public sealed record LightboxState(int TaskIndex, int VariantIndex);

public sealed class WorkspaceSnapshot
{
    public List<DesignTask> Tasks { get; set; } = [];
    public Dictionary<string, List<ThreadMessage>> Threads { get; set; } = [];
    public List<ApprovalBill> Bills { get; set; } = [];
    public List<UploadItem> Uploads { get; set; } = [];
    public List<NotificationItem> Notifications { get; set; } = [];
}

/// <summary>八个业务应用的授权码与等级。等级从低到高排列，<c>none</c> 表示不可进入。</summary>
public static class AppGrantCodes
{
    public const string CommerceOrders = "commerce_orders";
    public const string ScmInventory = "scm_inventory";
    public const string DesignTasks = "design_tasks";
    public const string MaterialLibrary = "material_library";
    public const string CustomDelivery = "custom_delivery";
    public const string PieceworkSettlement = "piecework_settlement";
    public const string FinanceApproval = "finance_approval";
    public const string OrgManagement = "org_management";

    public static readonly IReadOnlyList<string> All =
    [
        CommerceOrders,
        ScmInventory,
        DesignTasks,
        MaterialLibrary,
        CustomDelivery,
        PieceworkSettlement,
        FinanceApproval,
        OrgManagement
    ];

    public static IReadOnlyList<string> LevelsFor(string appCode) => Canonical(appCode) switch
    {
        CommerceOrders => [AppGrantLevels.None, AppGrantLevels.View],
        ScmInventory => [AppGrantLevels.None, AppGrantLevels.View, AppGrantLevels.Manage],
        DesignTasks => [AppGrantLevels.None, AppGrantLevels.Requester, AppGrantLevels.Designer, AppGrantLevels.Manager],
        MaterialLibrary => [AppGrantLevels.None, AppGrantLevels.View, AppGrantLevels.Manage],
        CustomDelivery => [AppGrantLevels.None, AppGrantLevels.Submit, AppGrantLevels.Manage],
        PieceworkSettlement => [AppGrantLevels.None, AppGrantLevels.Self, AppGrantLevels.Settlement, AppGrantLevels.Admin],
        FinanceApproval => [AppGrantLevels.None, AppGrantLevels.Submit, AppGrantLevels.Approve],
        OrgManagement => [AppGrantLevels.None, AppGrantLevels.Hr, AppGrantLevels.Executive, AppGrantLevels.Super],
        _ => [AppGrantLevels.None]
    };

    public static bool IsGranted(string? level)
        => !string.IsNullOrWhiteSpace(level)
           && !string.Equals(level.Trim(), AppGrantLevels.None, StringComparison.OrdinalIgnoreCase);

    internal static string Canonical(string? appCode)
    {
        if (string.IsNullOrWhiteSpace(appCode)) return "";
        var trimmed = appCode.Trim();
        foreach (var code in All)
        {
            if (string.Equals(code, trimmed, StringComparison.OrdinalIgnoreCase))
                return code;
        }
        return trimmed;
    }
}

public static class AppGrantLevels
{
    public const string None = "none";
    public const string View = "view";
    public const string Manage = "manage";
    public const string Requester = "requester";
    public const string Designer = "designer";
    public const string Manager = "manager";
    public const string Submit = "submit";
    public const string Self = "self";
    public const string Settlement = "settlement";
    public const string Admin = "admin";
    public const string Approve = "approve";
    public const string Hr = "hr";
    public const string Executive = "executive";
    public const string Super = "super";
}

/// <summary>当前账号生效的应用等级与数据可见范围。</summary>
public sealed class AppGrantEvaluation
{
    public AppGrantEvaluation(Dictionary<string, string> apps, DataVisibilityDto visibility)
    {
        Apps = apps;
        Visibility = visibility;
    }

    public Dictionary<string, string> Apps { get; }
    public DataVisibilityDto Visibility { get; }
}

/// <summary>
/// 由会话身份计算生效授权。actor.GrantedApps 非空时整体覆盖等级；
/// 为空时按超级管理员、运营、设计师、交稿、仓储只读、结算以及旧版动作回推。
/// </summary>
public static class AppGrantEvaluator
{
    public static AppGrantEvaluation Evaluate(
        OaActorDto? actor,
        FrontendAccessDto? access = null,
        AssetWorkbenchBootstrapDto? bootstrap = null)
    {
        var explicitApps = actor?.GrantedApps;
        var hasExplicit = explicitApps != null && explicitApps.Count > 0;
        var apps = hasExplicit ? FromExplicit(explicitApps!) : DeriveApps(actor, access, bootstrap);
        var visibility = actor?.DataVisibility != null
            ? NormalizeVisibility(actor.DataVisibility)
            : DeriveVisibility(actor, access, bootstrap);
        return new AppGrantEvaluation(apps, visibility);
    }

    private static Dictionary<string, string> BlankApps()
    {
        var apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in AppGrantCodes.All)
            apps[code] = AppGrantLevels.None;
        return apps;
    }

    private static Dictionary<string, string> FromExplicit(Dictionary<string, string> granted)
    {
        var apps = BlankApps();
        foreach (var pair in granted)
        {
            var code = AppGrantCodes.Canonical(pair.Key);
            if (string.IsNullOrEmpty(code)) continue;
            apps[code] = string.IsNullOrWhiteSpace(pair.Value)
                ? AppGrantLevels.None
                : pair.Value.Trim().ToLowerInvariant();
        }
        return apps;
    }

    private static Dictionary<string, string> DeriveApps(
        OaActorDto? actor,
        FrontendAccessDto? access,
        AssetWorkbenchBootstrapDto? bootstrap)
    {
        var apps = BlankApps();
        foreach (var role in CollectRoles(actor, access, bootstrap))
            ApplyRole(apps, role);

        if (HasAction(actor, access, bootstrap, "finance.approve") || HasAction(actor, access, bootstrap, "finance.review"))
            Raise(apps, AppGrantCodes.FinanceApproval, AppGrantLevels.Approve);
        else if (HasAction(actor, access, bootstrap, "finance.submit") || HasAction(actor, access, bootstrap, "finance.create"))
            Raise(apps, AppGrantCodes.FinanceApproval, AppGrantLevels.Submit);

        if (HasAction(actor, access, bootstrap, "people.manage"))
            Raise(apps, AppGrantCodes.OrgManagement, AppGrantLevels.Hr);

        if (HasCap(bootstrap, "client_materials.manage") || HasCap(bootstrap, "asset.publish"))
            Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.Manage);

        return apps;
    }

    private static void ApplyRole(Dictionary<string, string> apps, string role)
    {
        switch (role)
        {
            case "super_admin":
            case "superadmin":
                Raise(apps, AppGrantCodes.CommerceOrders, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.ScmInventory, AppGrantLevels.Manage);
                Raise(apps, AppGrantCodes.DesignTasks, AppGrantLevels.Manager);
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.Manage);
                Raise(apps, AppGrantCodes.CustomDelivery, AppGrantLevels.Manage);
                Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Admin);
                Raise(apps, AppGrantCodes.FinanceApproval, AppGrantLevels.Approve);
                Raise(apps, AppGrantCodes.OrgManagement, AppGrantLevels.Super);
                break;
            case "operations":
            case "operator":
            case "ops":
                Raise(apps, AppGrantCodes.CommerceOrders, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.ScmInventory, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.DesignTasks, AppGrantLevels.Requester);
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.FinanceApproval, AppGrantLevels.Submit);
                break;
            case "designer":
            case "design":
                Raise(apps, AppGrantCodes.DesignTasks, AppGrantLevels.Designer);
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Self);
                break;
            case "asset_submitter":
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.CustomDelivery, AppGrantLevels.Submit);
                Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Self);
                break;
            case "warehouse_asset_reader":
            case "warehouse":
                Raise(apps, AppGrantCodes.ScmInventory, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.View);
                break;
            case "asset_settlement":
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.View);
                Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Settlement);
                break;
            case "asset_manager":
                Raise(apps, AppGrantCodes.MaterialLibrary, AppGrantLevels.Manage);
                Raise(apps, AppGrantCodes.CustomDelivery, AppGrantLevels.Manage);
                break;
            case "asset_template_admin":
                Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Settlement);
                break;
            case "purchase":
                Raise(apps, AppGrantCodes.ScmInventory, AppGrantLevels.Manage);
                break;
            case "finance":
                Raise(apps, AppGrantCodes.FinanceApproval, AppGrantLevels.Approve);
                break;
            case "hr":
            case "hr_admin":
                Raise(apps, AppGrantCodes.OrgManagement, AppGrantLevels.Hr);
                if (role == "hr_admin")
                    Raise(apps, AppGrantCodes.PieceworkSettlement, AppGrantLevels.Settlement);
                break;
            case "executive":
                Raise(apps, AppGrantCodes.OrgManagement, AppGrantLevels.Executive);
                Raise(apps, AppGrantCodes.CommerceOrders, AppGrantLevels.View);
                break;
        }
    }

    private static DataVisibilityDto DeriveVisibility(
        OaActorDto? actor,
        FrontendAccessDto? access,
        AssetWorkbenchBootstrapDto? bootstrap)
    {
        var shop = 0;
        var people = 0;
        var cost = false;
        foreach (var role in CollectRoles(actor, access, bootstrap))
        {
            switch (role)
            {
                case "super_admin":
                case "superadmin":
                    shop = Math.Max(shop, 2);
                    people = Math.Max(people, 2);
                    cost = true;
                    break;
                case "executive":
                    shop = Math.Max(shop, 2);
                    people = Math.Max(people, 2);
                    cost = true;
                    break;
                case "operations":
                case "operator":
                case "ops":
                    shop = Math.Max(shop, 1);
                    cost = true;
                    break;
                case "warehouse_asset_reader":
                case "warehouse":
                    shop = Math.Max(shop, 1);
                    break;
                case "asset_settlement":
                case "hr":
                case "hr_admin":
                    people = Math.Max(people, 1);
                    break;
            }
        }

        if (access?.IsDepartmentAdmin == true || HasAction(actor, access, bootstrap, "people.manage"))
            people = Math.Max(people, 1);

        var settlementVisible = bootstrap?.Profile?.SettlementVisible != false;
        return new DataVisibilityDto
        {
            ShopScopeMode = shop switch { 2 => "all", 1 => "assigned", _ => "none" },
            CanViewCost = cost,
            SettlementVisible = settlementVisible,
            PeopleScope = people switch { 2 => "company", 1 => "department", _ => "self" }
        };
    }

    private static DataVisibilityDto NormalizeVisibility(DataVisibilityDto source)
    {
        var shop = (source.ShopScopeMode ?? "").Trim().ToLowerInvariant();
        if (shop is not ("none" or "assigned" or "all")) shop = "assigned";
        var people = (source.PeopleScope ?? "").Trim().ToLowerInvariant();
        if (people is not ("self" or "department" or "company")) people = "self";
        return new DataVisibilityDto
        {
            ShopScopeMode = shop,
            CanViewCost = source.CanViewCost,
            SettlementVisible = source.SettlementVisible,
            PeopleScope = people
        };
    }

    private static HashSet<string> CollectRoles(
        OaActorDto? actor,
        FrontendAccessDto? access,
        AssetWorkbenchBootstrapDto? bootstrap)
    {
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddMany(IEnumerable<string>? values)
        {
            if (values == null) return;
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    roles.Add(value.Trim().ToLowerInvariant());
            }
        }

        AddMany(actor?.Roles);
        AddMany(access?.Roles);
        AddMany(bootstrap?.Access?.AssetRoles);
        if (actor?.SuperAdmin == true || access?.IsSuperAdmin == true)
            roles.Add("super_admin");
        if (bootstrap?.IsAdmin == true || bootstrap?.Access?.IsAdminShell == true)
            roles.Add("asset_manager");
        return roles;
    }

    private static bool HasAction(OaActorDto? actor, FrontendAccessDto? access, AssetWorkbenchBootstrapDto? bootstrap, string key)
    {
        if (actor?.Actions != null)
        {
            foreach (var pair in actor.Actions)
            {
                if (pair.Value && string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        if (access?.Actions != null && access.Actions.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase)))
            return true;
        return HasCap(bootstrap, key);
    }

    private static bool HasCap(AssetWorkbenchBootstrapDto? bootstrap, string key)
    {
        if (bootstrap?.Capabilities != null && bootstrap.Capabilities.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase)))
            return true;
        var nested = bootstrap?.Access?.Capabilities;
        return nested != null && nested.Any(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
    }

    private static void Raise(Dictionary<string, string> apps, string appCode, string level)
    {
        var current = apps.TryGetValue(appCode, out var existing) ? existing : AppGrantLevels.None;
        apps[appCode] = MaxLevel(appCode, current, level);
    }

    private static string MaxLevel(string appCode, string left, string right)
    {
        var order = AppGrantCodes.LevelsFor(appCode);
        var leftRank = Rank(order, left);
        var rightRank = Rank(order, right);
        return leftRank >= rightRank ? CanonicalLevel(order, left) : CanonicalLevel(order, right);
    }

    private static int Rank(IReadOnlyList<string> order, string level)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (string.Equals(order[i], level, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 0;
    }

    private static string CanonicalLevel(IReadOnlyList<string> order, string level)
    {
        foreach (var item in order)
        {
            if (string.Equals(item, level, StringComparison.OrdinalIgnoreCase))
                return item;
        }
        return string.IsNullOrWhiteSpace(level) ? AppGrantLevels.None : level.Trim().ToLowerInvariant();
    }
}
