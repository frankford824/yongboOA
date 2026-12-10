using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

// =========================================================================
// 通用信封与金额辅助（int64 主键、decimal 金额、*_cents 整数分）
// =========================================================================

public static class ApiValueHelpers
{
    public static decimal? ParseDecimal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return decimal.TryParse(raw, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static long ParseLong(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    public static decimal CentsToYuan(long cents) => cents / 100m;

    public static string FormatYuan(decimal amount) => $"¥{amount:N2}";

    public static string FormatCents(long cents) => $"¥{CentsToYuan(cents):N2}";

    public static string FormatBytes(long? bytes)
    {
        if (bytes is null || bytes < 0) return "";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    /// <summary>
    /// 解析可能缺失时区后缀的 UTC 时间戳：
    /// - 若字符串已含显式时区（Z / z / ±HH:MM / ±HHMM），按原时区解析；
    /// - 若包含时间部分但缺失时区后缀（如 2026-12-09T03:19:00），按 UTC 解析（避免 .NET 按本机 +08:00 解析导致少 8 小时）；
    /// - 纯日期（yyyy-MM-dd）保持本地 00:00。
    /// </summary>
    public static DateTimeOffset? ParseNaiveUtcOrOffset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        var sepIdx = s.IndexOfAny(['T', 't', ' ']);
        if (sepIdx > 0)
        {
            var timePart = s.AsSpan(sepIdx + 1);
            var hasExplicitZone = s.EndsWith('Z') || s.EndsWith('z') || timePart.IndexOfAny('+', '-') >= 0;
            var styles = hasExplicitZone
                ? DateTimeStyles.RoundtripKind
                : DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, styles, out var parsed))
                return parsed;
        }
        else if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
        {
            return dateOnly;
        }
        return null;
    }

    /// <summary>
    /// 修正服务端将 UTC 数据库列误贴 +08:00 偏移（如 2026-12-09T03:38:58+08:00 实为 UTC 03:38:58 = 北京 11:38:58）的时间戳。
    /// 仅当将数字按 UTC 解释后不超过参考上限（updated_at 与当前时间 +5 分钟容差）时才修正，
    /// 因此若后端未来修复为真北京时间，也不会重复 +8 小时。
    /// </summary>
    public static DateTimeOffset? NormalizeMistaggedUtcTimestamp(
        DateTimeOffset? candidate,
        DateTimeOffset? upperBound = null,
        DateTimeOffset? nowOverride = null)
    {
        if (!candidate.HasValue) return null;
        var val = candidate.Value;
        var chinaOffset = TimeSpan.FromHours(8);
        if (val.Offset != chinaOffset) return val;

        var asUtc = new DateTimeOffset(val.DateTime, TimeSpan.Zero);
        var nowCap = (nowOverride ?? DateTimeOffset.UtcNow).AddMinutes(5);
        var boundCap = upperBound.HasValue ? upperBound.Value.AddMinutes(5) : nowCap;
        var effectiveCap = boundCap < nowCap ? boundCap : nowCap;

        return asUtc <= effectiveCap ? asUtc.ToOffset(chinaOffset) : val;
    }

    /// <summary>
    /// 将服务端返回的 ISO-8601 时间戳（如 2026-12-08T10:21:41.144Z）格式化为本地可读时间（如 2026-12-08 18:21）。
    /// 纯日期（yyyy-MM-dd）或非标准文本则原样保留。
    /// </summary>
    public static string FormatLocalDateTime(string? raw, bool includeSeconds = false)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var trimmed = raw.Trim();
        if (trimmed.Length == 10 && trimmed[4] == '-' && trimmed[7] == '-')
            return trimmed;
        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            return dto.ToLocalTime().ToString(includeSeconds ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return trimmed;
    }

    /// <summary>窄列场景下的紧凑单号展示（32 位十六进制 UUID 缩略为前 8 位…后 6 位，其余保持原样）。</summary>
    public static string FormatCompactDocId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        var s = id.Trim();
        if (s.Length >= 24 && !s.Contains('-') && s.All(Uri.IsHexDigit))
            return $"{s[..8]}…{s[^6..]}";
        return s;
    }
}

/// <summary>
/// 针对后端返回无时区后缀 UTC 字符串（如 2026-12-09T03:19:00）的 DateTimeOffset? 反序列化器：
/// 带显式 Z/±HH:MM 时严格保留原偏移，无时区后缀时按 UTC 解析。
/// </summary>
public sealed class NaiveUtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String)
            return ApiValueHelpers.ParseNaiveUtcOrOffset(reader.GetString());
        return reader.TryGetDateTimeOffset(out var dto) ? dto : null;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}

public sealed class ApiDataEnvelope<T>
{
    [JsonPropertyName("data")] public T? Data { get; set; }
}

public sealed class PaginationMetaDto
{
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("page_size")] public int PageSize { get; set; }
    [JsonPropertyName("total")] public long Total { get; set; }
}

public sealed class ApiPagedEnvelope<T>
{
    [JsonPropertyName("data")] public List<T> Data { get; set; } = [];
    [JsonPropertyName("pagination")] public PaginationMetaDto? Pagination { get; set; }
}

public sealed class ApiCursorEnvelope<T>
{
    [JsonPropertyName("data")] public List<T> Data { get; set; } = [];
    [JsonPropertyName("next_cursor")] public string? NextCursor { get; set; }
}

// =========================================================================
// 身份、权限与工作台入口
// =========================================================================

public sealed class FrontendAccessDto
{
    [JsonPropertyName("is_super_admin")] public bool IsSuperAdmin { get; set; }
    [JsonPropertyName("is_department_admin")] public bool IsDepartmentAdmin { get; set; }
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("team")] public string? Team { get; set; }
    [JsonPropertyName("roles")] public List<string> Roles { get; set; } = [];
    [JsonPropertyName("scopes")] public List<string> Scopes { get; set; } = [];
    [JsonPropertyName("menus")] public List<string> Menus { get; set; } = [];
    [JsonPropertyName("pages")] public List<string> Pages { get; set; } = [];
    [JsonPropertyName("actions")] public List<string> Actions { get; set; } = [];
    [JsonPropertyName("modules")] public List<string> Modules { get; set; } = [];
}

public sealed class WorkflowUserDto
{
    [JsonPropertyName("must_change_password")] public bool MustChangePassword { get; set; }
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("account")] public string? Account { get; set; }
    [JsonPropertyName("employee_no")] public int? EmployeeNo { get; set; }
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("real_name")] public string? RealName { get; set; }
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("department_id")] public long? DepartmentId { get; set; }
    [JsonPropertyName("team")] public string? Team { get; set; }
    [JsonPropertyName("team_id")] public long? TeamId { get; set; }
    [JsonPropertyName("mobile")] public string? Mobile { get; set; }
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("avatar_url")] public string? AvatarUrl { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("roles")] public List<string> Roles { get; set; } = [];
    [JsonPropertyName("frontend_access")] public FrontendAccessDto? FrontendAccess { get; set; }

    public string EffectiveName =>
        !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName! :
        !string.IsNullOrWhiteSpace(RealName) ? RealName! :
        !string.IsNullOrWhiteSpace(Name) ? Name! : Username;
}

public sealed class AuthSessionDto
{
    [JsonPropertyName("session_id")] public string? SessionId { get; set; }
    [JsonPropertyName("token")] public string? Token { get; set; }
    [JsonPropertyName("token_type")] public string? TokenType { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class AuthResultDto
{
    [JsonPropertyName("user")] public WorkflowUserDto? User { get; set; }
    [JsonPropertyName("session")] public AuthSessionDto? Session { get; set; }
}

public sealed class DataVisibilityDto
{
    [JsonPropertyName("shop_scope_mode")] public string ShopScopeMode { get; set; } = "assigned";
    [JsonPropertyName("can_view_cost")] public bool CanViewCost { get; set; }
    [JsonPropertyName("settlement_visible")] public bool SettlementVisible { get; set; } = true;
    [JsonPropertyName("people_scope")] public string PeopleScope { get; set; } = "self";
}

public sealed class OaActorDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("department_id")] public long DepartmentId { get; set; }
    [JsonPropertyName("team_id")] public long TeamId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("department")] public string Department { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("employee_no")] public int? EmployeeNo { get; set; }
    [JsonPropertyName("activated")] public bool Activated { get; set; }
    [JsonPropertyName("super_admin")] public bool SuperAdmin { get; set; }
    [JsonPropertyName("roles")] public List<string> Roles { get; set; } = [];
    [JsonPropertyName("actions")] public Dictionary<string, bool> Actions { get; set; } = [];
    [JsonPropertyName("people_departments")] public List<long> PeopleDepartments { get; set; } = [];
    [JsonPropertyName("people_teams")] public List<long> PeopleTeams { get; set; } = [];
    [JsonPropertyName("granted_apps")] public Dictionary<string, string>? GrantedApps { get; set; }
    [JsonPropertyName("data_visibility")] public DataVisibilityDto? DataVisibility { get; set; }

    public bool HasAction(string actionKey)
        => SuperAdmin || (Actions.TryGetValue(actionKey, out var allowed) && allowed);
}

public sealed class AppLevelOptionDto
{
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}

public sealed class AppCatalogItemDto
{
    [JsonPropertyName("app_code")] public string AppCode { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("group")] public string Group { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("levels")] public List<AppLevelOptionDto> Levels { get; set; } = [];
}

public sealed class AppGrantPresetDto
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("apps")] public Dictionary<string, string> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("data_visibility")] public DataVisibilityDto DataVisibility { get; set; } = new();
}

public sealed class AppCatalogDto
{
    [JsonPropertyName("apps")] public List<AppCatalogItemDto> Apps { get; set; } = [];
    [JsonPropertyName("presets")] public List<AppGrantPresetDto> Presets { get; set; } = [];
}

public sealed class UserAppGrantsDto
{
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("apps")] public Dictionary<string, string> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("data_visibility")] public DataVisibilityDto DataVisibility { get; set; } = new();
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class SaveUserAppGrantsRequestDto
{
    [JsonPropertyName("apps")] public Dictionary<string, string> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("data_visibility")] public DataVisibilityDto DataVisibility { get; set; } = new();
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed class AssetWorkbenchAccessDto
{
    [JsonPropertyName("membership_status")] public string? MembershipStatus { get; set; }
    [JsonPropertyName("is_enabled")] public bool IsEnabled { get; set; }
    [JsonPropertyName("is_admin_shell")] public bool IsAdminShell { get; set; }
    [JsonPropertyName("asset_roles")] public List<string> AssetRoles { get; set; } = [];
    [JsonPropertyName("role_labels")] public List<string> RoleLabels { get; set; } = [];
    [JsonPropertyName("capabilities")] public List<string> Capabilities { get; set; } = [];
    [JsonPropertyName("denied_reason")] public string? DeniedReason { get; set; }
}

public sealed class AssetWorkbenchEntryDto
{
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("access")] public AssetWorkbenchAccessDto? Access { get; set; }
    [JsonPropertyName("bootstrap")] public JsonElement? Bootstrap { get; set; }
}

public sealed class AssetWorkbenchBootstrapDto
{
    [JsonPropertyName("app")] public string? App { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("timezone")] public string? Timezone { get; set; }
    [JsonPropertyName("is_admin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("role_labels")] public List<string> RoleLabels { get; set; } = [];
    [JsonPropertyName("capabilities")] public List<string> Capabilities { get; set; } = [];
    [JsonPropertyName("access")] public AssetWorkbenchAccessDto? Access { get; set; }
    [JsonPropertyName("profile")] public AssetWorkbenchProfileDto? Profile { get; set; }
}

public sealed class DepartmentOptionDto
{
    [JsonPropertyName("team_items")] public List<TeamOption> TeamItems { get; set; } = [];
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("teams")] public List<string> Teams { get; set; } = [];
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("member_count")] public int MemberCount { get; set; }
}

public sealed class OrgOptionsDto
{
    [JsonPropertyName("departments")] public List<DepartmentOptionDto> Departments { get; set; } = [];
}

// =========================================================================
// 主站任务、资源组与审稿工作流（V8 Contract）
// =========================================================================

public sealed class TaskListItemDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_no")] public string TaskNo { get; set; } = "";
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
    [JsonPropertyName("primary_sku_code")] public string? PrimarySkuCode { get; set; }
    [JsonPropertyName("product_name_snapshot")] public string? ProductNameSnapshot { get; set; }
    [JsonPropertyName("task_type")] public string TaskType { get; set; } = "";
    [JsonPropertyName("source_mode")] public string? SourceMode { get; set; }
    [JsonPropertyName("owner_department")] public string? OwnerDepartment { get; set; }
    [JsonPropertyName("owner_department_id")] public long? OwnerDepartmentId { get; set; }
    [JsonPropertyName("owner_org_team")] public string? OwnerOrgTeam { get; set; }
    [JsonPropertyName("owner_team_id")] public long? OwnerTeamId { get; set; }
    [JsonPropertyName("priority")] public string? Priority { get; set; }
    [JsonPropertyName("creator_id")] public long CreatorId { get; set; }
    [JsonPropertyName("designer_id")] public long? DesignerId { get; set; }
    [JsonPropertyName("current_handler_id")] public long? CurrentHandlerId { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("designer_name")] public string? DesignerName { get; set; }
    [JsonPropertyName("current_handler_name")] public string? CurrentHandlerName { get; set; }
    [JsonPropertyName("task_status")] public string TaskStatus { get; set; } = "";
    [JsonPropertyName("workflow_revision")] public long WorkflowRevision { get; set; }
    [JsonPropertyName("allowed_actions")] public List<string>? AllowedActions { get; set; }
    [JsonPropertyName("created_at"), JsonConverter(typeof(NaiveUtcDateTimeOffsetConverter))]
    public DateTimeOffset? CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
    [JsonPropertyName("deadline_at")] public DateTimeOffset? DeadlineAt { get; set; }
    [JsonPropertyName("due_at")] public DateTimeOffset? DueAt { get; set; }
    [JsonPropertyName("business_lane")] public string? BusinessLane { get; set; }
    [JsonPropertyName("batch_item_count")] public int BatchItemCount { get; set; }
}

/// <summary>聚合详情接口（/v1/tasks/{id}/detail）的 task 对象：其 created_at/updated_at 可能缺失时区后缀（UTC）。</summary>
public sealed class TaskDetailHeaderDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_no")] public string TaskNo { get; set; } = "";
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
    [JsonPropertyName("primary_sku_code")] public string? PrimarySkuCode { get; set; }
    [JsonPropertyName("product_name_snapshot")] public string? ProductNameSnapshot { get; set; }
    [JsonPropertyName("task_type")] public string TaskType { get; set; } = "";
    [JsonPropertyName("source_mode")] public string? SourceMode { get; set; }
    [JsonPropertyName("owner_department")] public string? OwnerDepartment { get; set; }
    [JsonPropertyName("owner_department_id")] public long? OwnerDepartmentId { get; set; }
    [JsonPropertyName("owner_org_team")] public string? OwnerOrgTeam { get; set; }
    [JsonPropertyName("owner_team_id")] public long? OwnerTeamId { get; set; }
    [JsonPropertyName("priority")] public string? Priority { get; set; }
    [JsonPropertyName("creator_id")] public long CreatorId { get; set; }
    [JsonPropertyName("designer_id")] public long? DesignerId { get; set; }
    [JsonPropertyName("current_handler_id")] public long? CurrentHandlerId { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("designer_name")] public string? DesignerName { get; set; }
    [JsonPropertyName("current_handler_name")] public string? CurrentHandlerName { get; set; }
    [JsonPropertyName("task_status")] public string TaskStatus { get; set; } = "";
    [JsonPropertyName("workflow_revision")] public long WorkflowRevision { get; set; }
    [JsonPropertyName("allowed_actions")] public List<string>? AllowedActions { get; set; }
    [JsonPropertyName("created_at"), JsonConverter(typeof(NaiveUtcDateTimeOffsetConverter))]
    public DateTimeOffset? CreatedAt { get; set; }
    [JsonPropertyName("updated_at"), JsonConverter(typeof(NaiveUtcDateTimeOffsetConverter))]
    public DateTimeOffset? UpdatedAt { get; set; }
    [JsonPropertyName("deadline_at")] public DateTimeOffset? DeadlineAt { get; set; }
    [JsonPropertyName("due_at")] public DateTimeOffset? DueAt { get; set; }
    [JsonPropertyName("business_lane")] public string? BusinessLane { get; set; }
    [JsonPropertyName("batch_item_count")] public int BatchItemCount { get; set; }
}

public sealed class TaskDetailDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_id")] public long TaskId { get; set; }
    [JsonPropertyName("demand_text")] public string? DemandText { get; set; }
    [JsonPropertyName("design_requirement")] public string? DesignRequirement { get; set; }
    [JsonPropertyName("change_request")] public string? ChangeRequest { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("category_name")] public string? CategoryName { get; set; }
    [JsonPropertyName("spec_text")] public string? SpecText { get; set; }
    [JsonPropertyName("size_text")] public string? SizeText { get; set; }
    [JsonPropertyName("material")] public string? Material { get; set; }
    [JsonPropertyName("craft_text")] public string? CraftText { get; set; }
    [JsonPropertyName("width")] public decimal? Width { get; set; }
    [JsonPropertyName("height")] public decimal? Height { get; set; }
    [JsonPropertyName("area")] public decimal? Area { get; set; }
    [JsonPropertyName("cost_price")] public decimal? CostPrice { get; set; }
    [JsonPropertyName("estimated_cost")] public decimal? EstimatedCost { get; set; }
    [JsonPropertyName("filing_status")] public string? FilingStatus { get; set; }
}

public sealed class TaskAggregateDetailDto
{
    [JsonPropertyName("task")] public TaskDetailHeaderDto? Task { get; set; }
    [JsonPropertyName("task_detail")] public TaskDetailDto? TaskDetail { get; set; }
    [JsonPropertyName("design_sub_status")] public string? DesignSubStatus { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("designer_name")] public string? DesignerName { get; set; }
    [JsonPropertyName("current_handler_name")] public string? CurrentHandlerName { get; set; }
}

public sealed class TaskEventDto
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("task_id")] public long TaskId { get; set; }
    [JsonPropertyName("sequence")] public int Sequence { get; set; }
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("operator_id")] public long? OperatorId { get; set; }
    [JsonPropertyName("operator_name")] public string? OperatorName { get; set; }
    [JsonPropertyName("actor_name")] public string? ActorName { get; set; }
    [JsonPropertyName("payload")] public Dictionary<string, JsonElement>? Payload { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
}

public sealed class TaskResourceFileDto
{
    [JsonPropertyName("revision_item_id")] public long? RevisionItemId { get; set; }
    [JsonPropertyName("task_asset_id")] public long TaskAssetId { get; set; }
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("mime_type")] public string? MimeType { get; set; }
    [JsonPropertyName("file_size")] public long? FileSize { get; set; }
    [JsonPropertyName("availability")] public string? Availability { get; set; }
    [JsonPropertyName("unavailable_reason")] public string? UnavailableReason { get; set; }
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("preview_url")] public string? PreviewUrl { get; set; }
    [JsonPropertyName("download_expires_at")] public DateTimeOffset? DownloadExpiresAt { get; set; }
}

public sealed class TaskAssetGroupRevisionItemDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("revision_id")] public long RevisionId { get; set; }
    [JsonPropertyName("task_asset_id")] public long TaskAssetId { get; set; }
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
    [JsonPropertyName("item_name")] public string? ItemName { get; set; }
    [JsonPropertyName("file")] public TaskResourceFileDto? File { get; set; }
}

public sealed record TaskAssetRevisionReferenceDto([property: JsonPropertyName("reference_file_ref_id")] long ReferenceFileRefId);

public sealed class TaskAssetGroupRevisionDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("group_id")] public long GroupId { get; set; }
    [JsonPropertyName("revision_no")] public int RevisionNo { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "single";
    [JsonPropertyName("source_task_asset_id")] public long? SourceTaskAssetId { get; set; }
    [JsonPropertyName("source_file")] public TaskResourceFileDto? SourceFile { get; set; }
    [JsonPropertyName("source_stage")] public string? SourceStage { get; set; }
    [JsonPropertyName("created_by")] public long CreatedBy { get; set; }
    [JsonPropertyName("created_by_name")] public string? CreatedByName { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("final_output_waived")] public bool FinalOutputWaived { get; set; }
    [JsonPropertyName("items")] public List<TaskAssetGroupRevisionItemDto>? Items { get; set; }
    [JsonPropertyName("references")] public List<TaskAssetRevisionReferenceDto>? References { get; set; }
    [JsonPropertyName("submitted_at")] public DateTimeOffset? SubmittedAt { get; set; }
    [JsonPropertyName("finalized_at")] public DateTimeOffset? FinalizedAt { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
}

public sealed record TaskAssetSkuProfileDto(
    [property: JsonPropertyName("spec_text")] string? Spec,
    [property: JsonPropertyName("size_text")] string? Size);

public sealed class TaskAssetGroupDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_id")] public long TaskId { get; set; }
    [JsonPropertyName("scope_kind")] public string ScopeKind { get; set; } = "task";
    [JsonPropertyName("task_sku_item_id")] public long? TaskSkuItemId { get; set; }
    [JsonPropertyName("working_revision_id")] public long? WorkingRevisionId { get; set; }
    [JsonPropertyName("finalized_revision_id")] public long? FinalizedRevisionId { get; set; }
    [JsonPropertyName("lock_version")] public long LockVersion { get; set; }
    [JsonPropertyName("task_no")] public string? TaskNo { get; set; }
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
    [JsonPropertyName("product_name")] public string? ProductName { get; set; }
    [JsonPropertyName("sku_profile")] public TaskAssetSkuProfileDto? SkuProfile { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("working_revision")] public TaskAssetGroupRevisionDto? WorkingRevision { get; set; }
    [JsonPropertyName("finalized_revision")] public TaskAssetGroupRevisionDto? FinalizedRevision { get; set; }
}

public sealed class ResourceBundleDto
{
    [JsonPropertyName("can_manage_default_style")] public bool CanManageDefaultStyle { get; set; }
    [JsonPropertyName("task_id")] public long TaskId { get; set; }
    [JsonPropertyName("workflow_revision")] public long WorkflowRevision { get; set; }
    [JsonPropertyName("groups")] public List<TaskAssetGroupDto> Groups { get; set; } = [];
}

public sealed class ResourceGroupListResultDto
{
    [JsonPropertyName("items")] public List<TaskAssetGroupDto> Items { get; set; } = [];
    [JsonPropertyName("view_mode")] public string? ViewMode { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("page_size")] public int PageSize { get; set; }
    [JsonPropertyName("total")] public long Total { get; set; }
}

public sealed class ResourceGroupRevisionListResultDto
{
    [JsonPropertyName("items")] public List<TaskAssetGroupRevisionDto> Items { get; set; } = [];
    [JsonPropertyName("working_revision_id")] public long? WorkingRevisionId { get; set; }
    [JsonPropertyName("finalized_revision_id")] public long? FinalizedRevisionId { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("page_size")] public int PageSize { get; set; }
    [JsonPropertyName("total")] public long Total { get; set; }
}

public sealed class SubmitResourceGroupInputDto
{
    [JsonPropertyName("group_id")] public long GroupId { get; set; }
    [JsonPropertyName("expected_group_lock_version")] public long ExpectedGroupLockVersion { get; set; }
    [JsonPropertyName("mode")] public string Mode { get; set; } = "single";
    [JsonPropertyName("source_task_asset_id")] public long? SourceTaskAssetId { get; set; }
    [JsonPropertyName("final_task_asset_ids")] public List<long> FinalTaskAssetIds { get; set; } = [];
    [JsonPropertyName("final_output_waived")] public bool? FinalOutputWaived { get; set; }
    [JsonPropertyName("reference_file_ref_ids")] public List<long> References { get; set; } = [];
}

public sealed class SubmitDesignV2RequestDto
{
    [JsonPropertyName("submit_candidates")] public bool SubmitCandidates { get; set; }
    [JsonPropertyName("expected_workflow_revision")] public long ExpectedWorkflowRevision { get; set; }
    [JsonPropertyName("idempotency_key")] public string IdempotencyKey { get; set; } = "";
    [JsonPropertyName("groups")] public List<SubmitResourceGroupInputDto> Groups { get; set; } = [];
}

public sealed class AuditDecisionV2RequestDto
{
    [JsonPropertyName("decision")] public string Decision { get; set; } = "return_to_design";
    [JsonPropertyName("expected_workflow_revision")] public long ExpectedWorkflowRevision { get; set; }
    [JsonPropertyName("idempotency_key")] public string IdempotencyKey { get; set; } = "";
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("groups")] public List<SubmitResourceGroupInputDto>? Groups { get; set; }
}

public sealed class ReopenTaskV2RequestDto
{
    [JsonPropertyName("target")] public string Target { get; set; } = "design";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("expected_workflow_revision")] public long ExpectedWorkflowRevision { get; set; }
    [JsonPropertyName("idempotency_key")] public string IdempotencyKey { get; set; } = "";
}

public sealed class TaskOperationalCountsDto
{
    [JsonPropertyName("total_tasks")] public long TotalTasks { get; set; }
    [JsonPropertyName("active_tasks")] public long ActiveTasks { get; set; }
    [JsonPropertyName("design_pending")] public long DesignPending { get; set; }
    [JsonPropertyName("pending_audit")] public long PendingAudit { get; set; }
    [JsonPropertyName("handover")] public long Handover { get; set; }
    [JsonPropertyName("customization_in_progress")] public long CustomizationInProgress { get; set; }
    [JsonPropertyName("overdue")] public long Overdue { get; set; }
    [JsonPropertyName("due_today")] public long DueToday { get; set; }
    [JsonPropertyName("today_created")] public long TodayCreated { get; set; }
    [JsonPropertyName("today_completed")] public long TodayCompleted { get; set; }
}

public sealed class TaskOperationalTrendPointDto
{
    [JsonPropertyName("date")] public string Date { get; set; } = "";
    [JsonPropertyName("created")] public long Created { get; set; }
    [JsonPropertyName("completed")] public long Completed { get; set; }
    [JsonPropertyName("due")] public long Due { get; set; }
}

public sealed class TaskOperationalOverviewDto
{
    [JsonPropertyName("generated_at")] public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("time_zone")] public string TimeZone { get; set; } = "Asia/Shanghai";
    [JsonPropertyName("health_status")] public string HealthStatus { get; set; } = "ok";
    [JsonPropertyName("counts")] public TaskOperationalCountsDto? Counts { get; set; }
    [JsonPropertyName("trend")] public List<TaskOperationalTrendPointDto> Trend { get; set; } = [];
}

// =========================================================================
// 资产工作台上传、网盘与下载
// =========================================================================

public sealed class AssetDownloadInfoDto
{
    [JsonPropertyName("download_mode")] public string? DownloadMode { get; set; }
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("access_hint")] public string? AccessHint { get; set; }
    [JsonPropertyName("preview_available")] public bool PreviewAvailable { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("source_version")] public string? SourceVersion { get; set; }
}

public sealed class OssDirectUploadPartDto
{
    [JsonPropertyName("part_number")] public int PartNumber { get; set; }
    [JsonPropertyName("upload_url")] public string UploadUrl { get; set; } = "";
    [JsonPropertyName("method")] public string? Method { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class OssDirectUploadPlanDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "single_part";
    [JsonPropertyName("object_key")] public string ObjectKey { get; set; } = "";
    [JsonPropertyName("upload_id")] public string? UploadId { get; set; }
    [JsonPropertyName("upload_url")] public string? UploadUrl { get; set; }
    [JsonPropertyName("parts")] public List<OssDirectUploadPartDto> Parts { get; set; } = [];
    [JsonPropertyName("part_size")] public long PartSize { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
    [JsonPropertyName("method")] public string Method { get; set; } = "PUT";
    [JsonPropertyName("required_upload_content_type")] public string? RequiredUploadContentType { get; set; }
}

public sealed class WorkbenchUploadDirectoryDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("oss_prefix")] public string OssPrefix { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("allowed_file_types")] public List<string> AllowedFileTypes { get; set; } = [];
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
}

public sealed class WorkbenchUploadSessionDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("object_key")] public string ObjectKey { get; set; } = "";
    [JsonPropertyName("upload_directory_id")] public long? UploadDirectoryId { get; set; }
    [JsonPropertyName("upload_directory_name")] public string? UploadDirectoryName { get; set; }
    [JsonPropertyName("upload_directory_difficulty_class")] public string? UploadDirectoryDifficultyClass { get; set; }
    [JsonPropertyName("original_filename")] public string OriginalFilename { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("mime_type")] public string MimeType { get; set; } = "";
}

public sealed class WorkbenchCreateUploadSessionDataDto
{
    [JsonPropertyName("session")] public WorkbenchUploadSessionDto? Session { get; set; }
    [JsonPropertyName("plan")] public OssDirectUploadPlanDto? Plan { get; set; }
}

public sealed class WorkbenchDriveDirectoryDto
{
    [JsonPropertyName("directory_id")] public long? DirectoryId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("prefix")] public string? Prefix { get; set; }
    [JsonPropertyName("difficulty_class")] public string? DifficultyClass { get; set; }
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("order_count")] public int OrderCount { get; set; }
}

public sealed class WorkbenchDriveFileDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_id")] public long SubmissionId { get; set; }
    [JsonPropertyName("submission_no")] public string? SubmissionNo { get; set; }
    [JsonPropertyName("owner_user_id")] public long OwnerUserId { get; set; }
    [JsonPropertyName("owner_name")] public string? OwnerName { get; set; }
    [JsonPropertyName("upload_directory_id")] public long? UploadDirectoryId { get; set; }
    [JsonPropertyName("upload_directory_name")] public string? UploadDirectoryName { get; set; }
    [JsonPropertyName("difficulty_class")] public string? DifficultyClass { get; set; }
    [JsonPropertyName("order_no")] public string? OrderNo { get; set; }
    [JsonPropertyName("original_filename")] public string OriginalFilename { get; set; } = "";
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("relative_path")] public string? RelativePath { get; set; }
    [JsonPropertyName("file_type")] public string? FileType { get; set; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; set; }
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("preview_status")] public string? PreviewStatus { get; set; }
    [JsonPropertyName("qc_status")] public string? QcStatus { get; set; }
    [JsonPropertyName("business_month")] public string? BusinessMonth { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
}

public sealed class WorkbenchFilePreviewDto
{
    [JsonPropertyName("file_id")] public long FileId { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("preparing")] public bool Preparing { get; set; }
    [JsonPropertyName("preview_url")] public string? PreviewUrl { get; set; }
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("preview_available")] public bool PreviewAvailable { get; set; }
}

public sealed class WorkbenchSubmissionItemRequestDto
{
    [JsonPropertyName("order_no")] public string? OrderNo { get; set; }
    [JsonPropertyName("difficulty_class")] public string? DifficultyClass { get; set; }
    [JsonPropertyName("finalized")] public bool Finalized { get; set; } = true;
    [JsonPropertyName("page_count")] public int PageCount { get; set; } = 1;
    [JsonPropertyName("item_count")] public int ItemCount { get; set; } = 1;
    [JsonPropertyName("upload_session_ids")] public List<string> UploadSessionIds { get; set; } = [];
}

public sealed class WorkbenchCreateSubmissionRequestDto
{
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonPropertyName("expected_business_month")] public string? ExpectedBusinessMonth { get; set; }
    [JsonPropertyName("month_rollover_ack")] public bool? MonthRolloverAck { get; set; }
    [JsonPropertyName("items")] public List<WorkbenchSubmissionItemRequestDto> Items { get; set; } = [];
}

public sealed class WorkbenchSubmissionDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_no")] public string SubmissionNo { get; set; } = "";
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_total")] public decimal GrossTotal { get; set; }
}

public sealed class WorkbenchSubmissionDetailDto
{
    [JsonPropertyName("submission")] public WorkbenchSubmissionDto? Submission { get; set; }
}

// =========================================================================
// OA 费用审批与财务（金额统一 *_cents 整数分）
// =========================================================================

public sealed partial class OaFinanceTemplateDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
}

public sealed class OaFinanceTemplatesResponseDto
{
    [JsonPropertyName("level")] public string Level { get; set; } = "";
    [JsonPropertyName("items")] public List<OaFinanceTemplateDto> Items { get; set; } = [];
}

public sealed partial class OaFinanceDocumentDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("template_id")] public string? TemplateId { get; set; }
    [JsonPropertyName("template")] public OaFinanceTemplateDto? Template { get; set; }
    [JsonPropertyName("template_name")] public string? TemplateName { get; set; }
    [JsonPropertyName("applicant_id")] public long? ApplicantId { get; set; }
    [JsonPropertyName("applicant_name")] public string? ApplicantName { get; set; }
    [JsonPropertyName("department_name")] public string? DepartmentName { get; set; }
    [JsonPropertyName("team_name")] public string? TeamName { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("purpose_summary")] public string? PurposeSummary { get; set; }
    [JsonPropertyName("channel")] public string? Channel { get; set; }
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("current")] public int Current { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("approved_amount_cents")] public long? ApprovedAmountCents { get; set; }
    [JsonPropertyName("requested_cents")] public string? RequestedCentsText { get; set; }
    [JsonPropertyName("submitted_at")] public string? SubmittedAtText { get; set; }
    [JsonPropertyName("pending_approver_ids")] public List<long>? PendingApproverIds { get; set; }

    public long EffectiveAmountCents => AmountCents > 0 ? AmountCents : ApiValueHelpers.ParseLong(RequestedCentsText);
    [JsonIgnore] public string DisplaySubmittedAt => ApiValueHelpers.FormatLocalDateTime(SubmittedAtText);
    public string DisplayTitle => !string.IsNullOrWhiteSpace(Reason) ? Reason! :
        !string.IsNullOrWhiteSpace(PurposeSummary) ? PurposeSummary! :
        !string.IsNullOrWhiteSpace(Template?.Name) ? Template!.Name :
        !string.IsNullOrWhiteSpace(TemplateName) ? TemplateName! : Id;
}

public sealed class OaFinanceDocumentsPageDto
{
    [JsonPropertyName("items")] public List<OaFinanceDocumentDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public long Total { get; set; }
    [JsonPropertyName("count")] public long Count { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
}

public sealed class OaFinanceDecisionRequestDto
{
    [JsonPropertyName("decision")] public string Decision { get; set; } = "approve";
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    [JsonPropertyName("current")] public int Current { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("approved_amount_cents")] public long? ApprovedAmountCents { get; set; }
    [JsonPropertyName("adjustment_reason")] public string? AdjustmentReason { get; set; }
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
}

public sealed class OaFinanceActivityPayloadDto
{
    [JsonPropertyName("document_id")] public string DocumentId { get; set; } = "";
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
}

public sealed class OaFinanceActivityItemDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("notification_type")] public string NotificationType { get; set; } = "";
    [JsonPropertyName("unread")] public bool Unread { get; set; }
    [JsonPropertyName("payload")] public OaFinanceActivityPayloadDto? Payload { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
}

public sealed class OaFinanceNotificationsDto
{
    [JsonPropertyName("todos")] public List<OaFinanceActivityItemDto> Todos { get; set; } = [];
    [JsonPropertyName("items")] public List<OaFinanceActivityItemDto> Items { get; set; } = [];
    [JsonPropertyName("approve_count")] public long ApproveCount { get; set; }
    [JsonPropertyName("pay_count")] public long PayCount { get; set; }
    [JsonPropertyName("todo_count")] public long TodoCount { get; set; }
    [JsonPropertyName("result_count")] public long ResultCount { get; set; }
    [JsonPropertyName("unread_result_count")] public long UnreadResultCount { get; set; }
}

// =========================================================================
// OA 人事花名册与交接
// =========================================================================

public sealed class OaPersonTermDto
{
    [JsonPropertyName("shop_id")] public string ShopId { get; set; } = "";
    [JsonPropertyName("from")] public string? From { get; set; }
    [JsonPropertyName("to")] public string? To { get; set; }
    [JsonPropertyName("pending_handover")] public bool PendingHandover { get; set; }
}

public sealed partial class OaPersonDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("employee_no")] public int? EmployeeNo { get; set; }
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("team")] public string? Team { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("hr_status")] public string? HrStatus { get; set; }
    [JsonPropertyName("employment_type")] public string? EmploymentType { get; set; }
    [JsonPropertyName("job_title")] public string? JobTitle { get; set; }
    [JsonPropertyName("job_level")] public string? JobLevel { get; set; }
    [JsonPropertyName("manager_name")] public string? ManagerName { get; set; }
    [JsonPropertyName("joined")] public string? Joined { get; set; }
    [JsonPropertyName("roles")] public List<string>? Roles { get; set; }
    [JsonPropertyName("terms")] public List<OaPersonTermDto>? Terms { get; set; }
    [JsonPropertyName("profile_version")] public long ProfileVersion { get; set; }
}

public sealed class OaRosterCompletenessDto
{
    [JsonPropertyName("manager")] public int Manager { get; set; }
    [JsonPropertyName("joined")] public int Joined { get; set; }
    [JsonPropertyName("employee_no")] public int EmployeeNo { get; set; }
}

public sealed class OaPeopleRosterPageDto
{
    [JsonPropertyName("items")] public List<OaPersonDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("page_size")] public int PageSize { get; set; }
    [JsonPropertyName("completeness")] public OaRosterCompletenessDto? Completeness { get; set; }
}

// =========================================================================
// 成本维护、结算与经营看板
// =========================================================================

public sealed class SkuCostMaintenanceRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_id")] public long TaskId { get; set; }
    [JsonPropertyName("sku_code")] public string SkuCode { get; set; } = "";
    [JsonPropertyName("product_name")] public string ProductName { get; set; } = "";
    [JsonPropertyName("style_code")] public string StyleCode { get; set; } = "";
    [JsonPropertyName("size_text")] public string? SizeText { get; set; }
    [JsonPropertyName("area_m2")] public decimal? AreaM2 { get; set; }
    [JsonPropertyName("cost_price")] public decimal? CostPrice { get; set; }
    [JsonPropertyName("erp_cost")] public decimal? ErpCost { get; set; }
    [JsonPropertyName("revision")] public long Revision { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("reviewed")] public bool Reviewed { get; set; }
    [JsonPropertyName("token")] public string Token { get; set; } = "";
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class SkuCostMaintenancePageDto
{
    [JsonPropertyName("data")] public List<SkuCostMaintenanceRowDto> Data { get; set; } = [];
    [JsonPropertyName("next_before_id")] public long NextBeforeId { get; set; }
    [JsonPropertyName("refreshed_at")] public DateTimeOffset? RefreshedAt { get; set; }
}

public sealed class WorkbenchSettlementMonthDto
{
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_amount")] public decimal GrossAmount { get; set; }
    [JsonPropertyName("deduction_amount")] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("welfare_amount")] public decimal WelfareAmount { get; set; }
    [JsonPropertyName("supplement_amount")] public decimal SupplementAmount { get; set; }
    [JsonPropertyName("net_amount")] public decimal NetAmount { get; set; }
    [JsonPropertyName("actual_net_amount")] public decimal ActualNetAmount { get; set; }
    [JsonPropertyName("confirmed")] public bool Confirmed { get; set; }
    [JsonPropertyName("settlement_state")] public string SettlementState { get; set; } = "";
}

public sealed class WorkbenchMySettlementDto
{
    [JsonPropertyName("current_month")] public string CurrentMonth { get; set; } = "";
    [JsonPropertyName("estimated_net_amount")] public decimal EstimatedNetAmount { get; set; }
    [JsonPropertyName("months")] public List<WorkbenchSettlementMonthDto> Months { get; set; } = [];
}

public sealed class WorkbenchSettlementBatchDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("batch_no")] public string BatchNo { get; set; } = "";
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("gross_amount")] public decimal GrossAmount { get; set; }
    [JsonPropertyName("deduction_amount")] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("net_amount")] public decimal NetAmount { get; set; }
}

public sealed class OaFreshnessDto
{
    [JsonPropertyName("source_committed_at")] public string? SourceCommittedAt { get; set; }
    [JsonPropertyName("lag_seconds")] public int LagSeconds { get; set; }
}

public sealed class OaOrderResultDto<TRow>
{
    [JsonPropertyName("scope_state")] public string? ScopeState { get; set; }
    [JsonPropertyName("rows")] public List<TRow> Rows { get; set; } = [];
    [JsonPropertyName("freshness")] public OaFreshnessDto? Freshness { get; set; }
    [JsonPropertyName("stale")] public bool Stale { get; set; }
    [JsonPropertyName("has_more")] public bool HasMore { get; set; }
    [JsonPropertyName("total_rows")] public long TotalRows { get; set; }
}

public sealed class OaShopDto
{
    [JsonPropertyName("shop_id")] public JsonElement? ShopIdRaw { get; set; }
    [JsonPropertyName("shop_name")] public string ShopName { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";

    [JsonIgnore]
    public string ShopId => ShopIdRaw.HasValue
        ? (ShopIdRaw.Value.ValueKind == JsonValueKind.String ? ShopIdRaw.Value.GetString() ?? "" : ShopIdRaw.Value.GetRawText())
        : "";
}

public sealed class OaOrderSummaryRowDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = "";
    [JsonPropertyName("shop_id")] public JsonElement? ShopId { get; set; }
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    [JsonPropertyName("order_count")] public JsonElement? OrderCount { get; set; }
    [JsonPropertyName("payable_amount")] public JsonElement? PayableAmount { get; set; }
    [JsonPropertyName("item_pay_total")] public JsonElement? ItemPayTotal { get; set; }
    [JsonPropertyName("item_pay_verified_total")] public JsonElement? ItemPayVerifiedTotal { get; set; }
    [JsonPropertyName("cost_verified_total")] public JsonElement? CostVerifiedTotal { get; set; }
    [JsonPropertyName("verified_gross")] public JsonElement? VerifiedGross { get; set; }
    [JsonPropertyName("verified_coverage")] public JsonElement? VerifiedCoverage { get; set; }
    [JsonPropertyName("verified_status")] public string? VerifiedStatus { get; set; }
}

public sealed class OaOrderDetailRowDto
{
    [JsonPropertyName("order_id")] public JsonElement? OrderId { get; set; }
    [JsonPropertyName("online_order_no")] public string? OnlineOrderNo { get; set; }
    [JsonPropertyName("shop_id")] public JsonElement? ShopId { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("order_time")] public string? OrderTime { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("is_valid")] public JsonElement? IsValid { get; set; }
    [JsonPropertyName("is_origin")] public JsonElement? IsOrigin { get; set; }
    [JsonPropertyName("is_brush")] public JsonElement? IsBrush { get; set; }
    [JsonPropertyName("payable_amount")] public JsonElement? PayableAmount { get; set; }
    [JsonPropertyName("collected_amount")] public JsonElement? CollectedAmount { get; set; }
}

public sealed record OaOrderHistoricalLine(
    [property: JsonPropertyName("sub_order_id")] JsonElement? LineId,
    string? Sku,
    [property: JsonPropertyName("product_name")] string? Product,
    string? Quantity,
    [property: JsonPropertyName("unit_cost")] string? UnitCost,
    [property: JsonPropertyName("cost_amount")] string? TotalCost,
    [property: JsonPropertyName("cost_source")] string? Source,
    [property: JsonPropertyName("cost_status")] string? Status,
    [property: JsonPropertyName("cost_tier")] string? Tier,
    [property: JsonPropertyName("cost_as_of")] string? AsOf);

public sealed class OaOrderLedgerRowDto
{
    [JsonPropertyName("shop_id")] public JsonElement? ShopId { get; set; }
    [JsonPropertyName("period")] public string? Period { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("computed_at")] public string? ComputedAt { get; set; }
    [JsonPropertyName("line_id")] public string? LineId { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("value")] public JsonElement? Value { get; set; }
}

public sealed class OaOrderProductRowDto
{
    [JsonPropertyName("shop_id")] public JsonElement? ShopId { get; set; }
    [JsonPropertyName("sku")] public string? Sku { get; set; }
    [JsonPropertyName("product_name")] public string? ProductName { get; set; }
    [JsonPropertyName("shop_item_id")] public JsonElement? ShopItemId { get; set; }
    [JsonPropertyName("missing_cost_lines")] public JsonElement? MissingCostLines { get; set; }
    [JsonPropertyName("quantity")] public JsonElement? Quantity { get; set; }
    [JsonPropertyName("item_pay_total")] public JsonElement? ItemPayTotal { get; set; }
    [JsonPropertyName("item_pay_verified_total")] public JsonElement? ItemPayVerifiedTotal { get; set; }
    [JsonPropertyName("cost_verified_total")] public JsonElement? CostVerifiedTotal { get; set; }
    [JsonPropertyName("verified_gross")] public JsonElement? VerifiedGross { get; set; }
    [JsonPropertyName("verified_coverage")] public JsonElement? VerifiedCoverage { get; set; }
}

public sealed class OaOrderRankingRowDto
{
    [JsonPropertyName("key")] public string? Key { get; set; }
    [JsonPropertyName("shop_id")] public JsonElement? ShopId { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("order_count")] public JsonElement? OrderCount { get; set; }
    [JsonPropertyName("payable_amount")] public JsonElement? PayableAmount { get; set; }
    [JsonPropertyName("item_pay_total")] public JsonElement? ItemPayTotal { get; set; }
    [JsonPropertyName("verified_gross")] public JsonElement? VerifiedGross { get; set; }
    [JsonPropertyName("growth_rate")] public JsonElement? GrowthRate { get; set; }
}

// =========================================================================
// 通知、全局搜索与 WebSocket 实时事件
// =========================================================================

public sealed class MainNotificationDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("notification_type")] public string NotificationType { get; set; } = "";
    [JsonPropertyName("payload")] public Dictionary<string, JsonElement>? Payload { get; set; }
    [JsonPropertyName("is_read")] public bool IsRead { get; set; }
    [JsonPropertyName("read_at")] public DateTimeOffset? ReadAt { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
}

public sealed class UnreadCountDto
{
    [JsonPropertyName("unread_count")] public int UnreadCount { get; set; }
}

public sealed class GlobalSearchTaskHitDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("task_no")] public string TaskNo { get; set; } = "";
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("task_status")] public string? TaskStatus { get; set; }
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
}

public sealed class GlobalSearchAssetHitDto
{
    [JsonPropertyName("asset_id")] public long AssetId { get; set; }
    [JsonPropertyName("resource_id")] public string? ResourceId { get; set; }
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("source_type")] public string SourceType { get; set; } = "";
    [JsonPropertyName("task_no")] public string? TaskNo { get; set; }
    [JsonPropertyName("task_id")] public long? TaskId { get; set; }
}

public sealed class SearchResultGroupDto
{
    [JsonPropertyName("tasks")] public List<GlobalSearchTaskHitDto> Tasks { get; set; } = [];
    [JsonPropertyName("assets")] public List<GlobalSearchAssetHitDto> Assets { get; set; } = [];
}

public sealed class GlobalSearchResponseDto
{
    [JsonPropertyName("query")] public string Query { get; set; } = "";
    [JsonPropertyName("results")] public SearchResultGroupDto? Results { get; set; }
}

public sealed class RealtimeEventFrame
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("payload")] public JsonElement? Payload { get; set; }
}
