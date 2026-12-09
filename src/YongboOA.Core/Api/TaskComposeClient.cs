using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

public sealed record ComposeErpProduct(
    [property: JsonPropertyName("product_id")] string Id,
    [property: JsonPropertyName("sku_code")] string? Sku,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("product_name")] string? ProductName,
    [property: JsonPropertyName("i_id")] string? Style,
    [property: JsonPropertyName("sku_id")] string? SkuId)
{
    public string Display => $"{Sku} · {ProductName ?? Name}";
}
public sealed record ComposeStyle([property: JsonPropertyName("i_id")] string Id, string? Label)
{
    public string Display => string.IsNullOrWhiteSpace(Label) ? Id : Label;
}
public sealed record TaskSourceFile(
    [property: JsonPropertyName("conversation_id")] long Conversation,
    [property: JsonPropertyName("message_seq")] long Message,
    [property: JsonPropertyName("asset_id")] long Asset,
    [property: JsonPropertyName("file_name")] string Name);
public sealed class TaskComposeDraft
{
    [JsonPropertyName("draft_id")] public long DraftId { get; set; }
    [JsonPropertyName("task_type")] public string TaskType { get; set; } = "new_product_development";
    [JsonPropertyName("client_create_id")] public string Key { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("draft_client")] public string Client { get; set; } = "yongbo-win";
    [JsonPropertyName("product_name")] public string Product { get; set; } = "";
    [JsonPropertyName("design_requirement")] public string Requirement { get; set; } = "";
    [JsonPropertyName("erp_selection")] public ComposeErpProduct? Erp { get; set; }
    [JsonPropertyName("i_id")] public string Style { get; set; } = "";
    [JsonPropertyName("due_at")] public DateTimeOffset? Due { get; set; }
    [JsonPropertyName("priority")] public string Priority { get; set; } = "normal";
    [JsonPropertyName("extra_sku_names")] public List<string> ExtraSkuNames { get; set; } = [];
    [JsonPropertyName("designer_id")] public long? DesignerId { get; set; }
    [JsonPropertyName("sync_erp_on_create")] public bool SyncErpOnCreate { get; set; } = true;
    [JsonPropertyName("conversation_id")] public long Conversation { get; set; }
    [JsonPropertyName("source_message_seq")] public long SourceMessage { get; set; }
    [JsonPropertyName("source_files")] public List<TaskSourceFile> Files { get; set; } = [];
    [JsonIgnore] public List<TaskSourceFile> CandidateFiles { get; set; } = [];
    [JsonPropertyName("prepared_source_files")] public List<TaskSourceFile> PreparedFiles { get; set; } = [];
    [JsonPropertyName("reference_file_refs")] public List<JsonElement> References { get; set; } = [];
    [JsonPropertyName("created_task_id")] public long CreatedTaskId { get; set; }
    [JsonPropertyName("created_task_no")] public string? CreatedTaskNo { get; set; }
}
public sealed record TaskDraftEntry(
    [property: JsonPropertyName("draft_id")] long Id,
    JsonElement Payload,
    [property: JsonPropertyName("updated_at")] DateTimeOffset Updated);

public sealed partial class TaskClient
{
    public async Task<List<ComposeErpProduct>> FindErpProducts(string query, CancellationToken ct)
    {
        var path = YongboHttpTransport.BuildQuery("/v1/erp/products", ("q", query), ("page_size", "25"));
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<List<ComposeErpProduct>>>(
            HttpMethod.Get, path, "/v1/erp/products", cancellationToken: ct).ConfigureAwait(false);
        return response.Data?.Where(p => !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.Sku)).ToList() ?? [];
    }

    public async Task<List<ComposeStyle>> FindStyles(string query, CancellationToken ct)
    {
        var path = YongboHttpTransport.BuildQuery("/v1/erp/iids", ("q", query), ("page_size", "30"));
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<List<ComposeStyle>>>(
            HttpMethod.Get, path, "/v1/erp/iids", cancellationToken: ct).ConfigureAwait(false);
        return response.Data?.Where(x => !string.IsNullOrWhiteSpace(x.Id)).ToList() ?? [];
    }

    public async Task<List<TaskDraftEntry>> Drafts(CancellationToken ct)
    {
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<List<TaskDraftEntry>>>(
            HttpMethod.Get, "/v1/me/task-drafts?limit=50", "/v1/me/task-drafts", cancellationToken: ct).ConfigureAwait(false);
        return response.Data ?? [];
    }

    public async Task<TaskDraftEntry> SaveDraft(TaskComposeDraft draft, CancellationToken ct)
    {
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<TaskDraftEntry>>(
            HttpMethod.Post, "/v1/task-drafts", "/v1/task-drafts", draft, cancellationToken: ct).ConfigureAwait(false);
        return response.Data ?? throw new InvalidDataException("未收到草稿编号");
    }

    public Task RemoveDraft(long id, CancellationToken ct) => _transport.SendNoContentAsync(
        HttpMethod.Delete, $"/v1/task-drafts/{id}", "/v1/task-drafts/{draft_id}", cancellationToken: ct);

    public async Task<TaskListItemDto> CreateProductTask(TaskComposeDraft draft, CancellationToken ct)
    {
        var existing = draft.TaskType == "original_product_development";
        var batch = !existing && draft.ExtraSkuNames.Count > 0;
        var batchItems = batch ? new[] { draft.Product }.Concat(draft.ExtraSkuNames).Select(name => new
        {
            product_name = name.Trim(),
            product_i_id = draft.Style,
            design_requirement = draft.Requirement.Trim()
        }).ToList() : null;
        var payload = new
        {
            task_type = draft.TaskType,
            source_mode = existing ? "existing_product" : "new_product",
            priority = draft.Priority,
            deadline_at = draft.Due,
            client_create_id = draft.Key,
            designer_id = draft.DesignerId,
            sync_erp_on_create = draft.SyncErpOnCreate,
            batch_sku_mode = batch ? "multiple" : "single",
            batch_items = batchItems,
            sku_code = existing ? draft.Erp?.Sku : null,
            product_name = batch ? null : draft.Product.Trim(),
            product_name_snapshot = batch ? null : draft.Product.Trim(),
            change_request = existing ? draft.Requirement.Trim() : null,
            design_requirement = batch ? null : draft.Requirement.Trim(),
            i_id = existing || batch ? null : draft.Style,
            product_selection = existing && draft.Erp is { } erp ? new
            {
                erp_product = new
                {
                    product_id = erp.Id, sku_code = erp.Sku, product_name = erp.ProductName ?? erp.Name,
                    i_id = erp.Style, sku_id = erp.SkuId
                }
            } : null,
            reference_file_refs = draft.References
        };
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<TaskListItemDto>>(
            HttpMethod.Post, "/v1/tasks", "/v1/tasks", payload, cancellationToken: ct).ConfigureAwait(false);
        return response.Data is { Id: > 0 } task ? task : throw new InvalidDataException("正式建单接口未返回任务编号");
    }

    public async Task<JsonElement> UploadReference(byte[] file, string name, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        using var data = new ByteArrayContent(file);
        data.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(data, "file", Path.GetFileName(name));
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<JsonElement>>(
            HttpMethod.Post, "/v1/tasks/reference-upload", "/v1/tasks/reference-upload", form, cancellationToken: ct).ConfigureAwait(false);
        if (response.Data.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("参考文件上传未返回正式引用");
        return response.Data;
    }
}
