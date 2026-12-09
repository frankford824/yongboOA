using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>任务列表、聚合详情、事件时间线与设计审核流客户端（V8 Contract）。</summary>
public sealed partial class TaskClient
{
    private readonly YongboHttpTransport _transport;

    public TaskClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<TaskOperationalOverviewDto?> GetBoardOverviewAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<TaskOperationalOverviewDto>>(
            HttpMethod.Get, "/v1/task-board/overview", "/v1/task-board/overview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ApiPagedEnvelope<TaskListItemDto>> ListTasksAsync(
        string? filter = null,
        string? status = null,
        string? keyword = null,
        string sort = "-updated_at",
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/tasks",
            ("filter", filter),
            ("status", status),
            ("keyword", keyword),
            ("sort", sort),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));

        return await _transport.SendJsonAsync<ApiPagedEnvelope<TaskListItemDto>>(
            HttpMethod.Get, url, "/v1/tasks", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<TaskAggregateDetailDto?> GetTaskDetailAsync(long taskId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<TaskAggregateDetailDto>>(
            HttpMethod.Get, $"/v1/tasks/{taskId}/detail", "/v1/tasks/{id}/detail", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ResourceBundleDto?> GetResourceBundleAsync(long taskId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceBundleDto>>(
            HttpMethod.Get, $"/v1/tasks/{taskId}/resource-bundle", "/v1/tasks/{id}/resource-bundle", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<List<TaskEventDto>> ListTaskEventsAsync(long taskId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<TaskEventDto>>>(
            HttpMethod.Get, $"/v1/tasks/{taskId}/events", "/v1/tasks/{id}/events", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<ResourceBundleDto?> SubmitDesignAsync(
        long taskId,
        SubmitDesignV2RequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceBundleDto>>(
            HttpMethod.Post, $"/v1/tasks/{taskId}/submit-design", "/v1/tasks/{id}/submit-design", request, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    /// <summary>设计退回（return_to_design）：必须携带最新 workflow_revision、原因与单次幂等键。</summary>
    public async Task<ResourceBundleDto?> ReturnTaskToDesignAsync(
        long taskId,
        long expectedWorkflowRevision,
        string reason,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var payload = new AuditDecisionV2RequestDto
        {
            Decision = "return_to_design",
            ExpectedWorkflowRevision = expectedWorkflowRevision,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? $"audit-return-{taskId}-{Guid.NewGuid():N}" : idempotencyKey,
            Reason = reason
        };
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceBundleDto>>(
            HttpMethod.Post, $"/v1/tasks/{taskId}/audit/decision", "/v1/tasks/{id}/audit/decision", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    /// <summary>审核定稿（approve）：必须按契约提交全部资源组的完整 groups 列表。</summary>
    public async Task<ResourceBundleDto?> ApproveTaskAuditAsync(
        long taskId,
        long expectedWorkflowRevision,
        List<SubmitResourceGroupInputDto> groups,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var payload = new AuditDecisionV2RequestDto
        {
            Decision = "approve",
            ExpectedWorkflowRevision = expectedWorkflowRevision,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? $"audit-approve-{taskId}-{Guid.NewGuid():N}" : idempotencyKey,
            Groups = groups
        };
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceBundleDto>>(
            HttpMethod.Post, $"/v1/tasks/{taskId}/audit/decision", "/v1/tasks/{id}/audit/decision", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ResourceBundleDto?> ReopenTaskAsync(
        long taskId,
        string target,
        string reason,
        long expectedWorkflowRevision,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var payload = new ReopenTaskV2RequestDto
        {
            Target = target,
            Reason = reason,
            ExpectedWorkflowRevision = expectedWorkflowRevision,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? $"reopen-{taskId}-{Guid.NewGuid():N}" : idempotencyKey
        };
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceBundleDto>>(
            HttpMethod.Post, $"/v1/tasks/{taskId}/reopen", "/v1/tasks/{id}/reopen", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }
}

/// <summary>资源组、修订版本与 task_asset_id 受控预览/下载客户端。</summary>
public sealed class ResourceClient
{
    private readonly YongboHttpTransport _transport;

    public ResourceClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<ResourceGroupListResultDto?> ListResourceGroupsAsync(
        string? q = null,
        int page = 1,
        int pageSize = 30,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/resource-groups",
            ("q", q),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceGroupListResultDto>>(
            HttpMethod.Get, url, "/v1/resource-groups", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<TaskAssetGroupDto?> GetResourceGroupAsync(long groupId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<TaskAssetGroupDto>>(
            HttpMethod.Get, $"/v1/resource-groups/{groupId}", "/v1/resource-groups/{id}", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ResourceGroupRevisionListResultDto?> ListGroupRevisionsAsync(
        long groupId,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"/v1/resource-groups/{groupId}/revisions",
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ResourceGroupRevisionListResultDto>>(
            HttpMethod.Get, url, "/v1/resource-groups/{id}/revisions", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<AssetDownloadInfoDto?> GetTaskAssetPreviewAsync(
        long taskAssetId,
        string rendition = "preview",
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery($"/v1/task-assets/{taskAssetId}/preview", ("rendition", rendition));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetDownloadInfoDto>>(
            HttpMethod.Get, url, "/v1/task-assets/{task_asset_id}/preview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<AssetDownloadInfoDto?> GetTaskAssetDownloadAsync(long taskAssetId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetDownloadInfoDto>>(
            HttpMethod.Get, $"/v1/task-assets/{taskAssetId}/download", "/v1/task-assets/{task_asset_id}/download", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }
}

