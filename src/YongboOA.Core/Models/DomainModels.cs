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
    Im
}

public sealed record ModuleDescriptor(OaModule Module, string Key, string Title, string Icon, string Group);

public static class OaModuleCatalog
{
    public static readonly IReadOnlyList<ModuleDescriptor> All =
    [
        new(OaModule.Work, "work", "工作台", "home", ""),
        new(OaModule.Orders, "orders", "订单", "list", "查数"),
        new(OaModule.Recon, "recon", "对账", "scale", "查数"),
        new(OaModule.Goods, "goods", "供应链 360°", "box", "查数"),
        new(OaModule.Approve, "approve", "审批", "check", "办事"),
        new(OaModule.Tasks, "tasks", "设计任务", "todo", "办事"),
        new(OaModule.Assets, "assets", "设计资产", "img", "办事"),
        new(OaModule.Settle, "settle", "计件结算", "coin", "办事"),
        new(OaModule.People, "people", "人事花名册", "people", "组织与经营"),
        new(OaModule.Dash, "dash", "经营看板", "chart", "组织与经营"),
        new(OaModule.Im, "im", "企业消息", "chat", "沟通"),
        new(OaModule.Inbox, "inbox", "通知", "bell", "消息")
    ];

    public static readonly IReadOnlyList<string> Groups = ["", "沟通", "查数", "办事", "组织与经营"];

    public static readonly IReadOnlyList<string> Specs = ["60×80 cm", "80×100 cm", "40×60 cm"];

    public static ModuleDescriptor Get(OaModule module) => All.First(m => m.Module == module);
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

public sealed record OaLedgerShopRecord(
    string ShopId,
    string ShopName,
    string Platform,
    string Period,
    string State,
    decimal PrimaryAmount,
    IReadOnlyList<(string LineName, decimal Value)> Lines);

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

public sealed class NotificationItem
{
    public string Id { get; set; } = "";
    public long BackendId { get; set; }
    public string SourceKind { get; set; } = "demo";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string State { get; set; } = "";
    public OaModule TargetModule { get; set; } = OaModule.Tasks;
    public int TargetTaskIndex { get; set; }
    public bool IsRead { get; set; }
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
