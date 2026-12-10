using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 资产工作台行政与治理客户端：
/// 覆盖档案定级、结算可见性开关、工作台成员角色/入驻/账号合并、分组、上传目录设置、审计日志与删除溯源、工作台通知与已保存视图。
/// </summary>
public sealed class WorkbenchAdminClient
{
    private readonly YongboHttpTransport _transport;

    public WorkbenchAdminClient(YongboHttpTransport transport) => _transport = transport;

    // ---- 档案与定级 ----

    public async Task<AssetWorkbenchProfileDto?> UpsertMyProfileAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetWorkbenchProfileDto>>(
            HttpMethod.Patch, "/v1/asset-workbench/profile", "/v1/asset-workbench/profile", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ApiPagedEnvelope<AssetWorkbenchProfileDto>> ListProfilesAsync(
        string? q = null,
        string? workerType = null,
        string? jobGrade = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/profiles",
            ("q", q),
            ("worker_type", workerType),
            ("job_grade", jobGrade),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<AssetWorkbenchProfileDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/profiles", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<AssetWorkbenchProfileDto?> GetProfileAsync(long userId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetWorkbenchProfileDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/profiles/{userId}", "/v1/asset-workbench/profiles/{user_id}", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<AssetWorkbenchProfileDto?> UpsertProfileAsync(long userId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetWorkbenchProfileDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/profiles/{userId}", "/v1/asset-workbench/profiles/{user_id}", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task SetSettlementVisibilityAsync(long userId, bool visible, string reason = "人员管理调整客户端结算页展示", CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Patch,
            $"/v1/asset-workbench/profiles/{userId}/settlement-visibility",
            "/v1/asset-workbench/profiles/{user_id}/settlement-visibility",
            new { visible, reason },
            cancellationToken: ct).ConfigureAwait(false);
    }

    // ---- 成员、入驻、搜索与账号合并 ----

    public async Task RequestAccessAsync(string? reason = null, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, "/v1/asset-workbench/access/request", "/v1/asset-workbench/access/request",
            new { reason }, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<ApiPagedEnvelope<WorkbenchMemberDto>> ListMembersAsync(string? q = null, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/members", ("q", q), ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchMemberDto>>(HttpMethod.Get, url, "/v1/asset-workbench/members", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<List<PersonnelSuggestionDto>> SuggestPersonnelAsync(string scope, string q, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/personnel-suggestions", ("scope", scope), ("q", q));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PersonnelSuggestionListDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/personnel-suggestions", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data?.Items ?? [];
    }

    public async Task<WorkbenchMemberDto?> UpdateMemberRolesAsync(long userId, List<string> roles, string? reason = null, long? expectedPolicyRevision = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchMemberDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/members/{userId}/roles", "/v1/asset-workbench/members/{user_id}/roles",
            new { roles, reason, expected_policy_revision = expectedPolicyRevision }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task OpenAccessAsync(long userId, List<string>? roles = null, string? identityType = null, string? reason = null, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, "/v1/asset-workbench/access/open", "/v1/asset-workbench/access/open",
            new { user_id = userId, roles, identity_type = identityType, reason }, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task DisableAccessAsync(long userId, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, "/v1/asset-workbench/access/disable", "/v1/asset-workbench/access/disable",
            new { user_id = userId, reason }, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<AccountMergePreviewDto?> PreviewAccountMergeAsync(long sourceUserId, long canonicalUserId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AccountMergePreviewDto>>(
            HttpMethod.Post, "/v1/asset-workbench/accounts/merge/preview", "/v1/asset-workbench/accounts/merge/preview",
            new { source_user_id = sourceUserId, canonical_user_id = canonicalUserId }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 上传目录设置（管理员） ----

    public async Task<List<WorkbenchUploadDirectoryDto>> ListUploadDirectoriesAdminAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchUploadDirectoryDto>>>(
            HttpMethod.Get, "/v1/asset-workbench/upload-directories/admin", "/v1/asset-workbench/upload-directories/admin", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<WorkbenchUploadDirectoryDto?> CreateUploadDirectoryAsync(
        string name,
        string ossPrefix,
        string difficultyClass,
        string? description = null,
        List<string>? allowedFileTypes = null,
        int sortOrder = 0,
        bool enabled = true,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchUploadDirectoryDto>>(
            HttpMethod.Post, "/v1/asset-workbench/upload-directories", "/v1/asset-workbench/upload-directories",
            new
            {
                name,
                oss_prefix = ossPrefix,
                description = description ?? "",
                difficulty_class = difficultyClass,
                allowed_file_types = allowedFileTypes,
                enabled,
                sort_order = sortOrder
            },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WorkbenchUploadDirectoryDto?> UpdateUploadDirectoryAsync(
        long directoryId,
        string? name = null,
        string? ossPrefix = null,
        string? difficultyClass = null,
        string? description = null,
        bool? enabled = null,
        int? sortOrder = null,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchUploadDirectoryDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/upload-directories/{directoryId}", "/v1/asset-workbench/upload-directories/{id}",
            new
            {
                name,
                oss_prefix = ossPrefix,
                description,
                difficulty_class = difficultyClass,
                enabled,
                sort_order = sortOrder
            },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 审计事件与删除溯源（对齐服务端 c23af60c：支持 view=deletions / date / actor_user_id / before_id 游标全量拉取） ----

    public async Task<ApiPagedEnvelope<WorkbenchEventDto>> ListEventsAsync(
        string? eventType = null,
        string? entityType = null,
        int page = 1,
        int pageSize = 50,
        string? view = null,
        string? date = null,
        long? actorUserId = null,
        long? beforeId = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/events",
            ("view", view),
            ("date", date),
            ("actor_user_id", actorUserId?.ToString()),
            ("before_id", beforeId?.ToString()),
            ("event_type", eventType),
            ("entity_type", entityType),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchEventDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/events", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<List<WorkbenchEventDto>> ListAllDeletionTracesAsync(
        string? date = null,
        long? actorUserId = null,
        int maxRows = 5000,
        CancellationToken ct = default)
    {
        var result = new List<WorkbenchEventDto>();
        long? beforeId = null;
        while (result.Count < maxRows)
        {
            var batch = await ListEventsAsync(
                page: 1,
                pageSize: 100,
                view: "deletions",
                date: string.IsNullOrWhiteSpace(date) ? null : date.Trim(),
                actorUserId: actorUserId,
                beforeId: beforeId,
                ct: ct).ConfigureAwait(false);
            if (batch.Data.Count == 0) break;
            foreach (var ev in batch.Data)
            {
                if (beforeId.HasValue && ev.Id >= beforeId.Value) break;
                result.Add(ev);
                beforeId = ev.Id;
                if (result.Count >= maxRows) break;
            }
            if (batch.Data.Count < 100) break;
        }
        return result;
    }

    // ---- 工作台通知（汇入统一通知中心） ----

    public async Task<ApiCursorEnvelope<WorkbenchNotificationDto>> ListNotificationsAsync(int limit = 20, string? cursor = null, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/notifications",
            ("limit", limit.ToString()),
            ("cursor", cursor));
        return await _transport.SendJsonAsync<ApiCursorEnvelope<WorkbenchNotificationDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/notifications", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task MarkNotificationReadAsync(long id, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, $"/v1/asset-workbench/notifications/{id}/read", "/v1/asset-workbench/notifications/{id}/read",
            new { }, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task MarkAllNotificationsReadAsync(CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, "/v1/asset-workbench/notifications/read-all", "/v1/asset-workbench/notifications/read-all",
            new { }, cancellationToken: ct).ConfigureAwait(false);
    }

    // ---- 已保存视图 ----

    public async Task<List<WorkbenchSavedViewDto>> ListSavedViewsAsync(string viewType, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/saved-views", ("view_type", viewType));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchSavedViewDto>>>(
            HttpMethod.Get, url, "/v1/asset-workbench/saved-views", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }
}
