using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace YongboOA.Core.Api;

public enum MySettlementAccessState
{
    Visible,
    HiddenByPolicy,
    NotMember,
    Error
}

public sealed record MySettlementLoadResult(
    MySettlementAccessState State,
    WorkbenchMySettlementFullDto? Data,
    string? Message = null);

/// <summary>
/// 工作台计件结算完整客户端（/v1/asset-workbench/settlement/*、/error-imports/*、/my/supplement-months）：
/// - 严格区分个人收入「可见」与「已隐藏 (403)」状态，绝不把 403 误显示为 ¥0.00；
/// - 重型操作（Excel 导入、批次生成、计件报表）显式放宽超时至 60s~180s。
/// </summary>
public sealed class WorkbenchSettlementClient
{
    private readonly YongboHttpTransport _transport;

    public WorkbenchSettlementClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<MySettlementLoadResult> GetMySettlementCheckedAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchMySettlementFullDto>>(
                HttpMethod.Get,
                "/v1/asset-workbench/settlement/my",
                "/v1/asset-workbench/settlement/my",
                cancellationToken: ct,
                timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            return new MySettlementLoadResult(MySettlementAccessState.Visible, resp.Data);
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            return new MySettlementLoadResult(
                MySettlementAccessState.HiddenByPolicy,
                null,
                string.IsNullOrWhiteSpace(ex.UserFriendlyMessage) ? "管理员已设置隐藏您的个人结算金额展示。" : ex.UserFriendlyMessage);
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new MySettlementLoadResult(MySettlementAccessState.NotMember, null, ex.UserFriendlyMessage);
        }
    }

    public async Task<List<string>> GetMySupplementMonthsAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<JsonElement>>(
            HttpMethod.Get, "/v1/asset-workbench/my/supplement-months", "/v1/asset-workbench/my/supplement-months", cancellationToken: ct).ConfigureAwait(false);
        if (resp.Data.ValueKind == JsonValueKind.Object && resp.Data.TryGetProperty("months", out var m) && m.ValueKind == JsonValueKind.Array)
            return m.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        return [];
    }

    public async Task<SettlementPreviewDto?> PreviewSettlementAsync(string businessMonth, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/settlement/preview", ("business_month", businessMonth));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementPreviewDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/preview", cancellationToken: ct, timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<SettlementReportDto?> GetSettlementReportAsync(string businessMonth, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/settlement/report", ("business_month", businessMonth));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementReportDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/report", cancellationToken: ct, timeout: TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 结算批次生命周期 ----

    public async Task<ApiPagedEnvelope<SettlementBatchFullDto>> ListBatchesAsync(
        string? businessMonth = null,
        string? status = null,
        int page = 1,
        int pageSize = 30,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/settlement/batches",
            ("business_month", businessMonth),
            ("status", status),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<SettlementBatchFullDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/batches", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<SettlementBatchDetailDto?> GetBatchDetailAsync(long batchId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementBatchDetailDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/settlement/batches/{batchId}", "/v1/asset-workbench/settlement/batches/{id}",
            cancellationToken: ct, timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<SettlementBatchFullDto?> GenerateBatchAsync(string businessMonth, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementBatchFullDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/settlement/batches",
            "/v1/asset-workbench/settlement/batches",
            new { business_month = businessMonth },
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task ConfirmBatchAsync(long batchId, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/v1/asset-workbench/settlement/batches/{batchId}/confirm",
            "/v1/asset-workbench/settlement/batches/{id}/confirm",
            new { },
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
    }

    public async Task CancelBatchAsync(long batchId, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/v1/asset-workbench/settlement/batches/{batchId}/cancel",
            "/v1/asset-workbench/settlement/batches/{id}/cancel",
            new { reason },
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
    }

    public async Task ReverseBatchConfirmationAsync(
        long batchId,
        string expectedBatchNo,
        string reason,
        bool confirmUnpaid = true,
        CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/v1/asset-workbench/settlement/batches/{batchId}/reverse-confirmation",
            "/v1/asset-workbench/settlement/batches/{id}/reverse-confirmation",
            new { expected_batch_no = expectedBatchNo, reason, confirm_unpaid = confirmUnpaid },
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
    }

    public async Task<SettlementAdjustmentDto?> CreateAdjustmentAsync(
        long batchId,
        long payeeUserId,
        decimal amount,
        string reason,
        string adjustmentType = "manual_adjustment",
        string? direction = null,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementAdjustmentDto>>(
            HttpMethod.Post,
            $"/v1/asset-workbench/settlement/batches/{batchId}/adjustments",
            "/v1/asset-workbench/settlement/batches/{id}/adjustments",
            new
            {
                payee_user_id = payeeUserId,
                adjustment_type = adjustmentType,
                direction,
                amount,
                reason
            },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 出错记录与实际扣款覆盖 ----

    public async Task<QualityActualDeductionsResponseDto?> GetQualityActualDeductionsAsync(string businessMonth, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/settlement/quality-actual-deductions", ("business_month", businessMonth));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<QualityActualDeductionsResponseDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/quality-actual-deductions", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task SaveQualityActualDeductionAsync(
        string businessMonth,
        long payeeUserId,
        decimal amount,
        string payrollRowType = "normal_piecework",
        CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Put,
            "/v1/asset-workbench/settlement/quality-actual-deductions",
            "/v1/asset-workbench/settlement/quality-actual-deductions",
            new
            {
                business_month = businessMonth,
                payee_user_id = payeeUserId,
                quality_actual_deduction_amount = amount,
                payroll_row_type = payrollRowType
            },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<ApiPagedEnvelope<ErrorImportBatchDto>> ListErrorImportsAsync(
        string? businessMonth = null,
        int page = 1,
        int pageSize = 30,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/error-imports",
            ("business_month", businessMonth),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<ErrorImportBatchDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/error-imports", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<ErrorImportBatchDto?> GetErrorImportDetailAsync(long importId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ErrorImportBatchDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/error-imports/{importId}", "/v1/asset-workbench/error-imports/{id}", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<List<QualityImportReviewRowDto>> PreviewErrorImportExcelAsync(
        string businessMonth,
        string fileName,
        byte[] fileBytes,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(businessMonth), "business_month");
        form.Add(new ByteArrayContent(fileBytes), "file", fileName);

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<JsonElement>>(
            HttpMethod.Post,
            "/v1/asset-workbench/error-imports/excel/preview",
            "/v1/asset-workbench/error-imports/excel/preview",
            form,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(120)).ConfigureAwait(false);

        if (resp.Data.ValueKind == JsonValueKind.Object && resp.Data.TryGetProperty("rows", out var rowsEl))
            return JsonSerializer.Deserialize<List<QualityImportReviewRowDto>>(rowsEl.GetRawText(), YongboHttpTransport.JsonOptions) ?? [];
        return [];
    }

    public async Task<ErrorImportBatchDto?> ImportErrorExcelAsync(
        string businessMonth,
        string fileName,
        byte[] fileBytes,
        List<QualityImportRowOverrideDto>? overrides = null,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(businessMonth), "business_month");
        form.Add(new ByteArrayContent(fileBytes), "file", fileName);
        if (overrides is { Count: > 0 })
            form.Add(new StringContent(JsonSerializer.Serialize(overrides, YongboHttpTransport.JsonOptions)), "payroll_overrides");

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ErrorImportBatchDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/error-imports/excel",
            "/v1/asset-workbench/error-imports/excel",
            form,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(180)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task DeleteErrorImportAsync(long importId, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Delete,
            $"/v1/asset-workbench/error-imports/{importId}",
            "/v1/asset-workbench/error-imports/{id}",
            new { reason },
            cancellationToken: ct).ConfigureAwait(false);
    }

    // ---- 补录权限与补录台账 ----

    public async Task<ApiPagedEnvelope<SupplementPermissionDto>> ListSupplementPermissionsAsync(
        string? businessMonth = null,
        long? payeeUserId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/settlement/supplement-permissions",
            ("business_month", businessMonth),
            ("payee_user_id", payeeUserId?.ToString()),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<SupplementPermissionDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/supplement-permissions", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<List<string>> ListSupplementEligibleMonthsAsync(long payeeUserId, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/settlement/supplement-eligible-months", ("payee_user_id", payeeUserId.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<JsonElement>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/supplement-eligible-months", cancellationToken: ct).ConfigureAwait(false);
        if (resp.Data.ValueKind == JsonValueKind.Object && resp.Data.TryGetProperty("months", out var m) && m.ValueKind == JsonValueKind.Array)
            return m.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        return [];
    }

    public async Task<SupplementPermissionDto?> UpsertSupplementPermissionAsync(
        long payeeUserId,
        string businessMonth,
        bool enabled,
        string? reason = null,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SupplementPermissionDto>>(
            HttpMethod.Put,
            "/v1/asset-workbench/settlement/supplement-permissions",
            "/v1/asset-workbench/settlement/supplement-permissions",
            new { payee_user_id = payeeUserId, business_month = businessMonth, enabled, reason },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ApiPagedEnvelope<SettlementSupplementDto>> ListSupplementsAsync(
        string? businessMonth = null,
        long? payeeUserId = null,
        int page = 1,
        int pageSize = 50,
        string? difficultyClass = null,
        string? orderNo = null,
        string? status = null,
        string? supplementDateFrom = null,
        string? supplementDateTo = null,
        string? sortBy = null,
        string? sortDir = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/settlement/supplements",
            ("business_month", businessMonth),
            ("payee_user_id", payeeUserId?.ToString()),
            ("difficulty_class", difficultyClass),
            ("order_no", orderNo),
            ("status", status),
            ("supplement_date_from", supplementDateFrom),
            ("supplement_date_to", supplementDateTo),
            ("sort_by", sortBy),
            ("sort_dir", sortDir),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<SettlementSupplementDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/supplements", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<SettlementSupplementDto?> CreateSupplementAsync(
        long payeeUserId,
        string businessMonth,
        string orderNo,
        string difficultyClass,
        int pageCount,
        decimal grossAmount,
        bool finalized = true,
        string? supplementDate = null,
        List<string>? uploadSessionIds = null,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementSupplementDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/settlement/supplements",
            "/v1/asset-workbench/settlement/supplements",
            new
            {
                payee_user_id = payeeUserId,
                business_month = businessMonth,
                order_no = orderNo,
                supplement_date = supplementDate,
                difficulty_class = difficultyClass,
                finalized,
                page_count = pageCount,
                gross_amount = grossAmount,
                upload_session_ids = uploadSessionIds
            },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<SettlementSupplementImportResultDto?> ImportSupplementsExcelAsync(
        string businessMonth,
        string fileName,
        byte[] fileBytes,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(businessMonth), "business_month");
        form.Add(new ByteArrayContent(fileBytes), "file", fileName);
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SettlementSupplementImportResultDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/settlement/supplements/excel",
            "/v1/asset-workbench/settlement/supplements/excel",
            form,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task DeleteSupplementAsync(long supplementId, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Delete,
            $"/v1/asset-workbench/settlement/supplements/{supplementId}",
            "/v1/asset-workbench/settlement/supplements/{id}",
            new { reason },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task BatchDeleteSupplementsAsync(List<long> supplementIds, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            "/v1/asset-workbench/settlement/supplements/batch-delete",
            "/v1/asset-workbench/settlement/supplements/batch-delete",
            new { supplement_ids = supplementIds, reason },
            cancellationToken: ct).ConfigureAwait(false);
    }
}
