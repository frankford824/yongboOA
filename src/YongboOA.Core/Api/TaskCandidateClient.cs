using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

public sealed record AuditAssetFeedback(
    [property: JsonPropertyName("group_id")] long GroupId,
    [property: JsonPropertyName("task_asset_id")] long AssetId,
    string Note);

public sealed partial class TaskClient
{
    private sealed class CandidateUploadPlan
    {
        [JsonPropertyName("session")] public CandidateSession? Session { get; set; }
        [JsonPropertyName("oss_direct")] public OssDirectUploadPlanDto? Oss { get; set; }
        [JsonPropertyName("required_upload_content_type")] public string? ContentType { get; set; }
    }

    private sealed record CandidateSession(string Id);
    private sealed record CandidateUploadResult(CandidateVersion? Version);
    private sealed record CandidateVersion(long Id);

    public async Task<long> StageDesignFile(long taskId, string? sku, bool source, string file,
        TransferClient transfer, CancellationToken ct)
    {
        const string root = "/v1/assets/upload-sessions";
        await using var stream = File.OpenRead(file);
        if (stream.Length <= 0) throw new InvalidDataException("无法上传空文件。");
        var options = new
        {
            task_id = taskId, target_sku_code = sku, asset_type = source ? "source" : "delivery",
            owner_module_key = "design_candidates", filename = Path.GetFileName(file),
            expected_size = stream.Length, mime_type = "application/octet-stream"
        };
        var plan = (await _transport.SendJsonAsync<ApiDataEnvelope<CandidateUploadPlan>>(HttpMethod.Post,
            root, root, options, cancellationToken: ct).ConfigureAwait(false)).Data;
        if (plan?.Session is not { Id.Length: > 0 })
            throw new InvalidDataException("资产上传会话无效。");
        var prefix = root + "/" + Uri.EscapeDataString(plan.Session.Id);
        try
        {
            if (plan.Oss == null) throw new InvalidDataException("当前环境没有返回可执行的资产直传计划。");
            var parts = await transfer.ExecuteOssDirectUploadAsync(plan.Oss, stream, stream.Length, ct: ct).ConfigureAwait(false);
            var end = new
            {
                upload_content_type = plan.ContentType ?? plan.Oss.RequiredUploadContentType,
                oss_upload_id = plan.Oss.UploadId,
                oss_object_key = plan.Oss.ObjectKey,
                oss_parts = parts.Select(part => new { part_number = part.PartNumber, etag = part.ETag })
            };
            var uploaded = (await _transport.SendJsonAsync<ApiDataEnvelope<CandidateUploadResult>>(HttpMethod.Post,
                prefix + "/complete", root + "/{id}/complete", end, cancellationToken: ct).ConfigureAwait(false)).Data;
            return uploaded?.Version is { Id: > 0 } version ? version.Id : throw new InvalidDataException("正式文件版本未返回。");
        }
        catch
        {
            try
            {
                await _transport.SendNoContentAsync(HttpMethod.Post, prefix + "/cancel", root + "/{id}/cancel",
                    new { oss_upload_id = plan.Oss?.UploadId, oss_object_key = plan.Oss?.ObjectKey }).ConfigureAwait(false);
            }
            catch { }
            throw;
        }
    }

    public Task ConfirmCandidateDesign(long taskId, ResourceBundleDto bundle, string key, CancellationToken ct) =>
        DecideCandidateDesign(taskId, new
        {
            decision = "approve", confirm_candidates = true, expected_workflow_revision = bundle.WorkflowRevision,
            idempotency_key = key,
            groups = bundle.Groups.Select(x => new { group_id = x.Id, expected_group_lock_version = x.LockVersion })
        }, ct);

    public Task ReturnCandidateDesign(long taskId, ResourceBundleDto bundle, string key, string reason,
        IEnumerable<AuditAssetFeedback> feedback, CancellationToken ct) =>
        DecideCandidateDesign(taskId, new
        {
            decision = "return_to_design", expected_workflow_revision = bundle.WorkflowRevision,
            idempotency_key = key, reason, file_feedback = feedback
        }, ct);

    private Task DecideCandidateDesign(long taskId, object payload, CancellationToken ct) => _transport.SendNoContentAsync(
        HttpMethod.Post, $"/v1/tasks/{taskId}/audit/decision", "/v1/tasks/{id}/audit/decision", payload, cancellationToken: ct);
}
